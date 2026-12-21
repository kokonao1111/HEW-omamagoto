#!/usr/bin/env python3
"""カメラ側のメインプログラム。
Web カメラ → YOLO で野菜・包丁を検出 → 手検出 → まな板座標に変換 → 切断/投入を判定 → JSON で送信。
2026-12-01：センターのカメラ用に、ピーマン・ブロッコリー（models/test_green.onnx。GPU）と、黒いフライパン（pan_detect.py。色と形）も見る。
  まな板の上のピーマン・ブロッコリーは、いちばん自信のある 1 つを position（item: pepper / broccoli）で送る（Unity のまな板に出る）。
  フライパンは、今は窓に出すだけ。
  カメラが少し動いても、位置合わせ（4 隅）を自動でずらして合わせる（board_follow.py。コンロ・扉のカメラと同じしくみ）。
  センターのカメラがないときは、ほかのカメラ（たとえば扉のカメラ 1）をセンターの位置に置いて --camera 1 で動かしてよい
  （tools/start_cameras.ps1 -Center 1。扉の道具の代わりに relay_server.py が仮のサーバーになる）。
  包丁の向き（ななめも）は、枠の中の刃・柄の色から測る（knife_angle.py。Unity は当てた向きで野菜を切る）。
  包丁を振り下ろした瞬間に swing を送る（swing_detect.py）。速さが要るので、包丁の学習モデルも GPU で動かす（--cpu で前のとおり）。
  models/kitchen.onnx（包丁・にんじん・ピーマン・レタス・ブロッコリーを 1 つで見るモデル）があれば、それだけを使う（野菜を別のモデルで見ない分、速い）。
  そのときは、野菜の位置は「まな板の上でいちばん自信のある 1 つ」だけを送る（GameLogic の野菜の位置は送らない。切る・入れるの数は GameLogic が数える）

使い方:
  .venv/bin/python camera/main.py                          # カメラ 0、サーバー無し（コンソールに出す）
  .venv/bin/python camera/main.py --camera 1 --server ws://omamagoto.local:9000
  .venv/bin/python camera/main.py --source test.mp4        # 動画ファイルで試す

キー:
  c : キャリブレーション（まな板・フライパン・皿の 4 隅をクリック）
  b : まな板の範囲だけを切り出して推論する（精度が上がる）ON/OFF
  q : 終了
"""
import argparse
import platform
import sys
import time
from collections import deque
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from board_follow import BoardFollower  # noqa: E402
from calibration import Calibration, is_counter  # noqa: E402
from camera_source import open_or_exit, source_name  # noqa: E402
from color_check import Steady, keep_right_colors  # noqa: E402
from detect import Detector, HandDetector  # noqa: E402
from knife_angle import knife_ends  # noqa: E402
from logic import GameLogic  # noqa: E402
from onnx_detect import OnnxDetector  # noqa: E402
from pan_detect import IN_PAN, PanFinder, pan_distance  # noqa: E402
from pan_sync import CenterMapping, PanTracker, best_per_kind, observation_frame  # noqa: E402
from pan_yolo import YoloPanFinder, resolve_pan_model  # noqa: E402
from swing_detect import SwingDetector  # noqa: E402
from veg_orient import SteadyAngle, carrot_axis  # noqa: E402
from veg_watch import pan_offset_uv  # noqa: E402
from sender import Sender  # noqa: E402
import util  # noqa: E402
from util import draw_lines, draw_text  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
COLORS = {"包丁": (60, 106, 255), "knife": (60, 106, 255), "pepper": (40, 160, 40), "broccoli": (90, 230, 120),
          "carrot": (40, 140, 255), "lettuce": (120, 255, 160)}
KITCHEN_MODEL = ROOT / "models" / "kitchen.onnx"  # 包丁と野菜を 1 つで見るモデル（2026-12-01 に学習）
DEFAULT_COLOR = (90, 220, 60)


def open_source(src, width, height):
    """カメラ（番号）・URL・動画ファイルを開く（Windows・Mac のどちらでも。camera_source.py。2026-12-01）"""
    return open_or_exit(src, width, height)


KNIFE_NAMES = ("包丁", "knife")
STOVE_MARGIN_MM = 35  # 台の 4 すみを決めたとき、コンロの左はしからこの分（mm）より右は、コンロのカメラの受け持ち（veg_watch.py は u > -0.15 ＝ 230 × 0.15 ≒ 35 mm まで見る）
VIEW_SCALE = 0.6  # 窓に出す大きさ。文字は縮めてから描く（大きいまま日本語を何回も描くと、1 回に 100 ms 以上かかった）
_fonts = {}


def draw_texts(img, texts):
    """文字をまとめて 1 回で描く（1 つずつ描くと、そのたびに画像を作り直して遅い）。texts：[(文字, (x, y), 色 BGR, 大きさ)]"""
    import util
    from PIL import Image, ImageDraw
    if util._FONT is None:
        for text, (x, y), color, size in texts:
            cv2.putText(img, text, (int(x), int(y) + size), cv2.FONT_HERSHEY_SIMPLEX, size / 32, color, 1)
        return img
    pil = Image.fromarray(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))
    canvas = ImageDraw.Draw(pil)
    for text, (x, y), color, size in texts:
        font = _fonts.get(size) or _fonts.setdefault(size, util._FONT.font_variant(size=size))
        canvas.text((x + 1, y + 1), text, font=font, fill=(0, 0, 0))
        canvas.text((x, y), text, font=font, fill=tuple(color[::-1]))
    return cv2.cvtColor(np.asarray(pil), cv2.COLOR_RGB2BGR)


class GpuDetector(OnnxDetector):
    """detect.Detector と同じ使い方（crop も使える）で、onnxruntime（GPU）で動かす。
    ultralytics（CPU）だと 1 秒に 5 回くらいしか見られず、振り下ろし（0.2〜0.3 秒）を取りこぼすため"""

    def __call__(self, frame, crop=None):
        if crop is None:
            return super().__call__(frame)
        x1, y1, x2, y2 = [int(v) for v in crop]
        found = super().__call__(frame[y1:y2, x1:x2])
        for d in found:
            d.x1 += x1
            d.x2 += x1
            d.y1 += y1
            d.y2 += y1
        return found


def swing_point(dets, hand_list, last_point):
    """振り下ろしを見る点：包丁が見えていれば包丁の真ん中、見えなければ前の点にいちばん近い手"""
    knives = [d for d in dets if d.cls in KNIFE_NAMES]
    if knives:
        return max(knives, key=lambda d: d.conf).center, "knife"
    if hand_list:
        if last_point is None:
            return hand_list[0][0], "hand"
        return min((h[0] for h in hand_list), key=lambda c: (c[0] - last_point[0]) ** 2 + (c[1] - last_point[1]) ** 2), "hand"
    return None, None


PAN_TABLE_MARGIN_MM = 60  # フライパンのまん中は、台からこれだけ外まで（はみ出して置くこともあるので）


def pan_on_table(calib, pan):
    """フライパンのまん中が、台の上（電子レンジより右・台のはしから少し外まで）にあるか。台を決めていなければ True。
    12-15：電子レンジの側面（センターの映像の右はし）の暗い所を、一瞬フライパンとまちがえたので"""
    if not calib.has_table:
        return True
    x, y = calib.to_table(pan.center)
    tw, td = calib.layout["台"]
    mx, _, mw, _ = calib.place("電子レンジ")
    return mx + mw <= x <= tw + PAN_TABLE_MARGIN_MM and -PAN_TABLE_MARGIN_MM <= y <= td + PAN_TABLE_MARGIN_MM


def table_region(calib, grow=1.2):
    """フライパンを探す範囲：キャリブレーションした所（まな板・フライパン・皿）を全部かこむ形を、少し広げた所。
    キャリブレーションしていなければ None（映像全体。人の黒い服をまちがえることがある）"""
    if calib.is_default:
        return None
    # 12-15：いったん「コンロの 4 すみのまわりだけ」で探すようにした（台ぜんぶで探すと、電子レンジの横の板をフライパンと
    # まちがえたため）。でもフライパンはコンロとは別の物で、台のどこにでも置ける（ユーザー「コンロとフライパンはべつでしょ」）。
    # 持ち手がつながっても見つける robust を入れたあと、台ぜんぶで探しても今の映像のフライパンに合ったので、台ぜんぶにもどした
    points = np.float32([p for pts in calib.corners.values() for p in pts])
    hull = cv2.convexHull(points).reshape(-1, 2)
    center = hull.mean(axis=0)
    return center + (hull - center) * grow


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--camera", default="0", help="カメラの番号か、映像の URL（スマホのカメラアプリなど）")
    ap.add_argument("--source", default=None, help="動画/画像ファイル（指定するとカメラの代わりに使う）")
    ap.add_argument("--model", default=str(KITCHEN_MODEL if KITCHEN_MODEL.exists() else ROOT / "models" / "best.onnx"))
    ap.add_argument("--conf", type=float, default=0.4)
    ap.add_argument("--server", default=None, help="ws://host:port（省略時はコンソール出力）")
    ap.add_argument("--calib", default=None, help="キャリブレーション JSON（既定: camera/config/calib_cam<N>.json）")
    ap.add_argument("--shared-ids", action="store_true", help="Go サーバーでコンロと野菜の ID を共有する")
    ap.add_argument("--rate", type=float, default=20, help="位置送信の上限 回/秒")
    ap.add_argument("--pan-model", default=None,
                    help="フライパン専用の学習モデル（省略すると models/pan_日時.onnx のいちばん新しいもの）。opencv で前の方法")
    ap.add_argument("--pan-conf", type=float, default=0.4, help="フライパン専用の学習モデルの自信の下限")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--no-hand", action="store_true", help="手検出を使わない")
    ap.add_argument("--cpu", action="store_true", help="包丁・野菜の学習モデルを、前のとおり ultralytics（CPU）で動かす")
    ap.add_argument("--veg-model", default=None, help="ピーマン・ブロッコリーの学習モデル（GPU で動かす）。"
                    "省略すると、--model が野菜も見るモデルなら使わない（なければ models/test_green.onnx）")
    ap.add_argument("--veg-conf", type=float, default=0.4)
    ap.add_argument("--no-swing", action="store_true",
                    help="振り下ろし（swing）を送らない。真横のカメラ（side_watch.py）が送るとき（2 回数えないように。12-01）")
    ap.add_argument("--snapshot", default=None, help="このフォルダに 2 秒ごとに画面のスクリーンショット cam<N>.jpg を保存する（確認用）")
    args = ap.parse_args()
    # Unity を見ているあいだ Windows が省エネで遅くしないように（センターが 1 秒に 7 回まで落ちた。12-15）
    from win_fast import keep_fast
    keep_fast(above_normal=True)
    util.no_power_throttling()  # 窓が前に出ていなくても、おそくしない
    snap_t = 0.0

    cap = open_source(args.source or str(args.camera), args.width, args.height)
    ok, frame = cap.read()
    if not ok:
        raise SystemExit("最初のフレームが読めません")
    h, w = frame.shape[:2]
    calib_path = Path(args.calib) if args.calib else ROOT / "camera" / "config" / f"calib_cam{source_name(args.camera)}.json"
    calib = Calibration(calib_path, (w, h))
    follower = BoardFollower(calib, calib_path)  # カメラが少し動いたら、4 隅を自動でずらす
    steady = Steady(frames=2)
    follower.start(frame)
    detector = Detector(args.model, args.conf) if args.cpu else GpuDetector(args.model, args.conf)
    # 包丁のモデルが野菜も見るなら（kitchen.onnx）、野菜は同じ結果から取る
    model_veg = [n for n in detector.names.values() if n not in KNIFE_NAMES and n not in ("野菜",)]
    if args.veg_model is None and not model_veg:
        args.veg_model = str(ROOT / "models" / "test_green.onnx")
    veg_detector = OnnxDetector(args.veg_model, args.veg_conf) if args.veg_model else None
    # フライパン：コンロのカメラと同じ専用の学習モデル（models/pan_日時.onnx のいちばん新しいもの）で見る（12-21）。
    # センターの映像でも自信 0.94 で見つけた。--pan-model opencv で前の OpenCV にもどせる
    pan_path = resolve_pan_model(ROOT / "models", args.pan_model, True)
    pan_is_yolo = pan_path is not None
    if pan_is_yolo:
        pan_finder = YoloPanFinder.load(pan_path, args.pan_conf)
        print("フライパン専用の学習モデル:", pan_path.name, pan_finder.detector.device)
    else:
        pan_finder = PanFinder(robust=True)  # robust：持ち手が奥の黒い物につながっても見つける（12-15）
        print("フライパン: OpenCV")
    print("野菜のモデル:", (list(veg_detector.names.values()), veg_detector.device) if veg_detector else f"包丁と同じ {model_veg}")
    swing = SwingDetector(h)
    swing_last = None  # 振り下ろしを見ている点（前のフレーム）
    last_draw = 0.0
    hands = HandDetector() if not args.no_hand else None
    logic = GameLogic()
    sender = Sender(args.server)
    tracker = PanTracker(shared=True) if args.shared_ids else None
    mapping = CenterMapping(calib)
    print(f"モデル: {args.model}  クラス: {list(detector.names.values())}  入力: {w}x{h}")
    if tracker and not calib.has_table:
        print("共通 ID: 台の位置合わせが未設定です。C で台の 4 隅を指定してください（現在はまな板の位置から換算）。")
    if calib.is_default:
        print("キャリブレーション未設定: 画面全体をまな板として動かします。c キーで設定してください")

    crop_board = False
    last_pos_sent = 0.0
    last_veg_sent = 0.0
    board_veg = None  # まな板の上に見えているとして送った野菜（見えなくなったら visible: false を送る）
    veg_angle = SteadyAngle()  # まな板の野菜の向き（台の上の角度。x 右 → y 奥 への左回り。12-15）
    veg_axis = None  # 画面に出す向きの矢印（体のまん中, 向きの先）
    recent = deque(maxlen=6)  # 画面に出す最近のイベント
    fps_t, fps = time.time(), 0.0
    is_video = args.source is not None

    # 重い所は、毎回でなく何回かに 1 回だけ計算する（振り下ろしを見るには、包丁だけは毎回見たい）
    frame_index = 0
    hand_list, veg, pan = [], [], None
    while True:
        frame_index += 1
        t_read = time.time()
        ok, frame = cap.read()
        timing = {"読込": time.time() - t_read}  # 1 回の中で、どこに時間がかかっているか（窓に出す）
        if not ok:
            if is_video:  # 動画は最初に戻す
                cap.set(cv2.CAP_PROP_POS_FRAMES, 0)
                continue
            break
        now = time.time()
        follower.offer(frame, now)  # カメラのずれを、別のスレッドで計算する（2 秒ごと）
        follower.apply()            # 計算し終わっていたら、4 隅をずらす

        crop = None
        if crop_board and not calib.is_default:
            xs = [p[0] for p in calib.corners["board"]]
            ys = [p[1] for p in calib.corners["board"]]
            m = 0.15  # 少し余白を付ける
            cw, ch = max(xs) - min(xs), max(ys) - min(ys)
            crop = (max(0, min(xs) - cw * m), max(0, min(ys) - ch * m), min(w, max(xs) + cw * m), min(h, max(ys) + ch * m))
        t0 = time.time()
        dets = detector(frame, crop)
        dets = keep_right_colors(frame, dets)  # 色が合わない枠を捨てる（フライパンの持ち手を一瞬ピーマンとまちがえた。12-01）
        raw_veg = [d for d in dets if d.cls in model_veg] if tracker else []
        dets = steady(dets)                     # 野菜は、続けて 2 回見えたときだけ使う（一瞬だけのまちがいを捨てる。包丁はすぐ使う）
        timing["包丁"] = time.time() - t0
        t0 = time.time()
        if hands and frame_index % 2 == 0:
            # 手は 2 回に 1 回、半分の大きさで見る（位置は元の大きさに直す）
            half = cv2.resize(frame, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
            hand_list = [((cx * 2, cy * 2), (x1 * 2, y1 * 2, x2 * 2, y2 * 2)) for (cx, cy), (x1, y1, x2, y2) in hands(half)]
        elif not hands:
            hand_list = []
        timing["手"] = time.time() - t0
        # 包丁の本当の向き（ななめも）を、枠の中の色から測る。測れたら d.ends = (刃先, 柄)。GameLogic がこれを送る
        for d in dets:
            if d.cls in KNIFE_NAMES:
                d.ends = knife_ends(frame, d, hand_list)
        events = logic.update(dets, hand_list, calib, now)

        for ev in events:
            if ev["event"] == "position":
                if (tracker or veg_detector is None) and ev.get("item") != "knife":
                    continue  # 野菜の位置は下でまとめて送る
                if now - last_pos_sent < 1 / args.rate and ev.get("visible", True):
                    continue
            else:
                recent.append(f"{time.strftime('%H:%M:%S')} {ev['event']} {ev.get('item', '')} {ev.get('count', ev.get('present', ''))}")
            sender.send(ev)
        if any(e["event"] == "position" for e in events) and now - last_pos_sent >= 1 / args.rate:
            last_pos_sent = now

        # 振り下ろし：包丁（見えなければ手）が、まな板の上ですばやく下りて止まったら、すぐに swing を送る
        point, source = swing_point(dets, hand_list, swing_last)
        if point is not None and not calib.is_default and calib.zone_of(point) != "board":
            point = None  # まな板の外の動きは数えない
        if swing.update(point, now, source or "knife") and not args.no_swing:
            sender.send({"event": "swing", "item": "knife"})
            recent.append(f"{time.strftime('%H:%M:%S')} swing（振り下ろし）")
        swing_last = point

        # ピーマン・ブロッコリーと、フライパン
        t0 = time.time()
        if veg_detector is None:
            veg = [d for d in dets if d.cls in model_veg]  # 包丁と同じモデルで見た野菜
        elif tracker or frame_index % 3 == 0:  # ピーマン・ブロッコリーは 3 回に 1 回
            veg = veg_detector(frame)
        timing["野菜"] = time.time() - t0
        t0 = time.time()
        # フライパンは 5 回に 1 回（OpenCV）。専用の学習モデルは軽いので 2 回に 1 回（まな板のほうへ動かしたとき、なめらかに追う。12-21）
        # 共通 ID のときは毎回（野菜と同じ画像のフライパンでないと、速くふったとき「フライパンからの位置」がずれる。12-21）
        if frame_index % (1 if pan_is_yolo and tracker else 2 if pan_is_yolo else 5) == 0:
            if pan_is_yolo:
                pan = pan_finder(frame, now=now)
            else:
                # 学習モデルが見つけた野菜・包丁は、フライパンとまちがえない（こい緑のピーマンを選んでいた。12-01）
                boxes = [(d.x1, d.y1, d.x2, d.y2) for d in list(dets) + list(veg)]
                pan = pan_finder(frame, region=table_region(calib), now=now, exclude=boxes)
            if pan is not None and not pan_on_table(calib, pan):
                # 電子レンジの側面の暗い所などを、一瞬フライパンとまちがえた（12-15）。前の位置も忘れる（その近くを優先しないように）
                pan = None
                pan_finder.last = None
        timing["鍋"] = time.time() - t0
        ids = {}
        in_pan = []  # フライパンの中の野菜（画面に線を引く）
        if tracker:
            # 固定境界で切らず、コンロとの重複は Go で照合する。包丁・切断判定は従来どおり。
            if veg_detector is None:
                veg = raw_veg
            candidates = best_per_kind(veg, 0, multi=True)
            # フライパンの中の野菜は、コンロのカメラと同じく「フライパンからの位置」で追う（フライパンを動かすと一緒に動く。12-21）
            on_board, labels_seen, _ = tracker.update(frame, candidates, pan, mapping, pan_offset_uv, now)
            ids = {id(d): f"#{label['trackId']} " + ("IN " if label.get("inPan") else "")
                   for d, label in zip(on_board, labels_seen)}
            in_pan = [d for d, label in zip(on_board, labels_seen) if label.get("inPan")]
            # フライパンも送る（コンロのカメラに見えない、まな板のほうへ動かしたとき用。どちらを使うかはサーバーが決める。12-21）
            sender.send(observation_frame("center", int(now * 1000), mapping, on_board, labels_seen,
                                          hands=hand_list, pan=pan, pan_held=getattr(pan_finder, "held", False)))
        elif calib.has_table:
            # 台の 4 すみを決めたとき（12-08）：まな板の外でも、台の上の野菜なら本物と同じ場所に出す。
            # コンロの上（とその手前）はコンロのカメラ（veg_watch.py）の受け持ちなので送らない（同じ野菜が 2 つ出ないように）
            if any(is_counter(k) for k in calib.corners):
                # 台の空いている所を点でかこんだときは、その中（何か所でも。12-15）とまな板の上だけ（床・人の服・コンロを見ない）。
                # コンロはかこまなければ入らないので、table_layout.json のコンロの位置では切らない
                # （12-15：寸法がまだ仮で、まな板の右半分を「コンロ」として落としていた）
                on_board = [d for d in veg if calib.on_counter_or_board(d.center)]
                # コンロの左はしから 35 mm より右（コンロのまわり・手前）は、コンロのカメラの受け持ち。
                # 空いている所の点がそこまでかこんでいて、両方のカメラが同じにんじんを送り、Unity に 2 つ出た（12-15）。
                # table_layout.json のコンロは、12-15 に本物の場所（660 mm）に合わせたので、ここで切ってよい
                stove_left = calib.place("コンロ")[0] - STOVE_MARGIN_MM
                on_board = [d for d in on_board if calib.to_table(d.center)[0] < stove_left]
            else:
                stove_left = calib.place("コンロ")[0] - STOVE_MARGIN_MM
                on_board = [d for d in veg if calib.on_table(d.center) and calib.to_table(d.center)[0] < stove_left]
        else:
            on_board = [d for d in veg if calib.is_default or calib.zone_of(d.center) == "board"]
        # フライパンの中に見える野菜は、コンロのカメラ（veg_watch.py）の受け持ちなので送らない。
        # 送ると、同じ野菜が Unity のまな板とフライパンの両方に出た（12-01）
        if not tracker and pan is not None:
            on_board = [d for d in on_board if pan_distance(pan, d.center) >= IN_PAN]
        if not tracker and calib.is_default:
            # 位置合わせがまだのときは、映像のはしで切れている野菜は送らない（たいてい、まな板の外。
            # 左はしに少し写ったフライパンの中のレタスを、まな板の野菜として送っていた。12-01）。位置合わせ（c）をすれば、まな板の 4 隅の中だけになる
            on_board = [d for d in on_board if d.x1 > 3 and d.y1 > 3 and d.x2 < w - 3 and d.y2 < h - 3]
        if not tracker and on_board:
            d = max(on_board, key=lambda d: d.conf)  # Unity のまな板には 1 つだけ出るので、いちばん自信のある物
            u, v = calib.to_board(d.center)
            if not calib.has_table:
                u, v = min(max(u, 0.0), 1.0), min(max(v, 0.0), 1.0)  # まな板の 4 隅だけのときは、まな板の中におさめる
            # 向き（12-15。今はにんじんだけ）：体のまん中 → 葉っぱ の向きを、台の上の角度にする。
            # Unity は rot = 0 で葉っぱが右（+x）、左回りに rot 度回す（BoardVegetableView：yaw = −rot）
            if d.cls != board_veg:
                veg_angle.reset()
            veg_axis = carrot_axis(frame, (d.x1, d.y1, d.x2, d.y2)) if d.cls == "carrot" and calib.has_table else None
            if veg_axis is not None:
                (ax, ay), (bx, by) = calib.to_table(veg_axis[0]), calib.to_table(veg_axis[1])
                veg_angle.update(float(np.degrees(np.arctan2(by - ay, bx - ax))), sure=veg_axis[2])
            rot = veg_angle.value if d.cls == "carrot" and veg_angle.value is not None else 0.0
            if now - last_veg_sent >= 1 / args.rate or d.cls != board_veg:
                sender.send({"event": "position", "item": d.cls, "x": round(u, 3),
                             "y": round(v, 3), "rot": round(float(rot), 1), "visible": True})
                last_veg_sent = now
                board_veg = d.cls
        elif board_veg:
            sender.send({"event": "position", "item": board_veg, "visible": False})
            board_veg = None
            veg_axis = None
            veg_angle.reset()

        # ---- デバッグ表示 ----
        t_draw = time.time()
        view = frame.copy()
        calib.draw(view)
        if veg_axis is not None:  # にんじんの向き（体のまん中 → 葉っぱ。12-15）
            (ax, ay), (bx, by) = veg_axis[0], veg_axis[1]
            cv2.arrowedLine(view, (int(ax), int(ay)), (int(ax + (bx - ax) * 2.5), int(ay + (by - ay) * 2.5)),
                            (255, 0, 255), 2, tipLength=0.3)
        if crop:
            cv2.rectangle(view, (int(crop[0]), int(crop[1])), (int(crop[2]), int(crop[3])), (255, 255, 255), 1)
        labels = []  # 枠の上の文字（あとで、縮めた画像にまとめて描く）
        for d in dets:
            color = COLORS.get(d.cls, DEFAULT_COLOR)
            cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 2)
            if getattr(d, "ends", None):  # 測った包丁の向き（赤い丸が刃先）
                tip, grip = d.ends
                cv2.line(view, (int(grip[0]), int(grip[1])), (int(tip[0]), int(tip[1])), (0, 0, 255), 3)
                cv2.circle(view, (int(tip[0]), int(tip[1])), 8, (0, 0, 255), -1)
            u, v = calib.to_board(d.center)
            zone = calib.zone_of(d.center) or "-"
            mm = calib.to_table(d.center)
            where = f" 台 {mm[0]:.0f},{mm[1]:.0f}mm" if mm else ""  # 台の上の位置（台の 4 すみを決めたとき）
            labels.append((f"{ids.get(id(d), '')}{d.cls} {d.conf:.2f} ({u:.2f},{v:.2f}) {zone}{where}", (d.x1, max(0, d.y1 - 26)), color))
        for d in veg:
            if veg_detector is None:
                continue  # 包丁と同じモデルの結果なので、上で描いた
            color = COLORS.get(d.cls, DEFAULT_COLOR)
            cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 3)
            labels.append((f"{ids.get(id(d), '')}{d.cls} {d.conf:.2f} {calib.zone_of(d.center) or '-'}", (d.x1, max(0, d.y1 - 26)), color))
        # 学習モデルのフライパンは緑（コンロのカメラと同じ色）。中の野菜はフライパンの真ん中と線でつなぐ
        PanFinder.draw(view, pan, color=(100, 235, 105) if pan_is_yolo else (0, 140, 255))
        if pan is not None:
            for d in in_pan:
                cv2.line(view, tuple(map(int, pan.center)), tuple(map(int, d.center)), (60, 210, 255), 2)
        for (cx, cy), (x1, y1, x2, y2) in hand_list:
            cv2.rectangle(view, (int(x1), int(y1)), (int(x2), int(y2)), (255, 255, 0), 1)
            cv2.circle(view, (int(cx), int(cy)), 8, (255, 255, 0), -1)
        fps = 0.9 * fps + 0.1 * (1 / max(1e-3, now - fps_t)); fps_t = now
        hand_txt = "手: あり" if hand_list else ("手: なし" + (f" ({now - logic.hand_absent_since:.1f}s)" if logic.hand_absent_since else ""))
        confirmed = ", ".join(f"{z}/{i}:{n}" for (z, i), n in sorted(logic.confirmed.items())) or "-"
        lines = [
            f"FPS {fps:4.1f}   検出 {len(dets)}   {hand_txt}   {'サーバー接続' if sender.connected else ('サーバー未接続' if args.server else 'サーバー無し')}",
            f"確定ピース数: {confirmed}",
            "時間(ms): " + "  ".join(f"{k} {v * 1000:.0f}" for k, v in timing.items()) + f"  表示 {last_draw * 1000:.0f}",
            follower.status(),
            f"野菜: {len(veg)}（まな板の上 {len(on_board)}）   フライパン: {'見えている' if pan else '見えない'}   下向きの速さ: {swing.speed:+.1f}",
            *recent,
            "c: キャリブレーション   a: 台の空いている所   k: コンロ   b: まな板切り出し " + ("ON" if crop_board else "OFF") + "   q: 終了",
        ]
        view_scale = VIEW_SCALE * 1280 / w  # 小さい映像（640×360 など）でも、窓は同じ大きさ（12-08）
        view = cv2.resize(view, None, fx=view_scale, fy=view_scale, interpolation=cv2.INTER_AREA)
        texts = [(text, (x * view_scale, y * view_scale), color, 14) for text, (x, y), color in labels]
        texts += [(line, (8, 8 + i * 19), (255, 255, 255), 15) for i, line in enumerate(lines)]
        if calib.is_default:
            texts.append(("キャリブレーション未設定（c キー）", (8, h * view_scale - 28), (60, 210, 255), 17))
        view = draw_texts(view, texts)
        cv2.imshow(f"camera {source_name(args.camera)}", view)
        last_draw = time.time() - t_draw  # 表示にかかった時間（次の回に窓に出す）
        if args.snapshot and now - snap_t > 2:
            snap_t = now
            Path(args.snapshot).mkdir(parents=True, exist_ok=True)
            cv2.imwrite(str(Path(args.snapshot) / f"cam{source_name(args.camera)}.jpg"), view, [cv2.IMWRITE_JPEG_QUALITY, 80])
            # 線や文字のない元の映像（フライパンの見つけ方を調べる用。12-15）
            cv2.imwrite(str(Path(args.snapshot) / f"cam{source_name(args.camera)}_raw.jpg"), frame, [cv2.IMWRITE_JPEG_QUALITY, 90])

        key = cv2.waitKey(1) & 0xFF
        if key != 255:
            print(f"キー: {chr(key) if 32 < key < 127 else key}", flush=True)  # キーが窓に届いているか（12-15）
        # キーが窓に届かないとき（日本語入力がオンなど）のかわり：camera/captures/cam<N>_key.txt に c・k・a などの 1 文字を書くと、
        # そのキーを押したことにする（読んだら消す。12-15）
        key_file = ROOT / "camera" / "captures" / f"cam{source_name(args.camera)}_key.txt"
        if key == 255 and key_file.exists():
            text = key_file.read_text(encoding="utf-8").strip()
            key_file.unlink()
            if text:
                key = ord(text[0])
                print(f"キー（ファイルから）: {text[0]}", flush=True)
        if key in (ord("q"), 27):
            break
        if key == ord("c"):
            calib.run_ui(cap)
            ok, fresh = cap.read()
            if ok:
                follower.recalibrated(fresh)  # 決め直した 4 隅と今の映像を、新しい基準にする
            logic = GameLogic()
        if key == ord("a"):
            # 台の空いている所だけを、マウスでなぞってかき直す（12-08）
            calib.run_counter_ui(cap)
            ok, fresh = cap.read()
            if ok:
                follower.recalibrated(fresh)
        if key == ord("k"):
            # コンロの 4 すみだけを決め直す（12-15。c だと台・まな板からやり直しになるので）
            calib.run_stove_ui(cap)
            ok, fresh = cap.read()
            if ok:
                follower.recalibrated(fresh)
        if key == ord("b"):
            crop_board = not crop_board

    cap.release()
    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
