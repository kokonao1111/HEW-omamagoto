"""提供の台（お客さんのモニターの前）に、皿を置いたかを見る（2026-12-21）。

台の中にかくした iPhone のカメラが、天板の小さな穴（か半透明の板）ごしに上を見る。
皿を置くと、カメラの上がふさがれて暗くなる。暗いのが hold 秒つづいたら「置いた」、明るくもどったら「どけた」をサーバーへ送る。
手を一瞬かざしただけでは、すぐ明るくもどるので送らない。AI は使わない（明るさだけ）。

送るもの（6.3）：{"event": "counter", "placed": true} / {"event": "counter", "placed": false}
サーバーは placed: true を受けると採点して serve を出す（皿を置き直しても、いったんどけるまでは 2 回出さない）。

使い方：
  Windows（DroidCam で iPhone をカメラにする。番号は tools/list_cameras.py で確かめる）
    .venv\\Scripts\\python.exe camera\\serve_watch.py --camera 6 --server ws://localhost:9000/camera
  Mac（連係カメラ。iPhone は画面を下・背面のカメラを上に向けて置く）
    .venv/bin/python camera/serve_watch.py --camera 1 --server ws://localhost:9000/camera
  --server を付けなければ、送る中身を画面に出すだけ（サーバーなしでためせる）

窓のキー：
  b = 今の明るさを「何も置いていない明るさ」として覚え直す（起動したときは、はじめの 1 秒で自動で覚える）
  s = ためしに「置いた」を送る（どけたも続けて送る）
  q / Esc = 終わる
"""
import argparse
import sys
import time
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from camera_source import open_or_exit  # noqa: E402
from sender import Sender  # noqa: E402


class CoverWatch:
    """明るさから、皿が置かれているかを決める。カメラなしでテストできるように、明るさと時刻だけを受け取る"""

    def __init__(self, ratio=0.4, hold=2.0, release=1.0, learn_seconds=1.0):
        self.ratio = ratio  # 何も置いていない明るさの、この割合より暗ければ「ふさがっている」
        self.hold = hold  # ふさがっているのが、この秒数つづいたら「置いた」
        self.release = release  # 置いたあと、明るいのがこの秒数つづいたら「どけた」
        self.learn_seconds = learn_seconds
        self.base = None  # 何も置いていない明るさ
        self._learning = []
        self._learn_start = None
        self.placed = False
        self._since = None  # 今の状態（暗い・明るい）が始まった時刻

    def relearn(self):
        """何も置いていない明るさを、覚え直す（今から learn_seconds のあいだの平均）"""
        self.base = None
        self._learning = []
        self._learn_start = None

    def covered(self, brightness):
        return self.base is not None and brightness < self.base * self.ratio

    def update(self, brightness, now):
        """1 コマ分。状態が変わったら True（置いた）/ False（どけた）、変わらなければ None"""
        if self.base is None:
            if self._learn_start is None:
                self._learn_start = now
            self._learning.append(brightness)
            if now - self._learn_start >= self.learn_seconds:
                self.base = max(float(np.mean(self._learning)), 1.0)
            return None
        dark = self.covered(brightness)
        if dark != self.placed:
            # 今の状態とちがう。それが続いた時間を数える
            if self._since is None:
                self._since = now
            if now - self._since >= (self.hold if dark else self.release):
                self.placed = dark
                self._since = None
                return dark
        else:
            self._since = None
        return None


def brightness_of(frame):
    """映像のまん中（縦横の半分）の明るさ（0〜255）。はしは台の中の暗い所が写りやすいので使わない"""
    h, w = frame.shape[:2]
    center = frame[h // 4: h * 3 // 4, w // 4: w * 3 // 4]
    return float(cv2.cvtColor(center, cv2.COLOR_BGR2GRAY).mean())


def draw(frame, watch, brightness, connected):
    view = frame.copy()
    h, w = view.shape[:2]
    cv2.rectangle(view, (w // 4, h // 4), (w * 3 // 4, h * 3 // 4), (255, 255, 0), 1)
    if watch.base is None:
        state, color = "LEARNING (empty)", (200, 200, 200)
    elif watch.placed:
        state, color = "PLACED", (0, 255, 0)
    elif watch.covered(brightness):
        state, color = "covered...", (0, 200, 255)
    else:
        state, color = "empty", (255, 255, 255)
    base = f"{watch.base:.0f}" if watch.base is not None else "-"
    lines = [state, f"brightness {brightness:.0f} / empty {base} (dark < {watch.ratio:.0%})",
             "server: " + ("connected" if connected else "-"), "b=relearn  s=test  q=quit"]
    for i, text in enumerate(lines):
        y = 30 + i * 28
        cv2.putText(view, text, (12, y), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 0, 0), 4)
        cv2.putText(view, text, (12, y), cv2.FONT_HERSHEY_SIMPLEX, 0.7, color if i == 0 else (255, 255, 255), 2)
    return view


def main():
    ap = argparse.ArgumentParser(description="提供の台に皿を置いたかを、台の中のカメラの明るさで見る")
    ap.add_argument("--camera", default="0", help="カメラの番号か、映像の URL")
    ap.add_argument("--server", help="サーバー（例 ws://localhost:9000/camera）。なければ画面に出すだけ")
    ap.add_argument("--ratio", type=float, default=0.4, help="何も置いていない明るさの、この割合より暗ければふさがっている")
    ap.add_argument("--hold", type=float, default=2.0, help="ふさがって、この秒数たったら「置いた」")
    ap.add_argument("--release", type=float, default=1.0, help="置いたあと、明るくなって、この秒数たったら「どけた」")
    ap.add_argument("--no-window", action="store_true", help="窓を出さない")
    args = ap.parse_args()

    cap = open_or_exit(args.camera, 640, 480)
    sender = Sender(args.server, device="serve-cam")
    watch = CoverWatch(ratio=args.ratio, hold=args.hold, release=args.release)
    print("はじめの 1 秒で、何も置いていない明るさを覚えます。台に何ものせないでください")
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                time.sleep(0.05)
                continue
            now = time.time()
            b = brightness_of(frame)
            changed = watch.update(b, now)
            if changed is not None:
                sender.send({"event": "counter", "placed": changed})
                print("置いた" if changed else "どけた")
            if args.no_window:
                continue
            cv2.imshow("serve_watch", draw(frame, watch, b, sender.connected))
            key = cv2.waitKey(1) & 0xFF
            if key in (ord("q"), 27):
                break
            if key == ord("b"):
                watch.relearn()
                print("何も置いていない明るさを覚え直します")
            if key == ord("s"):
                sender.send({"event": "counter", "placed": True})
                sender.send({"event": "counter", "placed": False})
                print("ためしに 置いた・どけた を送った")
    finally:
        cap.release()
        cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
