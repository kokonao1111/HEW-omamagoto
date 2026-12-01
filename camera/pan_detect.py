"""黒いフライパンを、色と形（暗くて丸い）で見つける（2026-12-01）。

学習モデルには「フライパン」がまだないので、そのかわり。おもちゃのフライパンは黒く、台は明るい木なので、
  1. 暗くて色の薄い所（黒）を取り出す
  2. 細い所（柄・すき間・影のふち）を消して、中の光った所（映りこみ）をうめる
  3. いちばん大きい、だ円にちかい形をフライパンとする（真上からは円、ななめからはだ円）
人の黒い服などをまちがえないように、探す範囲（region。台やコンロの 4 隅）をわたせる。
2026-12-01：フライパンは 1 つだけ。こい緑のピーマンなど「小さくて丸い暗い物」を選んでしまったので、
  - 学習モデルが野菜・包丁として見つけた枠（exclude）に、ほとんど入っている候補は外す
  - 候補がいくつかあれば「広さ × だ円らしさ」がいちばん大きいもの（フライパンは、いちばん大きい黒い丸）
  - 前に見つけたフライパンの近くの候補を優先する（ほかの物に飛び移らない）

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
EXCLUDE_COVER = 0.5  # 候補をかこむ四角の、この割合より多くが野菜・包丁の枠に入っていたら、その物とみなして外す
NEAR_LAST_BONUS = 1.5  # 前のフライパンの近く（真ん中が、前の径の半分以内）の候補は、この倍だけ選ばれやすくする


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


def pan_distance(pan, point):
    """点が、フライパン（だ円）の真ん中から、ふちを 1 としてどれだけ離れているか（1 より小さければ中）"""
    cx, cy = pan.center
    t = np.deg2rad(pan.angle)
    dx, dy = point[0] - cx, point[1] - cy
    x = (dx * np.cos(t) + dy * np.sin(t)) / max(pan.axes[0] / 2, 1e-3)
    y = (-dx * np.sin(t) + dy * np.cos(t)) / max(pan.axes[1] / 2, 1e-3)
    return float(np.hypot(x, y))


IN_PAN = 1.1  # pan_distance がこれより小さければ「フライパンの中」（ふちにかかった物もふくむ）


def covered(box, boxes):
    """box（x1, y1, x2, y2）の EXCLUDE_COVER より多くが、boxes のどれかに入っているか"""
    x1, y1, x2, y2 = box
    size = max(1e-6, (x2 - x1) * (y2 - y1))
    for bx1, by1, bx2, by2 in boxes:
        w = min(x2, bx2) - max(x1, bx1)
        h = min(y2, by2) - max(y1, by1)
        if w > 0 and h > 0 and w * h / size > EXCLUDE_COVER:
            return True
    return False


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
        self._area_total = 1.0

    def __call__(self, frame, region=None, now=None, exclude=None):
        """exclude：学習モデルが野菜・包丁として見つけた枠 [(x1, y1, x2, y2), ...]（画素）。その物をフライパンとまちがえない"""
        import time
        now = time.time() if now is None else now
        found = self.find(frame, region, exclude=exclude, prefer=self.last)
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

    def find(self, frame, region=None, exclude=None, prefer=None):
        """1 枚の映像から探す（ゆれをおさえない）。exclude：外す物の枠。prefer：前に見つけたフライパン（その近くを優先）"""
        small = cv2.resize(frame, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_AREA)
        hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
        limit = np.full(hsv.shape[:2], 255, np.uint8)
        if region is not None and len(region) >= 3:
            limit[:] = 0
            polygon = np.int32(np.array(region, dtype=np.float32) * SCALE)
            cv2.fillPoly(limit, [polygon], 255)
        area_total = max(1.0, float(cv2.countNonZero(limit)))
        self._area_total = area_total

        # 「黒い」の境目を何通りか試して、いちばんだ円らしく見えたものを使う
        # （照明やカメラの明るさ合わせで、フライパンの内側が 60 にも 120 にもなる。12-01 に見た）
        levels = [self.dark_value] if self.dark_value is not None else DARK_LEVELS
        best, best_rank = None, 0.0
        for level in levels:
            mask = ((hsv[..., 2] < level) & (hsv[..., 1] < self.max_saturation) & (limit > 0)).astype(np.uint8) * 255
            for pan, box, area in self._candidates(mask):
                if exclude and covered(box, exclude):
                    continue  # 野菜・包丁そのもの（こい緑のピーマン など）
                rank = area / area_total * pan.score
                if prefer is not None:
                    reach = max(prefer.axes) / 2
                    if np.hypot(pan.center[0] - prefer.center[0], pan.center[1] - prefer.center[1]) < reach:
                        rank *= NEAR_LAST_BONUS
                if rank > best_rank:
                    best, best_rank = pan, rank
        return best

    def _candidates(self, mask):
        """黒い所の中から、だ円らしい形を全部返す：[(Pan, かこむ四角（元の画素）, 広さ（縮めた画素）), ...]"""
        h, w = mask.shape
        # 細い所（柄・すき間）を消して、中の光った所をうめる
        size = max(5, int(0.02 * min(w, h)) | 1)
        mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (size, size)))
        mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (size * 3, size * 3)))

        area_total = self._area_total
        contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        found = []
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
            # axes は fitEllipse のまま（angle と組になっている）
            pan = Pan(center=(cx / SCALE, cy / SCALE), axes=(a / SCALE, b / SCALE), angle=angle, score=score)
            x, y, bw, bh = cv2.boundingRect(contour)
            found.append((pan, (x / SCALE, y / SCALE, (x + bw) / SCALE, (y + bh) / SCALE), area))
        return found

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
