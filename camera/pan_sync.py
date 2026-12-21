"""センター・コンロ共通。野菜を個体ごとに追い、同じフレームのパンに対する位置を送る。"""
from dataclasses import dataclass, field
from math import dist, hypot

from calibration import load_layout
from pan_detect import pan_distance
from veg_orient import SteadyAngle, carrot_angle_sure


# 追跡の距離は従来どおりコンロ座標で計算し、カメラをまたぐ通信だけ台の mm にする。
_layout = load_layout()
TABLE_MM = _layout["台"]
STOVE_X_MM, STOVE_Y, STOVE_WIDTH, STOVE_DEPTH = _layout["置き場"]["コンロ"]


def table_mm(u, v):
    return round(STOVE_X_MM + u * STOVE_WIDTH, 2), round(v * (STOVE_Y + STOVE_DEPTH), 2)


class CenterMapping:
    def __init__(self, calib):
        self.calib = calib

    def to_mm(self, point):
        if self.calib.has_table:
            return self.calib.to_table(point)
        u, v = self.calib.to_board(point)
        x, y, w, h = self.calib.place("まな板")
        return x + u * w, y + v * h

    def to_stove(self, point):
        x, y = self.to_mm(point)
        return (x - STOVE_X_MM) / STOVE_WIDTH, y / (STOVE_Y + STOVE_DEPTH)

    # フライパンからの位置（pan_offset_uv）で使う。センターは台の mm から直接なので、ずれ合わせ前・後の区別がない（12-21）
    to_stove_raw = to_stove


def observation_frame(camera, captured_at, mapping, detections, labels, pan=None, hands=(), pan_held=False):
    """今回の実測だけ。種類は投票前の生の候補、位置はパン内の相対補正後。"""
    items = []
    for d, label in zip(detections, labels, strict=True):
        x, y = table_mm(label["x"], label["y"])
        size = dist(mapping.to_mm((d.x1, d.y1)), mapping.to_mm((d.x2, d.y2)))
        item = dict(label, item=d.cls, x=x, y=y, sizeMm=round(size, 2), confidence=float(d.conf))
        if any(x1 <= d.center[0] <= x2 and y1 <= d.center[1] <= y2 for _, (x1, y1, x2, y2) in hands):
            item["occluded"] = True
        items.append(item)
    event = dict(event="observations", camera=camera, capturedAt=captured_at, items=items)
    if pan is not None:
        event["pan"] = table_mm(*mapping.to_stove(pan.center))
        if pan_held:
            # 見失って前の位置を送っている。サーバーは、もう片方のカメラが見ていればそちらを使う（12-21）
            event["panHeld"] = True
    return event


@dataclass
class Track:
    number: int
    kind: str
    last: float
    uv: tuple
    offset: tuple | None
    angle: SteadyAngle = field(default_factory=SteadyAngle)
    hits: int = 1
    pending_kind: str | None = None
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
        if self.kind == "carrot" and self.angle.value is not None:
            item["rot"] = round(self.angle.value, 1)
        return item


class PanTracker:
    """パン内は中心からの距離、外は台の位置で照合。短い見失いの間もパンの移動に追従。"""
    def __init__(self, hold=0.32, *, shared=False):
        self.shared = shared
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
            elif self.shared:
                x, y = mapping.to_mm(d.center)
                if not (0 <= x <= TABLE_MM[0] and 0 <= y <= TABLE_MM[1]):
                    continue
            elif not (-0.15 <= uv[0] <= 1.15 and -0.05 <= uv[1] <= 1.05):
                continue
            observations.append((d, uv, offset))

        # 近い組から一対一にする。検出順（確信度）が変わっても番号を入れ替えない。
        pairs = []
        for i, t in enumerate(self.tracks):
            u, v = t.position(center)
            dt = min(0.12, now - t.last)
            for j, (d, uv, offset) in enumerate(observations):
                du, dv = uv[0] - u, uv[1] - v
                cost = hypot(du - t.velocity[0] * dt, dv - t.velocity[1] * dt)
                # 種類の違いはペナルティ。ほぼ同じ所なら、誤認した 1 枚でも位置を更新する。
                # 12-21：0.045 だと、動かしているあいだレタスを見失った 1 枚で、近くのにんじんにレタスの番号を付けた
                if t.kind != d.cls:
                    cost += 0.18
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
                if t.pending_kind == d.cls:
                    t.kind = d.cls
                t.pending_kind = d.cls if t.kind != d.cls else None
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


def best_per_kind(detections, per_kind, *, multi=False):
    """野菜の種類ごとに、いちばん自信のある物から per_kind 個だけ残す。
    同じ所が 2 つの種類に見えたとき（ピーマンの上にブロッコリーの枠が重なる など）は、自信の高いほうだけ残す"""
    kept = []
    for d in sorted(detections, key=lambda d: d.conf, reverse=True):
        same_kind = sum(1 for k in kept if k.cls == d.cls)
        # 重なっていても中心の離れた野菜は別の物。ほぼ同じ枠の二重検出だけを捨てる。
        if (per_kind and same_kind >= per_kind) or any(overlap(d, k) > (0.85 if multi else 0.5) for k in kept):
            continue
        kept.append(d)
    return kept


def overlap(a, b):
    """2 つの枠が、小さいほうの何割くらい重なっているか（0〜1）"""
    width = max(0.0, min(a.x2, b.x2) - max(a.x1, b.x1))
    height = max(0.0, min(a.y2, b.y2) - max(a.y1, b.y1))
    smaller = min((a.x2 - a.x1) * (a.y2 - a.y1), (b.x2 - b.x1) * (b.y2 - b.y1))
    return width * height / smaller if smaller > 0 else 0.0
