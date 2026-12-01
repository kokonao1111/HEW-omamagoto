#!/usr/bin/env python3
"""カメラを使わずに、Unity への仮のサーバー（ws://localhost:9000）だけを動かす（2026-12-01）。

ふだんは扉の道具（door_watch.py）が、扉を見ながら仮のサーバーも兼ねている。
カメラ 1（扉）をセンターのカメラの代わりに使うときなど、door_watch.py を動かせないときに、これを使う。
  - ws://localhost:9000/screen … Unity がつなぐ
  - ws://localhost:9000/camera … ほかのカメラの道具（main.py・veg_watch.py）がつなぐ。届いたイベントを Unity に配る
中身は door_watch.py の ScreenServer と同じ。本物のサーバー（server/）を動かしているときは使えない（同じ 9000 番を使うため）。

使い方:
  .venv\\Scripts\\python camera\\relay_server.py            # Ctrl+C で止める
"""
import argparse
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from door_watch import ScreenServer  # noqa: E402


def main():
    ap = argparse.ArgumentParser(description="Unity への仮のサーバーだけを動かす（カメラを使わない）")
    ap.add_argument("--port", type=int, default=9000)
    args = ap.parse_args()
    server = ScreenServer(args.port)
    shown = -1
    try:
        while True:
            time.sleep(1)
            if len(server.screens) != shown:
                shown = len(server.screens)
                print(f"Unity: {shown} 台つながっている")
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
