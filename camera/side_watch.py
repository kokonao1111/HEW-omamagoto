#!/usr/bin/env python3
"""真横（台のはし）から見るカメラで、包丁の振り下ろしを見つけて swing を送る（2026-12-01）。

上から見るカメラ（main.py）では、包丁が下りる動きがほとんど映らず、映像の上下の動きから想像していた。
真横から見ると、包丁がまな板まで下りたかが、そのまま見える。手で隠れた包丁・細い包丁も見えやすい。

しくみ:
  1. 学習モデル（models/kitchen.onnx）で包丁を見つける。包丁の枠のいちばん下を「刃の下のはし」とする
  2. まな板の上面の線（窓で 2 点クリックして決める）から、刃の下のはしまでの高さを測る（映像の高さに対する割合）
  3. 高さが UP より上にあって、そこから FALL_SECONDS 秒以内に TOUCH より下（まな板の近く）まで下りたら「振り下ろした」
     → {"event": "swing", "item": "knife"} を送る（同じ振り下ろしを 2 回数えないよう、COOLDOWN 秒は送らない）
     速く振ると、ぶれて途中で見失うことがあるが、下りたあとにまた見えれば数える（上にいた時刻を覚えておく）
  4. ゆっくり切ったとき（12-01）：包丁と野菜が横から見て重なっていて、刃の下のはしが「野菜の上」にあったあと
     SLOW_CUT_SECONDS 秒以内にまな板の近く（TOUCH）まで下りたら、速さに関係なく「切った」として swing を送る。
     下に野菜がないのに包丁をまな板に置いただけでは数えない
  5. 包丁・野菜は、まな板の線の左右の範囲（少し広げた所）の中だけを見る（奥の教室の物などを見ない）
  6. 画面には、見つけた野菜・包丁を全部（範囲の外も、まな板の線を決める前も）名前つきの枠で出し、
     手（MediaPipe。main.py と同じ HandDetector）も水色の枠で出す（2026-12-15）。
     フライパンは出さない（pan_detect は上から見た黒い丸を探す作りで、真横からの細長い形は見つからなかった）。
     サーバーへ送る物は swing だけ
  7. 奥行き（2026-12-15。SideDepth）：同じ物を、一番右（カメラのすぐ前）と電子レンジの側面に置いて n・f で覚えると、
     見つけた物ごとに、台の左右のどこにあるか（一番右 0%〜電子レンジの側面 100%・mm の目安）を枠の横に出す。画面に出すだけ
このカメラを使うときは、上から見るカメラ（main.py）の振り下ろしは止める（main.py --no-swing。2 回数えないように）。
tools/start_cameras.ps1 -Side 4（Mac は start_cameras.sh --side 4）で、両方そうなる。

使い方:
  .venv\\Scripts\\python camera\\side_watch.py --camera 4 --server ws://localhost:9000/camera
キー:
  c : まな板の上面の線を決める（左のはし → 右のはし の 2 点をクリック）
  n : 奥行き：物を一番右（カメラのすぐ前）に置いて押す（1 秒動かさない）
  f : 奥行き：同じ物を電子レンジの側面に置いて押す
  q : 終わる
"""
import argparse
import json
import sys
import time
from collections import deque
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from camera_source import open_or_exit, source_name  # noqa: E402
from detect import HandDetector  # noqa: E402
from onnx_detect import OnnxDetector  # noqa: E402
from sender import Sender  # noqa: E402
import util  # noqa: E402
from door_watch import draw_text_lines  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
CONFIG_DIR = ROOT / "camera" / "config"
KNIFE_NAMES = ("knife", "包丁")

UP = 0.10            # 刃の下のはしが、まな板の線からこれより上（映像の高さの割合）にあれば「振り上げている」
TOUCH = 0.03         # これより下（まな板の近く）まで下りたら「まな板に当たった」
SWING_SECONDS = 0.8  # この秒数より前の高さは忘れる（見失っていたあいだも、このあいだの記録で決める）
FALL_SECONDS = 0.35  # 振り上げた高さ（UP）を最後に通ってから、まな板（TOUCH）に着くまでが、これより長いのは、ゆっくり下ろしただけ
COOLDOWN = 0.5       # 1 回見つけたら、この秒数は次を見つけない
SLOW_CUT_SECONDS = 5.0  # ゆっくり切るとき、刃が野菜の上にあってから、まな板に着くまでの長さの上限
SIDE_MARGIN = 0.15   # まな板の線の左右を、線の長さのこの割合だけ広げた所までを見る
CLICK_NAMES = ["まな板の上面の 左のはし", "まな板の上面の 右のはし"]
# 奥行き（SideDepth）：n・f で覚える 2 か所の、台の左はしからの mm の目安。枠のいちばん下は、物のいちばんカメラ側（右はし）なので、
# 台の右はし 900 mm・電子レンジの側面 240 mm に、物の横幅のぶん（60 mm くらい）を足し引きした
NEAR_MM = 880
FAR_MM = 300
DEPTH_SECONDS = 1.0  # n・f を押してから、この秒数のあいだの枠の真ん中の値を覚える（ゆれをならす）
DEPTH_NAMES = {"near": "一番右（カメラのすぐ前）", "far": "電子レンジの側面"}


def save_config(path, key, value):
    """side_cam<名前>.json の 1 つの項目だけを書きかえる（まな板の線と奥行きを、別々に決めても消し合わない）"""
    data = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
    data[key] = value
    CONFIG_DIR.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")


class SideDepth:
    """
    真横のカメラで、物が台の左右（料理する人から見て）のどこにあるかを出す（2026-12-15）。
    カメラは台の右はし（コンロ側）から電子レンジのほうを見ているので、近い（右の）物ほど映像の下、
    電子レンジに近い物ほど映像の上に、小さく写る。
    同じ物を 2 か所に置いて覚える：near ＝一番右（映像の一番下）、far ＝電子レンジの側面。
    覚えるのは、枠のいちばん下（台に着いている所）の高さ y と、枠の高さ h（画素）。
    遠近：台に着いている所の高さは「y − 地平線」が、枠の高さは h が、どちらも距離に反比例する。
    2 か所の y と h から地平線と距離の比を出し、ほかの物の y から距離を出す（y だけで割り算すると、
    遠い所が縮んで写るぶん、まん中が大きくずれるため）。h が 2 か所でほとんど同じなど、計算できないときは y の割り算にする
    """

    def __init__(self, path, near_mm, far_mm):
        self.path = path
        self.near_mm, self.far_mm = near_mm, far_mm
        saved = json.loads(path.read_text(encoding="utf-8")).get("depth", {}) if path.exists() else {}
        self.near = saved.get("near")  # {"y": 画素, "h": 画素, "mm": 台の左はしからの mm（あれば、--near-mm より優先）}
        self.far = saved.get("far")
        # 覚えた所の mm（センターのカメラで読んで、ファイルに書いた値。12-15）があれば、それを使う
        if self.near and "mm" in self.near:
            self.near_mm = float(self.near["mm"])
        if self.far and "mm" in self.far:
            self.far_mm = float(self.far["mm"])

    def remember(self, which, y, h):
        setattr(self, which, {"y": float(y), "h": float(h)})  # 置き直したので、前の mm は使わない
        setattr(self, f"{which}_mm", NEAR_MM if which == "near" else FAR_MM)
        save_config(self.path, "depth", {"near": self.near, "far": self.far})

    @property
    def ready(self):
        return self.near is not None and self.far is not None and self.near["y"] - self.far["y"] > 5

    def horizon(self):
        """地平線の高さ（画素）。計算できなければ None"""
        (y1, h1), (y2, h2) = (self.near["y"], self.near["h"]), (self.far["y"], self.far["h"])
        if h1 <= h2 * 1.05:
            return None  # 大きさがほとんど変わらない（遠近がわからない）
        yh = (y1 * h2 - y2 * h1) / (h2 - h1)
        return yh if yh < y2 - 2 else None  # 地平線は、遠い所より上にあるはず

    def fraction(self, y):
        """台に着いている所の高さ y（画素）→ 0（一番右）〜 1（電子レンジの側面）。外は少しだけはみ出してよい"""
        if not self.ready:
            return None
        y1, y2 = self.near["y"], self.far["y"]
        yh = self.horizon()
        if yh is None:
            s = (y1 - y) / (y1 - y2)
        else:
            r = self.near["h"] / self.far["h"]  # 遠い所は近い所の r 倍の距離
            d = (y1 - yh) / max(y - yh, 1e-3)    # 近い所の距離を 1 とした距離
            s = (d - 1) / (r - 1)
        return float(min(max(s, -0.2), 1.2))

    def to_mm(self, s):
        """台の左はしからの mm（料理する人から見た横の位置。目安）"""
        return self.near_mm + s * (self.far_mm - self.near_mm)


class BoardLine:
    """まな板の上面の線（映像の 2 点）。窓でクリックして決め、camera/config/side_cam<名前>.json に覚える"""

    def __init__(self, name):
        self.path = CONFIG_DIR / f"side_cam{name}.json"
        self.points = None
        if self.path.exists():
            self.points = json.loads(self.path.read_text(encoding="utf-8")).get("board_line")

    def set(self, points):
        self.points = [list(map(float, p)) for p in points]
        save_config(self.path, "board_line", self.points)

    def tilt(self):
        """線の傾き（度。0 = 横にまっすぐ）"""
        (x1, y1), (x2, y2) = self.points
        return abs(np.degrees(np.arctan2(y2 - y1, x2 - x1 + 1e-6)))

    def too_steep(self):
        """線がななめすぎる（30 度より）か。真横から見ていないと、包丁の高さと奥・手前がまざって、振り下ろしがわからない"""
        t = self.tilt()
        return min(t, 180 - t) > 30

    def y_at(self, x):
        """線の、映像の横の位置 x での高さ（画素）"""
        (x1, y1), (x2, y2) = self.points
        if abs(x2 - x1) < 1e-6:
            return (y1 + y2) / 2
        return y1 + (y2 - y1) * (x - x1) / (x2 - x1)

    def covers(self, x):
        """横の位置 x が、線の左右の範囲（少し広げた所）の中か"""
        (x1, _), (x2, _) = self.points
        lo, hi = min(x1, x2), max(x1, x2)
        margin = (hi - lo) * SIDE_MARGIN
        return lo - margin <= x <= hi + margin


class SideSwing:
    """刃の下のはしの高さ（まな板の線から上へ、映像の高さに対する割合）から、振り下ろしを見つける"""

    def __init__(self):
        self.history = deque()  # (時刻, 高さ)
        self.last_fire = -1e9
        self.height = None
        self.above_vegetable_at = None  # 刃の下のはしが、野菜の上にあった最後の時刻（ゆっくり切ったのを見つけるため）

    def update(self, height, now, above_vegetable=False):
        """
        height：刃の下のはしの高さ（見えなければ None）。above_vegetable：刃が、横から見て重なった野菜の上にあるか。
        切った瞬間なら、わけ（"振り下ろし" か "ゆっくり切った"）を返す。でなければ None
        """
        self.height = height
        while self.history and now - self.history[0][0] > SWING_SECONDS:
            self.history.popleft()
        if above_vegetable:
            self.above_vegetable_at = now
        if height is None:
            return None
        fired = None
        if height <= TOUCH and now - self.last_fire >= COOLDOWN:
            # 振り上げた高さを最後に通ったのが、FALL_SECONDS 秒以内か。見失っていたあいだがあっても、前の記録で決める
            last_up = max((t for t, h in self.history if h >= UP), default=None)
            if last_up is not None and now - last_up <= FALL_SECONDS:
                fired = "振り下ろし"
            elif self.above_vegetable_at is not None and now - self.above_vegetable_at <= SLOW_CUT_SECONDS:
                fired = "ゆっくり切った"  # 野菜の上から、まな板まで下ろした
            if fired:
                self.last_fire = now
                self.history.clear()
                self.above_vegetable_at = None
        self.history.append((now, height))
        return fired


def main():
    ap = argparse.ArgumentParser(description="真横から見るカメラで、包丁の振り下ろしを見つけて swing を送る")
    ap.add_argument("--camera", default="4", help="カメラの番号か、映像の URL")
    ap.add_argument("--server", default=None, help="ws://host:port/camera（省略時はコンソールに出す）")
    ap.add_argument("--model", default=str(ROOT / "models" / "kitchen.onnx"))
    ap.add_argument("--conf", type=float, default=0.35)
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--snapshot", default=None, help="このフォルダに 1 秒ごとに窓の画像 side<名前>.jpg を保存する（確認用）")
    ap.add_argument("--no-hand", action="store_true", help="手を探さない")
    ap.add_argument("--near-mm", type=float, default=NEAR_MM, help="n で覚えた所（一番右）の、台の左はしからの mm（目安）")
    ap.add_argument("--far-mm", type=float, default=FAR_MM, help="f で覚えた所（電子レンジの側面）の、台の左はしからの mm（目安）")
    args = ap.parse_args()
    # Unity を見ているあいだ Windows が省エネで遅くしないように（センターが 1 秒に 7 回まで落ちた。12-15）
    from win_fast import keep_fast
    keep_fast()
    util.no_power_throttling()

    name = source_name(args.camera)
    cap = open_or_exit(args.camera, args.width, args.height)
    detector = OnnxDetector(args.model, args.conf)
    print("学習モデル:", list(detector.names.values()), detector.device)
    hands = None if args.no_hand else HandDetector()
    hand_list = []
    frame_index = 0
    sender = Sender(args.server, device="side")
    line = BoardLine(name)
    depth = SideDepth(line.path, args.near_mm, args.far_mm)
    measuring = {"which": None, "until": 0.0, "samples": [], "message": ""}  # n・f を押したあとの記録
    swing = SideSwing()
    window = f"side camera {name}"
    cv2.namedWindow(window)
    clicks = []
    clicking = {"on": False}

    def on_mouse(event, x, y, flags, _):
        if event == cv2.EVENT_LBUTTONDOWN and clicking["on"]:
            clicks.append((x, y))
            if len(clicks) == len(CLICK_NAMES):
                line.set(clicks)
                clicks.clear()
                clicking["on"] = False

    cv2.setMouseCallback(window, on_mouse)
    recent = deque(maxlen=4)
    fps, last_time, last_snapshot = 0.0, time.time(), 0.0
    while True:
        ok, frame = cap.read()
        if not ok:
            time.sleep(0.01)
            continue
        h, w = frame.shape[:2]
        now = time.time()
        found = detector(frame)
        frame_index += 1
        if hands and frame_index % 2 == 0:
            # 手は 2 回に 1 回、半分の大きさで見る（main.py と同じ。位置は元の大きさに直す）
            half = cv2.resize(frame, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
            hand_list = [((cx * 2, cy * 2), (x1 * 2, y1 * 2, x2 * 2, y2 * 2)) for (cx, cy), (x1, y1, x2, y2) in hands(half)]
        knives = [d for d in found if d.cls in KNIFE_NAMES]
        vegetables = [d for d in found if d.cls not in KNIFE_NAMES]
        knife = None
        height = None
        above_vegetable = False
        if line.points is not None:
            knives = [d for d in knives if line.covers((d.x1 + d.x2) / 2)]  # まな板の左右の範囲の外は見ない
            vegetables = [d for d in vegetables if line.covers((d.x1 + d.x2) / 2)]
            if knives:
                knife = max(knives, key=lambda d: d.conf)
                bottom_x, bottom_y = (knife.x1 + knife.x2) / 2, knife.y2  # 刃の下のはし（枠のいちばん下）
                height = (line.y_at(bottom_x) - bottom_y) / h
                # 刃が、横から見て重なった野菜の上（野菜の枠の上のはしより上）にあるか
                above_vegetable = any(min(knife.x2, v.x2) - max(knife.x1, v.x1) > 0 and bottom_y <= v.y1 + 0.02 * h
                                      for v in vegetables)
        else:
            vegetables = []
        # 奥行きを覚えている途中（n・f）：いちばん自信のある物の、枠のいちばん下と高さを集める
        if measuring["which"] is not None:
            if found:
                best = max(found, key=lambda d: d.conf)
                measuring["samples"].append((best.y2, best.y2 - best.y1))
            if now >= measuring["until"]:
                which = measuring["which"]
                if len(measuring["samples"]) >= 3:
                    ys, hs = zip(*measuring["samples"])
                    depth.remember(which, float(np.median(ys)), float(np.median(hs)))
                    measuring["message"] = f"{DEPTH_NAMES[which]} を覚えた（下のはし {np.median(ys):.0f}・高さ {np.median(hs):.0f} 画素）"
                else:
                    measuring["message"] = f"{DEPTH_NAMES[which]}：物が見つからなかった。置いてから、もう一度押して"
                print(measuring["message"], flush=True)
                measuring["which"] = None
        reason = swing.update(height, now, above_vegetable)
        if reason:
            sender.send({"event": "swing", "item": "knife"})
            recent.append(f"{time.strftime('%H:%M:%S')} swing（{reason}）")
            print("swing", reason, flush=True)

        # ---- 窓 ----
        view = frame.copy()
        if line.points is not None:
            (x1, y1), (x2, y2) = line.points
            cv2.line(view, (int(x1), int(y1)), (int(x2), int(y2)), (0, 200, 255), 2)
            for level, color in ((UP, (0, 255, 0)), (TOUCH, (0, 0, 255))):  # 振り上げ・当たった の高さ
                off = level * h
                cv2.line(view, (int(x1), int(y1 - off)), (int(x2), int(y2 - off)), color, 1)
        # 見つけた物は全部出す（まな板の範囲の外・線を決める前も）。振り下ろしに使う物（範囲の中）は太い枠
        for d in found:
            is_knife = d.cls in KNIFE_NAMES
            used = d is knife or (not is_knife and d in vegetables)
            color = ((255, 0, 255) if d is knife else (200, 120, 200)) if is_knife else (90, 220, 60)
            cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 3 if used else 1)
            s = depth.fraction(d.y2)
            where = "" if s is None else f"  {s * 100:.0f}% {depth.to_mm(s):.0f}mm"  # 一番右 0% 〜 電子レンジの側面 100%
            cv2.putText(view, f"{d.cls} {d.conf:.2f}{where}", (int(d.x1), max(14, int(d.y1) - 6)),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.6, color, 2)
        for which, color in (("near", (0, 165, 255)), ("far", (255, 128, 0))):  # 覚えた 2 か所の高さ（点線のかわりに細い線）
            if getattr(depth, which) is not None:
                yy = int(getattr(depth, which)["y"])
                cv2.line(view, (0, yy), (w - 1, yy), color, 1)
                cv2.putText(view, which, (w - 60, yy - 4), cv2.FONT_HERSHEY_SIMPLEX, 0.6, color, 2)
        for (cx, cy), (x1, y1, x2, y2) in hand_list:
            cv2.rectangle(view, (int(x1), int(y1)), (int(x2), int(y2)), (255, 255, 0), 2)
            cv2.circle(view, (int(cx), int(cy)), 8, (255, 255, 0), -1)
            cv2.putText(view, "hand", (int(x1), max(14, int(y1) - 6)), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 0), 2)
        for x, y in clicks:
            cv2.circle(view, (x, y), 6, (255, 0, 255), -1)
        fps = 0.9 * fps + 0.1 / max(now - last_time, 1e-3)
        last_time = now
        if clicking["on"]:
            step = f"→ クリック：{CLICK_NAMES[len(clicks)]}"
        elif line.points is None:
            step = "→ c を押して、まな板の上面の線を決める（左のはし → 右のはし）"
        elif line.too_steep():
            step = "線がななめすぎる：カメラをまな板と同じ高さで真横に置き、横にまっすぐ見える上面を c で引き直す"
        else:
            step = "準備できた：包丁を振り上げて、まな板まで振り下ろしてみて"
        n_veg = sum(1 for d in found if d.cls not in KNIFE_NAMES)
        hand_txt = "手: 探さない" if not hands else f"手: {'あり' if hand_list else 'なし'}"
        if measuring["which"] is not None:
            depth_txt = f"奥行き：{DEPTH_NAMES[measuring['which']]} を覚えている…（動かさないで）"
        elif depth.ready:
            depth_txt = f"奥行き：覚えた（{'遠近あり' if depth.horizon() is not None else '遠近なし＝上下の割り算'}）。枠の横に 一番右 0% 〜 電子レンジの側面 100%・台の左はしからの mm（目安）"
        else:
            missing = "・".join(f"{k}：{DEPTH_NAMES[k]}" for k in ("near", "far") if getattr(depth, k) is None)
            depth_txt = f"奥行き：同じ物を置いて覚える → {missing}"
        lines = [
            f"1 秒に {fps:.0f} 回   野菜: {n_veg} 個   {hand_txt}   包丁: {'見えている' if knife else '見えない'}   "
            f"高さ: {'-' if height is None else f'{height:.2f}'}（緑より上→赤より下で swing）   "
            f"{'野菜の上' if above_vegetable else ''}   "
            f"{'サーバー接続' if sender.connected else ('サーバー未接続' if args.server else 'サーバー無し')}",
            step,
            depth_txt,
            *([measuring["message"]] if measuring["message"] else []),
            *recent,
            "c: まな板の線を決める   n: 一番右を覚える   f: 電子レンジの側面を覚える   q: 終わる",
        ]
        view = draw_text_lines(view, lines, size=16, gap=4)
        cv2.imshow(window, view)
        if args.snapshot and now - last_snapshot > 1.0:
            last_snapshot = now
            Path(args.snapshot).mkdir(parents=True, exist_ok=True)
            cv2.imwrite(str(Path(args.snapshot) / f"side{name}.jpg"), view, [cv2.IMWRITE_JPEG_QUALITY, 80])
        key = cv2.waitKey(1) & 0xFF
        if key != 255:
            print(f"キー: {chr(key) if 32 < key < 127 else key}", flush=True)  # キーが窓に届いているか（12-15）
        # キーが窓に届かないとき（日本語入力がオンなど）のかわり：camera/captures/side<名前>_key.txt に n・f・c などの
        # 1 文字を書くと、そのキーを押したことにする（読んだら消す。main.py と同じ。12-15）
        key_file = ROOT / "camera" / "captures" / f"side{name}_key.txt"
        if key == 255 and key_file.exists():
            text = key_file.read_text(encoding="utf-8").strip()
            key_file.unlink()
            if text:
                key = ord(text[0])
                print(f"キー（ファイルから）: {text[0]}", flush=True)
        if key in (ord("q"), 27):
            break
        if key == ord("c"):
            clicks.clear()
            clicking["on"] = True
        if key in (ord("n"), ord("f")):
            measuring.update(which="near" if key == ord("n") else "far", until=now + DEPTH_SECONDS, samples=[], message="")

    cap.release()
    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
