# くまのお客さん（GuestBear）

縦のモニター（お客さんの画面）で料理を待って食べるキャラクター。

| ファイル | 中身 |
| --- | --- |
| `guest_bear_meshy.glb` | 元の模型（Meshy で作成）を軽くしたもの。骨なし（置物）。19 万三角形 |
| `guest_bear_turnaround.png` | 四面図（設定画） |
| `Rigged/guest_bear_rigged.fbx` | **骨入りのくま**（Mixamo の自動リグ。骨 41 本・19 万三角形）。動き「座って待つ（呼吸）」つき。**色は付いていない** |
| `Rigged/anim_sit_waiting.fbx` | 動き：座ってそわそわ待つ（210 コマ） |
| `Rigged/anim_sit_clap.fbx` | 動き：座って拍手（喜ぶ、125 コマ） |
| `Rigged/anim_sit_thumbsup.fbx` | 動き：座ってグッド（115 コマ） |
| `Rigged/anim_sit_disapproval.fbx` | 動き：座って指を振ってだめ出し（118 コマ） |
| `Rigged/anim_sit_talking.fbx` | 動き：座って話す（1322 コマ） |
| `Rigged/anim_sit_drinking.fbx` | 動き：歩いてきて座り、缶を飲む（456 コマ）。**食べる動きの代わり**：座って手を口へ運ぶ所だけを Unity で切り出して使う（歩いて座る所は使わない） |
| `Textures/guest_bear_basecolor.jpg` | 色 |
| `Textures/guest_bear_normal.jpg` | 凹凸（ノーマルマップ） |
| `Textures/guest_bear_metallic_roughness.jpg` | glTF の形（G = ざらつき、B = 金属）。URP の Lit に使うときは、金属を R、なめらかさ（1 − ざらつき）を A に詰め直す |

- 動きの FBX は「骨だけ（体なし）」。どれも同じ骨（Mixamo の 41 本）なので、Unity では `guest_bear_rigged.fbx` と同じ **Humanoid** にして使う
- `guest_bear_rigged.fbx` は UV が元の模型と同じなので、`Textures/` の画像でマテリアルを作れば色が付く
- **腕のめり込みを直した（2026-11-30）**：Mixamo の動きは細い体に合わせてあるので、ふっくらしたくまだと腕が体にめり込んだ。7 つとも、Mixamo の「Character Arm-Space（腕と体の間）」を 94 にして取り直した（ほかの設定はそのまま）
- 作り方（2026-11-30）：軽くした glb を Blender で FBX にし（テクスチャなし。Mixamo は 10 MB まで）、Mixamo の自動リグで骨を入れ、動きを FBX Binary・30 fps・キーフレームを減らさずにダウンロードした
- 座る動きは椅子なしで作られている（宙に座る）。Unity で椅子の高さに合わせる
- Mixamo に「食べる」はない（2026-11-30 に検索して確認）。近いのは `anim_sit_drinking.fbx` の、座って口へ運ぶ所。フォークを持たせて手の位置を IK で直すと、食べる動きにできる。表情は Mixamo にないので Unity で作る
