#!/bin/bash
# みんなの写真でキッチンのモデルを学習する（Mac）。train/kitchen_train.py
cd "$(dirname "$0")/.." || exit 1
[ -x .venv/bin/python ] || { echo "先に「はじめての準備.command」をダブルクリックしてください"; read -r -n1; exit 1; }
.venv/bin/python train/kitchen_train.py
read -r -n1 -p "何かキーを押すと閉じます"
