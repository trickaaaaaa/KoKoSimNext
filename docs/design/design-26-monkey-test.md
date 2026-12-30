# 設計書26 モンキーテスト（engine の乱打・issue #2077）

人の目では気づきにくい壊れ方（例外・終わらない試合・記録の不整合・決定論の崩れ・セーブ破損）を、乱打で機械的に見つける。
**今の CI（dotnet だけ）で回る範囲＝engine の中**に絞る。監視するだけ＝**帯（`balance-targets.yaml`）と決定論の指紋（determinism-baseline）は動かさない**。

| 部品 | 場所 |
|---|---|
| 不変条件の検査（`MatchInvariants`・`InvariantViolation`） | `engine/KokoSim.Engine/Debugging/MatchInvariants.cs` |
| 乱数采配（`RandomTacticsBrain`・`RandomMoves`） | `engine/KokoSim.Engine/Debugging/RandomTacticsBrain.cs` |
| ケース・実行・縮小・まとめ・レポート・CLI | `engine/KokoSim.Balance/Monkey/`（`monkey` サブコマンド） |
| テスト・コーパス | `engine/KokoSim.Engine.Tests/Monkey/` |

不変条件と乱数采配が engine にあるのは、後で Unity エディタ版の UI モンキー（別 issue）から同じ検査・同じ采配を呼べるようにするため。

## 1. 使い方

```bash
dotnet run --project engine/KokoSim.Balance -c Release -- monkey --seed 42 --minutes 1                 # 乱打（out/monkey-report.md と .json）
dotnet run --project engine/KokoSim.Balance -c Release -- monkey --kinds match,save --max-cases 200   # 種類・件数を絞る
dotnet run --project engine/KokoSim.Balance -c Release -- monkey --corpus engine/KokoSim.Engine.Tests/Monkey/monkey-corpus.txt --minutes 5
dotnet run --project engine/KokoSim.Balance -c Release -- monkey --replay mk1:match:003382157d35532a   # 1件を再現（終了コード 1＝不具合あり）
```

終了コードは、不具合（Bug）が1種でもあれば 1。観察（§5）は赤にしない。

## 2. ケースと再現

1ケース＝**種類＋シード＋縮小の印**。トークン `mk1:<kind>:<seed16桁16進>[:<印>,<印>...]` 1本から、試合の条件・両校のロスター・采配・セーブの変異まで**全部を作り直せる**（不変条件#2 決定論）。

| kind | 中身 | 節 |
|---|---|---|
| `match` | 試合1つ（合法な手だけ）。例外・終わらない・不変条件・決定論・1球ずつ vs 一括 | §3 §4 |
| `illegal` | 試合1つ（わざと不正な手を混ぜる）。観察が主 | §5 |
| `save` | 正常なセーブを変異させて読ませる | §6 |
| `nation` | 全国・ロスターの年送り・組み合わせ・キャリアを数年回す | §7 |

試合の中の場面を指す**設計書17の再現トークン**（`k1:...`・RNG 状態＋対戦カード指紋）は、`match` のレポートに「試合開始時点の再現トークン」として添える
（ロスターまでは復元できないので、再現の入口は `mk1`、`k1` は `trace` や HUD でその試合を追うための手がかり）。
ケースのシードはベースシードと連番から SplitMix64 で作る（`MonkeyCase.SeedFor`）。

## 3. 不変条件（`MatchInvariants`）

読むだけ（状態・乱数に触らない）。破れたら名前付きで返す＝同じ名前の不具合は1つにまとめる。場面ジャンプ（`ScenarioId`）の試合は得点を注入しているので得点の整合は見ない。

- **得点**: ラインスコア合計＝得点／打席ログの得点（最後の打席の `OffenseRunsBefore＋RunsScored`＝最終得点・戻らない）／打者の得点合計＝得点／投手の失点合計＝相手の得点
  （暴投・重盗など**決着球より前に入った点は `RunsScored` でなく `OffenseRunsBefore` に入る**。決勝点が打席の途中で入ると、その打席は未決着＝`UnresolvedPlateAppearances` に載るので、最後の打席の後の得点が最終得点に届かないのは正しい）
- **アウト**: 打席前のアウト 0〜2／打席前＋その打席で 3 を超えない／半回の合計が 3 を超えない／守る側の投手のアウト合計＝相手が攻撃した半回数×3（コールド・サヨナラは以下）
- **記録**: 安打の内訳（長打≦安打≦打数≦打席・三振≦打数）・打順 1〜9・投手の球数合計＝総投球数・負の値が無い
- **試合の終わり**: 回数が上限を超えない・上限前に同点で終わらない・ログの回が戻らない
- **リエントリー禁止**: 退いた選手（背番号＋名前）が交代ログ・継投ログで後から入らない（控えとの交代と DH の登板だけが「退場」。投野交代・コンバートは元の投手が守備に残る。空いた守備に就いた選手も「入った」と数え、2本のログは起きた順に並べる＝代打で退いた投手が守備へ戻るのを見つける・issue #2477）
- **編成**（`CheckLineup`・1打席ごとに見る）: 打順9人・同じ選手が2枠に居ない・非 DH は投〜右の9位置が1人ずつ・DH 制は指名打者1枠＋投手以外の8位置で投手は打順外
- **決定論**: 同じシードを2回解いて結果が同じ（`Canonical`）／1球ずつ進める経路（`MatchProgression.AdvancePitch`）と一括（`GameEngine.Play`）で結果が同じ
- **終わらない**: 投球窓 6万・打席 4000 を超えたら `non-termination`。ケース全体は 30 秒（全国は 180 秒）で `timeout`（背景スレッドで走らせて見切る。CameraPlan の無限ループの前例）

**前提**: `Player` は値等価の record で、試合の集計は選手の値で引く。**同じチームの選手は名前・背番号が1人ずつ違う**こと
（全員が同じ名前・同じ能力・背番号 0 だと別人が1人に潰れてボックススコアが狂う。実ゲームの校内は背番号が一意なので起きない）。モンキーのチーム編成はこの前提で作る。

## 4. 試合ファズ（M1）

- **条件の振り方**（`MonkeyMatch.Derive`）: 規定回 7/9・延長上限・コールド・タイブレーク・球数上限・球場の寸法（左右中・フェンス高・屋内）・天候・DH の有無／
  能力（全員 1・全員 99・乱数・平均）・控え 0 / 9 / 少数 / 多数・球質タイプ（7型）・全球種持ち・投法・利き手・特殊能力／采配（なし・標準・敵 AI・乱数）。
  4試合に1試合は怪我と足つりを多発させる（`HurtOften`・issue #3305。強制交代の待ちで止まる・同じ選手が2か所にいる壊れ方を探す。縮小の印は `nohurt`）。
- **`RandomTacticsBrain`**: `ITacticsBrain` と `IPitchTacticsBrain` の**入口を全部**乱数で埋める（サイン・守備指示・伝令・代打・代走・守備固め・コンバート・DH 解除・継投・強制交代・毎球の強攻/待て/バント/スクイズ/盗塁/配球/ギア）。
  既定は**合法な手だけ**（走者がいなければ代走・盗塁を出さない、スクイズは三塁走者がいるときだけ、など。候補は状況が渡した控え・走者・守備枠から選ぶ）。
  判断の乱数は呼び出しごとにエンジンが渡す Fork だけから引く＝同じ試合は同じ手。`RandomMoves` で手の種類ごとに切れる（縮小に使う）。

## 5. 不正な手（M2）

`illegal` ケースは `RandomTacticsBrain` が 30% の確率で不正な手を返す（名簿外の選手・今出ている選手・退いた選手での代打/代走/継投、同じ枠どうし・範囲外の枠の入替、投手・指名打者の位置への DH 解除など）。
さらに `MatchProgression` へ直接撃った試合（`RunStepwise(pokeIllegalApi: true)`。DH の登板・解除・コンバート継投を含む）の結果も `MatchInvariants.Check` に掛け、崩れは `illegal-effect:poke:<名前>`（観察）で残す（#3321）。
さらに各打席の後に `MatchProgression` の公開 API へ不正な手を直接撃つ（幽霊で代打・範囲外の枠の割り当て・伝令の呼びすぎなど）。

**不正な手を受けた engine がどう振る舞うべきか（無視する／例外を投げる）は未決＝OPEN-QUESTIONS Q76。実装で決めず、決まるまで「観察」として記録するだけ**（CI は赤にしない）:

- 例外が出た（`illegal-exception:`／`exception:`）・不正な手が受理された（`illegal-accepted:`）・受理の結果として不変条件が破れた（`illegal-effect:`）→ **観察**
- 不正な手があっても、終わらない・決定論が崩れる・1球ずつ vs 一括が食い違うは**不具合**（どちらの方針でも起きてはいけない）

同じ署名が match の不具合と illegal の観察の両方で出たら、**まとめ全体を不具合とし**、代表のケース（縮小の元）も不具合の中でシードが最小のものを選ぶ（issue #2947）。

現状（2026-12-05）は不正な手がすべて無視されている（観察は0件）。方針が決まったら、観察を不具合へ昇格させる。

## 6. セーブの破壊（M3）

正常なセーブ（自校ロスター3学年＋全国の数校のロスター）を JSON の木で変異させる: 切り詰め・キーの削除・型の差し替え・極端な数値・版の書き換え・null 注入・ゴミの挿入・配列要素の複製（1ケース 1〜3 個）。判定:

- `SaveCodec.TryDeserialize` は壊れた入力でも**例外で落ちない**（契約）。`PeekHeader` も同じ
- 読めなかったときは理由が空でない
- 読めたセーブは 書き出し→読み込み→書き出し で**同じに戻る**（素材そのものも毎ケース確かめる）

## 7. 全国・キャリア（M4）

`NationEngine` を数年回し、校 ID の重複なし・各年の優勝校が全国に居る・ティア合計＝校数。任意の参加校（1・2・3・16・乱数）で `TournamentEngine` の勝ち残り戦が成立（試合数＝参加校−1・優勝校は参加校の中・勝ち数が回戦数を超えない）。
ロスターの年送り（`NationRosters.AdvanceYearAll`）で校内の選手 ID が重複せず学年が 1〜3・その年のチームで1試合が §3 を守る。`SeasonEngine`（キャリア）の部員数が0にならない。

## 8. 縮小・まとめ・コーパス（M5）

- **縮小**（`MonkeyRunner.Shrink`）: 失敗したケースに**単純化の印**を1つずつ足して再実行し、同じ署名の失敗が残れば採る。試合は「DH なし・標準球場・天候なし・球数上限なし・タイブレーク/コールドなし・9回制・平均能力・標準の投手・乱数采配を無指示に・手の種類を1つずつ切る・活発さ 0.15・控え 0」、
  セーブは変異を減らす（`keep=`）、全国は年数（`y=`）と段を減らす。印が多く付いているほど「その条件は不要だった」＝**印が付いていない条件が再現の要**。
- **時間切れ（署名 `timeout`＝終わらないケース）は縮小しない**（issue #2681）。縮小は印ごとに時間切れ分を待ち、放置スレッドを1本ずつ増やすため。元のケースがそのまま再現コマンドになり、再現の再実行もしない（説明は最初の実行のものを使う）。
- **まとめ**: 署名（不変条件の名前、または `exception:<型>@<engine 側の最上位フレーム>`）が同じ不具合を1つにして、件数・最小のケース・再現コマンドを出す。`out/` に Markdown と JSON。
- **コーパス**（`engine/KokoSim.Engine.Tests/Monkey/monkey-corpus.txt`）: 見つけたケースを1行足すと PR のスモークが毎回回す＝回帰テストになる。
  **`known #<issue>` 付きは「いま壊れている既知の不具合」**で、直ったのに残っていると赤になる（`known_defects` と同じ流儀＝外し忘れ防止）。
  不変条件の誤検出で一度赤になった形も回帰として残してある（検査を厳しくしすぎて壊れ方を見逃さないため）。

## 9. CI

- **PR（`fast` ジョブ）**: `MonkeySmokeTests`（Heavy ではない通常のテスト）が**固定シード群とコーパスだけ**を回す＝乱数を毎回変えるとフレークになるので PR では固定。
  追加の所要は並列で約10秒（日常ループ内・CI は 4 コアで +20〜30 秒の目安）。
- **毎日（nightly）**: `MonkeyNightlyTests`（`Category=Heavy`）が、シードを日付（UTC の yyyyMMdd）から決めて回す。`GITHUB_EVENT_NAME=schedule`（毎日 03:00 JST の全 Heavy）では約8分、PR・手元では30秒（`MONKEY_MINUTES` で上書き）。
  **持ち時間はコーパスを回し終えてから数える**（コーパスの時間は持ち時間の外）。さらに先頭のケース（番号 0）だけは持ち時間を見ずに必ず回す＝混んだ CI でコーパスに時間を食われても乱打が 0 件で赤にならない（issue #2117）。ケースの中身は番号で決まるので、同じシードなら同じケース列のまま。
  Heavy だが、CI のシャード `frequency-monkey`（`filter: "Category=Heavy&(…TotalBaseballFrequencyTests|…UmpireEdgeNeutralTests|…Monkey.MonkeyNightlyTests)"`・#2174）で、全員野球の頻度・球審の際どい球のテストと同居して回し、`rest` の否定フィルタでも外してある（`rest` の時間を延ばさないため。網羅性は `tools/check-heavy-shards.sh` が検証）。
  赤なら既存の `notify-nightly` が Issue を立てる。失敗メッセージにレポート（最小の再現コマンド `monkey --replay mk1:...`）が出る。

  **未了（オーナーが ci.yml へ足す想定。夜間エージェントは `.github/workflows/**` をコミットしない決まり）**: Issue の**本文**に再現コマンドを入れる。`notify-nightly` は今「毎日の全 Heavy が main で赤」と run の URL だけを書く。
  ログの `monkey --replay` を拾って本文に入れるステップを足すか、専用ジョブ（`dotnet run --project engine/KokoSim.Balance -c Release -- monkey --seed $(date -u +%Y%m%d) --minutes 8 --corpus engine/KokoSim.Engine.Tests/Monkey/monkey-corpus.txt --report out/monkey.md`、失敗時に `out/monkey.md` から Issue を起票）へ切り出す。

## 10. 範囲外（後続）

- **週送りの流れ**（練習・怪我・イベント・スカウト・購入・転任・大会入り）は Unity 側（`HomeState.AdvanceWeek`・`GameSession`・static）で、今の CI では回せない。
  Unity CI のライセンス Secret の登録、または週送りの進行部分の engine への移設のどちらかが要る＝この issue が終わってから別に判断する。
- Unity エディタの UI モンキー（画面の要素を乱打する層）と、スクショを見ながら操作する探索型は別 issue。

## 11. 実装中に分かったこと

- 検査の誤検出を2つ直した（どちらも engine の不具合ではなく検査の理解不足）: 打席ログの得点（上記 §3・暴投の得点と未決着の打席）、リエントリー（投野交代は元の投手が残る）。
  どちらもコーパスに残してある。
- 約6000ケース（シード 42・777・2024）の乱打で、engine の不具合は見つかっていない。

## 12. バントの乱打（`BuntStressTests`）

バントはふつうの試合で出る回数が少なく、不具合が見つかりにくい。そこで両校に毎球バント系のサイン
（送りバント・セーフティ・スクイズ）を出させ、2アウトや2ストライクも含むあらゆる場面で転がす。
M1 の乱打が見るのは得点とアウトの数だけなので、こちらは記録・文字・動きのデータまで見る。

- `RandomBunts_KeepRulesRecordsAndMotionConsistent` … 300試合。ルールと記録（R）・球（B）・野手（F）・走者（N）・
  判定（J・S）・時間（D）・結果の文字（T）・個人成績の表との突き合わせ（X）
- `RandomBuntsByHand_KeepMidAtBatPlaysConsistent` … 300試合。1球ずつサインを予約する道筋で、
  打席の途中のプレー（挟殺・盗塁・暴投・振り逃げ）も見る
- `Checks_CatchDeliberatelyBrokenPlays` … 正しいプレーをわざと壊し、主な項目が鳴ることを確かめる

いま分かっている不具合は `Known` に項目名で載せ、赤にしない。直ったのに載ったままだと赤になるので、直した PR で外す。

2026-12-31 の最初の調べ（1500試合）で見つかった不具合は #3532・#3533・#3538・#3539。
3D の絵（体の跳び・バットと球の位置）はここでは見ていない（別に測って見つけた分は #3534〜#3537）。
