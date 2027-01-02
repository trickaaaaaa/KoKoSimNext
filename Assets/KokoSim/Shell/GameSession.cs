// 画面横断の共有ゲーム状態（大会モードの中枢）。UnityEngine 非依存（設計書06 §1）。
// 週/年度は GameClock、部員は RosterService が単一ソース。ここは大会モードの進行状態を保持する。
// HomeState は画面遷移のたびに作り直されるため、大会の進行（日・進行体・演出フラグ）は
// 静的なこのホルダーに置き、どの画面へ移動しても大会状態が失われないようにする。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Practice;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Unity.Shell
{
    public enum GameMode { Normal, Tournament }

    /// <summary>
    /// 「大会・全国」タブが描く大会（設計書05 §1.1a）。自校が対話的に消化している大会と、
    /// 自校が出場していない甲子園（観るだけ）の<b>どちらも同じ形</b>で渡す＝画面側が2種類を分岐しない。
    /// </summary>
    public sealed class TournamentDisplay
    {
        public TournamentKind Kind { get; }
        public string Title { get; }
        public ITournamentRunner Runner { get; }
        public IReadOnlyList<School> Field { get; }
        /// <summary>自校が出場していて対話的に消化中か（false＝観るだけ）。</summary>
        public bool IsLive { get; }

        public TournamentDisplay(TournamentKind kind, string title, ITournamentRunner runner,
            IReadOnlyList<School> field, bool isLive)
        {
            Kind = kind;
            Title = title;
            Runner = runner;
            Field = field ?? Array.Empty<School>();
            IsLive = isLive;
        }
    }

    /// <summary>終了した大会の後始末に必要な情報（issue #139: Runner が null化された後も参照できるようにする）。</summary>
    public sealed class TournamentWrapUp
    {
        public string Title { get; }
        public int TournamentDay { get; }
        public bool IsChampion { get; }
        /// <summary>終わった大会の種別。夏の県大会なら後始末から甲子園へつなぐ（設計書05 §1.1a）。</summary>
        public TournamentKind Kind { get; }

        /// <summary>
        /// ブロックリーグ戦の地区予選（issue #772）で自校が県大会へ進んだか。null＝リーグ戦ではない
        /// （勝ち抜き戦は優勝/敗退で語る）。結果の通知文を「県大会進出／地区予選敗退」に切り替える。
        /// </summary>
        public bool? LeagueQualified { get; set; }

        /// <summary>地区大会の出場校決定戦（近畿の2026年〜）だったか。決定戦は暦の週を消費せず、勝てば続けて地区大会へ入る。</summary>
        public bool IsRegionalPlayoff { get; set; }

        /// <summary>リーグ戦での自校のブロック番号（1始まり）と順位。リーグ戦でなければ 0（issue #1133）。</summary>
        public int LeagueBlockNumber { get; set; }
        public int LeagueRank { get; set; }

        /// <summary>
        /// この大会の順位で上がった名声の1文（「ベスト8、名声 ＋2！」・issue #3524）。上がらなかった大会は null。
        /// 名声そのものは大会が終わった時点で足し終えている＝ここは試合後の会話の最後の行に出すだけ。
        /// </summary>
        public string PlacingFameLine { get; set; }

        /// <summary>大会そのものが終わる日（大会内経過日）。自校が先に敗退しても決勝（最終節）の日を持つ＝続く県大会の開幕日の材料（issue #2362）。</summary>
        public int LastDay { get; set; }

        /// <summary>この大会の開幕日をずらしていた日数（<see cref="GameSession.TournamentStartOffsetDays"/>）。明けの週送りが実月日で数える。</summary>
        public int StartOffsetDays { get; set; }

        public TournamentWrapUp(string title, int tournamentDay, bool isChampion, TournamentKind kind)
        {
            Title = title;
            TournamentDay = tournamentDay;
            IsChampion = isChampion;
            Kind = kind;
        }
    }

    /// <summary>大会モードの進行状態（現在の進行体・大会内経過日・演出フラグ）を全画面へ共有する。</summary>
    public sealed class GameSession
    {
        public static GameSession Current { get; } = new GameSession();

        public GameMode Mode { get; private set; } = GameMode.Normal;
        public TournamentKind Kind { get; private set; }
        public string Title { get; private set; } = "";
        public ITournamentRunner Runner { get; private set; }
        public int Year { get; set; } = 1;

        /// <summary>
        /// 今大会の出場校（自校を含む）。TournamentRunner は entrants を外部公開しないため、
        /// 大会展望（優勝候補・注目選手・登録メンバー）が実際の出場校を引けるようここで保持する。
        /// </summary>
        public IReadOnlyList<School> Field { get; private set; } = Array.Empty<School>();

        /// <summary>
        /// 自校の改名（issue #946）を、開催中の大会が抱えている自校の School 実体へ当てる。
        /// 自校は専用ID の使い捨て実体（<see cref="NationService.ManagerSchool"/>）で出場校に入るので、
        /// 大会の途中で改名すると展望・メンバー表だけ旧名で残る（トーナメント表は ID から引き直すので揃う）。
        /// </summary>
        public void RenameManagerSchoolInstances(string stem)
        {
            foreach (var field in new[] { Field, KoshienField, SenbatsuField })
                foreach (var s in field)
                    if (s != null && s.Id == NationService.ManagerSchoolId) s.Rename(SchoolNames.Full(stem));
        }

        /// <summary>大会内経過日（開幕=0日目）。日送りで +1。</summary>
        public int TournamentDay { get; private set; }

        /// <summary>
        /// 週次抽選の種に混ぜる大会内経過日（issue #2503）。大会外は常に0＝大会を抜けたあとに
        /// <see cref="TournamentDay"/> が残っていても、セーブ→ロード（0に戻る）と同じ抽選になる。
        /// </summary>
        public int SeedDay => InTournament ? TournamentDay : 0;

        /// <summary>
        /// 今の大会の開幕日を後ろへずらした日数（issue #2362）。地区予選のあとの県大会は、地区予選の最終日の翌日から
        /// 始まる＝開幕日（4月16日／9月12日）へ戻って見えないように、日付だけをずらす（大会内経過日・日程は触らない）。
        /// 大会ごとに <see cref="EnterTournament"/> で決まり、セーブは大会の進行体と一緒に持つ。
        /// </summary>
        public int TournamentStartOffsetDays { get; private set; }

        /// <summary>大会 <paramref name="kind"/> の大会内経過日 <paramref name="day"/> の実月日。いまの大会ならずらし（<see cref="TournamentStartOffsetDays"/>）を足す。</summary>
        public (int Month, int Day) DateOf(TournamentKind kind, int day)
            => TournamentDate.DateOf(TournamentEntry.Schedule, kind, day, OffsetFor(kind));

        private int OffsetFor(TournamentKind kind) => kind == Kind ? TournamentStartOffsetDays : 0;
        /// <summary>開幕演出をUIが未表示か（表示したら ConsumeBanner で下ろす）。</summary>
        public bool BannerPending { get; private set; }
        /// <summary>直近の試合結果をUIが未表示か。</summary>
        public bool ResultPending { get; private set; }
        public PlayerMatchOutcome LastOutcome { get; private set; }

        /// <summary>
        /// 直前に終了した大会の後始末（週送り・通知フィード）がまだ済んでいなければその情報を持つ（issue #139）。
        /// モード自体は敗退/優勝を検知した瞬間に <see cref="Mode"/>=Normal へ戻すが、時計送りと通知は
        /// 従来どおり結果モーダルを閉じたタイミング（<see cref="ConsumeTournamentWrapUp"/>）で行う。
        /// </summary>
        public TournamentWrapUp? PendingTournamentWrapUp { get; private set; }

        /// <summary>
        /// 自校敗退直後、残りブラケットの背景消化（<see cref="BracketFinishSim"/>, issue #529）が終わるまで
        /// 保持する進行体（優勝校未確定の間だけ非null）。<see cref="Runner"/> は敗退確定と同時に null化する
        /// （画面遷移をブロックしないため）が、通算戦績の畳み込み（<see cref="Records"/>.FoldTournament）は
        /// ブラケット全カード確定後でないと集計できないため、別途ここへ確定時点の Runner/Kind/Year を控えて
        /// 消化完了後に確定させる。
        /// </summary>
        private volatile ITournamentRunner _bracketFoldRunner;
        private TournamentKind _bracketFoldKind;
        private int _bracketFoldYear;
        /// <summary>畳み込み待ちに控えた、敗退した時点（3年生込み）の自校の強さ（issue #2487）。</summary>
        private double _bracketFoldSelfStrength;

        /// <summary>
        /// 残りブラケットの背景消化中で、通算戦績（FoldTournament）がまだ確定していないか。
        /// true の間はセーブを抑止する（<see cref="SaveGameIO.CanSave"/>）。
        /// </summary>
        public bool BracketFoldPending => _bracketFoldRunner != null;

        /// <summary>畳み込み待ちの大会で自校が済ませた試合。進行体は背景で書き換わるので、渡す前に写しておく（issue #2423）。</summary>
        private IReadOnlyList<BracketMatch> _bracketFoldManagerMatches = Array.Empty<BracketMatch>();

        /// <summary>
        /// 画面に出す自校の通算（issue #2423）。<see cref="Records"/> の累計は大会の終わりにまとめて積まれるので、
        /// 進行中（または畳み込み待ち）の大会で済ませた試合の勝敗を足した写しを返す。
        /// 名声の計算・転任の締めなど、確定した累計が要る所は <see cref="Records"/> を直接読む。
        /// </summary>
        public SchoolRecord ManagerRecordToShow()
        {
            var id = NationService.ManagerSchoolId;
            var record = Records.For(id);
            if (BracketFoldPending) record = record.WithInProgress(id, _bracketFoldManagerMatches, _bracketFoldKind);
            if (Runner != null) record = record.WithInProgress(id, Runner.BuildBracketView().Matches, Kind);
            return record;
        }

        /// <summary>
        /// 自校選手の成績ストア（通算＝永続／今大会＝大会ごとリセット）。純エンジンの集計器を横断状態として保持。
        /// 詳細シムで回った自校戦のボックススコアを PlayMatch で畳み込む。スタメン画面の成績欄はこれを引く。
        /// </summary>
        public PlayerStatStore Stats { get; private set; } = new PlayerStatStore();

        /// <summary>
        /// 学校ごとの通算戦績（公式戦勝敗・甲子園出場回数, issue #84）。Stats と同様に大会をまたいで永続する。
        /// 大会終了時にブラケット全試合（自校戦＋裏試合）を <see cref="ExitTournamentIfFinished"/> で畳み込む。
        /// </summary>
        public SchoolRecordBook Records { get; private set; } = new SchoolRecordBook();

        /// <summary>
        /// 監督の赴任履歴（歴任校。issue #980）。<see cref="Records"/> の自校バケットは転任をまたいでも
        /// 単一の累計のままなので、ここで赴任ごとの基準値・退任済みの戦績を別に持つ。
        /// </summary>
        public ManagerPostingHistory PostingHistory { get; private set; } = new ManagerPostingHistory();

        /// <summary>
        /// 自校の歴代大会結果（issue #600・設計書06 §3.9）。<see cref="Records"/> が累計へ畳んで捨てる
        /// 「年度ごとの1行」を残す台帳＝記録タブの「歴代大会結果」の源。
        /// </summary>
        public TournamentHistory History { get; private set; } = new TournamentHistory();

        /// <summary>
        /// 自校の公式戦の戦績（issue #1413）。1試合ごとの記録を全部残す＝記録画面の［戦績］と、過去の試合の
        /// 結果画面の源。主語は学校（転任で去った学校の戦績は旧校のキーへ付け替わる・issue #1261 と同じ）。
        /// </summary>
        public MatchRecordBook MatchHistory { get; private set; } = new MatchRecordBook();

        /// <summary>
        /// 注目試合（自校の全試合＋自県の上位ティア校＋甲子園）の再生データ（issue #1580）。試合の中身ではなく、
        /// 同じエンジンで解き直すための入力（開始乱数状態・両校の出場メンバーと能力・試合設定・采配の決定列）を残す。
        /// 残す期間は MatchReplayPolicy による（自校の公式戦＝全履歴・自校の練習試合＝今年度だけ・他校＝直近2年・版違いは捨てる。OPEN-QUESTIONS Q15 未決3）。閲覧画面は別 issue。
        /// </summary>
        public MatchReplayBook MatchReplays { get; private set; } = new MatchReplayBook();

        /// <summary>
        /// 自校の試合（公式戦と練習試合）の1球・1打席・1打球の記録（設計書24・issue #1912）。分析の指標はここから計算する。
        /// </summary>
        public AnalyticsEventStore Analytics { get; private set; } = new AnalyticsEventStore();

        /// <summary>成績から見える特徴の会話を話した記録（issue #3672）。</summary>
        public List<TraitTalkRecord> TraitTalks { get; private set; } = new List<TraitTalkRecord>();

        /// <summary>いま解いている自校の一戦の入力の控え（<see cref="PlayerMatchResolver"/> が積み、終局の記録が取り出す）。</summary>
        public PendingOwnReplay PendingReplay { get; set; }

        /// <summary>
        /// 試合前スタメン設定（打順・守備位置・DH・先発）。試合開始フローのスタメン画面で確定して書き込む。
        /// null＝未設定（RosterTeamBuilder.Build の自動編成へフォールバック）。
        /// </summary>
        public LineupSpec Lineup { get; set; }

        /// <summary>
        /// 前の試合で確定したスタメンの記憶（issue lineup-carry-over-previous-game）。スタメン設定画面が
        /// 既定として復元する（打順・守備位置・DH・先発）。<see cref="Lineup"/> と違い選手IDで持つ純データで
        /// **セーブに載る**（v14）＝ロード後も引き継ぐ。null＝まだ一度も確定していない（自動シード）。
        /// </summary>
        public LineupMemory LastLineup { get; set; }

        /// <summary>
        /// 練習試合のBチームで前に確定したスタメン（issue #3662・セーブ v67）。<see cref="LastLineup"/>（Aチームと公式戦）
        /// とは別に覚える＝Bチームで戦っても、公式戦のスタメンと守備練習で伸ばす位置は変わらない。
        /// </summary>
        public LineupMemory LastPracticeBLineup { get; set; }

        /// <summary>覚えているスタメンをすべて捨てる（引退・転任で顔ぶれが変わったとき）。</summary>
        public void ForgetLineups()
        {
            LastLineup = null;
            LastPracticeBLineup = null;
        }

        /// <summary>
        /// チームの勢い段階（0〜3、issue #863）。自校の公式戦だけで増減する（練習試合・AI校・裏試合は
        /// 常に0のまま触らない）。大会の進行状態として**セーブに載る**（v24）＝ロード後も引き継ぐ。
        /// 大会の敗退・大会の終了（<see cref="ExitTournamentIfFinished"/>）で0に戻す。
        /// </summary>
        public int MomentumLevel { get; private set; }

        /// <summary>
        /// 次の公式戦1試合だけ自校側のプレッシャー指数に足す点（マスコミ取材・設計書02 §3.1・issue #1467 P2）。
        /// 公式戦を1試合終えると0へ戻す（練習試合では消えない）。**セーブに載る**。
        /// </summary>
        public int PendingMatchPressure { get; private set; }

        /// <summary>取材などで次の公式戦のプレッシャーを積む（重ねても積み増さない＝大きい方）。</summary>
        public void AddPendingMatchPressure(int points)
            => PendingMatchPressure = System.Math.Max(PendingMatchPressure, points);

        private static readonly MomentumCoefficients MomentumCoeff = new();

        /// <summary>
        /// 自校のバッテリーの積み重ね（設計書23 §2.3・issue #933）。投手ID×捕手IDの組ごとに一緒に守ったイニング数
        /// （公式戦1・練習試合0.5）。**セーブに載る**（v28）。卒業・転校した選手の組は試合へ渡す前と保存の前に消す。
        /// </summary>
        public BatteryLedger BatteryLedger { get; private set; } = new BatteryLedger();

        private static readonly BatteryChemistryCoefficients ChemistryCoeff = new BatteryChemistryCoefficients();

        /// <summary>
        /// 自校の結束の出来事による上下 ΔU（設計書23 §3.3・issue #934）。合宿で上がり、週ごとに10%ずつ0へ戻る。
        /// **セーブに載る**（v29）。AI校は持たない（顔ぶれの土台だけ＝Q40）。
        /// </summary>
        public double CohesionDelta { get; private set; }

        private static readonly CohesionCoefficients CohesionCoeff = new CohesionCoefficients();

        /// <summary>結束の係数（C#既定＝data/coefficients.yaml cohesion:）。選手間イベントの好転の確率（issue #945）も読む。</summary>
        public static CohesionCoefficients CohesionCoefficientsInUse => CohesionCoeff;

        /// <summary>週送りで1週ぶん進める（<see cref="GameClock"/> の EnterWeek が呼ぶ。合宿週なら上乗せ）。</summary>
        public void AdvanceCohesionWeek(int week, SeasonCalendar calendar)
            => CohesionDelta = Cohesion.AdvanceWeek(CohesionDelta, week, calendar, CohesionCoeff);

        /// <summary>
        /// 今年度に見送った合宿（issue #1482）。夏冬の合宿週の頭にマネージャーが聞き、「しない」を選ぶと立つ。
        /// 倍率（<see cref="TrainingWeek"/>）・年度末の費用（<see cref="ManagerService.ApplyYearlyGrowth"/>）・結束の上乗せが
        /// すべてなくなる。決めていない間は「行う」＝従来どおり。**セーブに載る**（v49）。年度末の総括のあとに落とす。
        /// </summary>
        public CampSkips CampSkips { get; private set; }

        /// <summary>
        /// 合宿の決断を記録する。見送るなら、週の頭に <see cref="AdvanceCohesionWeek"/> が上乗せした結束を取り戻す
        /// （合宿をしなかった週と同じ値になる）。同じ合宿を二度決めても結束を二重に戻さない。
        /// </summary>
        public void DecideCamp(bool winter, bool attend)
        {
            var skipped = !attend;
            if (CampSkips.IsSkipped(winter) == skipped) return;
            CampSkips = CampSkips.With(winter, skipped);
            if (skipped) CohesionDelta = Cohesion.SkipCamp(CohesionDelta, winter, CohesionCoeff);
            else CohesionDelta = Cohesion.ClampDelta(Cohesion.AfterCamp(CohesionDelta, winter, CohesionCoeff));
        }

        /// <summary>
        /// 今年度の合宿費として会話で見せて決まった額（issue #2294）。合宿の費用は収入に比例するので、合宿を聞いたとき
        /// （夏・冬の合宿週）の信頼度・名声で決まった額を固定し、年度末の総括でその額を引く＝会話の額と引く額が一致する。
        /// **セーブに載る**（版数は上げない・項目が無い旧セーブは未決定）。年度末の総括のあとに落とす。
        /// </summary>
        public CampCosts CampCosts { get; private set; }

        /// <summary>合宿費をその年度の額として固定する（すでに決まっていれば何もしない＝最初に見せた額のまま）。</summary>
        public double FixCampCost(bool winter, double cost)
        {
            if (CampCosts.For(winter) is double fixedCost) return fixedCost;
            CampCosts = CampCosts.With(winter, cost);
            return cost;
        }

        /// <summary>年度末の総括で費用を引いたあと、見送りと合宿費の記録を落とす（次の年度は「行う」・未決定から）。</summary>
        public void ResetCampSkips()
        {
            CampSkips = CampSkips.None;
            CampCosts = CampCosts.None;
        }

        /// <summary>
        /// 春季大会を辞退した年度（<see cref="GameClock.YearIndex"/>・issue #1813）。0＝辞退していない。開幕の1週前に
        /// マネージャーが聞き（<see cref="SeasonCalendar.SpringEntryAskWeek"/>）、「辞退する」を選ぶとその年度が入る。
        /// 年度で持つので次の年度の春には自然に効かなくなる（落とす処理は要らない）。**セーブに載る**（版数は上げない）。
        /// </summary>
        public int SpringDeclinedYear { get; private set; }

        /// <summary>今年度の春季大会を辞退したか。辞退した年は春季県大会に入らず、夏はノーシードになる。</summary>
        public bool SpringDeclinedThisYear => SpringDeclinedYear == GameClock.YearIndex;

        /// <summary>春季大会に出る／辞退するを記録する（同じ年に選び直しても最後の選択が残る）。</summary>
        public void DecideSpring(bool enter) => SpringDeclinedYear = enter ? 0 : GameClock.YearIndex;

        /// <summary>
        /// 春季地区予選を免除されて春季県大会から出る学校ID（前年秋の県大会の上位・自校は <see cref="NationService.ManagerSchoolId"/>）と、
        /// 使う年度（<see cref="GameClock.YearIndex"/>）。秋季県大会の順位が決まったときに次の年度ぶんを控える（issue #1819）。セーブに載る。
        /// </summary>
        public IReadOnlyList<int> SpringExemptIds { get; private set; } = Array.Empty<int>();
        public int SpringExemptYear { get; private set; }

        /// <summary>今年度の春季地区予選の免除校（年度が違う控えは空）。</summary>
        public IReadOnlyList<int> SpringExemptIdsThisYear
            => SpringExemptYear == GameClock.YearIndex ? SpringExemptIds : Array.Empty<int>();

        /// <summary>秋季県大会の順位から、翌年度の春季地区予選の免除校（上位 N 校・N は県の spring.exempt_autumn_top）を控える。</summary>
        private void CaptureSpringExempt(IReadOnlyList<int> autumnPlacementIds)
        {
            var top = DistrictPlanProvider.SpringExemptTopOf(NationService.PrefectureId);
            SpringExemptIds = top > 0 && autumnPlacementIds != null
                ? autumnPlacementIds.Take(top).ToList() : new List<int>();
            SpringExemptYear = GameClock.YearIndex + 1;
        }

        /// <summary>
        /// 転任で免除校の控えを付け替える（issue #2362）。自校の専用 ID（-1）は旧校の新しい ID へ、転任先の ID は自校の専用 ID へ。
        /// 県を跨ぐ転任は空にする。<see cref="NationService.SetSchoolIdentity"/> の前（旧校の県がまだ本拠県のとき）に呼ぶ。
        /// </summary>
        public void HandOverSpringExempt(int oldSchoolId, int targetSchoolId, bool samePrefecture)
            => SpringExemptIds = SpringExemptTransfer.Remap(
                SpringExemptIds, NationService.ManagerSchoolId, oldSchoolId, targetSchoolId, samePrefecture);

        /// <summary>
        /// 転任で、終わった県大会（春・夏・秋）の順位の控えを付け替える。自校の専用 ID（-1）は旧校の新しい ID へ、転任先の ID は自校の
        /// 専用 ID へ＝大会・全国の画面で、前の学校の成績が今の学校の成績として並ばない。県を跨ぐ転任では、控えは前の県の順位なので空にする
        /// （どれも次に使うのは、その年度の同じ大会が終わって入れ直された後）。
        /// </summary>
        public void HandOverPrefecturePlacements(int oldSchoolId, int targetSchoolId, bool samePrefecture)
        {
            List<int> Map(IReadOnlyList<int> ids) => ids == null || !samePrefecture ? null
                : SchoolIdHandover.Remap(ids, NationService.ManagerSchoolId, oldSchoolId, targetSchoolId);
            LastSummerPlacementIds = Map(LastSummerPlacementIds);
            LastAutumnPlacementIds = Map(LastAutumnPlacementIds);
            LastSpringPlacementIds = Map(LastSpringPlacementIds);
            if (SpringSeedRanks != null)
                SpringSeedRanks = samePrefecture
                    ? SeedRanking.RanksFromPlacement(Map(SpringSeedRanks.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToList()))
                    : null;
        }

        /// <summary>自校が出場しなかった春季県大会（地区予選の進出圏外・issue #1819）を同期解決した順位を控える。</summary>
        public void SetSpectatedSpringPlacement(IReadOnlyList<int> placementIds)
        {
            LastSpringPlacementIds = placementIds != null ? new List<int>(placementIds) : null;
            if (LastSpringPlacementIds != null)
                SetSpringSeedRanks(GameClock.YearIndex, SeedRanking.RanksFromPlacement(LastSpringPlacementIds));
        }

        /// <summary>
        /// 転任で学校の状態を新しい学校の0へ戻す（issue #2559）: 結束の上下 ΔU・取材のプレッシャーの保留。
        /// 結束は学校ごとの状態＝面識の無い新しい部へ前の学校の上下を持ち込まない（設計書23 §3.1）。
        /// </summary>
        public void ResetSchoolStateForTransfer()
        {
            CohesionDelta = 0.0;
            PendingMatchPressure = 0;
        }

        /// <summary>結束を直接動かす（合宿の夜の語らいなど、効果つきの結果。issue #1482）。</summary>
        public void AddCohesion(double delta)
            => CohesionDelta = Cohesion.ClampDelta(Cohesion.AfterEvent(CohesionDelta, delta));

        /// <summary>
        /// 選手間イベントの好転・悪化（不和解消・サボり等）で結束を動かす。振れ幅は対応ごとに違う
        /// （issue #1599・叱る＝大きく振れる／話を聞く＝小さく安全／主将に任せる＝主将の統率力 <paramref name="captainPower"/> 次第）。
        /// </summary>
        public void ApplyCohesionEvent(KokoSim.Engine.Season.Events.EventStance stance, bool improved, double? captainPower)
        {
            var eventDelta = KokoSim.Engine.Season.Events.EventChoiceResolver.CohesionDelta(stance, improved, captainPower, CohesionCoeff);
            CohesionDelta = Cohesion.ClampDelta(Cohesion.AfterEvent(CohesionDelta, eventDelta));
        }

        /// <summary>在籍していない選手を含む組を消す（卒業・転校・新チーム）。</summary>
        private void PruneBatteryLedger()
            => BatteryLedger.Prune(RosterService.Roster.Select(p => p.Id));

        /// <summary>試合へ渡すバッテリーの記録（在籍者だけ）。<see cref="PlayerMatchResolver.BuildManagerTeam"/> が使う。</summary>
        public IReadOnlyDictionary<(int PitcherId, int CatcherId), double> BatteryInningsForMatch()
        {
            PruneBatteryLedger();
            return BatteryLedger.Snapshot();
        }

        /// <summary>自校の1試合ぶんのバッテリーのイニングを積む（公式戦1・練習試合0.5＝Q38）。</summary>
        private void ApplyBatteryInnings(GameResult detail, bool managerWasAway, bool isOfficial)
            => BatteryLedger.AddGame(detail, managerWasAway, isOfficial, ChemistryCoeff);

        // 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072）用の係数。実戦成長と同じ既定値運用。
        private static readonly KokoSim.Engine.Match.Batting.BattingCoefficients LeftExperienceCoeff =
            new KokoSim.Engine.Match.Batting.BattingCoefficients();

        /// <summary>
        /// 対左投手経験の実戦蓄積（issue #1072）。実戦成長（<see cref="ApplyMatchGrowth"/>）・バッテリーの積み重ね
        /// （<see cref="ApplyBatteryInnings"/>）と同じ合流点・同じ公式戦/練習試合の区分で適用する。
        /// </summary>
        private void ApplyLeftExperienceGrowth(GameResult detail, bool managerWasAway, bool isOfficial)
            => KokoSim.Engine.Season.LeftExperienceGrowthModel.Apply(
                detail, managerWasAway, RosterService.Roster, isOfficial, LeftExperienceCoeff);
        private readonly List<int> _momentumNotices = new List<int>();

        /// <summary>
        /// 公式戦の後に勢いを更新する（大舞台・怪我と同じ合流点。練習試合は呼ばない）。増えたときだけ
        /// 通知フィード用に新しい段階を控える（<see cref="DrainMomentumNotices"/>）。
        /// </summary>
        private void ApplyMomentum(GameResult detail, bool managerWasAway, int opponentId)
        {
            var selfStrength = NationService.ManagerSchool().Strength;
            var opponent = NationService.SchoolById(opponentId);
            // 相手が引けない（裏試合扱い等）ときは格上撃破の判定ができないので同格扱い＝サヨナラ/逆転の
            // 加点だけが効く（大舞台の化けと同じ「引けなければ同格扱い」の方針）。
            var opponentStrength = opponent?.Strength ?? selfStrength;
            var next = MomentumModel.NextLevel(MomentumLevel, detail, managerWasAway, selfStrength, opponentStrength, MomentumCoeff);
            if (next == MomentumLevel) return;
            MomentumLevel = next;
            _momentumNotices.Add(next);
        }

        /// <summary>勢いが上がった結果（新しい段階）を取り出して空にする（通知フィード用）。</summary>
        public List<int> DrainMomentumNotices()
        {
            var list = new List<int>(_momentumNotices);
            _momentumNotices.Clear();
            return list;
        }

        /// <summary>
        /// 試合開始フローの中継フラグ。試合日「はい」でスタメン設定画面へ遷移する際に true。対戦カード画面
        /// （MatchPreview）の「試合開始」が <see cref="MatchStartFlow.Begin"/> でこれを消費して自校戦を始める
        /// （issue #325: ホームは中継しない）。キャンセルで false。開始に失敗した場合（二重起動）は戻される。
        /// </summary>
        public bool AwaitingMatchStart { get; set; }

        public bool InTournament => Mode == GameMode.Tournament && Runner != null;

        /// <summary>背番号・ベンチ入りを固めている間（自校が大会に残っている間）。メンバー設定画面はこれだけを見る。</summary>
        public bool UniformNumbersLocked => InTournament && UniformNumberLock.IsLocked(Runner);

        // ===== 観るだけの甲子園（自校が出場していない年・設計書05 §1.1a） =====
        // 自校が県予選で敗退しても甲子園は開催され、展望とトーナメント表は閲覧できる（オーナー決定 2026-08-21）。
        // 対話モード（Mode=Tournament）には入らない＝プレイヤーは通常どおり週を進め、その経過日ぶんだけ
        // ブラケットが消化される。進行体はセーブに載る（載せないとロード後に優勝校が永久に決まらない）。

        /// <summary>観るだけの甲子園の進行体。null＝開催していない（自校が出場した年は <see cref="Runner"/> 側）。</summary>
        public TournamentRunner KoshienRunner { get; private set; }

        /// <summary>観るだけの甲子園の出場校（49代表）。</summary>
        public IReadOnlyList<School> KoshienField { get; private set; } = Array.Empty<School>();

        /// <summary>観るだけの甲子園の大会名。</summary>
        public string KoshienTitle { get; private set; } = "";

        /// <summary>観るだけの甲子園の大会内経過日（開幕=0日目）。週送りで +7。</summary>
        public int KoshienDay { get; private set; }

        /// <summary>観るだけの甲子園の総ラウンド数（日程を引くための母数）。</summary>
        private int _koshienTotalRounds;

        /// <summary>観るだけの甲子園が開催中か（展望・トーナメント表の閲覧可否）。</summary>
        public bool HasSpectatedKoshien => KoshienRunner != null;

        // ===== 観るだけのセンバツ（自校が選ばれていない年・設計書05 §1.5b） =====
        // 神宮大会が終わった時点で32校は確定済み（<see cref="PendingSenbatsuFieldIds"/>）だが、実際の
        // 開始は開幕日が入る暦週から（<see cref="PendingSenbatsuOpeningFieldIds"/>・issue #1864）。
        // 選考発表週（<see cref="SeasonCalendar.SenbatsuAnnounceWeek"/>）は読み上げるだけで開始しない。
        // 観戦は夏の甲子園と同型（週送りで日程どおりブラケットが埋まる）。

        /// <summary>選考発表を待つセンバツ32校（校ID・順位は問わない）。空＝未確定 or 発表済み。</summary>
        public List<int> PendingSenbatsuFieldIds { get; private set; } = new List<int>();

        /// <summary>
        /// 選考発表待ちの大会（ホームのカウントダウン用・
        /// <see cref="SeasonCalendar.NextTournament(int, IReadOnlyCollection{TournamentKind})"/> へ渡す）。
        /// <b>控えの32校は見ない</b>＝選ばれたかどうかを発表前に表示へ漏らさない（issue #1863）。
        /// 見るのは「候補か（秋の地区大会に出たか）」だけで、選出・選外のどちらでも同じ値を返す。
        ///
        /// <para>地区大会・神宮大会の開幕待ち（<see cref="PendingRegionalOpeningFieldIds"/>／
        /// <see cref="PendingJinguOpeningFieldIds"/>・issue #1847）はここに乗せない＝
        /// <see cref="SeasonCalendar.NextTournament(int, IReadOnlyCollection{TournamentKind})"/> は
        /// 「決まっていれば残り0＝開催中」の前提（即座連鎖）のままで、間隔が空く開幕待ちの残り週は
        /// <c>GameClock.NextTournament</c> 側が <see cref="PendingRegionalOpeningHasManager"/>／
        /// <see cref="PendingJinguOpeningHasManager"/> を直接見て計算する。</para>
        /// </summary>
        public IReadOnlyCollection<TournamentKind> EnteredUpcomingKinds
            => PendingSenbatsuFieldIds.Count > 0 && SenbatsuEntry.ManagerEnteredRegional()
                ? new[] { TournamentKind.SenbatsuKoshien }
                : Array.Empty<TournamentKind>();

        /// <summary>選考発表時点の神宮枠地区（表示用）。空文字＝該当なし。</summary>
        public string PendingSenbatsuJinguRegion { get; private set; } = "";

        /// <summary>自校が21世紀枠で選ばれたか（issue #1866・オーナー決定2026-12-01「自校が選ばれたとき専用の会話」）。
        /// 一般選考で選ばれた年は false。<see cref="SenbatsuEntry.Announce"/> が読んで専用の会話を出し分ける。</summary>
        public bool PendingSenbatsuManagerIsCentury { get; private set; }

        /// <summary>直近のセンバツで21世紀枠で選ばれた校の校ID（issue #1937）。大会展望・パンフレットの「21世紀枠」の印に使う。
        /// 選考（<see cref="SenbatsuEntry.ContinueFrom"/>）で書き、次の年の選考まで持つ＝発表から大会が終わるまで印を出せる。</summary>
        public List<int> SenbatsuCenturyIds { get; private set; } = new List<int>();

        /// <summary>21世紀枠で選ばれた校を控える（issue #1937）。</summary>
        public void SetSenbatsuCenturyIds(IEnumerable<int> ids)
            => SenbatsuCenturyIds = ids != null ? new List<int>(ids) : new List<int>();

        /// <summary>直近のセンバツの出場校が、秋の大会で何番目だったか（大会展望の「九州大会優勝」・issue #3428）。選考で書き、次の年の選考まで持つ。
        /// 元になる自地区の順位は選考発表で消える（<see cref="ClearRegionalPlacement"/>）ので、ここに控えてセーブに載せる。</summary>
        public List<SchoolPlacing> SenbatsuPlacings { get; private set; } = new List<SchoolPlacing>();

        /// <summary>センバツの出場校の秋の順位を控える（issue #3428）。</summary>
        public void SetSenbatsuPlacings(IEnumerable<SchoolPlacing> placings)
            => SenbatsuPlacings = placings != null ? new List<SchoolPlacing>(placings) : new List<SchoolPlacing>();

        // ===== 発表済み・開幕週待ちのセンバツ（issue #1864） =====
        // 選考発表週（第42週）は発表の場面だけを出して通常モードに戻り、開幕日（既定3月19日）が入る
        // 暦週になったら大会モード（自校選出）／観るだけのセンバツ（選外・非候補）へ入る。その間の控え。

        /// <summary>発表済み・開幕週待ちのセンバツ32校。空＝控えなし（未発表 or 開幕済み）。</summary>
        public List<int> PendingSenbatsuOpeningFieldIds { get; private set; } = new List<int>();

        /// <summary>控えているセンバツの大会名（発表時点で確定・開幕時にも同じ文言を使う）。</summary>
        public string PendingSenbatsuOpeningTitle { get; private set; } = "";

        /// <summary>控えているセンバツの発表時点の年度。</summary>
        public int PendingSenbatsuOpeningYearIndex { get; private set; }

        /// <summary>発表済み・開幕待ちのセンバツに自校が選ばれているか（トップバーの「開幕まで残り○週」判定用）。</summary>
        public bool PendingSenbatsuOpeningHasManager
            => PendingSenbatsuOpeningFieldIds.Contains(NationService.ManagerSchoolId);

        /// <summary>
        /// 転任でセンバツの出場校の控えを付け替える（issue #2464）。出場権は学校に付く: 自校の専用 ID（-1）は旧校の新しい ID へ、
        /// 転任先の ID は自校の専用 ID へ。センバツは全国の大会なので、県を跨いでも控えは残す（春季の免除校 #2362 と違う点）。
        /// </summary>
        public void HandOverSenbatsuField(int oldSchoolId, int targetSchoolId)
        {
            PendingSenbatsuFieldIds = SchoolIdHandover.Remap(PendingSenbatsuFieldIds, NationService.ManagerSchoolId, oldSchoolId, targetSchoolId);
            SenbatsuCenturyIds = SchoolIdHandover.Remap(SenbatsuCenturyIds, NationService.ManagerSchoolId, oldSchoolId, targetSchoolId);
            SenbatsuPlacings = SenbatsuPlacings.ConvertAll(p => p with
            {
                SchoolId = SchoolIdHandover.Map(p.SchoolId, NationService.ManagerSchoolId, oldSchoolId, targetSchoolId),
            });
            PendingSenbatsuOpeningFieldIds = SchoolIdHandover.Remap(PendingSenbatsuOpeningFieldIds, NationService.ManagerSchoolId, oldSchoolId, targetSchoolId);
        }

        /// <summary>選考発表の直後に、開幕週まで控える（<see cref="SenbatsuEntry.Announce"/> から呼ぶ）。</summary>
        public void SetPendingSenbatsuOpening(IReadOnlyList<int> fieldIds, string title, int yearIndex)
        {
            PendingSenbatsuOpeningFieldIds = new List<int>(fieldIds);
            PendingSenbatsuOpeningTitle = title ?? "";
            PendingSenbatsuOpeningYearIndex = yearIndex;
        }

        /// <summary>開幕週に入ったら、控えを消費する（<see cref="SenbatsuEntry.OpenIfPending"/> から呼ぶ）。</summary>
        public void ClearPendingSenbatsuOpening()
        {
            PendingSenbatsuOpeningFieldIds = new List<int>();
            PendingSenbatsuOpeningTitle = "";
            PendingSenbatsuOpeningYearIndex = 0;
        }

        // ===== 発表済み・開幕週待ちの地区大会／明治神宮大会（issue #1847） =====
        // 秋季県大会・地区大会の後始末で出場校・シード（年度から機械的に導く乱数の種）は確定済みだが、
        // 開幕日までの間隔（TournamentDate.GapWeeksBeforeOpening）が1週以上空くときは通常モードへ戻し、
        // 開幕日が入る暦週まで控える（間隔が無ければ従来どおり即座に連鎖する・設計書05 §1.5b）。
        // 形はセンバツの開幕待ち（PendingSenbatsuOpening*）と同じ。

        /// <summary>開幕週待ちの地区大会の出場校。空＝控えなし（未確定 or 開幕済み）。</summary>
        public List<int> PendingRegionalOpeningFieldIds { get; private set; } = new List<int>();

        /// <summary>控えている地区大会の大会名（確定時点で確定・開幕時にも同じ文言を使う）。</summary>
        public string PendingRegionalOpeningTitle { get; private set; } = "";

        /// <summary>控えている地区大会の確定時点の年度。</summary>
        public int PendingRegionalOpeningYearIndex { get; private set; }

        /// <summary>開幕待ちの地区大会に自校が出場するか（トップバーの「開幕まで残り○週」判定用）。</summary>
        public bool PendingRegionalOpeningHasManager
            => PendingRegionalOpeningFieldIds.Contains(NationService.ManagerSchoolId);

        /// <summary>秋季県大会の後始末の直後に、開幕週まで控える（<see cref="RegionalEntry.Start"/> から呼ぶ）。</summary>
        public void SetPendingRegionalOpening(IReadOnlyList<int> fieldIds, string title, int yearIndex)
        {
            PendingRegionalOpeningFieldIds = new List<int>(fieldIds);
            PendingRegionalOpeningTitle = title ?? "";
            PendingRegionalOpeningYearIndex = yearIndex;
        }

        /// <summary>開幕週に入ったら、控えを消費する（<see cref="RegionalEntry.OpenIfPending"/> から呼ぶ）。</summary>
        public void ClearPendingRegionalOpening()
        {
            PendingRegionalOpeningFieldIds = new List<int>();
            PendingRegionalOpeningTitle = "";
            PendingRegionalOpeningYearIndex = 0;
        }

        /// <summary>開幕週待ちの明治神宮大会の出場校（先頭が自地区の王者）。空＝控えなし（未確定 or 開幕済み）。</summary>
        public List<int> PendingJinguOpeningFieldIds { get; private set; } = new List<int>();

        /// <summary>控えている明治神宮大会の大会名。</summary>
        public string PendingJinguOpeningTitle { get; private set; } = "";

        /// <summary>控えている明治神宮大会の確定時点の年度。</summary>
        public int PendingJinguOpeningYearIndex { get; private set; }

        /// <summary>
        /// 控えている明治神宮大会の、確定時点の自地区の順位付き出場校ID（先頭が地区王者）。地区王者が
        /// 自校でないとき（観ずに同期解決）のセンバツ選考（<see cref="SenbatsuEntry.ContinueFrom"/>）が使う。
        /// <see cref="PendingJinguOpeningFieldIds"/>（神宮大会10校）とは別物＝控えのあいだ
        /// <see cref="MyRegionPlacementIds"/> の変化（将来の転任等）に引かれないよう独立に持つ（issue #1847）。
        /// </summary>
        public List<int> PendingJinguOpeningMyRegionPlacementIds { get; private set; } = new List<int>();

        /// <summary>開幕待ちの明治神宮大会に自校が出場するか（地区王者のときだけ）。</summary>
        public bool PendingJinguOpeningHasManager
            => PendingJinguOpeningFieldIds.Contains(NationService.ManagerSchoolId);

        /// <summary>地区大会の後始末の直後に、開幕週まで控える（<see cref="JinguEntry.ContinueFrom"/> から呼ぶ）。</summary>
        public void SetPendingJinguOpening(
            IReadOnlyList<int> fieldIds, string title, int yearIndex, IReadOnlyList<int> myRegionPlacementIds)
        {
            PendingJinguOpeningFieldIds = new List<int>(fieldIds);
            PendingJinguOpeningTitle = title ?? "";
            PendingJinguOpeningYearIndex = yearIndex;
            PendingJinguOpeningMyRegionPlacementIds = new List<int>(myRegionPlacementIds ?? Array.Empty<int>());
        }

        /// <summary>開幕週に入ったら、控えを消費する（<see cref="JinguEntry.OpenIfPending"/> から呼ぶ）。</summary>
        public void ClearPendingJinguOpening()
        {
            PendingJinguOpeningFieldIds = new List<int>();
            PendingJinguOpeningTitle = "";
            PendingJinguOpeningYearIndex = 0;
            PendingJinguOpeningMyRegionPlacementIds = new List<int>();
        }

        // ===== 春季地区大会の開幕週待ち（issue #2300） =====
        // 秋の地区大会（上の PendingRegionalOpening*・#1847）と同じ形。春季県大会（4月）の後始末で出場校は
        // 確定済みだが、開幕日（spring_regional_open_month/day＝既定5月17日）まで1週以上空くときは通常モードへ戻し、
        // 開幕日が入る暦週まで控える。春季地区大会は自校が出場枠に入ったときしか開かない＝控えには必ず自校が居る。

        /// <summary>開幕週待ちの春季地区大会の出場校。空＝控えなし（未確定 or 開幕済み）。</summary>
        public List<int> PendingSpringRegionalOpeningFieldIds { get; private set; } = new List<int>();

        /// <summary>控えている春季地区大会の大会名（確定時点の文言を開幕時にも使う）。</summary>
        public string PendingSpringRegionalOpeningTitle { get; private set; } = "";

        /// <summary>控えている春季地区大会の確定時点の年度。</summary>
        public int PendingSpringRegionalOpeningYearIndex { get; private set; }

        /// <summary>開幕待ちの春季地区大会に自校が出場するか（トップバーの「開幕まで残り○週」判定用）。</summary>
        public bool PendingSpringRegionalOpeningHasManager
            => PendingSpringRegionalOpeningFieldIds.Contains(NationService.ManagerSchoolId);

        /// <summary>春季県大会の後始末の直後に、開幕週まで控える（<see cref="SpringRegionalEntry.EnterAfterPrefectureTournament"/> から呼ぶ）。</summary>
        public void SetPendingSpringRegionalOpening(IReadOnlyList<int> fieldIds, string title, int yearIndex)
        {
            PendingSpringRegionalOpeningFieldIds = new List<int>(fieldIds);
            PendingSpringRegionalOpeningTitle = title ?? "";
            PendingSpringRegionalOpeningYearIndex = yearIndex;
        }

        /// <summary>開幕週に入ったら、控えを消費する（<see cref="SpringRegionalEntry.OpenIfPending"/> から呼ぶ）。</summary>
        public void ClearPendingSpringRegionalOpening()
        {
            PendingSpringRegionalOpeningFieldIds = new List<int>();
            PendingSpringRegionalOpeningTitle = "";
            PendingSpringRegionalOpeningYearIndex = 0;
        }

        /// <summary>観るだけのセンバツの進行体。null＝開催していない（自校が出場した年は <see cref="Runner"/> 側）。</summary>
        public TournamentRunner SenbatsuRunner { get; private set; }

        /// <summary>観るだけのセンバツの出場校（32代表）。</summary>
        public IReadOnlyList<School> SenbatsuField { get; private set; } = Array.Empty<School>();

        /// <summary>観るだけのセンバツの大会名。</summary>
        public string SenbatsuTitle { get; private set; } = "";

        /// <summary>観るだけのセンバツの大会内経過日（開幕=0日目）。週送りで +7。</summary>
        public int SenbatsuDay { get; private set; }

        private int _senbatsuTotalRounds;

        /// <summary>観るだけのセンバツが開催中か（展望・トーナメント表の閲覧可否）。</summary>
        public bool HasSpectatedSenbatsu => SenbatsuRunner != null;

        /// <summary>
        /// 観るだけのセンバツが決着した直後に1回だけ立つ優勝校名（<see cref="ConsumeKoshienResult"/> と同型）。
        /// </summary>
        public string PendingSenbatsuChampion { get; private set; }

        /// <summary>センバツ選考結果を控える（<see cref="JinguEntry"/> から呼ぶ。乱数は消費しない）。
        /// <paramref name="managerIsCentury"/>＝自校が21世紀枠で選ばれたか（issue #1866。既定false）。</summary>
        public void SetPendingSenbatsuField(IReadOnlyList<int> fieldIds, string jinguRegion, bool managerIsCentury = false)
        {
            PendingSenbatsuFieldIds = new List<int>(fieldIds);
            PendingSenbatsuJinguRegion = jinguRegion ?? "";
            PendingSenbatsuManagerIsCentury = managerIsCentury;
        }

        /// <summary>観るだけのセンバツを開く（<see cref="SenbatsuEntry"/> から呼ぶ）。対話モードには入らない。</summary>
        public void EnterSpectatedSenbatsu(string title, TournamentRunner runner, IReadOnlyList<School> field)
        {
            SenbatsuTitle = title;
            SenbatsuRunner = runner;
            SenbatsuField = field ?? Array.Empty<School>();
            SenbatsuDay = 0;
            _senbatsuTotalRounds = runner.RemainingBracketRounds;
            PendingSenbatsuChampion = null;
            KickSpectatedPrefetch();   // 1回戦を暇な時間に温める（issue #2239）
        }

        /// <summary>セーブから観るだけのセンバツへ復帰する（<see cref="SenbatsuEntry.RestoreSpectated"/> から）。</summary>
        public void RestoreSpectatedSenbatsu(TournamentSaveState t, TournamentRunner runner, IReadOnlyList<School> field)
        {
            SenbatsuTitle = SenbatsuEntry.Title(GameClock.YearIndex);   // 旧セーブに焼かれた1年早い題名は使わず作り直す（issue #2500）
            SenbatsuRunner = runner;
            SenbatsuField = field ?? Array.Empty<School>();
            SenbatsuDay = t.TournamentDay;
            _senbatsuTotalRounds = RoundsFor(SenbatsuField.Count);
        }

        /// <summary>観るだけのセンバツを <paramref name="days"/> 日ぶん進める（<see cref="AdvanceSpectatedKoshien"/> と同型）。</summary>
        public void AdvanceSpectatedSenbatsu(int days)
        {
            var runner = SenbatsuRunner;
            if (runner == null) return;
            SenbatsuDay += SpectatedSenbatsuWeekDays(days);

            using (WrapUpTimings.Measure("6 観るだけのセンバツの週送り（ラウンドの解決）", 1))
                StepSpectatedRounds(runner, SenbatsuDay, _senbatsuTotalRounds);
            if (runner.BracketResolutionPending)
            {
                KickSpectatedPrefetch();   // 次のラウンドを暇な時間に温める（issue #2239）
                return;
            }

            FoldTournamentRecords(runner, TournamentKind.SenbatsuKoshien, Year);
            PendingSenbatsuChampion = runner.ChampionName;
            SenbatsuRunner = null;
            SenbatsuField = Array.Empty<School>();
            SenbatsuTitle = "";
            SenbatsuDay = 0;
        }

        /// <summary>観るだけのセンバツの優勝校を取り出して消費する（<see cref="ConsumeKoshienResult"/> と同型）。</summary>
        public string ConsumeSenbatsuResult()
        {
            var champion = PendingSenbatsuChampion;
            PendingSenbatsuChampion = null;
            return champion;
        }

        /// <summary>
        /// 直近に終わった夏の県大会の優勝校ID（＝自県の甲子園代表）。null＝まだ決勝が消化されていない。
        /// <see cref="KoshienEntry"/> だけが読む中継値。
        ///
        /// <para><b>セーブに載る</b>（v19）。かつては「この値が必要な窓では <see cref="SaveGameIO.CanSave"/> が
        /// 保存自体を抑止している」ため一時値でよかったが、issue #565 F1 で試合と試合の間の保存が
        /// 解禁された時点でその前提は崩れていた＝大会連鎖の途中でロードすると後段が動かなくなる
        /// （issue autumn-chain-placements-not-saved）。</para>
        /// </summary>
        public int? LastPrefChampionId { get; private set; }

        /// <summary>
        /// 直近に終わった秋季地区予選の優勝校ID（＝秋季県大会の自地区代表）。null＝まだ地区予選の決勝が
        /// 消化されていない、または自校の県が地区予選を持たない（<see cref="DistrictEntry"/> だけが読む
        /// 中継値。<see cref="LastPrefChampionId"/> と同じ理由でセーブに載る・v20）。
        /// </summary>
        public int? LastDistrictChampionId { get; private set; }

        /// <summary>
        /// 直近に終わった秋季地区予選の県大会進出校ID（順位順の上位 advance_per_group 校・v22・issue #688）。
        /// null＝未確定（旧セーブ含む。その場合 <see cref="DistrictEntry"/> は優勝校1校だけを進出校とする）。
        /// </summary>
        public IReadOnlyList<int> LastDistrictQualifierIds { get; private set; }

        /// <summary>
        /// 直近に終わった秋季県大会の順位付き出場校ID（＝地区大会の出場枠判定の材料）。
        /// null＝まだ決勝が消化されていない。<see cref="RegionalEntry"/> だけが読む中継値
        /// （<see cref="LastPrefChampionId"/> と同じ理由でセーブに載る・v19）。
        /// </summary>
        public IReadOnlyList<int> LastAutumnPlacementIds { get; private set; }

        /// <summary>
        /// 直近に終わった夏の県大会の順位付き出場校ID（優勝校が先頭）。秋季地区予選のブロックリーグ戦で
        /// 夏の上位校を別々のブロックへ散らす材料（issue #772・v23でセーブに載る）。null＝未確定（その年は全校抽選）。
        /// </summary>
        public IReadOnlyList<int> LastSummerPlacementIds { get; private set; }

        /// <summary>
        /// 直近に自校が戦い終えた春季県大会の順位付き出場校ID（優勝校が先頭・issue #1814）。春季地区大会の出場枠判定の材料で、
        /// <see cref="SpringRegionalEntry"/> だけが読む。大会連鎖の中継値（v19と同種）＝<b>セーブに載る</b>
        /// （issue #1818・v63。結果表示の途中でロードしても春季地区大会へ繋がる）。
        /// </summary>
        public IReadOnlyList<int> LastSpringPlacementIds { get; private set; }

        /// <summary>テスト用（セーブ往復の検証）。本番は <see cref="FoldTournamentRecords"/> だけが設定する。</summary>
        internal void SetLastSpringPlacementIdsForTest(IReadOnlyList<int> placementIds)
            => LastSpringPlacementIds = placementIds != null ? new List<int>(placementIds) : null;

        /// <summary>
        /// 夏の県大会のシードに使う春季県大会の順位（校ID→順位・0＝優勝・issue #1816）と、その年度（<see cref="GameClock.YearIndex"/>）。
        /// 引くのは <see cref="SpringSeeding.RanksForSummer"/> だけ。<b>セーブに載る</b>（issue #1818・v63。
        /// 以前はロードで消えて強さ順へ戻っていた）。
        /// </summary>
        public IReadOnlyDictionary<int, int> SpringSeedRanks { get; private set; }
        public int SpringSeedRanksYear { get; private set; }

        internal void SetSpringSeedRanks(int yearIndex, IReadOnlyDictionary<int, int> ranks)
        {
            SpringSeedRanksYear = yearIndex;
            SpringSeedRanks = ranks;
        }

        /// <summary>
        /// 自校が出場しなかった秋季県大会（地区予選の進出圏外・issue #688）を同期解決した順位を控える。
        /// 出場した年は <see cref="FoldTournamentRecords"/> が同じ値を畳み込みで入れる（地区大会の判定の材料）。
        /// </summary>
        public void SetSpectatedAutumnPlacement(
            IReadOnlyList<int> placementIds, IReadOnlyDictionary<int, int> lossMargins = null,
            IReadOnlyList<BracketMatch> matches = null)
        {
            LastAutumnPlacementIds = placementIds != null ? new List<int>(placementIds) : null;
            LastAutumnLossMargins = lossMargins;
            LastAutumnMatches = matches;
            CaptureSpringExempt(LastAutumnPlacementIds);   // 翌春の地区予選の免除（issue #1819）
        }

        /// <summary>自校が出ず同期で解いた秋季県大会の全カード（issue #1865）。県大会が地区大会を兼ねる地区（東京・北海道）で
        /// センバツ出場校の地区大会成績を打ち直す入力。自校が対話で戦った年は null（成績は今大会スコープの写しで入る）。
        /// セーブに載る（v56・issue #1847）。</summary>
        public IReadOnlyList<BracketMatch> LastAutumnMatches { get; private set; }

        /// <summary>自校が出ず同期で解いた地区大会の全カード（issue #1865）。自地区の他校の地区大会成績を打ち直す入力。
        /// 自校が対話で戦った年は null。セーブに載る（v56・issue #1847）。</summary>
        public IReadOnlyList<BracketMatch> LastRegionalMatches { get; private set; }

        /// <summary>自校が出ず同期で解いた地区大会の全カードを控える。</summary>
        public void SetSpectatedRegionalMatches(IReadOnlyList<BracketMatch> matches) => LastRegionalMatches = matches;

        /// <summary>直近の秋季県大会で、各校が負けた試合の点差（校ID→点差・issue #1852）。県大会が地区大会を兼ねる地区
        /// （東京・北海道）のセンバツ選考の比較枠が使う。セーブに載る（v56・issue #1847。旧セーブは null＝強さ→ID順に落ちる）。</summary>
        public IReadOnlyDictionary<int, int> LastAutumnLossMargins { get; private set; }

        /// <summary>直近の地区大会で、各校が負けた試合の点差（校ID→点差・issue #1852）。セーブに載る（v56・issue #1847）。</summary>
        public IReadOnlyDictionary<int, int> LastRegionalLossMargins { get; private set; }

        /// <summary>自校が出場しなかった地区大会を同期解決した点差を控える（<see cref="LastRegionalPlacementIds"/> は出場した年しか入らない）。</summary>
        public void SetSpectatedRegionalLossMargins(IReadOnlyDictionary<int, int> lossMargins)
            => LastRegionalLossMargins = lossMargins;

        /// <summary>自地区の「負けた試合の点差」。<see cref="MyRegionPlacementIds"/> と同じく、地区大会があればそれ・無ければ県大会。</summary>
        public IReadOnlyDictionary<int, int> MyRegionLossMargins => LastRegionalLossMargins ?? LastAutumnLossMargins;

        /// <summary>
        /// 直近に終わった地区大会の優勝校ID（＝明治神宮大会の自地区代表）。null＝地区大会が決勝まで
        /// 消化されていない（＝自校が地区大会に出場しなかった年。その場合は
        /// <see cref="RegionalEntry"/> が同期解決した結果を <see cref="JinguEntry"/> へ直接渡す）。
        /// </summary>
        public int? LastRegionalChampionId { get; private set; }

        /// <summary>直近に終わった地区大会の順位付き出場校ID（＝センバツ選考の自地区ぶんの材料）。
        /// 自校が地区大会に出場しなかった年（単独県開催の地区・出場枠外）は null のまま＝
        /// <see cref="MyRegionPlacementIds"/> が <see cref="LastAutumnPlacementIds"/> へ自動で落ちる。</summary>
        public IReadOnlyList<int> LastRegionalPlacementIds { get; private set; }

        /// <summary>センバツの選考発表で出場判定に使ったあと、次の年へ持ち越さないよう空に戻す。</summary>
        public void ClearRegionalPlacement()
        {
            LastRegionalPlacementIds = null;
            LastRegionalLossMargins = null;
            LastAutumnLossMargins = null;
            LastRegionalMatches = null;
            LastAutumnMatches = null;
        }

        /// <summary>自地区の順位付き出場校ID。単独県開催の地区（東京・北海道）は地区大会を開かないため
        /// 秋季県大会の順位をそのまま使う（<see cref="RegionalEntry"/> と同じフォールバック規則）。</summary>
        public IReadOnlyList<int> MyRegionPlacementIds => LastRegionalPlacementIds ?? LastAutumnPlacementIds;

        /// <summary>直近に終わった明治神宮大会の優勝校ID（＝センバツ選考の神宮枠）。null＝自校が
        /// 神宮大会に出場しなかった年（その場合は <see cref="JinguEntry"/> が同期解決した結果を
        /// <see cref="SenbatsuEntry"/> へ直接渡す）。</summary>
        public int? LastJinguChampionId { get; private set; }

        /// <summary>
        /// 観るだけの甲子園が決着した直後に1回だけ立つ優勝校名（UIが通知フィードへ流したら
        /// <see cref="ConsumeKoshienResult"/> で下ろす）。開幕バナー（BannerPending）と同じ「遷移とUI提示の分離」。
        /// </summary>
        public string PendingKoshienChampion { get; private set; }

        /// <summary>次戦までの残り日数（開催中のみ・負値は0）。</summary>
        public int DaysUntilNextMatch =>
            !InTournament || Runner.Finished ? 0 : Math.Max(0, Runner.NextMatchDay - TournamentDay);

        /// <summary>今日が試合日に到達したか（惰性スキップ防止＝到達日以降は真）。</summary>
        public bool ReachedMatchDay =>
            InTournament && !Runner.Finished && TournamentDay >= Runner.NextMatchDay;

        /// <summary>
        /// 大会中の実月日の小書き（"夏の大会 7月13日"）。大会外は空文字（issue #583）。
        /// ホームも側画面のトップバーもここを読む＝書式を画面ごとに作らない単一ソース。
        /// </summary>
        public string DateSuffix =>
            !InTournament ? "" : KindLabel(Kind) + " " + TournamentDateLabel;

        /// <summary>
        /// 大会中の実月日そのもの（"7月13日"。大会名を含まない）。大会外は空文字。
        /// <see cref="GameClock.Week"/> は大会中は進まず凍結する（週暦は大会内実日付を触らない・issue #583）ため、
        /// 大会中の週表示（ScoreboardStrip の週マス）はこちらを使う＝週マスが凍結週と実日付で食い違わないようにする
        /// （大会日程と実際の日程が合っていないように見えるバグの修正）。
        /// </summary>
        public string TournamentDateLabel =>
            !InTournament ? "" : DateLabel(Kind, TournamentDay);

        private string DateLabel(TournamentKind kind, int day)
        {
            var (m, d) = DateOf(kind, day);
            return m + "月" + d + "日";
        }

        /// <summary>
        /// 大会が終わって結果を閉じるまでの間の、最終日の実月日（"7月16日"）。待ちが無ければ空文字（issue #1548）。
        /// 負けた瞬間に大会モードは抜ける（#139）ので、結果を閉じるまでは週暦（開幕時点で止まった週）に
        /// 戻って見える。それを避けて最終日の日付を出し続ける。
        /// </summary>
        public string WrapUpDateLabel =>
            PendingTournamentWrapUp is { } w ? DateLabel(w.Kind, w.TournamentDay) : "";

        /// <summary>大会種別の短い呼び名（小書き用）。</summary>
        private static string KindLabel(TournamentKind kind) => TournamentKindNames.Short(kind);

        /// <summary>大会中の次戦日の実月日（"7月16日"）。大会外・終了済みは空文字（issue #583）。</summary>
        public string NextMatchDateLabel =>
            !InTournament || Runner.Finished
                ? ""
                : DateLabel(Kind, Runner.NextMatchDay);

        /// <summary>大会モードに入る（HomeState が構築した進行体を公開し、開幕演出を要求する）。</summary>
        /// <param name="field">出場校（自校を含む）。大会展望が実際の出場校を引くために保持する。</param>
        /// <param name="startOffsetDays">開幕日を後ろへずらす日数（地区予選のあとの県大会・<see cref="TournamentStartOffsetDays"/>）。</param>
        public void EnterTournament(TournamentKind kind, string title, ITournamentRunner runner,
            IReadOnlyList<School> field = null, int startOffsetDays = 0)
        {
            // 大会中は背番号を入れ替えられなくなる＝固まる前に、空いたベンチ入りを今の自動補充の作法で埋めておく。
            UniformNumberAssigner.FillVacancies(RosterService.Active);
            Mode = GameMode.Tournament;
            Kind = kind;
            Title = title;
            Runner = runner;
            Field = field ?? Array.Empty<School>();
            TournamentDay = 0;
            TournamentStartOffsetDays = Math.Max(0, startOffsetDays);
            BannerPending = true;
            ResultPending = false;
            LastOutcome = null;
            Stats.StartTournament(kind, GameClock.YearIndex);   // 今大会成績をリセット（通算は保持・秋は「この秋」を延ばす）
            NewspaperService.Attach(kind, runner);   // 地方大会新聞の材料（issue #1485）
            KickPrefetch();            // 初戦ラウンドの自県裏カードを暇な時間に先行フルシムして温める。
        }

        // ===== 自県裏カードのプレフェッチ（#試合開始前ロード短縮） =====
        // 自県の裏カード（自校非関与）は1球フルシムが重い（約0.79ms/球×305球＝約240ms/試合、1回戦で約100試合＝
        // 約25秒）。これを「試合開始の瞬間にメインスレッドで一気に」ではなく「開幕〜次戦までの暇な時間に背景スレッドで
        // 先に解いて温める」ことでフリーズを消す。プレフェッチと本解決は BeginMatch/PlayMatch 冒頭の Join で必ず
        // 時間的に排他し（同時に台帳/乱数へ触れない）、本解決は MemoizingBackgroundResolver のキャッシュ命中で即返る。
        // 決定論は不変（BackgroundPrefetchTests でプレフェッチ有無のバイト一致を担保）。
        private Task _prefetchTask;

        /// <summary>現ラウンドの自県裏カードを背景スレッドで先行解決（キャッシュを温める）。自校の実対戦カードは対象外。</summary>
        private void KickPrefetch()
        {
            var runner = Runner;
            if (runner == null || runner.Finished || !runner.PlayerActive) return;
            if (!BackgroundWork.Threaded)
            {
                // ブラウザ版は1カードずつコマをまたいで回す（#1588）。1回戦の約100試合を1コマで回すと、
                // 大会に入る瞬間に長く固まり、GC も回らずメモリが積み上がる。
                var jobs = runner.CurrentRoundPrefetchJobs();
                var next = 0;
                _prefetchTask = BackgroundWork.RunSteps(() =>
                {
                    if (next >= jobs.Count) return false;
                    try { jobs[next](); }
                    catch (Exception e) { UnityEngine.Debug.LogException(e); }   // 本解決がフォールバックで解く（下と同じ）
                    next++;
                    return next < jobs.Count;
                }, holdsActions: false);   // 日送りは待たせない（温めるだけ。同じスレッドなので本流と重ならない）
                return;
            }
            _prefetchTask = BackgroundWork.Run(() =>
            {
                // 同時カード数は BackgroundWork.PrefetchParallelism（1回戦は約100カード×約160ms・Mono Editor 実測 2026-11-10
                // ＝逐次だと約16秒かかり、対戦カード画面ですぐ「試合開始」を押すと残りを丸ごと待たされていた）。
                try { runner.PrefetchCurrentRoundBackgroundCards(BackgroundWork.PrefetchParallelism); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); }   // 本解決がフォールバックで解くので進行は止めない（issue #1226・ログだけ出す）
            });
            KickLookahead();   // 現ラウンドを温め終えたら、自校の山の外を次のラウンド以降まで（issue #2240）
        }

        // ===== 自校の山の外の先読み（issue #2240） =====
        // 自校が負けた後の「他校の試合結果を集計しています」（BracketFinishSim）で解く試合のうち、自校の結果に左右されない
        // カード（自校の山の外）を、次のラウンド以降の分まで、試合の前（ホーム・対戦カードの画面）と試合の後（結果の画面）に
        // 裏で先に解いておく。負けた後に残るのは、各ラウンドで自校の山から勝ち上がった校が出るカードだけになる。
        // ・観戦中（MatchLive＝NationBackgroundSim.Throttle が Paused）はカードとカードの間で止まる（#208 は変えない）。
        // ・本解決の前に待たない（JoinPrefetch に入れない＝試合を始めるのを遅らせない）。メモ化 resolver が同じカードを
        //   1回だけ解くので、本解決と重なっても結果は同じ（BracketLookaheadTests）。
        // ・全国のロスター・状態を書き換える節目（BackgroundSims.EnsureAllCompleted＝セーブ・ロード・時計送り等）の前には止める。
        // ・結果は先読み無しとバイト一致（台帳は先読み専用の写し・自校の山は解かない・BracketLookaheadTests）。
        private sealed class LookaheadJob
        {
            public BracketLookahead Plan;
            public Task Task;
            public volatile bool Stop;
        }

        private LookaheadJob _lookahead;
        private const int LookaheadPausedPollMs = 16;

        /// <summary>自校の山の外の先読みを裏で始める（走っていれば何もしない＝計画は自校の結果で変わらない）。メインスレッドから。</summary>
        private void KickLookahead()
        {
            if (!BackgroundWork.Threaded) return;   // ブラウザ版の裏カードは集計モデル（先読みの仕事が無い・#1588）
            var runner = Runner;
            if (runner == null || runner.Finished) return;
            var running = _lookahead;
            if (running != null && !running.Stop && !running.Task.IsCompleted) return;
            StopLookahead(wait: true);   // 止めた古い先読みが残っていれば片付けてから
            var plan = runner.CreateLookahead();   // 樹形図・台帳の写し・乱数の Fork はここ（メインスレッド）で取る
            if (plan == null) return;
            var job = new LookaheadJob { Plan = plan };
            var before = _prefetchTask;   // 現ラウンドの先読み（本解決が待つ）を先に終わらせる
            job.Task = BackgroundWork.Run(() =>
            {
                try { BackgroundWork.Wait(before); } catch (Exception) { }   // 失敗のログは KickPrefetch 側で出している
                try
                {
                    // 観戦中はこのスレッド1本だけが待つ（並列の作業スレッドはラウンドを途中でやめて返る＝スレッドを握らない）。
                    // やめたラウンドは観戦が終わってからやり直す（解き終えたカードはキャッシュに当たる）。
                    while (!job.Stop && !plan.Completed)
                    {
                        WaitWhileMatchLive(job);
                        if (job.Stop) break;
                        plan.StepRound(BackgroundWork.PrefetchParallelism, () => LookaheadMayContinue(job));
                    }
                }
                catch (Exception e) { UnityEngine.Debug.LogException(e); }   // 本解決が解くので進行は止めない（ログだけ出す）
            });
            _lookahead = job;
        }

        /// <summary>カードを1つ解く前に呼ぶ（背景スレッド）。観戦中か、止めるよう言われたら false＝そのラウンドを途中でやめる。</summary>
        private static bool LookaheadMayContinue(LookaheadJob job)
            => !job.Stop && NationBackgroundSim.Throttle != NationBackgroundSim.SimThrottle.Paused;

        /// <summary>観戦中（#208 の Paused）は待つ。止めるよう言われたらすぐ返る。</summary>
        private static void WaitWhileMatchLive(LookaheadJob job)
        {
            while (!job.Stop && NationBackgroundSim.Throttle == NationBackgroundSim.SimThrottle.Paused)
                BackgroundWork.Sleep(LookaheadPausedPollMs);
        }

        /// <summary>
        /// 自校の山の外の先読みを止める。<paramref name="wait"/> なら解いている途中のカード（1本あたり1試合ぶん）が終わるまで待つ。
        /// 解き終えたカードはキャッシュに残る＝本解決・BracketFinishSim が拾う。
        /// </summary>
        private void StopLookahead(bool wait)
        {
            var job = _lookahead;
            if (job == null) return;
            job.Stop = true;
            if (!wait) return;
            try { BackgroundWork.Wait(job.Task); } catch (Exception e) { UnityEngine.Debug.LogException(e); }
            _lookahead = null;
        }

        /// <summary>
        /// 自校の山の外の先読みの完了待ち（止めてから待つ）。全国のロスター・状態を書き換える節目の前に
        /// <see cref="BackgroundSims.EnsureAllCompleted"/> から呼ぶ。本解決の前（<see cref="JoinPrefetch"/>）では待たない。
        /// </summary>
        public void JoinLookahead()
        {
            using (WrapUpTimings.Measure("5 週送り内の完了待ち 自校の山の外の先読み", 1)) StopLookahead(wait: true);
        }

        /// <summary>
        /// セーブを書き終えた後に、止めた先読みを続きから始め直す（キャッシュに入った分は当たる）。大会の外・自校の大会が終わった後は何もしない。
        /// </summary>
        public void ResumeLookahead()
        {
            if (InTournament) KickLookahead();
        }

        /// <summary>
        /// 負けた時点の先読みの進み具合を計測へ残して止める（待たない＝解いている途中のカードはキャッシュに入り、
        /// BracketFinishSim が拾う）。残りは BracketFinishSim がラウンドごとに解く。
        /// </summary>
        private void StopLookaheadOnElimination()
        {
            var job = _lookahead;
            if (job == null) return;
            WrapUpTimings.Count("2'' 負けた時点で先読みが解いていた自校の山の外の試合", job.Plan.ResolvedCards);
            WrapUpTimings.Count("2'' 先読みの計画（自校の山の外の試合）", job.Plan.PlannedCards);
            StopLookahead(wait: false);
        }

        /// <summary>自県裏カード・観るだけの甲子園／センバツの先読みがまだ走っているか（待たずに見るだけ）。</summary>
        public bool PrefetchRunning
        {
            get
            {
                var t = _prefetchTask;
                var st = _spectatedPrefetchTask;
                return (t != null && !t.IsCompleted) || (st != null && !st.IsCompleted);
            }
        }

        /// <summary>プレフェッチ完了を待つ（本解決の直前・static状態を書き換える節目の前に呼び、背景と前景の
        /// 同時アクセスを避ける。issue #1226 で <see cref="BackgroundSims"/> からも呼べるよう公開）。
        /// 通常は既に完了済み＝即返る。</summary>
        public void JoinPrefetch()
        {
            JoinSpectatedPrefetch();   // 観るだけの甲子園／センバツの先読みも同じ全国ロスターを読む（issue #2239）
            var t = _prefetchTask;
            if (t == null) return;
            try { BackgroundWork.Wait(t); } catch (Exception e) { UnityEngine.Debug.LogException(e); }   // 上の catch と同様にログだけ出す
            _prefetchTask = null;
        }

        // ===== 観るだけの甲子園・センバツの先読み（issue #2239） =====
        // 夏の県大会で負けた年は、観るだけの甲子園の最初の週送りで1〜3回戦の41試合（1試合のフルシムは Editor で
        // 約0.5秒）をメインスレッドで1試合ずつ解いていて、10〜20秒ほど画面が固まっていた。自県の裏カードと同じ作法で、
        // 次に解くラウンドを暇な時間（大会に入った直後・週送りでラウンドを解いた後）に裏で温め、週送りでは解く直前に
        // 残りを並列で温めてから本解決する（本解決はキャッシュ命中で即返る）。先読みと本解決は Join で必ず時間的に
        // 排他する（#1226）。結果は先読み無しとバイト一致（BackgroundPrefetchTests.Spectated_*）。
        private Task _spectatedPrefetchTask;

        /// <summary>観るだけの甲子園／センバツの次のラウンドを裏で温める（大会に入った直後と、週送りでラウンドを解いた後）。</summary>
        private void KickSpectatedPrefetch()
        {
            JoinSpectatedPrefetch();   // 前の先読みが残っていれば止めてから（同じランナーを2本で読まない）
            var runners = new List<TournamentRunner>(2);
            if (KoshienRunner is { BracketResolutionPending: true } k) runners.Add(k);
            if (SenbatsuRunner is { BracketResolutionPending: true } s) runners.Add(s);
            if (runners.Count == 0) return;
            if (!BackgroundWork.Threaded)
            {
                // ブラウザ版は裏カードを集計モデルで解く（resolver が無い＝仕事は空）。形だけ自県と同じく1カードずつ回す（#1588）。
                var jobs = new List<Action>();
                foreach (var r in runners) jobs.AddRange(r.CurrentRoundPrefetchJobs());
                if (jobs.Count == 0) return;
                var next = 0;
                _spectatedPrefetchTask = BackgroundWork.RunSteps(() =>
                {
                    if (next >= jobs.Count) return false;
                    try { jobs[next](); }
                    catch (Exception e) { UnityEngine.Debug.LogException(e); }   // 本解決がフォールバックで解く
                    next++;
                    return next < jobs.Count;
                }, holdsActions: false);   // 週送りは待たせない（温めるだけ）
                return;
            }
            _spectatedPrefetchTask = BackgroundWork.Run(() =>
            {
                foreach (var r in runners)
                {
                    try { r.PrefetchCurrentRoundBackgroundCards(BackgroundWork.PrefetchParallelism); }
                    catch (Exception e) { UnityEngine.Debug.LogException(e); }   // 本解決がフォールバックで解くので進行は止めない
                }
            });
        }

        /// <summary>観るだけの甲子園／センバツの先読みの完了を待つ（本解決の直前・全国ロスターを書き換える節目の前）。</summary>
        private void JoinSpectatedPrefetch()
        {
            var t = _spectatedPrefetchTask;
            if (t == null) return;
            using (WrapUpTimings.Measure("6 観るだけの甲子園／センバツの先読みの完了待ち", 1))
            {
                try { BackgroundWork.Wait(t); } catch (Exception e) { UnityEngine.Debug.LogException(e); }
            }
            _spectatedPrefetchTask = null;
        }

        /// <summary>
        /// 観るだけの甲子園／センバツで温めた結果を捨てる（<see cref="BackgroundSims.EnsureAllCompleted"/> から・issue #2239）。
        /// 全国のロスターを書き換える節目（年度替わり＝センバツの途中・AI校の代替わり＝甲子園の途中など）の前に呼ぶ。
        /// 温めた結果は書き換え前のロスターで解いたもので、先読みしなかった場合（本解決の時点のロスターで解く）とずれるため。
        /// 捨てたぶんは次の週送りで解く直前に並列で解き直す。
        /// </summary>
        public void DiscardSpectatedPrefetch()
        {
            JoinSpectatedPrefetch();
            KoshienRunner?.DiscardPrefetchedBackgroundCards();
            SenbatsuRunner?.DiscardPrefetchedBackgroundCards();
        }

        /// <summary>
        /// 観るだけの甲子園／センバツを <paramref name="days"/> 日進めたら、ラウンドを1つ以上解くか（週送りの「進行中」を
        /// 出すかの判定・<see cref="GameClock.NextWeekIsHeavy"/>）。<see cref="StepSpectatedRounds"/> と同じ日程の問い合わせ。
        /// </summary>
        public bool SpectatedRoundDueWithin(int days)
            => SpectatedRoundDue(KoshienRunner, KoshienDay + Math.Max(0, days), _koshienTotalRounds)
               || SpectatedRoundDue(SenbatsuRunner, SenbatsuDay + SpectatedSenbatsuWeekDays(days), _senbatsuTotalRounds);

        /// <summary>
        /// 観るだけのセンバツが次の週送りで進む日数（issue #2501）。開いたばかりの週は進めず（組み合わせを見せる）、
        /// 翌週に決勝の日（<see cref="TournamentSchedule.FinalDay"/>）以上まで進める＝年度替わりより前に優勝校が決まる。
        /// 既定の7日では第49週が7日目止まりで決勝が年度替わりの後へずれる。
        /// </summary>
        public int SpectatedSenbatsuWeekDays(int days)
        {
            var runner = SenbatsuRunner;
            if (runner == null) return Math.Max(0, days);
            var toFinal = TournamentEntry.Schedule.FinalDay(_senbatsuTotalRounds, runner.FieldSize) - SenbatsuDay;
            return Math.Max(Math.Max(0, days), toFinal);
        }

        private static bool SpectatedRoundDue(TournamentRunner runner, int day, int totalRounds)
        {
            if (runner == null || !runner.BracketResolutionPending) return false;
            var roundIndex = totalRounds - runner.RemainingBracketRounds;
            return day >= TournamentEntry.Schedule.RoundLastDay(totalRounds, roundIndex, runner.FieldSize);
        }

        /// <summary>
        /// 観るだけの大会で <paramref name="day"/> 日目までに終わるラウンドを解く（甲子園・センバツ共通）。
        /// 先読みを止めてから、ラウンドごとに温めていない残りを並列で解いて本解決する（<see cref="BracketFinishSim"/> と同じ形）。
        /// </summary>
        private void StepSpectatedRounds(TournamentRunner runner, int day, int totalRounds)
        {
            JoinSpectatedPrefetch();   // 背景と前景を排他（#1226）
            while (runner.BracketResolutionPending)
            {
                var roundIndex = totalRounds - runner.RemainingBracketRounds;
                // そのラウンドの全カードが終わる日（カードの消化順は混ぜてあるので最後の添字＝最終日ではない。#723）。
                var lastCardDay = TournamentEntry.Schedule.RoundLastDay(totalRounds, roundIndex, runner.FieldSize);
                if (day < lastCardDay) return;   // まだそのラウンドの日に届いていない
                runner.PrefetchCurrentRoundBackgroundCards(BackgroundWork.PrefetchParallelism);   // 温め済みは命中で即返る
                runner.StepBracketResolution();
            }
        }

        public void ConsumeBanner() => BannerPending = false;

        /// <summary>日を1日進める。練習1週ぶん（7日）を跨いだら true を返す（呼び出し側が練習を適用）。</summary>
        public bool AdvanceDay()
        {
            if (!InTournament) return false;
            TournamentDay++;
            // 大会の実月日が10月4週目に入った日にドラフトの指名を確定し、その日の試合と試合の間に場面を出す（issue #1731）。
            DraftService.OnTournamentDay(Kind, TournamentDay);
            return TournamentDate.IsPracticeDay(TournamentDay);
        }

        // 実戦成長（設計書02 §5.3a, Q8）用の暦・係数。HomeState の練習適用と同じ既定値運用。
        private static readonly SeasonCalendar GrowthCalendar = new SeasonCalendar();
        private static readonly GrowthStageTable GrowthStages = new GrowthStageTable();
        private static readonly TrainingCoefficients GrowthTraining = new TrainingCoefficients();
        // 調子（設計書02 §3.3）用の係数。週次AR(1)（HomeState）と同じ既定値運用。
        private static readonly KokoSim.Engine.Players.FormCoefficients FormCoeff =
            new KokoSim.Engine.Players.FormCoefficients();

        /// <summary>
        /// 実戦成長ループ（Q8）: 詳細シムの自校戦1試合ぶん、出場者の精神力/走塁判断/捕手リードを伸ばす。
        /// 成績畳み込み（FoldGame）と同じ合流点で適用（PlayMatch/CompleteMatch の双方から1回ずつ）。
        /// </summary>
        private void ApplyMatchGrowth(GameResult detail, bool managerWasAway, bool official)
        {
            MatchGrowthModel.Apply(detail, managerWasAway, RosterService.Roster, official ? Kind : (TournamentKind?)null,
                GameClock.Week, GrowthCalendar, GrowthStages, GrowthTraining);
            // 試合で守った位置の適性が少し育つ（issue #1636 案A）。守ったアウト数に比例・練習試合は半分。
            MatchGrowthModel.ApplyFieldingAptitude(detail, managerWasAway, official, RosterService.Roster,
                GameClock.Week, GrowthCalendar, GrowthStages, GrowthTraining);
            // 成功体験ボーナス（設計書02 §5.3b・issue #1487）。大会の格で倍率が上がる（練習試合は null＝最小）。
            MatchGrowthModel.ApplySuccess(detail, managerWasAway, RosterService.Roster, official ? Kind : (TournamentKind?)null,
                GameClock.Week, GrowthCalendar, GrowthStages, GrowthTraining);
        }

        /// <summary>
        /// 試合結果による調子フィードバック（設計書02 §3.3, issue #46）: 詳細シムの自校戦1試合ぶん、
        /// 出場者の ConditionValue を好投/好打で+、被弾/大敗で−へ動かす。実戦成長と同じ合流点で適用。
        /// </summary>
        private void ApplyMatchCondition(GameResult detail, bool managerWasAway)
        {
            MatchConditionModel.Apply(detail, managerWasAway, RosterService.Roster, FormCoeff);
            // 起用法によるスランプの立て直し（設計書03 §5.5・issue #1481）。乱数なし。
            GrowthEventModel.SlumpRecoveryAfterMatch(detail, managerWasAway, RosterService.Roster, GrowthEventsCoeff);
        }

        private MatchMvpResult _mvpNotice;

        /// <summary>
        /// 今日のMVP（設計書02 §5.3c・issue #1745）: 公式戦に勝った試合の自校でいちばん活躍した1人へご褒美（活躍した分野の経験値と調子一段）。
        /// 練習試合は呼ばない。負けなら何も起きない。結果は通知フィード・会話用に貯め、ホーム画面が <see cref="DrainMvpNotice"/> で引き取る。乱数なし。
        /// </summary>
        private void ApplyMatchMvp(GameResult detail, bool managerWasAway)
            => _mvpNotice = MatchMvp.Apply(detail, managerWasAway, RosterService.Roster, Kind,
                GameClock.Week, GrowthCalendar, GrowthStages, GrowthTraining);

        /// <summary>今日のMVPの結果を取り出して空にする（無ければ null）。</summary>
        public MatchMvpResult DrainMvpNotice()
        {
            var r = _mvpNotice;
            _mvpNotice = null;
            return r;
        }

        /// <summary>
        /// 自校の1試合（公式戦・練習試合）の結果を監督成長の条件へ控える（issue #1483）。大差負けの判定は
        /// <see cref="MatchConditionModel.IsBlowoutLoss"/>（調子の大敗ペナルティと同じ定義）。乱数なし。
        /// </summary>
        /// <param name="where">どの試合か（「選手権神奈川大会3回戦」「練習試合」）。大敗の会話の頭に出す（issue #3571）。</param>
        private static void RecordMatchForManagerGrowth(GameResult detail, bool managerWasAway, School opponent, string where)
            => ManagerService.RecordMatchForGrowth(opponent, MatchConditionModel.IsBlowoutLoss(detail, managerWasAway, FormCoeff)
                ? BigLossStoryOf(detail, managerWasAway, opponent, where) : null);

        /// <summary>公式戦の呼び方（「選手権神奈川大会3回戦」）。大会の題名の頭の「2028年 」は落とす。</summary>
        private string OfficialWhere(string roundName)
            => (Title.IndexOf("年 ", System.StringComparison.Ordinal) is var i and > 0 ? Title.Substring(i + 2) : Title) + roundName;

        /// <summary>大敗した試合の話を、試合の記録から作る（<see cref="BlowoutReview"/>。記録で確かめられることだけを言う）。</summary>
        internal static KokoSim.Engine.Career.BigLossStory BigLossStoryOf(GameResult detail, bool managerWasAway, School opponent, string where)
        {
            var r = BlowoutReview.Analyze(detail, managerWasAway);
            return new KokoSim.Engine.Career.BigLossStory
            {
                Area = r.Area,
                Game = where + "、" + (opponent != null ? KokoSim.Engine.Nation.SchoolNames.Full(opponent.Name) + "に" : "") + r.ScoreText(),
                Fact1 = r.Fact1(), Fact2 = r.Fact2() ?? "", Voice = r.Voice() ?? "",
            };
        }

        // 怪我（設計書03 §3.5）。週次処理（HomeState.RunInjuryWeek）と同じ既定係数を使う。
        private static readonly InjuryCoefficients InjuryCoeff = new InjuryCoefficients();
        private int _matchInjurySeq;

        /// <summary>試合後の怪我の悪化の乱数の種。母種（SeedMix）を混ぜてプレイごとに列を変える（issue #2560）。</summary>
        internal static ulong MatchInjurySeed(int yearIndex, int week, int seq)
            => 0x2913_0000UL ^ StreamKey.Of(yearIndex, week, seq) ^ GameSeed.SeedMix;

        /// <summary>「大舞台で化ける」抽選の乱数の種。母種（SeedMix）を混ぜる（issue #2560）。</summary>
        internal static ulong BigStageSeed(int yearIndex, int week, int seq)
            => 0x8167_0000UL ^ StreamKey.Of(yearIndex, week, seq) ^ GameSeed.SeedMix;

        /// <summary>
        /// 試合後の怪我処理（issue #29 B/C）: 試合中に発生した受傷をロスターへ反映し、
        /// 怪我を押して出場した選手の悪化・全治延長を判定する。実戦成長と同じ合流点で1試合1回だけ呼ぶ。
        /// 結果は通知フィード用に貯め、ホーム画面が <see cref="DrainInjuryNotices"/> で引き取る。
        /// </summary>
        private void ApplyMatchInjuries(GameResult detail, bool managerWasAway)
        {
            // 試合ごとに独立した決定論ストリーム（年度・週・試合連番から導出。連番はセーブに載る）。
            var rng = new Xoshiro256Random(MatchInjurySeed(GameClock.YearIndex, GameClock.Week, ++_matchInjurySeq));
            var outcomes = MatchInjuryLedger.Apply(detail, managerWasAway, RosterService.Roster, rng,
                InjuryLabel.WithFacility(InjuryCoeff, TrainingWeek.Effects));
            if (outcomes.Count > 0) _injuryNotices.AddRange(outcomes);
            // 怪我を押して出場させて悪化したら監督の信頼度が下がる（issue #1270 E1）。乱数は使わない。
            var worsened = 0;
            foreach (var o in outcomes) if (o.Kind == MatchInjuryOutcomeKind.Worsened) worsened++;
            ManagerService.ApplyPlayThroughWorsened(worsened);
        }

        private readonly List<MatchInjuryOutcome> _injuryNotices = new List<MatchInjuryOutcome>();

        // 大舞台での化け（issue #694・設計書03 §5.5）。公式戦1試合ぶん、好打・好投の出場者に大会の格で決まる確率で起きる。
        private static readonly GrowthEventCoefficients GrowthEventsCoeff = new GrowthEventCoefficients();
        private int _bigStageSeq;
        private readonly List<GrowthNotice> _bigStageNotices = new List<GrowthNotice>();

        /// <summary>
        /// 公式戦の後に大舞台イベントを判定する（練習試合は呼ばない）。乱数は試合ごとの独立ストリーム
        /// （怪我と同じ作法）＝大会の展開・ほかの抽選の乱数列はずれない。
        /// </summary>
        private void ApplyBigStage(GameResult detail, bool managerWasAway, int opponentId)
        {
            var baseProb = GrowthEventsCoeff.BigStageProb(Kind);
            if (baseProb <= 0.0) return;
            // 相手の強さは名声の番狂わせと同じ取り方（自校＝ManagerSchool().Strength・相手＝全国の School.Strength）。引けなければ同格扱い。
            var opponent = NationService.SchoolById(opponentId);
            var prob = opponent == null
                ? baseProb
                : GrowthEventModel.BigStageProb(Kind, NationService.ManagerSchool().Strength, opponent.Strength, GrowthEventsCoeff);
            var rng = new Xoshiro256Random(BigStageSeed(GameClock.YearIndex, GameClock.Week, ++_bigStageSeq));
            _bigStageNotices.AddRange(GrowthEventModel.BigStage(
                detail, managerWasAway, RosterService.Roster, prob, rng, GrowthEventsCoeff));
        }

        // 実戦経験での特殊能力の習得・克服（issue #1471・設計書10 §3）。公式戦1試合ぶん、活躍した出場者に。
        private static readonly SkillAcquisitionCoefficients SkillAcquisitionCoeff = new SkillAcquisitionCoefficients();
        private const ulong MatchSkillStream = 0x5C13_0000UL;
        private readonly List<SkillChangeNotice> _skillNotices = new List<SkillChangeNotice>();

        /// <summary>
        /// 公式戦の後に実戦経験のスキル判定をする（練習試合は呼ばない）。乱数は試合ごとの独立ストリーム
        /// （年度・週・大会の種類・試合日から導く）＝大会の展開・ほかの抽選の乱数列はずれない。セーブに載せる連番は要らない。
        /// </summary>
        private void ApplyMatchSkills(GameResult detail, bool managerWasAway, int matchDay)
        {
            var rng = new Xoshiro256Random(MatchSkillStream
                ^ StreamKey.Of(GameClock.YearIndex, GameClock.Week, matchDay * 16 + (int)Kind) ^ GameSeed.SeedMix);
            _skillNotices.AddRange(SkillAcquisitionModel.AfterOfficialMatch(
                detail, managerWasAway, RosterService.Roster, rng, SkillAcquisitionCoeff));
        }

        /// <summary>実戦経験のスキル変化を取り出して空にする（通知フィード・ノベルへ流す用・issue #1471）。</summary>
        public List<SkillChangeNotice> DrainSkillNotices()
        {
            var list = new List<SkillChangeNotice>(_skillNotices);
            _skillNotices.Clear();
            return list;
        }

        private const ulong PracticeGraspStream = 0x6A5B_0000UL;
        private readonly List<GrowthNotice> _practiceGraspNotices = new List<GrowthNotice>();

        /// <summary>
        /// 練習試合で掴む（issue #2354・設計書03 §5.5）。練習試合の後に、好打・好投だった出場者へ小さな確率で起きる
        /// （大舞台と同じ相手係数＝格上の強豪との練習試合ほど起きやすい）。乱数は年度・週・相手校から導く専用ストリーム
        /// ＝試合とほかの抽選の乱数列はずれない。セーブに載せる連番は要らない（練習試合は相手校ごとに週1試合）。
        /// </summary>
        private void ApplyPracticeGrasp(GameResult detail, bool managerWasAway)
        {
            var opponent = PracticeOpponent;
            var prob = opponent == null
                ? GrowthEventsCoeff.PracticeGraspProb
                : GrowthEventModel.PracticeGraspProb(NationService.ManagerSchool().Strength, opponent.Strength, GrowthEventsCoeff);
            var rng = new Xoshiro256Random(PracticeGraspStream
                ^ StreamKey.Of(GameClock.YearIndex, _practiceWeek, opponent?.Id ?? 0) ^ GameSeed.SeedMix
                ^ ((ulong)PracticeGameInWeek * 0x9E37_79B9_7F4A_7C15UL));   // 同じ週の2試合目は別の抽選（1試合目は今までと同じ）
            _practiceGraspNotices.AddRange(GrowthEventModel.PracticeGrasp(
                detail, managerWasAway, RosterService.Roster, prob, rng, GrowthEventsCoeff));
        }

        /// <summary>練習試合で掴んだ結果を取り出して空にする（ホームへ戻ったときに通知フィード・ノベルへ流す用）。</summary>
        public List<GrowthNotice> DrainPracticeGraspNotices()
        {
            var list = new List<GrowthNotice>(_practiceGraspNotices);
            _practiceGraspNotices.Clear();
            return list;
        }

        /// <summary>大舞台イベントの結果を取り出して空にする（通知フィード・ノベルへ流す用）。</summary>
        public List<GrowthNotice> DrainBigStageNotices()
        {
            var list = new List<GrowthNotice>(_bigStageNotices);
            _bigStageNotices.Clear();
            return list;
        }

        /// <summary>試合後の怪我処理の結果を取り出して空にする（通知フィードへ流す用）。</summary>
        public List<MatchInjuryOutcome> DrainInjuryNotices()
        {
            var list = new List<MatchInjuryOutcome>(_injuryNotices);
            _injuryNotices.Clear();
            return list;
        }

        // ===== 練習試合のライブ観戦（issue #269） =====
        // 練習試合は必ずライブ観戦で行う＝一括消化（観戦しない）経路は持たない。時間短縮は MatchLive の
        // 速度チップ（×0.5〜×4）と「スキップ（委任）」で代替する。エンジン側の一括経路
        // （PracticeMatchScheduler.Request）は「観戦しても一括でも同じ試合になる」契約のテスト基準として残す。

        /// <summary>
        /// 練習試合の申込が成立して、スタメン設定→対戦カード→ライブ観戦 のフローに入っている相手校。
        /// null＝大会戦のフロー。<see cref="PendingMatchIsPractice"/> の実体。
        /// </summary>
        public School PracticeOpponent { get; private set; }

        /// <summary>試合開始フローが練習試合か（false＝大会戦）。</summary>
        public bool PendingMatchIsPractice => PracticeOpponent != null;

        /// <summary>
        /// 練習試合の相手校が確定した週（絶対週）。開始時に同じ乱数種を作り直すために持つ
        /// （<see cref="PracticeMatchRng"/>）。
        /// </summary>
        private int _practiceWeek;

        /// <summary>申込中の練習試合の週（試合開始前の画面が、実試合と同じ種で天気を先読みするのに使う）。</summary>
        public int PracticeWeek => _practiceWeek;

        /// <summary>
        /// 申込中の練習試合が、その週の何試合目か（0始まり・issue #3662）。同じ週に同じ学校と2回戦っても別の試合になるよう、
        /// 試合の種と「掴む」の抽選がこれで分かれる。1試合目は 0＝週に1回だった頃と同じ試合。
        /// </summary>
        public int PracticeGameInWeek { get; private set; }

        /// <summary>この練習試合に出すチーム（issue #3662）。フローに入ったときはいつもAチーム。</summary>
        public PracticeTeam PracticeTeam { get; private set; }

        /// <summary>練習試合のBチームで確定したスタメン（この1試合だけ。<see cref="Lineup"/> は動かさない）。</summary>
        public LineupSpec PracticeBLineup { get; private set; }

        /// <summary>
        /// スタメンを確定する（スタメン設定画面の決定）。Aチームは公式戦と同じ <see cref="Lineup"/>・<see cref="LastLineup"/> へ、
        /// 練習試合のBチームは別の入れ物へ書く＝Bチームの顔ぶれが公式戦へ出ない。
        /// </summary>
        public void ConfirmLineup(LineupSpec spec, PracticeTeam team)
        {
            PracticeTeam = PendingMatchIsPractice ? team : PracticeTeam.A;
            if (PracticeTeam == PracticeTeam.B)
            {
                PracticeBLineup = spec;
                LastPracticeBLineup = LineupMemory.FromSpec(spec);
                return;
            }
            Lineup = spec;
            LastLineup = LineupMemory.FromSpec(spec);
        }

        /// <summary>次の試合に使う、確定済みのスタメン（練習試合のBチームならBチームのもの）。未確定は null。</summary>
        public LineupSpec LineupForPendingMatch
            => PendingMatchIsPractice && PracticeTeam == PracticeTeam.B ? PracticeBLineup : Lineup;

        /// <summary>開始した練習試合で自校が先攻か（<see cref="PlayerMatchResolver.ManagerIsAway"/> の結果を保持）。</summary>
        private bool _practiceManagerIsAway;

        /// <summary>
        /// 練習試合の申込成立を記録し、試合開始フロー（スタメン設定→対戦カード→MatchLive）へ入る。
        /// 費用・週枠はまだ消費しない（<see cref="BeginPracticeMatch"/> で確定する）。
        /// </summary>
        public void EnterPracticeMatchFlow(School opponent, int week)
        {
            PracticeOpponent = opponent;
            _practiceWeek = week;
            PracticeGameInWeek = ManagerService.Practice.PlayedIn(week);
            PracticeTeam = PracticeTeam.A;
            PracticeBLineup = null;
            AwaitingMatchStart = true;
        }

        /// <summary>試合開始フローを大会戦へ戻す（キャンセル・終局後の後始末）。</summary>
        public void ClearPracticeMatchFlow()
        {
            PracticeOpponent = null;
            PracticeTeam = PracticeTeam.A;
            PracticeBLineup = null;
        }

        /// <summary>
        /// 練習試合の乱数種。相手校ID＋絶対週＋母種（issue #1228。母種導入前のセーブは混ぜない）から決定論で導く（不変条件#2）。同じ週に同じ相手なら同じ試合になる。
        /// 申込時の受諾判定（<see cref="PracticeMatchScheduler.TryAccept"/>）と開始時
        /// （<see cref="PracticeMatchScheduler.BeginRequest"/>）で同じ種を作り直すことで、
        /// 受諾判定の消費が揃い、一括消化（<see cref="PracticeMatchScheduler.Request"/>）と同じ試合になる。
        /// </summary>
        public static IRandomSource PracticeMatchRng(int opponentId, int week)
            => new Xoshiro256Random(
                0x9E37_79B9UL ^ (ulong)(long)opponentId ^ ((ulong)(long)week * 0x85EB_CA6BUL) ^ GameSeed.SeedMix);

        /// <summary>
        /// 練習試合をライブ観戦で開始する。ここで費用と週枠が確定する（申込成立＝費用発生）。
        /// 大会の進行状態（Runner/LastOutcome/ResultPending）は一切触らない。
        /// </summary>
        public PracticeMatchLiveOutcome BeginPracticeMatch()
        {
            var opponent = PracticeOpponent;
            if (opponent == null) return null;
            var outcome = ManagerService.Practice.BeginRequest(
                ManagerService.Manager, NationService.ManagerSchool(), opponent, _practiceWeek,
                new PlayerMatchResolver(), PracticeMatchRng(opponent.Id, _practiceWeek),
                KokoSim.Unity.Practice.PracticeMatchState.OwnTier(NationService.ManagerSchool()), OpponentRank.Of(opponent));
            // 先攻/後攻は終局後の成績畳み込み（CompletePracticeMatch）でも使うのでここで控える。
            if (outcome.Live is { } live) _practiceManagerIsAway = live.ManagerIsAway;
            return outcome;
        }

        /// <summary>
        /// ライブ観戦した練習試合の終局結果を反映する（issue #269）。中身は一括消化
        /// （<see cref="PracticeMatchScheduler.Request"/> 経路）の後処理と同一＝通算スコープにだけ積み（isOfficial=false）、
        /// 実戦成長・調子・怪我を適用する。<b>大会の <see cref="CompleteMatch"/> は呼ばない</b>
        /// ＝練習試合は大会の進行状態を触らない契約。
        /// </summary>
        public void CompletePracticeMatch(GameResult result)
        {
            // 先攻/後攻は BeginPracticeMatch で解決済みの値を使う（対戦カード表示・実試合と必ず一致する）。
            var managerIsAway = _practiceManagerIsAway;
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
            Stats.FoldGame(result, managerIsAway, isOfficial: false);
            // 相手校側も全国成績へ（issue #634）。自校の通算（Career）が練習試合を含むので、
            // 相手校の通算も同じ意味＝両校のHUDに出る「通算」が同じ範囲を指す。
            if (PracticeOpponent is { } practiceOpponent)
                NationService.TournamentStats.FoldSchool(
                    practiceOpponent.Id, result, schoolIsAway: !managerIsAway, isOfficial: false);
            ApplyMatchGrowth(result, managerIsAway, official: false);
            ApplyPracticeGrasp(result, managerIsAway);
            ApplyMatchCondition(result, managerIsAway);
            ApplyMatchInjuries(result, managerIsAway);
            RecordMatchForManagerGrowth(result, managerIsAway, PracticeOpponent, "練習試合");
            ApplyBatteryInnings(result, managerIsAway, isOfficial: false);
            ApplyLeftExperienceGrowth(result, managerIsAway, isOfficial: false);
            // 年度は GameClock から引く（Year は年度替わりの4月に GameClock へそろえる・#2496。暦を直接見る方が確実）。月日は無し。
            RecordAnalytics(result, new GameEventHeader
            {
                Year = GameClock.YearIndex, Week = GameClock.Week, RoundName = "練習試合",   // 年内の週（_practiceWeek は種用の通算週）
                OpponentId = PracticeOpponent?.Id ?? GameEventHeader.UnknownOpponent,
                OpponentName = PracticeOpponent?.Name ?? "", OpponentTier = PracticeOpponent?.Tier ?? default,
                ManagerIsAway = managerIsAway,
            });
            // 練習試合も自校の試合＝再生データを残す（大会ではないので Kind は null）。
            StoreOwnReplay(result, null, 0, 0, "練習試合", -1, NotableReason.OwnSchool);
            ClearPracticeMatchFlow();
        }

        /// <summary>自校の次戦を自動消化する。結果を UI 表示待ちにする。</summary>
        public PlayerMatchOutcome PlayMatch()
        {
            JoinPrefetch();   // 現ラウンドのプレフェッチを完了させてから本解決（背景と前景を排他）。
            var matchDay = Runner.NextMatchDay;
            LastOutcome = Runner.PlayNextPlayerMatch();
            AfterOfficialMatch(matchDay);
            return LastOutcome;
        }

        /// <summary>
        /// 自校の公式戦の結果が決まった後の処理（成長・調子・MVP・怪我・約束の判定・戦績・大会の抜け）。
        /// 自動消化（<see cref="PlayMatch"/>）とライブ観戦（<see cref="CompleteMatch"/>）の両経路が通る唯一の口＝
        /// 「観戦してもしなくても結果は同じ」を書き忘れで破れない形にする（#3029）。呼ぶ順番に意味がある
        /// （怪我の反映の後に約束を判定する・戦績を積んだ後に大会を抜ける）ので並べ替えない。
        /// </summary>
        /// <param name="matchDay">結果が確定する前の次戦日（<c>Runner.NextMatchDay</c>）。</param>
        private void AfterOfficialMatch(int matchDay)
        {
            SaveGameIO.MarkProgress();   // 日も週も進まない進行（issue #2934）
            // 詳細シムで回った自校戦なら、ボックススコアを通算/今大会成績へ畳み込む。
            if (LastOutcome.Detail is { } detail)
            {
                Stats.FoldGame(detail, LastOutcome.ManagerWasAway);
                FoldOpponentIntoNation(detail, LastOutcome);
                ApplyMatchGrowth(detail, LastOutcome.ManagerWasAway, official: true);
                ApplyMatchCondition(detail, LastOutcome.ManagerWasAway);
                ApplyMatchMvp(detail, LastOutcome.ManagerWasAway);
                ApplyMatchInjuries(detail, LastOutcome.ManagerWasAway);
                ApplyBigStage(detail, LastOutcome.ManagerWasAway, LastOutcome.OpponentId);
                RecordMatchForManagerGrowth(detail, LastOutcome.ManagerWasAway, NationService.SchoolById(LastOutcome.OpponentId), OfficialWhere(LastOutcome.RoundName));
                ApplyMatchSkills(detail, LastOutcome.ManagerWasAway, matchDay);
                ApplyMomentum(detail, LastOutcome.ManagerWasAway, LastOutcome.OpponentId);
                ApplyBatteryInnings(detail, LastOutcome.ManagerWasAway, isOfficial: true);
                ApplyLeftExperienceGrowth(detail, LastOutcome.ManagerWasAway, isOfficial: true);
                // 入部の条件（約束）の判定（設計書04 §2.4）。公式戦だけ。怪我の反映の後＝この試合で負った怪我は次の試合から数えない。
                ScoutPromiseTracker.AfterOfficialGame(detail, LastOutcome.ManagerWasAway, Kind, matchDay);
            }
            RecordOfficialMatch(LastOutcome, matchDay);
            PendingMatchPressure = 0;   // 取材のプレッシャーは公式戦1試合だけ（issue #1467）
            ResultPending = true;
            ExitTournamentIfFinished();
            KickPrefetch();   // 次ラウンドの自県裏カードを先行して温める（未終了時のみ）。
        }

        /// <summary>
        /// 自校戦の<b>相手校側</b>のボックススコアを全国成績へ畳み込む（issue #634）。裏試合は
        /// <see cref="TournamentEntry"/> の onBackgroundMatch が畳むが、自校が出る一戦だけはその経路を
        /// 通らないため、相手校の通算からこの試合が抜け落ちる（＝次に同じ校と当たったとき成績が食い違う）。
        /// 自校側は <see cref="Stats"/> が持つので全国側へは積まない（帰属先は1つ）。
        /// </summary>
        private static void FoldOpponentIntoNation(
            KokoSim.Engine.Match.Game.GameResult detail, PlayerMatchOutcome outcome)
        {
            if (outcome.OpponentId == NationService.ManagerSchoolId) return;   // 保険（自校IDは積まない）
            NationService.TournamentStats.FoldSchool(
                outcome.OpponentId, detail, schoolIsAway: !outcome.ManagerWasAway);
        }

        /// <summary>
        /// 自校の次戦を「ライブ観戦」で始める。返す進行体をUIが打席単位で進め、終局後 <see cref="CompleteMatch"/> へ結果を戻す。
        /// PlayMatch（一括自動消化）と決定論的に同じ大会展開になる（観戦してもしなくても結果は同じ）。
        /// </summary>
        public LivePlayerMatch BeginMatch()
        {
            JoinPrefetch();   // 現ラウンドのプレフェッチを完了させてから本解決（キャッシュ命中で即返る／背景と前景を排他）。
            return Runner.BeginNextPlayerMatch();
        }

        /// <summary>
        /// ライブ観戦した自校戦の終局結果を大会へ反映する。ボックススコアを成績へ畳み込み、結果表示待ちにする。
        /// </summary>
        public PlayerMatchOutcome CompleteMatch(GameResult result)
        {
            var matchDay = Runner.NextMatchDay;
            LastOutcome = Runner.CompleteNextPlayerMatch(result);
            AfterOfficialMatch(matchDay);
            return LastOutcome;
        }

        /// <summary>
        /// 自校の公式戦1試合を戦績へ積む（issue #1413）。自動消化（<see cref="PlayMatch"/>）とライブ観戦
        /// （<see cref="CompleteMatch"/>）の両経路がここを通る＝積み方は1つ。<c>Detail</c> の無い試合はスコアだけの行になる。
        /// 試合日は結果が確定する前の次戦日（大会日程の実月日）。表示専用で乱数を使わない（帯・決定論に影響しない）。
        /// </summary>
        private void RecordOfficialMatch(PlayerMatchOutcome outcome, int matchDay)
        {
            var (month, day) = DateOf(Kind, matchDay);
            var meta = new MatchRecord
            {
                Year = Year, Kind = Kind, Month = month, Day = day, RoundName = outcome.RoundName,
                OpponentId = outcome.OpponentId, OwnName = NationService.ManagerSchoolDisplayName,
                OpponentName = outcome.OpponentName, ManagerIsAway = outcome.ManagerWasAway,
                OwnRuns = outcome.ManagerScore, OpponentRuns = outcome.OpponentScore, MercyEnded = outcome.MercyEnded,
            };
            MatchHistory.Add(outcome.Detail is { } detail ? MatchRecordFactory.From(detail, meta) : meta);
            RecordAnalytics(outcome.Detail, new GameEventHeader
            {
                Year = Year, Week = GameClock.Week, Month = month, Day = day, Kind = Kind, RoundName = outcome.RoundName,
                IsOfficial = true, OpponentId = outcome.OpponentId, OpponentName = outcome.OpponentName,
                OpponentTier = outcome.OpponentTier, ManagerIsAway = outcome.ManagerWasAway,
            });
            var reasons = NotableReason.OwnSchool;
            if (Kind == TournamentKind.SummerKoshien || Kind == TournamentKind.SenbatsuKoshien) reasons |= NotableReason.Koshien;
            StoreOwnReplay(outcome.Detail, Kind, month, day, outcome.RoundName, matchDay, reasons);
        }

        /// <summary>
        /// 自校の1試合の記録を分析の台帳へ積む（設計書24・issue #1912）。詳細の無い試合は積まない。<see cref="StoreOwnReplay"/> が
        /// <see cref="PendingReplay"/> を空にするので、その前に呼ぶ。乱数を使わない＝試合・帯・決定論に影響しない。
        /// </summary>
        private void RecordAnalytics(GameResult detail, GameEventHeader header)
        {
            if (detail == null) return;
            var grades = new Dictionary<int, int>();
            foreach (var p in RosterService.Active) grades[p.Id] = p.Grade;
            Analytics.Record(detail, header with { OwnGrades = grades }, PendingReplay?.ResolveInputs());
        }

        /// <summary>
        /// 自校の一戦の再生データを台帳へ積む（issue #1580）。解いた入力は <see cref="PendingReplay"/> が控えている。
        /// 一括消化・ライブ観戦・練習試合の全経路がここを通る。場面ジャンプ等で再生できない試合・詳細の無い試合は積まない。
        /// 乱数を使わない＝試合・帯・決定論に影響しない。
        /// </summary>
        private void StoreOwnReplay(
            GameResult detail, TournamentKind? kind, int month, int day, string roundName, int matchDay,
            NotableReason reasons)
        {
            var pending = PendingReplay;
            PendingReplay = null;
            if (pending == null || detail == null) return;
            var inputs = pending.ResolveInputs();
            if (inputs == null) return;

            var opponentBrain = ReplayBrainSpec.FromSchool(pending.Opponent);
            var managerId = NationService.ManagerSchoolId;
            var meta = new MatchReplayRecord
            {
                // 練習試合は暦の年度を使う（Year は年度替わりの4月に GameClock へそろえる・#2496。以前は大会に入るときしか更新されず、4月の練習試合が前年度の扱いになり早く捨てられた）
                Year = kind == null ? GameClock.YearIndex : Year,
                Kind = kind, Month = month, Day = day, RoundName = roundName ?? "", MatchDay = matchDay,
            };
            var record = MatchReplayFactory.Create(
                inputs,
                pending.ManagerIsAway ? null : opponentBrain,
                pending.ManagerIsAway ? opponentBrain : null,
                detail, reasons,
                pending.ManagerIsAway ? managerId : pending.Opponent.Id,
                pending.ManagerIsAway ? pending.Opponent.Id : managerId,
                meta);
            if (record == null) return;
            MatchReplays.Add(record);
            MatchReplays.Prune(Year);
        }

        public void ConsumeResult() => ResultPending = false;

        /// <summary>
        /// 大会が自校にとって終了していれば（優勝 or 敗退）、結果モーダルの表示状態はそのまま保って
        /// 大会モードだけ即座に抜ける（issue #139）。以前はこの離脱が結果モーダルのOKクリック
        /// （<see cref="Unity.Home.HomeState.DismissResult"/>）だけに依存しており、OKへ辿り着けない限り
        /// <see cref="Mode"/> が Tournament のまま残り、終了済みランナーの下で日送りがループし続けた
        /// （<see cref="TournamentDay"/> だけが進み、共有クロック <see cref="GameClock"/> は進まない）。
        /// 時計送り・通知フィードは従来どおり <see cref="ConsumeTournamentWrapUp"/> 経由でOKクリック時に行う。
        /// </summary>
        private void ExitTournamentIfFinished()
        {
            if (Runner == null || !Runner.Finished) return;
            var runner = Runner;
            // 自校の山の外の先読み（issue #2240）は止める＝残りは BracketFinishSim がラウンドごとに解く（解き終えた分はキャッシュに残る）。
            if (runner.BracketResolutionPending) StopLookaheadOnElimination();
            else StopLookahead(wait: false);

            // 大会別アーカイブ（issue #77）: 今大会成績を「当時の学年×大会枠」＋当時の背番号で確定する。
            // ロスター情報だけで完結する＝ブラケットの残り消化を待たずに確定してよい。
            // 4枠（夏県・夏甲子園・秋・センバツ）とも焼く（春季大会だけ焼かない・Q66）。
            ArchiveTournamentStats();
            // 自校の成績（勝敗・優勝したか）は LastOutcome.IsChampion で既に確定済み（敗退時は常に false）。
            // 「大会全体の優勝校」の確定を待たずに出せる（issue #529 Plan A）。
            var league = runner as BlockLeagueRunner;
            PendingTournamentWrapUp = new TournamentWrapUp(Title, TournamentDay, LastOutcome.IsChampion, Kind)
            {
                LeagueQualified = league?.ManagerQualified,
                IsRegionalPlayoff = RegionalEntry.IsPlayoff(Kind, Field),
                LastDay = TournamentDate.LastDayOf(TournamentEntry.Schedule.For(Kind), runner),
                StartOffsetDays = TournamentStartOffsetDays,
            };
            // 順位の名声（issue #3524）。大会を抜けるこの1か所で足す＝同じ大会で2回入らない。出場校決定戦は順位が無い。
            if (!PendingTournamentWrapUp.IsRegionalPlayoff)
                PendingTournamentWrapUp.PlacingFameLine = ManagerService.ApplyPlacingFame(Kind, runner.BuildBracketView().Matches);
            if (Kind == TournamentKind.Summer) ManagerService.CountContractSummer(runner.BuildBracketView().Matches);
            if (league != null && league.ManagerBlockIndex >= 0)
            {
                // 表示専用の読み取り（乱数は引かない）。通過メッセージの「第N ブロック M位」に使う。
                var mine = league.BuildBlockViews()[league.ManagerBlockIndex];
                PendingTournamentWrapUp.LeagueBlockNumber = mine.Block + 1;
                foreach (var st in mine.Standings)
                    if (st.IsManager) PendingTournamentWrapUp.LeagueRank = st.Rank;
            }
            Mode = GameMode.Normal;
            Runner = null;
            BannerPending = false;
            // ResultPending はここでは変えない＝結果モーダルは引き続き表示する。
            // チームの勢い（issue #863）: 大会の敗退・大会の終了（優勝含め、どちらも Runner.Finished）で0に戻す。
            MomentumLevel = 0;

            if (runner.BracketResolutionPending)
            {
                // issue #529: 敗退直後は残りブラケット（自校非関与の裏カード）が未消化＝大会全体の優勝校が
                // まだ確定していない。通算戦績（FoldTournament）はブラケット全カードが必要なので、ここでは
                // 待たずに BracketFinishSim（NationBackgroundSim と同型のスライス駆動）へ渡し、完了後に
                // メインスレッドで確定する。画面遷移（大会モード離脱）は既に上で完了している＝ここから先は
                // 「閉じる」を押した側を待たせない。
                _bracketFoldManagerMatches = runner.BuildBracketView().Matches.Where(m => m.ManagerInvolved).ToList();
                _bracketFoldRunner = runner;
                _bracketFoldKind = Kind;
                _bracketFoldYear = Year;
                _bracketFoldSelfStrength = NationService.ManagerSchool().Strength;
                BracketFinishSim.Start(runner, CompleteBracketFold);
            }
            else
            {
                // 優勝時（残り試合なし）はここで同期に畳み込む＝従来どおり即確定。
                FoldTournamentRecords(runner, Kind, Year);
            }
        }

        /// <summary>
        /// 残りブラケットの畳み込みが保留中なら<b>その場で</b>確定する（<see cref="KoshienEntry"/> 専用）。
        ///
        /// <para><see cref="BracketFinishSim.EnsureCompleted"/> が返っても、完了通知は
        /// <see cref="MainThreadDispatcher"/> のキューに積まれただけで<b>まだ走っていない</b>
        /// （待っているのがそのメインスレッド自身だから）。甲子園は自県の代表＝この畳み込みが記録する
        /// 「夏の県大会の優勝校」を入力に取るので、待った直後に自分で確定させる必要がある。
        /// 走った後はキューの通知が来ても進行体が空＝無視される。呼び出しは裏スレッド（DismissResult は
        /// BackgroundGameOp）とメインスレッド（完了通知の Drain）の両方からありうるので、lock で直列化し、
        /// 後から来た側は先の側が畳み終えるまで待つ＝二重には畳まれず、戻った時点で確定済み。</para>
        /// </summary>
        public void FlushPendingBracketFold() => CompleteBracketFold();

        private readonly object _bracketFoldLock = new object();

        /// <summary>
        /// 残りブラケットの背景消化（<see cref="BracketFinishSim"/>）が完了した後、通算戦績を確定する
        /// （issue #529。メインスレッドから <see cref="MainThreadDispatcher"/> 経由で呼ばれる）。
        /// </summary>
        private void CompleteBracketFold()
        {
            // 畳み込み全体を lock で囲む（issue #2562）。後から来た側（裏スレッドの DismissResult / メインの Drain）は
            // 先に入った側が畳み終えるまで待ち、その後は進行体が空＝何もせず戻る。だから「戻った時点で確定済み」が
            // 保証され（3年の引退より前に畳み終わる）、二重にも積まれない。進行体は畳み終えてから消す＝
            // 畳み込み中も BracketFoldPending は true のままでセーブは抑止される。
            lock (_bracketFoldLock)
            {
                var runner = _bracketFoldRunner;
                if (runner == null) return;
                try
                {
                    // 背景消化が決着しないまま来たら（例外で止まった等）、決勝の無いまま畳まず解き直す（決定論・issue #3011）。
                    // 背景がまだ走っている間は触らない（同じ進行体を2スレッドで進めない）。
                    if (!BracketFinishSim.Running)
                    {
                        lock (BracketFinishSim.DrainLock)   // 完了通知側の解き直しと直列化する（二重に進めない）
                        {
                            if (runner.BracketResolutionPending)
                            {
                                try { runner.DrainBracketResolution(); }
                                catch (System.Exception e) { UnityEngine.Debug.LogException(e); }
                            }
                        }
                    }
                    // ブラケット全試合（自校戦＋裏試合）を通算戦績へ畳み込む（issue #84）。夏の優勝校は甲子園出場として記録。
                    FoldTournamentRecords(runner, _bracketFoldKind, _bracketFoldYear, _bracketFoldSelfStrength);
                }
                finally { _bracketFoldRunner = null; }
            }
        }

        /// <summary>
        /// 勝ち抜き戦の地区予選で県大会へ進む校（トーナメント順位の上位N校・issue #688）。N は YAML の
        /// advance_per_group／advance_total（春は免除校を除いた学校数で按分）。<paramref name="matches"/> は決着済みのブラケット。
        /// </summary>
        private IReadOnlyList<int> DistrictKnockoutQualifierIds(TournamentKind kind, IReadOnlyList<BracketMatch> matches)
        {
            var byId = (System.Func<int, School>)(id => id == NationService.ManagerSchoolId
                ? NationService.ManagerSchool() : NationService.SchoolById(id));
            return KnockoutPlacement.FromMatches(matches, byId).Take(DistrictKnockoutAdvance(kind)).Select(s => s.Id).ToList();
        }

        /// <summary>勝ち抜き戦の地区予選から、自校の地区で県大会へ進める校の数。</summary>
        public int DistrictKnockoutAdvance(TournamentKind kind)
        {
            var myDistrict = NationService.DistrictId ?? 0;
            return kind == TournamentKind.SpringDistrict
                ? DistrictPlanProvider.SpringAdvanceForDistrict(NationService.PrefectureId, myDistrict, SpringExemptIdsThisYear.ToHashSet())
                : DistrictPlanProvider.AdvanceForDistrict(NationService.PrefectureId, myDistrict);
        }

        /// <summary>
        /// 勝ち抜き戦の地区予選で自校が県大会へ進むか（issue #2362）。地区予選でない・ブラケットが未決着（敗退後の残りが
        /// 解けていない）ときは null＝順位が決まらないので呼び出し側は従来の優勝／敗退で語る。ブロックリーグ戦は
        /// <see cref="BlockLeagueRunner.ManagerQualified"/> が語るのでここでは扱わない。
        /// </summary>
        public bool? DistrictKnockoutQualified(TournamentKind kind, bool bracketPending, IReadOnlyList<BracketMatch> matches)
        {
            if (kind is not (TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict)) return null;
            if (bracketPending || matches == null || matches.Count == 0) return null;
            return DistrictKnockoutQualifierIds(kind, matches).Contains(NationService.ManagerSchoolId);
        }

        /// <summary>
        /// 通算戦績（issue #84）と歴代大会結果（issue #600）をブラケットから確定する。同期・非同期の
        /// 2経路が同じ処理を書かないための単一の入口。<b>乱数を引かない</b>＝統計帯は不変。
        /// 優勝校は通算戦績の畳み込みが返す値をそのまま渡す（決勝カードを2度走査しない）。
        /// </summary>
        private void FoldTournamentRecords(ITournamentRunner runner, TournamentKind kind, int year, double? selfStrength = null)
        {
            var matches = runner.BuildBracketView().Matches;
            // 通算戦績の出場年は暦年（歴代大会結果の History は年度のまま・issue #1218）。出場を積むのは夏の県大会だけで、
            // 夏は年度の暦年と一致する（センバツは SenbatsuEntry.Announce が実開催の暦年で積む）。
            var champion = Records.FoldTournament(matches, kind, SeasonClock.SeasonBaseYear + (year - 1));
            // 自県の代表＝甲子園の出場校の1つ。ここが「夏の県大会の優勝校」を知る唯一の地点なので控える
            // （Runner は敗退確定と同時に null 化されるので、後から拾い直せない）。
            if (kind == TournamentKind.Summer)
            {
                LastPrefChampionId = champion?.Id;
                // 夏の県大会の順位＝秋季地区予選のブロック分けのシード分散の材料（issue #772）
                var byIdSummer = (System.Func<int, School>)(id => id == NationService.ManagerSchoolId
                    ? NationService.ManagerSchool() : NationService.SchoolById(id));
                LastSummerPlacementIds = KnockoutPlacement.FromMatches(matches, byIdSummer).Select(s => s.Id).ToList();
            }
            // 春季県大会の順位＝春季地区大会の出場枠判定の材料（issue #1814）
            if (kind == TournamentKind.Spring)
            {
                var byIdSpring = (System.Func<int, School>)(id => id == NationService.ManagerSchoolId
                    ? NationService.ManagerSchool() : NationService.SchoolById(id));
                LastSpringPlacementIds = KnockoutPlacement.FromMatches(matches, byIdSpring).Select(s => s.Id).ToList();
                SetSpringSeedRanks(year, SeedRanking.RanksFromPlacement(LastSpringPlacementIds));
            }
            // 秋季地区予選の優勝校＝秋季県大会の自地区代表。自校の県が地区予選を持つ年だけここを通る
            // （持たない県は DistrictEntry を経由せず TournamentEntry.Enter が直接 Autumn を開くため）。
            if (kind is TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict && runner is BlockLeagueRunner league)
            {
                // ブロックリーグ戦（issue #772）: 優勝校は無い＝各ブロックの上位校がそのまま県大会へ。
                // 「地区予選が消化された」印として LastDistrictChampionId には第1ブロックの1位を入れる
                // （DistrictEntry はこれが null だと地区予選を飛ばす）。
                var q = league.Qualifiers().Select(s => s.Id).ToList();
                LastDistrictQualifierIds = q;
                LastDistrictChampionId = q.Count > 0 ? q[0] : (int?)null;
            }
            else if (kind is TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict)
            {
                LastDistrictChampionId = champion?.Id;
                LastDistrictQualifierIds = DistrictKnockoutQualifierIds(kind, matches);
            }
            // 秋季県大会の順位＝地区大会の出場枠判定の材料。夏と違い優勝校だけでは足りない
            // （県によっては2〜3位も地区大会へ進む）ので、順位付きプレースメントを丸ごと控える。
            if (kind == TournamentKind.Autumn)
            {
                var byId = (System.Func<int, School>)(id => id == NationService.ManagerSchoolId
                    ? NationService.ManagerSchool() : NationService.SchoolById(id));
                LastAutumnPlacementIds = KnockoutPlacement.FromMatches(matches, byId)
                    .Select(s => s.Id).ToList();
                LastAutumnLossMargins = KnockoutPlacement.LossMargins(matches);
                LastAutumnMatches = null;   // 自校が対話で戦った＝成績は今大会スコープにある（#1865）
                CaptureSpringExempt(LastAutumnPlacementIds);   // 翌春の地区予選の免除（issue #1819）
            }
            // 地区大会の優勝校＝自地区の明治神宮大会代表。自校が地区大会に出場した年だけここを通る
            // （出場しなかった年は RegionalEntry が同期解決した結果を JinguEntry へ直接渡す）。
            // 出場校決定戦（2校の一発勝負）は地区大会の順位でも歴代大会結果の1行でもない＝積まない
            // （勝てば続く地区大会の行が、その年の1行になる）。
            var isRegionalPlayoff = RegionalEntry.IsPlayoff(kind, Field);
            if (kind == TournamentKind.Regional && !isRegionalPlayoff)
            {
                LastRegionalChampionId = champion?.Id;
                var byId = (System.Func<int, School>)(id => id == NationService.ManagerSchoolId
                    ? NationService.ManagerSchool() : NationService.SchoolById(id));
                LastRegionalPlacementIds = KnockoutPlacement.FromMatches(matches, byId)
                    .Select(s => s.Id).ToList();
                LastRegionalLossMargins = KnockoutPlacement.LossMargins(matches);
                LastRegionalMatches = null;
            }
            // 明治神宮大会の優勝校＝センバツ選考の神宮枠。自校が神宮大会に出場した年だけここを通る。
            if (kind == TournamentKind.Jingu) LastJinguChampionId = champion?.Id;
            // 歴代大会結果は「自校の年度別の1行」なので、自校が1試合も出ていない大会は積まない
            // （積むと甲子園に出ていない年が毎年「不参加」の行で埋まる）。
            // 秋季地区予選（AutumnDistrict）は積まない＝この直後に続く秋季県大会（Autumn）が
            // 同じ季節の「本当の1行」を積む。地区予選ぶんまで積むと同じ秋に2行できてしまう
            // （個人成績は Stats.FoldMatch 側で別途積まれるので、ここで捨てても打率等は失われない）。
            var managerPlayed = false;
            foreach (var m in matches) if (m.ManagerInvolved) { managerPlayed = true; break; }
            if (managerPlayed && kind != TournamentKind.AutumnDistrict && kind != TournamentKind.SpringDistrict && !isRegionalPlayoff)
                // 当時の本拠県を行へ焼く（issue #1112）。転任で県を跨いでも、歴代大会結果の大会名は
                // 「いまの本拠県」で書き換わらない。
                History.Fold(matches, kind, year, NationService.ManagerSchoolId, champion, NationService.PrefectureId);
            // AI校の年次進化の材料（issue wire-ai-school-evolve-into-game）: 自県ブラケットの校別勝数を台帳へ。
            // 自校の勝ちも積まれるが Nation に自校は居ないので進化には効かない（自校の強さは共有ロスター由来）。
            // 春季大会（県・地区）は台帳へ積まない（春季大会計画 §3.2）。自校の県だけが春を戦うので、積むと自県のAI校だけが
            // 毎年余分な勝利を受け取り、年次進化で他県より系統的に伸びてしまう（県は強さの式に入らない・設計書05 §2.2a）。
            if (!TournamentKindNames.IsSpring(kind)) NationService.YearLedger.AddMatches(matches);
            // 甲子園の王者は年度末の進化で「全国制覇」の上乗せを受ける（8月に決まり進化は翌4月＝台帳が持ち回る）。
            // センバツ（3月）も同じ枠を使う＝同年度に夏春とも王者が決まれば後勝ち（既知の簡略化）。
            if (kind is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien && champion is { } c)
                NationService.YearLedger.SetChampion(c.Id);
            // 番狂わせの名声デルタ（issue #170）もここで積む＝通算戦績と同じ「ブラケット確定」の単一入口。
            ManagerService.RecordTournamentUpsets(matches, selfStrength, TournamentKindNames.IsSpring(kind));
        }

        // ===== 観るだけの甲子園（自校が出場していない年） =====

        /// <summary>
        /// 観るだけの甲子園を開く（<see cref="KoshienEntry"/> から呼ぶ）。対話モードには入らない。
        /// </summary>
        public void EnterSpectatedKoshien(string title, TournamentRunner runner, IReadOnlyList<School> field)
        {
            KoshienTitle = title;
            KoshienRunner = runner;
            KoshienField = field ?? Array.Empty<School>();
            KoshienDay = 0;
            _koshienTotalRounds = runner.RemainingBracketRounds;   // 生成直後＝まだ1ラウンドも消化していない
            PendingKoshienChampion = null;
            KickSpectatedPrefetch();   // 1回戦を暇な時間に温める（issue #2239）
        }

        /// <summary>セーブから観るだけの甲子園へ復帰する（<see cref="KoshienEntry.RestoreSpectated"/> から）。</summary>
        public void RestoreSpectatedKoshien(TournamentSaveState t, TournamentRunner runner, IReadOnlyList<School> field)
        {
            KoshienTitle = t.Title;
            KoshienRunner = runner;
            KoshienField = field ?? Array.Empty<School>();
            KoshienDay = t.TournamentDay;
            // 総ラウンド数は「今の残り＋消化済み」では出せないので出場校数から数え直す（抽選の並びに依存しない）。
            _koshienTotalRounds = RoundsFor(KoshienField.Count);
        }

        /// <summary>出場校数から総ラウンド数（＝ブラケットの段数）を数える。</summary>
        private static int RoundsFor(int entrants)
        {
            var rounds = 0;
            var size = 1;
            while (size < Math.Max(1, entrants)) { size <<= 1; rounds++; }
            return Math.Max(1, rounds);
        }

        /// <summary>
        /// 観るだけの甲子園を <paramref name="days"/> 日ぶん進める（週送りから1回・7日）。
        /// 日程表（<see cref="TournamentSchedule"/>）で「そのラウンドの最終カードの試合日」を過ぎたラウンドだけ
        /// 消化する＝実際の日程どおりに勝ち上がりが埋まっていく。決着したら通算戦績へ畳んで優勝校を控える。
        /// </summary>
        public void AdvanceSpectatedKoshien(int days)
        {
            var runner = KoshienRunner;
            if (runner == null) return;
            KoshienDay += Math.Max(0, days);

            // 1回戦負けの年の最初の週送りは1〜3回戦の41試合を解く（issue #2239）。直す前と後の所要時間をここで残す。
            using (WrapUpTimings.Measure("6 観るだけの甲子園の週送り（ラウンドの解決）", 1))
                StepSpectatedRounds(runner, KoshienDay, _koshienTotalRounds);
            if (runner.BracketResolutionPending)
            {
                KickSpectatedPrefetch();   // 次のラウンドを暇な時間に温める（issue #2239）
                return;
            }

            // 決着（優勝校が確定）。通算戦績・最高成績・年次進化の材料をここで一度だけ確定する。
            FoldTournamentRecords(runner, TournamentKind.SummerKoshien, Year);
            PendingKoshienChampion = runner.ChampionName;
            KoshienRunner = null;
            KoshienField = Array.Empty<School>();
            KoshienTitle = "";
            KoshienDay = 0;
        }

        /// <summary>観るだけの甲子園の優勝校を取り出して消費する（通知フィードへ流したら下ろす）。</summary>
        public string ConsumeKoshienResult()
        {
            var champion = PendingKoshienChampion;
            PendingKoshienChampion = null;
            return champion;
        }

        /// <summary>
        /// 「大会・全国」タブが描く大会（対話中のものを優先し、無ければ観るだけの甲子園／センバツ）。
        /// どちらも無ければ null＝空状態。画面がこの1箇所だけを見る＝2種類の大会を画面側で分岐しない。
        /// </summary>
        public TournamentDisplay Display
        {
            get
            {
                if (InTournament) return new TournamentDisplay(Kind, Title, Runner, Field, true);
                if (HasSpectatedKoshien)
                    return new TournamentDisplay(
                        TournamentKind.SummerKoshien, KoshienTitle, KoshienRunner, KoshienField, false);
                if (HasSpectatedSenbatsu)
                    return new TournamentDisplay(
                        TournamentKind.SenbatsuKoshien, SenbatsuTitle, SenbatsuRunner, SenbatsuField, false);
                return null;
            }
        }

        /// <summary>
        /// 今大会成績を大会別アーカイブへ確定する（issue #77）。TournamentKind→TournamentSlot を写し、
        /// 在籍部員の (当時の学年, 当時の背番号) を sourceId=DevelopingPlayer.Id で引いて渡す。
        /// </summary>
        private void ArchiveTournamentStats()
        {
            // 春季大会は大会別アーカイブへ焼かない（春だけの成績スコープは作らない・Q66）。夏の県大会の枠へ入れると
            // 同じ学年の「夏の県大会」の成績に春の試合が混ざるため。公式戦通算（Official）には FoldGame で積まれている。
            if (TournamentKindNames.IsSpring(Kind)) return;
            var slot = Kind switch
            {
                TournamentKind.AutumnDistrict or TournamentKind.Autumn or TournamentKind.Regional
                    or TournamentKind.Jingu => TournamentSlot.Autumn,
                TournamentKind.SummerKoshien => TournamentSlot.SummerKoshien,
                TournamentKind.SenbatsuKoshien => TournamentSlot.Senbatsu,
                _ => TournamentSlot.SummerPref,
            };
            var info = new Dictionary<int, (int Grade, int UniformNumber)>();
            foreach (var p in RosterService.Roster)
                if (p.Id > 0) info[p.Id] = (p.Grade, p.UniformNumber);
            Stats.ArchiveCurrentTournament(slot, info, Year);
        }

        /// <summary>大会終了の後始末情報を取り出して消費する（結果モーダルのOKクリックから1回だけ呼ぶ）。</summary>
        public TournamentWrapUp? ConsumeTournamentWrapUp()
        {
            var w = PendingTournamentWrapUp;
            PendingTournamentWrapUp = null;
            return w;
        }

        // ===== セーブ往復（issue #507 F0 ／ 大会中は issue #565 F1） =====
        // 大会をまたぐ永続分（年度・成績・戦績）に加え、大会モードの進行（進行体・大会内経過日・出場校）も
        // 保存する。**試合と試合の間だけ**＝観戦中（MatchProgression を持つ）の中断は F2。
        // 演出フラグ（結果モーダル待ち）・試合フロー中継（スタメン設定〜試合開始）は保存しない
        // ＝それらの途中では保存させない（SaveGameIO.CanSave）。

        /// <summary>セーブ保存: 年度・成績ストア・戦績＋（大会中なら）大会の進行を DTO へ写す。</summary>
        public void Capture(SaveState s)
        {
            s.SessionYear = Year;
            s.Stats = Stats;
            s.Records = Records;
            s.ManagerPostings = new List<ManagerPosting>(PostingHistory.Closed);
            s.ManagerPostingStartYearIndex = PostingHistory.CurrentStartYearIndex;
            s.ManagerPostingBaselineWins = PostingHistory.BaselineWins;
            s.ManagerPostingBaselineLosses = PostingHistory.BaselineLosses;
            s.ManagerPostingBaselineSummerAppearances = PostingHistory.BaselineSummerAppearances;
            s.ManagerPostingBaselineSpringAppearances = PostingHistory.BaselineSpringAppearances;
            s.TournamentHistory = History;
            s.MatchRecords = MatchHistory;
            MatchReplays.Prune(Year);   // 古い試合と、今の版で再生できない試合は保存の前に落とす（MatchReplayPolicy・issue #1580・#2493）
            s.MatchReplays = MatchReplays;
            s.Analytics = Analytics;
            s.TraitTalks = new List<TraitTalkRecord>(TraitTalks);
            s.Tournament = CaptureTournament();
            s.Koshien = CaptureSpectatedKoshien();
            s.Senbatsu = CaptureSpectatedSenbatsu();
            s.PendingSenbatsuFieldIds = new List<int>(PendingSenbatsuFieldIds);
            s.PendingSenbatsuJinguRegion = PendingSenbatsuJinguRegion;
            s.PendingSenbatsuManagerIsCentury = PendingSenbatsuManagerIsCentury;
            s.SenbatsuCenturyIds = new List<int>(SenbatsuCenturyIds);
            s.SenbatsuPlacings = new List<SchoolPlacing>(SenbatsuPlacings);
            s.PendingSenbatsuOpeningFieldIds = new List<int>(PendingSenbatsuOpeningFieldIds);
            s.PendingSenbatsuOpeningTitle = PendingSenbatsuOpeningTitle;
            s.PendingSenbatsuOpeningYearIndex = PendingSenbatsuOpeningYearIndex;
            s.PendingRegionalOpeningFieldIds = new List<int>(PendingRegionalOpeningFieldIds);
            s.PendingRegionalOpeningTitle = PendingRegionalOpeningTitle;
            s.PendingRegionalOpeningYearIndex = PendingRegionalOpeningYearIndex;
            s.PendingJinguOpeningFieldIds = new List<int>(PendingJinguOpeningFieldIds);
            s.PendingJinguOpeningTitle = PendingJinguOpeningTitle;
            s.PendingJinguOpeningYearIndex = PendingJinguOpeningYearIndex;
            s.PendingJinguOpeningMyRegionPlacementIds = new List<int>(PendingJinguOpeningMyRegionPlacementIds);
            s.PendingSpringRegionalOpeningFieldIds = new List<int>(PendingSpringRegionalOpeningFieldIds);
            s.PendingSpringRegionalOpeningTitle = PendingSpringRegionalOpeningTitle;
            s.PendingSpringRegionalOpeningYearIndex = PendingSpringRegionalOpeningYearIndex;
            // 大会連鎖の中継値（v19）。null は「未確定」の意味を持つので、空リストへ潰して保存し
            // Restore 側で null へ戻す（MyRegionPlacementIds の ?? フォールバックが効かなくなるため）。
            s.LastPrefChampionId = LastPrefChampionId;
            s.LastDistrictChampionId = LastDistrictChampionId;
            s.LastDistrictQualifierIds = LastDistrictQualifierIds != null
                ? new List<int>(LastDistrictQualifierIds) : new List<int>();
            s.LastAutumnPlacementIds = LastAutumnPlacementIds != null
                ? new List<int>(LastAutumnPlacementIds) : new List<int>();
            s.LastSummerPlacementIds = LastSummerPlacementIds != null
                ? new List<int>(LastSummerPlacementIds) : new List<int>();
            // 春季大会の中継値（issue #1818・v63）。null は「未確定」の意味を持つので、空リスト/空辞書へ潰して
            // 保存し Restore 側で null へ戻す（上の大会連鎖の中継値と同じ約束）。
            s.LastSpringPlacementIds = LastSpringPlacementIds != null
                ? new List<int>(LastSpringPlacementIds) : new List<int>();
            s.SpringSeedRanks = CopyMargins(SpringSeedRanks) ?? new Dictionary<int, int>();
            s.SpringSeedRanksYear = SpringSeedRanksYear;
            s.LastRegionalChampionId = LastRegionalChampionId;
            s.LastRegionalPlacementIds = LastRegionalPlacementIds != null
                ? new List<int>(LastRegionalPlacementIds) : new List<int>();
            s.LastAutumnLossMargins = CopyMargins(LastAutumnLossMargins) ?? new Dictionary<int, int>();
            s.LastRegionalLossMargins = CopyMargins(LastRegionalLossMargins) ?? new Dictionary<int, int>();
            s.LastAutumnMatches = LastAutumnMatches != null ? new List<BracketMatch>(LastAutumnMatches) : new List<BracketMatch>();
            s.LastRegionalMatches = LastRegionalMatches != null ? new List<BracketMatch>(LastRegionalMatches) : new List<BracketMatch>();
            s.LastJinguChampionId = LastJinguChampionId;
            s.LastLineup = LastLineup;
            s.LastPracticeBLineup = LastPracticeBLineup;
            s.MomentumLevel = MomentumLevel;
            s.PendingMatchPressure = PendingMatchPressure;
            PruneBatteryLedger();
            s.BatteryInnings = new List<BatteryInningsEntry>(BatteryLedger.Entries());
            s.CohesionDelta = CohesionDelta;
            s.SummerCampSkipped = CampSkips.Summer;
            s.WinterCampSkipped = CampSkips.Winter;
            s.SummerCampCostFixed = CampCosts.Summer ?? 0;   // 0＝未決定（issue #2294）
            s.WinterCampCostFixed = CampCosts.Winter ?? 0;
            s.SpringDeclinedYear = SpringDeclinedYear;
            s.SpringExemptIds = new List<int>(SpringExemptIds);
            s.SpringExemptYear = SpringExemptYear;
            s.MatchInjurySeq = _matchInjurySeq;
            s.BigStageSeq = _bigStageSeq;
        }

        /// <summary>観るだけのセンバツを DTO へ（<see cref="CaptureSpectatedKoshien"/> と同型）。</summary>
        private TournamentSaveState CaptureSpectatedSenbatsu()
        {
            var runner = SenbatsuRunner;
            if (runner == null || !runner.CanCaptureState) return null;
            var ids = new List<int>(SenbatsuField.Count);
            foreach (var s in SenbatsuField) ids.Add(s.Id);
            return new TournamentSaveState
            {
                Kind = TournamentKind.SenbatsuKoshien,
                Title = SenbatsuTitle,
                TournamentDay = SenbatsuDay,
                BannerPending = false,
                FieldSchoolIds = ids,
                Runner = runner.CaptureState(),
            };
        }

        /// <summary>
        /// 観るだけの甲子園を DTO へ（開催していなければ null）。<see cref="CaptureTournament"/> と同じ器を使う
        /// ＝進行体の保存様式を2つ作らない。<c>BannerPending</c> は使わない（開幕演出を出さないため常に false）。
        /// </summary>
        private TournamentSaveState CaptureSpectatedKoshien()
        {
            var runner = KoshienRunner;
            if (runner == null || !runner.CanCaptureState) return null;
            var ids = new List<int>(KoshienField.Count);
            foreach (var s in KoshienField) ids.Add(s.Id);
            return new TournamentSaveState
            {
                Kind = TournamentKind.SummerKoshien,
                Title = KoshienTitle,
                TournamentDay = KoshienDay,
                BannerPending = false,
                FieldSchoolIds = ids,
                Runner = runner.CaptureState(),
            };
        }

        /// <summary>出場校の中の自校の強さ。入場時に作った School そのもの＝大会中に動かない。自校が居なければ null。</summary>
        private static double? ManagerStrengthInField(IReadOnlyList<School> field)
        {
            foreach (var s in field) if (s.Id == NationService.ManagerSchoolId) return s.Strength;
            return null;
        }

        /// <summary>大会モードの進行を DTO へ（通常モード・保存できない局面なら null）。</summary>
        private TournamentSaveState CaptureTournament()
        {
            if (!InTournament || !Runner.CanCaptureState) return null;
            var ids = new List<int>(Field.Count);
            foreach (var s in Field) ids.Add(s.Id);
            return new TournamentSaveState
            {
                Kind = Kind,
                Title = Title,
                TournamentDay = TournamentDay,
                StartOffsetDays = TournamentStartOffsetDays,
                BannerPending = BannerPending,
                FieldSchoolIds = ids,
                ManagerStrength = ManagerStrengthInField(Field),   // 入場時の自校の強さ（issue #3012）
                Runner = Runner.CaptureState(),
            };
        }

        /// <summary>
        /// セーブ復元: 年度・成績・戦績を据え、進行状態を初期化する。
        /// <b>大会の進行体はここでは組まない</b>＝復元には resolver 一式（Shell の部品）が要るので
        /// <see cref="TournamentEntry.RestoreRunner"/> が <see cref="RestoreTournament"/> 経由で押し戻す
        /// （engine 純度の都合ではなく、依存の向きを Shell→engine の一方向に保つため）。
        /// </summary>
        public void Restore(SaveState s)
        {
            // 大会中でなければ暦の年度を採る（4月に保存した旧セーブは SessionYear が前年のまま・issue #2496）。
            // 大会中は同じ値なので大会側の決定論は変わらない。GameClock.Restore は先に済んでいる。
            Year = s.Tournament == null ? GameClock.YearIndex : s.SessionYear;
            Stats = s.Stats;
            Records = s.Records;
            PostingHistory.Restore(
                s.ManagerPostings ?? new List<ManagerPosting>(),
                s.ManagerPostingStartYearIndex,
                s.ManagerPostingBaselineWins, s.ManagerPostingBaselineLosses,
                s.ManagerPostingBaselineSummerAppearances, s.ManagerPostingBaselineSpringAppearances);
            History = s.TournamentHistory;
            MatchHistory = s.MatchRecords;
            MatchReplays = s.MatchReplays ?? new MatchReplayBook();
            Analytics = s.Analytics ?? new AnalyticsEventStore();
            TraitTalks = s.TraitTalks ?? new List<TraitTalkRecord>();
            ClearTransient();
            LastLineup = s.LastLineup;   // ClearTransient の後（一時状態と違いセーブに載る＝ロードで戻す）
            LastPracticeBLineup = s.LastPracticeBLineup;
            MomentumLevel = s.MomentumLevel;   // 同上（v24・issue #863）
            PendingMatchPressure = s.PendingMatchPressure;   // 取材の保留（issue #1467）
            BatteryLedger = BatteryLedger.From(s.BatteryInnings ?? new List<BatteryInningsEntry>());   // 同上（v28・issue #933）
            CohesionDelta = s.CohesionDelta;   // 同上（v29・issue #934）
            CampSkips = new CampSkips(s.SummerCampSkipped, s.WinterCampSkipped);   // 同上（v49・issue #1482）
            CampCosts = new CampCosts(s.SummerCampCostFixed > 0 ? s.SummerCampCostFixed : (double?)null,
                s.WinterCampCostFixed > 0 ? s.WinterCampCostFixed : (double?)null);   // 会話で決まった合宿費（issue #2294）
            SpringDeclinedYear = s.SpringDeclinedYear;   // 同上（issue #1813）
            SpringExemptIds = s.SpringExemptIds != null ? new List<int>(s.SpringExemptIds) : new List<int>();   // issue #1819
            SpringExemptYear = s.SpringExemptYear;
            _matchInjurySeq = s.MatchInjurySeq;   // 同上（試合ごとの乱数の連番・issue #1249）
            _bigStageSeq = s.BigStageSeq;
            PendingSenbatsuFieldIds = s.PendingSenbatsuFieldIds != null
                ? new List<int>(s.PendingSenbatsuFieldIds) : new List<int>();
            PendingSenbatsuJinguRegion = s.PendingSenbatsuJinguRegion ?? "";
            PendingSenbatsuManagerIsCentury = s.PendingSenbatsuManagerIsCentury;   // 旧セーブは既定false（一般選考扱い）
            SenbatsuCenturyIds = s.SenbatsuCenturyIds != null
                ? new List<int>(s.SenbatsuCenturyIds) : new List<int>();   // 旧セーブは空＝印なし（issue #1937）
            SetSenbatsuPlacings(s.SenbatsuPlacings);   // 旧セーブは空＝結果を出さない（issue #3428）
            // 開幕週待ちの控え（issue #1864）。旧セーブには無いので null→空（控えなし）で読む。
            PendingSenbatsuOpeningFieldIds = s.PendingSenbatsuOpeningFieldIds != null
                ? new List<int>(s.PendingSenbatsuOpeningFieldIds) : new List<int>();
            PendingSenbatsuOpeningTitle = s.PendingSenbatsuOpeningTitle ?? "";
            PendingSenbatsuOpeningYearIndex = s.PendingSenbatsuOpeningYearIndex;
            // 地区大会・神宮大会の開幕週待ちの控え（issue #1847・v56）。旧セーブには無いので null→空（控えなし）で読む。
            PendingRegionalOpeningFieldIds = s.PendingRegionalOpeningFieldIds != null
                ? new List<int>(s.PendingRegionalOpeningFieldIds) : new List<int>();
            PendingRegionalOpeningTitle = s.PendingRegionalOpeningTitle ?? "";
            PendingRegionalOpeningYearIndex = s.PendingRegionalOpeningYearIndex;
            PendingJinguOpeningFieldIds = s.PendingJinguOpeningFieldIds != null
                ? new List<int>(s.PendingJinguOpeningFieldIds) : new List<int>();
            PendingJinguOpeningTitle = s.PendingJinguOpeningTitle ?? "";
            PendingJinguOpeningYearIndex = s.PendingJinguOpeningYearIndex;
            PendingJinguOpeningMyRegionPlacementIds = s.PendingJinguOpeningMyRegionPlacementIds != null
                ? new List<int>(s.PendingJinguOpeningMyRegionPlacementIds) : new List<int>();
            PendingSpringRegionalOpeningFieldIds = s.PendingSpringRegionalOpeningFieldIds != null
                ? new List<int>(s.PendingSpringRegionalOpeningFieldIds) : new List<int>();
            PendingSpringRegionalOpeningTitle = s.PendingSpringRegionalOpeningTitle ?? "";
            PendingSpringRegionalOpeningYearIndex = s.PendingSpringRegionalOpeningYearIndex;
            // 大会連鎖の中継値（v19）。**空リストは null へ戻す**＝MyRegionPlacementIds の
            // 「地区大会の順位が無ければ県大会の順位を使う」フォールバックは ?? で書かれており、
            // 空リストのまま据えると「順位0件の地区大会があった」ことになって連鎖が切れる。
            LastPrefChampionId = s.LastPrefChampionId;
            LastDistrictChampionId = s.LastDistrictChampionId;
            LastDistrictQualifierIds = s.LastDistrictQualifierIds != null && s.LastDistrictQualifierIds.Count > 0
                ? new List<int>(s.LastDistrictQualifierIds) : null;
            LastAutumnPlacementIds = s.LastAutumnPlacementIds != null && s.LastAutumnPlacementIds.Count > 0
                ? new List<int>(s.LastAutumnPlacementIds) : null;
            LastSummerPlacementIds = s.LastSummerPlacementIds != null && s.LastSummerPlacementIds.Count > 0
                ? new List<int>(s.LastSummerPlacementIds) : null;
            // 春季大会の中継値（issue #1818・v63）。空リスト/空辞書は null へ戻す（上の大会連鎖の中継値と同じ約束。
            // SpringRegionalEntry/SpringSeeding は null＝未確定で判定している）。
            LastSpringPlacementIds = s.LastSpringPlacementIds != null && s.LastSpringPlacementIds.Count > 0
                ? new List<int>(s.LastSpringPlacementIds) : null;
            SpringSeedRanks = CopyMargins(s.SpringSeedRanks);
            SpringSeedRanksYear = SpringSeedRanks != null ? s.SpringSeedRanksYear : 0;
            LastRegionalChampionId = s.LastRegionalChampionId;
            LastRegionalPlacementIds = s.LastRegionalPlacementIds != null && s.LastRegionalPlacementIds.Count > 0
                ? new List<int>(s.LastRegionalPlacementIds) : null;
            LastAutumnLossMargins = CopyMargins(s.LastAutumnLossMargins);
            LastRegionalLossMargins = CopyMargins(s.LastRegionalLossMargins);
            LastAutumnMatches = s.LastAutumnMatches != null && s.LastAutumnMatches.Count > 0
                ? new List<BracketMatch>(s.LastAutumnMatches) : null;
            LastRegionalMatches = s.LastRegionalMatches != null && s.LastRegionalMatches.Count > 0
                ? new List<BracketMatch>(s.LastRegionalMatches) : null;
            LastJinguChampionId = s.LastJinguChampionId;
        }

        // 空は null へ（MyRegionLossMargins の ?? フォールバックを切らないため）。
        private static Dictionary<int, int> CopyMargins(IReadOnlyDictionary<int, int> margins)
        {
            if (margins == null || margins.Count == 0) return null;
            var copy = new Dictionary<int, int>(margins.Count);
            foreach (var kv in margins) copy[kv.Key] = kv.Value;
            return copy;
        }

        /// <summary>
        /// 大会モードへ復帰する（issue #565 F1。<see cref="TournamentEntry.RestoreRunner"/> から呼ぶ）。
        /// <see cref="EnterTournament"/> との違いは2つ＝<b>今大会成績をリセットしない</b>（保存された成績を
        /// そのまま使う）ことと、<b>大会内経過日を0へ戻さない</b>こと。
        /// </summary>
        public void RestoreTournament(TournamentSaveState t, ITournamentRunner runner, IReadOnlyList<School> field)
        {
            Mode = GameMode.Tournament;
            Kind = t.Kind;
            // センバツだけは作り直す＝旧セーブに焼かれた1年早い題名を使わない（issue #2500）
            Title = t.Kind == TournamentKind.SenbatsuKoshien ? SenbatsuEntry.Title(GameClock.YearIndex) : t.Title;
            Runner = runner;
            Field = field ?? Array.Empty<School>();
            TournamentDay = t.TournamentDay;
            TournamentStartOffsetDays = t.StartOffsetDays;
            BannerPending = t.BannerPending;
            ResultPending = false;
            LastOutcome = null;
            NewspaperService.Attach(t.Kind, runner);
            KickPrefetch();   // 次戦ラウンドの自県裏カードを温め直す（キャッシュはセーブに載らない）。
        }

        /// <summary>新規ゲームの完全リセット: 成績・戦績を新品にし、進行状態を初期化する。</summary>
        public void ResetForNewGame()
        {
            Stats = new PlayerStatStore();
            Records = new SchoolRecordBook();
            PostingHistory.ResetForNewGame();
            History = new TournamentHistory();
            MatchHistory = new MatchRecordBook();
            MatchReplays = new MatchReplayBook();
            Analytics = new AnalyticsEventStore();
            TraitTalks = new List<TraitTalkRecord>();
            PendingReplay = null;
            Year = 1;
            MomentumLevel = 0;
            PendingMatchPressure = 0;
            BatteryLedger = new BatteryLedger();
            CohesionDelta = 0.0;
            CampSkips = CampSkips.None;
            CampCosts = CampCosts.None;
            SpringDeclinedYear = 0;
            SpringExemptIds = Array.Empty<int>();
            SpringExemptYear = 0;
            ClearTransient();
        }

        /// <summary>進行体・演出フラグ・試合フロー中継・通知バッファを初期状態へ（保存対象外の一時状態）。</summary>
        private void ClearTransient()
        {
            NewspaperService.Clear();   // 前の進行の地方大会新聞の材料を持ち越さない（issue #3012）
            Mode = GameMode.Normal;
            Kind = default;
            Title = "";
            Runner = null;
            Field = Array.Empty<School>();
            TournamentDay = 0;
            TournamentStartOffsetDays = 0;
            BannerPending = false;
            ResultPending = false;
            LastOutcome = null;
            PendingTournamentWrapUp = null;
            KoshienRunner = null;
            KoshienField = Array.Empty<School>();
            KoshienTitle = "";
            KoshienDay = 0;
            _koshienTotalRounds = 0;
            PendingKoshienChampion = null;
            SenbatsuRunner = null;
            SenbatsuField = Array.Empty<School>();
            SenbatsuTitle = "";
            SenbatsuDay = 0;
            _senbatsuTotalRounds = 0;
            PendingSenbatsuChampion = null;
            PendingSenbatsuFieldIds = new List<int>();
            PendingSenbatsuJinguRegion = "";
            PendingSenbatsuManagerIsCentury = false;
            SenbatsuCenturyIds = new List<int>();
            SenbatsuPlacings = new List<SchoolPlacing>();
            PendingSenbatsuOpeningFieldIds = new List<int>();
            PendingSenbatsuOpeningTitle = "";
            PendingSenbatsuOpeningYearIndex = 0;
            PendingRegionalOpeningFieldIds = new List<int>();
            PendingRegionalOpeningTitle = "";
            PendingRegionalOpeningYearIndex = 0;
            PendingSpringRegionalOpeningFieldIds = new List<int>();
            PendingSpringRegionalOpeningTitle = "";
            PendingSpringRegionalOpeningYearIndex = 0;
            PendingJinguOpeningFieldIds = new List<int>();
            PendingJinguOpeningTitle = "";
            PendingJinguOpeningYearIndex = 0;
            PendingJinguOpeningMyRegionPlacementIds = new List<int>();
            LastPrefChampionId = null;
            LastDistrictChampionId = null;
            LastDistrictQualifierIds = null;
            LastAutumnPlacementIds = null;
            LastSummerPlacementIds = null;
            LastSpringPlacementIds = null;
            SpringSeedRanks = null;
            SpringSeedRanksYear = 0;
            LastRegionalChampionId = null;
            LastRegionalPlacementIds = null;
            LastRegionalLossMargins = null;
            LastAutumnLossMargins = null;
            LastRegionalMatches = null;
            LastAutumnMatches = null;
            LastJinguChampionId = null;
            Lineup = null;
            ForgetLineups();   // 新規ゲームは白紙。ロードは Restore がこの後で書き戻す
            AwaitingMatchStart = false;
            ClearPracticeMatchFlow();
            _practiceManagerIsAway = false;
            // タスクを握ったまま参照だけ切ると、旧進行のプレフェッチが新しい NationRosters を背景で
            // 読み続ける（issue #1226）。Join で完了を待ってから外す（未開始/既完了なら即返る）。
            JoinPrefetch();
            StopLookahead(wait: true);   // 自校の山の外の先読みも同じ全国ロスターを読む（issue #2240）
            // 新規ゲーム/ロードは Records を丸ごと差し替える＝背景消化中だった旧大会の FoldTournament は
            // 適用先を失うので参照だけ切る（issue #529。CompleteBracketFold は null チェックで安全に無視する）。
            _bracketFoldRunner = null;
            _matchInjurySeq = 0;
            _bigStageSeq = 0;
            _injuryNotices.Clear();
            _skillNotices.Clear();
            // 前のゲームの未引き取り分が、新規ゲーム・ロード後のホームに出ないように（issue #2366）。
            _bigStageNotices.Clear();
            _practiceGraspNotices.Clear();
            _mvpNotice = null;
        }
    }
}
