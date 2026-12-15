#!/bin/bash
# 撮った写真を、写真用のリポジトリに入れて送る（commit と push）（Mac）。tools/send_photos.py
cd "$(dirname "$0")/.." || exit 1
[ -x .venv/bin/python ] || { echo "先に「はじめての準備.command」をダブルクリックしてください"; read -r -n1; exit 1; }
.venv/bin/python tools/send_photos.py
read -r -n1 -p "何かキーを押すと閉じます"
