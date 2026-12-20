"""ナスと玉ねぎの単体撮影。背景はメモリだけに保持する。"""
import argparse
import time
from datetime import datetime

import cv2
import numpy as np
from shoot import al, photos, draw_lines, open_or_exit, quality, ROOT

DATA = ROOT / "dataset" / "eggplant_onion"
NAMES = ("eggplant", "onion")
DISPLAY = ("ナス", "玉ねぎ")
# 検証は野菜を置き直してから別に撮る。
STAGES = (("train", 0, 80), ("train", 1, 80), ("val", 0, 20), ("val", 1, 20))
TITLE = "HEW - Eggplant + Onion"


def prepare(root):
    for split in ("train", "val"):
        for part in ("images", "labels"):
            (root / part / split).mkdir(parents=True, exist_ok=True)
    (root / "data.yaml").write_text(
        f'path: "{root.resolve().as_posix()}"\ntrain: images/train\nval: images/val\nnames: [eggplant, onion]\n',
        encoding="utf-8")


def count(root, stage):
    split, idx, _ = stage
    return sum((root / "images" / split / p.with_suffix(".jpg").name).is_file()
               for p in (root / "labels" / split).glob(NAMES[idx] + "_*.txt"))


def save(root, stage, frame, box):
    split, idx, _ = stage
    stamp = datetime.now().strftime("%Y%m%d_%H%M%S_%f")
    name = NAMES[idx] + "_" + stamp
    h, w = frame.shape[:2]
    x, y, r, b = box
    assert 0 <= x < r <= w and 0 <= y < b <= h
    path = root / "images" / split / (name + ".jpg")
    label = root / "labels" / split / (name + ".txt")
    photos.write_image(path, frame)
    label.write_text(f"{idx} {(x+r)/(2*w):.6f} {(y+b)/(2*h):.6f} {(r-x)/w:.6f} {(b-y)/h:.6f}\n",
                     encoding="utf-8")


def inspect(frame, bg, last):
    if bg is None:
        return None, "机から物をどけて B キー"
    box = al.diff_box(frame, bg)
    if box is None:
        return None, "野菜を１つ置いてください"
    x, y, r, b = box
    h, w = frame.shape[:2]
    if min(x, y, w-r, h-b) < 4 or (r-x)*(b-y) > 0.60*w*h:
        return box, "手を離すか、背景を撮り直す"
    reason, _, _ = quality(frame, box, None, 18)
    if not reason and last is not None:
        old, prev = last
        a, c, d, e = prev
        # 小さな野菜の変化が画面全体の平均で消えないよう、前後の枠の範囲で比較する。
        area = np.s_[min(c,y):max(e,b), min(a,x):max(d,r)]
        if cv2.absdiff(frame[area], old[area]).mean() < 9:
            reason = "向き・位置を変えてください"
    return box, reason


def run(cap, root):
    prepare(root)
    counts = [count(root, s) for s in STAGES]
    def unfinished():
        return next((i for i, s in enumerate(STAGES) if counts[i] < s[2]), None)
    stage = unfinished() or 0
    bg = last = prev = None
    active = False
    stable = 0
    next_save = 0
    notice = ""
    until = 0
    failures = 0
    cv2.namedWindow(TITLE, cv2.WINDOW_NORMAL | cv2.WINDOW_KEEPRATIO)
    cv2.resizeWindow(TITLE, 1220, 540)
    print("Preview ready", counts, flush=True)
    while cv2.getWindowProperty(TITLE, cv2.WND_PROP_VISIBLE) >= 1:
        ok, frame = cap.read()
        if not ok:
            failures += 1
            if failures > 40:
                raise RuntimeError("カメラの映像を取得できません")
            if cv2.waitKey(25) in (27, ord("q")):
                break
            continue
        failures = 0
        now = time.monotonic()
        split, idx, target = STAGES[stage]
        box, reason = inspect(frame, bg, last)
        if reason is None:
            stable = stable + 1 if prev and max(abs(u-v) for u,v in zip(prev,box)) < 12 else 1
            if stable < 3:
                reason = "少し静止してください"
        else:
            stable = 0
        prev = box
        if active and reason is None and now >= next_save:
            save(root, STAGES[stage], frame, box)
            counts[stage] += 1
            last = frame.copy(), box
            next_save = now + 0.35
            print(NAMES[idx], split, counts[stage], flush=True)
            if counts[stage] >= target:
                active = False
                last = None
                nxt = unfinished()
                notice = "全て撮影済み。Q で終了" if nxt is None else "撮影を停止。次の野菜に交換"
                until = now + 5
                if nxt is not None:
                    stage = nxt
                    split, idx, target = STAGES[stage]
        h, w = frame.shape[:2]
        canvas = np.full((576, 1300, 3), (35, 29, 24), np.uint8)
        view = canvas[35:557, 16:944]
        view[:] = cv2.resize(frame, (928, 522))
        green, white, muted, yellow = (150,235,96), (250,250,250), (207,193,177), (85,200,255)
        if box:
            x,y,r,b = box
            cv2.rectangle(view, (int(x*928/w),int(y*522/h)), (int(r*928/w),int(b*522/h)),
                          green if reason is None else yellow, 3)
        lines = [
            ("野菜を１つだけ置き、枠が全体を囲むことを確認してください", (16,5),white,17),
            ("連写中" if active else "保存停止中",(965,20),green if active else yellow,19),
            (DISPLAY[idx] + ("   /   学習用" if split=="train" else "   /   検証用"),(965,58),white,26),
            (reason or "OK  保存できます",(965,110),yellow if reason else green,16),
            (notice if now < until else "カメラは固定してください",(965,140),muted,16)]
        for i, (kind,k,goal) in enumerate(STAGES):
            yy = 194 + i*47
            color = green if stage==i else muted
            label = ("学習" if kind=="train" else "検証") + "   " + DISPLAY[k]
            lines.extend([(label,(965,yy),color,17),(f"{counts[i]} / {goal}",(1190,yy),color,17)])
            cv2.rectangle(canvas,(965,yy+29),(1265,yy+32),(80,73,68),-1)
            if counts[i]:
                cv2.rectangle(canvas,(965,yy+29),(965+int(300*min(1,counts[i]/goal)),yy+32),color,-1)
        for j, line in enumerate(("B    空の机を背景に設定","1    ナス       2    玉ねぎ","Space    連写開始・停止","Q    終了")):
            lines.append((line,(965,404+36*j),white,17))
        cv2.imshow(TITLE, draw_lines(canvas, lines))
        key = cv2.waitKey(8) & 255
        if key in (27,ord("q"),ord("Q")):
            break
        if key in (ord("b"),ord("B")):
            active = False
            last = prev = None
            samples = [frame]
            for _ in range(6):
                ok, f = cap.read()
                if ok:
                    samples.append(f)
            bg = np.median(np.stack(samples),axis=0).astype(np.uint8)
            notice, until = "背景設定済み。野菜を置く", now + 3
        elif key in (ord("1"),ord("2")):
            active = False
            last = prev = None
            num = key - ord("1")
            stage = num if counts[num] < STAGES[num][2] else num+2
            until = 0
        elif key == 32:
            if active:
                active = False
            elif bg is None:
                notice, until = "先に空の机で B キー", now + 3
            elif counts[stage] >= target:
                notice, until = "この種類は撮影済みです", now + 3
            elif box is None:
                notice, until = "枠を確認してから Space", now + 3
            else:
                active = True
                until = 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--camera", default="0")
    args = parser.parse_args()
    camera = open_or_exit(args.camera)
    try:
        run(camera, DATA)
    finally:
        camera.release()
        cv2.destroyAllWindows()
