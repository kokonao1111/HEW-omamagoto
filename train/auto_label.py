#!/usr/bin/env python3
"""dataset/raw/<クラス名>/ の写真から YOLO 学習用データセット (dataset/yolo/) を自動生成する。

前提: 1枚の写真に対象が1つ、背景は白い机など彩度の低いもの。
      2026-12-08：色で枠を付けるクラスのうち、野菜（PIECE_CLASSES）は、離れたかけらごとに枠を付ける（2 つに割った野菜を
      まとめて撮ってもよい）。ブロッコリーも色で枠を付ける（手で持ったカメラで撮っても、手や机が枠に入らない）
      「色のついた部分」を彩度で切り出して枠にし（--method sat）、YOLO 形式のラベルを書き出す。
      背景が単色でない写真は --method grabcut を試す。
      dataset/raw/_background/ の写真はラベル無し（何も無い机・手だけ など）として学習に混ぜる。

確認用に dataset/preview/<クラス名>/ に枠を描いた画像を出すので、目で見て変な枠が無いか確認すること。
2026-12-01：tools/capture.py で撮った写真（ファイル名が cam<番号>_ で始まる）は、同じカメラの背景（_background/cam<番号>_…）とくらべる。
  カメラを何台も使って撮った写真を、まぜて学習できる。「_」で始まるフォルダー（_background・_negative など）は、ラベルなし（何も無い）として学習に入れる
赤い枠 = GrabCut が失敗して「画像全体」を枠にしたもの。

使い方:
  .venv/bin/python train/auto_label.py            # 通常
  .venv/bin/python train/auto_label.py --full     # 全部「画像全体」を枠にする（対象が画面いっぱいに写っている場合）
"""
import argparse
import json
import random
import shutil
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageOps

try:
    from pillow_heif import register_heif_opener  # iPhone の HEIC 対応

    register_heif_opener()
except ImportError:
    pass

ROOT = Path(__file__).resolve().parent.parent
RAW = ROOT / "dataset" / "raw"
OUT = ROOT / "dataset" / "yolo"
PREVIEW = ROOT / "dataset" / "preview"
EXTS = {".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp"}
BACKGROUND_DIR = "_background"


def load_image(path: Path, max_side: int) -> np.ndarray:
    """EXIF の回転を反映して読み込み、長辺を max_side に縮小した BGR 配列を返す"""
    im = ImageOps.exif_transpose(Image.open(path)).convert("RGB")
    s = max_side / max(im.size)
    if s < 1:
        im = im.resize((round(im.width * s), round(im.height * s)), Image.LANCZOS)
    return cv2.cvtColor(np.array(im), cv2.COLOR_RGB2BGR)


def background_reference(bg_dir: Path, max_side: int):
    """_background/ の写真の中央値画像を返す（固定カメラで撮った「何も無い台」）。無ければ None"""
    files = sorted(p for p in bg_dir.iterdir() if p.suffix.lower() in EXTS) if bg_dir.exists() else []
    files = [p for p in files if getattr(p.stat(), "st_blocks", 1) > 0][:30]
    if not files:
        return None
    imgs = [load_image(p, max_side) for p in files]
    h, w = imgs[0].shape[:2]
    imgs = [im for im in imgs if im.shape[:2] == (h, w)]
    return np.median(np.stack(imgs), axis=0).astype(np.uint8)


# ---- 色で枠を付ける（2026-12-01）----
# おもちゃは色がはっきりしているので、その色の所を枠にする。背景との差分だと、手や腕・影・カメラの明るさの変化まで枠に入った。
# 範囲は OpenCV の HSV（色相 0〜180・彩度 0〜255・明るさ 0〜255）。12-01 に、撮った写真の色を数えて決めた
#   にんじん：だいだい（色相 11〜12・彩度 210 くらい）。手のはだは彩度 135 くらいなので、彩度で分けられる
#   ピーマン：こい緑（色相 83〜88・暗い）  レタス：明るい黄緑（色相 76〜79・明るい）  包丁：青緑の刃（色相 92〜94・彩度 254）＋黄色い柄
CLASS_COLORS = {
    # カメラ 3（中央）は明るく写るので、にんじんが赤っぽく白っぽい（色相 0〜3・彩度 130 くらい）。手のはだは色相 171〜177 なので分けられる
    "carrot": {"core": [(5, 18, 170, 255, 120, 255), (0, 6, 110, 255, 120, 255)], "extra": [(35, 80, 120, 255, 60, 255)]},  # 葉（緑）もくっつける
    # 12-01 夕方：センターをカメラ 2（前と別の置き場所）にしたら、ピーマンは黄色っぽく暗く（色相 71〜80・彩度 127〜188・明るさ 56〜80）、
    # 包丁の刃は色がうすく暗く（色相 89〜94・彩度 129〜187・明るさ 97〜119）写ったので、その範囲を足した（前の範囲も残す）
    "pepper": {"core": [(80, 90, 150, 255, 40, 145), (68, 88, 110, 255, 35, 110)], "extra": []},
    "lettuce": {"core": [(40, 82, 100, 255, 150, 255)], "extra": []},
    "knife": {"core": [(90, 100, 200, 255, 100, 255), (88, 98, 110, 255, 85, 140), (83, 92, 65, 255, 55, 120)], "extra": [(12, 35, 150, 255, 110, 255)]},  # 3 つ目はかげの刃。黄色い柄もくっつける
    # 12-08：外付けのカメラ（EMEET・cam5）で、手で持って撮ったブロッコリーの色を数えた（色相 50〜74・彩度 76〜207・明るさ 113〜192）。
    # 手のはだ（色相 0〜20・171〜177）・白い机（彩度が低い）は入らない。レタス（色相 76〜79）と近いので、色相は 75 まで
    # 12-15：4 台のカメラ（0・3・4・5）で撮ったら、ブロッコリーは色相 64〜90・彩度 80〜215・明るさ 50〜150 で、ピーマンとほぼ同じ色に写った
    # （1 つ目の範囲では 7 割を「その色がない」で捨てていた）。名札はフォルダーで決まるので、ここを広げても、ピーマンとまちがえない。
    # ほかの物の写真の「まざった」の確かめには 1 つ目の範囲しか使わないので、2 つ目に足す
    "broccoli": {"core": [(46, 75, 70, 255, 90, 255), (64, 90, 80, 255, 45, 160)], "extra": []},
}
# 12-08：かけらごとに枠を付けるクラス。2 つに割った野菜が離れて写っていたら、かけら 1 つ 1 つに枠を付ける
# （前は 1 枚に 1 つの前提で、いちばん大きい塊にしか枠を付けなかった）。包丁は 1 本なので入れない
PIECE_CLASSES = {"broccoli", "carrot", "pepper", "lettuce"}
PIECE_MIN_RATIO = 0.3    # いちばん大きいかけらの、この割合より小さい塊は、かけらとみなさない（色のぶれ・小さなかげ）
PIECE_JOIN_PX = 6        # 色の所どうしがこれ（COLOR_WORK の画素）より近ければ、同じかけら（割れ目の線・かげで分かれて見えただけ）
# ほかのクラスの色が写っていないかを見るとき、見ないクラス（色が近く、自分の色をほかのクラスとまちがえるため）
OTHER_CHECK_SKIP = {"lettuce": {"broccoli"}, "broccoli": {"lettuce"}}
COLOR_WORK = (640, 360)  # 色を調べる大きさ
COLOR_MIN_AREA = 250     # これより小さい色の塊は、ないものとする（COLOR_WORK の画素）
# 包丁は、立てて横から見ると刃が細い線にしか写らないので、小さくても使う（12-01 夕方）
COLOR_MIN_AREA_BY_CLASS = {"knife": 60}
OTHER_LIMIT = 0.3        # ほかのクラスの色が、このクラスの色のこの割合より多い写真は使わない（物を置きまちがえた写真）


def color_mask(hsv, ranges):
    mask = np.zeros(hsv.shape[:2], np.uint8)
    for h0, h1, s0, s1, v0, v1 in ranges:
        mask |= cv2.inRange(hsv, (h0, s0, v0), (h1, s1, v1))
    return cv2.morphologyEx(mask, cv2.MORPH_CLOSE, np.ones((7, 7), np.uint8))


def piece_boxes(core, min_area):
    """
    色の所（core）を、かけらごとの枠に分ける（12-08）。色の所どうしが PIECE_JOIN_PX より近ければ同じかけら
    （割れ目の線・かげで分かれて見えただけ）。枠の重なりでは決めない（ななめに並んだ 2 つのかけらは、離れていても四角い枠が重なる）。
    いちばん大きいかけらの PIECE_MIN_RATIO より小さい塊は捨てる。[x0, y0, x1, y1] のリスト
    """
    r = max(1, PIECE_JOIN_PX // 2)
    grown = cv2.dilate(core, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * r + 1, 2 * r + 1)))
    count, labels = cv2.connectedComponents(grown)
    found = []
    for g in range(1, count):
        ys, xs = np.nonzero((labels == g) & (core > 0))
        if len(xs):
            found.append((len(xs), [int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1]))
    if not found:
        return []
    biggest = max(a for a, _ in found)
    return [box for a, box in found if a >= max(PIECE_MIN_RATIO * biggest, min_area)]


def color_box(img: np.ndarray, cls_name: str):
    """
    クラスの色で枠を返す。("ok", [枠, …]) / ("none", None) その色がない / ("mixed", None) ほかのおもちゃの色も大きく写っている。
    PIECE_CLASSES のクラスは、離れたかけらごとに枠を返す（12-08）。ほかは枠 1 つ
    """
    rule = CLASS_COLORS[cls_name]
    h, w = img.shape[:2]
    small = cv2.resize(img, COLOR_WORK, interpolation=cv2.INTER_AREA)
    hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
    core = color_mask(hsv, rule["core"])
    count, labels, stats, _ = cv2.connectedComponentsWithStats(core)
    if count <= 1:
        return "none", None
    biggest = 1 + int(np.argmax(stats[1:, cv2.CC_STAT_AREA]))
    area = stats[biggest, cv2.CC_STAT_AREA]
    if area < COLOR_MIN_AREA_BY_CLASS.get(cls_name, COLOR_MIN_AREA):
        return "none", None
    x, y, bw, bh = stats[biggest, :4]
    if cls_name in PIECE_CLASSES:
        boxes = piece_boxes(core, COLOR_MIN_AREA_BY_CLASS.get(cls_name, COLOR_MIN_AREA)) or [[x, y, x + bw, y + bh]]
    else:
        boxes = [[x, y, x + bw, y + bh]]
    # ほかのクラスの色が大きく写っていたら使わない（ラベルのない物が写っていると、それを「背景」と覚えてしまう）。
    # ただし、すぐとなり（にんじんの葉・包丁の柄など）は同じおもちゃなので数えない（にんじんの葉はピーマンの色に近い）
    away = np.full(core.shape, 255, np.uint8)
    for bx0, by0, bx1, by1 in boxes:
        pad = max(12, int(0.3 * max(bx1 - bx0, by1 - by0)))
        away[max(0, by0 - pad):by1 + pad, max(0, bx0 - pad):bx1 + pad] = 0
    for other, other_rule in CLASS_COLORS.items():
        # ほかの物の色は、いちばん目の範囲だけで数える（にんじんの 2 つ目の赤っぽい範囲は、手のはだも入ってしまい、
        # 手で持ったピーマンの写真を「まざった」として捨てていた。12-01 夕方）
        if other == cls_name or other in OTHER_CHECK_SKIP.get(cls_name, ()):
            continue
        if cv2.countNonZero(color_mask(hsv, other_rule["core"][:1]) & away) > OTHER_LIMIT * area:
            return "mixed", None
    sx, sy = w / COLOR_WORK[0], h / COLOR_WORK[1]
    found = []
    for box in boxes:
        box = finish_color_box(hsv, rule, cls_name, box)
        if box is not None:
            found.append((int(box[0] * sx), int(box[1] * sy), int(box[2] * sx), int(box[3] * sy)))
    if not found:
        return "none", None
    return "ok", found


def finish_color_box(hsv, rule, cls_name, box):
    """枠 1 つの仕上げ（包丁の確かめ・葉や柄をくっつける・はしの小さな枠を捨てる）。COLOR_WORK の画素。使わないなら None"""
    x, y, bw, bh = box[0], box[1], box[2] - box[0], box[3] - box[1]
    # 包丁：かげの刃の色（3 つ目の範囲）はフライパンのふちにも出るので、そばに黄色い柄か、はっきりした刃の色（1・2 つ目）が
    # なければ使わない（包丁が写っていない写真で、フライパンのふちに枠が付いた。12-01 夕方）
    if cls_name == "knife":
        sure = color_mask(hsv, rule["core"][:2] + rule["extra"])
        pad = 12
        if cv2.countNonZero(sure[max(0, y - pad):y + bh + pad, max(0, x - pad):x + bw + pad]) < 25:
            return None
    # 葉・柄など、すぐとなりにある別の色の部分もくっつける
    if rule["extra"]:
        extra = color_mask(hsv, rule["extra"])
        near = np.zeros_like(extra)
        pad = 12
        near[max(0, y - pad):y + bh + pad, max(0, x - pad):x + bw + pad] = 255
        n2, l2, s2, _ = cv2.connectedComponentsWithStats(extra & near)
        for i in range(1, n2):
            if s2[i, cv2.CC_STAT_AREA] >= 40:
                ex, ey, ew, eh = s2[i, :4]
                box = [min(box[0], ex), min(box[1], ey), max(box[2], ex + ew), max(box[3], ey + eh)]
    # 映像のはしにくっついた小さな枠は使わない（はしに少しだけ写った物・フライパンのふちのかげ。12-01 夕方に見つけた。
    # 前に撮った写真にも、左上の角に小さなまちがいの枠があった）
    cw, ch = COLOR_WORK
    at_edge = box[0] <= 2 or box[1] <= 2 or box[2] >= cw - 2 or box[3] >= ch - 2
    if at_edge and (box[2] - box[0]) * (box[3] - box[1]) < 0.01 * cw * ch:
        return None
    return box


def camera_key(path: Path):
    """tools/capture.py・capture_all.py で撮った写真のファイル名（cam<番号>_<日付>_…）から、「カメラの番号＋撮った日」を取る。
    2026-12-15：同じ番号でも日によってちがうカメラだった（12-08 の cam5 はセンター、12-15 の cam5 は真横）ので、日付も見る。
    日付がなければカメラの番号だけ。cam で始まらなければ None"""
    parts = path.stem.split("_")
    head = parts[0]
    if not (head.startswith("cam") and head[3:].isdigit()):
        return None
    if len(parts) > 1 and len(parts[1]) == 8 and parts[1].isdigit():
        return f"{head}_{parts[1]}"
    return head


def background_references(bg_dir: Path, max_side: int):
    """カメラごとの背景（中央値画像）。{カメラの番号: 画像}。番号のない背景は None のキーに入れる"""
    files = sorted(p for p in bg_dir.iterdir() if p.suffix.lower() in EXTS) if bg_dir.exists() else []
    groups = {}
    for p in files:
        groups.setdefault(camera_key(p), []).append(p)
    refs = {}
    for key, group in groups.items():
        # 撮った順に、まんべんなく 40 枚（はじめの 30 枚だけだと、何も無い台だけになり、あとで撮ったフライパンありの背景を使わない。12-15）
        if len(group) > 40:
            group = [group[i] for i in np.linspace(0, len(group) - 1, 40).astype(int)]
        imgs = [load_image(p, max_side) for p in group]
        h, w = imgs[0].shape[:2]
        imgs = [im for im in imgs if im.shape[:2] == (h, w)]
        refs[key] = np.median(np.stack(imgs), axis=0).astype(np.uint8)
    return refs


def diff_box(img: np.ndarray, ref: np.ndarray, thr: int = 40):
    """固定カメラの背景との差分から物体の枠を返す。木目の台でも使える。失敗したら None"""
    if img.shape != ref.shape:
        ref = cv2.resize(ref, (img.shape[1], img.shape[0]))
    d = cv2.absdiff(img, ref).max(axis=2)
    mask = (d > thr).astype(np.uint8) * 255
    mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((5, 5), np.uint8))
    mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, np.ones((15, 15), np.uint8))
    contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return None
    h, w = mask.shape
    areas = [cv2.contourArea(c) for c in contours]
    biggest = max(areas)
    if biggest < 0.003 * w * h:
        return None
    pts = np.vstack([c for c, a in zip(contours, areas) if a >= 0.15 * biggest])
    x, y, bw, bh = cv2.boundingRect(pts)
    if (bw * bh) / (w * h) > 0.92:
        return None
    return (x, y, x + bw, y + bh)


def saturation_box(img: np.ndarray, work_side: int = 640, min_sat: int = 70, min_val: int = 40):
    """白い机の上の「色のついた物」の枠を返す。机・影・黒い縁は彩度が低いので除外される。失敗したら None"""
    h, w = img.shape[:2]
    s = work_side / max(h, w)
    small = cv2.resize(img, (max(1, round(w * s)), max(1, round(h * s)))) if s < 1 else img.copy()
    hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
    mask = ((hsv[:, :, 1] >= min_sat) & (hsv[:, :, 2] >= min_val)).astype(np.uint8) * 255
    k = np.ones((7, 7), np.uint8)
    mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, k)
    contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return None
    sh, sw = mask.shape
    # 一番大きい塊と、その 15% 以上の大きさの塊をまとめて 1 つの枠にする（包丁の柄と刃が離れて見えても拾う）
    areas = [cv2.contourArea(c) for c in contours]
    biggest = max(areas)
    if biggest < 0.005 * sw * sh:
        return None
    pts = np.vstack([c for c, a in zip(contours, areas) if a >= 0.15 * biggest])
    x, y, bw, bh = cv2.boundingRect(pts)
    if (bw * bh) / (sw * sh) > 0.92:
        return None
    inv = 1 / s if s < 1 else 1
    return (int(x * inv), int(y * inv), int((x + bw) * inv), int((y + bh) * inv))


def grabcut_box(img: np.ndarray, work_side: int = 480, margin: float = 0.04):
    """中央付近にある物体の枠 (x0,y0,x1,y1) を返す。失敗したら None"""
    h, w = img.shape[:2]
    s = work_side / max(h, w)
    small = cv2.resize(img, (max(1, round(w * s)), max(1, round(h * s)))) if s < 1 else img.copy()
    sh, sw = small.shape[:2]
    rect = (int(sw * margin), int(sh * margin), int(sw * (1 - 2 * margin)), int(sh * (1 - 2 * margin)))
    mask = np.zeros((sh, sw), np.uint8)
    bgd = np.zeros((1, 65), np.float64)
    fgd = np.zeros((1, 65), np.float64)
    try:
        cv2.grabCut(small, mask, rect, bgd, fgd, 5, cv2.GC_INIT_WITH_RECT)
    except cv2.error:
        return None
    fg = np.where((mask == cv2.GC_FGD) | (mask == cv2.GC_PR_FGD), 255, 0).astype(np.uint8)
    fg = cv2.morphologyEx(fg, cv2.MORPH_OPEN, np.ones((5, 5), np.uint8))
    contours, _ = cv2.findContours(fg, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return None
    c = max(contours, key=cv2.contourArea)
    x, y, bw, bh = cv2.boundingRect(c)
    frac = (bw * bh) / (sw * sh)
    if frac < 0.02 or frac > 0.92:  # 小さすぎ/大きすぎ = 失敗とみなす
        return None
    inv = 1 / s if s < 1 else 1
    return (int(x * inv), int(y * inv), int((x + bw) * inv), int((y + bh) * inv))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--full", action="store_true", help="枠付けをせず画像全体を枠にする")
    ap.add_argument("--method", choices=["auto", "color", "diff", "sat", "grabcut"], default="auto",
                    help="auto: _background があれば diff、無ければ sat / diff: 固定カメラの背景差分（tools/capture.py で撮ったとき）"
                         " / sat: 白い机の上の色つき物体を彩度で切り出す / grabcut: 背景が単色でないとき")
    ap.add_argument("--max-side", type=int, default=1280, help="保存する画像の長辺ピクセル")
    ap.add_argument("--val", type=float, default=0.15, help="検証用に回す割合")
    ap.add_argument("--seed", type=int, default=0)
    args = ap.parse_args()

    if not RAW.exists():
        raise SystemExit(f"{RAW} がありません。dataset/raw/<クラス名>/ に写真を入れてください")

    class_dirs = sorted(d for d in RAW.iterdir() if d.is_dir() and not d.name.startswith((".", "_")))
    negative_dirs = sorted(d for d in RAW.iterdir() if d.is_dir() and d.name.startswith("_"))  # ラベルなし（何も無い台・手だけ など）
    names = [d.name for d in class_dirs]
    if not names:
        raise SystemExit("dataset/raw/ にクラスのフォルダがありません（例: dataset/raw/にんじん/）")

    # 出力を作り直す
    for sub in ("images/train", "images/val", "labels/train", "labels/val"):
        p = OUT / sub
        if p.exists():
            shutil.rmtree(p)
        p.mkdir(parents=True)
    if PREVIEW.exists():
        shutil.rmtree(PREVIEW)

    random.seed(args.seed)
    stats = {}
    fallback = 0

    bg_ref = None
    bg_refs = {}
    if args.method in ("auto", "diff"):
        bg_refs = background_references(RAW / BACKGROUND_DIR, args.max_side)
        bg_ref = bg_refs[None] if None in bg_refs else next(iter(bg_refs.values()), None)
        if bg_refs:
            print("背景のあるカメラ:", ", ".join(str(k or "番号なし") for k in bg_refs))
        if args.method == "diff" and bg_ref is None:
            raise SystemExit("--method diff には dataset/raw/_background/ の写真が必要です（tools/capture.py の B キー）")
    method = "diff" if bg_ref is not None else ("sat" if args.method == "auto" else args.method)
    print(f"枠付けの方法: {method}")

    skipped = []
    multi_box = [0]  # かけらごとに枠を 2 つ以上付けた写真の数（12-08）
    color_skipped = {"none": 0, "mixed": 0}  # 色で枠を付けられず、使わなかった写真

    def list_photos(d: Path):
        """iCloud で未ダウンロードのファイル（実体が 0 ブロック）は読むと固まるので最初から除外する"""
        files = sorted(p for p in d.iterdir() if p.suffix.lower() in EXTS)
        ready = [p for p in files if getattr(p.stat(), "st_blocks", 1) > 0]
        for p in files:
            if p not in ready:
                skipped.append(p.name)
        if len(ready) < len(files):
            print(f"  {d.name}: {len(files) - len(ready)} 枚が iCloud から未ダウンロードのため除外")
        return ready

    def process(src: Path, cls_idx, cls_name):
        nonlocal fallback
        try:
            img = load_image(src, args.max_side)
        except (OSError, TimeoutError) as e:  # iCloud 未ダウンロードなど
            skipped.append(src.name)
            print(f"  読めない: {src.name} ({e})")
            return
        h, w = img.shape[:2]
        color_result = None
        if cls_idx is not None and not args.full and cls_name in CLASS_COLORS and args.method in ("auto", "color"):
            # 色の決まっているおもちゃは、色で枠を付ける。付けられない写真（写っていない・別のおもちゃがまざった）は使わない
            color_result, color_found = color_box(img, cls_name)
            if color_result != "ok":
                color_skipped[color_result] += 1
                return
        split = "val" if random.random() < args.val else "train"
        stem = f"{cls_name}_{src.stem}"
        cv2.imwrite(str(OUT / "images" / split / f"{stem}.jpg"), img, [cv2.IMWRITE_JPEG_QUALITY, 92])
        label_path = OUT / "labels" / split / f"{stem}.txt"
        if cls_idx is None:  # 背景画像: ラベル無し（空ファイル）
            label_path.write_text("")
            return
        boxes = None  # 色で付けた枠（かけらごとに複数。12-08）
        box = None
        if color_result == "ok":
            boxes = color_found
        elif args.full:
            box = None
        elif method == "diff" and (bg_refs.get(camera_key(src)) is not None or camera_key(src) is None) \
                and img.shape == (bg_refs.get(camera_key(src)) if camera_key(src) else bg_ref).shape:
            ref = bg_refs.get(camera_key(src)) if camera_key(src) else bg_ref  # 同じカメラの背景とくらべる
            box = diff_box(img, ref) or saturation_box(img)
        elif method == "diff":
            # 背景と解像度が違う写真（別のカメラ・スマホ）は差分が使えないので彩度で
            box = saturation_box(img) or grabcut_box(img)
        elif method == "sat":
            box = saturation_box(img) or grabcut_box(img)
        else:
            box = grabcut_box(img)
        color = (60, 220, 90)
        if boxes is None:
            if box is None:
                m = 0.02
                box = (int(w * m), int(h * m), int(w * (1 - m)), int(h * (1 - m)))
                color = (60, 60, 255)
                fallback += 1
            boxes = [box]
        lines = []
        pv = img.copy()  # 確認用プレビュー
        for x0, y0, x1, y1 in boxes:
            cx, cy, bw, bh = (x0 + x1) / 2 / w, (y0 + y1) / 2 / h, (x1 - x0) / w, (y1 - y0) / h
            lines.append(f"{cls_idx} {cx:.6f} {cy:.6f} {bw:.6f} {bh:.6f}\n")
            cv2.rectangle(pv, (x0, y0), (x1, y1), color, 3)
        if len(boxes) > 1:
            multi_box[0] += 1
        label_path.write_text("".join(lines))
        pdir = PREVIEW / cls_name
        pdir.mkdir(parents=True, exist_ok=True)
        cv2.imwrite(str(pdir / f"{stem}.jpg"), cv2.resize(pv, (w // 2, h // 2)), [cv2.IMWRITE_JPEG_QUALITY, 80])

    for idx, d in enumerate(class_dirs):
        files = list_photos(d)
        for f in files:
            process(f, idx, d.name)
        stats[d.name] = len(files)
        print(f"{d.name}: {len(files)} 枚")

    for bg in negative_dirs:
        files = list_photos(bg)
        for f in files:
            process(f, None, bg.name)
        stats[bg.name] = len(files)
        print(f"{bg.name}（ラベル無し）: {len(files)} 枚")

    (OUT / "data.yaml").write_text(
        f"path: {OUT}\ntrain: images/train\nval: images/val\nnames:\n" + "".join(f"  {i}: {n}\n" for i, n in enumerate(names)),
        encoding="utf-8",
    )
    (OUT / "classes.json").write_text(json.dumps(names, ensure_ascii=False), encoding="utf-8")
    print(f"\nクラス: {names}")
    print(f"GrabCut 失敗→画像全体を枠にした枚数: {fallback}（dataset/preview/ の赤い枠）")
    print(f"かけらごとに枠を 2 つ以上付けた写真: {multi_box[0]} 枚（2 つに割った野菜など）")
    print(f"色で枠を付けられず使わなかった写真：その色がない {color_skipped['none']} 枚・ほかのおもちゃがまざった {color_skipped['mixed']} 枚")
    if skipped:
        print(f"読めずに飛ばした写真: {len(skipped)} 枚（iCloud から Mac にダウンロードされていない可能性。Finder で右クリック→「今すぐダウンロード」）")
    print(f"出力: {OUT}  プレビュー: {PREVIEW}")


if __name__ == "__main__":
    main()
