#!/usr/bin/env python3
"""学習用の写真を Web カメラで撮る（家でも、本番の台でも同じ道具）。2026-12-11

起動すると「家」か「台」かを聞く。
  家：白い紙の上に野菜を 1 つ置いて、Web カメラを手に持って、いろいろな角度から撮る
  台：本番の台に Web カメラを固定して、台の上に野菜を置いて撮る（最初に B キーで何も置いていない台を撮る）

撮っている間、自動で付く枠を画面に出す。枠が付かない・ぼけている・暗い・前とほとんど同じ写真は保存しない。
保存した写真のとなりの .txt に、その枠が入る（学習は train/kitchen_train.py）。
保存先は写真用のリポジトリ（train/photos.json の photos_dir。中身は train/photos.py の説明）。

使い方（ダブルクリックでも動く：tools/撮影する.command（Mac）・tools/撮影する.bat（Windows））:
  Mac     : .venv/bin/python tools/shoot.py
  Windows : .venv\\Scripts\\python tools\\shoot.py
  （--mode home/board・--name・--camera を付けると、聞かずに始まる）

画面の操作:
  1〜9    : 撮る物を選ぶ
  Space   : 自動撮影の ON / OFF（ON の間、使える写真だけを 1 秒に 3 枚くらい保存する）
  N       : 「何も写っていない」写真を撮る（家：白い紙だけ・手だけ。台：手だけ・腕だけ）。もう一度 N で止める
  B       : 何も置いていない台を撮る（台のときだけ。カメラを動かしたら撮り直す）
  Q / Esc : 終了
"""
import argparse
import json
import sys
import time
from datetime import datetime
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "camera"))
sys.path.insert(0, str(ROOT / "train"))
from camera_source import open_or_exit, source_name  # noqa: E402
import auto_label as al  # noqa: E402  枠の付け方（色・彩度・背景との差）
import photos  # noqa: E402

ME_FILE = Path.home() / ".burikukku_shoot.json"  # 名前とカメラの番号を覚えておく（次からは Enter だけでよい）
SAVE_INTERVAL = 0.3   # 保存の間隔（秒）
DUP_LIMIT = 5.0       # 前に保存した写真との差がこれより小さいと「同じ」とする（0〜255 の平均）
VIEW_W = 960          # 画面に出す映像の幅
PANEL_W = 360         # 右の説明の幅

# 日本語を画面に描くためのフォント
try:
    from PIL import Image, ImageDraw, ImageFont

    _FONT_FILES = [
        "/System/Library/Fonts/ヒラギノ角ゴシック W6.ttc",
        "/System/Library/Fonts/Hiragino Sans GB.ttc",
        "C:/Windows/Fonts/meiryob.ttc",
        "C:/Windows/Fonts/YuGothB.ttc",
        "C:/Windows/Fonts/msgothic.ttc",
        "/usr/share/fonts/opentype/noto/NotoSansCJK-Bold.ttc",
    ]
    _FONT_PATH = next((p for p in _FONT_FILES if Path(p).exists()), None)
except ImportError:
    _FONT_PATH = None


def draw_lines(img, lines):
    """[(文字, (x, y), (B, G, R), 大きさ)] をまとめて描く（1 回だけ PIL に変換する）"""
    if _FONT_PATH is None:
        for text, xy, color, size in lines:
            cv2.putText(img, text.encode("ascii", "ignore").decode(), (xy[0], xy[1] + size), cv2.FONT_HERSHEY_SIMPLEX,
                        size / 30, color, 2)
        return img
    pil = Image.fromarray(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))
    d = ImageDraw.Draw(pil)
    fonts = {}
    for text, xy, color, size in lines:
        font = fonts.setdefault(size, ImageFont.truetype(_FONT_PATH, size))
        d.text(xy, text, font=font, fill=color[::-1])
    return cv2.cvtColor(np.array(pil), cv2.COLOR_RGB2BGR)


# ---------------------------------------------------------------- 枠と、写真の良し悪し

def find_box(mode, frame, cls, bg):
    """枠 (x0, y0, x1, y1) と、付かなかったときのわけ"""
    if mode == "home":
        # 家：白い紙の上の「色のついた所」を枠にする（葉や柄まで入る。色で見る方法は台のカメラに合わせてあり、家の光だと葉や柄が切れた）
        box = al.saturation_box(frame)
        return box, (None if box else "枠が付かない（白い紙の上に置く・近づく）")
    if cls in al.CLASS_COLORS:  # 台：色の決まっているおもちゃは色で（手や影が枠に入らない）
        result, boxes = al.color_box(frame, cls)
        # color_box は 12-08 から枠のリストを返す（切ったかけらごと）。写真の枠のファイルは 1 つだけなので、1 つのときだけ使う（12-21）
        if result == "ok" and len(boxes) == 1:
            return boxes[0], None
        if result == "ok":
            return None, "かけらが 2 つ以上写っている（1 つだけ置く）"
        if result == "mixed":
            return None, "ほかのおもちゃが写っている"
    if bg is None:
        return None, "先に B キーで、何も置いていない台を撮る"
    box = al.diff_box(frame, bg)
    return box, (None if box else "枠が付かない（物が台の上にあるか見る）")


def quality(frame, box, last_small, sharp_min, need_box=True):
    """保存してよい写真なら (None, 小さい画像, くっきり度)、だめなら (わけ, …)"""
    h, w = frame.shape[:2]
    gray = cv2.cvtColor(cv2.resize(frame, (640, 360), interpolation=cv2.INTER_AREA), cv2.COLOR_BGR2GRAY)
    small = cv2.resize(gray, (64, 36), interpolation=cv2.INTER_AREA).astype(np.float32)
    bright = float(gray.mean())
    if bright < 45:
        return "暗い（明るい所で撮る）", small, 0.0
    if bright > 240:
        return "明るすぎる", small, 0.0
    # くっきり度は、物のまわりだけで調べる（白い紙は模様がないので、画面全体だと低く出る）
    region = gray
    if box is not None:
        sx, sy = 640 / w, 360 / h
        x0, y0, x1, y1 = int(box[0] * sx), int(box[1] * sy), int(box[2] * sx) + 1, int(box[3] * sy) + 1
        if (x1 - x0) * (y1 - y0) > 400:
            region = gray[y0:y1, x0:x1]
    sharp = float(cv2.Laplacian(region, cv2.CV_64F).var())
    if sharp < sharp_min:
        return "ぼけている（カメラを止めてから）", small, sharp
    if need_box:
        if box is None:
            return "枠が付かない", small, sharp
        frac = (box[2] - box[0]) * (box[3] - box[1]) / (w * h)
        if frac < 0.002:
            return "小さすぎる（近づく）", small, sharp
        if frac > 0.85:
            return "近すぎる（はなれる）", small, sharp
        edges = (box[0] <= 2) + (box[1] <= 2) + (box[2] >= w - 3) + (box[3] >= h - 3)
        if edges >= 2:
            return "はみ出している（全部写す）", small, sharp
    if last_small is not None and float(np.abs(small - last_small).mean()) < DUP_LIMIT:
        return "前と同じ（角度や向きを変える）", small, sharp
    return None, small, sharp


# ---------------------------------------------------------------- 最初に聞くこと

def ask(prompt, default=""):
    try:
        v = input(f"{prompt}{f' [{default}]' if default else ''}: ").strip()
    except EOFError:
        v = ""
    return v or default


def setup(args):
    me = {}
    if ME_FILE.exists():
        try:
            me = json.loads(ME_FILE.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            me = {}
    mode = args.mode
    # 2 回目から：前回と同じ設定なら Enter だけで始める（続きから）
    if mode is None and not args.ask and me.get("mode_no") and (me.get("name") or me.get("mode_no") == "2"):
        last_mode = "home" if me["mode_no"] == "1" else "board"
        where = f"家・{me.get('name')}" if last_mode == "home" else "台"
        print(f"\n前回と同じ（{where}・カメラ {me.get('camera', '0')}）で、続きから始めます。")
        if ask("Enter で始める（変えるときは c を入れて Enter）").lower() != "c":
            mode = last_mode
            args.name = args.name or (me.get("name") if mode == "home" else None)
            args.camera = args.camera or me.get("camera", "0")
    if mode is None:
        print("\nどこで撮りますか？")
        print("  1: 家（白い紙の上に野菜を置いて、カメラを手に持って撮る）")
        print("  2: 台（本番の台にカメラを固定して撮る）")
        mode = {"1": "home", "2": "board"}.get(ask("番号", me.get("mode_no", "1")), "home")
    name = args.name
    if mode == "home" and not name:
        name = ask("あなたの名前（フォルダの名前になる。ローマ字でも日本語でも）", me.get("name", ""))
        while not name:
            name = ask("名前を入れてください")
    camera = args.camera
    if camera is None:
        print("\nカメラの番号（わからなければ Enter。映らなければ 1・2… と変えてみる。")
        print("  一覧は tools/list_cameras.py で調べられる）")
        camera = ask("カメラの番号", me.get("camera", "0"))
    me.update({"mode_no": "1" if mode == "home" else "2", "camera": camera})
    if name:
        me["name"] = name
    try:
        ME_FILE.write_text(json.dumps(me, ensure_ascii=False), encoding="utf-8")
    except OSError:
        pass
    return mode, photos.safe_name(name) if name else None, camera


# ---------------------------------------------------------------- 本体

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--mode", choices=["home", "board"], help="home: 家 / board: 本番の台")
    ap.add_argument("--name", help="家で撮るときの名前")
    ap.add_argument("--camera", help="カメラの番号か、映像の URL")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--ask", action="store_true", help="前回の設定を使わず、最初から聞く")
    ap.add_argument("--sharp", type=float, default=25.0, help="これよりぼけた写真は保存しない（画面の「くっきり度」を見て決める）")
    args = ap.parse_args()

    settings = photos.load_settings()
    classes = settings["classes"][:9]
    targets = settings["targets"]
    mode, name, camera = setup(args)
    root = photos.photos_dir(settings)
    today = datetime.now().strftime("%Y%m%d")
    cam = source_name(camera)
    group = name if mode == "home" else today
    base = root / mode / group
    print(f"\n保存先: {base}")

    cap = open_or_exit(camera, args.width, args.height)

    # 台：今日このカメラで撮った「何も置いていない台」があれば、それを使う
    bg = None
    if mode == "board":
        bgs = [photos.read_image(p) for p in photos.list_images(base / "_background") if p.name.startswith(f"cam{cam}_")][-10:]
        bgs = [b for b in bgs if b is not None]
        if bgs and len({b.shape for b in bgs}) == 1:
            bg = np.median(np.stack(bgs), axis=0).astype(np.uint8)

    def count(cls):
        if cls in photos.NOTHING_DIRS:
            return len(photos.list_images(base / cls))
        return photos.count_class(root, mode, group, cls)

    counts = {c["id"]: count(c["id"]) for c in classes}
    counts["_nothing"] = count("_nothing")
    counts["_background"] = count("_background")
    target = targets["home" if mode == "home" else "board"]

    def next_unfinished(start=0):
        """目標に届いていない野菜の番号（start から順に探す）。全部届いていれば None"""
        for k in range(len(classes)):
            i = (start + k) % len(classes)
            if counts[classes[i]["id"]] < target:
                return i
        return None

    cls_idx = next_unfinished() or 0
    if counts[classes[cls_idx]["id"]] > 0:
        print(f"続きから：{classes[cls_idx]['name']}（{counts[classes[cls_idx]['id']]} / {target} 枚）")
    shooting = False          # 自動撮影
    nothing = False           # 「何も写っていない」写真を撮っている
    last_save = 0.0
    last_small = None
    notice, notice_until = "", 0.0
    saved_now = 0
    print("1〜9: 撮る物  Space: 自動撮影  N: 何も写っていない写真  B: 台を撮る  Q: 終了")

    while True:
        ok, frame = cap.read()
        if not ok:
            time.sleep(0.01)
            continue
        now = time.time()
        h, w = frame.shape[:2]
        cls = classes[cls_idx]["id"]

        if nothing:
            box, why = None, None
            reason, small, sharp = quality(frame, None, last_small, args.sharp, need_box=False)
        else:
            box, why = find_box(mode, frame, cls, bg)
            reason, small, sharp = quality(frame, box, last_small, args.sharp)
            if box is None and why:
                reason = why

        # 保存
        if (shooting or nothing) and reason is None and now - last_save >= SAVE_INTERVAL:
            folder = "_nothing" if nothing else cls
            stamp = datetime.now().strftime("%Y%m%d-%H%M%S-%f")[:-3]
            head = name if mode == "home" else f"cam{cam}"
            path = base / folder / f"{head}_{stamp}.jpg"
            photos.write_image(path, frame)
            if box is not None:
                photos.write_box(path, box, w, h)
            counts[folder] += 1
            saved_now += 1
            last_save, last_small = now, small
            if nothing and counts["_nothing"] >= targets["nothing"] and saved_now % 10 == 0:
                notice, notice_until = "「何も写っていない」写真は、もう十分です（N で止める）", now + 2
            if shooting and counts[cls] == target:
                # 目標に届いた：止めて、次の野菜を選んでおく（置きかえてから Space）
                shooting = False
                done_name = classes[cls_idx]["name"]
                nxt = next_unfinished(cls_idx + 1)
                if nxt is None:
                    notice = f"{done_name} が {target} 枚になりました。全部の野菜が目標に届きました！ N で「何も写っていない」写真も"
                else:
                    cls_idx = nxt
                    notice = f"{done_name} が {target} 枚になりました。次は {classes[nxt]['name']}：置きかえて Space"
                notice_until = now + 6
                print(notice)

        # ---- 画面 ----
        view = cv2.resize(frame, (VIEW_W, int(h * VIEW_W / w)))
        vh = view.shape[0]
        s = VIEW_W / w
        if box is not None:
            color = (80, 220, 90) if reason is None else (60, 160, 255)
            cv2.rectangle(view, (int(box[0] * s), int(box[1] * s)), (int(box[2] * s), int(box[3] * s)), color, 3)
        if shooting or nothing:
            cv2.rectangle(view, (0, 0), (VIEW_W - 1, vh - 1), (0, 0, 255) if reason is None else (0, 0, 160), 6)
        panel = np.full((vh, PANEL_W, 3), 32, np.uint8)
        canvas = np.hstack([view, panel])
        x = VIEW_W + 18
        lines = []
        where = f"家（{name}）" if mode == "home" else f"台（カメラ {camera}・{today}）"
        lines.append((where, (x, 14), (200, 200, 200), 20))
        if nothing:
            lines.append((f"何も写っていない写真 {counts['_nothing']} / {targets['nothing']}", (x, 46), (80, 255, 255), 22))
        else:
            lines.append((f"撮る物：{classes[cls_idx]['name']}", (x, 46), (120, 255, 140), 26))
        state = "● 自動撮影中（Space で止める）" if shooting else ("● 撮影中（N で止める）" if nothing else "止まっている（Space で撮る）")
        lines.append((state, (x, 84), (80, 80, 255) if (shooting or nothing) else (180, 180, 180), 19))
        lines.append(("OK：保存できる写真" if reason is None else reason, (x, 112),
                      (120, 255, 140) if reason is None else (80, 170, 255), 18))
        lines.append((f"くっきり度 {sharp:.0f}（{args.sharp:.0f} より上なら OK）", (x, 138), (150, 150, 150), 15))
        y = 172
        for i, c in enumerate(classes):
            n = counts[c["id"]]
            done = "✓" if n >= target else " "
            mark = "▶" if (i == cls_idx and not nothing) else " "
            color = (120, 255, 140) if (i == cls_idx and not nothing) else ((150, 150, 150) if n >= target else (230, 230, 230))
            lines.append((f"{mark} {i + 1} {c['name']}", (x, y), color, 20))
            lines.append((f"{n} / {target} {done}", (x + 210, y), color, 20))
            y += 30
        if mode == "board":
            bgtext = f"B 何も置いていない台：{'撮った' if bg is not None else 'まだ（先に撮る）'}"
            lines.append((bgtext, (x, y + 6), (120, 255, 140) if bg is not None else (80, 170, 255), 17))
            y += 30
        lines.append((f"N 何も写っていない：{counts['_nothing']} / {targets['nothing']}", (x, y + 6), (200, 200, 200), 17))
        help_y = vh - 120
        for t in ["1〜9：撮る物を選ぶ", "Space：自動撮影 ON / OFF", "N：何も写っていない写真", "Q：終わる"]:
            lines.append((t, (x, help_y), (150, 150, 150), 16))
            help_y += 26
        if now < notice_until:
            lines.append((notice, (18, vh - 44), (80, 255, 255), 22))
        canvas = draw_lines(canvas, lines)
        cv2.imshow("shoot", canvas)

        key = cv2.waitKey(1) & 0xFF
        if key in (ord("q"), ord("Q"), 27):
            break
        if ord("1") <= key <= ord("9") and key - ord("1") < len(classes):
            cls_idx = key - ord("1")
            nothing = False
        elif key == ord(" "):
            shooting = not shooting
            nothing = False
            if shooting:
                saved_now = 0
        elif key in (ord("n"), ord("N")):
            nothing = not nothing
            shooting = False
            saved_now = 0
        elif key in (ord("b"), ord("B")) and mode == "board":
            shooting = nothing = False
            frames = []
            for _ in range(10):
                ok2, f2 = cap.read()
                if ok2:
                    frames.append(f2)
                    stamp = datetime.now().strftime("%Y%m%d-%H%M%S-%f")[:-3]
                    photos.write_image(base / "_background" / f"cam{cam}_{stamp}.jpg", f2)
                    time.sleep(0.05)
            if frames:
                bg = np.median(np.stack(frames), axis=0).astype(np.uint8)
                counts["_background"] += len(frames)
                notice, notice_until = "何も置いていない台を撮りました", now + 2

    cap.release()
    cv2.destroyAllWindows()
    print("\n撮った枚数:")
    for c in classes:
        print(f"  {c['name']}: {counts[c['id']]} 枚（目標 {target}）")
    print(f"  何も写っていない: {counts['_nothing']} 枚")
    print(f"\n保存先: {base}")
    if root != photos.FALLBACK_DIR:
        print("写真用のリポジトリに commit と push をしてください（やり方は docs/学習用の写真の撮り方.md）")


if __name__ == "__main__":
    main()
