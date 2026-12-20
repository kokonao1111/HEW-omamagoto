"""ナス・玉ねぎ専用モデルの映像をローカルで確認する。保存・サーバー送信なし。"""
import argparse
from collections import Counter
from pathlib import Path
import sys

import cv2

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "camera"))
from camera_source import open_or_exit
from onnx_detect import OnnxDetector
from color_check import keep_right_colors
from pair_pan import supplement
from shoot import draw_lines

TITLE = "HEW - Vegetable test"
LABELS = {"eggplant": ("ナス", (250, 166, 215)), "onion": ("玉ねぎ", (72, 212, 255))}


def annotate(frame, detections):
    ratio = min(1.0, 1080 / frame.shape[1])
    view = cv2.resize(frame, None, fx=ratio, fy=ratio, interpolation=cv2.INTER_AREA)
    counts = Counter(d.cls for d in detections)
    texts = []
    for d in detections:
        label, color = LABELS[d.cls]
        x, y, r, b = (int(v * ratio) for v in (d.x1, d.y1, d.x2, d.y2))
        cv2.rectangle(view, (x, y), (r, b), color, 3, cv2.LINE_AA)
        tx, ty = min(x, view.shape[1] - 155), max(y - 34, 1)
        cv2.rectangle(view, (tx, ty), (tx + 152, ty + 32), (31, 27, 22), -1)
        score = f"{d.conf:.0%}" if d.conf else "色"
        texts.append((f"{label}   {score}", (tx + 8, ty + 1), color, 19))
    h, w = view.shape[:2]
    view = cv2.copyMakeBorder(view, 0, 56, 0, 0, cv2.BORDER_CONSTANT, value=(31, 27, 22))
    for i, (cls, (name, color)) in enumerate(LABELS.items()):
        texts.append((f"{name}  {counts[cls]} 個", (20 + i * 165, h + 10), color, 22))
    texts.append(("保存なし     Q  終了", (w - 195, h + 12), (235, 235, 235), 18))
    return draw_lines(view, texts)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--camera", default="0")
    parser.add_argument("--model", type=Path, default=ROOT / "models/test_eggplant_onion.onnx")
    args = parser.parse_args()
    model = OnnxDetector(args.model, conf=0.4)
    if set(model.names.values()) != set(LABELS):
        raise ValueError("ナスと玉ねぎ専用のモデルを指定してください")
    cap = open_or_exit(args.camera)
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                raise RuntimeError("映像を取得できません。カメラの接続を確認してください")
            seen = keep_right_colors(frame, model(frame))
            cv2.imshow(TITLE, annotate(frame, supplement(frame, None, seen, include_outside=True)))
            if cv2.waitKey(1) & 255 in (27, 81, 113) or cv2.getWindowProperty(TITLE, cv2.WND_PROP_VISIBLE) < 1:
                break
    finally:
        cap.release()
        cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
