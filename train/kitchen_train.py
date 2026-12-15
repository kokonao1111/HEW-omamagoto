#!/usr/bin/env python3
"""写真用のリポジトリの写真（家・台）で、キッチンのモデル（包丁と野菜を 1 つで見る）を学習する。2026-12-11

やること（上から順に）:
  1. 写真用のリポジトリを pull する（みんなの写真を集める）
  2. 枚数を数えて、足りない所を知らせる（野菜ごと・家と台ごと）
  3. 学習用のデータを作る（dataset/kitchen/）。枠は撮ったときに付けたもの（tools/shoot.py）を使う
     点数を出すための写真（検証用）は「台」の写真だけから選ぶ（家の写真で点数が上がっても、本番で良くなったとは限らないため）
  4. 学習する（runs/kitchen_new/）
  5. 台の写真で点数を出して、history.csv（写真用のリポジトリ）の前の点数とくらべる
  6. models/kitchen_new.onnx に書き出す。--use を付けると models/kitchen.onnx と入れかえる（前のものは kitchen_prev.onnx に残す）

使い方（ダブルクリックでも動く：tools/学習する.command（Mac）・tools/学習する.bat（Windows））:
  .venv/bin/python train/kitchen_train.py               # 学習して kitchen_new.onnx に書き出す
  .venv/bin/python train/kitchen_train.py --check       # 枚数を数えるだけ
  .venv/bin/python train/kitchen_train.py --use         # 前に学習した kitchen_new を、本番のモデル（kitchen.onnx）にする
  .venv/bin/python train/kitchen_train.py --epochs 100  # 回数を増やす（時間がかかるが、点数が上がることがある）
"""
import argparse
import csv
import json
import platform
import random
import shutil
import subprocess
import sys
from collections import defaultdict
from datetime import datetime
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import photos  # noqa: E402

ROOT = photos.ROOT
OUT = ROOT / "dataset" / "kitchen"
RUNS = ROOT / "runs"
MODELS = ROOT / "models"
RUN_NAME = "kitchen_new"
VAL_RATIO = 0.2


def pull(root: Path):
    if not (root / ".git").exists():
        return
    heads = subprocess.run(["git", "-C", str(root), "ls-remote", "--heads", "origin"], capture_output=True, text=True)
    if heads.returncode == 0 and not heads.stdout.strip():
        print("写真用のリポジトリには、まだ誰も写真を送っていません（pull はしない）")
        return
    print(f"写真用のリポジトリを pull します: {root}")
    r = subprocess.run(["git", "-C", str(root), "pull", "--ff-only"], capture_output=True, text=True)
    print("  " + (r.stdout.strip() or r.stderr.strip() or "（変化なし）").replace("\n", "\n  "))
    if r.returncode != 0:
        print("  ※ pull できませんでした。今ある写真だけで続けます")


def pad(text, width):
    """日本語（全角は 2 文字分）を考えて、右に空白を足してそろえる"""
    import unicodedata
    n = sum(2 if unicodedata.east_asian_width(ch) in "WF" else 1 for ch in text)
    return text + " " * max(0, width - n)


def report(found, settings):
    """枚数の表を出して、気をつけることを返す"""
    names = settings["names"]
    table = defaultdict(lambda: {"home": 0, "board": 0})
    people, days = set(), set()
    for (source, group, cls), files in found.items():
        table[cls][source] += len(files)
        (people if source == "home" else days).add(group)
    print(f"\n写真の枚数（家：{len(people)} 人・台：{len(days)} 日）")
    print(f"  {pad('', 18)}{'家':>5}{'台':>5}{'合計':>5}")
    warnings = []
    totals = {}
    for c in settings["classes"]:
        n = table[c["id"]]
        totals[c["id"]] = n["home"] + n["board"]
        print(f"  {pad(c['name'], 18)}{n['home']:>6}{n['board']:>6}{totals[c['id']]:>7}")
        if totals[c["id"]] == 0:
            warnings.append(f"{c['name']} の写真が 1 枚もありません（学習では、このクラスは見つけられません）")
        elif n["board"] == 0:
            warnings.append(f"{c['name']} の台の写真がありません（本番の台で撮ってください）")
        elif n["board"] < 0.3 * totals[c["id"]]:
            warnings.append(f"{c['name']} は台の写真が少ない（{n['board']} / {totals[c['id']]} 枚）。本番で弱くなることがあります")
    nothing = sum(table[d]["home"] + table[d]["board"] for d in photos.NOTHING_DIRS)
    print(f"  {pad('何も写っていない', 18)}{'':>12}{nothing:>7}")
    filled = [v for v in totals.values() if v > 0]
    if filled and max(filled) > 3 * min(filled):
        few = [names[k] for k, v in totals.items() if 0 < v < max(filled) / 3]
        warnings.append(f"枚数の差が大きい（少ない：{'・'.join(few)}）。少ないものを足すと、かたよりが減ります")
    if nothing < 30:
        warnings.append("「何も写っていない」写真が少ない（N キーで撮る）。何もないのに野菜と見まちがえやすくなります")
    for w in warnings:
        print("  ⚠ " + w)
    return totals


def chunk_key(path: Path):
    """続けて撮った写真は、ほとんど同じなので、1 分ごとのまとまりで学習用と検証用に分ける（同じような写真が両方に入らないように）"""
    stem = path.stem.rsplit("_", 1)[-1]  # 20261211-153012-123（名前に「_」が入っていてもよいように、後ろから切る）
    return stem[:13]  # 20261211-1530（分まで）


def build(found, settings, seed=0):
    """dataset/kitchen/ を作る。検証用は台の写真から。台の写真が無ければ家の写真から"""
    ids = [c["id"] for c in settings["classes"]]
    if OUT.exists():
        shutil.rmtree(OUT)
    for sub in ("images/train", "images/val", "labels/train", "labels/val"):
        (OUT / sub).mkdir(parents=True)
    rnd = random.Random(seed)
    has_board = any(src == "board" and cls in ids for (src, _, cls) in found)
    val_source = "board" if has_board else "home"
    if not has_board:
        print("\n  ⚠ 台の写真が無いので、家の写真で点数を出します（本番での点数とはちがいます）")
    groups_seen = {}
    stats = {"train": 0, "val": 0, "nolabel": 0}
    for (source, group, cls), files in sorted(found.items()):
        gid = groups_seen.setdefault((source, group), len(groups_seen))  # フォルダ名（日本語の名前など）を、短い英数字にする
        chunks = defaultdict(list)
        for f in files:
            chunks[chunk_key(f)].append(f)
        keys = sorted(chunks)
        # 検証用：まとまりの 2 割（2 つ以上あれば、少なくとも 1 つ）
        val_keys = set()
        if source == val_source and len(keys) >= 2:
            val_keys = set(rnd.sample(keys, max(1, round(len(keys) * VAL_RATIO))))
        for key in keys:
            split = "val" if key in val_keys else "train"
            for f in chunks[key]:
                stem = f"{source}{gid}_{cls.strip('_')}_{f.stem.rsplit('_', 1)[-1]}"
                if cls in ids:
                    box = photos.read_box(f)
                    if box is None:
                        stats["nolabel"] += 1
                        continue
                    label = f"{ids.index(cls)} {box[0]:.6f} {box[1]:.6f} {box[2]:.6f} {box[3]:.6f}\n"
                else:
                    label = ""  # 何も写っていない写真：枠なし
                shutil.copy(f, OUT / "images" / split / f"{stem}{f.suffix.lower()}")
                (OUT / "labels" / split / f"{stem}.txt").write_text(label, encoding="utf-8")
                stats[split] += 1
    (OUT / "data.yaml").write_text(
        f"path: {OUT.as_posix()}\ntrain: images/train\nval: images/val\nnames:\n" + "".join(f"  {i}: {n}\n" for i, n in enumerate(ids)),
        encoding="utf-8")
    print(f"\n学習用 {stats['train']} 枚・検証用（{'台' if val_source == 'board' else '家'}）{stats['val']} 枚"
          + (f"・枠がなくて使わなかった {stats['nolabel']} 枚" if stats["nolabel"] else ""))
    if stats["val"] == 0:
        raise SystemExit("検証用の写真が 0 枚です。もっと写真を撮ってください")
    return OUT / "data.yaml", val_source


def pick_device():
    import torch
    if torch.cuda.is_available():
        return "0"
    if torch.backends.mps.is_available():
        return "mps"
    return "cpu"


def history_rows(path: Path):
    if not path.exists():
        return []
    with path.open(encoding="utf-8") as f:
        return list(csv.DictReader(f))


def use_new():
    """kitchen_new を本番のモデル（kitchen.onnx）にする。前のものは kitchen_prev に残す"""
    new = MODELS / f"{RUN_NAME}.onnx"
    if not new.exists():
        raise SystemExit(f"{new} がありません。先に学習してください")
    for ext in (".onnx", ".json"):
        cur = MODELS / f"kitchen{ext}"
        if cur.exists():
            shutil.copy(cur, MODELS / f"kitchen_prev{ext}")
        shutil.copy(MODELS / f"{RUN_NAME}{ext}", cur)
    print("models/kitchen.onnx を新しいモデルにしました（前のものは models/kitchen_prev.onnx）")
    print("元にもどすとき：kitchen_prev.onnx と kitchen_prev.json を、kitchen.onnx と kitchen.json にコピーする")
    print("※ 新しく足した野菜（唐辛子・なす など）を画面で使うには、camera/ と Unity 側にもその野菜を足す必要があります")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true", help="枚数を数えるだけ")
    ap.add_argument("--use", action="store_true", help="前に学習した kitchen_new を本番のモデルにする")
    ap.add_argument("--no-pull", action="store_true", help="写真用のリポジトリを pull しない")
    ap.add_argument("--model", default="yolov8n.pt", help="もとにするモデル")
    ap.add_argument("--epochs", type=int, default=80)
    ap.add_argument("--imgsz", type=int, default=640)
    ap.add_argument("--batch", type=int, default=16)
    ap.add_argument("--workers", type=int, default=2)
    ap.add_argument("--device", default=None, help="0（NVIDIA）/ mps（Mac）/ cpu。省略すると自動")
    ap.add_argument("--photos", help="写真の場所（省略すると train/photos.json の photos_dir）")
    args = ap.parse_args()

    if args.use:
        use_new()
        return

    settings = photos.load_settings()
    root = Path(args.photos).resolve() if args.photos else photos.photos_dir(settings)
    if not args.no_pull:
        pull(root)
    found = photos.collect(root, settings)
    if not found:
        raise SystemExit(f"写真がありません（{root}）。tools/shoot.py で撮ってください")
    report(found, settings)
    if args.check:
        return

    data, val_source = build(found, settings)

    from ultralytics import YOLO
    device = args.device or pick_device()
    print(f"\n学習を始めます（device={device}・{args.epochs} 回）。")
    if device == "cpu":
        print("  ※ GPU が使えないので時間がかかります（数時間かかることもあります）。Mac（M1 以降）か NVIDIA の GPU のある PC がおすすめ")
    model = YOLO(args.model)
    model.train(
        data=str(data), epochs=args.epochs, imgsz=args.imgsz, batch=args.batch, workers=args.workers, device=device,
        project=str(RUNS), name=RUN_NAME, exist_ok=True, patience=25,
        # おもちゃ・室内向けの水増し：明るさ・色味の変化を多めに（train/train.py と同じ）
        hsv_h=0.02, hsv_s=0.6, hsv_v=0.5, degrees=15, flipud=0.2, fliplr=0.5, scale=0.5,
    )
    best = RUNS / RUN_NAME / "weights" / "best.pt"
    model = YOLO(str(best))
    m = model.val(data=str(data), imgsz=args.imgsz, device=device, plots=False, verbose=False)
    ids = [c["id"] for c in settings["classes"]]
    names = settings["names"]

    print(f"\n点数（{'台' if val_source == 'board' else '家'}の写真で）：mAP50 = {m.box.map50:.3f}（1 に近いほど良い。0.9 以上が目安）")
    per_class = {}
    for i, ci in enumerate(m.box.ap_class_index):
        per_class[ids[int(ci)]] = float(m.box.ap50[i])
    for c in ids:
        if c in per_class:
            flag = "  ← 弱い。この野菜の写真を足す" if per_class[c] < 0.8 else ""
            print(f"  {pad(names[c], 14)}{per_class[c]:.3f}{flag}")

    # 前の点数とくらべる（写真用のリポジトリの history.csv。みんなで共有する）
    hist = root / "history.csv"
    rows = history_rows(hist)
    prev = [r for r in rows if r.get("val") == val_source]
    if prev:
        best_prev = max(float(r["map50"]) for r in prev)
        diff = m.box.map50 - best_prev
        print(f"\nこれまでのいちばん良い点数：{best_prev:.3f} → 今回 {m.box.map50:.3f}（{'+' if diff >= 0 else ''}{diff:.3f}）")
        print("  ※ 検証用の写真が増えると点数の出方も少し変わるので、だいたいの目安として見る")

    # 書き出し
    onnx_path = Path(model.export(format="onnx", imgsz=args.imgsz, opset=12, simplify=True, dynamic=False))
    MODELS.mkdir(exist_ok=True)
    shutil.copy(onnx_path, MODELS / f"{RUN_NAME}.onnx")
    (MODELS / f"{RUN_NAME}.json").write_text(
        json.dumps({"imgsz": args.imgsz, "classes": ids, "base": args.model}, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"\n書き出し：models/{RUN_NAME}.onnx")

    counts = defaultdict(int)
    for (source, _, cls), files in found.items():
        if cls in ids:
            counts[source] += len(files)
    new_file = not hist.exists()
    with hist.open("a", encoding="utf-8", newline="") as f:
        wr = csv.writer(f)
        if new_file:
            wr.writerow(["date", "pc", "val", "map50", "map50_95", "home", "board", "epochs", "per_class"])
        wr.writerow([datetime.now().strftime("%Y-%m-%d %H:%M"), platform.node(), val_source, f"{m.box.map50:.4f}",
                     f"{m.box.map:.4f}", counts["home"], counts["board"], args.epochs,
                     " ".join(f"{k}={v:.3f}" for k, v in per_class.items())])
    print(f"点数を {hist} に書きました（写真用のリポジトリに commit・push すると、みんなでくらべられる）")
    print("\n本番で使うとき：.venv/bin/python train/kitchen_train.py --use（Windows は .venv\\Scripts\\python train\\kitchen_train.py --use）")


if __name__ == "__main__":
    main()
