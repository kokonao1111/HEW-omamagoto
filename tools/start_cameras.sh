#!/usr/bin/env bash
# カメラの試しの道具を、決まった順番で起動する（Mac・Linux 用。Windows は tools/start_cameras.ps1）。2026-12-01
#
#   ./tools/start_cameras.sh --shared-ids                    # 先に server/ で go run . を起動
#   ./tools/start_cameras.sh                                 # 扉 1・センター 3・コンロ 2（書かなければこの番号）
#   ./tools/start_cameras.sh --door none --center 0 --veg 1   # 扉を見ないとき
#   ./tools/start_cameras.sh --center 1                       # センターがないとき、扉のカメラ 1 をセンターの位置に置いて使う
#   ./tools/start_cameras.sh --door none --center 0 --veg 1 --side 2   # 真横のカメラ（iPhone の連係カメラなど）も使う
#
# カメラは番号でも、映像の URL（スマホのカメラアプリなど）でもよい。none なら、その道具は動かさない。
# Mac では iPhone の「連係カメラ」も番号のカメラとして見える。番号とカメラの対応は tools/list_cameras.py で調べる。
# 起動するもの（上から順に）：
#   1. 電子レンジの扉   camera/door_watch.py --tape（Unity への仮のサーバー 9000 番も兼ねる）
#      扉を動かさないとき（none、またはセンター・コンロと同じカメラ）は、camera/relay_server.py がサーバーになる
#   2. センター（まな板）camera/main.py
#   3. コンロの野菜     camera/veg_watch.py
# そのあと Unity で再生すると、自動でつながる。止めるときは、それぞれのカメラの窓で q。出力は logs/launcher/ に残る。
# はじめて Mac で使うときは、ターミナル（や Python）に「カメラ」の使用を許可する（システム設定 → プライバシーとセキュリティ → カメラ）。

set -u
DOOR=1
CENTER=3
VEG=2
SIDE=none
SHARED=""
while [ $# -gt 0 ]; do
  case "$1" in
    --door) DOOR="$2"; shift 2 ;;
    --center) CENTER="$2"; shift 2 ;;
    --veg) VEG="$2"; shift 2 ;;
    --shared-ids) SHARED=--shared-ids; shift ;;
    --side) SIDE="$2"; shift 2 ;;
    -h|--help) sed -n '2,17p' "$0"; exit 0 ;;
    *) echo "わからない指定：$1（--door・--center・--veg・--side）"; exit 1 ;;
  esac
done

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
PYTHON="$ROOT/.venv/bin/python"
[ -x "$PYTHON" ] || PYTHON="$(command -v python3)"
LOGS="$ROOT/logs/launcher"
mkdir -p "$LOGS"
export PYTHONIOENCODING=utf-8
export YOLO_AUTOINSTALL=false   # ultralytics が勝手に onnxruntime を入れ直さないように

# 起動して wait 秒待ち、止まっていたら 3 回までやり直す
start_tool() {
  local name="$1" wait="$2"; shift 2
  for try in 1 2 3; do
    "$PYTHON" -u "$@" > "$LOGS/$name.out.log" 2> "$LOGS/$name.err.log" &
    local pid=$!
    sleep "$wait"
    if kill -0 "$pid" 2>/dev/null; then
      echo "起動した: $name"
      return 0
    fi
    echo "$name がすぐに止まった（カメラが開けなかった など）。$try 回目。少し待ってやり直す"
    sleep 3
  done
  echo "$name を起動できなかった。logs/launcher/$name.err.log を見る"
  return 1
}

# 1. 扉（サーバーを兼ねる）か、サーバーだけ。9000 番が開くまで待つ
if [ -n "$SHARED" ]; then
  if ! (echo > /dev/tcp/127.0.0.1/9000) 2>/dev/null; then
    echo "共通 ID には Go サーバーが必要です。server/ で go run . を起動してください。"
    exit 1
  fi
  started=0  # Go が既に待ち受けている
  if [ "$DOOR" != "none" ] && [ "$DOOR" != "$CENTER" ] && [ "$DOOR" != "$VEG" ]; then
    start_tool door 5 camera/door_watch.py --camera "$DOOR" --tape --server ws://localhost:9000/camera
  fi
elif [ "$DOOR" = "none" ] || [ "$DOOR" = "$CENTER" ] || [ "$DOOR" = "$VEG" ]; then
  start_tool relay 3 camera/relay_server.py && started=1 || started=0
else
  start_tool door 5 camera/door_watch.py --camera "$DOOR" --tape && started=1 || started=0
fi
if [ "$started" = 1 ]; then
  for _ in $(seq 1 40); do
    if (echo > /dev/tcp/127.0.0.1/9000) 2>/dev/null; then break; fi
    sleep 1
  done
fi
# 2. センター（学習モデルの読み込みに時間がかかる）
if [ "$CENTER" != "none" ]; then
  if [ "$SIDE" != "none" ]; then
    start_tool center 20 camera/main.py $SHARED --camera "$CENTER" --server ws://localhost:9000/camera --snapshot camera/captures --no-swing  # 振り下ろしは真横だけ
  else
    start_tool center 20 camera/main.py $SHARED --camera "$CENTER" --server ws://localhost:9000/camera --snapshot camera/captures
  fi
fi
# 3. コンロの野菜
if [ "$VEG" != "none" ]; then
  start_tool veg 15 camera/veg_watch.py $SHARED --camera "$VEG"
fi
# 4. 真横（振り下ろし）
if [ "$SIDE" != "none" ]; then
  start_tool side 15 camera/side_watch.py --camera "$SIDE" --server ws://localhost:9000/camera --snapshot camera/captures
fi
echo "全部起動した。Unity で再生すると、つながる"
