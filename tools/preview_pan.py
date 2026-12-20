"""学習後の pan 単体モデルをカメラで確認。写真は保存しない。"""
import argparse
from pathlib import Path

import cv2

from shoot import ROOT, draw_lines, open_or_exit
from onnx_detect import OnnxDetector

TITLE = "HEW - Pan YOLO test"


def load(path=None, conf=0.4):
    if path is None:
        path = max((ROOT / "models").glob("pan_????????_??????.onnx"), default=None)
    if path is None or not path.is_file():
        raise SystemExit("フライパンの学習結果がありません。先に 13 で学習してください。")
    detector = OnnxDetector(path, conf)
    if detector.names != {0: "pan"}:
        raise SystemExit(f"フライパン専用のモデルを指定してください。{detector.names}")
    return path, detector


def render(frame, detector, name):
    found = detector(frame)
    for d in found:
        x, y = round(d.x1), round(d.y1)
        cv2.rectangle(frame, (x, y), (round(d.x2), round(d.y2)), (116, 235, 104), 3)
        cv2.circle(frame, tuple(map(round, d.center)), 5, (116, 235, 104), -1)
        cv2.putText(frame, f"pan {d.conf:.2f}", (x, max(56, y-6)), cv2.FONT_HERSHEY_SIMPLEX,
                    .8, (116, 235, 104), 2, cv2.LINE_AA)
    cv2.rectangle(frame, (0, 0), (frame.shape[1], 37), (36, 30, 24), -1)
    return draw_lines(frame, [(f"{name}     検出 {len(found)} 個     Q  終了", (12, 4), (246, 246, 246), 18)])


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--camera", default="0")
    parser.add_argument("--model", type=Path)
    parser.add_argument("--conf", type=float, default=.4)
    args = parser.parse_args()
    path, detector = load(args.model, args.conf)
    cap = open_or_exit(args.camera)
    try:
        cv2.namedWindow(TITLE, cv2.WINDOW_NORMAL)
        cv2.resizeWindow(TITLE, 1120, 630)
        while cv2.getWindowProperty(TITLE, cv2.WND_PROP_VISIBLE) >= 1:
            ok, frame = cap.read()
            if not ok:
                raise SystemExit("カメラの映像が届きません")
            cv2.imshow(TITLE, render(frame, detector, path.name))
            if cv2.waitKey(1) & 255 in (27, ord("q"), ord("Q")):
                break
    finally:
        cap.release()
        cv2.destroyAllWindows()
