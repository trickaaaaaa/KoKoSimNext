using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Practice;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 監督メタ（設計書04 §1）の単一ソース。資金・名声・信頼度はここが持ち、ホームのステータス表示も
    /// 練習試合の費用減算も同じインスタンスを見る（画面ごとに別の値を持たない）。
    /// 練習試合の週1制約・受諾判定を担う <see cref="PracticeMatchScheduler"/> もセッション横断でここに置く。
    /// UnityEngine 非依存の純データ（設計書06 §1）。
    /// </summary>
    public static class ManagerService
    {
        /// <summary>係数の既定値（data/coefficients.yaml practice_match: と同値）。</summary>
        private static readonly PracticeMatchCoefficients PracticeCoefficients = new PracticeMatchCoefficients();

        private static Manager _manager;
        private static PracticeMatchScheduler _practice;
        private static FacilitySet _facilities;
        private static ContractSet _contracts;

        /// <summary>
        /// 監督（資金は万円単位）。**新設校スタート水準**（issue #585 確定事項5）＝
        /// 部費60万・名声0・信頼30。
        ///
        /// 部費60万では初年度に建物はまず買えない（最安の医務室Lv1でも150万）。
        /// 名声0は実績ゼロの新任＝新入生の質（talentCenter）も底から始まる。信頼30は
        /// 中立(50)より下＝学校からも選手からもまだ信用されていない状態。以降は名声と戦績で増える
        /// （年度末に学校予算・信頼度ぶん・学校の設備投資50万・名声×10万・甲子園500万・全国優勝2500万が部費へ入る。issue #1082）。
        /// </summary>
        public static Manager Manager =>
            _manager ?? (_manager = new Manager { Funds = 60, Fame = 0, Trust = 30 });

        /// <summary>
        /// 学校の施設保有状態（Issue #128）の単一ソース。funds→施設購入はここを更新し、
        /// シーズンの練習効率・週練習時間は SeasonContext.Facilities にこれを注入して反映する。
        /// カタログは <see cref="Catalog"/>（C#既定＝data/coefficients.yaml facilities: と同値）。
        /// </summary>
        public static FacilitySet Facilities => _facilities ?? (_facilities = new FacilitySet());

        /// <summary>施設カタログ（効果・費用・上限の参照元, Issue #128）。</summary>
        public static FacilityCatalog Catalog { get; } = FacilityCatalog.Default;

        /// <summary>
        /// 転任時: 施設は学校資産＝置いていく（設計書04 §4、OPEN-QUESTIONS Q6）。部費は一部だけ持ち越す
        /// （<see cref="ManagerTransferModel.ApplyTransfer"/>・issue #1082）。名声は監督個人の実績として持ち越す。
        /// </summary>
        internal static void ResetFacilitiesForTransfer()
        {
            _facilities = new FacilitySet();
        }

        /// <summary>
        /// 転任時: スカウト網は学校のスカウトとの付き合いなので、新しい学校では「契約したことがない」に戻す
        /// （初対面のスカウトに付き合いのある口ぶりをさせない・issue #1594）。他の年契約には触れない。
        /// </summary>
        internal static void ResetScoutingForTransfer()
        {
            Contracts.ResetForNewSchool("scouting");
        }

        /// <summary>
        /// 年契約の契約状態（設計書04 §1.4a）の単一ソース。買い切りの施設と違い、年額を毎年部費から払い、
        /// いつでも段を下げて解約できる。新規ゲームは全部未契約（スカウト網 Lv1 の年額は CareerCoefficients.ScoutCost と同額）。
        /// </summary>
        public static ContractSet Contracts => _contracts ?? (_contracts = ContractSet.Initial());

        /// <summary>年契約カタログ（年額・効果・上限の参照元）。C#既定＝data/coefficients.yaml contracts: と同値。</summary>
        public static ContractCatalog ContractList { get; } = ContractCatalog.Default;

        /// <summary>
        /// 契約中の年契約をまとめた実効値。年額・新入生の才能加算・分野別指導力の上乗せ・遠征可否を
        /// ここから配る（各所で Aggregate を呼び直さない）。
        /// </summary>
        public static ContractEffects ContractEffects => ContractList.Aggregate(Contracts);

        /// <summary>練習試合の申込窓口（週1制約・資金・受諾判定を保持）。</summary>
        public static PracticeMatchScheduler Practice =>
            _practice ?? (_practice = new PracticeMatchScheduler(PracticeCoefficients));

        /// <summary>
        /// 年をまたいでも単調増加する絶対週番号（週1制約のキー）。GameClock の年度＋週から導く。
        /// </summary>
        public static int AbsoluteWeek => GameClock.AbsoluteWeekOf(GameClock.YearIndex, GameClock.Week);

        /// <summary>
        /// 試合の委任AIが読む采配値（設計書09/11）。旧ハードコード70を廃し、成長した監督の実値を単一入口で返す
        /// （issue #171）。0-99 帯の TacticalSense を int へ丸めて渡す。
        /// </summary>
        public static int TacticalSenseForAi =>
            (int)System.Math.Round(MathUtil.Clamp(Manager.TacticalSense, 0, 99));

        // 監督成長の二重適用ガード（issue #171）。年度替わりは GameClock が複数回叩きうるため、
        // 「終了した年度」を1回だけ処理する。0＝未適用。
        private static int _lastGrownYear;
        // 前回成長適用時点の自校 通算成績スナップショット（このシーズンぶんの勝数・甲子園到達を差分で取る）。
        private static int _grownWinsBaseline;
        private static int _grownKoshienBaseline;
        // 甲子園・センバツの勝ち（大会報奨の単価を分ける・issue #1469）。null＝旧セーブ（次の総括で今の通算を基準にする）。
        private static int? _grownKoshienWinsBaseline;
        // 今年度の教え子のプロ入りの名声（指名の週に積み、年度末の総括で上昇側に入れる・issue #1270 D1）。
        private static double _pendingDraftFame;
        // 今年度の自校公式戦の番狂わせ名声デルタ（試合ごと）。大会の確定時に積み、年度末の成長で畳み込んで消費する
        // （2026-08-15・issue #170 の実ゲーム配線）。engine の CareerEngine（sim）と同じ FameUpsetModel を通す。
        private static readonly List<double> _pendingUpsetDeltas = new List<double>();
        // 今年度の大敗からの学びの抽選を済ませたか／最初に戦った強さティア S/A の学校（名将との練習試合の条件。
        // 公式戦・練習試合を問わず、年度末の総括で落とす。issue #1483）。
        private static bool _yearBlowoutLoss;
        /// <summary>今年度の春季大会（地区予選・県大会・地区大会）の勝ち数（年度末の名声だけ割り引く・issue #1820）。</summary>
        private static int _yearSpringWins;
        private static int _yearPowerhouseSchoolId = -1;
        private static readonly CareerCoefficients CareerCoeff = new CareerCoefficients();
        private static readonly ManagerGrowthCoefficients GrowthCoeff = new ManagerGrowthCoefficients();

        /// <summary>
        /// 監督メタ・資金の係数（C#既定＝<c>data/coefficients.yaml career:</c> と同値・不変条件#4）。
        /// 実ゲームで資金を動かす側（甲子園の激励金など）が同じ実体を引くための入口＝
        /// 呼び出し側で <c>new CareerCoefficients()</c> を作らない。
        /// </summary>
        public static CareerCoefficients Coefficients => CareerCoeff;

        /// <summary>直近の年度替わりで発火した監督成長イベント（ホーム通知フィード用・任意消費）。</summary>
        public static IReadOnlyList<ManagerGrowthNotice> LastGrowthNotices { get; private set; } =
            System.Array.Empty<ManagerGrowthNotice>();

        /// <summary>監督の1年の記録（年度の始めの値・その年のイベント・次の週に出す大敗の話。issue #3571）。</summary>
        private static ManagerYearLog _year = new ManagerYearLog();

        private static readonly List<ContractCut> _contractCuts = new List<ContractCut>();

        /// <summary>年度末に払えず切られた年契約を取り出して空にする（issue #2482）。提示は1回だけ。</summary>
        public static IReadOnlyList<ContractCut> DrainContractCuts()
        {
            var cuts = _contractCuts.ToArray();
            _contractCuts.Clear();
            return cuts;
        }

        /// <summary>
        /// 年契約を結んだあとの年額の合計が払えるか（issue #2482）。部費＋年度末の収入の見込みで、合宿費と合わせて見る。
        /// <paramref name="contractId"/> の段を <paramref name="level"/> にした場合の合計で判定する。
        /// </summary>
        public static bool CanAffordContractLevel(string contractId, int level)
        {
            var def = ContractList.Find(contractId);
            if (def == null) return false;
            var lv = System.Math.Clamp(level, 0, def.MaxLevel);
            var current = System.Math.Clamp(Contracts.LevelOf(contractId), 0, def.MaxLevel);
            var total = ContractEffects.AnnualCost - def.Tiers[current].AnnualCost + def.Tiers[lv].AnnualCost;
            return CareerEngine.ContractsAffordable(Manager.Funds, Manager.Trust, Manager.Fame, total, CareerCoeff,
                GameSession.Current.CampSkips, GameSession.Current.CampCosts, ManagerContractFunds);
        }

        /// <summary>
        /// 発火した節目イベントと実測の差分を取り出して<b>空にする</b>（issue #612）。
        /// 提示は1回だけ＝週送りのたびに同じ話が出ないようにする。
        /// </summary>
        public static IReadOnlyList<ManagerGrowthNotice> DrainGrowthNotices()
        {
            var notices = LastGrowthNotices;
            LastGrowthNotices = System.Array.Empty<ManagerGrowthNotice>();
            return notices;
        }

        /// <summary>
        /// 監督成長の内部状態をリセットする（新規ゲーム開始時。<see cref="GameClock.Reset"/> と対で呼ぶ）。
        /// </summary>
        public static void ResetGrowth()
        {
            _lastGrownYear = 0;
            _grownWinsBaseline = 0;
            _grownKoshienBaseline = 0;
            _grownKoshienWinsBaseline = 0;
            _pendingDraftFame = 0;
            _pendingUpsetDeltas.Clear();
            _yearBlowoutLoss = false;
            _yearSpringWins = 0;
            _yearPowerhouseSchoolId = -1;
            _year = new ManagerYearLog();
            LastGrowthNotices = System.Array.Empty<ManagerGrowthNotice>();
        }

        /// <summary>
        /// 年度の始めの値を控える（まだなら）。週送りの頭で呼ぶ＝新しいゲームの名声などが決まった後・年度のまとめの次の週に入る。
        /// </summary>
        public static void EnsureYearStart() => _year.Start = _year.Start ?? ManagerYearLog.Snapshot(Manager);

        /// <summary>今年度に起きた監督のイベントを控える（年度のまとめに出す）。動かなかったものは控えない。</summary>
        private static void Mark(ManagerGrowthEventType type, ManagerSkillChange moved)
        {
            if (moved != default) _year.Marks.Add(new ManagerYearMark(type, moved));
        }

        /// <summary>
        /// 控えてある大敗の話を取り出し、その試合でいちばん悪かった分野の指導力を上げる（issue #3571・オーナー決定 2026-12-31「大敗した次の週に出す」）。
        /// 週送りのあとに呼ぶ。無ければ null。
        /// </summary>
        public static (BigLossStory Story, ManagerGrowthNotice Notice)? TakeBigLoss()
        {
            if (_year.PendingBigLoss is not { } story) return null;
            _year.PendingBigLoss = null;
            EnsureYearStart();
            var notice = ManagerGrowthEvents.LearnFromBigLoss(Manager, story.Area, GrowthCoeff);
            Mark(notice.Type, notice.Moved);
            return (story, notice);
        }

        /// <summary>
        /// 自校の1試合（公式戦・練習試合）の結果から、監督成長の条件を控える（issue #1483）。
        /// 大差負け＝大敗からの学び、強さティア S/A の相手＝名将との練習試合の条件。
        /// 大敗からの学びは、その年の<b>最初の大敗</b>で1回だけ引く（<see cref="ManagerGrowthCoefficients.BigLossProb"/>・独立ストリーム）＝
        /// 年度末にまとめて引いていたときと、起きる年の割合は同じ。当たれば次の週に出す（issue #3571）。
        /// </summary>
        /// <param name="loss">大敗した試合の話。大敗でなければ null。</param>
        public static void RecordMatchForGrowth(KokoSim.Engine.Nation.School opponent, BigLossStory loss)
        {
            if (loss != null && !_yearBlowoutLoss)
            {
                _yearBlowoutLoss = true;
                var rng = new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ManagerBigLoss ^ (ulong)GameClock.YearIndex));
                if (MathUtil.Chance(GrowthCoeff.BigLossProb, rng)) _year.PendingBigLoss = loss;
            }
            if (opponent != null && _yearPowerhouseSchoolId < 0 && ManagerGrowthEvents.IsPowerhouse(opponent.Tier))
                _yearPowerhouseSchoolId = opponent.Id;
        }

        /// <summary>直近の総括の年度に最初に戦った強さティア S/A の学校の名前（名将との練習試合の会話に出す）。無ければ null。</summary>
        public static string LastPowerhouseName { get; private set; }

        /// <summary>今年度ここまでに最初に戦った強さティア S/A の学校の名前。無ければ null。</summary>
        public static string PowerhouseSchoolName
            => _yearPowerhouseSchoolId < 0 ? null : NationService.SchoolById(_yearPowerhouseSchoolId)?.Name;

        /// <summary>講習会の費用[万円]・上がる量（係数の正典。文に数字を直書きしない）。</summary>
        public static ManagerGrowthCoefficients GrowthCoefficients => GrowthCoeff;

        /// <summary>今年の講習会のテーマ。母種＋年度の独立ストリームで決まる＝同じ年なら同じ（不変条件#2）。</summary>
        public static CoachingArea SeminarThemeThisYear()
            => ManagerGrowthEvents.SeminarTheme(
                new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ManagerRoll ^ (ulong)GameClock.YearIndex)));

        /// <summary>講習会の費用を払えるか（誘いを出す条件・参加できる条件）。</summary>
        public static bool CanAttendSeminar => ManagerGrowthEvents.CanAttendSeminar(Manager, GrowthCoeff);

        /// <summary>講習会に参加する（費用を引き、今年のテーマの指導力が上がる）。払えなければ何もしない。</summary>
        public static bool AttendSeminar()
        {
            if (!CanAttendSeminar) return false;
            EnsureYearStart();
            Mark(ManagerGrowthEventType.CoachingSeminar, ManagerSkillChange.Measure(Manager,
                () => ManagerGrowthEvents.AttendSeminar(Manager, SeminarThemeThisYear(), GrowthCoeff)));
            return true;
        }

        /// <summary>
        /// 大会1回ぶんのブラケットから自校の公式戦を拾い、番狂わせの名声デルタ（金星/取りこぼし）を
        /// <b>その時点の自校の強さ</b>で試合ごとに積む（設計書04 §1.2・issue #170）。年度末の
        /// <see cref="ApplyYearlyGrowth"/> が畳み込んで消費する。自校が居ない大会は何も積まない。乱数を引かない。
        /// <para>強さを試合時点で固定するのは、実ゲームの自校の強さがロスター由来で季節ごとに動くため
        /// （夏は3年生込み・3月は新チーム）。年度末の1値で評価すると「格上に勝った」が誇張される。</para>
        /// <para><paramref name="selfStrength"/> は試合をした時点の自校の強さ。null なら今の強さ。</para>
        /// </summary>
        /// <param name="spring">春季大会（地区予選・県大会・地区大会）か。勝ち数を分けて数える（年度末の名声だけ割り引く・issue #1820）。</param>
        public static void RecordTournamentUpsets(IReadOnlyList<BracketMatch> matches, double? selfStrength = null, bool spring = false)
        {
            if (matches == null) return;
            // 畳み込みが引退の後ろにずれる経路（issue #2487）は、敗退時点の強さを控えて渡される。
            var self = selfStrength ?? NationService.ManagerSchool().Strength;
            foreach (var m in matches)
            {
                if (!m.ManagerInvolved) continue;
                var won = m.WinnerId == NationService.ManagerSchoolId;
                if (won && spring) _yearSpringWins++;
                var opponent = NationService.SchoolById(won ? m.LoserId : m.WinnerId);
                if (opponent == null) continue;
                _pendingUpsetDeltas.Add(FameUpsetModel.MatchDelta(self, opponent.Strength, won, CareerCoeff));
            }
        }

        /// <summary>
        /// 終わった大会の順位で名声を上げる（issue #3524・設計書04 §1.2）。相手の強さは見ない。その場で入り、年度末の総括とは別枠。
        /// 返すのは会話の最後の行に出す1文（「ベスト8、名声 ＋2！」）。上がらなければ null。乱数を引かない。
        /// </summary>
        public static string ApplyPlacingFame(TournamentKind kind, IReadOnlyList<BracketMatch> matches)
        {
            if (TournamentPlacingFame.Of(kind, matches, NationService.ManagerSchoolId, CareerCoeff) is not { } award) return null;
            var before = Manager.Fame;
            Manager.Fame = MathUtil.Clamp(Manager.Fame + award.Fame, 0.0, 100.0);
            var gained = System.Math.Round(Manager.Fame - before);
            return gained >= 1.0 ? award.Placing + "、名声 ＋" + gained.ToString("0") + "！" : null;   // 上限の100で止まったら出さない
        }

        /// <summary>フリー監督の3年契約の、毎年の部費の上乗せ[万円]（issue #3638）。教員は0。</summary>
        public static double ManagerContractFunds => Manager.Contract?.AnnualFunds ?? 0.0;

        /// <summary>夏の県大会が終わったとき、3年契約の目標を達成したかを記録する（issue #3638）。契約が無ければ何もしない。</summary>
        public static void CountContractSummer(IReadOnlyCollection<BracketMatch> matches)
        {
            if (Manager.Contract is { } contract)
                Manager.Contract = ManagerContracts.CountSummer(contract, matches, NationService.ManagerSchoolId);
        }

        /// <summary>今年度の教え子のプロ入りの名声（年度末の総括で入る・表示・デバッグ用。消費しない）。</summary>
        public static double PendingDraftFame => _pendingDraftFame;

        /// <summary>
        /// 怪我を押して出場させて悪化したときの信頼度の低下（issue #1270 E1）。1件ごとに
        /// <see cref="CareerCoefficients.TrustPlayThroughWorsened"/>。0〜100で止め、実際に動いた量を返す。
        /// </summary>
        public static double ApplyPlayThroughWorsened(int count)
        {
            if (count <= 0) return 0;
            var before = Manager.Trust;
            Manager.Trust = MathUtil.Clamp(Manager.Trust - CareerCoeff.TrustPlayThroughWorsened * count, 0.0, 100.0);
            return Manager.Trust - before;
        }

        /// <summary>今年度に積まれた番狂わせデルタの畳み込み値（表示・デバッグ用。消費しない）。</summary>
        public static double PendingUpsetFameDelta => FameUpsetModel.SeasonDelta(_pendingUpsetDeltas, CareerCoeff);

        /// <summary>セーブ保存: 監督メタ・施設・年契約・成長の二重適用ガードを DTO へ写す（issue #507）。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s)
        {
            s.Manager = Manager;
            s.Facilities = Facilities;
            s.Contracts = Contracts;
            s.ManagerLastGrownYear = _lastGrownYear;
            s.ManagerGrownWinsBaseline = _grownWinsBaseline;
            s.ManagerGrownKoshienBaseline = _grownKoshienBaseline;
            s.ManagerGrownKoshienWinsBaseline = _grownKoshienWinsBaseline;
            s.ManagerPendingDraftFame = _pendingDraftFame;
            s.ManagerPendingUpsetDeltas = new List<double>(_pendingUpsetDeltas);
            s.ManagerBlowoutLossThisYear = _yearBlowoutLoss;
            s.ManagerSpringWinsThisYear = _yearSpringWins;
            s.ManagerPowerhouseSchoolId = _yearPowerhouseSchoolId;
            s.ManagerYear = new ManagerYearLog { Start = _year.Start, Marks = new List<ManagerYearMark>(_year.Marks), PendingBigLoss = _year.PendingBigLoss };
            s.PracticeLastPlayedWeek = _practice?.LastPlayedWeek;
            s.PracticePlayedInLastWeek = _practice?.LastPlayedWeek is int played ? _practice.PlayedIn(played) : 0;
        }

        /// <summary>セーブ復元: 監督メタ・施設・年契約・成長ガードを据える（練習スケジューラは作り直して最終消化週だけ戻す）。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            _manager = s.Manager;
            _facilities = s.Facilities;
            _contracts = s.Contracts;
            _lastGrownYear = s.ManagerLastGrownYear;
            _grownWinsBaseline = s.ManagerGrownWinsBaseline;
            _grownKoshienBaseline = s.ManagerGrownKoshienBaseline;
            _grownKoshienWinsBaseline = s.ManagerGrownKoshienWinsBaseline;
            _pendingDraftFame = s.ManagerPendingDraftFame;
            _pendingUpsetDeltas.Clear();
            if (s.ManagerPendingUpsetDeltas != null) _pendingUpsetDeltas.AddRange(s.ManagerPendingUpsetDeltas);
            _yearBlowoutLoss = s.ManagerBlowoutLossThisYear;
            _yearSpringWins = s.ManagerSpringWinsThisYear;
            _yearPowerhouseSchoolId = s.ManagerPowerhouseSchoolId;
            _year = s.ManagerYear ?? new ManagerYearLog();
            YearSummaryService.Clear();
            _practice = null;
            if (s.PracticeLastPlayedWeek.HasValue) Practice.Restore(s.PracticeLastPlayedWeek, s.PracticePlayedInLastWeek);
            ContractRenewalService.Clear();
            LastGrowthNotices = System.Array.Empty<ManagerGrowthNotice>();
        }

        /// <summary>新規ゲームの完全リセット: 監督メタ・施設・年契約・練習・成長ガードを初期状態へ。</summary>
        public static void Reset()
        {
            _manager = null;
            _facilities = null;
            _contracts = null;
            _practice = null;
            ContractRenewalService.Clear();
            YearSummaryService.Clear();
            ResetGrowth();
        }

        /// <summary>
        /// 終了した年度 <paramref name="endedYearIndex"/> の自校年間成績を集計し、監督メタ（指導力・采配・
        /// 育成眼・名声・信頼度・資金）と節目イベントを1年ぶん適用する（issue #171・設計書04 §1.1/§1.1b）。
        /// 年間成績は自校（<see cref="NationService.ManagerSchoolId"/>）の通算戦績スナップショット差分から取る
        /// （夏の県予選優勝＝甲子園到達。全国優勝は歴代大会結果から判定する）。
        /// 二重適用しない（同じ年度を複数回呼んでも1回だけ）。節目イベントの抽選は母種由来の独立ストリームで引き、
        /// 本編の乱数列を乱さない（不変条件#2 決定論・同母種同結果）。
        /// </summary>
        public static void ApplyYearlyGrowth(int endedYearIndex)
        {
            if (endedYearIndex <= _lastGrownYear) return;   // 二重適用ガード

            // 自校の通算戦績から、このシーズンぶんの勝数・甲子園到達を差分で取る。
            var record = GameSession.Current.Records.For(NationService.ManagerSchoolId);
            var wins = System.Math.Max(0, record.OfficialWins - _grownWinsBaseline);
            var reachedKoshien = record.SummerAppearances > _grownKoshienBaseline;
            // 大会報奨（issue #1469 T1）: 甲子園・センバツの勝ちは単価が高い。旧セーブ（基準なし）は今の通算を基準にする
            // ＝過去の甲子園の勝ちをまとめて払わない（その年の甲子園の勝ちは通常の単価で数える）。
            var nationalStageWins = System.Math.Max(0, record.KoshienWins - (_grownKoshienWinsBaseline ?? record.KoshienWins));

            // 節目イベント抽選は母種＋年度から導く独立ストリーム（本編の乱数列を乱さない・同母種同結果）。
            var milestoneRng = new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ManagerMilestone ^ (ulong)endedYearIndex));

            // 全国優勝はその年度の甲子園を自校が制したか（設計書05 §1.1a）。歴代大会結果は
            // 「自校が1試合でも戦った大会」だけを年度つきで残すので、ここが唯一の判定入口
            // （通算戦績 BestResult は年をまたぐ最高成績なので「今年優勝したか」は答えられない）。
            var nationalChampion = false;
            foreach (var e in GameSession.Current.History.Entries)
                if (e.Kind == TournamentKind.SummerKoshien && e.Year == endedYearIndex && e.ManagerIsChampion)
                {
                    nationalChampion = true;
                    break;
                }

            // 年契約（設計書04 §1.4a）の年額は部費からここで引かれる。既定（スカウト網 Lv1）なら
            // CareerCoefficients.ScoutCost と同額（issue #1299）。
            EnsureYearStart();
            YearSettlement settlement = null;

            // 番狂わせ加減点（issue #170）: 大会確定時に積んだ試合ごとのデルタを畳み込む（上昇側は季8上限）。
            // 二重適用ガードの内側で消費するので、同じ年度を複数回叩いても1回だけ効く。
            var (upsetFameGain, upsetFameLoss) = FameUpsetModel.SeasonSplit(_pendingUpsetDeltas, CareerCoeff);
            _pendingUpsetDeltas.Clear();
            // 教え子のプロ入りの名声（issue #1270 D1）。指名の週に年上限まで積んであり、ここで上昇側に入れる（逓減・年上限を通す）。
            var draftFameGain = _pendingDraftFame;
            _pendingDraftFame = 0;

            LastGrowthNotices = ManagerSeasonUpdate.Apply(
                Manager, reachedKoshien, nationalChampion, wins, milestoneRng,
                upsetFameGain: upsetFameGain, upsetFameLoss: upsetFameLoss, contracts: ContractEffects,
                nationalStageWins: nationalStageWins, draftFameGain: draftFameGain,
                // 教え子（プロ入りした自分の教え子）の訪問は、名鑑に1人以上いるときだけ（issue #1615）。
                hasProProtege: DraftService.History.Count > 0,
                campSkips: GameSession.Current.CampSkips,
                // 会話で見せて決まった合宿費（issue #2294）。聞いていない合宿は総括の時点の収入から。
                campCosts: GameSession.Current.CampCosts,
                // 大敗の学びは、大敗した次の週にその場で適用済み（TakeBigLoss・issue #3571）。年度末では引かない。
                hadBlowoutLoss: false,
                // 名将との練習試合は強さティア S/A と戦った年だけ（issue #1483）。
                facedPowerhouse: _yearPowerhouseSchoolId >= 0,
                // 講習会は冬のオフにその場で聞いて適用済み（EventService.Choose）。年度末では二重に払わない。
                attendSeminar: false,
                // 払えない年契約は総括で切る（issue #2482）。切った分は知らせる（DrainContractCuts）。
                fitContracts: budget =>
                {
                    _contractCuts.AddRange(ContractList.FitToBudget(Contracts, budget));
                    return ContractEffects;
                },
                springWins: _yearSpringWins,
                // 年度のまとめ（issue #3571）に出す決算の内訳と、名伯楽が付いている年の伸び。
                settled: s => settlement = s,
                mentored: moved => Mark(ManagerGrowthEventType.MentorCoach, moved));
            // 別れの年の伸びは上の mentored で控えてある。
            foreach (var n in LastGrowthNotices)
                if (n.Type != ManagerGrowthEventType.MentorFarewell) Mark(n.Type, n.Moved);
            // 見送った合宿の費用は引いた。次の年度は「行う」から（issue #1482）。
            GameSession.Current.ResetCampSkips();
            // 年内の記録は総括で使い切る。名将の名前だけは総括の会話（名将との練習試合）に出すので控えてから落とす。
            LastPowerhouseName = PowerhouseSchoolName;
            _yearBlowoutLoss = false;
            _yearSpringWins = 0;
            _yearPowerhouseSchoolId = -1;

            YearSummaryService.Raise(endedYearIndex, _year, Manager, settlement);
            _year = new ManagerYearLog { PendingBigLoss = _year.PendingBigLoss };

            // 年額を引いた後で、予約していた解約・段下げを効かせる（issue #1298）。
            // 総括より前に下げると、年額を払わずに1年分の効果だけ得られてしまう。
            Contracts.ApplyScheduled();

            // 転任判定（設計書04 §1.3）。成長更新の直後の Fame/Trust を判定に使う
            // （CareerEngine.Run と同じ順序: 自然増→節目→フリー化資格/残留判定）。
            // 独立ストリーム（milestoneRng とは別タグ）で本編の乱数列を乱さない（不変条件#2）。
            // 体験版は判定そのものを行わない（issue #2364）。中堅・強豪の開始名声はフリー化資格（最低在任年数の対象外）を
            // 超えているので、1年目の3月に実績ゼロのまま全国の転任候補が開いてしまう。製品版の決まりは触らない。
            if (!DemoGate.Enabled)
            {
                // フリー監督の3年契約（issue #3638）: 年を閉じてから、続けるか終わりかを判定する。契約の無いフリー監督
                // （契約制より前のセーブ）は、判定のあと今の学校で最初の3年を結ぶ＝次の4月から数え始める。
                Manager.Contract = Manager.Contract?.CloseYear(reachedKoshien);
                var transferRng = new Xoshiro256Random(GameSeed.Master ^ (YearStreams.ManagerTransferRoll ^ (ulong)endedYearIndex));
                var transferResult = ManagerTransferModel.Evaluate(
                    Manager, NationService.PrefectureId, NationService.Nation, transferRng, CareerCoeff,
                    TeamOverall.Of(RosterService.Active), ManagerTransferService.ShownOverall);
                ManagerTransferService.Open(transferResult);
                if (Manager.Status == ManagerStatus.Free && Manager.Contract == null)
                {
                    Manager.Contract = ManagerTransferService.OwnContract();
                    ManagerTransferService.RaiseContractTalk(TransferTalk.Start);
                }
                else if (Manager.Contract is { } running) ManagerTransferService.RaiseContractTalk(TransferTalk.ContractYearEventIdOf(running, CareerCoeff));
            }

            _lastGrownYear = endedYearIndex;
            _grownWinsBaseline = record.OfficialWins;
            _grownKoshienBaseline = record.SummerAppearances;
            _grownKoshienWinsBaseline = record.KoshienWins;
        }

        /// <summary>
        /// 教え子の指名（10月最終週・設計書20 §3.2）でOBから入る一時金を部費へ入れる（設計書04 §1.4・issue #1469 O2）。
        /// 指名1人ごとの額を返す（提示側がプロ入りOBの挨拶訪問の会話を積む）。指名されなかった者は含めない。
        /// 二重に呼ばない（<see cref="DraftService.RunNomination"/> が同じ年度で二度目は null を返すので、その結果だけを渡す）。
        /// </summary>
        public static IReadOnlyList<(KokoSim.Engine.Career.Draft.DraftPick Pick, double Amount)> ApplyDraftNominations(
            KokoSim.Engine.Career.Draft.DraftResult result)
        {
            var list = new List<(KokoSim.Engine.Career.Draft.DraftPick, double)>();
            if (result == null) return list;
            // 名声（issue #1270 D1）: 年上限は同じ年度の指名ぶんを合わせて掛ける（総括で逓減・年上限を通す）。
            var rounds = new List<int>();
            foreach (var pick in result.Nominated) rounds.Add(pick.Round);
            _pendingDraftFame = System.Math.Min(CareerCoeff.FameDraftSeasonCap,
                _pendingDraftFame + CareerEngine.DraftFameGain(rounds, CareerCoeff));
            foreach (var pick in result.Nominated)
            {
                var amount = CareerEngine.ProDraftDonation(pick.Round, CareerCoeff);
                if (amount <= 0) continue;
                Manager.Funds += amount;
                list.Add((pick, amount));
            }
            return list;
        }
    }
}
