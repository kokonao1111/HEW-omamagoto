"""カメラを開く（Windows・Mac のどちらでも。カメラの番号でも、映像の URL でも）。2026-12-01

どの道具（main.py・veg_watch.py・door_watch.py・tools/capture.py など）も、ここで開く。
  - 番号（"2" など）：つながっているカメラ。
      Windows は DirectShow で開き、圧縮（MJPG）で受け取る（USB の通り道を使いすぎて、ほかのカメラが開けなくなるのを防ぐ）。
      Mac は AVFoundation で開く。iPhone の「連係カメラ」も、ここで番号のカメラとして見える
  - URL（"http://192.168.0.5:4747/video" など）や動画ファイル：スマホのカメラアプリ（DroidCam・IP Webcam など）の映像や、録った動画
番号と名前の対応は、tools/list_cameras.py で調べる。
"""
import hashlib
import platform

import cv2

SYSTEM = platform.system()


def is_index(source):
    """番号のカメラか（"2" や 2）"""
    return isinstance(source, int) or (isinstance(source, str) and source.strip().isdigit())


def open_source(source, width=1280, height=720):
    """カメラ（番号）・URL・動画ファイルを開く。開けなければ None"""
    if is_index(source):
        index = int(source)
        if SYSTEM == "Windows":
            cap = cv2.VideoCapture(index, cv2.CAP_DSHOW)
        elif SYSTEM == "Darwin":
            cap = cv2.VideoCapture(index, cv2.CAP_AVFOUNDATION)
        else:
            cap = cv2.VideoCapture(index)
        # 大きさを先に決めてから MJPG にする（順番が逆だと Windows では効かず、1 秒に 5 枚しか来ない）
        cap.set(cv2.CAP_PROP_FRAME_WIDTH, width)
        cap.set(cv2.CAP_PROP_FRAME_HEIGHT, height)
        if SYSTEM == "Windows":
            cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
    else:
        cap = cv2.VideoCapture(str(source))  # URL・動画ファイル（大きさは、送ってくる側のまま）
    if not cap.isOpened():
        cap.release()
        return None
    return cap


def open_or_exit(source, width=1280, height=720):
    """開く。開けなければ、わけを出して終わる"""
    cap = open_source(source, width, height)
    if cap is None:
        raise SystemExit(f"カメラ {source} を開けません（番号がちがう・ほかの道具が使っている・USB の口が足りない・URL がちがう など）")
    return cap


def source_name(source):
    """設定ファイルの名前に使う短い名前。番号ならその番号（"2"）、URL などなら "url" ＋ 短い印（同じ URL なら同じ名前）"""
    if is_index(source):
        return str(int(source))
    return "url" + hashlib.md5(str(source).encode("utf-8")).hexdigest()[:6]
