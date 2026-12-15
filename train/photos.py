"""学習用の写真の置き場所と数え方（tools/shoot.py と train/kitchen_train.py が使う共通の部品）。2026-12-11

写真用のリポジトリ（train/photos.json の photos_dir。ふつうはこのリポジトリのとなりの HEW-omamagoto-photos）の中身:

  home/<名前>/<野菜の id>/<名前>_<日時>.jpg   家で、手に持った Web カメラで撮った写真
  home/<名前>/_nothing/                        家で撮った「何も写っていない」写真（白い紙だけ・手だけ）
  board/<日付>/<野菜の id>/cam<番号>_<日時>.jpg 本番の台に固定した Web カメラで撮った写真
  board/<日付>/_background/                   何も置いていない台（枠付けのため。学習では「何もない」写真として使う）
  board/<日付>/_nothing/                      台の上に手だけ・腕だけ
  history.csv                                 学習のたびの点数（みんなで共有する）

写真のとなりの .txt に、撮ったときに付けた枠（中心 x・中心 y・幅・高さ。画像に対する 0〜1 の割合）が 1 行で入っている。
"""
import json
import re
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SETTINGS = ROOT / "train" / "photos.json"
FALLBACK_DIR = ROOT / "dataset" / "photos"  # 写真用のリポジトリがまだ無いときの置き場所（git に入らない）
IMAGE_EXTS = {".jpg", ".jpeg", ".png"}
NOTHING_DIRS = ("_nothing", "_background")


def load_settings():
    s = json.loads(SETTINGS.read_text(encoding="utf-8"))
    s["names"] = {c["id"]: c["name"] for c in s["classes"]}
    return s


def photos_dir(settings, warn=True):
    """写真用のリポジトリの場所。無ければ dataset/photos/ を使う"""
    d = (ROOT / settings["photos_dir"]).resolve()
    if d.exists():
        return d
    if warn:
        print(f"※ 写真用のリポジトリ {d} がありません。かわりに {FALLBACK_DIR} に保存します")
        print("  （写真用のリポジトリを、このリポジトリのとなりに clone すると、そちらに保存されます）")
    FALLBACK_DIR.mkdir(parents=True, exist_ok=True)
    return FALLBACK_DIR


def safe_name(text):
    """フォルダ名に使えない文字を取りのぞく（日本語はそのまま使える）"""
    text = re.sub(r'[\\/:*?"<>|\s]+', "_", text.strip())
    return text.strip("._") or "noname"


def list_images(d: Path):
    if not d.is_dir():
        return []
    return sorted(p for p in d.iterdir() if p.suffix.lower() in IMAGE_EXTS)


def write_image(path: Path, img, quality=90):
    """日本語の入った場所にも書ける（cv2.imwrite は Windows で日本語のパスに書けない）"""
    path.parent.mkdir(parents=True, exist_ok=True)
    ok, buf = cv2.imencode(".jpg", img, [cv2.IMWRITE_JPEG_QUALITY, quality])
    if not ok:
        raise OSError(f"画像にできませんでした: {path}")
    path.write_bytes(buf.tobytes())


def read_image(path: Path):
    return cv2.imdecode(np.fromfile(str(path), dtype=np.uint8), cv2.IMREAD_COLOR)


def write_box(path: Path, box, w, h):
    """枠 (x0, y0, x1, y1)（画素）を、写真のとなりの .txt に割合で書く"""
    x0, y0, x1, y1 = box
    path.with_suffix(".txt").write_text(
        f"{(x0 + x1) / 2 / w:.6f} {(y0 + y1) / 2 / h:.6f} {(x1 - x0) / w:.6f} {(y1 - y0) / h:.6f}\n", encoding="utf-8")


def read_box(img_path: Path):
    """写真のとなりの .txt の枠（中心 x・中心 y・幅・高さ の割合）。無ければ None"""
    t = img_path.with_suffix(".txt")
    if not t.exists():
        return None
    parts = t.read_text(encoding="utf-8").split()
    return tuple(float(v) for v in parts[:4]) if len(parts) >= 4 else None


def collect(root: Path, settings):
    """写真を全部集める。{(source, group, class_id): [写真]}。source は home / board、group は名前か日付"""
    found = {}
    for source in ("home", "board"):
        base = root / source
        if not base.is_dir():
            continue
        for group in sorted(p for p in base.iterdir() if p.is_dir()):
            for cls in [c["id"] for c in settings["classes"]] + list(NOTHING_DIRS):
                files = list_images(group / cls)
                if files:
                    found[(source, group.name, cls)] = files
    return found


def count_class(root: Path, source, group, cls):
    """家：その人の枚数。台：全部の日付を合わせた枚数"""
    if source == "home":
        return len(list_images(root / "home" / group / cls))
    base = root / "board"
    return sum(len(list_images(d / cls)) for d in base.iterdir() if d.is_dir()) if base.is_dir() else 0
