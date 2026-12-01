"""包丁を振り下ろした瞬間を見つけて、すぐに swing を送るための判定（2026-12-01）。

cut（切った）は「手がはなれて 0.5 秒たって、ピースの数が増えたら」なので、少しおくれる。
振り下ろしは、その場で見せたいので、包丁（見えなければ手）の動きだけで決める：
  1. 映像の上で、下へすばやく動きはじめる（1 秒に映像の高さの min_speed 倍より速い）
  2. 止まる（または見えなくなる。速く動くとぶれて、学習モデルが見失うことがある）
  3. そのあいだに、映像の高さの min_drop 倍より下がっていたら「振り下ろした」
  ほかに、1 秒に数回しか見られないときのため：見えなくなって max_gap 秒以内にまた見えたとき、
  見えなくなる前より十分に下にいたら「振り下ろした」（速く振ると、ぶれて途中が映らない）
カメラは台を上から斜めに見ているので、包丁がまな板へ下りると、映像の上では下へ動く。
真上から見るカメラでは、下りる動きがほとんど映らないので使えない。
"""


class SwingDetector:
    def __init__(self, frame_height, min_speed=0.5, min_drop=0.06, stop_ratio=0.35, max_seconds=0.7, cooldown=0.45, max_gap=0.45):
        """
        frame_height : 映像の高さ（画素）
        min_speed    : 振り下ろしとみなす速さ（1 秒に、映像の高さの何倍下がるか）
        min_drop     : 振り下ろしで下がる長さの下限（映像の高さの何倍か）
        stop_ratio   : 速さが min_speed のこの割合より遅くなったら「止まった」
        max_seconds  : これより長く下がり続けるのは、振り下ろしではない（ゆっくり下ろしている）
        cooldown     : 1 回見つけたら、この秒数は次を見つけない（同じ振り下ろしを 2 回数えない）
        max_gap      : 見えなくなってから、この秒数以内にまた見えたら、見えなくなる前とくらべる
        """
        self.height = float(frame_height)
        self.min_speed = min_speed
        self.min_drop = min_drop
        self.stop_ratio = stop_ratio
        self.max_seconds = max_seconds
        self.cooldown = cooldown
        self.last = None          # 前のフレームの (時刻, 高さの割合, 何で見たか)
        self.moving_since = None  # 下へ動きはじめた時刻
        self.start_y = None       # 下へ動きはじめた所
        self.last_fire = -1e9
        self.speed = 0.0          # 今の下向きの速さ（表示用）
        self.lost = None          # 見えなくなる直前の (時刻, 高さの割合, 何で見たか)
        self.max_gap = max_gap

    def update(self, point, now, source="knife"):
        """
        point  : 包丁（または手）の位置（画素）。見えなければ None
        source : 何で見たか（"knife" か "hand"）。途中で変わったら、位置が飛ぶので数え直す
        振り下ろした瞬間なら True を返す
        """
        if point is None:
            # 下へ速く動いている途中で見えなくなった → ぶれて見失った。そこまでで判定する
            fired = self._finish(now, self.last[1] if self.last else None)
            if self.last is not None and not fired:
                self.lost = self.last  # また見えたときに、くらべる
            self.last = None
            return fired

        y = point[1] / self.height
        if self.last is None and self.lost is not None:
            # 見えなくなって、すぐまた見えた：見えなくなる前より十分に下なら、振り下ろし（途中がぶれて映らなかった）
            then, before_y, before_source = self.lost
            self.lost = None
            if before_source == source and now - then <= self.max_gap:
                drop = y - before_y
                if drop >= self.min_drop and drop / max(now - then, 1e-3) >= self.min_speed and now - self.last_fire >= self.cooldown:
                    self.last_fire = now
                    self.last = (now, y, source)
                    self._reset()
                    return True
        if self.last is None or self.last[2] != source:
            self._reset()
            self.last = (now, y, source)
            return False

        dt = max(now - self.last[0], 1e-3)
        self.speed = (y - self.last[1]) / dt
        fired = False
        if self.speed >= self.min_speed:
            if self.moving_since is None:
                self.moving_since, self.start_y = self.last[0], self.last[1]
            elif now - self.moving_since > self.max_seconds:
                self._reset()
        elif self.moving_since is not None:
            if self.speed < self.min_speed * self.stop_ratio:
                fired = self._finish(now, y)
        self.last = (now, y, source)
        return fired

    def _finish(self, now, end_y):
        """下へ動いていたのが止まった（見えなくなった）とき：十分に下がっていれば、振り下ろし"""
        fired = False
        if self.moving_since is not None and end_y is not None:
            drop = end_y - self.start_y
            if drop >= self.min_drop and now - self.last_fire >= self.cooldown:
                fired = True
                self.last_fire = now
        self._reset()
        return fired

    def _reset(self):
        self.moving_since = None
        self.start_y = None
