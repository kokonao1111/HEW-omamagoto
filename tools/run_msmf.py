#!/usr/bin/env python3
"""カメラを Windows の MSMF で開いて、ほかのカメラの道具（tools/capture.py・camera/main.py など）を動かす（2026-12-08）。

外付けの EMEET SmartCam Nova 4K は、camera/camera_source.py が Windows で使う DSHOW だと映像が真っ黒になる。
MSMF なら映るので、道具が番号でカメラを開くところだけを MSMF の番号に差しかえる（camera/ のコードは変えない）。
MSMF の番号は DSHOW の番号とちがう（2026-12-08 の学校の PC では、EMEET は MSMF 2）。

使い方:
  .venv\\Scripts\\python tools\\run_msmf.py MSMFの番号 道具のパス 道具の引数...
  例）学習用の写真を、1 回 100 枚（20 秒 × 5 枚/秒）撮る。--camera 5 はファイル名の頭（cam5_）になるだけ（前のカメラの cam2・cam3 とまぜない）
  .venv\\Scripts\\python tools\\run_msmf.py 2 tools\\capture.py broccoli carrot lettuce pepper knife _hand --camera 5 --seconds 20 --fps 5
"""
import runpy
import sys
from pathlib import Path

import cv2

if len(sys.argv) < 3:
    print(__doc__)
    sys.exit(1)

msmf_index = int(sys.argv[1])
script = Path(sys.argv[2]).resolve()
_original = cv2.VideoCapture


def _capture(*args, **kwargs):
    if args and isinstance(args[0], int):
        cap = _original(msmf_index, cv2.CAP_MSMF)  # 番号で開くカメラは、全部この MSMF のカメラにする
        original_set = cap.set

        def set_without_fourcc(prop, value):  # MSMF に MJPG などの形式を指定すると開けないことがあるので、形式の指定は無視する
            return True if prop == cv2.CAP_PROP_FOURCC else original_set(prop, value)

        try:
            cap.set = set_without_fourcc
        except AttributeError:
            pass
        return cap
    return _original(*args, **kwargs)


cv2.VideoCapture = _capture
sys.path.insert(0, str(script.parent))
sys.argv = [str(script)] + sys.argv[3:]
runpy.run_path(str(script), run_name="__main__")
