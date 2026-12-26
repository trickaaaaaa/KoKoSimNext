using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 夏/秋の大会モードへの遷移（engine/session の実処理）を全画面共通の1経路に集約する（issue #134）。
    /// 以前は <see cref="KokoSim.Unity.Home.HomeState"/>.AdvanceWeek だけがこの判定を持っており、
    /// 練習・大会・練習試合・選手・メンバーの各タブから週を進めると大会入りを素通りしていた
    /// （＝開幕演出が出ず・試合未消化のまま3年引退）。共通クロック <see cref="GameClock"/> の週入りフックが
    /// この <see cref="Enter"/> を呼ぶことで、どのタブから週を進めても必ず大会モードへ入る。
    /// UI演出（開幕バナー・試合ダイアログ）はここでは行わず、<see cref="GameSession"/> のフラグ
    /// （BannerPending 等）を Home 側が拾って出す＝遷移とUI提示を分離する。
    /// </summary>
    public static class TournamentEntry
    {
        private static readonly NationCoefficients NationCoeff = new NationCoefficients();

        /// <summary>
        /// 大会日程（issue #583）。進行体の構築と<b>表示（実月日）で同じ実体を使う</b>＝日割りと
        /// 開幕月日が2箇所に散らないようにする。C#既定＝data/coefficients.yaml tournament: と同値。
        /// </summary>
        public static TournamentSchedule Schedule { get; } = new TournamentSchedule();
        private const int ManagerSchoolId = -1;      // 自校（生成校と衝突しない専用ID）

        /// <summary>
        /// 大会モードへ入る（進行体＋全国裏試合フルシムを構築して <see cref="GameSession"/> へ公開する）。
        /// 自県の裏試合は永続ロスターの GameEngine.Play で対話的に消化し、他県は背景でフルシムする（#43）。
        /// </summary>
        public static void Enter(TournamentKind kind)
        {
            // 引退者0人の年は背番号決定の場面が開かない＝秋の最初の大会に入るときに「一桁の背番号」を今の背番号で決着させる（#2541）。
            // 決着済みは対象外なので、背番号決定を経た年に呼んでも何も起きない。
            if (kind == TournamentKind.Autumn) ScoutPromiseTracker.AfterNumbersDecided();
            var manager = BuildManagerSchool();
            // 夏だけ北海道・東京の区画（北北海道/南北海道・東東京/西東京）を意識する。秋は47県のまま
            // ＝region=null にして従来どおり県全体を1大会にする（SummerRegions は夏の予選単位の概念）。
            var region = kind == TournamentKind.Summer
                ? SummerRegions.RegionFor(NationService.Nation.Prefectures, manager.PrefectureId, manager.DistrictId)
                : (SummerRegion?)null;

            // 秋は自校の県が地区予選を持つ（data/pref-formats/*.yaml の stages に地区予選がある）なら、
            // 県大会でなく地区予選から始める（issue autumn-district-tournament-not-wired）。
            // DistrictPlanProvider.AutumnDistrictsOf は東京の夏2択を混ぜない＝東京の秋はいきなり県大会のまま。
            var autumnDistricts = kind == TournamentKind.Autumn
                ? DistrictPlanProvider.AutumnDistrictsOf(manager.PrefectureId) : 0;
            // 春も地区予選のある県は春季地区予選から始める（issue #1819）。前年秋の上位校は予選を免除されて春季県大会から出る。
            // 自校が免除された年は地区予選を戦わない＝全地区を集計モデルで解いて、そのまま春季県大会に入る。
            var springDistricts = kind == TournamentKind.Spring
                ? DistrictPlanProvider.SpringDistrictsOf(manager.PrefectureId) : 0;
            var springExempt = springDistricts > 0
                ? GameSession.Current.SpringExemptIdsThisYear.ToHashSet() : new HashSet<int>();
            var managerExemptInSpring = springDistricts > 0 && springExempt.Contains(manager.Id);
            var actualKind = autumnDistricts > 0 ? TournamentKind.AutumnDistrict
                : springDistricts > 0 && !managerExemptInSpring ? TournamentKind.SpringDistrict
                : kind;
            var isDistrict = actualKind is TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict;

            var field = isDistrict ? BuildDistrictField(manager, manager.DistrictId ?? 0, springExempt)
                : managerExemptInSpring ? DistrictEntry.SpringFieldWhenManagerExempt(GameClock.YearIndex)
                : BuildField(manager, region);
            if (managerExemptInSpring && field.All(s => s.Id != manager.Id)) field.Insert(0, manager);
            var yearIndex = GameClock.YearIndex;
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            // 大会シードは母種（プレイ毎に変動）＋年・種別で導出。同じ母種なら完全再現される（決定論は維持）。
            var seed = TournamentSeed(actualKind, yearIndex);

            // 裏試合フルシム（#43）: 全国通算成績の今大会スコープをリセットし、自県の裏試合を永続ロスターの
            // GameEngine.Play で解決する resolver を用意する（成績を全国集計へ積む・敵AI采配を注入）。
            var stats = NationService.TournamentStats;
            stats.StartTournament(actualKind, yearIndex);
            var brains = new EnemyAiBrainFactory();
            // 自県の裏カードはメモ化 resolver で包む＝プレフェッチ（GameSession が暇な時間に背景で先行解決）で温めた
            // 結果を、本解決（BeginRound/ResolveRound）がキャッシュ命中で即座に再利用する（#試合開始前ロード短縮）。
            // ⚠ stats はここで渡さない（resolver に畳ませない）＝プレフェッチは「計算するだけ」にする。
            //   全国成績への畳み込みはランナーが裏カードを**記録した瞬間**に行う（下の onBackgroundMatch）。
            //   計算時に畳むと、大会中セーブ（issue #565）を挟んだときにメモ化キャッシュが消え、
            //   同じカードがロード後にもう一度畳まれる＝二重計上になる。
            var homeBg = BackgroundResolverFor(actualKind, yearIndex, brains);

            // 自校の一戦は詳細試合エンジンで解決（PlayerMatchResolver）。自県の裏試合は homeBg でフルシム。
            // 秋季地区予選がブロックリーグ戦の県（神奈川・issue #772）は、地区を夏の順位でシード分散した
            // 少数校ブロックに分けて総当たりする（同じ口＝ITournamentRunner で Shell は同じ手順で進める）。
            ITournamentRunner runner = isDistrict
                                       && DistrictPlanProvider.IsBlockLeagueOf(manager.PrefectureId)
                ? new BlockLeagueRunner(DistrictEntry.DrawBlocks(field, manager.PrefectureId, seed, PlayerDrawSalt), manager,
                    DistrictPlanProvider.AdvancePerBlockOf(manager.PrefectureId), NationCoeff,
                    new Xoshiro256Random(seed), Schedule, TournamentTitle(actualKind), new PlayerMatchResolver(), homeBg,
                    onBackgroundMatch: FoldBackgroundMatch)
                : new TournamentRunner(field, manager, NationCoeff, new Xoshiro256Random(seed), Schedule,
                    TournamentTitle(actualKind), new PlayerMatchResolver(), homeBg,
                    onBackgroundMatch: FoldBackgroundMatch, thirdPlaceMatch: ThirdPlaceRule.AppliesTo(actualKind),
                    // 夏のシードは春季県大会の順位で決める（春を辞退した自校は順位が無く最後尾・issue #1816）。
                    springRanks: kind == TournamentKind.Summer ? SpringSeeding.RanksForSummer() : null,
                    drawSalt: PlayerDrawSalt);
            // field も渡す（大会展望が実際の出場校＝自校＋県内校を引くため）。
            GameSession.Current.EnterTournament(actualKind, TournamentTitle(actualKind), runner, field);
            GameSession.Current.Year = yearIndex;

            // 他県（全国46〜48県）の裏試合をバックグラウンドでフルシム（自県の区画は上の runner が
            // 対話的に消化＝除外。分割県はもう片方の区画だけ背景で消化され独自の代表を出す）。
            // 夏だけ＝これは夏フォーマット（NationalTournamentEngine.BeginSummer）の49代表決めなので
            // 秋の入場でも呼ぶと「無関係な夏ブラケットを毎年もう一度引く」だけの無駄になる。かつては
            // kind を問わず毎回呼んでいたため、秋の入場のたびに AiSchoolYearLedger.AddWins（AI校進化の
            // 勝数シグナル）へ夏ぶんが二重に積まれていた（docs/design/OPEN-QUESTIONS.md 2026-08-22
            // で発見・実測で影響は小さいと確認＝15〜30年シムで標準偏差の広がりが約1.03〜1.04倍）。
            if (kind == TournamentKind.Summer) StartSummerBackgroundSim(yearIndex, calendarYear, stats, brains);

            // 春季県大会（issue #1813）は自校の県だけを戦う。他県の背景シムは回さない（春季地区大会・自地区への絞り込みで
            // 初めて他県の結果が要る＝春季大会③④）。県内の裏カードは上の homeBg が解く。

            // 秋季県大会は地区大会の出場枠判定に順位（優勝校だけでなく）が要るため、47県ぶんを別途
            // 順位付きで背景シムする（設計書05 §1.5b・RegionalEntry が読む）。夏は使わない。
            if (kind == TournamentKind.Autumn) StartAutumnBackgroundSim(yearIndex, calendarYear, stats, brains);

            // 秋季地区予選なら、同じ県の他地区も自校の地区予選を遊んでいる間に背景でフルシムしておく
            // （勝ち上がってきた相手校の選手成績を積むため・issue #1106）。成績は地区予選の後始末で1回だけ積む。
            if (isDistrict) DistrictEntry.StartOtherDistrictSim(spring: actualKind == TournamentKind.SpringDistrict);
        }

        /// <summary>
        /// 秋季全国裏試合（47県ぶんの順位付き県大会）の起動。<see cref="Enter"/> の秋分岐と
        /// <see cref="RestoreRunner"/> の追いつき実行が<b>同じシード式・同じ引数</b>で通る唯一の経路。
        /// シードを2箇所に書き写すと、ロード復帰の結果がセーブ前と食い違って樹形図がずれる。
        /// </summary>
        private static void StartAutumnBackgroundSim(
            int yearIndex, int calendarYear, NationTournamentStats stats, IEnemyBrainFactory brains,
            bool collectGarbage = true)
        {
            AutumnBackgroundSim.Start(NationService.Nation, NationService.Rosters, stats, NationCoeff, Schedule,
                yearIndex, calendarYear, NationService.PrefectureId, AutumnBackgroundSeed(yearIndex),
                brains, collectGarbage);
        }

        /// <summary>夏の背景消化で除く自校の区画（北海道・東京のみ。他は null）。</summary>
        private static int? SummerExcludeSplit()
            => SummerRegions.RegionFor(
                NationService.Nation.Prefectures, NationService.PrefectureId, NationService.DistrictId)?.Split;

        /// <summary>秋季全国裏試合のシード。母種＋年から導出＝<b>この大会の同定でもある</b>
        /// （<see cref="AutumnBackgroundSim.HasResultsFor"/> が手元の結果と突き合わせる鍵）。</summary>
        private static ulong AutumnBackgroundSeed(int yearIndex)
            => GameSeed.Master ^ (ulong)(9400 + yearIndex * 10 + (int)TournamentKind.Autumn);

        /// <summary>
        /// 夏の全国裏試合（49区画ぶんの代表決め）の起動。<see cref="StartAutumnBackgroundSim"/> と同型だが、
        /// <b>校別勝数を年間台帳へ積む</b>ぶんだけ扱いが重い＝積み直しでは <paramref name="foldLedger"/> を
        /// false にしないと AI校進化の勝数が倍になる。
        /// </summary>
        private static void StartSummerBackgroundSim(
            int yearIndex, int calendarYear, NationTournamentStats stats, IEnemyBrainFactory brains,
            bool foldLedger = true, bool collectGarbage = true)
        {
            // 自校の区画（北海道・東京は分割）だけを除外する。Enter と同じ導出でないと、
            // 積み直しで自校の区画がもう一度背景消化され代表が二重に出る（BuildManagerSchool の
            // 県・地区は NationService の同定そのものなので、ここでは直接引く）。
            NationBackgroundSim.Start(NationService.Nation, NationService.Rosters, stats, NationCoeff, Schedule,
                yearIndex, calendarYear, NationService.PrefectureId, SummerExcludeSplit(),
                SummerBackgroundSeed(yearIndex), brains, foldLedger, collectGarbage);
        }

        /// <summary>
        /// ロード復帰で、保存されない全国裏試合の結果（夏の49代表）を手元に戻して完了まで待つ。
        /// 同じシードなら結果が一致するので再計算で戻す（<see cref="RestoreRunner"/> と同じ作法・勝数は積まない）。
        /// 代表校の県予選成績の積み直し（<see cref="QualifierStatsRecovery"/>）が結果を読むために使う。
        /// </summary>
        internal static void EnsureSummerBackgroundResults(int yearIndex)
        {
            if (!NationBackgroundSim.HasResultsFor(SummerBackgroundSeed(yearIndex), NationService.PrefectureId, SummerExcludeSplit()))
            {
                var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
                StartSummerBackgroundSim(yearIndex, calendarYear, NationService.TournamentStats,
                    new EnemyAiBrainFactory(), foldLedger: false, collectGarbage: false);
            }
            NationBackgroundSim.EnsureCompleted();
        }

        /// <summary>秋季全国裏試合の結果（他県の地区順位）を手元に戻して完了まで待つ。夏の版と同じ理由。</summary>
        internal static void EnsureAutumnBackgroundResults(int yearIndex)
        {
            if (!AutumnBackgroundSim.HasResultsFor(AutumnBackgroundSeed(yearIndex), NationService.PrefectureId))
            {
                var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
                StartAutumnBackgroundSim(yearIndex, calendarYear, NationService.TournamentStats,
                    new EnemyAiBrainFactory(), collectGarbage: false);
            }
            AutumnBackgroundSim.EnsureCompleted();
        }

        /// <summary>夏の全国裏試合のシード。<b>大会シードそのもの</b>（自校の進行体と同じ値）なので
        /// <see cref="TournamentSeed"/> から引く＝<see cref="Enter"/> と食い違いようがない形にしておく。</summary>
        private static ulong SummerBackgroundSeed(int yearIndex)
            => TournamentSeed(TournamentKind.Summer, yearIndex);

        /// <summary>
        /// 自校が出る大会の抽選へ混ぜる塩（issue #2251）。ロードのたびに変わる値（<see cref="GameSeed.LoadSalt"/>・#1855）を
        /// そのまま使う＝<b>大会に入る前のセーブ</b>からやり直すと組み合わせが変わる。大会の途中のセーブは抽選済みの表を
        /// 持っている（<c>TournamentRunnerState.Current</c>・<c>RoundEntrants</c>）ので、ロードしても表は変わらない。
        ///
        /// <para>混ぜるのは抽選の列だけ（<see cref="TournamentDraw.Salted"/>）＝試合の列・他県の大会（裏の全国シム）は
        /// 今のまま（オーナー決定 2026-12-10）。まだ一度もロードしていない間は 0
        /// ＝塩を入れる前と同じ表。観るだけの大会（自校が出ない大会）には渡さない。</para>
        /// </summary>
        internal static ulong PlayerDrawSalt => GameSeed.LoadSalt;

        /// <summary>大会シード（母種＋年＋種別）。<see cref="Enter"/> の進行体と
        /// <see cref="SummerBackgroundSeed"/> の唯一の出どころ。地区予選から続く秋季県大会
        /// （<see cref="DistrictEntry"/>）も同じ式を使うため internal。</summary>
        internal static ulong TournamentSeed(TournamentKind kind, int yearIndex)
            => GameSeed.Master ^ (ulong)(9000 + yearIndex * 10 + (int)kind);

        /// <summary>
        /// 大会種別ごとの裏カード resolver（球場・天候・メモ化）の<b>唯一の組み立て口</b>。
        /// 最初から始めるとき（各 Entry）とセーブから復帰するとき（<see cref="RestoreRunner"/>）が同じ種別なら
        /// 同じ resolver になる＝ロードを挟んでも球場・天候が変わらない（issue #1107）。
        /// <b>ここでは成績を畳まない</b>（畳み込みはランナーが裏カードを記録した瞬間に
        /// <see cref="FoldBackgroundMatch"/> で行う。計算時に畳むと中断・復帰で二重計上になる）。
        /// </summary>
        internal static IBackgroundMatchResolver? BackgroundResolverFor(
            TournamentKind kind, int yearIndex, IEnemyBrainFactory? brains = null)
        {
            // ブラウザ版は裏カードを集計モデルで決める（null＝ランナーが集計モデルで解く・#1588 オーナー判断）。
            if (!BackgroundWork.RunsFullBackgroundGames) return null;
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            brains ??= new EnemyAiBrainFactory();
            if (kind is TournamentKind.Summer or TournamentKind.Autumn or TournamentKind.AutumnDistrict
                or TournamentKind.Spring or TournamentKind.SpringRegional or TournamentKind.SpringDistrict)
            {
                var weatherCtx = new GameContext { Weather = WeatherModel.ForTournament(Schedule, kind) };   // Issue #803/#971
                return new MemoizingBackgroundResolver(
                    new BackgroundMatchResolver(NationService.Rosters, weatherCtx, yearIndex, stats: null,
                        modernRules: null, calendarYear: calendarYear, brains: brains,
                        // 県大会（夏・秋・秋季地区予選）＝自校の試合と同じ汎用ティア球場（issue #636・MatchStadium と同じ判定）
                        useRegionalStadiumTier: true, summerStadiums: kind == TournamentKind.Summer,
                        // 秋季地区予選は県の決勝球場を使わない（決定27・MatchStadium と同じ・issue #1020）
                        // 春季地区大会も県の決勝球場を使わない（開催県を持たない・MatchStadium と同じ・issue #1814）
                        prefectureFinalStadiums: kind != TournamentKind.AutumnDistrict && kind != TournamentKind.SpringRegional
                            && kind != TournamentKind.SpringDistrict,
                        // 自県の上位ティア校の試合は再生データを残す（issue #1580）
                        replays: new MatchReplayCollector(kind, yearIndex)));
            }

            // 地区大会＝その年の開催県の球場（序盤は市営級・準決勝と決勝は開催県の秋の決勝球場。自校戦と同じ判定・issue #1860）
            if (kind == TournamentKind.Regional && MatchStadium.RegionalHostPrefectureId(yearIndex) is { } host)
                return new MemoizingBackgroundResolver(
                    new BackgroundMatchResolver(NationService.Rosters, new GameContext(), yearIndex, stats: null,
                        modernRules: null, calendarYear: calendarYear, brains: brains,
                        useRegionalStadiumTier: true, venuePrefectureId: host,
                        replays: new MatchReplayCollector(kind, yearIndex)));

            // 甲子園・センバツ・神宮（開催県が決まらない地区大会も）＝自校戦と同じ球場（設計書13 §1）。天候は夏の甲子園だけ（Issue #803/#971）。
            var ctx = new GameContext { Field = MatchStadium.For(kind) };
            if (kind == TournamentKind.SummerKoshien) ctx = ctx with { Weather = WeatherModel.ForTournament(Schedule, kind) };
            return new MemoizingBackgroundResolver(
                new BackgroundMatchResolver(NationService.Rosters, ctx, yearIndex, stats: null,
                    modernRules: null, calendarYear: calendarYear, brains: brains,
                    replays: new MatchReplayCollector(kind, yearIndex)));
        }

        /// <summary>裏カード（自校非関与）の成績を全国の今大会・通算スコープへ積む。全大会共通の唯一の口。</summary>
        internal static void FoldBackgroundMatch(int awayId, int homeId, GameResult g)
            => NationService.TournamentStats.FoldMatch(awayId, homeId, g);

        /// <summary>
        /// セーブから大会モードへ復帰する（issue #565 F1）。<see cref="Enter"/> と同じ部品で resolver を
        /// 組み直し、進行体だけをセーブの状態から作る。
        ///
        /// <para><b>ここで <c>stats.StartTournament()</c> を呼んではいけない</b>＝今大会成績は
        /// <see cref="NationService.Restore"/> で復元済みで、呼ぶとその場で全部消える。</para>
        ///
        /// <para><b>全国裏試合（夏 <see cref="NationBackgroundSim"/>・秋 <see cref="AutumnBackgroundSim"/>）は
        /// 起動し直す</b>。結果はセーブに載らない static なので、Play を起動し直してからロードすると空になり、
        /// 夏は「甲子園が開かれない」・秋は「自県ぶんだけの2校の地区大会」になる。同じシードなら結果が
        /// バイト一致する（base rng は Fork のみで進めない）ので、セーブへ焼かず再計算で戻す。</para>
        ///
        /// <para>⚠ <b>夏は <c>foldLedger:false</c> で積み直す</b>。<c>AiSchoolYearLedger.AddWins</c>
        /// （AI校進化の勝数シグナル）はセーブ（<c>nationYearWins</c>）から復元済みなので、
        /// ここで積むと勝数が倍になる。秋は勝数を持たないのでこの区別が要らない。</para>
        /// </summary>
        public static void RestoreRunner(TournamentSaveState t)
        {
            if (t == null) return;
            // 強さは入場時の値のまま（今の部員から計算し直すとシードの序列・上振れ・温存の判断がずれる・issue #3012）。
            var manager = BuildManagerSchool(t.ManagerStrength);
            var field = ResolveField(t.FieldSchoolIds, manager);
            var yearIndex = GameClock.YearIndex;
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var brains = new EnemyAiBrainFactory();
            var stats = NationService.TournamentStats;   // 復元済み＝StartTournament は呼ばない
            var homeBg = BackgroundResolverFor(t.Kind, yearIndex, brains);

            // リーグ戦の状態が載っていればリーグ戦（issue #772）。v22 以前の地区予選の途中は勝ち抜き戦のまま続く
            var runner = TournamentRunners.FromSaved(t.Runner, field, manager, NationCoeff, Schedule,
                new PlayerMatchResolver(), homeBg,
                onBackgroundMatch: FoldBackgroundMatch);
            GameSession.Current.RestoreTournament(t, runner, field);

            // 秋の連鎖（県大会→地区大会→明治神宮）の途中で復帰したときは、47県ぶんの秋季県大会を
            // 背景で積み直す。結果はセーブに載らない static なので、Play を起動し直してからロードすると
            // 空のまま地区大会が組まれ、自県ぶんだけの「2校の地区大会」になる（2040年秋に実機発症）。
            //
            // 地区大会・明治神宮での復帰でも要る＝JinguEntry.ComputeOtherRegions が他9地区を組むときに
            // 同じ結果を読むため。**待たない**のが要点で、通常経路（Enter）も大会入場時に背景起動して
            // 待つのは県大会が終わる瞬間の EnsureCompleted() だけ。復帰時点ではまだ試合が残っているので、
            // 試合を1つ消化する間に終わる＝ロード時間は伸びない（47県で実測80ms）。
            // 秋季地区予選の途中で復帰したときは、他地区の背景フルシムも回し直す（結果はセーブに載らない。
            // 成績はまだ積んでいない＝回し直しても二重計上にならない・issue #1106）。
            if (t.Kind == TournamentKind.AutumnDistrict) DistrictEntry.StartOtherDistrictSim();
            if (t.Kind == TournamentKind.SpringDistrict) DistrictEntry.StartOtherDistrictSim(spring: true);   // issue #1819

            if (t.Kind == TournamentKind.AutumnDistrict || t.Kind == TournamentKind.Autumn
                || t.Kind == TournamentKind.Regional || t.Kind == TournamentKind.Jingu)
            {
                if (!AutumnBackgroundSim.HasResultsFor(AutumnBackgroundSeed(yearIndex), NationService.PrefectureId))
                    StartAutumnBackgroundSim(yearIndex, calendarYear, stats, brains, collectGarbage: false);
            }

            // 夏の県大会の途中で復帰したときも同じ理由で積み直す（49代表が空だと甲子園が開かれない）。
            // 秋と違うのは校別勝数の扱いだけ＝勝数はセーブ（nationYearWins）から復元済みなので
            // foldLedger:false で積まない。積むと AI校進化の勝数が倍になる。
            //
            // 甲子園本戦（SummerKoshien）での復帰では要らない。49代表は進行体（fieldSchoolIds）に
            // 焼かれており、KoshienEntry.EnterAfterPrefectureTournament はもう走らないため。
            if (t.Kind == TournamentKind.Summer
                && !NationBackgroundSim.HasResultsFor(SummerBackgroundSeed(yearIndex), NationService.PrefectureId, SummerExcludeSplit()))
            {
                StartSummerBackgroundSim(
                    yearIndex, calendarYear, stats, brains, foldLedger: false, collectGarbage: false);
            }
        }

        /// <summary>
        /// 保存された出場校 Id を School へ戻す。自校（Id=-1）は現在のロスターから組み直す
        /// （強さは実戦成長で動くが、シード配置は保存された並びを使うので樹形図はずれない）。
        /// 見つからない Id は捨てず例外にする＝黙って出場校が減った大会を作らない。
        /// </summary>
        private static List<School> ResolveField(List<int> ids, School manager)
        {
            var field = new List<School>(ids?.Count ?? 0);
            if (ids == null) return field;
            foreach (var id in ids)
            {
                if (id == manager.Id) { field.Add(manager); continue; }
                var s = NationService.SchoolById(id);
                if (s == null) throw new InvalidOperationException($"セーブの出場校 Id={id} が全国に見つかりません。");
                field.Add(s);
            }
            return field;
        }

        /// <summary>
        /// 開幕バナー用の大会名（例「2028年 選手権神奈川大会」）。ホームのバナー表示と同一の表記。
        /// 県は自校の本拠県から引く（issue #585 で可変になった）。夏は短縮形（神奈川）、
        /// 秋は正式名（神奈川県）＝実在の大会名の慣習に合わせる。秋季地区予選は自校の地区名を括弧で添える（#725）。
        /// </summary>
        public static string TournamentTitle(TournamentKind kind)
        {
            var year = SeasonClock.SeasonBaseYear + (GameClock.YearIndex - 1);
            var pref = NationService.PrefectureId;
            if (kind == TournamentKind.Summer) return year + "年 " + KokoSim.Engine.Season.DisplayNames.Current.PrefSummerPrefix + PrefectureNames.ShortOf(pref) + "大会";
            if (kind == TournamentKind.Spring) return year + "年 春季" + PrefectureNames.JapaneseOf(pref) + "大会";
            // 地区が1つだけの県（京都）の予選は、実際の呼び名の「1次戦」（府全体を1地区にした予選・issue #2362）。
            if (kind is TournamentKind.SpringDistrict or TournamentKind.AutumnDistrict && DistrictPlanProvider.DistrictsOf(pref) == 1)
                return year + "年 " + (kind == TournamentKind.SpringDistrict ? "春季" : "秋季") + PrefectureNames.JapaneseOf(pref) + "大会 1次戦";
            if (kind == TournamentKind.SpringDistrict)
            {
                // 自校が戦う地区を添える（例「春季埼玉県地区予選（東部地区）」・issue #1819）。
                var sd = NationService.DistrictId ?? 0;
                return year + "年 春季" + PrefectureNames.JapaneseOf(pref) + "地区予選"
                    + "（" + DistrictPlanProvider.DistrictTitleName(pref, sd) + "）";
            }
            if (kind == TournamentKind.AutumnDistrict)
            {
                // 自校が戦う地区を添える（例「秋季神奈川県地区予選（湘南地区）」。issue #725）。
                // 地区未設定（新規ゲーム設定を通らない起動）は Enter の組み合わせと同じく第0地区とみなす。
                var d = NationService.DistrictId ?? 0;
                return year + "年 秋季" + PrefectureNames.JapaneseOf(pref) + "地区予選"
                    + "（" + DistrictPlanProvider.DistrictTitleName(pref, d) + "）";
            }
            return year + "年 秋季" + PrefectureNames.JapaneseOf(pref) + "大会";
        }

        private static School BuildManagerSchool(double? savedStrength = null)
        {
            var trainable = RosterService.Active.Where(p => p.Grade <= 3).ToList();
            // 総合＝6指標のリーグ標準化総合（③）。復元のときは入場時に保存した値を使う（無い旧セーブは計算し直す）。
            var strength = savedStrength ?? (trainable.Count == 0 ? 40.0 : TeamOverall.Of(trainable));
            return new School
            {
                Id = ManagerSchoolId, Name = NationService.ManagerSchoolDisplayName,
                PrefectureId = NationService.PrefectureId, DistrictId = NationService.DistrictId,
                Strength = strength,
            };
        }

        /// <summary>
        /// 出場校。<paramref name="region"/> が付いている（＝夏・分割県）ときは自校の区画だけに絞る
        /// （<see cref="SummerRegions.Entrants"/>）。null（秋、または夏の非分割県）は従来どおり
        /// <see cref="NationService.PrefectureSchools"/>＝県全体（両者は非分割県では同じ中身になる）。
        /// </summary>
        private static List<School> BuildField(School manager, SummerRegion? region)
        {
            // 母集団は NationService（全画面の単一ソース）。練習試合の申込先と同じ School を引く。
            var pool = region is { } r
                ? SummerRegions.Entrants(NationService.Nation, r)
                : NationService.PrefectureSchools;
            var field = new List<School> { manager };
            foreach (var s in pool)
            {
                if (s.Id == manager.Id) continue;
                field.Add(s);
            }
            return field;
        }

        /// <summary>
        /// 秋季地区予選の出場校。自校の県内地区（<paramref name="districtId"/>）と同じ地区のAI校だけに絞る
        /// （<see cref="BuildField"/> の地区版）。地区は <see cref="NationGenerator"/> が
        /// <c>DistrictPlanProvider.Plan</c> の地区数から地理固定割で付与済み（設計書05 §2.2）。
        /// </summary>
        private static List<School> BuildDistrictField(School manager, int districtId, ICollection<int> exempt)
        {
            var field = new List<School> { manager };
            foreach (var s in NationService.PrefectureSchools)
            {
                if (s.Id == manager.Id) continue;
                if (exempt != null && exempt.Contains(s.Id)) continue;   // 春の予選免除（前年秋の上位・issue #1819）
                if (s.DistrictId == districtId) field.Add(s);
            }
            return field;
        }
    }
}
