"""実機なしで、パンの移動、同種の野菜、遮蔽、画面の向きを検証する。"""
import sys
import tempfile
import unittest
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from detect import Det
from pan_detect import Pan, PanFinder
from calibration import Calibration
from pan_sync import CenterMapping, PanTracker, observation_frame
from veg_watch import StoveMapping, best_per_kind, pan_offset_uv, pan_relative_uv


def veg(x, y=300, kind="pepper", confidence=0.9):
    return Det(kind, confidence, x - 10, y - 10, x + 10, y + 10)


class PanSyncTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.mapping = StoveMapping((1000, 600), Path(tmp.name) / "cam.json")
        self.tracker = PanTracker()
        self.frame = np.zeros((600, 1000, 3), np.uint8)

    def send(self, now, cx, detections):
        pan = Pan((cx, 300), (200, 160), 0, 1) if cx is not None else None
        return self.tracker.update(self.frame, detections, pan, self.mapping, pan_offset_uv, now)[2]

    def test_same_kind_moves_with_pan_even_when_detection_order_changes(self):
        self.send(0, 350, [veg(310), veg(390)])
        first = self.send(.05, 350, [veg(310), veg(390)])
        moved = self.send(.10, 750, [veg(790), veg(710)])
        self.assertEqual(len(moved), 3)
        self.assertEqual(moved[2]['item'], 'pan')
        for i in (0, 1):
            self.assertEqual(first[i]['trackId'], moved[i]['trackId'])
            self.assertTrue(moved[i]['inPan'])
            self.assertAlmostEqual(moved[i]['x'] - first[i]['x'], .4)
        self.assertLess(moved[0]['x'], moved[1]['x'])

    def test_one_hidden_piece_follows_pan_then_expires(self):
        self.send(0, 400, [veg(360), veg(440)])
        initial = self.send(.05, 400, [veg(360), veg(440)])
        occluded = self.send(.15, 500, [veg(540)])
        self.assertAlmostEqual(occluded[0]['x'] - initial[0]['x'], .1)
        self.assertEqual(occluded[1]['trackId'], initial[1]['trackId'])
        self.send(.25, 500, [veg(540)])
        final = self.send(.40, 500, [veg(540)])
        self.assertEqual([item['item'] for item in final], ['pepper', 'pan'])
        self.assertEqual(final[0]['trackId'], initial[1]['trackId'])
        self.assertEqual(self.send(.8, None, []), [])

    def test_multiple_kinds_no_pan_and_unconfirmed_ghost(self):
        group = [veg(260), veg(340), veg(600, kind="broccoli")]
        self.send(0, None, group)
        items = self.send(.05, None, group + [veg(930)])
        self.assertEqual(len(items), 3)
        self.assertEqual(len({it['trackId'] for it in items}), 3)
        self.assertFalse(any(it.get('inPan') for it in items))
        self.assertEqual(len(self.send(.1, None, group)), 3)

    def test_wrong_label_keeps_local_id(self):
        self.send(0, None, [veg(360, kind="eggplant")])
        initial = self.send(.05, None, [veg(370, kind="eggplant")])
        wrong = self.send(.10, None, [veg(380, kind="onion")])
        final = self.send(.15, None, [veg(390, kind="eggplant")])
        self.assertEqual([i["trackId"] for i in initial + wrong + final], [1, 1, 1])
        self.assertAlmostEqual(wrong[0]["x"], .38)

    def test_shared_center_and_stove_coordinates(self):
        with tempfile.TemporaryDirectory() as tmp:
            calib = Calibration(Path(tmp) / "center.json", (900, 340))
            calib.corners["table"] = [(0, 340), (900, 340), (900, 0), (0, 0)]
            calib._update_homography()
            center = CenterMapping(calib)
            self.mapping.corners = [(0, 240), (230, 240), (230, 0), (0, 0)]
            snapshots = []
            for name, mapping, group in [
                ("center", center, [veg(460, 210), veg(700, 210)]),
                ("stove", self.mapping, [veg(-200, 118), veg(40, 118)]),
            ]:
                tracker = PanTracker(shared=True)
                tracker.update(self.frame, group, None, mapping, None, 1)
                visible, labels, _ = tracker.update(self.frame, group, None, mapping, None, 1.05)
                hands = [((700, 210), (670, 190, 740, 240))] if name == "center" else []
                event = observation_frame(name, 1050, mapping, visible, labels, hands=hands)
                self.assertEqual(event["capturedAt"], 1050)
                self.assertEqual([i["trackId"] for i in event["items"]], [1, 2])
                self.assertEqual(event["items"][1].get("occluded", False), name == "center")
                snapshots.append([(i["x"], i["y"]) for i in event["items"]])
                visible, labels, held = tracker.update(self.frame, [], None, mapping, None, 1.1)
                self.assertEqual(len(held), 2)
                self.assertEqual(observation_frame(name, 1100, mapping, visible, labels)["items"], [])
            self.assertEqual(snapshots[0], [(460, 130), (700, 130)])
            self.assertEqual(snapshots[0], snapshots[1])

    def test_per_kind_limit_and_duplicate_boxes(self):
        dets = [veg(350), veg(351), veg(400), veg(500, kind="lettuce")]
        self.assertEqual(len(best_per_kind(dets, 1)), 2)
        self.assertEqual(len(best_per_kind(dets, 0, multi=True)), 3)

    def test_rim_and_axes(self):
        pan = Pan((500, 300), (200, 160), 0, 1)
        self.assertEqual(self.mapping.to_stove((750, 150)), (.75, .75))
        self.assertAlmostEqual(pan_offset_uv((550, 300), pan, self.mapping)[0] * 230, 45)
        self.assertAlmostEqual(pan_offset_uv((500, 260), pan, self.mapping)[1] * 248, 45)
        self.assertAlmostEqual(pan_relative_uv((500, 300), pan, self.mapping)[0], .5)
        self.send(0, 500, [veg(520), veg(700)])
        items = self.send(.05, 500, [veg(520), veg(700)])
        self.assertTrue(items[0]['inPan'])
        self.assertNotIn('inPan', items[1])

    def test_pan_finder_on_moving_ellipse(self):
        finder = PanFinder(smooth=0)
        for x in (300, 375, 450):
            self.frame.fill(210)
            cv2.ellipse(self.frame, (x, 300), (130, 95), 0, 0, 360, (30, 30, 30), -1)
            pan = finder(self.frame)
            self.assertIsNotNone(pan)
            self.assertAlmostEqual(pan.center[0], x, delta=2)


if __name__ == '__main__':
    unittest.main()
