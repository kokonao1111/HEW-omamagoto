"""フライパン本体の撮影・枠の修正。初期状態では保存しない。"""
import argparse
from datetime import datetime
import time

import cv2
import numpy as np

from shoot import ROOT, draw_lines, open_or_exit, photos, quality
from stove import DATA, NAMES, STAGES, excluded, images, label_path, read_boxes
from pan_detect import PanFinder

WINDOW = "HEW - Pan YOLO"
V = (16, 60, 960, 540)
WHITE, MUTE, GREEN, AMBER = (250, 249, 245), (198, 185, 170), (158, 231, 82), (61, 195, 255)
COLORS = (GREEN,)
LABELS = ("フライパン",)


def rim_box(pan):
    # 回転した楕円の外接枠。柄を含めると鍋の中心がずれる。
    angle = np.deg2rad(pan.angle)
    a, b = np.array(pan.axes) / 2
    dx = np.hypot(a*np.cos(angle), b*np.sin(angle))
    dy = np.hypot(a*np.sin(angle), b*np.cos(angle))
    x, y = pan.center
    return tuple(round(v) for v in (x-dx, y-dy, x+dx, y+dy))


class Suggest:
    def __init__(self):
        self.finder = PanFinder(robust=True, check_rim=True, min_area=0.025)
        self.prev = None

    def __call__(self, frame):
        # 追跡中に見失った枠を前のフレームから流用しない。
        self.prev = self.finder.find(frame, prefer=self.prev)
        return {0: rim_box(self.prev)} if self.prev else {}


def check(frame, boxes, ids, last):
    if set(boxes) - set(ids):
        return "パンをどけてください。誤検出なら F", None
    for k in ids:
        if k not in boxes:
            return LABELS[k] + " の枠が必要です", None
        x, y, r, b = boxes[k]
        if min(x, y, frame.shape[1]-r, frame.shape[0]-b) < 0 or min(r-x, b-y) < 10:
            return LABELS[k] + " を画面内に収めてください", None
    # 無地の背景は輪郭がなくてもよい。
    reason, small, _ = quality(frame, boxes.get(0), last, 12 if ids else 0, need_box=bool(ids))
    return reason, small


def write_labels(photo, frame, boxes):
    h, w = frame.shape[:2]
    text = "".join(f"{k} {(x+r)/(2*w):.7f} {(y+b)/(2*h):.7f} {(r-x)/w:.7f} {(b-y)/h:.7f}\n"
                   for k, (x, y, r, b) in sorted(boxes.items()))
    label = label_path(photo)
    label.parent.mkdir(parents=True, exist_ok=True)
    tmp = label.with_suffix(".tmp")
    tmp.write_text(text, encoding="utf-8")
    tmp.replace(label)


def save(root, stage, frame, boxes):
    split, key, _, ids, _ = STAGES[stage]
    if set(boxes) != set(ids):
        raise ValueError("場面と枠が一致しません")
    stamp = datetime.now().strftime("%Y%m%d_%H%M%S_%f")
    photo = root / "images" / split / f"{key}_{stamp}.jpg"
    write_labels(photo, frame, boxes)
    photos.write_image(photo, frame, quality=95)
    print("保存", photo.name, flush=True)
    return photo


def counts_at(root):
    return [sum(not excluded(p) for p in (root / "images" / split).glob(key + "_*.jpg"))
            for split, key, *_ in STAGES]


def next_stage(counts):
    return next((i for i, row in enumerate(STAGES) if counts[i] < row[4]), None)


class Editor:
    def __init__(self):
        self.selected = None
        self.start = self.end = None
        self.boxes = {}

    def edit(self, frame, boxes, ids):
        self.frame = frame
        self.boxes = {k: v for k, v in boxes.items() if k in ids}
        self.selected = next((k for k in ids if k not in boxes), ids[0] if ids else None)
        self.start = None

    def mouse(self, event, x, y, flags, param):
        if self.selected is None:
            return
        vx, vy, vw, vh = V
        h, w = self.frame.shape[:2]
        pt = (max(0, min(w, round((x-vx)*w/vw))), max(0, min(h, round((y-vy)*h/vh))))
        if event == cv2.EVENT_LBUTTONDOWN and vx <= x < vx+vw and vy <= y < vy+vh:
            self.start = self.end = pt
        if self.start is not None:
            self.end = pt
            if event == cv2.EVENT_LBUTTONUP:
                a, b = self.start
                if min(abs(pt[0]-a), abs(pt[1]-b)) >= 10:
                    self.boxes[self.selected] = (min(a, pt[0]), min(b, pt[1]), max(a, pt[0]), max(b, pt[1]))
                self.start = None


def show(frame, boxes, stage, counts, status, note, editor=None, review=False):
    split, key, title, ids, target = STAGES[stage]
    canvas = np.full((656, 1344, 3), (36, 30, 24), np.uint8)
    vx, vy, vw, vh = V
    h, w = frame.shape[:2]
    canvas[vy:vy+vh, vx:vx+vw] = cv2.resize(frame, (vw, vh))
    def point(x, y):
        return vx + round(x*vw/w), vy + round(y*vh/h)
    for k, (x, y, r, b) in boxes.items():
        a, c = point(x, y)
        cv2.rectangle(canvas, (a, c), point(r, b), COLORS[k], 3)
        cv2.putText(canvas, NAMES[k], (max(vx, a), max(vy+20, c-8)),
                    cv2.FONT_HERSHEY_SIMPLEX, .7, COLORS[k], 2, cv2.LINE_AA)
    if editor and editor.start:
        cv2.rectangle(canvas, point(*editor.start), point(*editor.end), WHITE, 2)
    helper = {
        "empty": "中身を空にし、位置と柄の向きを変えます。緑の枠は柄を除いた丸い本体だけ。",
        "filled": "野菜の数と置き方を変えます。野菜には枠を付けず、フライパンの丸い本体だけを囲みます。",
        "hand": "手でふちの一部を隠します。枠がずれたら F を押して丸い本体全体を囲みます。",
        "tilt": "距離や傾きを変え、ふちが画面に収まるように。緑の枠に柄を含めないでください。",
        "none": "フライパンをどけ、手・野菜・背景だけを撮ります。枠は不要です。",
    }[key]
    lines = [(helper, (18, 14), WHITE, 19), (note, (18, 610), AMBER, 19),
             (status, (1000, 15), GREEN if "連写中" in status else AMBER, 20),
             (title, (1000, 56), WHITE, 26),
             ("学習用" if split == "train" else "検証用  /  置き直して撮影", (1000, 105), MUTE, 17)]
    for i in range(stage//5*5, stage//5*5+5):
        y = 153 + i%5*48
        color = GREEN if i == stage else MUTE
        goal = STAGES[i][4]
        lines.extend([(f"{i%5+1}   {STAGES[i][2]}", (1000, y), color, 16),
                      (f"{counts[i]} / {goal}", (1242, y), color, 16)])
        cv2.rectangle(canvas, (1000, y+29), (1318, y+32), (74, 67, 57), -1)
        if counts[i]:
            cv2.rectangle(canvas, (1000, y+29), (1000+int(318*min(1, counts[i]/goal)), y+32), color, -1)
    if editor:
        active = LABELS[editor.selected] + " をドラッグで囲む" if ids else "パンがないことを確認"
        keys = [active, "柄を含めず、ふちの外周に合わせる", "Enter   この枠で保存",
                "J / K   前・次   X   除外／復帰" if review else "F   取り消して映像へ", "Q   終了"]
    else:
        keys = ["Space   連写の開始・停止", "Enter    １枚保存", "F    静止して枠を手直し",
                "1〜5   場面     V   学習／検証", "Q   終了"]
    for j, text in enumerate(keys):
        lines.append((text, (1000, 424+j*42), WHITE, 17))
    cv2.imshow(WINDOW, draw_lines(canvas, lines))
    pressed = cv2.waitKey(12) & 255
    return chr(pressed).lower()


def review(root, editor):
    files = [p for split in ("train", "val") for p in images(root, split)]
    if not files:
        raise SystemExit("確認する写真がありません。先に11で撮影してください。")
    index = 0
    counts = counts_at(root)
    while cv2.getWindowProperty(WINDOW, cv2.WND_PROP_VISIBLE) >= 1:
        photo = files[index]
        stage = next(i for i, s in enumerate(STAGES)
                     if s[0] == photo.parent.name and photo.name.startswith(s[1]+"_"))
        ids = STAGES[stage][3]
        frame = photos.read_image(photo)
        h, w = frame.shape[:2]
        boxes = {k: tuple(np.rint(np.array(v)*(w, h, w, h)).astype(int))
                 for k, v in read_boxes(label_path(photo), ids).items()}
        editor.edit(frame, boxes, ids)
        note = photo.name
        while cv2.getWindowProperty(WINDOW, cv2.WND_PROP_VISIBLE) >= 1:
            status = f"確認  {index+1} / {len(files)}" + ("   除外中" if excluded(photo) else "")
            key = show(frame, editor.boxes, stage, counts, status, note, editor, True)
            if key in ("q", "\x1b"):
                return
            if key == "x":
                marker = photo.with_suffix(".skip")
                if marker.exists():
                    marker.unlink()
                else:
                    marker.touch()
                counts = counts_at(root)
            if key in ("\r", "\n"):
                write_labels(photo, frame, editor.boxes)
                note = "枠を保存しました。K で次の写真へ"
            if key in ("j", "k"):
                index = (index + (1 if key == "k" else -1)) % len(files)
                break


def capture(cap, root, editor):
    suggest = Suggest()
    counts = counts_at(root)
    stage = next_stage(counts) or 0
    active = frozen = False
    last = prev = None
    stable = failures = 0
    next_time = until = 0
    notice = ""
    print("Preview ready / saving OFF", counts, flush=True)
    while cv2.getWindowProperty(WINDOW, cv2.WND_PROP_VISIBLE) >= 1:
        if frozen:
            boxes = editor.boxes
        else:
            ok, frame = cap.read()
            if not ok:
                failures += 1
                if failures > 40:
                    raise RuntimeError("カメラの映像が届きません")
                if cv2.waitKey(25) in (27, ord("q")):
                    break
                continue
            failures = 0
            boxes = suggest(frame)
        split, scene, title, ids, target = STAGES[stage]
        reason, small = check(frame, boxes, ids, last)
        if not frozen:
            steady = prev is not None and boxes.keys() == prev.keys() and all(
                abs(u-v) < 14 for k in boxes for u, v in zip(boxes[k], prev[k]))
            stable = stable+1 if steady else 1
            prev = boxes
        now = time.monotonic()
        if counts[stage] >= target:
            reason = "撮影済み。別の場面を選ぶか、Q で終了"
        note = reason or ("少し静止してください" if active and stable < 3 else "枠を確認してください。保存できます")
        status = "枠を修正中" if frozen else "連写中" if active else "保存停止中"
        key = show(frame, boxes, stage, counts, status, notice if now < until else note,
                   editor if frozen else None)
        if key in ("q", "\x1b") or cv2.getWindowProperty(WINDOW, cv2.WND_PROP_VISIBLE) < 1:
            break
        if key == "f":
            active = False
            frozen = not frozen
            if frozen:
                editor.edit(frame, boxes, ids)
            else:
                editor.selected = None
            until = 0
            continue
        if not frozen and key in "12345v":
            stage = (stage+5) % 10 if key == "v" else stage//5*5 + int(key)-1
            active = False
            until = 0
            last = prev = None
            continue
        elif not frozen and key == " ":
            active = not active and counts[stage] < target
            until = 0
            continue
        single = key in ("\r", "\n")
        if not single and not (active and stable >= 3 and now >= next_time):
            continue
        if reason:
            if single:
                notice, until = reason, now+1
            continue
        save(root, stage, frame, boxes)
        last = small
        next_time = now + .55
        counts[stage] += 1
        frozen = False
        editor.selected = None
        notice, until = f"保存しました    {counts[stage]} / {target}", now+.5
        if counts[stage] == target:
            active = False
            last = prev = None
            nxt = next_stage(counts)
            if nxt is None:
                notice = "すべて撮影済み。Q で終了し、12 で確認してください"
            else:
                stage = nxt
                notice = "連写停止。次の場面に置き直してください"
            until = now + 4


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--camera", default="0")
    parser.add_argument("--review", action="store_true")
    args = parser.parse_args()
    editor = Editor()
    cv2.namedWindow(WINDOW, cv2.WINDOW_NORMAL | cv2.WINDOW_KEEPRATIO)
    cv2.imshow(WINDOW, np.full((656, 1344, 3), (36, 30, 24), np.uint8))
    cv2.waitKey(1)
    cv2.resizeWindow(WINDOW, 1190, 581)
    cv2.setMouseCallback(WINDOW, editor.mouse)
    cap = None
    try:
        if args.review:
            review(DATA, editor)
        else:
            cap = open_or_exit(args.camera)
            capture(cap, DATA, editor)
    finally:
        if cap is not None:
            cap.release()
        cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
