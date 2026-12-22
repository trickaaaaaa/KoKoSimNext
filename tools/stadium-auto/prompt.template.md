高校野球ゲーム（Unity）の試合画面で使う、{{NAME}}の3Dモデルを作ってください（{{PREF}}大会の準決勝・決勝の会場）。質問はせず、書いていない所は判断して最後まで作り、OBJ と MTL をダウンロードできる状態にしてください。

## 成果物

- `{{MODEL}}-stadium.obj` / `{{MODEL}}-stadium.mtl`（three.js の OBJExporter で書き出したもの。部位ごとに `o` の名前を付ける。MTL には各材質の Kd を書く）
- 3Dプレビューの画面と、そこから OBJ・MTL をそれぞれ保存できるボタン（「OBJをダウンロード」「MTLをダウンロード」）

## 座標系と寸法（厳守。ゲームの判定と一致させるため）

- 単位はメートル、Y-up、地面は y=0
- **本塁の中心が原点 (0,0,0)**、+Z がセンター方向、+X が一塁側（ライト）、−X が三塁側（レフト）。フェアゾーンは +Z を中心に ±45°
- 外野フェンスの**内面**（グラウンド側の面）の本塁からの水平距離を {{FENCE_FORMULA}} にする（θ は +Z からの角度。+ が一塁側＝ライト）
  - 検算値: {{FENCE_CHECKS}}
- フェンスの高さは {{FENCE_H}}m。下端は地面（y=0）に接していること
- 塁間 27.431m。一塁 (19.4, 0, 19.4)、二塁 (0, 0, 38.79)、三塁 (−19.4, 0, 19.4)。投手板の前縁は z=18.44

## 作り方の決まり

1. 地面の部位は重ねて浮かせない。すべて y=0 付近に置き、ラインなどだけ数mm上げる
2. **半透明は使わない**（全材質 d 1.0）。バックネットの網は面で張らず、細い支柱と枠だけで表す。**縦の支柱は x=−3m〜+3m の範囲に置かない**（打者の真後ろに柱が立って見えるため。中央は横の枠だけでつなぐ）
3. 投手の後ろから本塁を見た背景が大きく映る。**本塁後方の壁は1.2m以下にし、そのすぐ後ろから観客席が立ち上がる**ようにする
4. 座席は1脚ずつ作らない（観客はゲーム側で座らせる）。座る面は上を向いた平らな面にする
5. フィールドの上空（フェンスの内側）に構造物を置かない。屋根はネット裏のスタンドの上だけ
6. 面の法線は外側を向ける
7. MTL の Kd は**画面の色そのまま（sRGB の 0〜1）**で書く。線形に直さない

## この球場らしさ（ここに力を入れてほしい。実物の写真も調べて合わせる）

{{FEATURES}}

## 部位の名前（`o` の名前。ゲーム側はこの名前で部位を見分ける）

| 部位 | 名前 |
|---|---|
| 地面 | `turf_base` `turf_stripes` `infield_brown`（内野の土） `warning_zone` `ground_apron` `field_lines` `home_circle` `mound_circle` |
| 差し替える部品（形は簡単でよい） | `pitcher_mound` `pitcher_plate` `home_plate` `first_base` `second_base` `third_base` |
| フェンス・壁 | `outfield_fence` `outfield_fence_top_line` `infield_wall`（内野のフェンス・本塁後方の壁） |
| ネット裏 | `backstop_frame` |
| センター | `batters_eye`（バックスクリーン） `scoreboard_body` `scoreboard_screen` `scoreboard_structure` |
| 客席 | 内野の座る面はネット裏・一塁側・三塁側とも `infield_seats`（色は材質で分ける）、外野は座席でも芝生の斜面でも `outfield_seats`。段の蹴上げ・通路は `infield_steps`、席の前面の立ち上がりは `infield_seat_fronts` / `outfield_seat_fronts` |
| その他 | `foul_poles` `dugout_1b_*` `dugout_3b_*` `bullpens` `light_towers` `light_tower_lamps` `outer_wall_infield` `outer_wall_outfield` `stand_rails` `press_box` |
| 屋根 | `main_roof` `main_roof_structure` |
| この球場だけのもの | 自由な名前でよい |

## 制約

- **三角形は合計60,000以下**
- 材質は不透明の単色だけ。**テクスチャは使えない**
- **文字・ロゴを入れない**。スコアボードや看板の面は無地にする

## 渡し方

- 平面のアートボードではなく、3Dの形そのものが成果物です。形を作るスクリプトを書いて実行し、`{{MODEL}}-stadium.obj` と `{{MODEL}}-stadium.mtl` をファイルとして書き出して、**このチャットからダウンロードできるファイル**として渡してください
- 書き出したあと、フェンスの検算値・塁の位置・三角形の数を自分で測って、外れていたら直してから渡してください
