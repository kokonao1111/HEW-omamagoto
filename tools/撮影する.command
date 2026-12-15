#!/bin/bash
# 学習用の写真を Web カメラで撮る（Mac）。tools/shoot.py
cd "$(dirname "$0")/.." || exit 1
[ -x .venv/bin/python ] || { echo "先に「はじめての準備.command」をダブルクリックしてください"; read -r -n1; exit 1; }
.venv/bin/python tools/shoot.py
read -r -n1 -p "何かキーを押すと閉じます"
