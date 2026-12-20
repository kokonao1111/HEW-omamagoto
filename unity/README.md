# unity/（本番の画面）

「リアルおままごと調理システム」の画面を作る Unity のプロジェクト。
横のモニターにキッチン、縦のモニターにお客さんを出す。サーバー（`server/`）から WebSocket でイベントを受け取り、演出を出すだけ（判断はしない）。

くわしい経緯と、これからやることは `docs/Unity_引き継ぎ.md` と `docs/作業記録_Unity.md`。

## 必要なもの

- **Unity 6000.3.28f1**（Unity 6.3 LTS）。チーム全員で同じバージョンにする
  - Unity Hub →「インストール」→「エディターをインストール」→「正式リリース」→ Unity 6.3 LTS
  - モジュールは Windows Build Support (IL2CPP)
- Git と Git LFS（PC ごとに 1 回 `git lfs install`）

## 開き方

1. リポジトリを `git pull` する
2. Unity Hub →「プロジェクト」→「追加」→「ディスクから追加」→ このリポジトリの `unity` フォルダーを選ぶ
3. 開く（初回は `Library/` を作るので数分かかる）

## 設定

- 描画は **URP**（`Assets/Settings/` に PC 用と Mobile 用の設定がある）
- 大きいファイル（画像・3D モデル・音・動画・フォント）は Git LFS に入る（`unity/.gitattributes`）
- `.meta` ファイルは必ず git に入れる
- `Library/` `Temp/` `Logs/` `UserSettings/` などは git に入れない（`unity/.gitignore`）

## 3D モデル（GLB）の置き場所

外から持ってきた 3D モデルは **`Assets/Art/Models/`** に `.glb` で置く。置き方・大きさや向きの決まり・足すときの手順は `Assets/Art/Models/README.md` に書いてある（人もほかの PC の AI も、GLB を足す前に読む）。

- 読み込みは glTFast（下の「入っている道具」）。`.glb` を置けば、Unity が自動でメッシュとマテリアルにする
- `.glb` は Git LFS に入る。使ってよいのは CC0 かチームの自作だけで、足したら `Assets/CREDITS.md` に出どころを書く

## 入っている道具

| パッケージ | 何のため |
| --- | --- |
| Newtonsoft Json（`com.unity.nuget.newtonsoft-json`） | サーバーの JSON を読む。「届かなかった項目」と「0」を見分けられる |
| glTFast（`com.unity.cloud.gltfast` 6.21.0） | GLB（glTF 2.0）の 3D モデルを読み込む。Unity 公式。`Assets/Art/Models/` に置いた `.glb` が、そのままメッシュとマテリアルになる |
| Animation Rigging（`com.unity.animation.rigging` 1.4.1） | くまのお客さんが食べるとき、右手を皿 → 口に合わせる（Two Bone IK）。2026-11-30 に入れた |
| MCP for Unity（`com.coplaydev.unity-mcp` v10.3.0） | Claude Code が Unity のエディターを操作するため。エディターの中だけで動き、ビルドした実行ファイルには入らない。使わない人は気にしなくてよい |

## 動かし方

`Assets/Scenes/SampleScene` を開いて再生する。シーンの `ServerEvents` が、サーバーとのやり取りをまとめて受け持つ。

### サーバーにつなぐ

- `ServerEvents` の **Server Connection** の `Server Url`（はじめは `ws://localhost:9000/screen`）につなぐ
- サーバーが別の PC で動いているときは、その PC の IP にする（例：`ws://192.168.x.x:9000/screen`）
- つながると `{"device":"screen","event":"hello"}` を送る。切れたら自動でつなぎ直す（1 秒〜最大 10 秒おき）
- 画面の左上に、つながりの状態が出る（サーバー接続中 / サーバーを待っています / 再接続中… / デモ再生中）

### フライパンの傾きを同期する

1. `server/config.toml` の `[roles]` で M5StickS3 の MAC アドレスを `"pan"` にする。1 台目は設定済み。PC の Bluetooth を有効にして、`server` フォルダーで `go run .` を実行する。
2. M5StickS3 の画面を上、USB 端子を手前に向ける。フライパンを水平にして B で `TILT` を開き、約 0.5 秒静止する。A で現在の姿勢を 0 度にできる。
3. `SampleScene` を再生し、奥側・右側を順に下げる。画面でも同じ側が下がる。位置はコンロのカメラ、傾きは M5StickS3 が担当する。カメラなしでも五徳の上で傾けられる。マウスで持つ間はマウス操作を優先する。
4. Game ビュー左上で本体の角度（M5）、前後（F/B）、左右（L/R）と、画面内のフライパンの実際の角度（Unity）を見比べる。F1 で表示を切り替える。`M5 受信待ち` が出ている間は傾きデータが届いていない。

傾きはマウスと同じく最大 75 度。パンの底や柄が台にめりこまない分だけ持ち上げる。実機の高さは使わない。傾きが 1 度以内の変化で 10 秒安定すると本体がその姿勢をゼロにする。送信が 0.6 秒途切れたときは Unity 側で水平に戻す。別の BLE モニターが本体を使用中なら、終了してから試す。

### サーバーなしで試す（キーとデモ）

サーバーにつながっていないと、3 秒後にデモ（three.js 版とほぼ同じ台本。包丁で切るのは 1 回だけ）が自動で流れる。キーを押すとデモは止まる。

| キー | イベント |
| --- | --- |
| K | 包丁を振り下ろす（swing） |
| C | 切る（cut。ピースが 1 個増える） |
| A | まな板のピースをフライパンに入れる（add） |
| S / P | 塩 / こしょうを振る（season。0.5 g ずつ） |
| 0〜3 | 火の強さ（fire） |
| Enter | 提供（serve。テスト用に 80 点） |
| F5 / F6 / F7 | 提供して、お客さんの感想を試す（F5 = 92 点 good で喜ぶ・F6 = 60 点 bland で普通・F7 = 35 点 too_salty でしかめる） |
| M | 電子レンジの扉を開ける / 閉める（door） |
| V | 野菜のテストを始める / 終わる（カメラなしで試す用）。テスト中は、**マウスの左ドラッグで野菜を動かす**・右クリックで消す・N で次の種類をふやす（8 種類）。カメラと同じ items を送る |
| B | まな板の上の野菜を、次の種類にかえる（C で切ると二つに割れる・A でフライパンへ） |
| R | リセット（サーバーにつながっていれば、サーバーに頼む） |
| D | デモを始める / 止める |
| F1 | 左上の「届いたイベント」の表示を出す / 消す |

届いたイベントを Console にも出したいときは、`ServerEvents` の **Event Router** の `Log To Console` をオンにする（今はオン。包丁の位置が多くて見にくければオフにする）。

### 演出を足すとき

演出のスクリプトは `EventRouter` の `OnCut` などに登録して待つ。サーバーからでも、キーやデモからでも同じように届く。

```csharp
router.OnCut += e => Debug.Log($"ピースが {e.Count} 個になった");
```

## キッチンの画面

- メニュー「**Omamagoto → キッチンを作り直す**」で、シーンの `Kitchen` を作り直す（中は全部消えて作り直される）。作り直したらシーンを保存する
- 配置は現実のキッチン台と同じ（`Assets/Scripts/Kitchen/KitchenLayout.cs`）。2026-11-24 に、作っている**実物の台（横 900 × 奥行き 340 mm。左に電子レンジ、右にコンロ 1 口、真ん中にまな板）**に合わせた。`tools/kitchen_plan.py` の `P`（横 1050 × 奥行き 550）とはちがう数字になっている
- 今は、にんじんをかくしている（`KitchenSceneBuilder.HideCarrot`。false にして作り直すと出る）。まな板は真ん中の、塩・こしょうの手前にある
- 座標：Unity の 1 = 1 m。台の左手前・天板の上面が原点。x は右、y は上、z は奥
- 雰囲気は「**明るい家のキッチン**」：白い人工大理石の天板、昔ながらの 10 cm 角の白いタイル（ambientCG の写真素材）、白い引き出し、ステンレス、つまみ式のガステーブル、窓からの昼の光。天板と壁は、遊ぶ範囲より左右に長くのばしてある
- 本物らしさは「形（角の丸み `RoundedBoxMesh`、曲がった棒 `SweepMesh`、ろくろの形 `LatheMesh`）・素材（つや・凹凸・クリアコート・ガラス）・光（HDRI・映り込み・物のすき間の影 SSAO・やわらかい影）」で出している
- ガスコンロ：台に置く、昔ながらの箱型のガステーブル（つまみ式・真ん中に魚焼きグリル）。受け皿・バーナー（炎口 32 個）・点火プラグ・鋳物の五徳。フライパンは五徳の上（底の高さ 124 mm。本物の形を優先したので、現実のおもちゃの 40 mm より高い。左右・奥行きは同じ）
- 電子レンジ：スモークガラスの扉（窓は穴のあいた金属の板）、曲がった棒の取っ手、時計の表示、ボタン、ギザギザのダイヤル、通気の穴、ゴムの足
- `door`（2026-11-17 に試しで足した。要件定義書 6.4 にはまだない）：電子レンジの扉が、左の蝶番を軸に手前へ開く。`angle`（度）が届けばその角度まで（半開きなら半開き）、`open` だけなら true で 100 度・false で閉まる。開くと暗い庫内が見える（`MicrowaveDoorView`）。カメラで扉の角度を見て送る試しの道具は `camera/door_watch.py`
- カメラ・光・空（HDRI）・影・SSAO・MSAA・色の仕上げも、作り直すときに決まる（`Assets/Scripts/Editor/KitchenLightingSetup.cs`）
- 包丁とにんじんは、再生したときにスクリプトで形を作る（`KnifeView`・`CarrotView`）。にんじんは最初の `cut` で一気に輪切り（18 枚＋葉の付いた端）になって、倒れて散らばる
- `add`：まな板のピースがフライパンへ飛ぶ（`zone` が `plate` なら皿へ）。サーバーの数（例：4 個）と画面のピースの数（19 個）はちがうので、「まな板の上の何割が入ったか」で飛ばす数を決める
- `fire`：右のバーナーに青い炎（強さ 0〜3）、右のつまみがその強さの所まで回る（「消」は 3 時の向き。右回りに 15 度で弱、90 度で中、180 度で強）。フライパンがゆっくり温まり、中のピースが焼けて色が変わる（焼け具合 1 で焼けた、2.2 でこげた。`CookablePiece`）。湯気が上がり、ピースがときどき跳ねる
- `season`：塩・こしょうの入れ物がフライパンの上へ飛んで、さかさまにして振る。粒が落ちて、物に当たって止まる。続けて届くと長く振る
- `serve`：フライパンのピースが皿に移る
- 光る物（時計の表示・電子レンジの庫内）は URP の Unlit で作る。Lit の Emission は、読み込み直すとスイッチ（`_EMISSION`）が切れてしまう
- 映り込み（`KitchenReflectionProbe`）は `Kitchen` の外に置いて、作り直しても使い回す。作り直すたびに消すと、描画がエラーになって画面が真っ白になる
- 作り直した直後は、再生していないシーンの画面が白っぽくかすむことがある。シーンを開き直すと直る（再生中は出ない）
- **野菜は、チームで作った 3D モデルに入れかえる予定**。今のにんじんは仮
- 映り込み（Reflection Probe）は再生したときに 1 回写すので、再生していないときのシーンでは、ステンレスやガラスの映り込みが少し少ない
- 素材（テクスチャ・HDRI）は CC0 か自作だけ。出どころは `Assets/CREDITS.md`。自作の画像の一部は `unity/tools/make_textures.py` で作る

## お客さんの画面（縦のモニター）

- まず「**Omamagoto → くまを準備する**」（くまの FBX を Humanoid にする・動きを切り出す・マテリアルと動きの切りかえ表を作る。`Assets/Art/Characters/GuestBear/Unity/` にできる）。そのあと「**Omamagoto → お客さんの画面を作り直す**」で、シーンの `Customer` を作り直してシーンを保存する
- くまのお店は、キッチンと同じシーンの、うしろの方（z = −20 m）にある。`CustomerCamera` が 2 台目のモニター（Display 2）に映す。エディターでは、Game ビューの左上で **Display 2** を選び、大きさを **1080 × 1920（縦長）** にすると見られる
- お店は、Poly Haven（CC0）の家具・かざり（`Assets/Art/Models/Cafe/`）と写真の素材（寄せ木の床・しっくいのかべ・板の腰壁・麻のマット）で作る。足すときは `tools/fetch_polyhaven.py`
- くまは椅子（座面 38 cm）に座り、テーブル（高さ 85 cm）の上に皿がのる。くまの動きは椅子なしで作られている（宙に座る）ので、くまを座面の高さに合わせて置いた
- 流れ（`GuestBearView`）：待つ（座って待つ・ときどきそわそわ）→ `serve` で蓋をした料理がすべってくる → そわそわ待つ（料理の写真ができるまで。今は 3 秒の仮）→ 蓋が開く → 3 回、手を皿へのばして口へ運ぶ（IK）・料理が減る・もぐもぐ → 感想 → 待つ。`reset` で料理を下げる
- 感想（`GuestReaction`）：`comment` で決める。good → 喜ぶ（85 点以上は拍手、ほかはグッド。ハートときらきら）、too_salty・burnt・undercooked など → しかめる（だめ出し。汗のしずく）、bland など → 普通（話す）。知らない comment は点数で決める。ふきだしに、ひとことと点数
- 動きの直し（11-30）：手を下ろすのは「口へ運ぶ」を逆に流す。椅子なしの動きでおしりが浮かないように、Animator の 2 番目の層「Posture」で体・頭・足を座った姿勢へ引きもどす（動きごとに重さを変える）。フォークは皿の右に置いておき、食べるときだけ持つ。拍手は両手の IK で手を合わせる。食べるときはフォークの歯の先を料理・口に合わせる
- 表情は Mixamo にない（くまの形に、口や目を動かすしくみもない）ので、**ふきだし（`SpeechBubble`）とエフェクト（`ReactionEffects`）**で出す（2026-11-30 にユーザーと決めた）
- 料理は今は仮の山（だいだい色）。料理の写真ができたら、写真にかえる

## スクリプトの場所

| ファイル | 役目 |
| --- | --- |
| `Assets/Scripts/Events/ScreenEvent.cs` | 1 件のイベントの形（要件定義書 6.4） |
| `Assets/Scripts/Events/EventRouter.cs` | 種類ごとに振り分ける。同じ `seq` 以下は捨てる |
| `Assets/Scripts/Network/ServerConnection.cs` | WebSocket でサーバーにつなぐ・つなぎ直す・リセットを頼む |
| `Assets/Scripts/Testing/LocalEventSender.cs` | サーバーと同じ形のイベントを作る（キーとデモで使う） |
| `Assets/Scripts/Testing/KeyboardEventSender.cs` | キーでイベントを出す |
| `Assets/Scripts/Testing/DemoPlayer.cs` | サーバーがないときのデモ |
| `Assets/Scripts/Testing/StatusOverlay.cs` | 左上の表示 |
| `Assets/Scripts/Testing/VegetableTestSender.cs` | V キーの野菜のテスト（マウスでコンロの野菜を動かし、items を送る） |
| `Assets/Scripts/Kitchen/KitchenLayout.cs` | 現実のキッチン台の寸法と、まな板の座標 → Unity の位置 |
| `Assets/Scripts/Kitchen/KnifeView.cs` | 包丁（位置・振り下ろし・消える） |
| `Assets/Scripts/Kitchen/CarrotView.cs` | にんじん（位置・切る・フライパンや皿へ入れる・戻す） |
| `Assets/Scripts/Kitchen/PanView.cs` | フライパンと皿（ピースを受け取る・焼く・湯気・跳ねる・皿へ移す） |
| `Assets/Scripts/Kitchen/GasBurnerView.cs` | ガスコンロの右のバーナー（炎・炎の光・つまみを回す） |
| `Assets/Scripts/Kitchen/MicrowaveDoorView.cs` | 電子レンジの扉（door の角度まで開く・閉まる） |
| `Assets/Scripts/Customer/GuestBearView.cs` | くまのお客さんの流れ（待つ → 料理が届く → 蓋が開く → 食べる（右手の IK）→ 感想）。serve・reset で動く |
| `Assets/Scripts/Customer/GuestReaction.cs` | serve の comment と点数から、気持ち（喜ぶ・普通・しかめる）・ひとこと・動きを決める。動きの名前（`GuestMotions`）もここ |
| `Assets/Scripts/Customer/SpeechBubble.cs` | くまの頭の横のふきだし（Windows の日本語フォントで文字を出す。画面の外に出ないように寄せる） |
| `Assets/Scripts/Customer/ReactionEffects.cs` | ハート・汗のしずく・きらきらの粒 |
| `Assets/Scripts/Customer/SecondDisplay.cs` | 2 台目のモニター（縦）を使えるようにする |
| `Assets/Scripts/Editor/GuestBearSetup.cs` | メニュー「くまを準備する」。くまと動きを Humanoid に、動きの切り出し、マテリアル、動きの切りかえ表 |
| `Assets/Scripts/Editor/CustomerSceneBuilder.cs` | メニュー「お客さんの画面を作り直す」。お店・椅子・テーブル・皿と蓋・くま（IK・フォーク）・光・カメラ・ふきだし |
| `Assets/Scripts/Kitchen/BoardVegetableView.cs` | まな板の上の野菜（本番のモデル）。cut で二つに割れて切り口を上にして開く。add で半分がフライパン・皿へ飛ぶ。position の item でほかの野菜にかわる |
| `Assets/Scripts/Kitchen/StoveItemsView.cs` | カメラで見た野菜（items）を、コンロのあたりに出す。本番の野菜のモデル（`Art/Models/Food` の丸ごと版 8 種類。長い野菜は寝かせる）を使う。モデルがない物は仮の形。フライパンに入ると底まで落ちる。フライパンのふちにかかる所に置くと、中に寄せるか外に出す（めりこまない） |
| `Assets/Scripts/Kitchen/ShakerView.cs` | 塩・こしょうの入れ物（飛んでいって振る・粒） |
| `Assets/Scripts/Kitchen/CookablePiece.cs` | 焼ける食材のピース（焼け具合で色とつやが変わる。どの野菜にも付けられる） |
| `Assets/Scripts/Kitchen/Flight.cs` | 物を山なりに飛ばして置く |
| `Assets/Scripts/Kitchen/KitchenParticles.cs` | 湯気と、塩・こしょうの粒（パーティクル）の設定 |
| `Assets/Scripts/Kitchen/GasBurnerShape.cs` | バーナーの寸法（炎口の位置。形と炎の両方で使う） |
| `Assets/Scripts/Kitchen/Shapes/` | 形を作る道具（角の丸い箱・ろくろの形・板の形・曲がった棒・にんじん） |
| `Assets/Scripts/Editor/KitchenSceneBuilder.cs` | メニューの「キッチンを作り直す」（下の道具を順に呼び、動く物にスクリプトを付ける） |
| `Assets/Scripts/Editor/KitchenRoomBuilder.cs` | 天板・引き出し・壁 |
| `Assets/Scripts/Editor/KitchenStoveBuilder.cs` | ガスコンロ（つまみ式のガステーブル） |
| `Assets/Scripts/Editor/KitchenMicrowaveBuilder.cs` | 電子レンジ |
| `Assets/Scripts/Editor/KitchenToolBuilder.cs` | まな板・皿・フライパン・塩とこしょうの入れ物 |
| `Assets/Scripts/Editor/KitchenLightingSetup.cs` | カメラ・光・空・映り込み・SSAO・描画の設定・色の仕上げ |
| `Assets/Scripts/Editor/KitchenMaterials.cs` | キッチンのマテリアル（色・つや・テクスチャ）。色を変えたいときはここ |
| `Assets/Scripts/Editor/KitchenBuildTools.cs` | 並べるときの小さな道具（mm で書いて m に直す、曲がった棒、同じ形をまとめる、メッシュの保存 など） |
| `tools/rough_to_mask.py` | 写真の素材のざらつきの画像から、Unity の mask の画像を作る（`uv run --with pillow --with numpy python tools/rough_to_mask.py 入力 出力`） |
| `tools/make_textures.py` | 炎・湯気・粒・網目・時計の表示・鋳物の画像を作る（`uv run --with pillow --with numpy python tools/make_textures.py`） |

## テスト

Unity のメニュー「Window → General → Test Runner」で流せる。

- **EditMode**（30 個）：JSON の読み方、振り分け、`seq` の重複、作るイベントの形、形（面の向き・にんじんの大きさ）、キッチンの寸法の計算、焼けたときの色
- **PlayMode**（48 個。ほかに Input System の 2 個はパッケージ側で飛ばされる）：電子レンジの扉、キー（Input System でキーを押したことにする）、デモ（20 倍速）、サーバーとの接続（テストの中ににせサーバーを立てる。`Assets/Tests/PlayMode/FakeScreenServer.cs`）、包丁、にんじん（切る・倒れる・戻す）、焼く流れ（入れる・半分入れる・皿へ・焼けて色が変わる・湯気・提供・リセット）、炎・つまみ、塩・こしょう

スクリプトを変えたら、両方流して全部成功するか確かめる。

MCP for Unity からテストを流すと、Project Settings の Enter Play Mode Options が変わることがある。流したあとは `git diff unity/ProjectSettings` で確かめ、変わっていたら戻す。
