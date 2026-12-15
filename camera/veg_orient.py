"""野菜の向き（上から見たとき）を、学習モデルの枠の中の色から測る（2026-12-15）。

今はにんじんだけ（細長くて、向きが見た目でわかる。ピーマン・ブロッコリー・レタスは丸くて、向きがほとんど見えない）。
  1. 枠の中で、オレンジ（体）と緑（葉っぱ）の所を色で取り出す
  2. 葉っぱが見えれば「体のまん中 → 葉っぱのまん中」を向きにする
  3. 葉っぱが見えなければ（手でかくれた など）、体の細長い向き（主成分）を使う。前と逆向きかどうかは決められないので、
     呼ぶ側が前の向きに近いほうを選ぶ

使い方:
  axis = carrot_axis(frame, (x1, y1, x2, y2))  # 見つからなければ None
  body, toward, has_leaf = axis               # 映像の画素：体のまん中・その向きの 1 点先・葉っぱで向きを決めたか
"""
import cv2
import numpy as np

ORANGE = ((5, 110, 90), (25, 255, 255))   # にんじんの体（HSV。OpenCV の H は 0〜180）
GREEN = ((35, 70, 40), (90, 255, 255))    # にんじんの葉っぱ
MIN_BODY = 40     # 体の画素がこれより少なければ測らない
MIN_LEAF = 15     # 葉っぱの画素がこれより少なければ、葉っぱは見えないとする
MIN_ELONGATION = 1.4  # 葉っぱが見えないとき：長い向き ÷ 短い向き がこれより小さい（丸く見える）なら測らない
PAD = 0.1         # 枠を、この割合だけ広げて見る（枠が小さめでも葉っぱが入るように）


def carrot_axis(frame, box):
    """にんじんの向き。(体のまん中, 向きの先の点, 葉っぱで決めたか) を映像の画素で返す。測れなければ None"""
    h, w = frame.shape[:2]
    x1, y1, x2, y2 = box
    px, py = (x2 - x1) * PAD, (y2 - y1) * PAD
    x1, y1 = int(max(0, x1 - px)), int(max(0, y1 - py))
    x2, y2 = int(min(w, x2 + px)), int(min(h, y2 + py))
    if x2 - x1 < 4 or y2 - y1 < 4:
        return None
    hsv = cv2.cvtColor(frame[y1:y2, x1:x2], cv2.COLOR_BGR2HSV)
    body = cv2.inRange(hsv, *ORANGE)
    leaf = cv2.inRange(hsv, *GREEN)
    by, bx = np.nonzero(body)
    if len(bx) < MIN_BODY:
        return None
    center = np.array([bx.mean(), by.mean()])
    ly, lx = np.nonzero(leaf)
    if len(lx) >= MIN_LEAF:
        direction = np.array([lx.mean(), ly.mean()]) - center
        if np.hypot(*direction) > 2:
            direction /= np.hypot(*direction)
            origin = np.array([x1, y1], float)
            return tuple(center + origin), tuple(center + origin + direction * 20), True
    # 葉っぱが見えない：体の細長い向き（向きの正負は決められない）
    points = np.stack([bx, by], axis=1).astype(np.float32) - center
    values, vectors = np.linalg.eigh(np.cov(points.T))
    if values[0] <= 0 or np.sqrt(values[1] / values[0]) < MIN_ELONGATION:
        return None
    direction = vectors[:, 1]
    origin = np.array([x1, y1], float)
    return tuple(center + origin), tuple(center + origin + direction * 20), False


def carrot_angle(frame, box, to_mm):
    """
    にんじんの向き（台の上の角度・度。台の x 右 → y 奥 への左回り。Unity は 0 で葉っぱが +x）。
    to_mm：映像の画素 → 台の上の (x mm, y mm)（向きが台と同じなら、所の中の mm でもよい）。
    葉っぱが見えなければ None（前の向きを知らないと、逆向きか決められないため。コンロ・電子レンジの前の items 用）
    """
    axis = carrot_axis(frame, box)
    if axis is None or not axis[2]:
        return None
    (ax, ay), (bx, by) = to_mm(axis[0]), to_mm(axis[1])
    return float(np.degrees(np.arctan2(by - ay, bx - ax)))


def carrot_angle_sure(frame, box, to_mm):
    """
    carrot_angle と同じ向き（度）と、葉っぱで決めたか（sure）を返す。葉っぱが見えなくても、体の細長い向きを返す
    （180 度逆かもしれないので sure=False。SteadyAngle が前に近いほうを選ぶ。12-15 コンロのカメラ用）。測れなければ None
    """
    axis = carrot_axis(frame, box)
    if axis is None:
        return None
    (ax, ay), (bx, by) = to_mm(axis[0]), to_mm(axis[1])
    return float(np.degrees(np.arctan2(by - ay, bx - ax))), axis[2]


def angle_between(a, b):
    """2 つの角度（度）のちがい（-180〜180）"""
    return (a - b + 180) % 360 - 180


JUMP_DEGREES = 90  # 前の向きからこれより大きく変わったら、見まちがいかもしれない
JUMP_FRAMES = 3    # 大きく変わった向きが、これだけ続けて見えたら信じる（12-15）


class SteadyAngle:
    """
    向きのゆれをおさえる（前の向きに少しずつ寄せる）。葉っぱが見えないときは、前に近いほうの向きを選ぶ。
    12-15：葉っぱを見まちがえて、向きが 1 回だけ 180 度ひっくり返ることがあった（コンロのカメラで 2 分半に何回も）。
    前から JUMP_DEGREES より大きく変わった向きは、JUMP_FRAMES 回続けて見えるまで使わない（本当に向きを変えたときは、少しおくれてついてくる）
    """

    def __init__(self, smooth=0.6):
        self.smooth = smooth
        self.value = None
        self.jumps = 0  # 大きく変わった向きが、何回続けて見えたか

    def update(self, angle, sure=True):
        """angle：測った向き（度）。sure=False なら 180 度逆かもしれない（前に近いほうにする）"""
        if angle is None:
            return self.value
        if self.value is None:
            self.value = angle % 360
            return self.value
        if not sure and abs(angle_between(angle + 180, self.value)) < abs(angle_between(angle, self.value)):
            angle += 180
        if abs(angle_between(angle, self.value)) > JUMP_DEGREES:
            self.jumps += 1
            if self.jumps < JUMP_FRAMES:
                return self.value  # 1・2 回だけなら見まちがいとして使わない
            self.value = angle % 360  # 続けて見えた：本当に向きを変えた
            self.jumps = 0
            return self.value
        self.jumps = 0
        self.value = (self.value + (1 - self.smooth) * angle_between(angle, self.value)) % 360
        return self.value

    def reset(self):
        self.value = None
        self.jumps = 0
