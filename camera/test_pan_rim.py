"""黒いフライパンの初回検出と、手などへの飛び移りを検証する。"""
from pathlib import Path
import sys
import unittest
import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from pan_detect import PanFinder


class RimTests(unittest.TestCase):
    def setUp(self):
        self.finder = PanFinder(check_rim=True, smooth=0, hold_seconds=0.25,
                                min_area=0.035, robust=True)

    def frame(self, x=350, color=(40, 40, 40), food=False):
        f = np.full((600, 1000, 3), 200, np.uint8)
        cv2.ellipse(f, (x, 310), (172, 128), 12, 0, 360, color, -1)
        if food:
            cv2.circle(f, (x-70, 300), 60, (75, 160, 210), -1)
            cv2.ellipse(f, (x+60, 320), (45, 78), 20, 0, 360, (115, 30, 70), -1)
        return f

    def test_dark_colored_oval_and_shadow(self):
        for color in ((56, 79, 132), (55, 68, 102), (123, 123, 123)):
            f = self.frame(color=color)
            self.assertIsNotNone(PanFinder().find(f))
            self.assertIsNone(self.finder.find(f))

    def test_single_frame_is_not_repeated_as_a_hit(self):
        blank = np.full((600,1000,3),200,np.uint8)
        for i, f in enumerate([self.frame(), blank, self.frame(), self.frame(), blank]):
            self.assertIsNone(self.finder(f, now=i*0.04))

    def test_fast_motion_after_confirmation_and_jump(self):
        for i, x in enumerate([340, 360, 380, 415]):
            result = self.finder(self.frame(x, food=True), now=i*0.04)
            if i < 2:
                self.assertIsNone(result)
            else:
                self.assertAlmostEqual(result.center[0], x, delta=3)
        jump = self.frame(800)
        self.assertAlmostEqual(self.finder(jump, now=.17).center[0],415,delta=3)
        self.assertAlmostEqual(self.finder(jump, now=.21).center[0],415,delta=3)
        self.assertAlmostEqual(self.finder(jump, now=.25).center[0],800,delta=3)
        self.assertIsNone(self.finder(self.frame(color=(55,68,102)), now=.6))

    def test_hand_beside_pan_and_partial_cover(self):
        f=self.frame(food=True)
        cv2.rectangle(f, (60,290), (200,330), (40,40,40), -1)
        cv2.ellipse(f, (152,307), (100,54), 7, 0, 360, (57,86,132), -1)
        cv2.ellipse(f, (775,309), (192,146), 0, 0, 360, (64,90,135), -1)
        found=self.finder.find(f)
        self.assertIsNotNone(found)
        self.assertAlmostEqual(found.center[0],350,delta=12)


if __name__ == "__main__":
    unittest.main()
