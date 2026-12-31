# UI構築手法 — トークン＋部品辞書方式（画面非依存の正典）

このドキュメントは **UIをどう作るか** の方法論を定める。個別画面の仕様（何を表示するか）は
設計書06および各機能設計書に、**作り方**はここに集約する。以降のUI実装はすべてこの手順に従う。

> **判断基準（何を目指すか）は `.claude/rules/ui.md`「UI原則」7箇条を参照。** このドキュメント（作り方＝手順）と
> UI原則（判断基準＝FM型の密度・強調の希少性・数字が主役…）は補完関係で、UI作業では常に両方に従う。

## 背景（なぜこの方式か）

初期に採った「Claude Design の HTMLモックを見た目の正として UXML/USS へ機械移植する」方式は失敗した。
理由は2つ:

1. **USSはCSSの完全互換ではない**（`gap` / CSS grid / 擬似要素 などが非対応）。機械移植すると
   欠落機能でレイアウトが崩れ、崩れを目視で追う無限ループに入る。
2. **ヘッダーとデータで幅をベタ書きすると横ずれが累積する**。片方をいじると崩れ、原因が追えない。

そこで方針を転換する:

> ** トークン（数値）と部品（UXML/USS）が唯一の「正」。HTMLモックは参照専用。**
> **以降のUIは、トークンの範囲内で部品を組み合わせるだけで作る。**

数値と部品が正なので、モックが多少ずれても部品が揃っていれば画面は破綻しない。

---

## 大原則（不変条件・違反しない）

1. **モックは参照専用**。HTML/CSS を UXML/USS へ機械移植しない。見た目の意図だけを読み取り、
   崩れない範囲を部品化する。
2. **辞書が唯一の正**。色・サイズ・余白・角丸をトークン外で直書きしない。新しい見た目が必要になったら
   **画面側で自作せず、部品辞書に追加してから使う**。
3. **全部Flexbox**。USS非対応記法（grid / 擬似要素 / `gap` / `align-items: baseline` 等）は使わない。
4. **エンジン純度の維持**。UIはエンジン出力（タイムライン／ViewModel）を表示するだけ。ロジックを持たない。
5. **人間の目視は最終段のみ**。部品修正→スクショ出力→自分で画像確認、を機械で回してから人に見せる。

---

## Step 1: デザイントークン（`Assets/UI/tokens.uss`）

USSカスタムプロパティ（`--var`）で、以下を**1ファイルに集約**する。既存の `KokoSimTheme.uss` の
色定義はここへ吸い出し、テーマ／各画面USSは `var(--...)` を参照するだけにする。

### 定義する軸

- **カラー**: スコアボード緑系（`--color-field` #14231B / `--color-panel` #1D3227 /
  `--color-panel-deep` #0E1A13 / `--color-line` #38543F）、チョーク白 `--color-chalk` #EFF4EA、
  副次 `--color-muted` #9DB3A0、アンバー `--color-lamp` #F5C64A、警告 `--color-warn` #E86A4A、
  ランクS〜Gの色は C# の `RankPalette.cs` が正（色覚対応・文字併記前提。変数は持たない・#3030）。
  **データ画面はこの上に design-22「スコアブック」の読み替えが乗る**（画面ルートの `.sbk` の中だけ。
  紙色 `--sbk-paper` #F2EFE8／白カード `--sbk-card`／淡い線 `--sbk-rule` #D9D4C8・`--sbk-rule-soft` #ECE8DF／
  文字 `--sbk-text`（＝`--tx-1`）#1D1B18・脇役 `--tx-2` #5B5A50／選択の墨 `--sbk-ink` #2F2C27。
  定義は `Components/scorebook.uss`）。試合中の画面（`.sbk` を付けない）は上の昼NBのまま。
- **タイポグラフィ**: フォント指定（SDF丸ゴ `KokoSimFont`）と、見出し／本文／数値の**サイズ段階**
  （例 `--fs-page` 18 / `--fs-body` 16 / `--fs-label` 13 / `--fs-cap` 11 / `--fs-num-lg` 22）。
  フォントは基底クラス `.ui-root`（`tokens.uss`）に `-unity-font-definition` で1回だけ定義し、
  **各画面はルート要素に `class="ui-root"` を必ず付ける**（下記「文字がガビガビ」参照）。
- **スペーシング**: 余白の段階（`--sp-1` 4 / `--sp-2` 8 / `--sp-3` 12 / `--sp-4` 16）。モックから実測。
- **角丸・ボーダー**: `--radius-chip` 6 / `--radius-panel` 10、`--border-line` の色と太さ。
- **レイアウト寸法（重要）**: テーブル列幅など、**ヘッダーとデータが同じ変数を参照すべき値**を
  トークン化する（例: `--col-grade` 56 …。使われない変数は `tools/find-unused-uss-vars.py` で探す）。これが横ずれの構造的対策。

### 記法

```css
:root {
    --color-field: #14231B;
    --col-grade: 56px;
}
.tp-th--grade, .tcell--grade { width: var(--col-grade); }   /* ヘッダーとデータが同一変数を参照 */
```

> 注: USSの `var()` はUnity 6で使用可。ただしCSS変数の全機能（`calc`との併用等）は揃わない。
> 迷ったら「変数で数値を一元化する」目的だけに使い、凝った演算はしない。

---

## Step 2: 部品辞書（`Assets/UI/Components/<Name>.uxml` ＋ USSクラス）

**1部品＝1ファイル**。再利用される見た目の最小単位をUXMLテンプレート＋USSクラスとして実装する。
C#から差し込むデータは、UXMLの `name` 属性で明示的に受け渡す（Controllerが `root.Q("...")` で参照）。

### 種の部品セット（辞書は育てる。最初はこの範囲で足りる）

| 部品 | 役割 |
|---|---|
| `RankChip` | 能力/総合ランクバッジ（S〜Gの7色・文字併記・色覚対応） |
| `NumberBadge` | 背番号バッジ（丸型／エース・正捕手の慣例色） |
| `StatBar` | 横バー（使用率・疲労・バジェット等。色はトークン参照） |
| `SegmentedControl` | N段トグル（強度 軽/普/猛 など。選択段ハイライト） |
| `Chip` | 小ラベル（配分チップ・フィルタチップ・タグ） |
| `Switch` | オン/オフトグル（委任など） |
| `StepperRow` | アイコン＋名称＋(−値+)のステッパー行（メニュー配分など） |
| `Panel` | 見出し付きの区切り枠（画面の基本容器） |
| `Banner` | 強調告知バー（合宿など） |
| `Row` | 一覧の1行（複数部品を横に組む器） |

#### design-19「デーゲーム・フルNB」で確立した容器部品（新規画面はこれらを使う。自作カードclassを新設しない）

| 部品（クラス） | 役割・使い方 |
|---|---|
| **`.card`** | **カードの唯一の器**（旧 `.card`/`.pd2-card`/`.pm-card` を統合）。白面＋インク枠＋案イのベタ影＋芝の塗り見出し帯。見出しは `.card__hd`（色替えは `--dirt`/`--sky`）＋題字 `.card__hd-title`／副題 `.card__hd-sub`、本文は `.card__body`。内部にScrollViewを持つ本文は `.card__body--fill`。縦積みは既定、横並びは `.card--half`（等幅）/`--radar`/`--hidden`/`--pitch`/`--list`/`--detail`、スクロール伸縮は `.card--grow` |
| **`RowWell` + `RowPanel`** | 一覧の「行を独立パネル化」する器（`.row-well` の上に `.row-panel` を積む）。選択は `.row-panel--selected`（桜）。**行を並べる画面は必ずこれを使う**（罫線区切りを自作しない） |
| **`PlateHeader`** | 主役カード/一覧の塗り見出し帯（`.plate-header--grass/--dirt/--sky` ＋白抜き題字）。案ロの背面プレート `.nb-plate` と併用する主役カード向け |
| **`ScoreboardStrip`** | トップバー中央の電光掲示板（`.sbs`）。黒緑面＋升目マトリクス＋電光アンバー数字。**掲示板の中だけ**ドット字＋アンバー（外はインク文字） |
| **`SubTelop`** | 試合中の交代・伝令・負傷のテロップ（`.sub-telop`・C# `SubTelopView`。issue #920）。球場の掲示板の形（黒い面＋升目）で、校名と種類の下に1行1人（打順〈「番」付き〉・いま就いた位置の1文字・名前・背番号〈枠付き〉。2人以上は左端に種類）。退く選手の名前の札がひっくり返って、入る選手の名前（点灯色）になる（2026-12-31 オーナー決定・3案から選択）。交代と負傷は盤面の中央、伝令は左下。升目は列ごとに組む＝長い名前が混ざってもそろう。動きは呼び出し側の時計を `Tick` に渡す。中身は engine の `SubstitutionTelop` が組む。投手交代・代打は場内放送が付き、言い終わるまで残る（issue #3513） |

#### design-22「スコアブック」（データ画面の正典・2026-11-09〜）

データ画面は上の容器部品をそのまま使い、**画面ルートに `sbk` クラスを付けて** `Components/scorebook.uss` を
`components.uss` の後に `<Style>` する。`.sbk` の中で面・枠・影・角丸・役割色のトークンが読み替わり、
`.card` などは白地・淡い1px枠・角丸10・影なしになる（器の class を書き換える必要はない）。
新スキンだけの見た目は `.sbk .部品` のセレクタで書き、試合中の画面用の旧定義は消さない。

| 部品 | 役割 |
|---|---|
| `PositionChip` | 守備位置チップ（投・捕・内野・外野・指の5系統色）。出してよい位置の規則（CLAUDE.md）は不変 |
| `NumberPatch` | 背番号布（30×24・14px）。`.sbk .num-badge` も同じ見た目に寄る |
| `CaptainStamp` | 主将の判子（-8°） |
| `StatBarRow` | 能力の3点セット（ランク22＋数値＋横棒）。自チーム側＝差し色、比較相手＝墨、負け＝淡色 |
| `RaysElement` / `ShineBand` / `SparkElement` | お披露目の光（放射状の光・流れる金／虹の地・飛び散る星。`Components/ShowcaseFx.cs`）。色は `FreshmanShowcase.uss` の `--fx-*`。データ画面では使わない |
| `FieldDefenseMap` | 守備力の図（球場の絵＋位置ごとのチップ・ランク・数字）。試合中の選手能力と選手一覧で共有。カードの大きさは画面のコードが渡す |
| `BoxChips` | 1試合の成績の札: 打席の結果・就いた守備位置（「中投」）・途中出場の種類・勝敗。試合結果・選手一覧の［成績］・選手分析で共有 |
| `SortArrow` | 並べ替えられる列の見出しの上下の矢印。選手分析の［一覧］と選手一覧の名簿で共有 |
| `CompareTable` | 2選手の比較表（見出し・能力行・守備適性・持ち球チャートを同じ列に乗せる）。オーダー画面とメンバー設定で共有 |
| `.sbk-seg` | 2択切替（土台＋選ばれた側だけ白地＋1px枠）。`ms-tab` / `seg-tab` / `filter-chip` も `.sbk` の中ではこの見た目 |
| `LineIcon` | 線画アイコン（Painter2D・24座標・線幅2）。拡声器/左右矢印/名簿/早送り/再生。色は要素の `color` を継承（絵文字はSDFに無いので使わない） |
| `ConditionFace.SetEstimated` | 調子の推定表示（顔の色55%＋同系色の点線の縁）。相手校の選手（`MatchLiveStatsProvider.IsConditionEstimated`）に使う |
| `SbkField` / `SbkFieldSuffix` | 入力欄（`.sbk-field` を TextField / DropdownField に付ける＝白地＋淡い1px枠）と、その右に固定表示する接尾（`.sbk-field-suffix`・校名欄の「高校」を明朝で）。校名の編集（issue #946）で新規作成画面の入力欄から辞書化 |
| `SchoolAccent` | スクールカラー（`acc-fg/bg/bd/bd-top` の付いた要素へ流し込む）。使うのは比較表の自チーム側とオーダー画面だけ |
| `GrowthChart` | 成長推移の折れ線（`GrowthChartView`・`.gchart`・issue #1027）。左に目盛り＋線、下に区切りラベル、右に凡例（色見本＋名前＋今の値）。**線の色は凡例の色見本（`.gchart__sw--*`＝`--tm-*`）の解決済み背景色を読む**＝C# に色を持たない。横軸は呼び出し側が渡す区切りで等分（選手詳細では「1年／2年／3年」） |
| `ChoiceButton` | 同じ重みの選択肢1つ（`UiComponents.ChoiceButton`・`.choice-btn`）。白地＋墨1px枠、hover／選択は墨2px。応援団赤は使わない・確率や説明文は添えない。イベントの3択（issue #945）は舞台（背景・立ち絵）の上に重ねて真ん中に縦並び（`.ev__choices`・issue #2290 の案B。会話ボックスの外なのでボックスの高さは変わらない） |
| `CenturyMark` | センバツの「21世紀枠」の印（`UiComponents.CenturyMark`・`.century-mark`・issue #1937・2026-12-08 オーナー決定の案B）。墨の1px枠で囲んだ「21世紀枠」を校名の右に置く。面は塗らない。大会展望の出場校名簿の一覧・選んだ1校の見出し・「優勝争いの構図」のカード、パンフレットHTML（索引と登録メンバー表の見出し・`TournamentPamphletHtml.CenturyMark`）で同じ形 |
| `ConfirmDialog` | 問い1行＋はい／いいえの確認（`.confirm-card`／`.confirm-q`／`.confirm-btns`。`modal-scrim`＋`modal-card`＋`dlg-btn` と組む）。セーブ削除・タイトルへ戻る・経営の購入と年契約（issue #1534）で共有。問いは「○○を○万で買いますか？」の形で、補足の文は足さない |
| `SaveSlotCard` | セーブ枠のカード（`SaveSlotCard.cs`＋`Components/SaveSlotCard.uss`・2026-11-28）。縦長（高さ600・角丸20）を 色の帯（スクールカラー＝保存時に概要へ書いた表示用の色・無い古いセーブは炭色）→ 中身（時期・3つの数字・保存日時）→ ボタン の3段で組む。つづきから（墨の地・「最新」の札と黄の枠・読み込む＋削除）とセーブデータ（紙色の地・「プレイ中」の札と墨の枠・読み込む＋上書き保存＋削除）で同じ部品を使い、地は入れ物の `ssc-on-night`／`ssc-on-paper` で切り替える。表示データは `SaveSlotCardData.From(SaveSlotInfo)`（古いセーブの欠けた値は null＝「—」）。透明度はモックと同じ見え方の値（UI はリニア空間で混ぜる＝USS の注記） |
| `LoadingPopup` | ロードの汎用ポップアップ（待ち表示・処理中表示の唯一の部品・2026-11-28。旧 WaitOverlay を置き換え）。見た目は `Assets/Resources/UI/LoadingPopup.uxml/.uss`（実行時に全画面のルートへ差し込むため Resources）、窓口は `LoadingPopup.Show/SetProgress/SetMessage/Hide`。見出し＋明滅する3点＋割合／一言／進捗の棒（割合が無ければ短い棒が流れる）。紙色と墨だけ（スクールカラーを使わない）。0.3秒たって終わらない処理だけ出し、出したら0.5秒は残す（メインスレッドを止める処理は `immediate`）。段を踏む重い操作は `LoadingJob`（裏シムの完了をコマをまたいで待つ・変換は別スレッド）で包む。裏の処理（`BackgroundGameOp` の見出し・残りブラケット・全国裏試合のブースト）は窓口が自分で拾う |
| `InfieldDiamondLines` | 内野のダイヤモンドの線画（Painter2D・900四方基準）。つづきからの地の飾り |

#### チームカラー（design-18 §3.5・tokens.uss と同型の流し込みパターン）

校ごとの配色は `data/team-colors.yaml` のパレット表を唯一の出所にし、UI と 3D の両方へ**同じ値を流し込む**。画面側で色を自作しない。

| 部品 | 役割 |
|---|---|
| `TeamColorPalette` / `TeamColorProvider` | パレット表（engine の `TeamColorPalette`）と、校IDから配色を引く Shell の窓口（`TeamColorProvider.For`）。自校だけ領域別の上書き（`ManagerOverride`）を持つ。校IDの決定論選択で乱数は使わない |
| `UniformColorPicker` | ユニフォーム配色の領域行（`.ucp-*`・issue #585）。選べる色はパレット表の色だけ（`TeamColorPalette.Swatches`）。チーム設定と新規ゲーム設定が共有し、下書きの保持と描画だけを担う（確定は持ち主の画面） |
| `DuelStageRig.SetTeamColors` | 3D 選手のマテリアルへの流し込み（攻守交代ごとに呼ぶ）。素体・クリップは作り直さず色だけ塗り替える |
| `SchoolAccent` | UI 側のスクールカラー（上の design-22 の表） |

- 主ボタンは応援団赤（`--color-cta`）のまま・文字は白（例外: 試合開始前の画面の「試合開始」はスクールカラーの地に白・2026-11-25 オーナー決定）
- 画面固有の Label の余白リセットは**画面ルート**（例 `.lu-root Label`）に置く。`.sbk Label` に置くと全データ画面の文字がくっつく
- 撮影のたびに書体の監査を回す（`ScreenshotBatch` が `<prefix>fonts.txt` を書く＝`FontAudit`。許可は Noto Sans JP・Shippori Mincho B1・DotGothic16・Zen Maru Gothic（会話のせりふだけ）・Dela Gothic One（ランクの文字だけ）だけ）

> **例外（2026-11-28 オーナー決定・issue #1673）**: 上の「自作カードclassを新設しない」には**2画面だけ例外**がある。試合結果画面（`MatchResult.uxml`・`.mres-card`＋`MatchResult.uss`・色は `tokens.uss` の `--mr-*`／`--ms-*`。#1198）と、試合画面の左右のチーム欄（`.mside-*`＠`components.uss`・色は `--ms-*`。#1197）は専用の器で作られ、`.card`／`sbk` を使わない。この見た目を正とし、**部品辞書には載せない**（他の画面へ広げない）。器・色・書体の中身は design-22 §10。

> **昼NBスキンの継承**（試合中の画面。データ画面は上の `sbk` を足す）：新規画面は ①`tokens.uss`/`KokoSimTheme.uss`/`components.uss` をこの順で `<Style>` する（共通の `.panel` は components.uss の1か所・#3030） ②トップバーは `<ui:Instance template="TopBar">` 1行 ③器は上表の `.card`／`.row-well`+`.row-panel`／`.plate-header` を組み合わせる ④色・寸法は `var(--...)` のみ（直書き禁止）。この4点を守れば昼NBデザインは自動で継承される。

部品の見た目は、撮影レシピ（`data/debug/screens.yaml`）で**実物の画面を撮って**確かめる。手書きの写しの見本は作らない。見本が要る部品は `AnalyticsPartsGallery` のように C# の部品をそのまま呼ぶ形で足す（#3030）。

> 既存の `TrainingPlan.uss` に作ったインラインクラス（`.grade` `.trow` `.ubar` `.seg` `.mslot` `.switch`
> `.tp-camp` 等）は、事実上この辞書の初稿。作り直しでは**これらを名前付き部品として抽出・整理する**
> （ゼロからではなく抽出リファクタ）。

---

## 書体ルール（設計書16 で確立 → 設計書22 で本文・数字を Noto Sans JP へ改訂）

UIの文字は**役割で書体を割り当てる**。役割ごとにユーティリティクラスが `tokens.uss` に用意してある。
見た目のために書体を選ばず、**中身が何か（役割）で決める**。

| 役割 | 書体 | クラス | 何に当てるか |
|---|---|---|---|
| ディスプレイ（新聞見出し） | Shippori Mincho B1 | `.f-display`（ExtraBold 16〜28px）／`.f-display-lg`（Bold 32px以上・**-lg の方が細い**） | **校名・大会名・ページ見出し・人名（選手/監督/主将候補）**。太ウェイト限定＝本文には使わない |
| 本文・UI | Noto Sans JP | `.f-body`＝`.f-body-md`（Medium・既定）／`.f-body-bd`（Bold）／`.f-minor`（Regular・灰色） | ラベル・本文・説明は Medium の黒、ボタンと選択中は Bold、単位・目盛り・時刻は `.f-minor`（文字の3段＝設計書22 §3・#3445） |
| 数字 | Noto Sans JP | `.f-num`（Medium）／`.f-num-bd`（Bold・その画面で決め手になる数字） | 数字のセル（能力値・打率・スコア・金額・背番号・回別得点）。クラス名は残し向き先だけ Noto |
| 掲示板（電光） | DotGothic16 | `.f-dot` | **掲示板部品の中だけ**（ScoreboardStrip / LineScorePanel）。外に出たら明朝＋サンセリフに戻す |
| ランクの文字 | Dela Gothic One | `.f-rank`（components.uss） | **ランクの文字（S〜G）だけ**＝`RankBadge` 部品の中（試合開始前の画面の総合ランク）。焼く字は S〜G の8字だけ（`FontAssetBuilder.BuildRankSet`）。2026-11-25 オーナー決定の例外 |
| 会話のせりふ | Zen Maru Gothic | `.f-talk` | **会話イベントの箱の中（せりふ・地の文・結果の行）だけ**（2026-12-31 オーナー決定・#3573）。焼くのは `FontAssetBuilder.BuildTalkSet`。無い記号は Noto Sans JP Bold で補う。ブラウザ版の容量は約5MB増える |

### 適用の鉄則

1. **人名・校名・大会名・見出しは明朝**。「校名は常に太明朝」がシグネチャ。人名も明朝（一覧の可読性低下は許容と決定済み）。
   本文・ラベル・数値セルには**明朝を使わない**（暗背景で細い横画が潰れる）。
2. **数字のセルも Noto Sans JP**（2026-11-09 に Oswald から切替・design-22）。Noto は和文を持つので混植で豆腐は出ない。
   以下は Oswald 時代の規則で、既存の分割はそのままでよい（新規に分ける必要はない）。
   ⅓ ⅔ はどの書体にも字形が無い＝整数＋右上の小さな「1/3」で組む（オーダー画面の先発カード）。
   - 「2年」「15週」「45名」のような**数字＋和文の混植は Label を分ける**。混植用に `UiComponents.NumUnit(digits, unit)` /
     `NumUnitAuto("2年")` があり、数字部だけ `.f-num` に載る。
   - 値クラスが**ヘッダ等で和文を持ち得る**場合（例：`.hm-sc-v` が値と見出しに共用）、USSセレクタで一括適用すると豆腐が出る。
     **生成箇所で中身を見て付ける**（`UiComponents.BoxRow` は `IsNumericCell()` で数字セルだけに付与）。共有部品
     （`AbilityRow` の値・`CompareRow` の値）に付ければ部品駆動の全画面へ一括で効く。
3. **掲示板の中だけドット**。二つの声のルール＝掲示板の内側は白ドット、外側は明朝＋サンセリフ。
   DotGothic16 は**16の整数倍サイズ限定**（非整数倍でドット感が消える）。掲示板面は `--sb-face`。
4. **疑似ボールド禁止**。`-unity-font-style: bold` は SDF を機械的に太らせて字画が濁る。太字は**実ウェイトクラス**
   （`.f-body-bd` 等）で出す。新規に `bold` を書かない。
5. **既定フォントは3箇所**：`tokens.uss` `.ui-root` ／ `KokoSimTheme.uss` `.root` ／ `KokoSimTextSettings.asset`。
   どれか1つ忘れると旧フォントが残る。SDF生成は `Assets/Editor/FontAssetBuilder.cs`（文字セットは `data/` を走査＝豆腐防止）。

### 移行レジストリ（引き継ぎ注意）

USS には `@extend` が無く、変数にアセット参照を入れる方式は罠なので、**置換先セレクタを `tokens.uss` に列挙する
registry 方式**で一括移行してある（疑似ボールド→実ウェイト／校名・人名→明朝。向き先は G0 で Plex から Noto へ替えた）。registry は `.f-*` ユーティリティより
**前**に置いてあり、要素に `.f-num` 等を明示すればそちらが勝つ。**新規コードは registry の表に足さず、`.f-body-bd` /
`.f-num` / `.f-display` を要素へ直接付ける**こと。

---

## Step 3: スクショ検証の自動化（`screenshots/` へPNG出力）

目視の撮り直しループを排除するため、**部品／画面を決定論的にPNG化するエディタスクリプト**を用意する。

### 方式（GameViewのキャプチャに依存しない）

UI Toolkit の UIDocument はGameViewの再描画に依存し、フォーカスや描画タイミングで空フレームになる
（実地で確認済み）。よって GameView をキャプチャせず、**パネルを RenderTexture に描いて `ReadPixels`** する。
これは headless / batchmode でも決定論的。

recipe（エディタ静的メソッド）:
1. 対象UXMLを `panelSettings` 付きの UIDocument に読み込む。
2. `panelSettings.targetTexture = rt`（任意解像度のRenderTexture）を割り当てる。
3. レイアウトを1パス進める（`panel` にアタッチ → 数フレーム `QueuePlayerLoopUpdate`）。
4. `RenderTexture.active = rt; tex.ReadPixels(...); File.WriteAllBytes(png)`。

起動例:
```
Unity -batchmode -projectPath . -executeMethod UIScreenshot.Capture -uxml PlayerRow -quit
```

### 撮影レシピ（2026-11-22〜・画面ごとの *Shooter は新しく書かない）

- データ画面: `data/debug/screens.yaml`（手順を上から書く）→ `ScreenCaptureRunner.Run("id")`（Editor・MCP の execute_code から呼べる）。
  実体は `Assets/KokoSim/Debug/ScreenRecipeShooter.cs`（上の RenderTexture 方式＋書体監査）。
  撮影の間はセーブの置き場所が本物から離れる（`SaveSandbox`・手動の枠は写しが見える）＝保存・削除する手順を書いても、遊んでいるセーブは変わらない。
- 試合・3D の場面: `data/debug/captures.yaml` → `CaptureRunner.Run("id")`。
- 出力はどちらも `screenshots/<id>/`（*.png・summary.json・DONE/FAILED）。

### 運用ループ

> 部品を修正 → スクショ出力 → **自分で画像を確認** → 直す、を人手を介さず回す。
> 人間の目視確認は最終段（画面が組み上がってから）だけにする。

---

## Step 4: 画面の組み立て（1画面ずつ）

- 画面は**辞書の部品の組み合わせ＋トークンの範囲**だけで構成する。新しい見た目が要るなら、
  画面側で自作せず**先に辞書へ部品を追加**してから使う。
- 完成後、HTMLモックと並べたスクショ比較を出力し、差分（意図的な簡略化を含む）を箇条書きで報告する。

---

## 共通シェル：トップバー（全画面で同一・単一ソース）

**上部ヘッダーとナビタブは画面ごとに作り直さない。** 全画面が共通の
`Assets/UI/Components/TopBar.uxml`（スコアボード `sb2` ＋ ナビ `nav`）を**単一ソース**として読み込む。
タブを切り替えても上部とタブのデザインが変わってはいけない（＝ホーム画面の見た目に統一）。

- 各画面UXMLの冒頭で宣言し、ルート直下に1回だけ差し込む:
  ```xml
  <ui:Template name="TopBar" src="Components/TopBar.uxml" />
  ...
  <ui:Instance template="TopBar" />
  ```
- **アクティブタブの強調（`nav__item--on`）は `ScreenRouter` が付ける**。TopBar 側に直書きしない
  （直書きすると全画面で同じタブが光る）。ナビのクリック配線も `ScreenRouter.Show` が担う。
- スコアボードの動的値（週・チーム総合力ランク・部費・名声・信頼度）は**各画面のコントローラが
  `name` で埋める**（未実装値は TopBar.uxml の既定表示＝Phase 1 のプレースホルダで可）。
- 「今週を進める」ボタン（`name="advance"`）は各画面のコントローラが配線する
  （ホーム＝週送り実処理、練習＝プレビュー週送り 等）。

---

## モーダル／オーバーレイ（同一ドキュメント内・display開閉・要 ui-root）

**別UIDocument／別PanelSettings でモーダルを作らない。** `ScreenRouter` は複数 UIDocument が同一
PanelSettings に同居するとレンダリング競合でパネルごと消えるため、**SetActive で常に1ツリー**に保つ設計。
モーダルはその制約に従い、**対象画面のドキュメント内オーバーレイ VisualElement** として実装する。

- 部品辞書（`components.uss`）の `.modal-scrim`（全画面 `position:absolute` の暗幕）＋ `.modal-card`
  （中央カード）を使う。スクリムは画面ルート（`.tp-root` 等）の**末尾の子**に置き、`toast` と同じく
  `style.display`（None↔Flex）で開閉する。開くとき `element.BringToFront()` を呼ぶ。
- **スクリムのルート要素にも `class="ui-root"` を必ず付ける**（フォント継承。付け忘れると文字がガビガビ）。
- 中身は動的生成でよいが、`name` ホストは UXML に置く。開閉フラグは各画面コントローラが持ち、
  `Render()` で `display` と中身を一括更新する（トグル・±調整などの操作後も開いたまま最新化される）。
- 実例＝**練習設定の統合モーダル**（`TrainingPlan.uxml` の `tp-modal`）を1枚に統合:
  **基本は「自分で配分」（10分単位のメニュー行＋守備ポジション行を同じ mslot 粒度で縦並び）を主**に置き、
  **お任せプリセット（説明＋「伸びる能力」相対バー）は任意の選択肢として後段**に置く。右パネルに
  「この設定で伸びる能力」（プリセット選択・±調整で即時更新）＋残バジェット。**打撃〜投手の全能力を常に一画面に列挙**し、
  バーは「今週の成長量（進んだレベル進捗）」で効果のある能力だけ伸び、伸びない能力も淡色＋「—」で必ず出す（投手能力も野手能力も常に見える）。
  行はクリックでこのモーダルを開くだけにし、テーブルは「誰・総合・現在の設定＋主眼メニュー・複製」に絞って全幅表示する
  （使用率 300/300・％や見込み列は行に出さない＝すっきり。設定バーは行幅いっぱいに広げて余白を埋める）。
  並びは**学年＋固定ID順**を既定にしてレギュラー変動で入れ替わらないようにする（背番号＝強さ由来で不安定なため既定に使わない）。
  練習時間の刻みは engine 単一ソース `TrainingPresets.StepMinutes`（=10分）で、プリセット配分もこの倍数に量子化する。
  休養は明示メニューにせず「残り（未配分）」で表す。

---

## USS／UXMLの落とし穴（実地で判明・作り直しで踏まない）

- **UXMLコメントに `--`（二重ハイフン）を書かない**。XML仕様でコメント内に `--` は不可。書くと
  ファイル全体がパース失敗し、**VisualTreeAsset が空でインポートされ**（`CloneTree()` の childCount=0）、
  `<ui:Instance>` が何も描画しない。説明文に `nav__item--on` 等のクラス名を書くときは要注意
  （`nav__item` の修飾子、と言い換える）。コンソールに `An XML comment cannot contain '--'` が出る。
- **`<ui:Template src>` は他画面と同じ相対パス**でよい（`Components/TopBar.uxml`）。空表示の真因は
  ほぼ上記コメント破損か、参照先UXML自体の不正。まず `CloneTree().childCount` を実測して切り分ける。
- **`gap` 非対応** → `margin` で間隔を作る。
- **CSS grid 非対応** → `flex-wrap` で段組みを表現。
- **`align-items: baseline` 非対応** → `flex-end` 等で代用。
- **固定高セクションは `flex-shrink: 0`** を付ける。付けないと縦方向で潰れて `NaN` レイアウトになる。
  - **潰れは無言で起きる**（2026-07-21 ホーム改修で判明）。`height: 32px` を指定した行でも、親カラムに
    入りきらないと `flex-shrink` の既定値 1 で **20px 等へ黙って縮み**、見た目は「ちょうど収まっている」
    ように見える。エラーもログも出ない。**行高が指定どおりか疑ったら resolvedStyle を実測する**
    （`e.resolvedStyle.height`。UnityMCP の `execute_code` でツリーを歩けば数値で確認できる）。
  - 潰れる対象は行だけでなく**カードそのもの**。`.card` に `flex-shrink: 0`、伸縮を担う `.card--grow` にだけ
    `flex-grow: 1; flex-shrink: 1; min-height: 0` を与える、という役割分担にしておく。これを怠ると
    カラム末尾のカードが縮められ、`overflow: hidden` で中身が切れる（ホームの個別指導3枠目が消えていた）。
  - 内容が入りきらないと分かったら、縮ませるのではなく **ScrollView に入れるか、そもそも入る量まで
    情報を減らす／横に展開する**。潰して収めるのは常に不正解。
- **ヘッダーとデータの幅は同一トークンを参照**（Step 1）。別々にベタ書きすると横ずれが累積する。
- **固定幅の列（flex子要素）には必ず `flex-shrink: 0`**。付けないと、同じ行にある `flex-grow` 列（例:
  配分列）の**中身が広い行だけ** flexbox が固定列から幅を奪い、`--col-*` を共有していても列がずれる。
  相方の `flex-grow` 列は `flex-basis: 0; min-width: 0` にし、中身で希望幅が膨らまないようにする
  （`flex-basis: auto` は中身の最大幅が基準になり、折り返し前提の多チップ行で行が肥大→他列を圧縮する）。
  これは Step 1 の「列幅トークン共有」を成立させるための必須条件（横ずれの真因はほぼこれ）。
- **既定 Label の margin/padding で見出しがずれる**。幅を持つ見出しは `<Label>` を使うと既定テーマの
  margin（約 2.4/3.6px）が列間に累積し、`margin:0; padding:0` の `<VisualElement>` データ列と食い違う。
  見出しセルに `margin: 0; padding: 0` を付けて列境界を一致させる。
- **ScrollView の縦スクロールバー分だけ、中の行がヘッダーより狭い**（既定テーマで 24px）。ヘッダーを
  ScrollView の外に置く表では、`flex-grow` 列にこの差が全部乗って以降の列がずれる。ヘッダー右端に
  スクロールバー同幅（`--scrollbar-w`）のガター要素を置き、`flex-grow` 列を行内容と同幅にして揃える。
- **ポインタのハンドラの中で木の形を変えない**（2026-07-31 采配カードで判明）。ホバーで最前面へ出す
  `BringToFront()` は要素を**木から外して付け直す**操作なので、当たり判定を持つ要素自身に対して行うと
  押している最中に対象が入れ替わり、**クリックが一度も成立しない**。エラーもログも出ず、`panel.Pick()`
  は正しく当たり、ハンドラを直接叩けば動く＝「ポインタ→クリックの経路だけ」が壊れるので切り分けが難しい。
  - 対処: **並べ替えない透明な当たり判定層**を1枚重ね（`.tcards__hits` の短冊が前例）、見た目の要素は
    `PickingMode.Ignore` にする。判定層は絶対配置で位置だけ持たせ、順序を一生変えない。
  - 選択は `ClickEvent` でなく **`PointerDownEvent`** で採る（Click は down/up の対と合成に依存する）。
  - 切り分け手順: ① `panel.Pick(worldBound.center)` が狙いの要素を返すか ② ハンドラを直接呼べば効くか。
    両方Yesなら経路の問題＝この項を疑う（合成イベントの `SendEvent` で down/up を撃つと再現できる）。
- **開閉の判定に `style.display` を使わない**（2026-08-13 イベントのノベル画面で判明）。`style.*` は
  **インラインで指定した値**しか返さないので、USS の `.ev { display: none }` で閉じている要素も
  `style.display` は既定の `Flex` に見える。**判定は `resolvedStyle.display`**（実際に効いている値）で行う。
  コントローラが `style.display = None` を書いた後だけ正しく見えるため、**片側だけ動くテスト**になりやすい。
  - 併せて: **インラインで隠した要素は画面を離れても隠れたまま**。UIDocument のツリーは SetActive の
    付け外しで作り直されないので、`OnEnable` で「必ず見える状態」から始めないと空の画面が残る。
- **絵文字グリフはSDFフォントに無い**ことが多い → アイコンは漢字1文字や記号（フォント収録字）を使う。
- **`translate` のパーセント併用**は動くが凝らない。位置合わせは基本Flexで。
- **文字がガビガビ（ジャギる）＝SDFフォント未適用**。PanelSettings 既定テーマの legacy ビットマップ
  フォント(NotInter)が使われている状態。`-unity-font-definition` は**継承プロパティ**なので、
  画面の**ルート要素に `class="ui-root"` を付ける**だけで全子孫がSDF丸ゴ(`KokoSimFont`)に切替わり鮮鋭化する。
  画面ごとに root クラス名（`.tp-root` 等）が違ってもフォント指定を各所へ直書きせず、必ず `ui-root` を併記する。
  （深掘りが要る場合の FontAsset 側の SDFAA 構成・Retina等倍キャプチャ手順は別途「UI文字鮮鋭化」ノート参照。）

---

## ディレクトリ構成

```
Assets/UI/tokens.uss              # Step 1: 全トークン（唯一の正）
Assets/UI/Components/<Name>.uxml  # Step 2: 部品辞書（1部品=1ファイル）
Assets/UI/<Screen>.uxml + .uss    # Step 4: 画面（部品の組み合わせ）
Assets/KokoSim/<Feature>/*.cs     # ViewModel + Controller（エンジン出力の表示のみ）
screenshots/                      # Step 3: 自動出力の検証用PNG
```

## 運用ルール（要約）

1. モックは参照専用。数値と部品が正。
2. トークンにない色・サイズ・余白を直書きしない。
3. 新しい見た目は辞書に追加してから使う。
4. 部品はスクショ自動化で自己検証。人の目視は最終段のみ。
5. UIはエンジン出力の表示に徹する（ロジックを持ち込まない）。
