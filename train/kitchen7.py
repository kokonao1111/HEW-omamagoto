#!/usr/bin/env python3
"""今の野菜のモデル（kitchen_v2：ブロッコリー・にんじん・包丁・レタス・ピーマン）に、ナスと玉ねぎを足して学習し直す。

2026-12-20 に作った。ナス・玉ねぎの写真は、こばだいが写真用のリポジトリ（HEW-omamagoto-photos）の
home/kobadaidesu/eggplant・onion に入れたもの（写真のとなりの .txt が枠。ファイル名の _train_ / _val_ で学習用・確認用）。

やること:
  1. kitchen_v2 を作ったときの写真（dataset/yolo/data.yaml。1 万 4 千枚くらい）は、コピーせずにそのまま使う
  2. ナス・玉ねぎの写真を dataset/kitchen7/ にコピーして、番号付きの枠（YOLO の形）を書く。番号は 5 = eggplant、6 = onion
     （前の 0〜4 の番号は変えない。だから kitchen_v2 の続きから学習できる）
  3. ナス・玉ねぎは枚数が少ないので、学習用だけ --repeat 回くり返して入れる（確認用はくり返さない）
  4. --train を付けると、kitchen_v2 の重み（runs/kitchen_v2/weights/best.pt）から学習し、
     models/kitchen7.onnx に書き出して、kitchen_v2 と種類ごとの点数をくらべる

使い方（Windows。プロジェクトの一番上で）:
  .venv\\Scripts\\python.exe train\\kitchen7.py                     # 写真を集めて数を見るだけ（学習しない）
  .venv\\Scripts\\python.exe train\\kitchen7.py --train --device 0  # 学習まで（RTX で 2 時間くらい）
  .venv\\Scripts\\python.exe train\\kitchen7.py --compare           # 学習が終わったあと、くらべるだけ

できた models/kitchen7.onnx は、まだカメラには使われない。よければ models/kitchen.onnx と入れかえる。
"""
import argparse
import hashlib
import shutil
import sys
from pathlib import Path

import yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(HERE))
import photos  # noqa: E402

IMAGE_EXTS = {".jpg", ".jpeg", ".png", ".bmp", ".webp"}
OUT = ROOT / "dataset" / "kitchen7"
BASE_DATA = ROOT / "dataset" / "yolo" / "data.yaml"
BASE_MODEL = ROOT / "runs" / "kitchen_v2" / "weights" / "best.pt"
NAME = "kitchen7"


def label_of(image: Path) -> Path:
    """YOLO と同じ決まり：パスの中の最後の /images/ を /labels/ にして、拡張子を .txt に"""
    parts = list(image.parts)
    for i in range(len(parts) - 1, -1, -1):
        if parts[i] == "images":
            parts[i] = "labels"
            break
    return Path(*parts).with_suffix(".txt")


def names_list(names):
    if isinstance(names, dict):
        return [names[k] for k in sorted(names, key=int)]
    return list(names)


def images_in(entry: Path):
    if entry.is_dir():
        return sorted(p for p in entry.rglob("*") if p.suffix.lower() in IMAGE_EXTS)
    if entry.suffix == ".txt" and entry.is_file():
        base = entry.parent
        out = []
        for line in entry.read_text(encoding="utf-8").splitlines():
            line = line.strip()
            if line:
                p = Path(line)
                out.append(p if p.is_absolute() else (base / p).resolve())
        return out
    raise SystemExit(f"{entry} が見つかりません（フォルダか、写真の一覧の .txt のはず）")


def load_base(data_yaml: Path):
    """kitchen_v2 の写真（data.yaml）を読む。{split: [写真]} と種類の名前"""
    if not data_yaml.is_file():
        raise SystemExit(f"{data_yaml} がありません。kitchen_v2 を学習した PC（写真がある PC）で実行してください\n"
                         f"  別の場所にあるなら --base-data で data.yaml を指定")
    d = yaml.safe_load(data_yaml.read_text(encoding="utf-8"))
    root = Path(d.get("path") or data_yaml.parent)
    if not root.is_absolute():
        root = (data_yaml.parent / root).resolve()
    if not root.exists():  # 別の PC で作った data.yaml（path が古い）なら、data.yaml のある所
        root = data_yaml.parent
    split = {}
    for key in ("train", "val"):
        entries = d[key] if isinstance(d[key], list) else [d[key]]
        files = []
        for e in entries:
            p = Path(e)
            files += images_in(p if p.is_absolute() else root / p)
        split[key] = files
    return split, names_list(d["names"])


def count_boxes(images, n_names, where):
    """枠の数を種類ごとに数える。枠のファイルがない写真（何も写っていない写真）は 0 個"""
    counts = [0] * n_names
    for img in images:
        lb = label_of(img)
        if not lb.exists():
            continue
        for row in lb.read_text(encoding="utf-8").splitlines():
            if row.strip():
                k = int(float(row.split()[0]))
                if k >= n_names:
                    raise SystemExit(f"{lb} に番号 {k} の枠があります（{where} の種類は {n_names} 個）")
                counts[k] += 1
    return counts


def is_val(path: Path):
    """ファイル名に _val_ があれば確認用、_train_ なら学習用。どちらもなければ、名前から 2 割を確認用にする"""
    stem = path.stem
    if "_val_" in stem or stem.startswith("val_"):
        return True
    if "_train_" in stem or stem.startswith("train_"):
        return False
    return int(hashlib.md5(stem.encode()).hexdigest(), 16) % 5 == 0


def find_new(photos_root: Path, cls: str):
    """写真用のリポジトリから、その種類の写真（枠つき）を全部"""
    found = []
    for source in ("home", "board"):
        for group in sorted(p for p in (photos_root / source).glob("*") if p.is_dir()):
            for img in photos.list_images(group / cls):
                box = photos.read_box(img)
                if box is None:
                    print(f"  ※ 枠のない写真をとばしました: {img}")
                    continue
                found.append((source, group.name, img, box))
    return found


def build(args):
    split, base_names = load_base(args.base_data)
    print(f"前の写真（{args.base_data}）：学習用 {len(split['train'])} 枚・確認用 {len(split['val'])} 枚")
    print(f"  種類：{', '.join(base_names)}")

    names = list(base_names)
    for c in args.add:
        if c not in names:
            names.append(c)

    settings = photos.load_settings()
    photos_root = args.photos or photos.photos_dir(settings, warn=False)
    if not photos_root.is_dir():
        raise SystemExit(f"写真用のリポジトリ {photos_root} がありません。\n"
                         f"  HEW-omamagoto のとなりに clone する：git clone https://github.com/kokonao1111/HEW-omamagoto-photos.git\n"
                         f"  すでにあるなら git pull してから、もう一度")

    if OUT.exists():
        shutil.rmtree(OUT)
    added = {"train": [], "val": []}
    new_counts = {c: {"train": 0, "val": 0, "photos": 0} for c in args.add}
    for c in args.add:
        k = names.index(c)
        items = find_new(photos_root, c)
        if not items:
            raise SystemExit(f"{photos_root} に {c} の写真がありません（home/<名前>/{c}/ か board/<日付>/{c}/）")
        for source, group, img, (cx, cy, w, h) in items:
            sp = "val" if is_val(img) else "train"
            times = 1 if sp == "val" else args.repeat
            new_counts[c]["photos"] += 1
            for r in range(times):
                stem = f"{c}_{source}_{photos.safe_name(group)}_{img.stem}" + (f"_r{r}" if times > 1 else "")
                dst = OUT / "images" / sp / f"{stem}{img.suffix.lower()}"
                dst.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(img, dst)
                lb = label_of(dst)
                lb.parent.mkdir(parents=True, exist_ok=True)
                lb.write_text(f"{k} {cx:.6f} {cy:.6f} {w:.6f} {h:.6f}\n", encoding="utf-8")
                added[sp].append(dst)
                new_counts[c][sp] += 1

    def write_yaml(path, prefix, files, yaml_names):
        for sp in ("train", "val"):
            lines = [str(p.resolve()) for p in files[sp]]
            (OUT / f"{prefix}{sp}.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
        data = {
            "path": str(OUT.resolve()),
            "train": str((OUT / f"{prefix}train.txt").resolve()),
            "val": str((OUT / f"{prefix}val.txt").resolve()),
            "names": {i: n for i, n in enumerate(yaml_names)},
        }
        path.write_text(yaml.safe_dump(data, allow_unicode=True, sort_keys=False), encoding="utf-8")

    write_yaml(OUT / "data.yaml", "", {sp: split[sp] + added[sp] for sp in split}, names)
    # くらべるとき用：前の写真だけ（kitchen_v2 の data.yaml の path が古くても使えるように、一覧にしておく）
    write_yaml(OUT / "base.yaml", "base_", split, base_names)

    # 種類ごとの枠の数
    tr = count_boxes(split["train"] + added["train"], len(names), "学習用")
    va = count_boxes(split["val"] + added["val"], len(names), "確認用")
    print(f"\n書き出し：{OUT / 'data.yaml'}（前の写真はコピーせず、一覧 train.txt・val.txt で使う）")
    print(f"\n{'種類':<10}{'学習用の枠':>10}{'確認用の枠':>10}")
    for i, n in enumerate(names):
        mark = "  ← 足した" if n in args.add else ""
        print(f"{n:<10}{tr[i]:>10}{va[i]:>10}{mark}")
    for c, v in new_counts.items():
        print(f"  {c}: 写真 {v['photos']} 枚（学習用 {v['train'] // max(args.repeat, 1)} 枚 × {args.repeat} 回・確認用 {v['val']} 枚）")
    biggest = max(tr[:len(base_names)] or [0])
    for c in args.add:
        k = names.index(c)
        if tr[k] * 5 < biggest:
            print(f"  ⚠ {c} は、ほかの種類（多いもので {biggest}）よりかなり少ない。--repeat を増やすか、写真を撮り足すとよい")
        if va[k] == 0:
            print(f"  ⚠ {c} の確認用がない（点数が出ない）")
    return OUT / "data.yaml"


def per_class(model_path: Path, data_yaml: Path, device, imgsz):
    from ultralytics import YOLO
    m = YOLO(str(model_path))
    r = m.val(data=str(data_yaml), imgsz=imgsz, device=device, plots=False, verbose=False)
    names = r.names
    ap50 = {names[int(c)]: float(r.box.ap50[i]) for i, c in enumerate(r.box.ap_class_index)}
    return float(r.box.map50), ap50


def compare(args):
    new_pt = ROOT / "runs" / NAME / "weights" / "best.pt"
    data7, base = OUT / "data.yaml", OUT / "base.yaml"
    if not new_pt.exists() or not data7.exists() or not base.exists():
        raise SystemExit(f"{new_pt} か {data7} がありません。先に --train で学習してください")
    print("\nくらべる（確認用の写真で。点数は mAP50、1.0 が満点）")
    old_all, old = per_class(args.model, base, args.device, args.imgsz)
    new_all, new = per_class(new_pt, data7, args.device, args.imgsz)
    print(f"{'種類':<10}{'kitchen_v2':>12}{NAME:>12}")
    for n in sorted(set(old) | set(new), key=lambda n: (n in args.add, n)):
        o = f"{old[n]:.3f}" if n in old else "-"
        w = f"{new[n]:.3f}" if n in new else "-"
        warn = ""
        if n in old and n in new and new[n] < old[n] - 0.02:
            warn = "  ⚠ 下がった"
        elif n in new and new[n] < 0.8:
            warn = "  ⚠ 0.8 より低い"
        print(f"{n:<10}{o:>12}{w:>12}{warn}")
    print(f"{'全体':<10}{old_all:>12.3f}{new_all:>12.3f}")
    print(f"\n※ kitchen_v2 は前の確認用（5 種類）、{NAME} はそれにナス・玉ねぎを足した確認用で測った")
    print(f"よければ models/kitchen.onnx を models/{NAME}.onnx と入れかえる（今の kitchen.onnx は kitchen_v2 と同じ中身）")


def main():
    ap = argparse.ArgumentParser(description="kitchen_v2 にナス・玉ねぎを足して学習し直す")
    ap.add_argument("--base-data", type=Path, default=BASE_DATA, help="kitchen_v2 を学習した data.yaml")
    ap.add_argument("--photos", type=Path, help="写真用のリポジトリの場所（省略すると train/photos.json の photos_dir）")
    ap.add_argument("--add", nargs="+", default=["eggplant", "onion"], help="足す種類（写真用のリポジトリのフォルダ名）")
    ap.add_argument("--repeat", type=int, default=8, help="足す種類の学習用の写真を何回くり返して入れるか")
    ap.add_argument("--train", action="store_true", help="写真を集めたあと、学習まで")
    ap.add_argument("--compare", action="store_true", help="学習が終わったあと、kitchen_v2 と種類ごとにくらべるだけ")
    ap.add_argument("--model", type=Path, default=BASE_MODEL, help="学習を始める重み（kitchen_v2 の best.pt）")
    ap.add_argument("--epochs", type=int, default=60)
    ap.add_argument("--imgsz", type=int, default=640)
    ap.add_argument("--batch", type=int, default=16)
    ap.add_argument("--device", default=None, help="0（GPU）/ cpu / mps。省略で自動")
    args = ap.parse_args()

    if args.compare:
        if not args.model.exists():
            raise SystemExit(f"{args.model} がありません（kitchen_v2 を学習した PC で実行してください）")
        compare(args)
        return

    data7 = build(args)
    if not args.train:
        print(f"\n学習するときは --train を付けてもう一度（例：.venv\\Scripts\\python.exe train\\kitchen7.py --train --device 0）")
        return
    if not args.model.exists():
        raise SystemExit(f"{args.model} がありません（kitchen_v2 を学習した PC で実行してください。\n"
                         f"  ほかの重みから始めるなら --model で指定。yolov8n.pt ならゼロから）")

    import train as trainer
    argv = ["--data", str(data7), "--model", str(args.model), "--out", NAME,
            "--epochs", str(args.epochs), "--imgsz", str(args.imgsz), "--batch", str(args.batch)]
    if args.device is not None:
        argv += ["--device", str(args.device)]
    trainer.main(argv)
    compare(args)


if __name__ == "__main__":
    main()
