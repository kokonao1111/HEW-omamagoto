import tempfile
from pathlib import Path
from unittest import TestCase, mock

import cv2
import numpy as np

import shoot_stove as ui
import stove


class StoveTest(TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.frame = np.full((360, 640, 3), 190, dtype=np.uint8)
        cv2.circle(self.frame, (320, 180), 120, (35, 35, 35), -1)
        self.box = {0: (200, 60, 440, 300)}

    def test_suggestions_and_exposure(self):
        boxes = ui.Suggest()(self.frame)
        self.assertIn(0, boxes)
        np.testing.assert_allclose(boxes[0], self.box[0], atol=6)
        reason, small = ui.check(self.frame, boxes, (0,), None)
        self.assertIsNone(reason)
        self.assertIsNotNone(ui.check(self.frame, boxes, (0,), small)[0])
        self.assertIsNotNone(ui.check(self.frame, boxes, (), None)[0])

    def test_only_pan_and_empty_labels(self):
        boxes = {1: (250, 110, 315, 220), **self.box}
        with self.assertRaises(ValueError):
            ui.save(self.root, 3, self.frame, boxes)
        img = ui.save(self.root, 1, self.frame, self.box)
        bg = ui.save(self.root, 9, self.frame+5, {})
        rec = stove.dataset(self.root)
        self.assertEqual(len(rec["train"]), 1)
        self.assertFalse(stove.report(rec))
        self.assertEqual(stove.label_path(bg).read_text(), "")
        self.assertEqual(set(stove.read_boxes(stove.label_path(img), (0,))), {0})
        img.with_suffix(".skip").touch()
        self.assertEqual(sum(ui.counts_at(self.root)), 1)
        self.assertEqual(len(stove.dataset(self.root)["train"]), 0)

    def test_bad_labels_and_duplicate_split(self):
        img = ui.save(self.root, 0, self.frame, self.box)
        ui.save(self.root, 5, self.frame, self.box)
        with self.assertRaisesRegex(ValueError, "重複"):
            stove.dataset(self.root)
        stove.label_path(img).write_text("2 0.9 0.5 0.4 0.4")
        with self.assertRaisesRegex(ValueError, "不正"):
            stove.dataset(self.root)

    def test_no_auto_save_then_manual(self):
        cap = mock.Mock()
        cap.read.return_value = (True, self.frame)
        with mock.patch.object(ui, "Suggest", return_value=lambda f: self.box), \
             mock.patch.object(ui.cv2, "getWindowProperty", return_value=1), \
             mock.patch.object(ui, "show", side_effect=["ÿ"]*6 + ["q"]):
            ui.capture(cap, self.root, ui.Editor())
        self.assertEqual(sum(ui.counts_at(self.root)), 0)
        with mock.patch.object(ui, "Suggest", return_value=lambda f: self.box), \
             mock.patch.object(ui.cv2, "getWindowProperty", return_value=1), \
             mock.patch.object(ui, "show", side_effect=["f", "\r", "q"]):
            ui.capture(cap, self.root, ui.Editor())
        self.assertEqual(sum(ui.counts_at(self.root)), 1)

    def test_drag_box(self):
        editor = ui.Editor()
        editor.edit(self.frame, {}, (0,))
        editor.mouse(cv2.EVENT_LBUTTONDOWN, 466, 360, 0, None)
        editor.mouse(cv2.EVENT_LBUTTONUP, 391, 210, 0, None)
        self.assertEqual(editor.boxes[0], (250, 100, 300, 200))
