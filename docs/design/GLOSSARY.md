# 用語集（日本語 → コード名）

コードで使う名前の対訳と、その用語の決まり。新しい対訳が必要になったら、この表に足してから使う。
長いので、全部読まずに `grep` で要る行だけ引く。

| 日本語 | コード名 | 備考 |
|---|---|---|
| ミート / パワー / 弾道 | Contact / Power / LaunchTendency | |
| 選球眼 / 走力 / 肩 | Discipline / Speed / ArmStrength | |
| 守備 / 捕球 | Fielding / Catching | Fieldingは反応・判断 |
| お見合い（2人とも捕れるフライを譲り合って落とす） | FlyMixup | 安打になる（失策ではない）。設計書14 P3-17 |
| 内野に落ちた打球（捕れなかったフライ・ライナーを内野手が拾う） | DroppedInInfield | ゴロと同じに投げて競走する。`IsFly`（空中で捕った）は立てない。設計書12 §2.4c |
| インフィールドフライ | InfieldFly | 0・1アウトの一二塁か満塁。落ちても打者アウト・走者は押し出されない。設計書14 P3-18 |
| 球速 / コントロール / スタミナ | Velocity / Control / Stamina | |
| キレ（球種ランク） | PitchRank | 変化球の有効軸（Sharpness→rpm→変化量）。変化球練習(BreakingBall)の主効果。ストレートでは未使用 |
| 球威（ストレートホップ） | Stuff | ストレートの有効軸（Power→rpm→ホップ量）。球速練習(VelocityTraining)の副効果。変化球では未使用（Issue #274 で新設）。**見えない能力**＝画面に値・ランクを出さず、回転数(rpm)を選手分析の［投球］（E2・F5）で読ませる（#1976） |
| 手元の落ち | LateDrop（`PitchDeception.LateDropM`） | ストレートに近い速さのまま、横に逃げずに縦に大きく沈む量[m]。空振りを増やし、当たっても打球を弱くする（フォークを決め球にする・issue #3255）。球種の名前は読まず、ストレートからの外れと飛翔時間の差で決まる |
| 球質タイプ | PitcherArchetype(Power/Finesse/SoftToss/Balanced/Flamethrower/Pinpoint/BreakingBallArtist) | 本格派/技巧派/軟投派/バランス型＋尖った型の剛腕/精密機械/変化球の魔術師（各3%・issue #908）。実戦の失点が型によらず揃うよう球速・制球・キレの配分だけ振り替える（`data/coefficients.yaml` の `roster: archetype_*`）。投手を比べるときは型の影響を外した地力の合計（`PitcherArchetypes.StrengthSum`）を使う。自校の選手も型と当てた割合（wRole）を `DevelopingPlayer.Archetype`／`ArchetypeWeight` に残し、割合ぶんだけ差し引く（#2535・旧セーブは型なし＝差し引かない） |
| 足の上げ方 | BatterLegLift(Normal/High/Slide) | 打者が踏み出すときの前足の形: 普通／高く上げる／すり足。見た目だけの個性で、試合の結果には使わない。打者のタイプに寄せて入部時に決まり、卒業まで変わらない（`BatterLegLifts`・design-18 §4.5-㊲）。自校は `DevelopingPlayer.LegLift`、相手校は打者の型と選手IDから引く |
| 打者の構え | BatterStanceKind（決め方は BatterStances） | 打席で構えたときの形: ふつう Standard／投手へ向ける PointOverHead（頭の上）・PointInFront（体の前）／オープン Open／肩にかつぐ OnShoulder／神主打法 Kannushi／高く HighHands／低く Crouch／クローズド Closed／つま先立ち TipToe／がに股 KneesOut。見た目だけの個性で、試合の結果には使わない。名前から決まる（設計書18 §4.5-㊼） |
| トップへの入り方 | BatterLoadKind(Standard/Hitch/Quiet/HighLift/Loop/Wrap) | 足を上げるときの手とバットの動き: いまの動き／一度下げて引き上げる（ヒッチ）／ほとんど動かさない／高く振りかぶる／先をぐるっと回す／頭の後ろへ深く入れる。構えとセットで決まる（設計書18 §4.5-㊽） |
| 体つき | BodyBuild（0＝細身 Slender〜1＝がっしり Solid） | 試合の画面の選手の体の太さ。いまのパワーで決まる。見た目だけで、試合の結果には使わない（設計書18 §3.5.1c） |
| 投手総合 | PitcherComposite | 球速.40/制球.25/スタミナ.15/キレ.20（TeamStrengthCoefficients）。球速を最大要素にしつつ、他3つの合計(0.60)が球速(0.40)を上回る＝**球速単独では決まらない** |
| 投手役の導出 | PitcherRoleResolver.LeansPitcher | **選手は「投手である」属性を持たない**（design-01 §1.1a・#366）。投手適性>最良守備適性（＋供給バイアス）で毎回導出する。判定式はこのクラスにしか置かない |
| 投手寄せ重み / 投手らしさ | PitcherWeight(w) / RoleWeight(wRole) | w＝**バイアス無し**・能力の配分（打撃⇔投球）用。wRole＝**バイアス込み**で判定境界が0.5・持ち物（変化球本数・球質タイプ・投法）用。混ぜると全野手の打撃が下がり帯が動く |
| 性格の4軸 | Leadership / Receptiveness / Diligence / Selflessness | 統率傾向（既存）/素直さ/勤勉さ/試合での姿勢（献身⇔目立ちたがり）。1〜99・50が中立。性格タイプ（16）は軸から導出するラベル（設計書23 §1） |
| バッテリーの相性 | BatteryChemistry（出発点 S0／積み重ね B） | 投手×捕手。性格から決まる出発点＋公式戦で組んだイニングで育つ。効きは捕手リードの効き・動揺からの立ち直り・ピンチの制球（設計書23 §2） |
| 結束（画面の表示名は「チーム状態」＝言葉5段） | Cohesion（土台 U0／上下 ΔU） | 学校ごとの0〜100。画面には「チーム状態」としてトップバー等に言葉で出す（`ChemistryDisplay.TeamStateWord`・issue #1600）。部員の性格の顔ぶれ＋合宿・不和イベント。効き先は設計書23 §3.4 の表のとおり（動揺・伝令・失策の連鎖・練習の伸び・イベントの起きやすさ・士気）。チームの勢い（#863）とは別物（設計書23 §3） |
| 精神力 | Mental | 選手の疲労概念・練習強度は廃止（2026-07-17）。投手スタミナ（試合内球数消耗＝PitchingFatigue）は別概念で存続 |
| 才能上限 / 成長タイプ | PotentialCap / GrowthType(Early/Standard/Late) | 隠しパラメータ。才能上限の画面での呼び名は「将来性」（`HiddenParameters.PotentialLabel`） |
| 見極め | Insight | 隠しパラメータの推定精度 |
| 名声 / 信頼度 | Fame / Trust | 監督メタの二軸 |
| 部費 | Manager.Funds | **財布は1つ**（design-04 §1.4・issue #1082 で施設基金を統合）。学校予算・信頼度ぶん・学校の設備投資・後援会/OB寄付・甲子園/全国優勝の一時金が入り、施設・道具・備品・合宿・年契約・遠征すべてに使う。転任では3割だけ持ち越す |
| 買えるものの区分 | PurchaseKind(Facility/Equipment/Gear) | 施設（Lv1-3）／練習道具（効果小・大の2段）／備品（買い切り）。どれも部費から払う |
| 年契約 | ContractCatalog / ContractSet / ContractEffects | スカウト網・遠征・専門コーチ（design-04 §1.4a）。買い切りの施設と違い**効果が累積せず**「いまの段」だけが効き、年額を毎年部費から払い、段を0へ戻せば解約できる。既定はスカウト網Lv1＝従来の `ScoutCost` と同額・同効果 |
| 部費の決算 | YearSettlement | 3月の総括で部費に足し引きした額の内訳（表示用の写し）。年度のまとめの画面に出す（design-04 §1.1b・issue #3571） |
| 年度のまとめ | YearSummaryService / ManagerYearLog | 3月に、監督の1年分の成長と部費の決算を1枚で見せる画面（design-06 §3.10d）。年度の始めの値とその年のイベントは ManagerYearLog が控える |
| 大敗の振り返り | BlowoutReview / BigLossStory | 大敗した試合の記録から、いちばん悪かった分野と会話の文を作る（design-04 §1.1b） |
| 会話の大事な言葉 | EventTalkWords / TalkWord | 会話の文のうち色を付ける言葉（人の名前・数字・学校と大会）。差し込み語から決める（design-06 §3.10・issue #3573） |
| 訪問の手応え | VisitResponse(Cold/Lukewarm/Warm/Eager) | スカウト候補を訪問した時点の成功率を4段に丸めた感触。入部の見込み（%）は出さず、これだけを返す（設計書04 §2.4） |
| 入部の条件（約束） | ScoutPromiseKind / ScoutPromiseStatus(Active/Kept/Broken) / ScoutPromises | 訪問のときたまに候補が出す条件（レギュラー確約・4番確約・連投させない等12種）。約束すると口説きやすくなり、入部後は本人が持つ（`DevelopingPlayer.Promise`）。公式戦で破ると信頼度と名声が下がる（設計書04 §2.4）。判定は `ScoutPromiseJudge`、采配AIに守らせる除外は `Team.PromiseGuard`（`MatchPromiseGuard`・自校の公式戦だけ・null＝従来どおり） |
| 練習分野 / 練習道具 | TrainingField(Batting/Defense/BaseRunning/Pitching) / EquipmentBonus | 施設の効率係数が全メニュー一律なのに対し、道具は**振っているメニューの分野にだけ**効く。メニュー→分野の写像は `TrainingFields` が単一ソース |
| 指導力（打撃/投手/守備走塁） | Coaching.Batting/.Pitching/.Defense | |
| 育成眼 / 采配 | TalentEye / TacticalSense | |
| 強さティア | Tier (G..S) | 学校属性 |
| プレッシャー指数 | PressureIndex | 設計書02 §3。PressureModel が算出 |
| 自動スタート | FullCountStart | 2アウト・フルカウントで、詰まっている走者が指示なしで投球と同時に走る（設計書12 §4.7.3・issue #3567） |
| 攻撃サイン | OffensiveSign | 強攻/待て/バント/セーフティバント/スクイズ/盗塁/エンドラン（設計書09 §1。バスターは作らない＝2026-11-23 オーナー判断） |
| ゴロゴー | ContactPlay | 内野ゴロなら三塁走者が必ずホームへ走る指示。その打席の間だけ続く（設計書09 §1・設計書12 §4.7.2） |
| 狙い球 | PitchSit | 「直球狙え」「変化球狙え」。何を待つかの指示。その打席の間だけ続き、2ストライクで消える（設計書09 §1.1b） |
| カウントの癖 | CountStraightShift | カウントによるストレートの割合のずれ（設計書02 §2.1b） |
| 打撃姿勢 | BattingApproach | 積極的に/待球策/転がせ/長打狙い。サインと違い**解除するまで続く構え**。効果は実効能力の倍率とスイング頻度の倍率だけ（設計書09 §1.1） |
| 守備指示 / 配球方針 | DefensiveTactics / PitchPolicy | 陣形は初期守備位置へ反映（設計書09 §2） |
| 申告敬遠 / ウエスト / バントシフト | IntentionalWalk / Pitchout / BuntShift | 守備のサイン2つ（敬遠＝その打席・ウエスト＝1球）と構え（設計書09 §1.2・issue #1473） |
| 采配の入口 | ITacticsBrain | プレイヤー・委任・敵AI共通（設計書09/11） |
| 伝令 | Timeout (Offense/Defense) | 攻守各3回・延長は回の頭で各1回に置き直す（積み増しではない。設計書09 §3） |
| 動揺 | Rattled | 連続出塁で発生、伝令・継投・イニング跨ぎで解除 |
| 主将 / 統率傾向 | Captain / Leadership | 統率力 = Leadership×Mental/100（設計書09 §8） |
| 指名打者 / タイブレーク | DhSlot＋StartingPitcher / TieBreakEnabled | 現代ルールトグル（設計書09 §6-7） |
| 選手交代 / 控え | Substitution(PinchHit/PinchRun/DefensiveSub/ReleaseDh) / Team.Bench | リエントリー禁止。TeamStateが可変ラインナップ保持（設計書09 §6, C-1） |
| 特殊能力 / 隠しスキル | Skill / SkillSet(Visible/Hidden) | 有無フラグ制（設計書10）。data/skills.yaml＋coefficients.yaml skills: |
| 敵AI / 三層プロファイル | AiTacticsBrain / AiProfile(TacticalSense/TierRank/Style) | 設計書11。ITacticsBrain実装で共通采配を流用 |
| 校風 | SchoolStyle | 機動力/強打待球/守り勝つ/全員/豪腕依存/型なし（設計書11 §3） |
| 投手陣の型 | PitchingStaffType | ワンマン OneMan/ふつう Standard/2枚看板 TwinAces/層が厚い Deep。相手校だけ（設計書05 §2.3） |
| 大会フォーマット | PrefFormat / StageFormat(StageType) | knockout/round_robin/group_split（設計書05 §1.5, data/pref-formats/） |
| 地区大会枠 / センバツ選考 | RegionalFormat / SenbatsuSelection | 隔年・開催県+1・神宮枠（設計書05 §1.5/§4） |
| 現代ルール | ModernRules | DH/タイブレーク/球数制限の年代連動トグル（設計書05 §1.3） |
| 県内地区 | School.DistrictId | 地理固定割の添字（設計書05 §2.2） |
| 球場 / 球場格 | Stadium / StadiumTier(Municipal/Prefectural/National) | data/stadiums.yaml。寸法→FieldGeometry（設計書13） |
| 観客の入り | CrowdTurnout(Sparse/Half/Full) / CrowdTurnouts.For | 表示専用（issue #705）。大会と回戦から3段で決め、3Dスタンドの観客層 `crowd_0..2` の表示数になる |
| 両翼 / 中堅 / フェンス高 | LeftFenceM＋RightFenceM / CenterFenceM / FenceHeightM | 左右非対称対応。本塁打判定に直結（設計書13 §2） |
| 怪物 | Phenom | 才能外れ値の隠しフラグ。一芸特化型/総合型（OPEN-QUESTIONS Q20, design-04 §2） |
| 怪我の種類（傷病名） | InjuryType | 捻挫/肉離れ/骨折/打撲/靭帯損傷/疲労性炎症。定義は `data/injuries.yaml`（InjuryCatalog）。抽選は種類→部位→段階の順（design-03 §3.5） |
| 受傷の場面 | InjuryScene | 週次/死球/本塁クロスプレー/フェンス激突/スライディング/投球過多。試合中判定は Fork した専用ストリームで引き怪我が起きない試合の結果に影響させない |
| 足つり | Cramp（MatchAilmentKind.Cramp） | 夏の暑い試合の後半だけの、試合中だけの状態。全治は付かない。`InjuryType` に混ぜない。1回目は走力と球速が少し落ち、同じ試合で2回目は強制交代（design-03 §3.5） |
| 強制交代 | ForcedSub | 怪我（中度以上）・2回目の足つりで、次のプレーの前に必ず代えること（design-09 §6.4）。球数制限の強制交代は ForcedPitcherChange |
| 痛みを押して残る | PlayThrough（MatchAilmentOutcome.PlaysThrough） | 強制交代なのに出せる控えがいないとき。能力が大きく落ち、怪我なら試合後の全治が延びる |
| 練習試合の目的／相手選び／前回の対戦／相手の注目選手 | PracticeAim / PracticeOpponentPicker / OpponentMeeting(s) / OpponentKeyPlayers | 目的のタブごとに合う相手を8校選ぶ（設計書06 §3.3c） |
| 横っ飛び（内野手） | InfieldDive（None / Kneel / GetUp） | グラブの側へ飛んで捕る。Kneel＝ひざ立ちのまま投げる・GetUp＝起き上がって投げる（設計書12・18 §4.5-63）。逆シングルの側は滑り込み |
| 練習試合のAチーム／Bチーム | PracticeTeam.A / PracticeTeam.B | Aはベンチ入りだけ・Bは部員全員から組む（設計書06 §3.3c）。公式戦はいつもA |
| 注目試合の再生データ | MatchReplayRecord / MatchReplayBook / MatchReplayer / MatchReplayVersion / NotableReason | 試合の中身でなく解き直す入力（開始乱数状態・出場メンバーと能力・試合設定・采配の決定列）だけを残す（設計書05 §1.4・issue #1580）。自校の全試合＋自県ティアB以上＋甲子園。自校の公式戦＝全履歴・自校の練習試合＝今年度だけ・他校＝直近2年。版が違えば再生できないので捨てる |
| 1球トレース / 観測の出口 | PitchTrace / IDebugTraceSink | 設計書17。`GameContext.CaptureTrace`＋`TraceSink` の両方が揃った時だけ走る観測データ（既定オフ・帯不変） |
| 再現トークン | ReproToken | `k1:<rngState>:<pa>:<pitch>:<fixtureFp>`。指紋不一致は警告して再生しない（設計書17 §3.3） |
| 場面ジャンプ / 強制発動 | ScenarioStart / ForcedOutcome | デバッグ注入。`GameResult.ScenarioId` / `HasForcedOutcomes` が立った試合は digest・統計から除外（設計書17 §3.4/§6.1） |
| デバッグ橋渡し | DebugBridge | MCP `execute_code`（C#6）から叩く static＋JSON文字列のみのAPI（設計書17 §7） |
| 新入部員のお披露目 | FreshmanShowcase（View / Plan）・freshman_showcase | 4月の入学式の会話に続く全画面の演出（「はじめから」の日は出ない）。名簿が出て、1人ずつ能力を開く（設計書06 §3.10a）。選手ごとの差は付けない |
| 投球フォーム / 土台 / テンポ | PitchingForm / Sidearm（false＝上手投げ） / PitchingFormPart.Tempo | 収録した投げ方からの「ずれ」をキーで持つデータ。開発用の投球フォームエディター（PitchingFormEditorWindow）で作る（設計書18 §4.6）。投法（オーバー・サイド）は能力側の属性 PitcherStyle で別物 |
| 赴任イベント / チュートリアル | Tutorial（arrival_new_school / arrival_transfer）/ TutorialScene・TutorialProgress | マネージャーが出迎え・場面ごとに1回だけ進め方を教える。「はじめから」だけ・スキップ可・「もう説明はいらない」で以降出ない。進み具合はセーブ v42（design-04 §3.4・issue #1496） |
| 打席・投球・打球・走塁・守備の記録 | PlateAppearanceEvent / PitchEvent / BattedBallEvent / BaseRunningEvent / FieldingEvent | 設計書24 §9（実装済み・engine/KokoSim.Engine/Analytics/Events）。自校の試合だけ残す分析用の記録。1試合ぶん＝GameEventLog、保管＝AnalyticsEventStore。判定（Barrel 等）は持たず閾値から毎回出す |
| 指標の定義 / 指標の値 | MetricCatalog / MetricValue | 設計書24（実装済み・engine/KokoSim.Engine/Analytics/Metrics）。計算は MetricCalculator が単一ソース＝画面に式を書かない。値は分子・分母・状態（正常／サンプル不足／なし）と組で返す |
| 切り口 | Split | 設計書24 §8（実装済み・engine/KokoSim.Engine/Analytics/Splits）。打席・球を数えるか落とすかの条件（対左・得点圏・対強豪など） |
| 指標×切り口のキー | MetricKeys（`PC7@G16`） | 設計書24 §8.3。切り口で絞った指標を能力の掃引の主指標（yaml の `metrics:`）に書く書き方。球で切る切り口（G14〜G19）は決着した球で打席を数える |
| 満初速 | MaxExitVelocity | パワーで決まる打球初速の上限（`ContactModel` の maxExitKmh）。Hard／Med／Soft は初速÷満初速で切る（設計書24 §3） |
| 能力の台帳 / 見える・見えない | AbilityCatalog・AbilityDefinition / AbilityVisibility(Shown/Hidden) | 設計書25。能力1つ＝1行の単一ソース。掃引・期待（yaml）・トレース・設計書25 §4 がここの Id で繋がる。載せ忘れは日常ループで赤 |
| 隠し能力の定義表 / 値の入れ物 | HiddenTraitCatalog・HiddenTraitDefinition / HiddenTraits（Player.Hidden ほか） | 設計書25 §2.7・親 #2043。隠し能力1つ＝1行で、生成・セーブ（版数を上げず読み込みで欠けた行を埋める）・写し・指紋・台帳が表から回る。持っていない能力は平均の値で読む。書き換えは `Player.WithHidden`（投手能力の写しと揃える） |
| 能力×指標の表 / 指標の期待 / 組み合わせの掃引 / 極端な値 | AbilityMetricMatrix / MetricExpectation / AbilityPairSweep / AbilityExtremes | 設計書25（段階2・3・5で実装済み）。`ability-sweep --metrics`／`--pairs`／`--extremes` の出力・yaml の `metrics:`・`pairs:`・`extremes:`。極端な値は台帳の `ExtremeLow`／`ExtremeHigh`（Lv は表示1／99） |
| 読み取りやすさの表 | AbilityReadability | 設計書25 段階6（実装済み）。`ability-readability` の出力。能力ごとに主指標が何個の分母・何年で読めるか（差10・±10）とほかの能力との混ざり。測るだけで、何を隠すかはオーナーが決める |
| モンキーテスト / 不変条件の検査 / 乱数采配 | MonkeyCase（mk1 トークン）・MatchInvariants・RandomTacticsBrain | 設計書26。`monkey` の出力。ケース＝種類＋シード＋縮小の印、検査は engine（Debugging/）にあり Unity の UI モンキーからも呼べる。不正な手への反応は未決（OPEN-QUESTIONS Q76）＝観察として記録するだけ |
