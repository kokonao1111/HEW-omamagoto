"""専用モデルの選択、検出枠と野菜の同時送信、見失いの検証。"""
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from detect import Det
from pair_pan import supplement
from pan_detect import Pan
from pan_sync import PanTracker
from pan_yolo import YoloPanFinder, resolve_pan_model
from veg_watch import StoveMapping, pan_offset_uv


class PanYoloTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        self.frame = np.full((480, 640, 3), 200, np.uint8)
        self.model = Mock()
        self.model.names = {0: "pan"}
        self.finder = YoloPanFinder(self.model)
        self.box = Det("pan", .93, 160, 120, 480, 360)

    def test_selection(self):
        self.assertIsNone(resolve_pan_model(self.folder, None, True))
        old = self.folder / "pan_20261220_081415.onnx"
        new = self.folder / "pan_20261220_181415.onnx"
        for f in [new, old, self.folder / "kitchen.onnx"]:
            f.touch()
        self.assertEqual(resolve_pan_model(self.folder, None, True), new)
        self.assertIsNone(resolve_pan_model(self.folder, "opencv", True))
        self.assertIsNone(resolve_pan_model(self.folder, None, False))
        self.assertEqual(resolve_pan_model(self.folder, old, True), old)
        self.model.names = {0: "eggplant"}
        with self.assertRaises(ValueError):
            YoloPanFinder(self.model)

    def test_black_object_alone_is_not_a_pan(self):
        cv2.ellipse(self.frame, (320, 240), (160, 120), 0, 0, 360, (35, 35, 35), -1)
        self.model.return_value = []
        self.assertIsNone(self.finder(self.frame, now=1))
        self.model.return_value = [self.box]
        found = self.finder(self.frame, now=1.1)
        self.assertAlmostEqual(found.center[0], 320, delta=3)
        self.assertEqual(found.score, .93)
        self.model.return_value = []
        self.assertIs(self.finder(self.frame, now=1.25), found)
        self.assertTrue(self.finder.held)
        self.assertIsNone(self.finder(self.frame, now=1.4))
        self.assertFalse(self.finder.held)

    def test_same_frame_vegetables_and_one_pan(self):
        self.model.return_value = [Det("pan", .6, 0, 0, 90, 80), self.box]
        mapping = StoveMapping((640, 480), self.folder / 'stove.json')
        tracker = PanTracker()
        veg = [Det("eggplant", .9, 215, 200, 315, 280), Det("onion", .9, 335, 200, 425, 280)]
        for now in [1., 1.05]:
            pan = self.finder(self.frame, now=now)
            _, _, sent = tracker.update(self.frame, veg, pan, mapping, pan_offset_uv, now)
        self.assertEqual([item["item"] for item in sent], ["eggplant", "onion", "pan"])
        self.assertTrue(all(item.get("inPan") for item in sent[:2]))
        self.assertEqual(pan.center, (320, 240))
        self.assertEqual(pan.axes, (320, 240))

    def test_empty_dark_pan_mistaken_for_eggplant(self):
        self.frame.fill(40)
        pan = Pan((320, 240), (320, 240), 0, .95)
        detections = [Det("eggplant", .6, 210, 180, 350, 300)]
        self.assertEqual(supplement(self.frame, pan, detections), [])
        cv2.ellipse(self.frame, (280, 240), (60, 50), 0, 0, 360, (128, 32, 72), -1)
        self.assertEqual(supplement(self.frame, pan, detections), detections)


if __name__ == "__main__":
    unittest.main()
