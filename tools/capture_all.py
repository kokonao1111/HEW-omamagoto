#!/usr/bin/env python3
"""カメラを何台もいっしょに使って、学習用の写真を連写する（2026-12-15）。

tools/capture.py の何台版。キーを 1 回押すと、全部のカメラで同時に撮る（同じ物を、いろいろな向きから撮れる）。
保存の仕方は capture.py と同じ：dataset/raw/<クラス名>/cam<カメラ番号>_<日時>_<連番>.jpg
（train/auto_label.py が、同じカメラの背景とくらべて枠を付ける。カメラごとに B で背景も撮っておく）

使い方（Windows。番号のあとに @横x縦 で、そのカメラだけ大きさを変えられる。m を頭に付けると MSMF で開く）:
  .venv\\Scripts\\python tools\\capture_all.py broccoli carrot lettuce pepper knife _hand --cameras 0 3@640x360 4@640x360 5@640x360 --seconds 20 --fps 5
  USB の通り道が足りないカメラ（同じハブにつながっているカメラ）は、640x360 にする

画面の操作（capture.py と同じ）:
  1〜9    : クラスを選んで、カウントダウン → 全部のカメラで連写
  Space   : 今のクラスで、カウントダウン → 連写
  A       : 全部のクラスを順に自動で撮る（もう一度 A で止める）
  B       : 何も置いていない台を、全部のカメラで 10 枚ずつ撮って _background に保存（最初にやる）
  Q / Esc : 終了
"""
import argparse
import sys
import threading
import time
from datetime import datetime
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))
sys.path.insert(0, str(ROOT / "camera"))
from camera_source import open_or_exit  # noqa: E402
from capture import BACKGROUND, RAW, draw_text  # noqa: E402

TILE_W = 480  # 画面に並べるときの 1 台の横幅


class Camera:
    """1 台のカメラ。別のスレッドで読みつづけ、いちばん新しい映像を持っておく"""

    def __init__(self, spec, width, height):
        msmf = spec.startswith("m")
        name, _, size = spec.lstrip("m").partition("@")
        if size:
            width, height = (int(v) for v in size.lower().split("x"))
        self.name = name
        if msmf:
            self.cap = cv2.VideoCapture(int(name), cv2.CAP_MSMF)
            self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, width)
            self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, height)
            if not self.cap.isOpened():
                sys.exit(f"カメラ {spec} を開けません")
        else:
            self.cap = open_or_exit(name, width, height)
        self.frame = None
        self.lock = threading.Lock()
        threading.Thread(target=self._run, daemon=True).start()

    def _run(self):
        while True:
            ok, frame = self.cap.read()
            if ok:
                with self.lock:
                    self.frame = frame
            else:
                time.sleep(0.01)

    def latest(self):
        with self.lock:
            return None if self.frame is None else self.frame.copy()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("classes", nargs="+", help="クラス名（フォルダ名になる）")
    ap.add_argument("--cameras", nargs="+", required=True, help="カメラの番号（例：0 3@640x360 m4@640x360）")
    ap.add_argument("--seconds", type=float, default=20.0, help="1 回の連写時間（秒）")
    ap.add_argument("--fps", type=float, default=5.0, help="連写の枚数/秒（1 台あたり）")
    ap.add_argument("--countdown", type=float, default=3.0, help="連写前のカウントダウン（秒）")
    ap.add_argument("--rounds", type=int, default=1, help="A キーで、全部のクラスを何周撮るか")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    args = ap.parse_args()

    cams = []
    for spec in args.cameras:  # 1 台ずつ開く（いっぺんに開くと、USB の通り道が足りないことがある）
        cams.append(Camera(spec, args.width, args.height))
        time.sleep(1.0)
    stamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    sessions = {c.name: f"cam{c.name}_{stamp}" for c in cams}

    cls_idx = 0
    counts = {c: len(list((RAW / c).glob("*.jpg"))) if (RAW / c).exists() else 0 for c in args.classes + [BACKGROUND]}
    seq = {c: 0 for c in args.classes + [BACKGROUND]}  # このセッションの連番（カメラ共通。ファイル名がぶつからないように）
    burst = None
    countdown_until = None
    interval = 1.0 / args.fps
    notice_until = 0.0
    auto_queue = []

    def save_all(cls):
        d = RAW / cls
        d.mkdir(parents=True, exist_ok=True)
        seq[cls] += 1
        for cam in cams:
            frame = cam.latest()
            if frame is None:
                continue
            cv2.imwrite(str(d / f"{sessions[cam.name]}_{seq[cls]:04d}.jpg"), frame, [cv2.IMWRITE_JPEG_QUALITY, 92])
            counts[cls] += 1

    print("1-9: クラスを選んで連写  Space: 連写  A: 全部自動  B: 背景  Q: 終了")
    while True:
        now = time.time()
        cls = args.classes[cls_idx]
        if countdown_until is not None and now >= countdown_until:
            burst = {"cls": cls, "end": now + args.seconds, "next": now, "n": 0}
            countdown_until = None
        if burst is not None:
            if now >= burst["next"]:
                save_all(burst["cls"])
                burst["n"] += 1
                burst["next"] += interval
            if now >= burst["end"]:
                print(f"{burst['cls']}: {burst['n']} 回 × {len(cams)} 台 保存（合計 {counts[burst['cls']]} 枚）")
                burst = None
                if auto_queue:
                    cls_idx = auto_queue.pop(0)
                    countdown_until = now + args.countdown

        # 全部のカメラを並べて出す
        tiles = []
        for cam in cams:
            frame = cam.latest()
            if frame is None:
                tile = np.zeros((TILE_W * 9 // 16, TILE_W, 3), np.uint8)
            else:
                tile = cv2.resize(frame, (TILE_W, TILE_W * frame.shape[0] // frame.shape[1]))
                tile = cv2.resize(tile, (TILE_W, TILE_W * 9 // 16))
            cv2.putText(tile, f"cam {cam.name}", (8, 28), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (0, 0, 255), 2)
            tiles.append(tile)
        cols = 2 if len(tiles) > 1 else 1
        while len(tiles) % cols:
            tiles.append(np.zeros_like(tiles[0]))
        view = np.vstack([np.hstack(tiles[i:i + cols]) for i in range(0, len(tiles), cols)])
        h, w = view.shape[:2]
        for i, c in enumerate(args.classes):
            mark = "▶ " if i == cls_idx else "   "
            view = draw_text(view, f"{mark}{i + 1}: {c}  {counts[c]}枚", (16, 40 + i * 34), (80, 255, 120) if i == cls_idx else (220, 220, 220))
        view = draw_text(view, f"B: 背景 {counts[BACKGROUND]}枚   1-9 / Space: 連写 {args.seconds:.0f}秒 × {len(cams)} 台   A: 全部自動   Q: 終了", (16, h - 40), (200, 200, 200))
        if now < notice_until:
            view = draw_text(view, f"背景を 10 枚ずつ保存した（合計 {counts[BACKGROUND]} 枚）", (w // 2 - 260, h // 2 - 20), (80, 255, 120))
        if countdown_until is not None:
            view = draw_text(view, f"{int(countdown_until - now) + 1}", (w // 2 - 30, h // 2 - 40), (60, 210, 255), big=True)
            view = draw_text(view, f"「{args.classes[cls_idx]}」を構えて…", (w // 2 - 140, h // 2 + 50), (60, 210, 255))
        elif burst is not None:
            remain = burst["end"] - now
            view = draw_text(view, f"● 撮影中 {remain:.1f}s  {burst['n']}回 ─ 角度を変えて！", (w // 2 - 220, h // 2 - 20), (60, 60, 255))
            cv2.rectangle(view, (0, 0), (w - 1, h - 1), (0, 0, 255), 8)
        cv2.imshow("capture all", view)

        key = cv2.waitKey(15) & 0xFF
        if key in (ord("q"), 27):
            break
        if key == ord(" ") and burst is None and countdown_until is None:
            countdown_until = now + args.countdown
        if ord("1") <= key <= ord("9"):
            i = key - ord("1")
            if i < len(args.classes):
                cls_idx = i
                if burst is None and countdown_until is None:
                    countdown_until = now + args.countdown
        if key in (ord("a"), ord("A")):
            if auto_queue or countdown_until is not None or burst is not None:
                auto_queue.clear()
                countdown_until = None
                print("自動の撮影を止めた")
            else:
                order = list(range(len(args.classes))) * max(1, args.rounds)
                cls_idx = order.pop(0)
                auto_queue.extend(order)
                countdown_until = now + args.countdown
        if key in (ord("b"), ord("B")) and burst is None:
            for _ in range(10):
                save_all(BACKGROUND)
                time.sleep(0.1)
            print(f"背景: 10 枚 × {len(cams)} 台 保存（合計 {counts[BACKGROUND]} 枚）")
            notice_until = now + 1.5

    cv2.destroyAllWindows()
    print("保存先:", RAW)


if __name__ == "__main__":
    main()
