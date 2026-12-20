"""ナスと玉ねぎ専用。指やフライパンで輪郭が隠れたときに色で補う。"""
import cv2
import numpy as np

from color_check import looks_right, onion_masks
from detect import Det
from pan_detect import covered, pan_distance


def _masks(hsv):
    # 暖色をまとめて選ぶと指まで連結してしまう。玉ねぎの地と濃い筋を分けて選ぶ。
    purple = cv2.inRange(hsv, (118, 90, 36), (162, 255, 255))
    gold, marks = onion_masks(hsv)
    # 輪郭を取り出すときだけ、指の暖色とつながる境目を狭くする。
    gold[hsv[..., 0] < 15] = 0
    return (("eggplant", purple), ("onion", cv2.bitwise_or(gold, marks)))


def _duplicates(extra, found):
    x, y, r, b = extra.x1, extra.y1, extra.x2, extra.y2
    if covered((x, y, r, b), [(d.x1, d.y1, d.x2, d.y2) for d in found]):
        return True
    for d in found:
        if d.cls != extra.cls:
            continue
        if x <= d.center[0] <= r and y <= d.center[1] <= b:
            return True
        # 指で分断された小さな色の塊を、もう1個の野菜として数えない。
        dx = abs(extra.center[0] - d.center[0])
        dy = abs(extra.center[1] - d.center[1])
        if dx < 0.60 * max(r-x, d.size[0]) and dy < 0.60 * max(b-y, d.size[1]):
            return True
    return False


def supplement(frame, pan, detected, *, include_outside=False):
    """YOLOの枠を優先。補った枠は conf=0 とし、プレビューでは color と表示する。"""
    if pan is None and not include_outside:
        return detected
    found = []
    # 一つの玉ねぎに対し、指を含む大きな枠と見える部分だけの枠が同時に出ることがある。
    for d in sorted(detected, key=lambda obj: obj.conf, reverse=True):
        # 本体全体に出た野菜の枠は、中の野菜2個を両方とも隠してしまう。
        # このおもちゃでは野菜1個が本体と同じ幅・高さを占めることはない。
        if pan is not None and pan_distance(pan, d.center) < 0.55:
            if d.size[0] * d.size[1] > 0.55 * pan.axes[0] * pan.axes[1]:
                continue
        # 暗い所をナスの枠と誤認した場合は、紫色があるかで区別する。
        if pan is not None and d.cls == "eggplant" and pan_distance(pan, d.center) <= 1:
            x, y = max(0, int(d.x1)), max(0, int(d.y1))
            patch = frame[y:max(0, int(d.y2)), x:max(0, int(d.x2))]
            if not patch.size:
                continue
            purple = cv2.inRange(cv2.cvtColor(patch, cv2.COLOR_BGR2HSV), (118, 85, 36), (165, 255, 255))
            if cv2.countNonZero(purple) < 0.04 * purple.size:
                continue
        if not _duplicates(d, [prev for prev in found if prev.cls == d.cls]):
            found.append(d)
    height, width = frame.shape[:2]
    small = cv2.resize(frame, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
    hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
    for kind, mask in _masks(hsv):
        mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
        mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, np.ones((7, 7), np.uint8))
        contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        for contour in sorted(contours, key=cv2.contourArea, reverse=True):
            x, y, w, h = cv2.boundingRect(contour)
            area = cv2.contourArea(contour)
            if area < 0.32*w*h or max(w, h) > 4.0*min(w, h):
                continue
            extra = Det(kind, 0.0, 2*x, 2*y, min(width, 2*(x+w)), min(height, 2*(y+h)))
            if pan is not None and pan_distance(pan, extra.center) <= 0.96:
                if not (0.012 <= area * 4 / max(1, pan.axes[0]*pan.axes[1]) <= 0.20):
                    continue
            else:
                # 画面端で切れた手を色だけで玉ねぎとして追加しない。YOLOの枠は残す。
                if kind == "onion" and min(x, y, mask.shape[1]-x-w, mask.shape[0]-y-h) <= 0:
                    continue
                minimum = 0.0018 if kind == "eggplant" else 0.003
                if not include_outside or not minimum <= area / mask.size <= 0.22:
                    continue
            if _duplicates(extra, found) or not looks_right(frame, extra):
                continue
            found.append(extra)
    return found
