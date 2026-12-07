"""side_view.py のテスト（カメラ・学習モデルなしで動く。2026-12-07）

    .venv\\Scripts\\python -m unittest camera\\test_side_view.py      （Windows）
    .venv/bin/python -m unittest camera/test_side_view.py           （Mac）

作り物の枠で試す。映像は 1280×720、まな板の上面の線は 手前 (400, 500) → 奥 (880, 500)（480 画素 = 160 mm → 1 画素 = 1/3 mm）
"""
import sys
import unittest
from dataclasses import dataclass
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import side_view as sv  # noqa: E402

BOARD_Y = 500.0
PX_PER_MM = 3.0  # 480 画素 / 160 mm


@dataclass
class Box:
    """detect.Det と同じ形の、作り物の枠"""
    cls: str
    x1: float
    y1: float
    x2: float
    y2: float
    conf: float = 0.9


def box(cls, center_mm_along, bottom_mm, height_mm, width_mm=40.0):
    """まな板の手前から center_mm_along（mm）の所に、下のはし bottom_mm・高さ height_mm の物の枠を作る"""
    cx = 400 + center_mm_along * PX_PER_MM
    half = width_mm * PX_PER_MM / 2
    y2 = BOARD_Y - bottom_mm * PX_PER_MM
    y1 = y2 - height_mm * PX_PER_MM
    return Box(cls, cx - half, y1, cx + half, y2)


def scale():
    return sv.SideScale((400, BOARD_Y), (880, BOARD_Y), board_depth_mm=160)


class ScaleTest(unittest.TestCase):
    def test_物差し(self):
        s = scale()
        self.assertAlmostEqual(s.mm_per_px, 1 / 3, places=6)
        self.assertAlmostEqual(s.along(640), 0.5)
        self.assertAlmostEqual(s.height_mm(640, BOARD_Y - 30), 10.0)
        self.assertEqual(s.tilt_degrees(), 0.0)

    def test_まな板の外は見ない(self):
        s = scale()
        far_away = Box("carrot", 1100, 400, 1180, 500)  # 線の奥のはしより、ずっと奥
        hand = box("hand", 80, 0, 30)
        self.assertEqual(sv.measure([far_away, hand], s), [])

    def test_ななめすぎる線(self):
        s = sv.SideScale((400, 300), (480, 700))
        self.assertGreater(s.tilt_degrees(), 30)


class HeightTest(unittest.TestCase):
    def test_置いてある_持ち上げている(self):
        s = scale()
        objects = sv.measure([box("carrot", 40, 0, 25), box("pepper", 120, 50, 40), box("lettuce", 80, 10, 30)], s)
        states = {o.cls: o.state for o in objects}
        self.assertEqual(states, {"carrot": "on_board", "pepper": "lifted", "lettuce": "near"})
        pepper = next(o for o in objects if o.cls == "pepper")
        self.assertAlmostEqual(pepper.bottom_mm, 50, places=3)
        self.assertAlmostEqual(pepper.height_mm, 40, places=3)
        self.assertAlmostEqual(pepper.along, 0.75, places=3)


class StackTest(unittest.TestCase):
    def test_積み重なった下の物を数える(self):
        s = scale()
        lower = box("carrot", 60, 0, 20)
        upper = box("carrot", 62, 18, 20)  # 下の上にのっている
        self.assertEqual(sv.hidden_by_stacking(sv.measure([lower, upper], s)), 1)

    def test_3段(self):
        s = scale()
        boxes = [box("carrot", 60, 0, 15), box("carrot", 60, 14, 15), box("carrot", 61, 28, 15)]
        self.assertEqual(sv.hidden_by_stacking(sv.measure(boxes, s)), 2)

    def test_横にならんでいるだけは重なりではない(self):
        s = scale()
        # 横から見ると重なって見えるが、どちらもまな板に置いてある（台の長い向きに、前後にならんでいる）
        a = box("carrot", 60, 0, 20)
        b = box("pepper", 65, 0, 30)
        self.assertEqual(sv.hidden_by_stacking(sv.measure([a, b], s)), 0)

    def test_はなれた所の物は別(self):
        s = scale()
        a = box("carrot", 20, 0, 20)
        b = box("carrot", 140, 18, 20)
        self.assertEqual(sv.hidden_by_stacking(sv.measure([a, b], s)), 0)


def run(cut, frames, vegetables, s):
    """frames：[(時刻, 刃の下のはしの高さ mm か None)]。見つけた CutEvent のリスト"""
    found = []
    for t, blade in frames:
        knife = None
        if blade is not None:
            knife = sv.measure([box("knife", 80, blade, 60, width_mm=30)], s)[0]
        veg = sv.measure(vegetables, s)
        e = cut.update(knife, veg, t)
        if e:
            found.append(e)
    return found


class KnifeCutTest(unittest.TestCase):
    def test_速く振り下ろして切る(self):
        s = scale()
        carrot = box("carrot", 80, 0, 25, width_mm=60)
        frames = [(0.00, 80), (0.05, 60), (0.10, 30), (0.15, 10), (0.20, 2)]
        found = run(sv.KnifeCut(), frames, [carrot], s)
        self.assertEqual(len(found), 1)
        self.assertEqual(found[0].reason, "切った")
        self.assertEqual(found[0].item, "carrot")
        self.assertAlmostEqual(found[0].along, 0.5, places=2)

    def test_ゆっくり押して切る(self):
        s = scale()
        carrot = box("carrot", 80, 0, 25, width_mm=60)
        frames = [(t / 10, max(1.0, 26 - t * 0.9)) for t in range(0, 31)]  # 3 秒かけて 26 mm → 1 mm
        found = run(sv.KnifeCut(), frames, [carrot], s)
        self.assertEqual([e.reason for e in found], ["切った"])

    def test_野菜の途中で止めたら切っていない(self):
        s = scale()
        carrot = box("carrot", 80, 0, 25, width_mm=60)
        frames = [(0.0, 30), (0.5, 20), (1.0, 12), (1.5, 12), (2.0, 13)]
        cut = sv.KnifeCut()
        self.assertEqual(run(cut, frames, [carrot], s), [])
        self.assertGreater(cut.progress, 0.4)  # 半分くらいまで入っている
        self.assertLess(cut.progress, 0.7)

    def test_野菜がないのに置いただけは数えない(self):
        s = scale()
        frames = [(t / 10, max(1.0, 30 - t * 2)) for t in range(0, 20)]  # ゆっくり下ろす
        self.assertEqual(run(sv.KnifeCut(), frames, [], s), [])

    def test_野菜なしの速い振り下ろし(self):
        s = scale()
        frames = [(0.00, 70), (0.10, 45), (0.20, 15), (0.28, 2)]
        found = run(sv.KnifeCut(), frames, [], s)
        self.assertEqual([e.reason for e in found], ["振り下ろし"])

    def test_続けて2回切る_同じ1回を2回数えない(self):
        s = scale()
        carrot = box("carrot", 80, 0, 25, width_mm=60)
        frames = [(0.0, 40), (0.1, 2), (0.15, 1), (0.2, 2),  # 1 回目（まな板に当たったまま数フレーム）
                  (1.0, 40), (1.1, 2)]                       # 2 回目
        found = run(sv.KnifeCut(), frames, [carrot], s)
        self.assertEqual(len(found), 2)

    def test_見失っても上にあった記録で数える(self):
        s = scale()
        carrot = box("carrot", 80, 0, 25, width_mm=60)
        frames = [(0.0, 50), (0.1, None), (0.2, None), (0.3, 2)]  # 速くてぶれて途中を見失う
        found = run(sv.KnifeCut(), frames, [carrot], s)
        self.assertEqual([e.reason for e in found], ["切った"])

    def test_持ち上げている野菜は切れない(self):
        s = scale()
        lifted = box("carrot", 80, 40, 25, width_mm=60)  # 手で持ち上げている
        frames = [(0.0, 80), (1.0, 70), (2.0, 2)]  # ゆっくり（振り下ろしでもない）
        self.assertEqual(run(sv.KnifeCut(), frames, [lifted], s), [])


class EventsTest(unittest.TestCase):
    def test_サーバーへ送る形(self):
        s = scale()
        objects = sv.measure([box("carrot", 60, 0, 20), box("carrot", 60, 18, 20), box("knife", 120, 60, 50)], s)
        events = sv.events_for_server(objects, sv.CutEvent("切った", "carrot", 0.375))
        kinds = [e["event"] for e in events]
        self.assertEqual(kinds[:2], ["swing", "cut_side"])
        self.assertEqual(kinds.count("height"), 2)  # 包丁は高さを送らない
        self.assertIn({"event": "stack", "zone": "board", "hidden": 1}, events)


if __name__ == "__main__":
    unittest.main()
