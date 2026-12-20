"""コンロ専用のYOLO。検出した本体だけをUnityの位置変換用の楕円にする。"""
from math import dist
from pathlib import Path
import time

import cv2

from onnx_detect import OnnxDetector
from pan_detect import Pan, SCALE, track_rim


def resolve_pan_model(models, option, sync):
    """専用モデルがまだ無い環境と従来の起動方法はOpenCVのまま。"""
    if option == "opencv" or (option is None and not sync):
        return None
    if option is not None:
        path = Path(option)
        if not path.is_file():
            raise FileNotFoundError(path)
        return path
    return max(models.glob("pan_????????_??????.onnx"), default=None)


class YoloPanFinder:
    def __init__(self, detector, hold_seconds=0.25):
        if detector.names != {0: "pan"}:
            raise ValueError("--pan-model には pan だけを学習したモデルを指定してください")
        self.detector = detector
        self.hold_seconds = hold_seconds
        self.last = None
        self.last_time = 0.
        self.held = False

    @classmethod
    def load(cls, path, conf):
        return cls(OnnxDetector(path, conf, cpu_threads=4))

    def __call__(self, frame, now=None):
        # 野菜や手が中にある場合も本体を残す。野菜側の重複除去には混ぜない。
        candidates = [d for d in self.detector(frame) if d.cls == "pan" and min(d.size) > 0
                      and 0 <= d.center[0] < frame.shape[1] and 0 <= d.center[1] < frame.shape[0]]
        now = time.monotonic() if now is None else now
        self.held = False
        if not candidates:
            if self.last is not None and now - self.last_time <= self.hold_seconds:
                self.held = True
                return self.last
            self.last = None
            return None

        best = max(candidates, key=lambda d: d.conf)
        body = Pan(best.center, best.size, 0., best.conf)
        # YOLO枠でふちの探索範囲を限定。手で隠れるなどして合わなければ枠をそのまま使う。
        small = cv2.resize(frame, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_AREA)
        rim = track_rim(cv2.cvtColor(small, cv2.COLOR_BGR2HSV), body)
        if rim is not None and dist(rim.center, body.center) < .05 * min(body.axes):
            body = Pan(rim.center, rim.axes, rim.angle, best.conf)
        self.last, self.last_time = body, now
        return body
