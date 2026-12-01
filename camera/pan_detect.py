"""黒いフライパンを、色と形（暗くて丸い）で見つける（2026-12-01）。

学習モデルには「フライパン」がまだないので、そのかわり。おもちゃのフライパンは黒く、台は明るい木なので、
  1. 暗くて色の薄い所（黒）を取り出す
  2. 細い所（柄・すき間・影のふち）を消して、中の光った所（映りこみ）をうめる
  3. いちばん大きい、だ円にちかい形をフライパンとする（真上からは円、ななめからはだ円）
人の黒い服などをまちがえないように、探す範囲（region。台やコンロの 4 隅）をわたせる。

使い方:
  finder = PanFinder()
  pan = finder(frame, region=[(x, y), ...])   # 見つからなければ None
  finder.draw(view, pan)
"""
from dataclasses import dataclass

import cv2
import numpy as np

SCALE = 0.5  # 計算は半分の大きさでする（速くするため）
DARK_LEVELS = (80, 100, 120, 145)  # 「黒い」の境目の候補（0〜255）


@dataclass
class Pan:
    center: tuple   # 映像の中の真ん中（画素）
    axes: tuple     # だ円の 2 つの径（画素。cv2.fitEllipse の順。angle と組）
    angle: float    # だ円の向き（度）
    score: float    # だ円にどれだけ近いか（0〜1）


MIN_FIT = 0.6  # ellipse_fit_score がこれより低い形は、フライパンではない


def ellipse_fit_score(contour, center, axes, angle, size, margin=3):
    """
    輪郭の点が、だ円の上にどれだけ乗っているか（1 = ぴったり、0 = 合わない）。
    点ごとに「だ円からのずれ（半径の何割か）」を出し、ずれが 8% 以内の点の割合にする。映像のはしにある点は数えない
    """
    points = contour.reshape(-1, 2).astype(np.float32)
    w, h = size
    inside = (points[:, 0] > margin) & (points[:, 0] < w - 1 - margin) & (points[:, 1] > margin) & (points[:, 1] < h - 1 - margin)
    points = points[inside]
    if len(points) < 10:
        return 0.0
    (cx, cy), (a, b) = center, axes
    t = np.deg2rad(angle)
    d = points - (cx, cy)
    x = d[:, 0] * np.cos(t) + d[:, 1] * np.sin(t)
    y = -d[:, 0] * np.sin(t) + d[:, 1] * np.cos(t)
    error = np.abs(np.sqrt((x / (a / 2)) ** 2 + (y / (b / 2)) ** 2) - 1)
    return float(np.mean(error < 0.08))


class PanFinder:
    def __init__(self, dark_value=None, max_saturation=256, min_area=0.01, max_area=0.45,
                 min_fill=0.72, min_roundness=0.3, hold_seconds=0.5, smooth=0.5):
        """
        dark_value     : これより暗ければ「黒い」（0〜255）。None なら、映像ごとに明るさを 2 つの組に分けて決める（大津の方法）。
                         照明やカメラの明るさ合わせで、フライパンの内側が 60 にも 120 にもなるため（12-01 に見た）
        max_saturation : これより色が薄ければ「黒い」（ふつうは使わない＝256。暗い所は色の強さがばらつき、カメラ 2 の黒いフライパンは 130〜190 あった）
        min_area / max_area : 映像（探す範囲）に対する、フライパンの広さの割合
        min_fill       : 形が、かこんだだ円をどれだけうめているか（丸くない物をのぞく）
        min_roundness  : 短い径 ÷ 長い径（ななめから見ると細くなる）
        hold_seconds   : 一瞬見えなくなっても、この秒数は前の位置を出す（手で隠れたときなど）
        smooth         : 位置のゆれをおさえる強さ（0 = そのまま、1 に近いほどゆっくり）
        """
        self.dark_value = dark_value
        self.max_saturation = max_saturation
        self.min_area = min_area
        self.max_area = max_area
        self.min_fill = min_fill
        self.min_roundness = min_roundness
        self.hold_seconds = hold_seconds
        self.smooth = smooth
        self.last = None
        self.last_time = 0.0

    def __call__(self, frame, region=None, now=None):
        import time
        now = time.time() if now is None else now
        found = self.find(frame, region)
        if found is None:
            if self.last is not None and now - self.last_time < self.hold_seconds:
                return self.last
            self.last = None
            return None
        if self.last is not None:
            k = self.smooth
            found = Pan(
                center=tuple(k * np.array(self.last.center) + (1 - k) * np.array(found.center)),
                axes=tuple(k * np.array(self.last.axes) + (1 - k) * np.array(found.axes)),
                angle=found.angle, score=found.score)
        self.last, self.last_time = found, now
        return found

    def find(self, frame, region=None):
        """1 枚の映像から探す（ゆれをおさえない）"""
        small = cv2.resize(frame, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_AREA)
        hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
        limit = np.full(hsv.shape[:2], 255, np.uint8)
        if region is not None and len(region) >= 3:
            limit[:] = 0
            polygon = np.int32(np.array(region, dtype=np.float32) * SCALE)
            cv2.fillPoly(limit, [polygon], 255)
        area_total = max(1.0, float(cv2.countNonZero(limit)))

        # 「黒い」の境目を何通りか試して、いちばんだ円らしく見えたものを使う
        # （照明やカメラの明るさ合わせで、フライパンの内側が 60 にも 120 にもなる。12-01 に見た）
        levels = [self.dark_value] if self.dark_value is not None else DARK_LEVELS
        best = None
        for level in levels:
            mask = ((hsv[..., 2] < level) & (hsv[..., 1] < self.max_saturation) & (limit > 0)).astype(np.uint8) * 255
            found = self._best_ellipse(mask, area_total)
            if found is not None and (best is None or found.score > best.score):
                best = found
        return best

    def _best_ellipse(self, mask, area_total):
        """黒い所の中から、いちばん大きな、だ円らしい形（Pan）を探す"""
        h, w = mask.shape
        # 細い所（柄・すき間）を消して、中の光った所をうめる
        size = max(5, int(0.02 * min(w, h)) | 1)
        mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (size, size)))
        mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (size * 3, size * 3)))

        contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        best = None
        for contour in contours:
            area = cv2.contourArea(contour)
            if len(contour) < 5 or not (self.min_area * area_total <= area <= self.max_area * area_total):
                continue
            (cx, cy), (a, b), angle = cv2.fitEllipse(contour)
            major, minor = max(a, b), min(a, b)
            if major <= 0 or minor / major < self.min_roundness:
                continue
            fill = area / (np.pi * a * b / 4)
            if fill < self.min_fill or fill > 1.1:
                continue
            # 四角い黒い物（モニターのふち・本など）をのぞく：だ円は、かこむ四角の約 79%、四角はほぼ 100% をうめる
            (_, _), (rw, rh), _ = cv2.minAreaRect(contour)
            if rw * rh > 0 and area / (rw * rh) > 0.9:
                continue
            # 輪郭の点が、だ円の上にどれだけ乗っているか（柄やとなりの暗い所がくっつくと、外れた点が増える）。
            # 映像のはしで切れた所は数えない（はしにかかったフライパンも見つけるため）
            score = ellipse_fit_score(contour, (cx, cy), (a, b), angle, (w, h))
            if score < MIN_FIT:
                continue
            if best is None or score > best.score:
                # axes は fitEllipse のまま（angle と組になっている）
                best = Pan(center=(cx / SCALE, cy / SCALE), axes=(a / SCALE, b / SCALE), angle=angle, score=score)
        return best

    @staticmethod
    def draw(view, pan, color=(0, 140, 255)):
        if pan is None:
            return
        center = (int(pan.center[0]), int(pan.center[1]))
        axes = (int(pan.axes[0] / 2), int(pan.axes[1] / 2))
        cv2.ellipse(view, center, axes, pan.angle, 0, 360, color, 3)
        cv2.circle(view, center, 6, color, -1)
        cv2.putText(view, f"pan {pan.score:.2f}", (center[0] - 40, center[1] - axes[1] - 12),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.8, color, 2)
