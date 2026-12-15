"""キャリブレーション: 画像上の「まな板」「フライパン」「皿」の 4 隅を登録し、
まな板の座標（0〜1）への変換とゾーン判定を行う。設定は JSON に保存する。

台の 4 すみ（2026-12-08）：
  はじめに、本物のキッチン台の 4 すみ（左手前 → 右手前 → 右奥 → 左奥）をクリックすると、
  映像の点を「台の上の何 mm の所」に直せる（台の寸法と置き場は camera/config/table_layout.json）。
  そのときは、まな板の座標も table_layout.json の「まな板」の場所から計算する。
  0〜1 の外（まな板の外）もそのまま出すので、Unity は本物と同じ場所に置ける（Unity の KitchenLayout と同じ数字にしておく）。
  まな板・フライパン・皿の 4 隅は、台を決めたら飛ばしてよい（s）。飛ばすと table_layout.json の置き場から作る。
  台を飛ばすと、今までどおり（まな板の 4 隅から計算。0〜1 がまな板の内側）。
  台の 4 すみがカメラに映らないとき：台の手順で t キーを押すと、基準を「まな板」「皿」「コンロ」「電子レンジ」に変えられる。
  その物の 4 すみ（左手前 → 右手前 → 右奥 → 左奥）をクリックすると、table_layout.json のその物の場所から台の上の mm を計算する
  （基準の外は、のばして計算するので、基準が小さいほど遠くはずれやすい。table_layout.json のその物の場所を正しく測っておく）。
  最後の手順「台の空いている所」：まな板・コンロ以外の台の上を、点をいくつでもクリックしてかこむ（ゾーン "counter"。3 点以上）。n で次の所へ進むと、何か所でもかこめる（"counter2"、"counter3" …。12-15）。
  決めると、センターはこの中とまな板の上の野菜だけを送る（台の外の床・人の服などを見ない）。
"""
import json
from pathlib import Path

import cv2
import numpy as np

from util import draw_lines

ZONES = [("table", "台（キッチン台の 4 すみ）", False), ("board", "まな板", True), ("pan", "コンロ", False), ("plate", "皿", False)]  # (id, 表示名, 必須)。"pan" はコンロの場所（フライパンそのものではない。12-15）
ZONE_COLORS = {"table": (255, 120, 255), "board": (80, 255, 120), "pan": (60, 180, 255), "plate": (255, 200, 80), "counter": (255, 255, 0)}
COUNTER_NAME = "台の空いている所（点をいくつでも）"  # 最後の手順。まな板・コンロ以外の台の上を点でかこむ（12-08）


def is_counter(zid):
    """台の空いている所のゾーンか。何か所でもかこめる："counter"、"counter2"、"counter3" …（12-15）"""
    return zid is not None and zid.startswith("counter")


def counter_id(i):
    """i 番目（0 から）の空いている所のゾーンの名前"""
    return "counter" if i == 0 else f"counter{i + 1}"


def zone_color(zid):
    return ZONE_COLORS["counter"] if is_counter(zid) else ZONE_COLORS.get(zid, (200, 200, 200))
CORNER_NAMES = ["左上", "右上", "右下", "左下"]
TABLE_CORNER_NAMES = ["左手前", "右手前", "右奥", "左奥"]  # 台の前に立つ人から見た向き（映像の向きに関係なく）
TABLE_REFERENCES = ["台", "台（電子レンジの横から）", "まな板", "皿", "コンロ", "電子レンジ"]  # 台の手順でクリックする物（t キーで変える）
# 「台（電子レンジの横から）」：センターのカメラに電子レンジの前が写らないとき（12-15）。台の、電子レンジの横（右はし）から
# コンロの側のはしまでの 4 すみ（台の奥行きは全部）

LAYOUT_PATH = Path(__file__).resolve().parent / "config" / "table_layout.json"
PAN_RADIUS_MM = 90  # フライパン（おもちゃ）の半径。Unity の KitchenLayout.PanRadius と同じ


def load_layout(path=LAYOUT_PATH):
    """実物の台の寸法（mm）。{"台": [横, 奥行き], "置き場": {名前: [x, y, 横, 奥行き]}}"""
    return json.loads(Path(path).read_text(encoding="utf-8"))


class Calibration:
    def __init__(self, path: Path, frame_size, layout_path=LAYOUT_PATH):
        self.path = Path(path)
        self.w, self.h = frame_size
        self.layout = load_layout(layout_path)
        self.corners = {}  # zone id -> [(x,y)*4] 画像ピクセル
        self.clicked = set()  # 自分でクリックしたゾーン（ほかは台から作ったもの。保存しない）
        self.H = None  # まな板 → 単位正方形 の射影変換
        self.H_table = None  # 映像 → 台の上の mm（台の 4 すみを決めたときだけ）
        self.table_ref = "台"  # 台の手順でクリックした物（TABLE_REFERENCES）
        self.load()

    # ---------- 保存・読み込み ----------
    def load(self):
        if self.path.exists():
            data = json.loads(self.path.read_text(encoding="utf-8"))
            self.corners = {k: [tuple(p) for p in v] for k, v in data.get("zones", {}).items()}
            self.table_ref = data.get("table_ref", "台")
        self.clicked = set(self.corners)
        self.is_default = "board" not in self.corners and "table" not in self.corners
        if self.is_default:
            # 未設定なら画面全体をまな板とみなす（警告つきで動かす）
            self.corners["board"] = [(0, 0), (self.w - 1, 0), (self.w - 1, self.h - 1), (0, self.h - 1)]
        self._update_homography()

    def save(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        zones = {k: v for k, v in self.corners.items() if k in self.clicked}
        data = {"frame": [self.w, self.h], "zones": zones}
        if "table" in zones:
            data["table_ref"] = self.table_ref
        self.path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
        self.is_default = False

    @property
    def has_table(self):
        return self.H_table is not None

    def place(self, name):
        """table_layout.json の置き場 [x, y, 横, 奥行き]（mm）"""
        return self.layout["置き場"][name]

    def reference_rect(self, name):
        """台の手順でクリックする物の場所 [x, y, 横, 奥行き]（mm）"""
        if name == "台":
            tw, td = self.layout["台"]
            return [0, 0, tw, td]
        if name == "台（電子レンジの横から）":
            tw, td = self.layout["台"]
            mx, _, mw, _ = self.place("電子レンジ")
            return [mx + mw, 0, tw - (mx + mw), td]
        return self.place(name)

    def _update_homography(self):
        self.H_table = None
        if "table" in self.corners:
            x, y, rw, rd = self.reference_rect(self.table_ref)
            mm = np.float32([[x, y], [x + rw, y], [x + rw, y + rd], [x, y + rd]])  # 左手前・右手前・右奥・左奥
            self.H_table = cv2.getPerspectiveTransform(np.float32(self.corners["table"]), mm)
            # クリックしていない置き場は、台の 4 すみと table_layout.json から作る（カメラが動いたとき board_follow が台ごと動かす）
            back = np.linalg.inv(self.H_table)
            bx, by, bw, bd = self.place("まな板")
            sx, sy, sw, sd = self.place("コンロ")
            cx, cy, r = sx + sw / 2, sy + sd / 2, PAN_RADIUS_MM
            # 皿は、台の配置から作らない（12-15。本物の台に皿がない。table_layout.json の仮の皿がまな板と重なり、
            # まな板の上の野菜が「皿」と判定されていた（ユーザー「プレート表示あるから消して」）。皿は c でクリックしたときだけ）
            if "plate" not in self.clicked:
                self.corners.pop("plate", None)
            rects = {"board": (bx, by, bw, bd), "pan": (cx - r, cy - r, 2 * r, 2 * r)}
            for zid, (x, y, rw, rd) in rects.items():
                if zid in self.clicked:
                    continue
                # 映像の 左上・右上・右下・左下 の順にしたいが、向きは映像しだいなので、手前・奥の順のまま（判定は形だけ使う）
                pts = cv2.perspectiveTransform(np.float32([[[x, y], [x + rw, y], [x + rw, y + rd], [x, y + rd]]]), back)[0]
                self.corners[zid] = [(int(round(p[0])), int(round(p[1]))) for p in pts]
        if "board" in self.corners:
            src = np.float32(self.corners["board"])
            dst = np.float32([[0, 0], [1, 0], [1, 1], [0, 1]])
            self.H = cv2.getPerspectiveTransform(src, dst)

    # ---------- 変換・判定 ----------
    def to_table(self, pt):
        """画像ピクセル → 台の上の位置（mm）。台の左手前が原点、x は右・y は奥。台を決めていなければ None"""
        if self.H_table is None:
            return None
        p = cv2.perspectiveTransform(np.float32([[pt]]), self.H_table)[0][0]
        return float(p[0]), float(p[1])

    def table_to_board(self, x, y):
        """台の上の位置（mm）→ まな板の座標 (u, v)。v は手前 0 → 奥 1（Unity の BoardYFromFront = true と同じ）"""
        bx, by, bw, bd = self.place("まな板")
        return (x - bx) / bw, (y - by) / bd

    def to_board(self, pt):
        """画像ピクセル → まな板座標 (u, v)。0〜1 がまな板の内側。台を決めていれば、台の位置から計算する（外もそのまま）"""
        if self.H_table is not None:
            return self.table_to_board(*self.to_table(pt))
        p = cv2.perspectiveTransform(np.float32([[pt]]), self.H)[0][0]
        return float(p[0]), float(p[1])

    def on_table(self, pt, margin=0.0):
        """台の上か（台を決めていなければ False）。margin は mm（外へ広げる）"""
        t = self.to_table(pt)
        if t is None:
            return False
        tw, td = self.layout["台"]
        return -margin <= t[0] <= tw + margin and -margin <= t[1] <= td + margin

    def inside(self, pt, zid):
        """点が、そのゾーン（zid）の中にあるか。ゾーンがなければ False"""
        pts = self.corners.get(zid)
        return pts is not None and cv2.pointPolygonTest(np.int32(pts), (float(pt[0]), float(pt[1])), False) >= 0

    def on_counter_or_board(self, pt):
        """かこんだ空いている所（何か所でも）か、まな板の上か。
        zone_of（小さいゾーンが勝つ）だと、台の寸法から作った皿・フライパンの所がまな板に重なると、まな板の野菜を落としていた（12-15）"""
        return any(self.inside(pt, k) for k in self.corners if is_counter(k) or k == "board")

    def zone_of(self, pt):
        """点がどのゾーンに入っているか（id）。どこにも入らなければ None。小さいゾーン優先"""
        best = None
        for zid, pts in self.corners.items():
            if zid == "table":
                continue  # 台の手順でクリックした 4 すみは、位置の計算に使うだけ（基準がまな板のときも、まな板は "board"）
            if cv2.pointPolygonTest(np.int32(pts), (float(pt[0]), float(pt[1])), False) >= 0:
                area = cv2.contourArea(np.int32(pts))
                if best is None or area < best[1]:
                    best = (zid, area)
        return best[0] if best else None

    def draw(self, img):
        for zid, pts in self.corners.items():
            color = zone_color(zid)
            cv2.polylines(img, [np.int32(pts)], True, color, 2 if zid in self.clicked or self.is_default else 1)
            # ゾーン "pan" はコンロの場所（フライパンそのものではない）。名前はサーバーに送るのでそのままにし、画面の字だけ stove にする（12-15）
            label = "stove" if zid == "pan" else zid
            cv2.putText(img, label, (int(pts[0][0]) + 6, int(pts[0][1]) + 22), cv2.FONT_HERSHEY_SIMPLEX, 0.7, color, 2)  # 小数でも描けるように（12-01）
        return img

    # ---------- 対話式の設定 ----------
    def _draw_counter(self, cap, window, show, shown, done=None):
        """台の空いている所を、点を 1 つずつクリックしてかこむ（前の点から一直線でつながる。マウスの先にも線がついてくる）。
        押したまま動かすと、なぞって書ける。Enter までは閉じない（最後とはじめは Enter でつなぐ）。
        何か所でもかこめる（12-15）：n でこの所を閉じて、次の所をかこみ始める。done は、もうかこんだ所（a キーのとき今の分）。
        返す値：かこんだ所のリスト（確定）、None（s：使わない）、False（q：中断）。shown は一緒に描くほかのゾーン"""
        done = [list(d) for d in (done or [])]
        points = []
        strokes = []  # なぞり 1 回ごとの、始めの点の数（z で 1 回分もどす）
        drag = {"on": False, "at": None}  # at：今のマウスの位置（前の点からの線を出す）
        color = ZONE_COLORS["counter"]

        def on_mouse(ev, x, y, flags, _):
            p = (int(round(x / show)), int(round(y / show)))
            drag["at"] = p
            if ev == cv2.EVENT_LBUTTONDOWN:
                drag["on"] = True
                strokes.append(len(points))
                points.append(p)
            elif ev == cv2.EVENT_MOUSEMOVE and drag["on"]:
                if not points or abs(p[0] - points[-1][0]) + abs(p[1] - points[-1][1]) >= 6:
                    points.append(p)
            elif ev == cv2.EVENT_LBUTTONUP:
                drag["on"] = False

        def close(pts):
            """なぞった点は多いので、形を保ったまま減らす（2 画素までのずれ）"""
            simple = cv2.approxPolyDP(np.int32(pts).reshape(-1, 1, 2), 2.0, True).reshape(-1, 2)
            pts = simple if len(simple) >= 3 else np.int32(pts)
            return [(int(x), int(y)) for x, y in pts]

        cv2.namedWindow(window)
        cv2.setMouseCallback(window, on_mouse)
        while True:
            ok, frame = cap.read()
            if not ok:
                continue
            view = frame.copy()
            for prev, pts in shown.items():
                if len(pts) >= 2:
                    cv2.polylines(view, [np.int32(pts)], True, zone_color(prev), 1)
            for pts in done:
                cv2.polylines(view, [np.int32(pts)], True, color, 2)  # もうかこんだ所（閉じて描く）
            if len(points) >= 2:
                cv2.polylines(view, [np.int32(points)], False, color, 2)  # Enter・n までは閉じない（三角にならないように。12-08）
            for i in strokes:
                if i < len(points):
                    cv2.circle(view, points[i], 4, color, -1)  # クリックした点
            if points and drag["at"] is not None and not drag["on"]:
                cv2.line(view, points[-1], drag["at"], color, 1)  # 前の点から、マウスの先までの線（クリックするとこの線になる）
            if show > 1:
                view = cv2.resize(view, None, fx=show, fy=show, interpolation=cv2.INTER_LINEAR)
            view = draw_lines(view, [
                f"[{COUNTER_NAME}] {len(done) + 1} か所目：台のふちの角を、順にクリック（押したままなぞってもよい）",
                "n: この所を閉じて次の所へ   Enter: 全部確定   z: 1 つもどす   r: この所をやり直し   s: 使わない   q: 中断",
                f"かこんだ所：{len(done)} か所",
            ], color=color)
            cv2.imshow(window, view)
            key = cv2.waitKey(15) & 0xFF
            if key == ord("r"):
                points.clear()
                strokes.clear()
            elif key in (ord("z"), 8):
                if strokes:
                    del points[strokes.pop():]
                elif done:
                    done.pop()  # 今の所に点がなければ、前にかこんだ所を 1 つ消す
            elif key == ord("n") and len(points) >= 3:
                done.append(close(points))
                points.clear()
                strokes.clear()
            elif key == ord("s"):
                return None
            elif key in (13, 10) and (len(points) >= 3 or (done and not points)):
                if len(points) >= 3:
                    done.append(close(points))
                return done
            elif key in (ord("q"), 27):
                return False

    def _set_counters(self, zones, areas):
        """zones（dict）の空いている所を、areas（かこんだ所のリスト）に入れかえる"""
        for k in [k for k in zones if is_counter(k)]:
            del zones[k]
        for i, pts in enumerate(areas or []):
            zones[counter_id(i)] = pts

    def run_counter_ui(self, cap, window="calibration"):
        """台の空いている所だけを、かき直す（main.py の a キー）。ほかの位置合わせはそのまま。
        今までにかこんだ所は残っていて、そこに足せる（z で消せる）"""
        show = max(1.0, 1280 / self.w)
        shown = {k: v for k, v in self.corners.items() if not is_counter(k)}
        now = [v for k, v in sorted(self.corners.items(), key=lambda kv: kv[0]) if is_counter(k)]
        result = self._draw_counter(cap, window, show, shown, done=now)
        cv2.destroyWindow(window)
        if result is False:
            return False
        self._set_counters(self.corners, result)
        self.clicked = {k for k in self.clicked if not is_counter(k)} | {k for k in self.corners if is_counter(k)}
        self.save()
        return True

    def run_stove_ui(self, cap, window="calibration"):
        """コンロ（ゾーン "pan"）の 4 すみだけを決め直す（main.py の k キー。12-15）。ほかの位置合わせはそのまま。
        c だと台・まな板からやり直しになるので"""
        clicks = []
        show = max(1.0, 1280 / self.w)
        color = ZONE_COLORS["pan"]

        def on_mouse(ev, x, y, flags, _):
            if ev == cv2.EVENT_LBUTTONDOWN and len(clicks) < 4:
                clicks.append((int(round(x / show)), int(round(y / show))))

        cv2.namedWindow(window)
        cv2.setMouseCallback(window, on_mouse)
        while True:
            ok, frame = cap.read()
            if not ok:
                continue
            view = frame.copy()
            for zid, pts in self.corners.items():
                if zid != "pan" and zid in self.clicked:
                    cv2.polylines(view, [np.int32(pts)], True, zone_color(zid), 1)
            for i, p in enumerate(clicks):
                cv2.circle(view, p, 6, color, -1)
                if i:
                    cv2.line(view, clicks[i - 1], p, color, 2)
            if len(clicks) == 4:
                cv2.line(view, clicks[3], clicks[0], color, 2)
            if show > 1:
                view = cv2.resize(view, None, fx=show, fy=show, interpolation=cv2.INTER_LINEAR)
            nxt = CORNER_NAMES[len(clicks)] if len(clicks) < 4 else "Enter で確定"
            view = draw_lines(view, [
                f"[コンロ] の 4 隅を順にクリック: {nxt}",
                "r: やり直し   Enter: 確定   s: コンロを消す   q: やめる（変えない）",
            ], color=color)
            cv2.imshow(window, view)
            key = cv2.waitKey(30) & 0xFF
            if key == ord("r"):
                clicks.clear()
            elif key in (13, 10) and len(clicks) == 4:
                self.corners["pan"] = list(clicks)
                self.clicked.add("pan")
                break
            elif key == ord("s"):
                self.corners.pop("pan", None)
                self.clicked.discard("pan")
                break
            elif key in (ord("q"), 27):
                cv2.destroyWindow(window)
                return False
        cv2.destroyWindow(window)
        self._update_homography()  # 消したときは、台の寸法から作り直す
        self.save()
        return True

    def run_ui(self, cap, window="calibration"):
        """ゾーンごとに 4 隅をクリックさせる。Enter で次へ、r でやり直し、s で任意ゾーンを飛ばす、q で中断。
        台を決めたら、まな板も飛ばせる（table_layout.json から作る）"""
        clicks = []
        show = max(1.0, 1280 / self.w)  # 小さい映像（640×360 など）は、大きくして出す。クリックは元の大きさに直す（12-08）

        def on_mouse(ev, x, y, flags, _):
            if ev == cv2.EVENT_LBUTTONDOWN and len(clicks) < 4:
                clicks.append((int(round(x / show)), int(round(y / show))))

        cv2.namedWindow(window)
        cv2.setMouseCallback(window, on_mouse)
        new = {}
        ref = 0  # 台の手順でクリックする物（TABLE_REFERENCES の番号）
        for zid, name, required in ZONES:
            required = required and "table" not in new  # 台を決めたら、まな板は飛ばしてよい
            names = TABLE_CORNER_NAMES if zid == "table" else CORNER_NAMES
            clicks.clear()
            while True:
                ok, frame = cap.read()
                if not ok:
                    continue
                view = frame.copy()
                for prev, pts in new.items():
                    cv2.polylines(view, [np.int32(pts)], True, zone_color(prev), 2)
                for i, p in enumerate(clicks):
                    cv2.circle(view, p, 6, ZONE_COLORS[zid], -1)
                    if i:
                        cv2.line(view, clicks[i - 1], p, ZONE_COLORS[zid], 2)
                if show > 1:
                    view = cv2.resize(view, None, fx=show, fy=show, interpolation=cv2.INTER_LINEAR)
                nxt = names[len(clicks)] if len(clicks) < 4 else "Enter で確定"
                skip = ""
                if not required:
                    skip = "   s: 台の寸法から作る" if "table" in new else ("   s: 台は決めない（今までどおり）" if zid == "table" else "   s: このゾーンは使わない")
                title = name
                if zid == "table":
                    title = name if ref == 0 else f"{TABLE_REFERENCES[ref]}（台の 4 すみの代わり）"
                    skip += "   t: 基準を変える"
                view = draw_lines(view, [
                    f"[{title}] の 4 隅を順にクリック: {nxt}",
                    "r: やり直し   Enter: 確定" + skip + "   q: 中断",
                ], color=ZONE_COLORS[zid])
                cv2.imshow(window, view)
                key = cv2.waitKey(30) & 0xFF
                if key == ord("r"):
                    clicks.clear()
                elif key == ord("t") and zid == "table":
                    ref = (ref + 1) % len(TABLE_REFERENCES)
                    clicks.clear()
                elif key == ord("s") and not required:
                    break
                elif key in (13, 10) and len(clicks) == 4:
                    new[zid] = list(clicks)
                    break
                elif key in (ord("q"), 27):
                    cv2.destroyWindow(window)
                    return False
        # 台の空いている所：マウスでなぞって（または点をクリックして）かこむ
        result = self._draw_counter(cap, window, show, new)
        if result is False:
            cv2.destroyWindow(window)
            return False
        self._set_counters(new, result)
        cv2.destroyWindow(window)
        self.corners = new
        self.clicked = set(new)
        self.table_ref = TABLE_REFERENCES[ref]
        self._update_homography()
        self.save()
        return True
