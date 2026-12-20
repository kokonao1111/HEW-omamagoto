"""serve_watch.CoverWatch のテスト（カメラなし）。 python camera/test_serve_watch.py"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from serve_watch import CoverWatch  # noqa: E402


def run(watch, samples, step=0.1, start=0.0):
    """(明るさ, 秒数) の並びを、step 秒ごとに入れる。変わった所を (時刻, placed) で返す"""
    t, out = start, []
    for brightness, seconds in samples:
        for _ in range(round(seconds / step)):
            changed = watch.update(brightness, t)
            if changed is not None:
                out.append((round(t, 1), changed))
            t += step
    return out, t


def test_place_and_remove():
    w = CoverWatch(ratio=0.4, hold=2.0, release=1.0, learn_seconds=1.0)
    out, _ = run(w, [(200, 1.5), (30, 3.0), (200, 2.0)])
    assert [p for _, p in out] == [True, False], out
    assert w.base == 200


def test_hand_wave_is_ignored():
    w = CoverWatch(hold=2.0)
    out, _ = run(w, [(200, 1.5), (20, 0.8), (200, 1.0), (20, 1.0), (200, 1.0)])
    assert out == [], out


def test_short_light_leak_keeps_placed():
    # 置いたあと、一瞬明るくなっても（皿を少しずらした）どけたにしない
    w = CoverWatch(hold=2.0, release=1.0)
    out, _ = run(w, [(200, 1.5), (30, 3.0), (200, 0.5), (30, 2.0)])
    assert [p for _, p in out] == [True], out


def test_relearn():
    w = CoverWatch()
    run(w, [(200, 1.5)])
    w.relearn()
    run(w, [(80, 1.5)])
    assert w.base == 80


if __name__ == "__main__":
    for name, fn in list(globals().items()):
        if name.startswith("test_"):
            fn()
            print("ok", name)
