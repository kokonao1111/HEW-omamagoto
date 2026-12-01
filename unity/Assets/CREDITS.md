# 素材の出どころ

使ってよいライセンス（CC0 など）の素材だけを使う。足したら、ここに 1 行書く。

| ファイル | 素材の名前 | 作った人 | 出どころ | ライセンス |
| --- | --- | --- | --- | --- |
| `Art/HDRI/lebombo_2k.hdr` | Lebombo | Greg Zaal | https://polyhaven.com/a/lebombo | CC0 |
| `Art/Textures/oak_veneer_01/` | Oak Veneer 01 | Jenelle van Heerden | https://polyhaven.com/a/oak_veneer_01 | CC0 |
| `Art/Textures/tiles133b/` | Tiles 133 B | ambientCG | https://ambientcg.com/a/Tiles133B | CC0 |
| `Art/Textures/generated/` | 白い人工大理石・白いタイル・ステンレスのヘアライン・ガスの炎・湯気・塩こしょうの粒・電子レンジの網目と時計の表示・鋳物のざらざら | このチーム（Python で作った） | — | チームの自作 |
| `ThirdParty/EzySlice/` | EzySlice（メッシュ切断のライブラリ。ソースと LICENSE だけ。改造なし。コミット `073efdcaf595a25f1086bdc5b7a23335a80a6755`） | David Arayan | https://github.com/DavidArayan/ezy-slice | MIT |
| `ThirdParty/LibTessDotNet/` | LibTessDotNet（多角形を三角形に分けるライブラリ。ソースと LICENSE.txt だけ。改造なし。コミット `bdc0b0f94904dd94c3edfb2c25aa358695276e09`） | Remi Gillig（元は SGI の GLU テッセレーター） | https://github.com/speps/LibTessDotNet | SGI Free Software License B 2.0 |
| `Art/Models/Cafe/round_wooden_table_01.glb` | Round Wooden Table 01（くまのテーブル） | Ulan Cabanilla | https://polyhaven.com/a/round_wooden_table_01 | CC0 |
| `Art/Models/Cafe/dining_chair_02.glb` | Dining Chair 02（くまの椅子） | James Ray Cock | https://polyhaven.com/a/dining_chair_02 | CC0 |
| `Art/Models/Cafe/potted_plant_01.glb` | Potted Plant 01 | Rico Cilliers | https://polyhaven.com/a/potted_plant_01 | CC0 |
| `Art/Models/Cafe/potted_plant_04.glb` | Potted Plant 04 | James Ray Cock | https://polyhaven.com/a/potted_plant_04 | CC0 |
| `Art/Models/Cafe/fancy_picture_frame_01.glb` | Fancy Picture Frame 01 | Rob Tuytel, Rico Cilliers | https://polyhaven.com/a/fancy_picture_frame_01 | CC0 |
| `Art/Models/Cafe/fancy_picture_frame_02.glb` | Fancy Picture Frame 02 | Rob Tuytel, Rico Cilliers | https://polyhaven.com/a/fancy_picture_frame_02 | CC0 |
| `Art/Models/Cafe/wooden_display_shelves_01.glb` | Wooden Display Shelves 01 | James Ray Cock | https://polyhaven.com/a/wooden_display_shelves_01 | CC0 |
| `Art/Models/Cafe/wall_clock.glb` | Wall Clock | PierreB3D | https://polyhaven.com/a/wall_clock | CC0 |
| `Art/Models/Cafe/jug_01.glb` | Jug 01 | Kuutti Siitonen | https://polyhaven.com/a/jug_01 | CC0 |
| `Art/Models/Cafe/wine_bottles_01.glb` | Wine Bottles 01 | Rico Cilliers, Jurita Burger | https://polyhaven.com/a/wine_bottles_01 | CC0 |
| `Art/Models/Cafe/ceramic_vase_01.glb` | Ceramic Vase 01 | James Ray Cock | https://polyhaven.com/a/ceramic_vase_01 | CC0 |
| `Art/Textures/herringbone_parquet/` | Herringbone Parquet（お店の床） | Jenelle van Heerden, Sergej Majboroda | https://polyhaven.com/a/herringbone_parquet | CC0 |
| `Art/Textures/painted_plaster_wall/` | Painted Plaster Wall（お店のかべ） | Amal Kumar | https://polyhaven.com/a/painted_plaster_wall | CC0 |
| `Art/Textures/dark_wooden_planks/` | Dark Wooden Planks（お店の腰壁） | Amal Kumar | https://polyhaven.com/a/dark_wooden_planks | CC0 |
| `Art/Textures/rough_linen/` | Rough Linen（ランチョンマット） | colormass, Rico Cilliers | https://polyhaven.com/a/rough_linen | CC0 |
| `Art/Models/Utensils/frying_pan.glb` | フライパン（直径 260 mm・柄つき） | このチーム | — | チームの自作 |
| `Art/Models/Food/`（8 種類・16 本） | 野菜 8 種類（ピーマン・にんじん・ブロッコリー・とうがらし・なす・はくさい・たまねぎ・とうもろこし）の丸ごと版と縦二分割版 | このチーム | — | チームの自作 |

- `oak_veneer_01_mask_1k.png` は、Poly Haven のざらつきの画像（Rough）から作った（なめらかさ = 1 − ざらつき）
- `tiles133b_mask_2k.png` も、ambientCG のざらつきの画像（Roughness）から作った（`unity/tools/rough_to_mask.py`）
- 炎・湯気・粒・網目・時計の表示・鋳物の画像は `unity/tools/make_textures.py` で作り直せる
- キッチンの台・家電・道具・包丁・にんじん（仮）の形は、スクリプトで作っている（`Assets/Scripts/Kitchen/`、`Assets/Scripts/Editor/`）。フライパンだけは GLB（`Art/Models/Utensils/frying_pan.glb`）
- くまのお客さんの骨（リグ）と座る動き（`Art/Characters/GuestBear/Rigged/`）は、Mixamo（Adobe）の自動リグとアニメーション。Mixamo の利用条件で、作品に無料で使える
- お店（`Art/Models/Cafe/`・`Art/Textures/` の 4 つ）は、`unity/tools/fetch_polyhaven.py` で Poly Haven から取った（2026-12-01）。モデルは Poly Haven の glTF（1k）を、画像も中に入れた 1 つの .glb にまとめた（形・画像はそのまま）。写真の素材の mask は、ざらつきの画像から作った
