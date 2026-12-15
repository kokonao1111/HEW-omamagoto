#!/bin/bash
# 最初に 1 回だけ：Python の箱（.venv）を作って、撮影・学習に要るものを入れる（Mac）
cd "$(dirname "$0")/.." || exit 1
if [ ! -x .venv/bin/python ]; then
  PY=$(command -v python3.12 || command -v /opt/homebrew/bin/python3.12 || command -v python3.11 || command -v python3)
  if [ -z "$PY" ]; then
    echo "Python が見つかりません。https://www.python.org から Python 3.12 を入れてから、もう一度ダブルクリックしてください"
    read -r -n1 -p "何かキーを押すと閉じます"; exit 1
  fi
  echo "Python の箱を作ります（$PY）"
  "$PY" -m venv .venv || { read -r -n1 -p "失敗しました。何かキーを押すと閉じます"; exit 1; }
fi
.venv/bin/python -m pip install --upgrade pip
.venv/bin/python -m pip install -r requirements.txt
echo
echo "準備ができました。次は「撮影する.command」をダブルクリックしてください"
read -r -n1 -p "何かキーを押すと閉じます"
