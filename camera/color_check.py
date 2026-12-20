"""学習モデルが見つけた枠の中に、その物の色が本当にあるかを確かめる（2026-12-01）。

学習モデルは、フライパンの持ち手（ラベルの所）を、一瞬だけピーマンとまちがえることがあった。
おもちゃの野菜・包丁は色がはっきりしているので、枠の中にその色がほとんどなければ、まちがいとして捨てる。
色の範囲は train/auto_label.py の CLASS_COLORS（学習の枠付けに使った色）と同じ。範囲のない物（ブロッコリーなど）は、そのまま通す。
"""
import cv2
import numpy as np

# (色相の下, 上, 彩度の下, 上, 明るさの下, 上)。OpenCV の HSV（色相 0〜180）
CLASS_COLORS = {
    # 学習の枠付けの範囲（train/auto_label.py）より広くしてある。カメラの置き場所や明るさで色が変わるため
    # （12-01、センターをカメラ 2 にしたら、ピーマンが色相 70〜82・彩度 133 くらいで、せまい範囲だと本物を捨てた）。
    # ここでは「まったくちがう色（黒い持ち手・白いラベル・木の台）」を捨てられればよい
    "carrot": [(0, 22, 90, 255, 90, 255), (165, 180, 90, 255, 90, 255), (35, 85, 90, 255, 50, 255)],  # だいだい・赤っぽい＋葉
    "pepper": [(55, 95, 60, 255, 25, 180)],     # こい緑（黄色っぽく写ることもある）
    "lettuce": [(30, 90, 60, 255, 100, 255)],   # 明るい黄緑
    # 包丁は確かめない：速く動かしてぶれると色がほとんど出ないことがあり（撮った写真 38 枚中 4 枚）、
    # 本物の包丁を捨てると振り下ろしを見のがすため。包丁のまちがいは、今は困っていない
}
MIN_FRACTION = 0.15  # 枠の中で、その物の色の画素がこの割合より少なければ、まちがいとする
# （12-01 に調べた本物の野菜の枠：撮った写真でいちばん少なくて 41%、センターのカメラのピーマン 61%。木の台は 0%）
WORK_SIDE = 96       # 枠をこの大きさ（長い辺）に縮めてから数える（速さのため）


def _crop_hsv(frame, det):
    h, w = frame.shape[:2]
    x1, y1 = int(max(0, det.x1)), int(max(0, det.y1))
    x2, y2 = int(min(w, det.x2)), int(min(h, det.y2))
    if x2 - x1 < 2 or y2 - y1 < 2:
        return None
    crop = frame[y1:y2, x1:x2]
    scale = WORK_SIDE / max(crop.shape[:2])
    if scale < 1:
        crop = cv2.resize(crop, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
    return cv2.cvtColor(crop, cv2.COLOR_BGR2HSV)


def onion_masks(hsv):
    """明るい台の上で白っぽく映る地色も拾う。筋の条件は独立に判定。"""
    body = cv2.inRange(hsv, (12, 95, 55), (34, 255, 255))
    bright = cv2.inRange(hsv, (15, 62, 185), (33, 255, 255))
    marks = cv2.inRange(hsv, (0, 165, 60), (16, 255, 255))
    return cv2.bitwise_or(body, bright), marks


def _toy_onion(hsv):
    """この玉ねぎの黄土色の地と、濃いオレンジの模様の両方を確認する。"""
    if hsv is None:
        return False
    body, marks = onion_masks(hsv)
    if cv2.countNonZero(body) < body.size * 0.15 or cv2.countNonZero(marks) < marks.size * 0.025:
        return False
    # 指の間の暗い影も marks に入る。明るい黄土色の地の近くに、
    # 赤みの強いオレンジの塗装があるかをモデル・色補助の両方で確かめる。
    gold = cv2.inRange(hsv, (15, 70, 110), (34, 255, 255))
    painted = cv2.inRange(hsv, (0, 165, 115), (12, 255, 255))
    painted[(hsv[..., 1] < 180) & (hsv[..., 2] < 135)] = 0
    near_gold = cv2.dilate(gold, np.ones((13, 13), np.uint8))
    return cv2.countNonZero(painted & near_gold) >= max(4, body.size * 0.003)


def color_fraction(frame, det):
    """枠の中で、その物の色の画素の割合（0〜1）。色の範囲がない物は None"""
    ranges = CLASS_COLORS.get(det.cls)
    if not ranges:
        return None
    hsv = _crop_hsv(frame, det)
    if hsv is None:
        return 0.0
    mask = np.zeros(hsv.shape[:2], np.uint8)
    for h0, h1, s0, s1, v0, v1 in ranges:
        mask |= cv2.inRange(hsv, (h0, s0, v0), (h1, s1, v1))
    return cv2.countNonZero(mask) / float(mask.size)


def looks_right(frame, det):
    """枠の中に、その物の色があるか（色の範囲がない物は True）"""
    if det.cls == "onion":
        return _toy_onion(_crop_hsv(frame, det))
    fraction = color_fraction(frame, det)
    return fraction is None or fraction >= MIN_FRACTION


def keep_right_colors(frame, dets):
    """色が合わない枠（フライパンの持ち手をピーマンとまちがえた など）を捨てる"""
    return [d for d in dets if looks_right(frame, d)]


class Steady:
    """
    一瞬だけのまちがいを捨てる：同じ種類（cls）が、続けて frames 回見えたときだけ通す。
    keep の種類（包丁など。振り下ろしをすぐ見たい物）は、1 回でも通す
    """

    def __init__(self, frames=2, keep=("knife", "包丁")):
        self.frames = frames
        self.keep = set(keep)
        self.streak = {}  # 種類 → 続けて見えた回数

    def __call__(self, dets):
        seen = {d.cls for d in dets}
        self.streak = {cls: self.streak.get(cls, 0) + 1 for cls in seen}
        return [d for d in dets if d.cls in self.keep or self.streak[d.cls] >= self.frames]
