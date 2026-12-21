# カメラ側プログラム（Python）

Web カメラの映像から野菜・包丁・手を認識し、まな板座標に変換して「位置」「切った」「入れた」を JSON で送る。
要件定義書の 5.6〜5.8 と 6.3 に対応する。

## センターとコンロで野菜の ID を共有する（実機調整用）

[設計方針](../docs/2026-12-21_カメラ認識の設計方針.md)の追跡と投票を試す。Unity はこの変更を含む版を使う。従来の起動方法も残してある。

1. 先に別のターミナルで `cd server`、`go run . --no-ble` を実行する。M5 も使うときは `go run .`。仮サーバーと同時には起動しない。
2. プロジェクト直下から下のどちらかを実行する。番号は実機に合わせる。センターとコンロは同じ PC で実行する。
3. センターの C で台、コンロの C で天板の四隅を、どちらも左手前 → 右手前 → 右奥 → 左奥の順で指定する。センターから台全体が見えなければ T で基準を変更する。コンロの設定は `camera/captures/stove_cam<番号>.json`。位置合わせ前は仮の座標になる。
4. Unity で再生し、まな板のナスをコンロへ移す。重複範囲で 2 個に増えず、同じ番号で移るかを確認する。次に同じ種類を 2 個置き、片方を手で隠して試す。

```powershell
# Windows
.\tools\start_cameras.ps1 -SharedIds -Door none -Center 3 -Veg 2
```

```sh
# macOS
bash tools/start_cameras.sh --shared-ids --door none --center 3 --veg 2
```

個別起動は `camera/main.py` と `camera/veg_watch.py` の**両方**に `--shared-ids --server ws://127.0.0.1:9000/camera` を付ける。コンロ側は自動的に `--pan-sync` も有効になる。

- カメラの枠の # はカメラ内 ID。`server/logs/*.jsonl` で `dir=in` の `observations` と `dir=out` の `items`（`zone=table`）を比べる。後者の `trackId` が共通 ID。x, y は台の左手前から右・奥への mm。
- 位置がずれる場合は、まず同じ静止物の座標と `camera/config/table_layout.json` を確認する。2 台の取得時刻 `capturedAt` の差と位置の差を見てから、[server/config.toml](../server/config.toml) の `[tracking]` を変更して Go を再起動する。初期値は仮。照合距離を広げすぎると隣の野菜と混ざり、保持時間を延ばすと残像が長くなる。
- 共通 ID の対象は野菜。コンロはパンの位置と内外判定も送る。包丁・扉・真横カメラの担当は従来どおり。共通 ID モードでは台全体を個体ごとに描画し、従来のまな板の単体表示とメッシュ切断演出は使わない。従来の演出確認時は両方の `--shared-ids` を外す。長い遮蔽や画面外への移動後は別の ID になることがある。

## 動かす

```sh
.venv/bin/python camera/main.py                     # カメラ 0、サーバー無し（イベントはコンソールに出る）
.venv/bin/python camera/main.py --camera 1          # 別のカメラ
.venv/bin/python camera/main.py --server ws://omamagoto.local:9000   # サーバーに送る
.venv/bin/python camera/main.py --source test.mp4   # 録画した動画で試す（毎回同じ条件でテストできる）
```

初回は `c` キーでキャリブレーションする（まな板 → フライパン → 皿 の順に 4 隅をクリック。フライパン・皿は `s` で飛ばせる）。
設定は `camera/config/calib_cam<N>.json` に保存され、次回からそのまま使う。

| キー | 動き |
| --- | --- |
| c | キャリブレーション |
| b | まな板の範囲だけ切り出して推論（野菜が大きく映るので精度が上がる） |
| q | 終了 |

## 1 台のカメラでフライパンと複数の野菜を追う

更新した Go サーバーと Unity の SampleScene を起動し、まな板用の main.py を閉じてから実行する。

```powershell
.venv\Scripts\python.exe camera\veg_watch.py --camera 0 --pan-sync --server ws://127.0.0.1:9000/camera
```

- `--pan-sync` は `models/pan_YYYYMMDD_HHMMSS.onnx` のうちファイル名の日時が最新のものを使う。モデルのクラスは `pan` だけ。モデルがないときや `--pan-model opencv` を指定したときは従来のOpenCVを使う。`--pan-model models/pan_20261220_181415.onnx` で特定のモデルを選べる。`--pan-conf` の既定値は 0.4。
- 野菜は `--model` で別に指定する。ナスと玉ねぎなら `--model models/test_eggplant_onion_320.onnx` を追加する。同じフレームから野菜とフライパンを並行して検出する。YOLOの枠にふちがよく一致するときだけ楕円を補正する。見失ったときは最大0.25秒間だけ前回の位置を送る。Unityでは引き続き既存の表示猶予が適用される。
- 初回は映像全体をコンロの範囲に割り当てる。映像の右が Unity の右、上が奥。明るい台の上で黒いフライパンのふち全体をなるべく真上から映す。
- 映像の番号は個体ごとの ID。IN と線が付いた野菜はフライパンの中にある。既定で種類ごとの個数制限はない。上限を付ける場合は `--per-kind 3` などを指定する。
- 位置を正確に合わせるときは C でコンロの左手前、右手前、右奥、左奥の順にクリックする。設定と基準画像は camera/captures に保存する（`--calib` で別の JSON パスを指定可能）。このモードでは画面の定期保存はしない。R で全画面に戻し、O で回転、M で反転、Q で終了。
- `items` の `zone: "stove"` に、同じフレームの pan と野菜をまとめる。野菜の `trackId` は正の個体番号。`inPan: true` のとき、Unity では野菜の x, y から同じ一覧の pan の x, y を引き、描画中のフライパンにその差を加える。数値はコンロ基準の座標で、ふち付近では 0〜1 を超える場合がある。非対応の送信元は従来どおり位置で対応付ける。
- 同じ種類の野菜が完全に重なると、個数や個体を識別できない場合がある。約 0.32 秒までは見失った野菜の位置を補う。映像から高さやフライパンの傾きは推定しない。

## ファイル

| ファイル | 役割 |
| --- | --- |
| `main.py` | カメラ読み込み、ループ、デバッグ表示 |
| `detect.py` | YOLO（`models/best.onnx`）と手検出（MediaPipe HandLandmarker） |
| `calibration.py` | 4 隅クリック → 射影変換 → まな板座標 (0〜1)、ゾーン判定 |
| `logic.py` | 位置イベント、ピース数の多数決、切断・投入の判定 |
| `sender.py` | WebSocket 送信（自動再接続）。URL 無しならコンソール出力 |
| `serve_watch.py` | 提供の台に皿を置いたか（2026-12-21）。台の中にかくした iPhone のカメラが上を見て、皿でふさがれて暗いのが 2 秒つづいたら `counter` `placed: true`、明るくもどったら `placed: false` を送る。AI は使わない。テストは `test_serve_watch.py` |

## 判定のルール（logic.py）

- 位置は毎フレーム。包丁は刃先と柄尻の 2 点（手に近い端を柄尻とする）。見失ったら `visible: false` を 1 回送る
- ピース数は直近 5 フレームの多数決
- 手が 0.5 秒映っていないときに確定。まな板のピース数が 1→2 のように増えたら `cut`。0→1 は「置いた」なので何も出ない
- フライパン・皿ゾーンでピース数が増えたら `add`

## 送る JSON（要件定義書 6.3）

```json
{ "device": "camera", "ts": 1760000000123, "seq": 1, "event": "position", "item": "knife", "tip": [0.31, 0.12], "grip": [0.55, 0.05], "visible": true }
{ "device": "camera", "ts": 1760000000123, "seq": 2, "event": "position", "item": "carrot", "x": 0.42, "y": 0.50, "rot": 0, "visible": true }
{ "device": "camera", "ts": 1760000002000, "seq": 3, "event": "cut", "item": "carrot", "count": 2 }
{ "device": "camera", "ts": 1760000003000, "seq": 4, "event": "add", "item": "carrot", "zone": "pan", "count": 1 }
{ "device": "camera", "ts": 1760000004000, "seq": 5, "event": "hand", "present": false }
{ "device": "serve-cam", "ts": 1760000030000, "seq": 1, "event": "counter", "placed": true }
```

## まだ無いもの

- 3 台のカメラの統合（今は 1 台）
- 振り下ろしの即時演出イベント（`swing`）
- 「ピース」クラスの学習（今は切った半分も「野菜」として数えている）
