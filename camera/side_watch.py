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
このカメラを使うときは、上から見るカメラ（main.py）の振り下ろしは止める（main.py --no-swing。2 回数えないように）。
tools/start_cameras.ps1 -Side 4（Mac は start_cameras.sh --side 4）で、両方そうなる。

使い方:
  .venv\\Scripts\\python camera\\side_watch.py --camera 4 --server ws://localhost:9000/camera
キー:
  c : まな板の上面の線を決める（左のはし → 右のはし の 2 点をクリック）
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


class BoardLine:
    """まな板の上面の線（映像の 2 点）。窓でクリックして決め、camera/config/side_cam<名前>.json に覚える"""

    def __init__(self, name):
        self.path = CONFIG_DIR / f"side_cam{name}.json"
        self.points = None
        if self.path.exists():
            self.points = json.loads(self.path.read_text(encoding="utf-8")).get("board_line")

    def set(self, points):
        self.points = [list(map(float, p)) for p in points]
        CONFIG_DIR.mkdir(parents=True, exist_ok=True)
        self.path.write_text(json.dumps({"board_line": self.points}, ensure_ascii=False, indent=2), encoding="utf-8")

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
    args = ap.parse_args()
    util.no_power_throttling()

    name = source_name(args.camera)
    cap = open_or_exit(args.camera, args.width, args.height)
    detector = OnnxDetector(args.model, args.conf)
    print("学習モデル:", list(detector.names.values()), detector.device)
    sender = Sender(args.server, device="side")
    line = BoardLine(name)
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
        for d in knives:
            color = (255, 0, 255) if d is knife else (128, 128, 128)
            cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 2)
        for d in vegetables:
            cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), (90, 220, 60), 1)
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
        lines = [
            f"1 秒に {fps:.0f} 回   包丁: {'見えている' if knife else '見えない'}   "
            f"高さ: {'-' if height is None else f'{height:.2f}'}（緑より上→赤より下で swing）   "
            f"{'野菜の上' if above_vegetable else ''}   "
            f"{'サーバー接続' if sender.connected else ('サーバー未接続' if args.server else 'サーバー無し')}",
            step,
            *recent,
            "c: まな板の線を決める   q: 終わる",
        ]
        view = draw_text_lines(view, lines, size=16, gap=4)
        cv2.imshow(window, view)
        if args.snapshot and now - last_snapshot > 1.0:
            last_snapshot = now
            Path(args.snapshot).mkdir(parents=True, exist_ok=True)
            cv2.imwrite(str(Path(args.snapshot) / f"side{name}.jpg"), view, [cv2.IMWRITE_JPEG_QUALITY, 80])
        key = cv2.waitKey(1) & 0xFF
        if key in (ord("q"), 27):
            break
        if key == ord("c"):
            clicks.clear()
            clicking["on"] = True

    cap.release()
    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
