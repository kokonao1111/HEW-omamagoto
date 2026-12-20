import sys
import unittest
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from color_check import keep_right_colors
from detect import Det
from pan_detect import Pan
from pair_pan import supplement


class PairPanTests(unittest.TestCase):
    def setUp(self):
        self.pan = Pan((240, 190), (420, 350), 0, 1)
        self.frame = np.zeros((380, 480, 3), np.uint8)
        self.onion = Det("onion", 0.94, 90, 130, 210, 250)
        cv2.circle(self.frame, (150, 190), 60, (75, 160, 210), -1)

    def test_uniform_region_rejected_even_if_confident(self):
        self.assertEqual(keep_right_colors(self.frame, [self.onion]), [])
        self.assertEqual(supplement(self.frame, self.pan, []), [])

    def test_dark_finger_shadows_are_not_onion_stripes(self):
        # 地の色と暗い筋が両方ある場合も、実際の塗装がなければ棄却する。
        cv2.line(self.frame, (140, 145), (140, 235), (30, 50, 105), 12)
        self.assertEqual(keep_right_colors(self.frame, [self.onion]), [])
        self.assertEqual(supplement(self.frame, self.pan, []), [])

    def test_held_pair_not_on_stove(self):
        cv2.line(self.frame, (140, 145), (140, 235), (0, 55, 240), 10)
        cv2.ellipse(self.frame, (315, 195), (49, 70), 12, 0, 360, (128, 32, 72), -1)
        cv2.rectangle(self.frame, (0, 100), (365, 184), (107, 141, 185), -1)
        dets = supplement(self.frame, None, [], include_outside=True)
        self.assertCountEqual([obj.cls for obj in dets], ["onion", "eggplant"])
        self.assertTrue(all(obj.y1 >= 180 for obj in dets))

    def test_no_objects_on_uniform_patches(self):
        for color in ((110, 140, 185), (80, 120, 160), (70, 90, 180)):
            self.frame[:] = 182
            cv2.ellipse(self.frame, (150, 180), (98, 75), 0, 0, 360, color, -1)
            self.assertEqual(supplement(self.frame, None, [], include_outside=True), [])

    def test_nested_yolo_boxes(self):
        partial = Det("onion", 0.7, 120, 142, 198, 210)
        dets = supplement(self.frame, None, [partial, self.onion], include_outside=True)
        self.assertEqual(dets, [self.onion])

    def test_whole_pan_label_does_not_hide_two_vegetables(self):
        cv2.line(self.frame, (140, 145), (140, 235), (0, 55, 240), 10)
        cv2.ellipse(self.frame, (315, 195), (49, 70), 12, 0, 360, (128, 32, 72), -1)
        wrong = Det("eggplant", 0.52, 30, 15, 450, 365)
        result = supplement(self.frame, self.pan, [wrong], include_outside=True)
        self.assertNotIn(wrong, result)
        self.assertCountEqual([d.cls for d in result], ["eggplant", "onion"])

    def test_two_items_no_duplicate(self):
        cv2.line(self.frame, (140, 145), (140, 235), (0, 55, 240), 10)
        cv2.ellipse(self.frame, (315, 195), (49, 70), 12, 0, 360, (128, 32, 72), -1)
        keep = keep_right_colors(self.frame, [self.onion])
        self.assertEqual(keep, [self.onion])
        self.assertEqual([d.cls for d in supplement(self.frame, self.pan, keep)], ["onion", "eggplant"])
        self.assertEqual(len(supplement(self.frame, self.pan, [])), 2)
        self.assertEqual(supplement(self.frame, None, []), [])
