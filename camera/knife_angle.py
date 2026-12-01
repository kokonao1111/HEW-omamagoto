"""包丁の本当の向き（ななめも）を、枠の中の色から測る（2026-12-01）。

学習モデルの枠は、映像に対してまっすぐな四角なので、枠の長い辺の向きだけだと、包丁の向きは縦か横の 2 つしかわからない。
そこで、枠の中から、おもちゃの包丁の色（刃＝青緑、柄＝黄色）の画素を集めて、その並びのいちばん長い向き（主成分）を包丁の向きにする。
  - 刃先と柄：黄色い柄の画素がある側を柄、反対側を刃先。柄が見えなければ、手に近い側を柄
  - 色の画素が少ない・細長くない（手でかくれた など）ときは None（前のとおり、枠の長い辺を使う）
色の範囲は train/auto_label.py の CLASS_COLORS["knife"] と同じ（12-01 に、撮った写真の色を数えて決めた）。
"""
import math

import cv2
import numpy as np

BLADE_HSV = ((85, 140, 70), (105, 255, 255))   # 刃（青緑）
HANDLE_HSV = ((15, 120, 120), (38, 255, 255))  # 柄（黄色）
MIN_PIXELS = 60        # 色の画素がこれより少なければ測らない（縮めたあとの画素）
MIN_ELONGATION = 2.2   # 細長さ（長い向きの広がり ÷ 短い向きの広がり）。これより丸ければ向きがわからない
WORK_SIDE = 160        # 枠をこの大きさ（長い辺）に縮めてから調べる（速さのため）
GROW = 0.1             # 枠を少し広げて調べる（はしが枠から少しはみ出していることがある）


def knife_ends(frame, det, hands=None):
    """
    包丁の刃先と柄のはし（映像の画素）を (tip, grip) で返す。測れなければ None。
    det：学習モデルの枠（x1, y1, x2, y2）。hands：[(中心, 枠), ...]（柄の側を決めるのに使う）
    """
    h, w = frame.shape[:2]
    bw, bh = det.x2 - det.x1, det.y2 - det.y1
    x1 = int(max(0, det.x1 - bw * GROW)); y1 = int(max(0, det.y1 - bh * GROW))
    x2 = int(min(w, det.x2 + bw * GROW)); y2 = int(min(h, det.y2 + bh * GROW))
    if x2 - x1 < 4 or y2 - y1 < 4:
        return None
    crop = frame[y1:y2, x1:x2]
    scale = WORK_SIDE / max(crop.shape[:2])
    if scale < 1:
        crop = cv2.resize(crop, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
    else:
        scale = 1.0
    hsv = cv2.cvtColor(crop, cv2.COLOR_BGR2HSV)
    blade = cv2.inRange(hsv, *BLADE_HSV)
    handle = cv2.inRange(hsv, *HANDLE_HSV)
    mask = cv2.morphologyEx(blade | handle, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))

    ys, xs = np.nonzero(mask)
    if len(xs) < MIN_PIXELS:
        return None
    pts = np.column_stack([xs, ys]).astype(np.float32)
    mean = pts.mean(axis=0)
    cov = np.cov((pts - mean).T)
    values, vectors = np.linalg.eigh(cov)  # 小さい順
    if values[0] <= 1e-6 or math.sqrt(values[1] / values[0]) < MIN_ELONGATION:
        return None
    axis = vectors[:, 1]
    proj = (pts - mean) @ axis
    lo, hi = np.percentile(proj, 1), np.percentile(proj, 99)  # はしの少しのごみは使わない
    end_a = mean + axis * lo
    end_b = mean + axis * hi

    # 柄の側：黄色い画素の真ん中に近いはし。黄色がなければ、手に近いはし
    hy, hx = np.nonzero(handle & mask)
    grip_is_a = None
    if len(hx) >= 15:
        handle_center = np.array([hx.mean(), hy.mean()], np.float32)
        grip_is_a = np.linalg.norm(handle_center - end_a) < np.linalg.norm(handle_center - end_b)

    def to_frame(p):
        return (float(x1 + p[0] / scale), float(y1 + p[1] / scale))

    a, b = to_frame(end_a), to_frame(end_b)
    if grip_is_a is None:
        if hands:
            hx0, hy0 = hands[0][0]
            grip_is_a = math.hypot(a[0] - hx0, a[1] - hy0) < math.hypot(b[0] - hx0, b[1] - hy0)
        else:
            grip_is_a = a[1] < b[1]  # 手も柄も見えなければ、下側を刃先（前のとおり）
    return (b, a) if grip_is_a else (a, b)
