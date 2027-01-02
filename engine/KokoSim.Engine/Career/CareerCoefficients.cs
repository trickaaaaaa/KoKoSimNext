using System.Collections.Generic;
namespace KokoSim.Engine.Career;

/// <summary>監督キャリアの係数（設計書04 §1, YAML駆動）。</summary>
public sealed record CareerCoefficients
{
    // ブラウザ版（IL2CPP→Emscripten）は record の自動生成 GetHashCode（全プロパティを1式でつなぐ）が
    // 括弧の入れ子が256段を超えるとコンパイルできない（プロパティ約85個が上限）。自分で書いて自動生成を止める。
    // 等しい値は同じ型＝同じハッシュになるので Equals との約束は守れる（係数を辞書のキーには使っていない）。
    // LargeRecordHashCodeTests が見張る（合宿費の割合を足した issue #2294 で60個を超えた）。
    public override int GetHashCode() => GetType().GetHashCode();

    // --- 指導力の成長（采配経験, 設計書04 §1.1） ---
    public double CoachingGrowthPerYear { get; init; } = 3.0;
    public double CoachingGrowthPerWin { get; init; } = 0.4;
    /// <summary>甲子園・センバツの勝ち1つごとの上乗せ（大舞台ほど経験が大きい・設計書04 §1.1）。<see cref="CoachingGrowthPerWin"/> に足す。</summary>
    public double CoachingGrowthPerNationalStageWin { get; init; } = 0.3;
    /// <summary>金星の名声上昇（<see cref="FameUpsetModel"/>・季上限済み）1あたりの上乗せ（格上に勝つほど経験が大きい・設計書04 §1.1）。</summary>
    public double CoachingGrowthPerUpsetFame { get; init; } = 0.1;
    public double CoachingCap { get; init; } = 99.0;

    // --- 監督→学校強さ（指導力がチーム力を押し上げる） ---
    /// <summary>
    /// 監督校の強さ＝<c>N(NewSchoolStrengthMean, Sd) + (指導力−20) × これ</c>。
    /// 0.78→0.88（issue prefecture-high-rank-distribution・2026-09-05）: 全国母集団のσを 13→15 へ広げた際の追従。
    /// σを広げると県1位の強さが上がる（神奈川 80.1→85.5）のに、プレイヤー側の上限だけが世界と連動していないため、
    /// 据え置きだと 20年キャリアのセンバツ出場が 2.77→1.32回・生涯0回のキャリアが 20%→49% とキャリア難易度が
    /// 一段上がってしまう（200シード実測）。0.88 で 2.23回・28% ＝ ほぼ変更前の水準に戻る。
    /// <b>母集団の <c>NationCoefficients.StrengthSd</c> を動かしたらここも見直すこと</b>（世界とプレイヤーの相対位置を決める）。
    /// </summary>
    public double CoachingToStrength { get; init; } = 0.88;

    // --- フリー化資格（設計書04 §1.3） ---
    public int FreeKoshienThreshold { get; init; } = 1;   // 甲子園1回でフリー資格
    public double FreeFameThreshold { get; init; } = 60;  // または名声（#981: 52→40、#3629: 40→50、#3638: 50→60）

    // --- 強制転任（教員監督, 設計書04 §1.3） ---
    /// <summary>
    /// 赴任してから強制転任の対象になるまでの最低在任年数。育てたチームをすぐ手放さない、という
    /// 手触りを保証する下限（2026-08-23 ユーザー指摘で3年として追加→#3238 で5年へ。5年なら赴任後に
    /// 採った1年生のうち、卒業まで必ず見届けられる代が1つから3つに増える）。
    /// この年数未満は残留ロジスティックの抽選そのものを行わず必ず残留する。フリー化資格
    /// （<see cref="FreeKoshienThreshold"/>/<see cref="FreeFameThreshold"/>）はこの下限の対象外
    /// （実績による解放は早く起きてもプレイヤーに不利益がない）。
    /// </summary>
    public int MinTenureYears { get; init; } = 5;
    /// <summary>残留確率ロジスティックの中点となる信頼度（この信頼度で残留確率＝上限の半分）。
    /// TrustReset(50)近傍から到達可能な帯に置き、信頼を積むほど腰を据えられるようにする。</summary>
    public double RetainTrustThreshold { get; init; } = 60;
    /// <summary>残留確率ロジスティックの傾き（信頼度何点で確率が大きく動くか）。</summary>
    public double RetainTrustSpread { get; init; } = 10;
    /// <summary>高信頼時の残留確率の上限。</summary>
    public double RetainProbability { get; init; } = 0.95;

    // --- 名声（設計書04 §1.2, 全国区・持ち越し） ---
    // 2026-08-15（案2）: 甲22/勝1.5/減衰0.92 → 甲30/勝4.0/減衰0.80。旧値は時定数 1/(1−0.92)=12.5年で
    // 「勝っても名声が動かない」（年2勝で5年目12・10年目21）。新値は時定数5年・定常＝勝数×20（旧18.75と同等）で
    // 上がりも下がりも速い（100→年1勝で6年後41）。全国優勝（夏の甲子園で優勝した年）は実ゲームでも発火し、名声 FameNationalChampion と一時金が入る。
    public double FameKoshienAppearance { get; init; } = 30.0;
    public double FameNationalChampion { get; init; } = 45.0;
    public double FamePerWin { get; init; } = 4.0;
    /// <summary>
    /// 春季大会（地区予選・県大会・地区大会）の1勝で得る名声の倍率（<see cref="FamePerWin"/> に掛ける・issue #1820）。
    /// 1.0 だと春に出るだけで名声が伸び続ける（出場と辞退の差が5年で +7.9。0.5 で +3.0・設計書05 春季 §9.4）。センバツは春季大会ではない＝割り引かない。
    /// </summary>
    public double FameSpringWinFactor { get; init; } = 0.5;
    // 大会の順位の名声（issue #3524・2026-12-31 オーナー決定）。並びは {ベスト8, ベスト4, 準優勝, 優勝}。相手の強さに関係なく、
    // 大会が終わったその場で入る＝年度末の逓減・年間上限（FameGainCeiling / FameSeasonRiseCap）は通さない（TournamentPlacingFame）。
    /// <summary>夏の県大会の順位の名声。</summary>
    public IReadOnlyList<double> FamePlacingSummer { get; init; } = new[] { 2.0, 3.0, 4.0, 6.0 };
    /// <summary>秋の県大会の順位の名声。</summary>
    public IReadOnlyList<double> FamePlacingAutumn { get; init; } = new[] { 1.0, 2.0, 3.0, 4.0 };
    /// <summary>春の県大会の順位の名声。</summary>
    public IReadOnlyList<double> FamePlacingSpring { get; init; } = new[] { 1.0, 1.0, 2.0, 3.0 };
    /// <summary>地区大会（秋・春）と神宮大会の順位の名声。</summary>
    public IReadOnlyList<double> FamePlacingRegional { get; init; } = new[] { 2.0, 3.0, 4.0, 6.0 };
    /// <summary>甲子園・センバツの順位の名声。</summary>
    public IReadOnlyList<double> FamePlacingKoshien { get; init; } = new[] { 4.0, 6.0, 8.0, 10.0 };
    public double FameDecay { get; init; } = 0.80;

    // 2026-08-26（案C+D）: 上の加算だけだと ①名声のレンジが強さ60台で使い切られ（定常＝勝数×20 で、
    // 実ゲームの年間公式戦勝数は強さ65で約5勝＝定常99＝S に張り付く）②県大会を制した年は名声がいくつでも
    // 1年で S へ飛ぶ（13.4勝×4.0＋甲子園30＋番狂わせ8＝+91.7）。等級は10点刻みなので「F→D→急にA」に見える。
    // 「公式戦勝数」の中身が sim（夏の県大会＋甲子園だけ）と実ゲーム（秋の県・地区も数える）で約2倍ずれている
    // のが原因だが、勝数の数え方は変えずに**上げ方の形**で寝かせる（out/issues-pending/fame-rises-too-fast.md）。
    /// <summary>
    /// 逓減の基準となる名声の上限（案C）。<b>上昇側だけ</b>に <c>(1 − 名声/この値)</c> を掛け、
    /// 上限に近いほど上がりにくくする。定常値が <c>110g/(22+g)</c>（g＝年間の上昇量）になり
    /// 100 に張り付かない＝A・S は甲子園を積み重ねた監督のために空いたままになる。
    /// 下降側（取りこぼしの負デルタ）には掛けない（名声が高いほど負けの罰が軽くなるのは逆）。
    /// </summary>
    public double FameGainCeiling { get; init; } = 110.0;
    /// <summary>
    /// 1年に上がれる名声の上限（案D）。逓減（<see cref="FameGainCeiling"/>）だけでは県制覇の年に
    /// 2段飛ぶ（52→86）ので、<b>正味の上昇量</b>をここで頭打ちにする。下降側には効かない
    /// （＝勝てなくなった王朝は従来どおり一世代で崩れる）。等級の帯幅が10なので +12＝1年で1段強。
    /// </summary>
    public double FameSeasonRiseCap { get; init; } = 12.0;

    // 2026-11-10（issue #868）: 名声を「上げるより維持するのが難しい」ものにする。
    /// <summary>
    /// これを超えた名声の分には <see cref="FameDecayHigh"/> の減衰を使う（以下は <see cref="FameDecay"/>）。
    /// 名門ほど現状維持に勝ち続けなければならない。
    /// </summary>
    public double FameDecayHighThreshold { get; init; } = 60.0;
    /// <summary>名声が <see cref="FameDecayHighThreshold"/> を超えた分にかかる年間の保持率（低いほど落ちやすい）。</summary>
    public double FameDecayHigh { get; init; } = 0.70;

    // --- 番狂わせ連動の名声変動（issue #170, 設計書04 §1.2） ---
    // FamePerWin は「勝った事実」への一律加算のまま。ここは勝敗に加えて「相手との Tier 格差」だけを見る
    // 追加項で、順当な結果には効かない＝二重計上にならない（金星/取りこぼしのボーナス・ペナルティ）。
    /// <summary>格上に勝った時、Tier 格差1段あたりの名声上昇（金星）。</summary>
    public double FameUpsetWinPerTier { get; init; } = 3.0;
    /// <summary>格下に負けた時、Tier 格差1段あたりの名声低下（取りこぼし）。取りこぼしはやや重く。</summary>
    public double FameUpsetLossPerTier { get; init; } = 3.5;
    /// <summary>1ランク下に負けた時だけの基準値（issue #3181）。ランクは10点区切りで、互角に近い相手でも1段差になるため軽くする。2段以上は <see cref="FameUpsetLossPerTier"/>×格差。</summary>
    public double FameUpsetLossOneTier { get; init; } = 1.0;
    /// <summary>
    /// 取りこぼしの名声低下に掛ける倍率 <c>1 + 名声/この値</c> の分母（issue #868）。50 なら名声0で×1.0・50で×2.0・100で×3.0。
    /// 名門ほど取りこぼしが許されない。0以下で倍率なし。取りこぼしは上昇側の逓減を受けず、別枠で引く。
    /// </summary>
    public double FameUpsetLossFameScale { get; init; } = 50.0;
    /// <summary>1シーズンの金星による名声上昇の上限（頭打ち＝短期で急上昇させない）。</summary>
    public double FameUpsetSeasonCap { get; init; } = 8.0;

    // --- 信頼度（設計書04 §1.2, 校内・転任でリセット） ---
    public double TrustReset { get; init; } = 50.0;
    public double TrustPerWin { get; init; } = 2.0;
    public double TrustKoshien { get; init; } = 20.0;
    /// <summary>1勝もできない不振シーズンの信頼度低下。</summary>
    public double TrustPoorSeasonPenalty { get; init; } = 12.0;

    // --- 資金（設計書04 §1.4, 万円） ---
    public double AnnualBudgetBase { get; init; } = 80.0;
    public double BudgetPerTrust { get; init; } = 0.8;

    // --- 年間固定支出（Issue #128, 万円）。既定は data/coefficients.yaml career.* と一致（issue #402）。
    // 以前は0で「実ゲームでは合宿・スカウトが無料」だった＝校正済み費用が sim にしか効いていなかった。 ---
    /// <summary>夏合宿の費用の下限[万円]（設計書04 §4）。収入に比例した額（<see cref="SummerCampIncomeRate"/>）がこれを下回るときはこの額。</summary>
    public double SummerCampCost { get; init; } = 20.0;
    /// <summary>冬合宿の費用の下限[万円]（設計書04 §4）。</summary>
    public double WinterCampCost { get; init; } = 25.0;
    /// <summary>
    /// 夏合宿の費用の、決まって入る収入（学校予算＋信頼度ぶん＋設備投資＋後援会寄付＝<see cref="Career.CareerEngine.RegularIncome"/>）
    /// に対する割合（issue #2294・2026-12-12 オーナー決定 案C）。固定額だと中盤以降タダ同然で「合宿をするか」に重みが無かった。
    /// 夏冬合わせて収入の約23%＝どの段階でも「自由に使える額」の約15%（新任45・弱小64・中堅113・強豪147・名門209）。
    /// </summary>
    public double SummerCampIncomeRate { get; init; } = 0.10;
    /// <summary>冬合宿の費用の、決まって入る収入に対する割合（冬は長め＝夏より高い）。</summary>
    public double WinterCampIncomeRate { get; init; } = 0.13;
    /// <summary>
    /// スカウト（新入生勧誘）の年間費用[万円]（設計書04 §4, #127連動）。年契約を渡さない呼び出し
    /// （<see cref="Career.CareerEngine.ApplyResults"/> の contracts=null）の固定費で、
    /// <b>年契約カタログのスカウト網 Lv1 と同額に保つ</b>
    /// （2026-08-11 の値上げで 15 → 30、2026-11-23 issue #1299 案Bで 30 → 100。片方だけ動かすと sim と実ゲームで支出がずれる）。
    /// </summary>
    public double ScoutCost { get; init; } = 100.0;

    // --- 寄付・一時金（設計書04 §1.4, 万円）。年度末に部費へ入る（issue #1082 で施設基金を部費へ統合）。
    // 統合前の施設基金の収入をそのまま流すと道具・合宿・年契約が実質タダになるので、額は統合前の半分
    // （オーナー決定 2026-11-17・案A）。 ---
    /// <summary>
    /// 学校の設備投資[万円/年]。実績によらず毎年入る土台。名声由来の寄付を主役にするため小さく置く
    /// （名声10で寄付100万＝土台の2倍、名声100で1000万＝20倍）。
    /// </summary>
    public double SchoolInvestment { get; init; } = 50.0;
    /// <summary>後援会寄付の名声1あたりの年額[万円]（名声に比例。名声100で年1000万）。プロ入りOBの寄付は <see cref="ProDonationFirstRound"/> ほか（issue #1469）。</summary>
    public double BoosterDonationPerFame { get; init; } = 10.0;
    /// <summary>甲子園出場の年に後援会から入る一時金[万円]。</summary>
    public double KoshienYearBonus { get; init; } = 500.0;

    // --- 甲子園出場が決まった日の激励金（設計書05 §1.1a・OB/卒業生の募金） ---
    // 上の KoshienYearBonus（年度末に無言で入る）とは<b>別のタイミング</b>。こちらは出場が決まったその場で
    // イベントとして見える形で入る（オーナー決定 2026-08-21）。どちらも部費に入る（issue #1082）。
    /// <summary>甲子園出場が決まった日にOB・卒業生から入る激励金の土台[万円]。</summary>
    public double KoshienBerthDonationBase { get; init; } = 120.0;
    /// <summary>同・名声1あたりの上乗せ[万円]（名声100で +150万＝年間予算の2倍強）。</summary>
    public double KoshienBerthDonationPerFame { get; init; } = 1.5;
    /// <summary>教え子のプロ入り1人ぶんの名声の上昇（設計書04 §1.2・issue #1270 D1）。年度末の総括の上昇側に入り、逓減と年上限を通す。</summary>
    public double FamePerDraftPick { get; init; } = 2.0;
    /// <summary>同・ドラフト1位の名声の上昇。</summary>
    public double FameFirstRoundPick { get; init; } = 4.0;
    /// <summary>プロ入りぶんの名声の上昇の年上限（逓減の前）。</summary>
    public double FameDraftSeasonCap { get; init; } = 6.0;
    /// <summary>怪我を押して出場させて悪化したときの信頼度の低下（1件ごと・issue #1270 E1）。</summary>
    public double TrustPlayThroughWorsened { get; init; } = 3.0;
    /// <summary>全国優勝の年に入る一時金[万円]（甲子園出場ぶんとは別に上乗せ）。</summary>
    public double NationalTitleBonus { get; init; } = 2500.0;
    /// <summary>大会報奨: 公式戦1勝ごとに部費へ入る額[万円]（issue #1469 T1・甲子園/センバツ以外の勝ち）。年度末の総括で入る。</summary>
    public double PrizePerOfficialWin { get; init; } = 10.0;
    /// <summary>大会報奨: 甲子園・センバツの1勝ごとの額[万円]（issue #1469 T1）。</summary>
    public double PrizePerNationalStageWin { get; init; } = 30.0;
    /// <summary>教え子がドラフト1位で指名された年にOBから入る一時金[万円]（issue #1469 O2・プロ入りOBの挨拶訪問）。</summary>
    public double ProDonationFirstRound { get; init; } = 100.0;
    /// <summary>同・2〜3位の一時金[万円]。</summary>
    public double ProDonationUpperRound { get; init; } = 70.0;
    /// <summary>同・4〜7位の一時金[万円]。</summary>
    public double ProDonationMiddleRound { get; init; } = 50.0;
    /// <summary>同・8位（下位・育成）の一時金[万円]。</summary>
    public double ProDonationLowerRound { get; init; } = 30.0;

    /// <summary>
    /// 転任したときに持ち越せる部費の割合（issue #1082・オーナー決定 2026-11-17）。残りは前の学校に残る。
    /// </summary>
    public double TransferFundsCarryOverRatio { get; init; } = 0.3;

    // --- 赴任校（教員監督は弱小校に飛ばされがち） ---
    public double NewSchoolStrengthMean { get; init; } = 34.0;
    public double NewSchoolStrengthSd { get; init; } = 6.0;
    /// <summary>フリー監督が選べる好条件校の強さ。</summary>
    public double FreeChoiceSchoolStrength { get; init; } = 48.0;

    // --- フリー監督の3年契約（issue #3638） ---
    /// <summary>夏の目標が ベスト16・ベスト8・ベスト4・優勝 に上がる、契約を結ぶ3月の総合（3年生が引退した後のチームの値。これ未満は「1勝」）。小さい県（夏60校以下）。</summary>
    public IReadOnlyList<double> ContractTargetStrengthSmall { get; init; } = new[] { 46.0, 57.0, 66.0, 76.0 };
    /// <summary>同・中くらいの県（61〜119校）。</summary>
    public IReadOnlyList<double> ContractTargetStrengthMedium { get; init; } = new[] { 48.0, 62.0, 69.0, 78.0 };
    /// <summary>同・大きい県（120校以上）。</summary>
    public IReadOnlyList<double> ContractTargetStrengthLarge { get; init; } = new[] { 62.0, 70.0, 76.0, 84.0 };
    /// <summary>毎年の部費の上乗せ[万円]の下限と上限、そこに当たる学校の総合。</summary>
    public double ContractFundsMin { get; init; } = 400.0;
    public double ContractFundsMax { get; init; } = 900.0;
    public double ContractFundsStrengthMin { get; init; } = 40.0;
    public double ContractFundsStrengthMax { get; init; } = 80.0;
    /// <summary>契約を続けるのに要る、3年のうち夏の目標を達成した年の数（2027-01-01 オーナー決定）。足りなくても、3年目に甲子園に出れば続く。</summary>
    public int ContractHitsNeeded { get; init; } = 2;
    /// <summary>同じ学校で契約を続けるたびに、夏の目標が必ず上がる段の数（0＝今の強さで決め直すだけ。下がりはしない）。</summary>
    public int ContractRenewTargetStep { get; init; } = 0;
    /// <summary>同じ学校で契約を続けるたびに上がる、毎年の部費の上乗せ[万円]（上限は <see cref="ContractFundsMax"/>）。</summary>
    public double ContractRenewFundsStep { get; init; } = 50.0;
    /// <summary>契約が切れたときに下がる名声。</summary>
    public double ContractEndedFameLoss { get; init; } = 8.0;
    /// <summary>契約が切れた後に声がかかる学校の強さ: 今の学校よりどれだけ弱い所を中心にするかと、その散らばり。差がこの半分に足りない学校は並ばない。</summary>
    public double ContractEndedStrengthGap { get; init; } = 10.0;
    public double ContractEndedStrengthSpread { get; init; } = 4.0;
    /// <summary>契約が切れたとき、くじで引いて総合を調べる学校の数（この中から並べる学校を選ぶ）。</summary>
    public int ContractEndedPool { get; init; } = 80;

    // --- フリー監督のオファー（設計書04 §1.3「残留自由・他校オファーの選択制」） ---
    /// <summary>就任の誘いを一度断った教員に、また誘いが来る1年あたりの確率（issue #3630）。フリー監督への誘いは3年契約の切れ目にだけ必ず来る（issue #3638）。</summary>
    public double FreeAgentOfferChance { get; init; } = 0.35;
    /// <summary>1回のオファーで提示する移籍先候補の数の下限（残留の選択肢は別枠で常に付く）。名声が低いときの数。</summary>
    public int FreeAgentOfferCount { get; init; } = 2;
    /// <summary>候補数の上限（名声が高いほど増えて、ここで頭打ち）。</summary>
    public int FreeAgentOfferMaxCount { get; init; } = 10;
    /// <summary>候補数が下限から増え始める名声（これ未満は下限のまま）。</summary>
    public double FreeAgentOfferFameBase { get; init; } = 50.0;
    /// <summary>候補が1校増えるのに要る名声の幅。</summary>
    public double FreeAgentOfferFameStep { get; init; } = 4.0;
    /// <summary>
    /// 誘いをくれる学校の強さ（選ぶ画面に出る総合・issue #3645・オーナー決定 2027-01-02）。今の学校の総合にこれを足した所を中心に、
    /// 名声が <see cref="FreeFameThreshold"/> を1超えるごとに <see cref="FreeAgentOfferStrengthPerFame"/> ずつ上げ、<see cref="FreeAgentOfferSpread"/> で散らす。
    /// </summary>
    public double FreeAgentOfferStrengthOffset { get; init; } = -10.0;
    public double FreeAgentOfferStrengthPerFame { get; init; } = 0.3;
    public double FreeAgentOfferSpread { get; init; } = 8.0;
    /// <summary>誘いをくれる学校を選ぶとき、くじで引いて総合を調べる学校の数。</summary>
    public int FreeAgentOfferPool { get; init; } = 80;
}
