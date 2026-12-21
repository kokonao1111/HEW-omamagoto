#!/usr/bin/env python3
"""カメラで見つけた野菜（ピーマン・ブロッコリー）を、Unity のコンロの上に出す（試し用。2026-11-24）。

しくみ:
  学習モデル（models/test_green.onnx：pepper・broccoli）で、映像の中の野菜を見つける（GPU があれば GPU）。
  2026-12-01：models/kitchen.onnx（にんじん・ピーマン・レタス・ブロッコリー・包丁）があれば、そちらを使う（包丁は items に入れない）。
  映像の中の位置を、コンロの天板の上の位置（u：左 0 → 右 1、v：手前 0 → 奥 1）に直して、今見えている物の一覧を送る:
    {"event": "items", "zone": "stove", "items": [{"item": "pepper", "x": 0.3, "y": 0.6}, ...]}
  送り先は ws://localhost:9000/camera（door_watch.py の「サーバーの代わり」が、Unity に配る）。
  なので、先に door_watch.py を動かしておく（扉を見ないなら door_watch.py --no-carrot でも何でもよい）。

映像とコンロの向き:
  本物のコンロはまだないので、はじめは映像全体をコンロの天板とみなす。
  カメラは台を横（上）から見ていて、映像の上が台の左はし（電子レンジのがわ）、映像の左が台の手前、映像の右が台の奥、とする。
  ちがっていたら、o（90 度回す）・m（裏返す）で合わせる。本物のコンロができたら、c で天板の 4 隅をクリックして合わせる。

使い方（Windows）:
  .venv\\Scripts\\python camera\\veg_watch.py --camera 2
  .venv\\Scripts\\python camera\\veg_watch.py --camera 0 --pan-sync  # サーバーと組み合わせて 1 台で追う

キー（窓で押す）:
  o : 向きを 90 度回す   m : 裏返す
  p : 今見えている野菜の所を、Unity のフライパンの真ん中にする（映像のはしは動かさずに、そこだけ合わせる）
  c : コンロの天板の 4 隅をクリック（左手前 → 右手前 → 右奥 → 左奥。左右・手前は台の前に立つ人から見た向き）
  r : 4 隅をやめて、映像全体に戻す
  q : 終わる
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import platform
import queue
import sys
import threading
import time
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from alignment import CameraAlignment, transform_points  # noqa: E402
from door_watch import draw_text_lines  # noqa: E402
import util  # noqa: E402
from onnx_detect import OnnxDetector  # noqa: E402
from pan_detect import PanFinder  # noqa: E402
from pan_yolo import YoloPanFinder, resolve_pan_model  # noqa: E402
from pan_sync import (PanTracker, best_per_kind, observation_frame, STOVE_X_MM,  # noqa: E402
                      STOVE_Y, STOVE_WIDTH, STOVE_DEPTH, TABLE_MM)
from pair_pan import supplement  # noqa: E402
from camera_source import open_or_exit  # noqa: E402
from color_check import Steady, keep_right_colors  # noqa: E402
from veg_orient import SteadyAngle, carrot_angle_sure  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
CONFIG_PATH = ROOT / "camera" / "config" / "veg_stove.json"
REFERENCE_PATH = ROOT / "camera" / "config" / "veg_stove_reference.png"  # 4 隅を決めたときの映像（カメラのずれを合わせる用）
FOLLOW_SECONDS = 2.0  # これだけおきに、カメラのずれを計算し直す
SNAPSHOT_PATH = ROOT / "camera" / "captures" / "veg_view.jpg"  # 今の画面（1 秒ごとに上書き。窓が見えないときに確かめる用）
RAW_SNAPSHOT_PATH = ROOT / "camera" / "captures" / "veg_raw.jpg"  # 同じときの元の映像
CORNER_NAMES = ["左手前", "右手前", "右奥", "左奥"]
# Unity のコンロ（KitchenLayout と同じ数字。2026-11-24 に実物の台に合わせた：1 口、台の手前から 20 mm の所から奥行き 300 mm。
# 12-15：Unity を本物の場所（手前から 8 mm・奥行き 240 mm）に直したのに、ここが前のままで、前後の動きが 2 割小さく出ていたので合わせた）
# Unity のフライパンの真ん中（コンロのあたりの位置。1 口なので左右の真ん中、奥行きの真ん中。StoveAreaToWorld と同じ決め方）
PAN_CENTER = (0.5, (STOVE_Y + STOVE_DEPTH / 2) / (STOVE_Y + STOVE_DEPTH))
# Unity のコンロの横幅とフライパンの半径（mm。KitchenLayout.StoveWidth・PanRadius と同じ）
PAN_RADIUS = 90
CARROT_FORGET_SECONDS = 1.0  # にんじんがこれだけ見えなければ、ならした向きを忘れる（12-15）
STOVE_TOP_MM = (STOVE_WIDTH, STOVE_DEPTH)  # 4 すみでかこんだコンロの天板の 横・奥行き（mm。table_layout.json のコンロ。向きの角度を出すのに使う。12-15）
# コンロのカメラが受け持つ範囲（Unity のコンロのあたりの u・v。コンロの前の台もふくむ）。
# u が -0.15 より小さい（コンロの左はしから 35 mm より左＝まな板のほう）物は、センターのカメラの受け持ち
STOVE_AREA_U = (-0.15, 1.15)
STOVE_AREA_V = (-0.05, 1.05)


def pan_relative_uv(point, pan, mapping):
    """
    見つけたフライパン（だ円）を目印にして、映像の点を Unity のコンロの位置 (u, v) にする（2026-12-01）。
    点を「フライパンの真ん中から、ふちを 1 とした位置」にしてから、Unity のフライパン（真ん中・半径 PAN_RADIUS）に当てはめる。
    コンロの 4 隅がずれていても（カメラを置き直した など）、フライパンの中の野菜は画面でもフライパンの中に出る。
    向き（映像の右・下が、コンロのどちらか）だけは、今の mapping（向き・4 隅）から決める
    """
    du, dv = pan_offset_uv(point, pan, mapping)
    return PAN_CENTER[0] + du, PAN_CENTER[1] + dv


def pan_offset_uv(point, pan, mapping):
    """フライパン中心からの相対位置。台の向きに合わせ、単位をコンロの u, v にそろえる。"""
    cx, cy = pan.center
    t = np.deg2rad(pan.angle)
    dx, dy = point[0] - cx, point[1] - cy
    # だ円の向きにそろえて、ふちが 1 になるように割り、元の向きに戻す（映像の向きのまま、フライパンのふち＝1）
    x = (dx * np.cos(t) + dy * np.sin(t)) / max(pan.axes[0] / 2, 1e-3)
    y = (-dx * np.sin(t) + dy * np.cos(t)) / max(pan.axes[1] / 2, 1e-3)
    nx, ny = x * np.cos(t) - y * np.sin(t), x * np.sin(t) + y * np.cos(t)
    # 映像の右・下が、コンロの上でどちら向きか（mapping を、フライパンの真ん中のまわりで少しだけ動かして調べる）
    step = 5.0
    u0, v0 = mapping.to_stove_raw((cx, cy))
    ux, vx = mapping.to_stove_raw((cx + step, cy))
    uy, vy = mapping.to_stove_raw((cx, cy + step))
    jacobian = np.array([[(ux - u0) * STOVE_WIDTH, (uy - u0) * STOVE_WIDTH],
                         [(vx - v0) * STOVE_DEPTH, (vy - v0) * STOVE_DEPTH]])
    # 向きだけを取り出す（大きさ・ゆがみは捨てる。回転と裏返しだけの 2x2）
    left, _, right = np.linalg.svd(jacobian)
    turn = left @ right
    ox, oy = turn @ np.array([nx, ny]) * PAN_RADIUS
    return float(ox / STOVE_WIDTH), float(oy / (STOVE_Y + STOVE_DEPTH))


COLORS = {"pepper": (40, 160, 40), "broccoli": (90, 230, 120), "carrot": (40, 140, 255), "lettuce": (120, 255, 160),
          "eggplant": (160, 50, 130), "onion": (170, 220, 240)}
KITCHEN_MODEL = ROOT / "models" / "kitchen.onnx"  # 包丁と野菜を 1 つで見るモデル（2026-12-01）。あればこれを使う
NOT_ITEMS = {"pan", "knife", "包丁", "野菜"}  # 野菜でないクラス（items に入れない）
DISPLAY_SCALE = 0.6


# ======================== 映像の位置 → コンロの上の位置 ========================
class StoveMapping:
    """映像の画素 → コンロの天板の上の位置（u, v。0〜1）。
    4 隅をクリックしてあればその四角を、なければ映像全体を天板とし、向き（orientation）で回す・裏返す。
    4 隅を決めたときの映像を覚えておき、カメラが動いたら 4 隅を自動でずらす（follow_camera）"""

    def __init__(self, frame_size, local_config=None, real_stove=False):
        self.width, self.height = frame_size
        self.config_path = local_config or CONFIG_PATH
        self.reference_path = (local_config.with_name(local_config.stem + "_reference.png")
                               if local_config else REFERENCE_PATH)
        # 4 すみでかこんだ本物のコンロの、台の上の 4 すみ（mm。左手前・右手前・右奥・左奥）。センターの位置合わせ（k）から（12-15）
        # 12-21：共通 ID（real_stove）でも使う。使わないと 4 すみを Unity のコンロ（230 × 240 mm）とみなして、
        # 位置が 1.5 倍に出て、センターと同じ野菜が 57〜128 mm ずれ、別の物（2 つ目）になった
        self.real_mm = load_real_stove_mm() if real_stove or not local_config else None
        self._unit_to_mm = None
        if self.real_mm is not None:
            self._unit_to_mm = cv2.getPerspectiveTransform(np.float32([[0, 0], [1, 0], [1, 1], [0, 1]]), np.float32(self.real_mm))
        # まな板の 4 すみ（mm。センターの位置合わせの board から）と、映像の上のまな板の 4 すみ（v でクリック）。
        # 12-21：カメラの向きを変えてまな板も映るようにしたら、コンロの 4 すみだけでは、まな板の上が 6〜9 cm ずれた
        # （コンロから遠いほど、クリックの小さなずれが大きくなる）→ コンロとまな板の 8 点で計算する
        self.board_mm = load_real_zone_mm("board") if self.real_mm is not None else None
        self.reference_board = None
        self.board = None
        self._pixel_to_mm = None  # (コンロとまな板の画素, 変換) 8 点のときだけ
        self.orientation = 1 if local_config else 0  # 0〜7（4 通りの回転 × 裏返すかどうか）
        self.reference_corners = None  # 4 隅を決めたときの [左手前, 右手前, 右奥, 左奥]（画素）
        self.corners = None  # 今のカメラの向きでの 4 隅（reference_corners をカメラのずれの分だけずらしたもの）
        self.anchor = None  # この位置（合わせる前の u, v）を、フライパンの真ん中に合わせる
        self.alignment = CameraAlignment()
        self.has_reference = False
        self.aligned_ok = False
        self.load()

    def follow_camera(self, frame):
        """今の映像と、4 隅を決めたときの映像を見比べて、4 隅をずらす。
        4 隅を決めたときの映像がまだなければ（前の版で決めた 4 隅など）、今の映像を覚える"""
        if self.reference_corners is None:
            return
        if not self.has_reference:
            self._remember_reference(frame)
            return
        transform = self.alignment.find(frame)
        self.aligned_ok = transform is not None
        if transform is not None:
            self.corners = transform_points(self.reference_corners, transform)
            if self.reference_board is not None:
                self.board = transform_points(self.reference_board, transform)

    def _remember_reference(self, frame):
        self.reference_path.parent.mkdir(parents=True, exist_ok=True)
        cv2.imwrite(str(self.reference_path), frame)
        self.alignment.set_reference(frame)
        self.has_reference = True

    def to_stove(self, point):
        """映像の画素 → Unity に送る位置 (u, v)。
        u：コンロの左 0 → 右 1。v：台のいちばん手前 0 → コンロの奥 1（Unity の StoveAreaToWorld と同じ決め方）。
        4 隅をクリックしてあれば、その四角をコンロの天板とし、四角より手前は台の上になる。
        フライパンの真ん中に合わせた所があれば、そこがフライパンの真ん中に来るようにゆがめる"""
        u, v = self.to_stove_raw(point)
        if self.corners is not None and self._unit_to_mm is not None:
            # 12-15：4 すみは本物のコンロ（横 155・奥行き 170 mm くらい）をかこんでいるのに、Unity のガスコンロ（230 × 240 mm）として
            # 計算していて、動きが 1.5 倍に出て、場所も数 cm ずれた → 台の上の mm にしてから、Unity の u・v にする
            x, y = self.to_mm(point)
            u, v = (x - STOVE_X_MM) / STOVE_WIDTH, y / (STOVE_Y + STOVE_DEPTH)
        elif self.corners is not None:
            v = (STOVE_Y + v * STOVE_DEPTH) / (STOVE_Y + STOVE_DEPTH)  # 天板の上（0〜1）→ 台の手前からの位置
        if self.anchor is None:
            return u, v
        return bend(u, self.anchor[0], PAN_CENTER[0]), bend(v, self.anchor[1], PAN_CENTER[1])

    def to_mm(self, point):
        """映像の画素 → 台の上の (x mm, y mm)（台の左手前が原点。x 右・y 奥）。本物のコンロの mm がなければ、天板 230 × 240 mm とみなす"""
        transform = self._eight_point_transform()
        if transform is not None:
            x, y = cv2.perspectiveTransform(np.float32([[point]]), transform)[0][0]
            return float(x), float(y)
        a, b = self.to_stove_raw(point)
        if self._unit_to_mm is None:
            return STOVE_X_MM + a * STOVE_TOP_MM[0], STOVE_Y + b * STOVE_TOP_MM[1]
        x, y = cv2.perspectiveTransform(np.float32([[[a, b]]]), self._unit_to_mm)[0][0]
        return float(x), float(y)

    def _eight_point_transform(self):
        """コンロとまな板の 8 点から、画素 → 台の mm の変換（まな板をクリックしていなければ None）。4 すみが動いたときだけ作り直す"""
        if self.corners is None or self.board is None or self.board_mm is None or self.real_mm is None:
            return None
        pixels = [tuple(p) for p in list(self.corners) + list(self.board)]
        if self._pixel_to_mm is None or self._pixel_to_mm[0] != pixels:
            transform, _ = cv2.findHomography(np.float32(pixels), np.float32(self.real_mm + self.board_mm))
            self._pixel_to_mm = (pixels, transform)
        return self._pixel_to_mm[1]

    def set_board(self, board, frame=None):
        """まな板の 4 すみ（左手前・右手前・右奥・左奥の画素）を決める。frame を渡すと、今の映像を基準にし直す"""
        if frame is not None:
            self.reference_corners = [list(p) for p in self.corners]  # 基準の映像を今のにするので、コンロの 4 すみも今の位置に
            self._remember_reference(frame)
        self.reference_board = self.board = board
        self.save()

    def set_anchor(self, raw_point):
        """今の位置（合わせる前の u, v）を、フライパンの真ん中にする"""
        self.anchor = [float(raw_point[0]), float(raw_point[1])]
        self.save()

    def to_stove_raw(self, point):
        """映像の画素 → (u, v)（フライパンに合わせる前）。4 隅があれば天板の上の位置（外なら 0〜1 からはみ出す）、なければ映像全体での位置"""
        if self.corners is not None:
            transform = cv2.getPerspectiveTransform(np.float32(self.corners), np.float32([[0, 0], [1, 0], [1, 1], [0, 1]]))
            u, v = cv2.perspectiveTransform(np.float32([[point]]), transform)[0][0]
            return float(u), float(v)
        a, b = point[0] / self.width, point[1] / self.height  # 映像の左 0 → 右 1、上 0 → 下 1
        return self._orient(a, b)

    def _orient(self, a, b):
        """映像全体のときの向き。はじめ（0）は「映像の上 = 台の左（電子レンジのがわ）、映像の左 = 台の手前、映像の右 = 台の奥」
        （カメラ 2 は台を横（上）から見ている。2026-11-24 にユーザーに確かめた）"""
        u, v = b, a
        for _ in range(self.orientation % 4):
            u, v = v, 1 - u  # 90 度回す
        if self.orientation >= 4:
            u = 1 - u  # 左右を裏返す
        return u, v

    def corner_pixels(self):
        """天板の 4 隅（左手前・右手前・右奥・左奥）が、映像のどこに来るか（線を描く用）"""
        if self.corners is not None:
            return [tuple(map(int, c)) for c in self.corners]
        # 映像の四隅が、天板のどの角にあたるかを調べて並べる
        image_corners = [(0, 0), (self.width - 1, 0), (self.width - 1, self.height - 1), (0, self.height - 1)]
        by_stove = {}
        for x, y in image_corners:
            u, v = self.to_stove_raw((x, y))
            by_stove[(round(u), round(v))] = (x, y)
        return [by_stove[(0, 0)], by_stove[(1, 0)], by_stove[(1, 1)], by_stove[(0, 1)]]

    def rotate(self):
        self.orientation = (self.orientation // 4) * 4 + (self.orientation + 1) % 4
        self.save()

    def mirror(self):
        self.orientation = (self.orientation + 4) % 8
        self.save()

    def set_corners(self, corners, frame=None):
        """4 隅を決める（None なら映像全体に戻す）。frame を渡すと、その映像を「4 隅を決めたときの映像」として覚える"""
        self.reference_corners = corners
        self.corners = corners
        if corners is None:
            self.reference_board = self.board = None
        elif frame is not None:
            if self.board is not None:
                self.reference_board = [list(p) for p in self.board]  # 基準の映像を今のにするので、まな板も今の位置に
            self._remember_reference(frame)
        self.save()

    def save(self):
        self.config_path.parent.mkdir(parents=True, exist_ok=True)
        data = {"orientation": self.orientation, "corners": self.reference_corners, "anchor": self.anchor,
                "board": self.reference_board}
        self.config_path.write_text(json.dumps(data, indent=2), encoding="utf-8")

    def load(self):
        if self.config_path.exists():
            data = json.loads(self.config_path.read_text(encoding="utf-8"))
            self.orientation = data.get("orientation", 0)
            self.reference_corners = self.corners = data.get("corners")
            self.reference_board = self.board = data.get("board")
            self.anchor = data.get("anchor")
        if self.reference_path.exists() and self.reference_corners is not None:
            self.alignment.set_reference(cv2.imread(str(self.reference_path)))
            self.has_reference = True


def load_real_stove_mm():
    """
    本物のコンロの 4 すみ（台の上の mm。左手前・右手前・右奥・左奥）を、センターの位置合わせ（calib_cam4.json の k ＝ "pan"）から出す（12-15）。
    センターを合わせ直せば、こちらもいっしょに変わる。読めなければ None
    """
    return load_real_zone_mm("pan")


def load_real_zone_mm(zone):
    """センターの位置合わせ（calib_cam4.json）の場所 zone（"pan" ＝ コンロ・"board" ＝ まな板）の 4 すみを、
    台の上の mm（左手前・右手前・右奥・左奥）で返す。読めなければ None"""
    path = ROOT / "camera" / "config" / "calib_cam4.json"
    try:
        from calibration import Calibration
        data = json.loads(path.read_text(encoding="utf-8"))
        calib = Calibration(path, tuple(data.get("frame", [640, 360])))
        if not calib.has_table or zone not in data.get("zones", {}):
            return None
        points = sorted((calib.to_table(p) for p in data["zones"][zone]), key=lambda p: p[1])
    except Exception as error:  # noqa: BLE001
        print(f"{zone} の mm を読めません（センターの位置合わせ）:", error)
        return None
    front = sorted(points[:2], key=lambda p: p[0])
    back = sorted(points[2:], key=lambda p: p[0])
    corners = [front[0], front[1], back[1], back[0]]
    print(f"本物の {zone} の 4 すみ（mm。センターの位置合わせから）:", [[round(float(c)) for c in p] for p in corners])
    return [[float(c) for c in p] for p in corners]


def bend(value, source, target):
    """0〜1 の値を、両はし（0 と 1）は動かさずに、source が target に来るようにゆがめる（折れ線）"""
    source = min(max(source, 0.01), 0.99)
    if value <= source:
        return value / source * target
    return target + (value - source) / (1 - source) * (1 - target)


# ======================== 送る ========================
class CameraSender:
    """ws://localhost:9000/camera につないで、イベントを送る。切れたらつなぎ直す。別のスレッドで動く"""

    def __init__(self, url):
        self.url = url
        self.queue = queue.Queue(maxsize=1)  # 古いものはためない（いちばん新しい一覧だけ送ればよい）
        self.connected = False
        threading.Thread(target=self._run, daemon=True).start()

    def send(self, body):
        try:
            self.queue.get_nowait()
        except queue.Empty:
            pass
        self.queue.put(body)

    def _run(self):
        from websockets.sync.client import connect

        seq = 0
        while True:
            try:
                with connect(self.url) as connection:
                    self.connected = True
                    while True:
                        body = self.queue.get()
                        seq += 1
                        connection.send(json.dumps({"device": "veg-test", "ts": int(time.time() * 1000), "seq": seq, **body}))
            except Exception:  # noqa: BLE001  つながらない・切れた → 少し待ってつなぎ直す
                self.connected = False
                time.sleep(1)


# ======================== カメラの映像 ========================
class FrameGrabber:
    """カメラの映像を、別のスレッドでずっと読み続ける。いつでもいちばん新しい 1 枚がもらえる。
    映像を待つ時間（1 枚 33 ms）と、学習モデルの時間を重ねられるので、1 秒に見つけられる回数が増える"""

    def __init__(self, cap):
        self.cap = cap
        self.frame = None
        self.number = 0  # 何枚目か（新しい映像が来たかを見分ける）
        self.lock = threading.Lock()
        self.new_frame = threading.Event()
        self.stopping = threading.Event()
        self.worker = threading.Thread(target=self._run, daemon=True)
        self.worker.start()

    def close(self):
        # 読み取り中に別スレッドから release すると DirectShow が落ちることがある。
        self.stopping.set()
        self.worker.join(timeout=2)
        if not self.worker.is_alive():
            self.cap.release()

    def _run(self):
        while not self.stopping.is_set():
            ok, frame = self.cap.read()
            if not ok:
                time.sleep(0.005)
                continue
            with self.lock:
                self.captured_at = time.time_ns() // 1_000_000
                self.frame = frame
                self.number += 1
            self.new_frame.set()

    def next(self, last_number):
        """last_number より新しい映像が来るまで待って、(映像, 何枚目か, 取得時刻ms) を返す"""
        deadline = time.monotonic() + 5
        while True:
            if time.monotonic() > deadline or not self.worker.is_alive():
                self.close()
                raise SystemExit("カメラから映像が届きません。接続と使用中のアプリを確認してください。")
            with self.lock:
                if self.number != last_number and self.frame is not None:
                    return self.frame, self.number, self.captured_at
                self.new_frame.clear()
            self.new_frame.wait(0.1)


def follow_in_background(mapping, frame, busy):
    """カメラのずれ合わせ（少し重い）を、別のスレッドでする。前の計算が終わっていなければ、何もしない"""
    if busy.is_set():
        return
    busy.set()

    def run():
        try:
            mapping.follow_camera(frame)
        finally:
            busy.clear()

    threading.Thread(target=run, daemon=True).start()


# ======================== 画面 ========================
def open_camera(source, width, height):
    """カメラ（番号）・URL を開く（Windows・Mac のどちらでも。camera_source.py。2026-12-01）"""
    return open_or_exit(source, width, height)


def follow_status(mapping):
    """カメラのずれを合わせられているかを 1 行で出す"""
    if mapping.reference_corners is None:
        return "コンロ：映像全体（4 隅は決めていない）"
    if mapping.aligned_ok:
        return f"コンロの 4 隅：カメラのずれに合わせた（目印 {mapping.alignment.matches} 点）"
    return f"コンロの 4 隅：合わせられない（目印 {mapping.alignment.matches} 点。前の位置のまま）"


def draw(frame, detections, items, mapping, sender, clicks, clicking, fps, pan=None, seen=(), pan_mode="OpenCV"):
    view = frame.copy()
    corners = mapping.corner_pixels()
    cv2.polylines(view, [np.int32(corners)], True, (0, 200, 255), 2)
    if mapping.board is not None:
        cv2.polylines(view, [np.int32(mapping.board)], True, (90, 220, 90), 2)  # まな板の 4 すみ（12-21）
    PanFinder.draw(view, pan, color=(100, 235, 105) if pan_mode == "YOLO" else (0, 140, 255))
    cv2.circle(view, corners[0], 14, (0, 0, 255), 3)  # 左手前の角
    # Unity へ送らない物（包丁・コンロのあたりの外の野菜）も、見つけた物は細い枠で出す（12-15）
    for d in seen:
        if any(d is k for k in detections):
            continue
        color = COLORS.get(d.cls, (255, 0, 255))
        cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 1)
        cv2.putText(view, f"{d.cls} {d.conf:.2f}", (int(d.x1), max(20, int(d.y1) - 8)), cv2.FONT_HERSHEY_SIMPLEX, 0.7, color, 2)
    for d, item in zip(detections, items):
        label = f"#{item['trackId']} " if 'trackId' in item else ""
        if item.get("inPan"):
            label += "IN "
            cv2.line(view, tuple(map(int, pan.center)), tuple(map(int, d.center)), (60, 210, 255), 2)
        color = COLORS.get(d.cls, (255, 255, 255))
        cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 3)
        score = f"{d.conf:.2f}" if d.conf else "color"
        cv2.putText(view, f"{d.cls} {label}{score} ({item['x']:.2f},{item['y']:.2f})", (int(d.x1), max(20, int(d.y1) - 8)),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.8, color, 2)
    for point in clicks:
        cv2.circle(view, tuple(point), 8, (255, 0, 255), -1)
    view = cv2.resize(view, None, fx=DISPLAY_SCALE, fy=DISPLAY_SCALE, interpolation=cv2.INTER_AREA)
    if clicking:
        target = "まな板" if clicking == "board" else "コンロの天板"
        guide = f"クリック：{target}の「{CORNER_NAMES[len(clicks)]}」（左右・手前は台の前に立つ人から見た向き）"
    else:
        board_key = "  v: まな板の 4 隅" if mapping.board_mm is not None else ""
        guide = f"o: 回す  m: 裏返す  p: 今の野菜の所をフライパンの真ん中に  c: 4 隅をクリック{board_key}  r: 映像全体  q: 終わる"
    lines = [
        f"見えている野菜: {len(items)} 個   フライパン ({pan_mode}): {'見えている' if pan else '見えない'}   1 秒に {fps:.0f} 回   Unity へ: {'つながっている' if sender.connected else 'サーバーを待っています'}",
        follow_status(mapping),
        guide,
    ]
    return draw_text_lines(view, lines, size=16, gap=4)  # 文字はまとめて 1 回で描く（1 行ずつだと遅い）


def main():
    ap = argparse.ArgumentParser(description="カメラで見つけたピーマン・ブロッコリーを、Unity のコンロの上に出す（試し用）")
    ap.add_argument("--camera", default="2", help="カメラの番号か、映像の URL")
    # 12-15：ふだんはフライパンを目印にしない（4 すみだけで位置を決める）。フライパンをときどきまちがった黒い所に見つけ、
    # そのたびに、にんじんが コンロの左はし (0.0) まで飛んで、すべるようにもどってカクカクした（2 秒に 1 回くらい）。
    # 4 すみからの位置とフライパンを目印にした位置は、2 cm くらいしかちがわなかった
    ap.add_argument("--pan-anchor", action="store_true",
                    help="フライパンを目印にして位置を決める（コンロの 4 すみがずれているとき用。フライパンを見まちがえると位置が飛ぶ）")
    ap.add_argument("--no-pan-anchor", action="store_true", help="（前の指定。今はこれがふつう）")
    ap.add_argument("--model", default=str(KITCHEN_MODEL if KITCHEN_MODEL.exists() else ROOT / "models" / "test_green.onnx"))
    ap.add_argument("--conf", type=float, default=0.4)
    ap.add_argument("--shared-ids", action="store_true", help="Go サーバーでセンターと野菜の ID を共有する（--pan-sync を含む）")
    ap.add_argument("--pan-sync", action="store_true", help="フライパンと複数の野菜を同時に追う。初回は映像全体、画像の自動保存なし")
    ap.add_argument("--pan-model", help="本体専用ONNXのパス。--pan-sync は最新の pan_日時.onnx を自動選択。opencv で従来方式")
    ap.add_argument("--pan-conf", type=float, default=0.4, help="フライパン専用YOLOの信頼度の下限")
    ap.add_argument("--calib", type=Path, help="--pan-sync 用にこのカメラだけの設定を保存する場所")
    ap.add_argument("--per-kind", type=int, help="種類ごとの上限（0 は制限なし。通常 1、--pan-sync では 0）")
    ap.add_argument("--server", default="ws://localhost:9000/camera")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    args = ap.parse_args()
    if args.shared_ids:
        args.pan_sync = True
    if not 0 < args.pan_conf <= 1:
        ap.error("--pan-conf は 0 より大きく 1 以下")
    if args.per_kind is None:
        args.per_kind = 0 if args.pan_sync else 1
    if args.per_kind < 0:
        ap.error("--per-kind は 0 以上")
    if args.calib and not args.pan_sync:
        ap.error("--calib は --pan-sync で使います")
    if args.pan_sync and args.pan_anchor:
        ap.error("--pan-anchor は固定中心用です。--pan-sync だけを指定してください")
    # Unity を見ているあいだ Windows が省エネで遅くしないように（センターが 1 秒に 7 回まで落ちた。12-15）
    from win_fast import keep_fast
    keep_fast()
    util.no_power_throttling()  # 窓が前に出ていなくても、おそくしない

    pan_path = resolve_pan_model(ROOT / "models", args.pan_model, args.pan_sync)
    detector = OnnxDetector(args.model, args.conf, cpu_threads=4 if pan_path else None)
    print("学習モデル:", list(detector.names.values()), detector.device)
    if pan_path is not None:
        pan_finder = YoloPanFinder.load(pan_path, args.pan_conf)
        print("フライパン専用YOLO:", pan_path.name, pan_finder.detector.device, flush=True)
    else:
        pan_finder = PanFinder(robust=True, smooth=0 if args.pan_sync else 0.5,
                               hold_seconds=0.25 if args.pan_sync else 0.5, check_rim=args.pan_sync,
                               min_area=0.035 if args.pan_sync else 0.01)
        print("フライパン: OpenCV", flush=True)
    cap = open_camera(args.camera, args.width, args.height)
    config = None
    if args.pan_sync:
        from camera_source import source_name
        config = args.calib or SNAPSHOT_PATH.parent / f"stove_cam{source_name(args.camera)}.json"
    mapping = StoveMapping((int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)) or args.width,
                            int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT)) or args.height), config,
                           real_stove=args.shared_ids)  # 共通 ID は台の本物の mm で（12-21）
    if args.shared_ids:
        mapping.anchor = None  # 共通座標に固定中心への補正は使わない
        if mapping.corners is None:
            print("共通 ID: コンロの位置合わせが未設定です。C で天板の 4 隅を指定してください。")
    tracker = PanTracker(shared=args.shared_ids) if args.pan_sync else None
    pair_mode = tracker is not None and set(detector.names.values()) == {"eggplant", "onion"}
    carrot_steady = SteadyAngle()  # にんじんの向きをならす（センターと同じ。12-15）
    carrot_seen_at = 0.0
    steady = Steady(frames=2)  # 野菜は、続けて 2 回見えたときだけ使う（一瞬だけのまちがいを捨てる）
    sender = CameraSender(args.server)

    window = f"vegetable camera {args.camera}"
    cv2.namedWindow(window)
    if tracker and platform.system() == "Windows":
        # 前の起動で最小化されていても、映像の表示領域を作り直す。
        import ctypes
        user = ctypes.windll.user32
        hwnd = user.FindWindowW(None, window)
        if hwnd:
            user.ShowWindow(hwnd, 9)
    clicks = []
    # c（コンロ）・v（まな板）を押して、4 隅をクリックしている途中か
    clicking = {"on": False, "what": "stove"}

    def on_mouse(event, x, y, flags, _):
        if event == cv2.EVENT_LBUTTONDOWN and clicking["on"]:
            clicks.append([int(x / DISPLAY_SCALE), int(y / DISPLAY_SCALE)])  # 窓は縮めて出しているので、元の大きさに直す
            if len(clicks) == 4:
                points = [list(c) for c in clicks]
                if clicking["what"] == "board":
                    mapping.set_board(points, latest["frame"])
                else:
                    mapping.set_corners(points, latest["frame"])  # 今の映像も覚える（カメラのずれを合わせる用）
                clicks.clear()
                clicking["on"] = False

    cv2.setMouseCallback(window, on_mouse)
    last_snapshot = last_follow = 0.0
    latest = {"frame": None}
    grabber = FrameGrabber(cap)
    pan_worker = ThreadPoolExecutor(max_workers=1) if pan_path else None
    frame_number = 0
    following = threading.Event()  # カメラのずれ合わせを計算している途中か
    fps, last_time = 0.0, time.time()

    while True:
        frame, frame_number, captured_at = grabber.next(frame_number)  # 新しい映像が来るまで待つ（読み込みは別のスレッド）
        latest["frame"] = frame
        # 起動したとき（カメラが落ち着いてから）と、そのあと 2 秒ごとに、カメラのずれを合わせて 4 隅をずらす（別のスレッドで）
        if frame_number >= 15 and time.time() - last_follow > FOLLOW_SECONDS:
            follow_in_background(mapping, frame, following)
            last_follow = time.time()
        # 色が合わない枠は捨てる（フライパンの持ち手を一瞬ピーマンとまちがえた。12-01）
        # 必ず同じ撮影フレームを使い、両方の処理がそろってから1つの items にする。
        pan_job = pan_worker.submit(pan_finder, frame) if pan_worker else None
        seen = keep_right_colors(frame, detector(frame))
        if tracker is None:
            seen = steady(seen)  # 見つけた物 全部（包丁も。画面に出すだけ。12-15）
        detections = [d for d in seen if d.cls not in NOT_ITEMS]
        if not pair_mode:
            detections = best_per_kind(detections, args.per_kind, multi=bool(tracker))
        if pan_job is not None:
            pan = pan_job.result()
            pan_mode = "YOLO 保持" if pan_finder.held else "YOLO"
        else:
            pan = pan_finder(frame, exclude=[(d.x1, d.y1, d.x2, d.y2) for d in detections])
            pan_mode = "OpenCV"
        if tracker is not None:
            if pair_mode:
                detections = best_per_kind(supplement(frame, pan, detections, include_outside=True),
                                           args.per_kind, multi=True)
                seen = detections  # 補正前のフライパン大の野菜枠は重ね描きしない
            detections, items, sent = tracker.update(frame, detections, pan, mapping, pan_offset_uv, captured_at / 1000)
        else:
            items = []
            kept = []
            carrot_angled = False  # この回、にんじんの向きをもう測ったか（いちばん自信のある 1 本だけ。best_per_kind は自信の高い順）
            if any(d.cls == "carrot" for d in detections):
                carrot_seen_at = time.time()
            elif time.time() - carrot_seen_at > CARROT_FORGET_SECONDS:
                carrot_steady.reset()  # しばらく見えなければ、前の向きを忘れる（次のにんじんは、その向きから）
            for d in detections:
                # フライパンが見えていれば、フライパンを目印にする（フライパンの中の野菜は、画面でもフライパンの中に出る。12-01）
                u, v = pan_relative_uv(d.center, pan, mapping) if pan is not None and args.pan_anchor else mapping.to_stove(d.center)
                # コンロのあたり（コンロの前の台もふくむ）の野菜だけを送る。まな板のほうに寄った物は、センターのカメラ（main.py）の受け持ち
                # （送ると、同じ野菜が Unity のまな板とコンロの両方に出た。12-01）。はじめフライパンの中だけにしたら、コンロの前に置いた野菜が出なかった
                # フライパンがないときも同じ範囲で判定する（前はフライパンが見えるときだけで、映像の上のはしに写った
                # まな板のにんじんを、コンロの手前に送っていた。12-15）。4 隅がなければ u・v は 0〜1 なので、いつも範囲の中
                # 範囲は、いつもコンロの 4 すみからの位置で見る（フライパンを目印にした位置は、フライパンから遠い所でずれて、
                # まな板のにんじんを「コンロの奥 (0.64, 0.82)」として送っていた。12-15）
                au, av = mapping.to_stove(d.center)
                if not (STOVE_AREA_U[0] <= au <= STOVE_AREA_U[1] and STOVE_AREA_V[0] <= av <= STOVE_AREA_V[1]):
                    continue
                kept.append(d)
                item = {"item": d.cls, "x": round(min(max(u, 0.0), 1.0), 3), "y": round(min(max(v, 0.0), 1.0), 3)}
                # 向き（12-15。にんじん）：コンロの天板の上の mm にして角度を出す（天板は台と同じ向き）。
                # センターと同じく SteadyAngle でならす（毎回の向きをそのまま送ると、ゆれて、ときどき 180 度ひっくり返った）。
                # 葉っぱが見えないときも、体の細長い向き（前に近いほう）で続ける。にんじんは 1 本ぶんだけならす（いちばん自信のある物）
                if d.cls == "carrot" and mapping.corners is not None and not carrot_angled:
                    measured = carrot_angle_sure(frame, (d.x1, d.y1, d.x2, d.y2), mapping.to_mm)
                    if measured is not None:
                        carrot_steady.update(measured[0], sure=measured[1])
                    if carrot_steady.value is not None:
                        item["rot"] = round(float(carrot_steady.value), 1)
                    carrot_angled = True
                items.append(item)
            detections = kept
            # 本物のフライパンも送る（12-15）。Unity は、これが来ているあいだだけフライパンを出す（置いていないのに出ていた）。
            # 画面の「見えている野菜」の数には入れない。
            # Unity はこの位置へフライパンを動かす（12-15）ので、コンロの外（台の上でこのカメラに見える所）でも送り、0〜1 に寄せない。
            # 台の外（床・人の服など）の黒い物は送らない
            sent = list(items)
            if pan is not None:
                pu, pv = mapping.to_stove(pan.center)
                px, py = STOVE_X_MM + pu * STOVE_WIDTH, pv * (STOVE_Y + STOVE_DEPTH)
                if 0 <= px <= TABLE_MM[0] and 0 <= py <= TABLE_MM[1]:
                    sent.append({"item": "pan", "x": round(pu, 3), "y": round(pv, 3)})
        if args.shared_ids:
            # labels と同じく今回見えた物だけ送る。見失い中の保持は Go が行う。
            sender.send(observation_frame("stove", captured_at, mapping, detections, items, pan,
                                          pan_held=getattr(pan_finder, "held", False)))
        else:
            sender.send({"event": "items", "zone": "stove", "items": sent})

        now = time.time()
        fps = 0.9 * fps + 0.1 / max(now - last_time, 1e-3)
        last_time = now
        view = draw(frame, detections, items, mapping, sender, clicks, clicking["what"] if clicking["on"] else None,
                    fps, pan, seen, pan_mode)
        cv2.imshow(window, view)
        if not args.pan_sync and time.time() - last_snapshot > 1.0:
            SNAPSHOT_PATH.parent.mkdir(parents=True, exist_ok=True)
            cv2.imwrite(str(SNAPSHOT_PATH), view)
            cv2.imwrite(str(RAW_SNAPSHOT_PATH), frame)  # 線や文字のない元の映像（フライパンの見つけ方を調べる用。12-15）
            last_snapshot = time.time()

        key = cv2.waitKey(1) & 0xFF
        if key in (ord("q"), 27) or (platform.system() == "Windows" and cv2.getWindowProperty(window, cv2.WND_PROP_VISIBLE) < 1):
            break
        if key == ord("o"):
            mapping.rotate()
        if key == ord("m"):
            mapping.mirror()
        if key == ord("c"):
            clicks.clear()
            clicking.update(on=True, what="stove")
        if key == ord("v") and mapping.board_mm is not None and mapping.corners is not None:
            clicks.clear()
            clicking.update(on=True, what="board")  # まな板の 4 すみ（コンロから遠い所も正確にする。12-21）
        if key == ord("r"):
            mapping.set_corners(None)
        if key == ord("p") and detections and not args.shared_ids:
            # 今見えている野菜の真ん中を、Unity のフライパンの真ん中にする
            raw = [mapping.to_stove_raw(d.center) for d in detections]
            mapping.set_anchor(np.mean(raw, axis=0))
            print("フライパンの真ん中に合わせた:", np.round(mapping.anchor, 3))

    if pan_worker:
        pan_worker.shutdown()
    grabber.close()
    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
