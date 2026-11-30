# 展示用 PC の起動

展示の日は、サーバー・料理の写真のサーバー・カメラ・Unity を、`tools/launcher.py` で 1 回で起動する。Mac でも Windows でも同じものが動く。

## 起動する

```sh
# Mac
.venv/bin/python tools/launcher.py

# Windows（PowerShell）
.venv\Scripts\python tools\launcher.py
```

1. 料理の写真に使う OpenAI の API キーを聞かれるので、キーの持ち主が入れて Enter（画面には出ない。ファイルにも残らない）
2. `tools/launch.toml` の順に起動する。サーバーの 9000 番・写真のサーバーの 9001 番が開くまで待ってから次へ進む
3. 「全部起動した」と出たら準備完了。止めるのは Ctrl+C（起動したものを全部止めてから終わる）

- どれかが落ちたら、自動で起動し直す（2 秒後。何度も落ちるときは 4・8 秒…と延ばし、最長 10 秒。要件定義書 7 章）
- それぞれの出力は `logs/launcher/<名前>.log` に残る（git には入れない）
- 起動するコマンドを確かめるだけなら `--dry-run`。一部だけ起動するなら `--only server dish`

## 何を起動するか（`tools/launch.toml`）

| 名前 | 中身 | 今 |
| --- | --- | --- |
| `server` | サーバー（Go）。`go build .` で作った実行ファイルがあればそれ、無ければ `go run .` | 起動する |
| `dish` | 料理の写真のサーバー（`screen/dish_server.py`） | 起動する |
| `camera-board` | まな板のカメラ（`camera/main.py`） | 止めてある。カメラの番号・置き方が決まったら直す |
| `camera-door` | 電子レンジの扉（`camera/door_watch.py`、試し） | 止めてある。今は 9000 番で仮のサーバーになるので、本物のサーバーと同時に動かせない |
| `unity` | Unity でビルドしたアプリ | 止めてある。ビルドしたら場所を書く |

決まったら、その `[[service]]` の `enabled` を `true` にし、コマンドを直す。Mac 用は `cmd`、Windows 用は `cmd_windows`。

## 展示用 PC で先にしておくこと

- `.venv`（Python 3.11 以上）を作り、`requirements.txt` を入れる
- サーバーの実行ファイルを作っておく（`cd server` → `go build .`）。Go を入れなくて済む
- Mac：ターミナルに Bluetooth・カメラの許可を出しておく（初回に聞かれる）
- 会場のネットにつながるか確かめる（料理の写真だけネットを使う）
