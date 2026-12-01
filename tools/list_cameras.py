#!/usr/bin/env python3
"""つながっているカメラを調べる（Windows・Mac のどちらでも）。2026-12-01

  1. OS が知っているカメラの名前を出す（Windows：デバイス一覧、Mac：system_profiler。iPhone の連係カメラもここに出る）
  2. 番号 0〜7 を順に開いて、開けたカメラの映像を 1 枚ずつ並べた画像を作る（どの番号がどのカメラかを、目で確かめる）
     → logs/cameras.jpg
名前の並び順と番号の並び順は、同じとはかぎらない。番号は 2 の画像で確かめる。
ほかの道具が使っているカメラは開けない（先にカメラの道具を止める）。

使い方:
  Windows：.venv\\Scripts\\python tools\\list_cameras.py
  Mac    ：.venv/bin/python tools/list_cameras.py
"""
import platform
import subprocess
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "camera"))
from camera_source import open_source  # noqa: E402

SYSTEM = platform.system()


def camera_names():
    """OS が知っているカメラの名前（並び順は番号と同じとはかぎらない）"""
    try:
        if SYSTEM == "Windows":
            command = ["powershell", "-NoProfile", "-Command",
                       "Get-PnpDevice -Class Camera,Image -PresentOnly | ForEach-Object { $_.FriendlyName }"]
        elif SYSTEM == "Darwin":
            command = ["system_profiler", "SPCameraDataType"]
        else:
            return []
        text = subprocess.run(command, capture_output=True, text=True, timeout=20).stdout
    except Exception as error:  # noqa: BLE001
        return [f"（名前を調べられなかった：{error}）"]
    if SYSTEM == "Darwin":
        # 「    FaceTime HD カメラ:」のように、名前のあとに「:」が付いた行
        return [line.strip().rstrip(":") for line in text.splitlines()
                if line.startswith("    ") and not line.startswith("      ") and line.strip().endswith(":")]
    return [line.strip() for line in text.splitlines() if line.strip()]


def main():
    print("OS:", SYSTEM)
    print("カメラの名前:")
    for name in camera_names():
        print("  -", name)
    tiles = []
    print("番号ごとに開いてみる:")
    for index in range(8):
        cap = open_source(index)
        frame = None
        if cap is not None:
            for _ in range(10):  # はじめの数枚は暗いことがある
                ok, image = cap.read()
                if ok:
                    frame = image
            cap.release()
        if frame is None:
            print(f"  {index}: 開けない")
            continue
        h, w = frame.shape[:2]
        print(f"  {index}: 開けた（{w}x{h}）")
        tile = cv2.resize(frame, (480, 270))
        cv2.putText(tile, f"camera {index}", (10, 35), cv2.FONT_HERSHEY_SIMPLEX, 1.1, (0, 0, 0), 5)
        cv2.putText(tile, f"camera {index}", (10, 35), cv2.FONT_HERSHEY_SIMPLEX, 1.1, (0, 255, 255), 2)
        tiles.append(tile)
    if tiles:
        while len(tiles) % 2:
            tiles.append(np.zeros_like(tiles[0]))
        sheet = np.vstack([np.hstack(tiles[i:i + 2]) for i in range(0, len(tiles), 2)])
        out = ROOT / "logs" / "cameras.jpg"
        out.parent.mkdir(parents=True, exist_ok=True)
        cv2.imwrite(str(out), sheet)
        print("映像を並べた画像:", out)


if __name__ == "__main__":
    main()
