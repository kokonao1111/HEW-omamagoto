"""フライパン専用の写真を検査し、撮影時の分割を保ってYOLOv8nを学習する。"""
import argparse
from collections import Counter
from datetime import datetime
import hashlib
import os
from pathlib import Path
import shutil
import sys

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / "dataset" / "pan"
NAMES = ("pan",)
# 野菜入りでも丸い本体だけに1枠。手や背景のみの写真は負例（枠なし）。
SCENES = (
    ("empty", "空のフライパン", (0,), 120, 30),
    ("filled", "野菜入り", (0,), 120, 30),
    ("hand", "手が重なる", (0,), 80, 20),
    ("tilt", "傾き・距離の変化", (0,), 80, 20),
    ("none", "手・背景のみ", (), 80, 20),
)
STAGES = [(split, key, title, ids, train if split == "train" else val)
          for split in ("train", "val") for key, title, ids, train, val in SCENES]
EXPECTED = {key: ids for key, _, ids, _, _ in SCENES}


def label_path(image):
    return image.parents[2] / "labels" / image.parent.name / (image.stem + ".txt")


def read_boxes(path, expected):
    boxes = {}
    for row in path.read_text(encoding="utf-8").splitlines():
        if not row.strip():
            continue
        k, x, y, w, h = row.split()
        k = int(k)
        x, y, w, h = map(float, (x, y, w, h))
        box = (x-w/2, y-h/2, x+w/2, y+h/2)
        if k in boxes or min(w, h) <= 0 or not all(-1e-6 <= v <= 1.000001 for v in box):
            raise ValueError(f"不正な枠 {row}")
        boxes[k] = box
    if set(boxes) != set(expected):
        raise ValueError(f"必要な枠 {expected} / 実際の枠 {list(boxes)}")
    return boxes


def images(root, split):
    return sorted((root / "images" / split).glob("*.jpg"))


def excluded(photo):
    return photo.with_suffix(".skip").exists()


def dataset(root=DATA):
    """既存写真は読み取り専用。重複、ラベル不整合、破損を学習開始前に検出。"""
    result = {"train": [], "val": []}
    seen = {}
    for split, files in result.items():
        for photo in images(root, split):
            if excluded(photo):
                continue
            try:
                category = photo.stem.split("_")[0]
                ids = EXPECTED[category]
                read_boxes(label_path(photo), ids)
                raw = photo.read_bytes()
                key = hashlib.sha256(raw).digest()
                if key in seen:
                    raise ValueError(f"同じ写真が重複しています {seen[key]}")
                if not raw or cv2.imdecode(np.frombuffer(raw, np.uint8), cv2.IMREAD_COLOR) is None:
                    raise ValueError("画像が読めません")
                seen[key] = photo
            except (KeyError, ValueError, OSError, cv2.error) as exc:
                raise ValueError(f"{photo}  {exc}") from exc
            files.append((photo, ids))
    return result


def report(records):
    ready = True
    for split, files in records.items():
        counts = Counter(c for _, ids in files for c in ids)
        neg = sum(not ids for _, ids in files)
        print(f"{split}  {len(files)}枚  フライパン {counts[0]}  背景 {neg}")
        ready &= all(counts[c] for c in range(len(NAMES)))
    return ready


def snapshot(records, dest):
    """キャッシュや撮影中の追加・修正が進行中の学習に影響しないよう分離。"""
    dest.mkdir(parents=True, exist_ok=False)
    for split, files in records.items():
        for part in ("images", "labels"):
            (dest / part / split).mkdir(parents=True)
        for photo, ids in files:
            shutil.copyfile(photo, dest / "images" / split / photo.name)
            target = dest / "labels" / split / label_path(photo).name
            shutil.copyfile(label_path(photo), target)
            read_boxes(target, ids)
    path = dest / "data.yaml"
    path.write_text(f'path: "{dest.resolve().as_posix()}"\ntrain: images/train\nval: images/val\n'
                    f'names: [{", ".join(NAMES)}]\n', encoding="utf-8")
    return path


def gpu():
    os.chdir(ROOT)
    sys.path.insert(0, str(ROOT / ".venv" / "stove-gpu"))
    os.environ.update(YOLO_AUTOINSTALL="false", YOLO_OFFLINE="true", WANDB_MODE="disabled",
                      YOLO_CONFIG_DIR=str(ROOT / ".venv" / "stove-settings"), OMP_NUM_THREADS="4")
    import torch
    import torchvision
    if not torch.cuda.is_available():
        raise RuntimeError("CUDAが使えません。GPU版PyTorchを確認してください。")
    print(torch.cuda.get_device_name(0), "torch", torch.__version__, "torchvision", torchvision.__version__)
    if not (ROOT / "weights/yolov8n.pt").is_file():
        raise FileNotFoundError("weights/yolov8n.pt がありません")


def fit(records, name, epochs, size, batch):
    import train
    if not report(records):
        raise ValueError("学習用と検証用の両方にフライパンの写真が必要です。先に撮影してください。")
    if any((train.MODELS / (name + ext)).exists() for ext in (".onnx", ".json")):
        raise FileExistsError(name)
    yaml = snapshot(records, train.RUNS / name / "dataset")
    train.main(["--data", str(yaml), "--model", "weights/yolov8n.pt", "--out", name,
                "--epochs", str(epochs), "--imgsz", str(size), "--batch", str(batch),
                "--workers", "0", "--device", "0"])
    return train.MODELS / (name + ".onnx")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--train", action="store_true", help="指定しないとデータとGPUの確認だけ")
    ap.add_argument("--epochs", type=int, default=60)
    ap.add_argument("--imgsz", type=int, default=640)
    ap.add_argument("--batch", type=int, default=8)
    args = ap.parse_args()
    gpu()
    records = dataset()
    if args.train:
        name = datetime.now().strftime("pan_%Y%m%d_%H%M%S")
        print("完成モデル", fit(records, name, args.epochs, args.imgsz, args.batch))
    else:
        print("学習できます" if report(records) else "未撮影のクラスがあります。撮影画面で続けてください。")
