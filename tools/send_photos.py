#!/usr/bin/env python3
"""撮った写真を、写真用のリポジトリに入れて送る（git add → commit → pull → push）。2026-12-11

写真用のリポジトリ（train/photos.json の photos_dir）だけをさわる。このリポジトリ（プログラムのほう）はさわらない。
ダブルクリックでも動く：tools/写真を送る.command（Mac）・tools/写真を送る.bat（Windows）
"""
import json
import subprocess
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "train"))
import photos  # noqa: E402

ME_FILE = Path.home() / ".burikukku_shoot.json"


def git(root, *args):
    r = subprocess.run(["git", "-c", "core.quotepath=false", "-C", str(root), *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r.returncode, (r.stdout + r.stderr).strip()


def main():
    settings = photos.load_settings()
    root = (ROOT / settings["photos_dir"]).resolve()
    if not (root / ".git").exists():
        print(f"写真用のリポジトリがありません: {root}")
        print("このリポジトリ（HEW-omamagoto）のとなりに、写真用のリポジトリを clone してください")
        print("（やり方は docs/学習用の写真の撮り方.md の「はじめに 1 回だけ」）")
        return
    code, out = git(root, "status", "--porcelain", "-uall")
    changed = [line[3:].strip().strip('"') for line in out.splitlines() if line.strip()]
    if code != 0:
        print(out)
        return
    if changed:
        # どこに何枚あるか（例：home/なおひろ/carrot）
        folders = Counter(str(Path(p).parent) for p in changed if Path(p).suffix.lower() in photos.IMAGE_EXTS)
        total = sum(folders.values())
        print(f"送る写真：{total} 枚")
        for folder, n in sorted(folders.items()):
            print(f"  {folder}: {n} 枚")
        name = ""
        try:
            name = json.loads(ME_FILE.read_text(encoding="utf-8")).get("name", "")
        except (OSError, ValueError):
            pass
        msg = f"{name or '写真'}：{total} 枚を追加（" + "、".join(f"{f} {n}" for f, n in sorted(folders.items())[:6]) + "）"
        for args in (("add", "-A"), ("commit", "-q", "-m", msg)):
            code, out = git(root, *args)
            if code != 0:
                print(out)
                print("\n送れませんでした（上のメッセージを見てください）")
                return

    has_upstream = git(root, "rev-parse", "--abbrev-ref", "@{u}")[0] == 0
    if has_upstream:
        code, out = git(root, "rev-list", "--count", "@{u}..HEAD")
        if code == 0 and out.strip() == "0":
            print("送る写真はありません（新しく撮った写真がない）")
            return
        print("\nほかの人の写真を受け取ってから送ります…")
        code, out = git(root, "pull", "--rebase", "-q")
        if code != 0:
            print(out)
            print("\n受け取りでつまずきました。チームの git に詳しい人に見てもらってください（写真は手元に残っています）")
            return
        code, out = git(root, "push", "-q")
    elif git(root, "rev-parse", "HEAD")[0] != 0:
        print("送る写真はありません（新しく撮った写真がない）")
        return
    else:
        # 空のリポジトリに初めて送るとき
        code, out = git(root, "push", "-q", "-u", "origin", "HEAD")
    if code != 0:
        print(out)
        print("\n送れませんでした。GitHub にログインしているか、写真用のリポジトリに招待されているか確かめてください")
        print("（写真は手元に commit されているので、あとでもう一度ダブルクリックすれば送れます）")
        return
    msg = git(root, "log", "-1", "--format=%s")[1]
    print(f"\n送りました：{msg}")


if __name__ == "__main__":
    main()
