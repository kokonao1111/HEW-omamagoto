"""センターのカメラ（main.py）の位置合わせを、カメラが少し動いても自動で合わせ直す（2026-12-01）。

まな板・フライパン・皿の 4 隅（c キーでクリックした所）を決めたときの映像を覚えておき、
FOLLOW_SECONDS ごとに今の映像とくらべて、ずれ（回転・移動・大きさ）を計算し、4 隅をその分だけずらす。
コンロのカメラ（veg_watch.py）・扉のカメラ（door_watch.py）と同じしくみ（alignment.py の CameraAlignment）。
  - 覚えた映像は camera/config/calib_cam<N>_reference.png（4 隅の JSON のとなり）。c で決め直すと覚え直す
  - 覚えた映像がまだない（前に決めた 4 隅だけある）ときは、起動したときの映像を覚える（そのときはカメラが動いていないとみなす）
  - ずれの計算は重い（1 回 20〜40 ms）ので、別のスレッドでする（包丁の振り下ろしを見る速さを落とさない）
  - 合わなければ（手で大きくかくれた など）、前のずれのまま
"""
import copy
import threading
import time
from pathlib import Path

import cv2
import numpy as np

from alignment import CameraAlignment, transform_points

FOLLOW_SECONDS = 2.0


class BoardFollower:
    def __init__(self, calib, calib_path):
        self.calib = calib
        path = Path(calib_path)
        self.reference_path = path.with_name(path.stem + "_reference.png")
        self.alignment = CameraAlignment()
        self.reference_corners = None  # 覚えた映像のときの 4 隅（zone → 点 4 つ）
        self.active = False
        self.aligned_ok = False
        self.last_offer = 0.0
        self.lock = threading.Lock()
        self.pending = None      # 別スレッドで計算し終わったずれ（3x3）
        self.working = False     # 別スレッドで計算している途中か

    def start(self, frame):
        """起動したとき：覚えた映像を読む。なければ今の映像を覚える。位置合わせがまだなら、何もしない"""
        if self.calib.is_default:
            return
        reference = cv2.imread(str(self.reference_path)) if self.reference_path.exists() else None
        if reference is None or reference.shape[:2] != frame.shape[:2]:
            reference = frame.copy()
            cv2.imwrite(str(self.reference_path), reference)
            print(f"カメラのずれを合わせるための映像を覚えた：{self.reference_path.name}")
        self.alignment.set_reference(reference)
        self.reference_corners = copy.deepcopy(self.calib.corners)
        self.active = True

    def recalibrated(self, frame):
        """c で 4 隅を決め直したとき：今の映像と 4 隅を、新しい基準にする"""
        if self.calib.is_default:
            self.active = False
            return
        cv2.imwrite(str(self.reference_path), frame)
        with self.lock:
            self.pending = None
        self.alignment.set_reference(frame)
        self.reference_corners = copy.deepcopy(self.calib.corners)
        self.active = True
        self.aligned_ok = True

    def offer(self, frame, now=None):
        """毎フレーム呼ぶ。FOLLOW_SECONDS ごとに、別のスレッドでずれを計算しはじめる"""
        if not self.active or self.working:
            return
        now = time.time() if now is None else now
        if now - self.last_offer < FOLLOW_SECONDS:
            return
        self.last_offer = now
        self.working = True
        threading.Thread(target=self._compute, args=(frame.copy(),), daemon=True).start()

    def _compute(self, frame):
        try:
            transform = self.alignment.find(frame)
            with self.lock:
                self.pending = ("ok", transform) if transform is not None else ("miss", None)
        finally:
            self.working = False

    def apply(self):
        """毎フレーム呼ぶ。計算し終わったずれがあれば、4 隅をずらす。ずらしたら True"""
        with self.lock:
            result, self.pending = self.pending, None
        if result is None or self.reference_corners is None:
            return False
        kind, transform = result
        self.aligned_ok = kind == "ok"
        if transform is None:
            return False
        # 整数の画素にする（calibration.py の draw が、cv2.putText に整数を渡す必要がある。小数だと止まった。12-01）
        self.calib.corners = {zone: [(int(round(x)), int(round(y))) for x, y in transform_points(points, transform)]
                              for zone, points in self.reference_corners.items()}
        self.calib._update_homography()
        return True

    def status(self):
        """窓に出す 1 行"""
        if self.calib.is_default:
            return "カメラのずれ：位置合わせ（c）がまだ"
        if not self.active:
            return "カメラのずれ：合わせていない"
        if self.aligned_ok:
            return f"カメラのずれ：合わせた（目印 {self.alignment.matches} 点）"
        return f"カメラのずれ：合わせられない（目印 {self.alignment.matches} 点。前のずれのまま）"
