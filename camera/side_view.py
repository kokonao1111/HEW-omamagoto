"""真横のカメラ（コンロ側から台の長い向きに見る）で、高さ・重なり・包丁で切ったかを判定する、計算だけの部品（2026-12-07）。

カメラも学習モデルも使わない。見つけた物の枠（cls・x1・y1・x2・y2 を持つ物。detect.Det や onnx_detect の結果）を渡すと、
判定の結果を返す。なので、カメラなしでテストできる（camera/test_side_view.py）。side_watch.py から使う予定。

前の判定（side_watch.py の SideSwing）は「映像の高さに対する割合」で見ていた。ここでは、まな板の長さ（mm）を物差しにして
「まな板の上面から何 mm」で見る。カメラの置き方（遠い・近い）が変わっても、同じ値で判定できる。

しくみ：
  1. 物差し（SideScale）：まな板の上面の線（映像の 2 点：手前のはし → 奥のはし）と、まな板の奥行き（mm）から、
     映像の 1 画素が何 mm か、横の位置がまな板の手前から奥のどこ（0〜1）かを決める
  2. 高さ（measure）：物の枠の下のはし・上のはしが、まな板の上面から何 mm か。置いてある・持ち上げている を決める
  3. 重なり（hidden_by_stacking）：横から見て、同じ所で上下に積み重なった物の数。上からのカメラには、いちばん上しか見えない
  4. 包丁（KnifeCut）：刃の下のはしが、野菜の上から、まな板まで通りぬけたら「切った」。速い振り下ろしも見る

まだ無いもの：フライパンの高さ・傾き（学習モデルにフライパンが無い。フライパンを横から学習したら足す）
"""
from dataclasses import dataclass
import math

KNIFE_NAMES = ("knife", "包丁")
HAND_NAMES = ("hand", "手")

# ---- 決めている値（mm・秒）。本物のカメラで試して合わせる ----
SIDE_MARGIN = 0.15        # まな板の線の手前・奥を、線の長さのこの割合だけ広げた所までを見る
ON_BOARD_MM = 6.0         # 下のはしがまな板の上面からこれ以内なら「置いてある」
LIFTED_MM = 15.0          # これより上なら「持ち上げている」
STACK_GAP_MM = 8.0        # 上の物の下のはしが、下の物の上のはしからこれ以内なら「上にのっている」
STACK_OVERLAP = 0.4       # 横から見て、せまいほうの幅のこの割合以上重なっていたら、同じ所にある
UP_MM = 40.0              # 刃の下のはしがこれより上にあれば「振り上げている」
TOUCH_MM = 4.0            # これより下まで下りたら「まな板に当たった」
FALL_SECONDS = 0.35       # 振り上げた高さを最後に通ってから、まな板に着くまでがこれ以内なら「振り下ろし」
CUT_SECONDS = 5.0         # 刃が野菜の上にあってから、まな板に着くまでの長さの上限（ゆっくり押して切る）
ABOVE_VEG_MM = 3.0        # 刃の下のはしが、野菜の上のはしからこれ以内の下までなら「野菜の上にある」
COOLDOWN = 0.5            # 1 回見つけたら、この秒数は次を見つけない
HISTORY_SECONDS = 0.8     # 振り下ろしを見るために覚えておく長さ


class SideScale:
    """まな板の上面の線（映像の 2 点。手前のはし → 奥のはし）を物差しにする"""

    def __init__(self, near, far, board_depth_mm=160.0):
        self.near = (float(near[0]), float(near[1]))
        self.far = (float(far[0]), float(far[1]))
        self.board_depth_mm = float(board_depth_mm)
        dx, dy = self.far[0] - self.near[0], self.far[1] - self.near[1]
        self.length_px = math.hypot(dx, dy)
        if self.length_px < 1:
            raise ValueError("まな板の線が短すぎる")

    @property
    def mm_per_px(self):
        """映像の 1 画素が何 mm か（まな板の所で。手前・奥で少しちがうが、まな板の上ならだいたい同じ）"""
        return self.board_depth_mm / self.length_px

    def tilt_degrees(self):
        """線の傾き（度。0 = 横にまっすぐ）。30 度をこえると、高さと手前・奥がまざって測れない"""
        dx, dy = self.far[0] - self.near[0], self.far[1] - self.near[1]
        t = abs(math.degrees(math.atan2(dy, dx + 1e-9)))
        return min(t, 180 - t)

    def along(self, x):
        """横の位置 x が、まな板の手前（0）から奥（1）のどこか（線の外なら 0 より小さい・1 より大きい）"""
        dx = self.far[0] - self.near[0]
        if abs(dx) < 1e-6:
            return 0.5
        return (x - self.near[0]) / dx

    def covers(self, x):
        """横の位置 x が、まな板の手前・奥の範囲（少し広げた所）の中か"""
        a = self.along(x)
        return -SIDE_MARGIN <= a <= 1 + SIDE_MARGIN

    def board_y(self, x):
        """横の位置 x での、まな板の上面の高さ（映像の画素。下へ行くほど大きい）"""
        dx = self.far[0] - self.near[0]
        if abs(dx) < 1e-6:
            return (self.near[1] + self.far[1]) / 2
        return self.near[1] + (self.far[1] - self.near[1]) * (x - self.near[0]) / dx

    def height_mm(self, x, y):
        """映像の点（x, y）が、まな板の上面から何 mm 上か（下ならマイナス）"""
        return (self.board_y(x) - y) * self.mm_per_px


@dataclass
class SideObject:
    """横から見た 1 つの物"""
    cls: str
    along: float       # まな板の手前（0）から奥（1）のどこか
    bottom_mm: float   # 下のはしの高さ（まな板の上面から）
    top_mm: float      # 上のはしの高さ
    x1: float
    x2: float
    det: object = None

    @property
    def height_mm(self):
        """物の高さ（mm）"""
        return self.top_mm - self.bottom_mm

    @property
    def state(self):
        """置いてある（on_board）・持ち上げている（lifted）・そのあいだ（near）"""
        if self.bottom_mm <= ON_BOARD_MM:
            return "on_board"
        if self.bottom_mm > LIFTED_MM:
            return "lifted"
        return "near"


def measure(dets, scale):
    """見つけた物の枠 → 横から見た物（SideObject）のリスト。まな板の範囲の外・手は入れない"""
    out = []
    for d in dets:
        if d.cls in HAND_NAMES:
            continue
        cx = (d.x1 + d.x2) / 2
        if not scale.covers(cx):
            continue
        out.append(SideObject(
            cls=d.cls,
            along=scale.along(cx),
            bottom_mm=scale.height_mm(cx, d.y2),
            top_mm=scale.height_mm(cx, d.y1),
            x1=d.x1, x2=d.x2, det=d,
        ))
    return out


def _overlap_ratio(a, b):
    """横から見た 2 つの物の、横の重なり（せまいほうの幅に対する割合）"""
    inter = min(a.x2, b.x2) - max(a.x1, b.x1)
    narrow = max(min(a.x2 - a.x1, b.x2 - b.x1), 1e-6)
    return max(0.0, inter) / narrow


def stacks(objects):
    """
    野菜（包丁でない物）を、横から見て同じ所にある物ごとにまとめ、それぞれの積み重なりの段の数を出す。
    返すのは [(段の数, その所の物のリスト)]。段の数は、下から順に「上にのっている」がつづく数
    """
    veg = [o for o in objects if o.cls not in KNIFE_NAMES]
    groups = []
    for o in sorted(veg, key=lambda o: o.x1):
        for g in groups:
            if any(_overlap_ratio(o, other) >= STACK_OVERLAP for other in g):
                g.append(o)
                break
        else:
            groups.append([o])
    result = []
    for g in groups:
        layers = 0
        top = None
        for o in sorted(g, key=lambda o: o.bottom_mm):
            if top is None or o.bottom_mm >= top - STACK_GAP_MM:
                layers += 1  # 前の段の上にのっている（または、いちばん下の段）
            top = o.top_mm if top is None else max(top, o.top_mm)
        result.append((layers, g))
    return result


def hidden_by_stacking(objects):
    """上からのカメラには見えない（下にかくれた）物の数。上からの数にこれを足すと、本当の数になる"""
    return sum(layers - 1 for layers, _ in stacks(objects) if layers > 1)


@dataclass
class CutEvent:
    reason: str        # "切った"（野菜の上からまな板まで）・"振り下ろし"（野菜なしの速い振り下ろし）
    item: str = None   # 切った野菜（振り下ろしなら None）
    along: float = None


class KnifeCut:
    """
    刃の下のはしの高さを毎回もらって、包丁で切ったのを見つける。
      - 切った：刃の下のはしが、野菜の上（横から見て重なった野菜の上のはし）にあってから、CUT_SECONDS 秒以内に
        まな板（TOUCH_MM より下）まで下りた。速くても、ゆっくり押しても数える
      - 振り下ろし：野菜はないが、振り上げた高さ（UP_MM）から FALL_SECONDS 秒以内にまな板まで下りた（前の swing と同じ）
      - 野菜がないのに包丁をまな板に置いただけ・野菜の途中で止めた は数えない
    progress は、今、刃が野菜にどこまで入っているか（0 = 上・1 = まな板まで）。画面で包丁を野菜に食いこませて見せるのに使える
    """

    def __init__(self):
        self.history = []          # (時刻, 刃の下のはしの高さ)
        self.armed = None          # (時刻, 野菜の SideObject)：刃が野菜の上にあった最後
        self.last_fire = -1e9
        self.progress = 0.0

    def update(self, knife, vegetables, now):
        """knife：包丁の SideObject（見えなければ None）。vegetables：野菜の SideObject のリスト。切ったら CutEvent"""
        self.history = [(t, h) for t, h in self.history if now - t <= HISTORY_SECONDS]
        if knife is None:
            self.progress = 0.0
            return None
        blade = knife.bottom_mm
        under = [v for v in vegetables if _overlap_ratio(knife, v) > 0 and v.state != "lifted"]
        for v in under:
            if blade >= v.top_mm - ABOVE_VEG_MM:
                self.armed = (now, v)  # 野菜の上にある
        if self.armed is not None and now - self.armed[0] > CUT_SECONDS:
            self.armed = None
        if self.armed is not None:
            v = self.armed[1]
            span = max(v.top_mm, 1e-3)
            self.progress = min(1.0, max(0.0, (v.top_mm - blade) / span))
        else:
            self.progress = 0.0

        event = None
        if blade <= TOUCH_MM and now - self.last_fire >= COOLDOWN:
            if self.armed is not None:
                v = self.armed[1]
                event = CutEvent("切った", v.cls, v.along)
            else:
                last_up = max((t for t, h in self.history if h >= UP_MM), default=None)
                if last_up is not None and now - last_up <= FALL_SECONDS:
                    event = CutEvent("振り下ろし")
            if event is not None:
                self.last_fire = now
                self.armed = None
                self.history = []
                self.progress = 0.0
        self.history.append((now, blade))
        return event


def knife_of(objects):
    """横から見た物のうち、包丁（いちばん確かな物）。なければ None"""
    knives = [o for o in objects if o.cls in KNIFE_NAMES]
    if not knives:
        return None
    return max(knives, key=lambda o: getattr(o.det, "conf", 0.0) if o.det is not None else 0.0)


def events_for_server(objects, cut=None):
    """
    サーバーへ送る JSON の案（docs/提案_真横のカメラ.md）。今のサーバーは height・stack を通さないので、使うのはサーバーを直してから。
    swing は今のサーバー・Unity がそのまま使える
    """
    out = []
    if cut is not None:
        out.append({"event": "swing", "item": "knife"})
        if cut.item is not None:
            out.append({"event": "cut_side", "item": cut.item, "y": round(cut.along, 3)})
    for o in objects:
        if o.cls in KNIFE_NAMES:
            continue
        out.append({"event": "height", "item": o.cls, "y": round(o.along, 3),
                    "z_mm": round(o.bottom_mm, 1), "state": o.state})
    hidden = hidden_by_stacking(objects)
    if hidden:
        out.append({"event": "stack", "zone": "board", "hidden": hidden})
    return out
