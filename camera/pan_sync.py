"""コンロ用。野菜を個体ごとに追い、同じフレームのパンに対する位置を送る。"""
from dataclasses import dataclass, field
from math import hypot

from pan_detect import pan_distance
from veg_orient import SteadyAngle, carrot_angle_sure


@dataclass
class Track:
    number: int
    kind: str
    last: float
    uv: tuple
    offset: tuple | None
    angle: SteadyAngle = field(default_factory=SteadyAngle)
    hits: int = 1
    velocity: tuple = (0., 0.)

    def position(self, center):
        if center is None or self.offset is None:
            return self.uv
        return center[0] + self.offset[0], center[1] + self.offset[1]

    def message(self, center):
        u, v = self.position(center)
        item = dict(item=self.kind, trackId=self.number, x=round(u, 5), y=round(v, 5))
        if center is not None and self.offset is not None:
            item["inPan"] = True
        if self.angle.value is not None:
            item["rot"] = round(self.angle.value, 1)
        return item


class PanTracker:
    """パン内は中心からの距離、外は台の位置で照合。短い見失いの間もパンの移動に追従。"""
    def __init__(self, hold=0.32):
        self.hold = hold
        self.tracks = []
        self.next_id = 1

    def update(self, frame, detections, pan, mapping, relative_uv, now):
        center = mapping.to_stove(pan.center) if pan is not None else None
        self.tracks = [t for t in self.tracks if now - t.last <= self.hold]
        observations = []
        for d in detections:
            uv = mapping.to_stove(d.center)
            offset = None
            if center is not None and pan_distance(pan, d.center) <= 1.0:
                offset = relative_uv(d.center, pan, mapping)
                uv = center[0] + offset[0], center[1] + offset[1]
            elif not (-0.15 <= uv[0] <= 1.15 and -0.05 <= uv[1] <= 1.05):
                continue
            observations.append((d, uv, offset))

        # 近い組から一対一にする。検出順（確信度）が変わっても番号を入れ替えない。
        pairs = []
        for i, t in enumerate(self.tracks):
            u, v = t.position(center)
            dt = min(0.12, now - t.last)
            for j, (d, uv, offset) in enumerate(observations):
                if t.kind != d.cls:
                    continue
                du, dv = uv[0] - u, uv[1] - v
                cost = hypot(du - t.velocity[0] * dt, dv - t.velocity[1] * dt)
                if cost < 0.24 + dt:
                    pairs.append((cost, i, j))
        used, matched = set(), {}
        for _, i, j in sorted(pairs):
            if i not in used and j not in matched:
                used.add(i)
                matched[j] = self.tracks[i]

        # 1 回しか出なかった誤検出は残さない。既に確定した物だけ一瞬の遮蔽を補う。
        self.tracks = [t for i, t in enumerate(self.tracks) if i in used or t.hits >= 2]
        visible, labels = [], []
        for j, (d, uv, offset) in enumerate(observations):
            t = matched.get(j)
            if t is None:
                t = Track(self.next_id, d.cls, now, uv, offset)
                self.tracks.append(t)
                self.next_id += 1
            else:
                prev = t.position(center)
                dt = max(0.01, now - t.last)
                t.velocity = tuple(0.5 * speed + 0.5 * (a - b) / dt for speed, a, b in zip(t.velocity, uv, prev))
                t.uv, t.offset, t.last = uv, offset, now
                t.hits += 1
            if d.cls == 'carrot':
                measured = carrot_angle_sure(frame, (d.x1, d.y1, d.x2, d.y2), mapping.to_mm)
                if measured is not None:
                    t.angle.update(measured[0], sure=measured[1])
            if t.hits >= 2:
                visible.append(d)
                labels.append(t.message(center))

        sent = [t.message(center) for t in self.tracks if t.hits >= 2]
        if center is not None:
            sent.append(dict(item='pan', x=round(center[0], 5), y=round(center[1], 5)))
        return visible, labels, sent
