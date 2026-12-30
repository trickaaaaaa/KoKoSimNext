using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Balance;

/// <summary>
/// 春季大会に「毎年出る」と「毎年辞退する」の損得を複数年のキャリアで比べる測定（issue #1820・
/// 計画書 design-05-spring-tournament-plan §9・§10-1・OPEN-QUESTIONS Q63）。
///
/// <para>同じ県・同じ開始ロスター・同じ乱数（週ごとの練習・怪我・成長イベント、大会ごとの試合）で2本のキャリアを回し、
/// 違いは「春季県大会（と勝ち進めば春季地区大会）に出るか」だけにする＝差は対の差（同じシード同士）で読む。</para>
///
/// <para>写している実ゲームの経路（Assets の GameSession / HomeState / ManagerService と同じ engine の関数）:</para>
/// <list type="bullet">
/// <item>週の練習（<see cref="DevelopmentModel.TrainWeekPlan"/>・お任せ）・調子・週次の怪我・成長イベント（<see cref="SeasonEngine"/> と同じ並び）</item>
/// <item>大会中は7日ごとに練習が半分（<see cref="TrainingCoefficients.TournamentPracticeMult"/>）、大会明けの週送りは
/// <see cref="TournamentDate.ClockWeeksAfter"/>（HomeState の後始末と同じ：大会中に練習が当たった週だけ半分の練習、残りは通常の練習週・issue #2504）</item>
/// <item>自校の試合は詳細シム（相手は永続ロスター <see cref="NationRosters.PeekTeamFor"/>）。試合後に実戦成長・守備適性・成功体験・
/// 調子・スランプの立て直し・大舞台の化け・実戦経験のスキル習得・今日のMVP（勝った公式戦）・試合中の怪我（<see cref="MatchInjuryLedger"/>）・番狂わせの名声
/// （成長イベントは SeasonEngine と同じく練習できた選手・練習した分野に絞る・覚醒のスキル習得つき）</item>
/// <item>夏のシードは <see cref="SeedRanking"/>（春に出た年は自校の県大会の順位、辞退した年は自校抜きの集計モデルの順位＝自校は最後尾）</item>
/// <item>年度末に <see cref="ManagerSeasonUpdate.Apply"/>（公式戦の勝ち数・甲子園出場・番狂わせ）で名声を更新し、翌年の新入生の質
/// （<see cref="RosterCoefficients.TalentCenterFromFame"/>）へ返す</item>
/// </list>
///
/// <para>省いたもの（両条件に同じだけ効くか、春の損得と関係が薄い）: 甲子園・センバツ・秋の地区大会の試合、練習試合、スカウト、
/// 施設・合宿の費用、AI校の年次進化、勢い・バッテリーの相性・対左投手の経験・監督成長の記録（試合の後の効きのうち小さいもの）、県大会の地区予選（地区予選を持たない県だけを選ぶ）。</para>
/// </summary>
public static class SpringChoiceSimulation
{
    public enum Arm { Enter, Decline }

    public sealed record Options
    {
        public int Years { get; init; } = 5;
        public int Careers { get; init; } = 20;
        public ulong Seed { get; init; } = 42;
        /// <summary>県（ローマ字）。地区予選を持たない県だけ（持つ県は県大会の前段を省けないので弾く）。</summary>
        public IReadOnlyList<string> Prefectures { get; init; } = new[] { "tottori", "gunma", "osaka" };
        public StartStrength Start { get; init; } = StartStrength.Middle;
        /// <summary>data/ の場所（spring-regional-tournaments.yaml・pref-formats/・school-names.yaml）。null なら上へ辿って探す。</summary>
        public string? DataDir { get; init; }
        /// <summary>春の1勝の名声の倍率（<see cref="CareerCoefficients.FameSpringWinFactor"/>）。null なら本番の値。釣り合いを探すときに振る。</summary>
        public double? SpringFameFactor { get; init; }
    }

    /// <summary>1年ぶんの記録（1キャリア・1条件）。</summary>
    public sealed record YearRow
    {
        public int Year { get; init; }
        public double FameEnd { get; init; }
        public double SummerOverall { get; init; }
        public double SummerAvgLevel { get; init; }
        public double SummerMental { get; init; }
        public int SpringGames { get; init; }
        /// <summary>春の引き分け再試合の数（SpringGames は対戦の数＝再試合を数えない）。試合として回った数は SpringGames＋これ。</summary>
        public int SpringReplays { get; init; }
        public int SpringWins { get; init; }
        public bool SpringRegional { get; init; }
        public int SummerSeedRank { get; init; }
        public bool SummerSeeded { get; init; }
        public int SummerWins { get; init; }
        public bool SummerBest8 { get; init; }
        public bool SummerChampion { get; init; }
        public int OfficialWins { get; init; }
        public int MatchInjuries { get; init; }
        public int WeeklyInjuries { get; init; }
        public int InjuredAtSummer { get; init; }
        public double PracticeWeeks { get; init; }
        /// <summary>練習の週を回した回数（倍率なし）。年の週数と一致する＝進んだ週は全部練習が回る（issue #2504）。</summary>
        public int PracticeRuns { get; init; }
        /// <summary>春の試合（県・地区）の後に試合後の成長（大舞台・スキル・スランプ立て直し）を回した回数。辞退した年は0（issue #3063）。</summary>
        public int SpringMatchGrowth { get; init; }
        public int MvpAwards { get; init; }
        public double UpsetFameGain { get; init; }
        public double UpsetFameLoss { get; init; }
    }

    public sealed record CareerRun(string Pref, int FieldSize, int Career, Arm Arm, IReadOnlyList<YearRow> Years);

    public static IReadOnlyList<CareerRun> Run(Options o)
    {
        var dataDir = o.DataDir ?? FindDataDir()
            ?? throw new InvalidOperationException("data/ が見つからない（--data で指定する）");
        foreach (var pref in o.Prefectures)
        {
            if (PrefectureNames.IdOf(pref) < 0) throw new UsageException($"県名が不明: {pref}");
            var fmt = Path.Combine(dataDir, "pref-formats", pref + ".yaml");
            if (File.Exists(fmt) && File.ReadAllText(fmt).Contains("\nspring:", StringComparison.Ordinal))
                throw new UsageException($"{pref} は春季の地区予選を持つ県（この測定は前段を省けないので使えない）");
        }

        var vocab = SchoolNamesLoader.LoadFromFile(Path.Combine(dataDir, "school-names.yaml"));
        var springSet = RegionalFormatParser.Parse(File.ReadAllText(Path.Combine(dataDir, "spring-regional-tournaments.yaml")));
        var nationCoeff = new NationCoefficients();
        var nation = NationGenerator.Generate(vocab, nationCoeff, new Xoshiro256Random(o.Seed ^ 0x1820_0000UL));

        var jobs = new List<(string Pref, int Career, Arm Arm)>();
        foreach (var pref in o.Prefectures)
            for (var c = 0; c < o.Careers; c++)
                foreach (var arm in new[] { Arm.Enter, Arm.Decline }) jobs.Add((pref, c, arm));

        var results = new ConcurrentBag<CareerRun>();
        Parallel.ForEach(jobs, job =>
        {
            var prefId = PrefectureNames.IdOf(job.Pref);
            var careerSeed = o.Seed ^ (0x1820_C000_0000UL + (ulong)(prefId * 10007 + job.Career));
            var run = new CareerRunner(nation, prefId, springSet, nationCoeff, o.Start, careerSeed, job.Arm == Arm.Enter, o.SpringFameFactor);
            var rows = new List<YearRow>(o.Years);
            for (var y = 1; y <= o.Years; y++) rows.Add(run.RunYear(y));
            results.Add(new CareerRun(job.Pref, nation.InPrefecture(prefId).Count() + 1, job.Career, job.Arm, rows));
        });
        return results.OrderBy(r => r.Pref, StringComparer.Ordinal).ThenBy(r => r.Career).ThenBy(r => r.Arm).ToList();
    }

    private static string? FindDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data");
            if (File.Exists(Path.Combine(candidate, "spring-regional-tournaments.yaml"))) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>1キャリア・1条件の進行体。年を順に回す。</summary>
    private sealed class CareerRunner
    {
        private const int ManagerId = -1;
        private const int SeasonBaseYear = 2026;

        private readonly Nation _nation;
        private readonly int _prefId;
        private readonly RegionalFormatSet _springSet;
        private readonly NationCoefficients _nationCoeff;
        private readonly ulong _seed;
        private readonly bool _enterSpring;
        private readonly NationRosters _rosters;
        private readonly List<School> _prefSchools;

        private readonly SeasonContext _ctx = new();
        private readonly SeasonCalendar _cal = new();
        private readonly GrowthStageTable _stages = new();
        private readonly TrainingCoefficients _training = new();
        private readonly InjuryCoefficients _injury = new();
        private readonly FormCoefficients _form = new();
        private readonly GrowthEventCoefficients _growthEvents = new();
        private readonly CareerCoefficients _career;
        private readonly TeamStrengthCoefficients _strength = new();
        private readonly TournamentSchedule _schedule = new();
        private readonly RosterCoefficients _rosterCoeff = new();

        private readonly List<DevelopingPlayer> _roster;
        private readonly Manager _manager;
        private int _nextId;

        // 1年ぶんの集計（RunYear の頭で空にする）
        private int _matchInjuries, _weeklyInjuries, _officialWins, _mvp, _matchSeq;
        private double _practiceWeeks;
        private int _practiceRuns;
        private int _springMatchGrowth;
        private readonly List<double> _upsets = new();

        public CareerRunner(Nation nation, int prefId, RegionalFormatSet springSet, NationCoefficients nationCoeff,
            StartStrength start, ulong seed, bool enterSpring, double? springFameFactor = null)
        {
            var career = new CareerCoefficients();
            _career = springFameFactor is { } f ? career with { FameSpringWinFactor = f } : career;
            _nation = nation;
            _prefId = prefId;
            _springSet = springSet;
            _nationCoeff = nationCoeff;
            _seed = seed;
            _enterSpring = enterSpring;
            _rosters = new NationRosters(new AiRosterDeps { SeedMix = seed });
            _prefSchools = nation.InPrefecture(prefId).ToList();

            // 開始のロスター（RosterService.Build と同じ: 3学年を開始の強さの才能中心で作り、2・3年は入学からの練習を済ませる）
            var sc = new StartStrengthCoefficients();
            var center = StartStrengths.TalentCenter(start, sc, _prefSchools.Count + 1);
            var rng = new Xoshiro256Random(seed ^ 0x57A7_0000UL);
            _roster = new List<DevelopingPlayer>();
            for (var grade = 1; grade <= 3; grade++)
                foreach (var p in ProspectGenerator.Intake(grade, _rosterCoeff, rng, talentCenter: center))
                {
                    p.Grade = grade;
                    _roster.Add(p);
                }
            StartingRoster.PreTrain(_roster);
            _nextId = PlayerIdCounter.AssignSequential(_roster, 1);
            CaptainSelector.EnsureCaptain(_roster);
            _manager = new Manager { Name = "測定監督", Fame = StartStrengths.Fame(start, sc) ?? 0.0 };
        }

        private IRandomSource Stream(ulong purpose, int year, int sub)
            => new Xoshiro256Random(_seed ^ purpose ^ ((ulong)year << 20) ^ (ulong)sub);

        private List<DevelopingPlayer> Active => _roster.Where(p => !p.IsRetired).ToList();

        private School ManagerSchool() => new()
        {
            Id = ManagerId, Name = "自校", PrefectureId = _prefId,
            Strength = TeamStrengthProfile.Compute(Active, _strength).Overall,
        };

        public YearRow RunYear(int year)
        {
            _matchInjuries = _weeklyInjuries = _officialWins = _mvp = _matchSeq = 0;
            _practiceWeeks = 0;
            _practiceRuns = 0;
            _springMatchGrowth = 0;
            _upsets.Clear();

            if (year > 1)
            {
                var talentCenter = _rosterCoeff.TalentCenterFromFame(_manager.Fame);
                var rollover = RosterLifecycle.AdvanceYear(_roster, year, _rosterCoeff, Stream(0xAD_0000_0000UL, year, 0),
                    skills: _ctx.Skills, personalities: _ctx.Personalities, form: _ctx.Form,
                    talentCenter: talentCenter, nextId: _nextId);
                _nextId = rollover.NextId;
            }

            var springGames = 0;
            var springReplays = 0;
            var springWins = 0;
            var springRegional = false;
            IReadOnlyDictionary<int, int>? springRanks = null;
            int? regionalOpenWeek = null;
            List<School>? regionalField = null;
            var summer = default(TourneyResult);
            var summerSeedRank = 0;
            var summerSeeded = false;
            double summerOverall = 0, summerAvg = 0, summerMental = 0;
            var injuredAtSummer = 0;
            var reachedKoshien = false;

            var week = 0;
            while (week < _cal.WeeksPerYear)
            {
                if (week == _cal.SpringTournamentStartWeek)
                {
                    if (_enterSpring)
                    {
                        var r = PlayTournament(TournamentKind.Spring, year, week, Field(), "春季県大会", null);
                        springGames += r.Games;
                        springReplays += r.Replays;
                        springWins += r.Wins;
                        springRanks = SeedRanking.RanksFromPlacement(r.Placement);
                        regionalField = SpringRegionalField(r.Placement, year);
                        if (regionalField is not null)
                        {
                            springRegional = true;
                            regionalOpenWeek = Math.Max(week + r.Weeks,
                                TournamentDate.OpeningWeek(_schedule, _cal, TournamentKind.SpringRegional));
                        }
                        week += r.Weeks;
                        continue;
                    }
                    // 辞退した年: 自県の他校だけで解いた順位（SpringSeeding.DeclinedRanks と同じ）。自校は持たない＝最後尾。
                    var declined = SpringRegionalEngine.RunPrefectures(_nation, new[] { _prefId }, _nationCoeff,
                        Stream(0x5D_0000_0000UL, year, 0)).FirstOrDefault();
                    springRanks = declined is null ? null : SeedRanking.RanksFromPlacement(declined.PlacementIds);
                }

                if (regionalOpenWeek == week && regionalField is not null)
                {
                    var r = PlayTournament(TournamentKind.SpringRegional, year, week, regionalField, "春季地区大会", null);
                    springGames += r.Games;
                    springReplays += r.Replays;
                    springWins += r.Wins;
                    regionalOpenWeek = null;
                    week += r.Weeks;
                    continue;
                }

                if (week == _cal.SummerTournamentStartWeek)
                {
                    var active = Active;
                    summerOverall = TeamStrengthProfile.Compute(active, _strength).Overall;
                    summerAvg = active.Count == 0 ? 0 : active.Average(p => p.AverageLevel());
                    summerMental = active.Count == 0 ? 0 : active.Average(p => p.Mental);
                    injuredAtSummer = active.Count(p => p.Injury != InjurySeverity.None);
                    var field = Field();
                    var order = SeedRanking.Order(field, springRanks);
                    summerSeedRank = order.FindIndex(s => s.Id == ManagerId) + 1;
                    summerSeeded = summerSeedRank <= TournamentDraw.SeedCountFor(field.Count);
                    summer = PlayTournament(TournamentKind.Summer, year, week, field, "夏の県大会", springRanks);
                    reachedKoshien = summer.Champion;
                    // 夏が終わった翌日に3年が引退する（SummerRetirementService）。優勝した年は甲子園の後＝第17週の引退に任せる。
                    if (!summer.Champion) RosterLifecycle.BeginNewTeam(_roster);
                    week += summer.Weeks;
                    continue;
                }

                if (week == _cal.AutumnTournamentStartWeek)
                {
                    var r = PlayTournament(TournamentKind.Autumn, year, week, Field(), "秋季県大会", null);
                    week += r.Weeks;
                    continue;
                }

                PlainWeek(year, week, 1.0);
                week++;
            }

            var (gain, loss) = FameUpsetModel.SeasonSplit(_upsets, _career);
            ManagerSeasonUpdate.Apply(_manager, reachedKoshien, nationalChampion: false, _officialWins,
                Stream(0xA6_0000_0000UL, year, 0), _career, upsetFameGain: gain, upsetFameLoss: loss, springWins: springWins);

            return new YearRow
            {
                Year = year, FameEnd = _manager.Fame,
                SummerOverall = summerOverall, SummerAvgLevel = summerAvg, SummerMental = summerMental,
                SpringGames = springGames, SpringReplays = springReplays, SpringWins = springWins, SpringRegional = springRegional,
                SummerSeedRank = summerSeedRank, SummerSeeded = summerSeeded,
                SummerWins = summer.Wins, SummerBest8 = summer.RoundsLeftAtExit <= 3, SummerChampion = summer.Champion,
                OfficialWins = _officialWins, MatchInjuries = _matchInjuries, WeeklyInjuries = _weeklyInjuries,
                InjuredAtSummer = injuredAtSummer, PracticeWeeks = _practiceWeeks, PracticeRuns = _practiceRuns, SpringMatchGrowth = _springMatchGrowth, MvpAwards = _mvp,
                UpsetFameGain = gain, UpsetFameLoss = loss,
            };
        }

        private List<School> Field() => new(_prefSchools) { ManagerSchool() };

        /// <summary>春季県大会の順位から春季地区大会の出場校を組む（SpringRegionalEntry.BuildField と同じ）。枠外・地区大会なしは null。</summary>
        private List<School>? SpringRegionalField(IReadOnlyList<int> myPlacement, int year)
        {
            var romaji = PrefectureNames.JisOrder[_prefId];
            var fmt = _springSet.RegionContaining(romaji) ?? _springSet.ForRegion(PrefectureNames.RegionOf(_prefId));
            if (fmt is null || fmt.SinglePrefecture) return null;
            var calendarYear = SeasonBaseYear + (year - 1);
            var rank = SpringRegionalEngine.RankOf(myPlacement, ManagerId);
            if (rank < 0 || rank >= Math.Max(1, fmt.BerthsFor(romaji, calendarYear))) return null;

            var prefIds = fmt.MemberPrefectures().Select(PrefectureNames.IdOf).Where(id => id >= 0).ToList();
            var others = SpringRegionalEngine.RunPrefectures(_nation, prefIds.Where(id => id != _prefId), _nationCoeff,
                Stream(0x5D_0000_0000UL, year, 1)).ToDictionary(r => r.PrefectureId, r => r.PlacementIds);
            var byId = _nation.Schools.ToDictionary(s => s.Id);
            var placements = new List<(string, IReadOnlyList<School>)>();
            foreach (var id in prefIds)
            {
                var ids = id == _prefId ? myPlacement : others[id];
                var take = Math.Max(1, fmt.BerthsFor(PrefectureNames.JisOrder[id], calendarYear));
                var schools = ids.Take(take).Select(x => x == ManagerId ? ManagerSchool() : byId[x]).ToList();
                placements.Add((PrefectureNames.JisOrder[id], schools));
            }
            var field = SpringRegionalEngine.Field(fmt, calendarYear, placements);
            return field.Count >= 2 ? field : null;
        }

        private readonly record struct TourneyResult(
            int Games, int Wins, bool Champion, int RoundsLeftAtExit, int Weeks, IReadOnlyList<int> Placement, int Replays = 0);

        /// <summary>大会1つを自校の敗退（か優勝）まで戦い、大会明けの週送り（練習半分・練習なし・通常）まで済ませる。</summary>
        private TourneyResult PlayTournament(
            TournamentKind kind, int year, int startWeek, List<School> field, string title, IReadOnlyDictionary<int, int>? springRanks)
        {
            var manager = field.First(s => s.Id == ManagerId);
            var rng = Stream(0x70_0000_0000UL, year, (int)kind);
            var resolver = new Resolver(this, kind, year, startWeek);
            var runner = new TournamentRunner(field, manager, _nationCoeff, rng, _schedule, title, resolver,
                thirdPlaceMatch: ThirdPlaceRule.AppliesTo(kind),
                springRanks: kind == TournamentKind.Summer ? springRanks : null);

            var games = 0;
            var replays = 0;
            var wins = 0;
            var champion = false;
            var lastDay = 0;
            var roundsLeft = runner.TotalRounds;
            while (!runner.Finished)
            {
                lastDay = runner.NextMatchDay;
                roundsLeft = runner.NextMatchRoundsRemaining ?? roundsLeft;
                var o = runner.PlayNextPlayerMatch();
                games++;
                replays += o.TieReplays;
                if (o.ManagerWon) wins++;
                if (o.IsChampion) champion = true;
            }
            var placement = Array.Empty<int>() as IReadOnlyList<int>;
            if (kind == TournamentKind.Spring)
            {
                runner.DrainBracketResolution();
                var byId = field.ToDictionary(s => s.Id);
                placement = KnockoutPlacement.FromMatches(runner.BuildBracketView().Matches, id => byId[id]).Select(s => s.Id).ToList();
            }

            // 大会明けの週送り（HomeState の後始末と同じ・issue #2504）。大会中に練習が当たった週
            // （<see cref="TournamentDate.PracticedWeeksDuringTournament"/>＝7日ごとに1回）は練習半分の1週として回し、
            // 残りは通常の練習週（倍率1.0）。1〜6日で負けた大会は練習が当たらないので、進んだ週は全部通常の練習週になる
            // （BaselineClockWeeks は最低1を返すので「時計だけ」の週に使わない）。
            var weeks = TournamentDate.ClockWeeksAfter(_schedule, _cal, kind, lastDay, startWeek);
            var halfWeeks = TournamentDate.PracticedWeeksDuringTournament(lastDay);
            for (var i = 0; i < weeks && startWeek + i < _cal.WeeksPerYear; i++)
            {
                var w = startWeek + i;
                PlainWeek(year, w, i < halfWeeks ? _training.TournamentPracticeMult : 1.0);
            }
            return new TourneyResult(games, wins, champion, roundsLeft, Math.Max(1, weeks), placement, replays);
        }

        /// <summary>練習1週（倍率つき）＋調子・怪我・成長イベント（SeasonEngine と同じ並び）。</summary>
        private void PlainWeek(int year, int week, double practiceMult)
        {
            RosterLifecycle.OnWeekEntered(_roster, week, _cal);
            _practiceWeeks += practiceMult;
            _practiceRuns++;
            // 練習の時点で練習できた選手（成長イベントの分野判定はこれを見る・SeasonEngine と同じ・issue #2530）。
            var trainable = TrainingFields.SnapshotTrainable(_roster, _cal, week);
            var (facilityCoef, budget) = _ctx.ResolveFacility();
            var training = _training with { FacilityCoef = facilityCoef };
            var coaching = CoachingProfile.FromManager(_manager);
            var campMult = _cal.CampMultiplier(week, _training) * practiceMult;
            foreach (var p in _roster)
            {
                if (p.IsRetired || !_cal.CanTrain(p.Grade, week)) continue;
                var alloc = TrainingPresets.Resolve(p.Plan ?? TrainingPlan.Default, budget, p, null);
                DevelopmentModel.TrainWeekPlan(p, alloc, training.ReferenceWeekMinutes, _cal.StageIndex(p.Grade, week),
                    campMult, _stages, training, _ctx.Skills, _ctx.Personalities, coaching, null, _roster);
            }

            var active = Active;
            var formRng = Stream(0xF0_0000_0000UL, year, week);
            foreach (var p in active) p.ConditionValue = FormModel.NextWeeklyCondition(p.ConditionValue, formRng, _form);
            var injuryRng = Stream(0x12_0000_0000UL, year, week);
            foreach (var p in active)
            {
                if (p.Injury == InjurySeverity.None)
                {
                    InjuryModel.WeeklyCheck(p, injuryRng, _injury, _ctx.Skills, _ctx.InjuryCatalog);
                    if (p.Injury != InjurySeverity.None) _weeklyInjuries++;
                }
                else InjuryModel.WeeklyRecover(p, _injury, _ctx.InjuryCatalog);
            }
            // 成長イベントは練習できた選手の練習した分野でだけ起きる（SeasonEngine と同じ絞り込み）。覚醒でスキルも（#1471）。
            var growth = GrowthEventModel.Week(active, Stream(0x67_0000_0000UL, year, week), _growthEvents, p =>
                trainable.Contains(p)
                    ? TrainingFields.Trained(TrainingPresets.Resolve(p.Plan ?? TrainingPlan.Default, budget, p, null))
                    : Array.Empty<TrainingField>());
            SkillAcquisitionModel.OnGrowthEvents(growth, Stream(0x5C_1000_0000UL, year, week), _ctx.SkillAcquisition);
        }

        /// <summary>自校の1試合の後始末（GameSession の合流点と同じ順）。</summary>
        private void AfterMatch(GameResult detail, bool away, School opponent, double selfStrength, TournamentKind kind,
            int year, int week)
        {
            MatchGrowthModel.Apply(detail, away, _roster, kind, week, _cal, _stages, _training);
            MatchGrowthModel.ApplyFieldingAptitude(detail, away, true, _roster, week, _cal, _stages, _training);
            MatchGrowthModel.ApplySuccess(detail, away, _roster, kind, week, _cal, _stages, _training);
            MatchConditionModel.Apply(detail, away, _roster, _form);
            var mgrRuns = away ? detail.AwayRuns : detail.HomeRuns;
            var oppRuns = away ? detail.HomeRuns : detail.AwayRuns;
            var won = mgrRuns > oppRuns;
            if (won)
            {
                _officialWins++;
                if (MatchMvp.Apply(detail, away, _roster, kind, week, _cal, _stages, _training) is not null) _mvp++;
            }
            // 起用法によるスランプの立て直し（乱数なし）・大舞台の化け・実戦経験のスキル習得（GameSession の合流点と同じ並び）。
            GrowthEventModel.SlumpRecoveryAfterMatch(detail, away, _roster, _growthEvents);
            if (kind is TournamentKind.Spring or TournamentKind.SpringRegional) _springMatchGrowth++;
            var matchKey = ((int)kind << 8) + ++_matchSeq;
            var bigStage = GrowthEventModel.BigStageProb(kind, selfStrength, opponent.Strength, _growthEvents);
            if (bigStage > 0.0)
                GrowthEventModel.BigStage(detail, away, _roster, bigStage, Stream(0xB6_0000_0000UL, year, matchKey), _growthEvents);
            SkillAcquisitionModel.AfterOfficialMatch(detail, away, _roster, Stream(0x5C_2000_0000UL, year, matchKey), _ctx.SkillAcquisition);
            var injRng = Stream(0x29_0000_0000UL, year, matchKey);
            foreach (var o in MatchInjuryLedger.Apply(detail, away, _roster, injRng, _injury))
                if (o.Kind == MatchInjuryOutcomeKind.Occurred) _matchInjuries++;
            if (mgrRuns != oppRuns) _upsets.Add(FameUpsetModel.MatchDelta(selfStrength, opponent.Strength, won, _career));
        }

        private sealed class Resolver : IPlayerMatchResolver
        {
            private readonly CareerRunner _r;
            private readonly TournamentKind _kind;
            private readonly int _year;
            private readonly int _week;

            public Resolver(CareerRunner r, TournamentKind kind, int year, int week)
            {
                _r = r;
                _kind = kind;
                _year = year;
                _week = week;
            }

            public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
                TournamentMatchContext? context = null)
            {
                var active = _r.Active;
                var self = TeamStrengthProfile.Compute(active, _r._strength).Overall;
                var mgr = RosterTeamBuilder.Build(active, "自校") with { SchoolStrength = self };
                var opp = _r._rosters.PeekTeamFor(opponent, _year) with { SchoolStrength = opponent.Strength };
                var ctx = TournamentPressure.Apply(new GameContext { MercyRuleEnabled = mercyRuleEnabled }, _kind, context);
                var away = HomeAwayAssignment.ManagerIsAway(manager.Id, opponent.Id, _year, _week);
                var res = away ? GameEngine.Play(mgr, opp, ctx, rng.Fork(2)) : GameEngine.Play(opp, mgr, ctx, rng.Fork(2));
                _r.AfterMatch(res, away, opponent, self, _kind, _year, _week);
                return new PlayerMatchDetail(res, ManagerIsAway: away);
            }

            public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
                TournamentMatchContext? context = null) => throw new NotSupportedException();
        }
    }

    // ===== 集計とレポート =====

    /// <summary>指標1つの「出場−辞退」の対の差（同じ県・同じキャリア番号どうし）の平均と標準誤差。</summary>
    public readonly record struct PairedDiff(double Enter, double Decline, double Diff, double StdErr, int N)
    {
        /// <summary>差が標準誤差の2倍を超えるか（偶然では説明しにくい差）。</summary>
        public bool Clear => N > 1 && Math.Abs(Diff) > 2 * StdErr;
    }

    public static PairedDiff Paired(IReadOnlyList<CareerRun> runs, Func<CareerRun, double> metric, string? pref = null)
    {
        var pairs = runs.Where(r => pref is null || r.Pref == pref)
            .GroupBy(r => (r.Pref, r.Career))
            .Select(g => (E: g.FirstOrDefault(r => r.Arm == Arm.Enter), D: g.FirstOrDefault(r => r.Arm == Arm.Decline)))
            .Where(p => p.E is not null && p.D is not null)
            .Select(p => (E: metric(p.E!), D: metric(p.D!)))
            .ToList();
        if (pairs.Count == 0) return new PairedDiff(0, 0, 0, 0, 0);
        var diffs = pairs.Select(p => p.E - p.D).ToList();
        var mean = diffs.Average();
        var sd = diffs.Count > 1 ? Math.Sqrt(diffs.Sum(d => (d - mean) * (d - mean)) / (diffs.Count - 1)) : 0;
        return new PairedDiff(pairs.Average(p => p.E), pairs.Average(p => p.D), mean, sd / Math.Sqrt(diffs.Count), diffs.Count);
    }

    private static readonly (string Name, string Unit, Func<CareerRun, double> Metric)[] Metrics =
    {
        ("最終年の名声", "", r => r.Years[^1].FameEnd),
        ("夏の県大会の勝ち数（年平均）", "勝", r => r.Years.Average(y => y.SummerWins)),
        ("夏の8強（年あたりの率）", "%", r => 100.0 * r.Years.Average(y => y.SummerBest8 ? 1 : 0)),
        ("夏の優勝＝甲子園（年あたりの率）", "%", r => 100.0 * r.Years.Average(y => y.SummerChampion ? 1 : 0)),
        ("夏のシード（年あたりの率）", "%", r => 100.0 * r.Years.Average(y => y.SummerSeeded ? 1 : 0)),
        ("夏のシード順位（年平均・小さいほど上）", "位", r => r.Years.Average(y => y.SummerSeedRank)),
        ("夏の開幕時のチーム総合（年平均）", "", r => r.Years.Average(y => y.SummerOverall)),
        ("夏の開幕時の部員平均Lv（年平均）", "", r => r.Years.Average(y => y.SummerAvgLevel)),
        ("夏の開幕時の精神力（年平均）", "", r => r.Years.Average(y => y.SummerMental)),
        ("公式戦の勝ち数（年平均・春を含む）", "勝", r => r.Years.Average(y => y.OfficialWins)),
        ("春の試合数（年平均）", "試合", r => r.Years.Average(y => y.SpringGames)),
        ("春季地区大会に出た（年あたりの率）", "%", r => 100.0 * r.Years.Average(y => y.SpringRegional ? 1 : 0)),
        ("今日のMVP（年あたり）", "回", r => r.Years.Average(y => y.MvpAwards)),
        ("試合中の怪我（年あたり）", "件", r => r.Years.Average(y => y.MatchInjuries)),
        ("週次の怪我（年あたり）", "件", r => r.Years.Average(y => y.WeeklyInjuries)),
        ("夏の開幕時に怪我をしている部員", "人", r => r.Years.Average(y => y.InjuredAtSummer)),
        ("練習の週（倍率込み・年あたり）", "週", r => r.Years.Average(y => y.PracticeWeeks)),
        ("番狂わせの名声（上げ・年あたり）", "", r => r.Years.Average(y => y.UpsetFameGain)),
        ("番狂わせの名声（下げ・年あたり）", "", r => r.Years.Average(y => y.UpsetFameLoss)),
    };

    public static string Report(IReadOnlyList<CareerRun> runs, Options o)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# 春季大会の出場と辞退の損得（issue #1820）");
        sb.AppendLine();
        sb.AppendLine(c, $"- 年数: {o.Years} / 県ごとのキャリア数: {o.Careers}（条件ごと） / 開始の強さ: {o.Start} / シード: {o.Seed}");
        sb.AppendLine("- 2条件は同じ開始ロスター・同じ乱数。違いは春季県大会（勝ち進めば春季地区大会）に出るかだけ。");
        sb.AppendLine("- 差＝出場−辞退（同じキャリアどうしの対の差の平均）。±は標準誤差。**太字**は差が標準誤差の2倍を超えるもの。");
        sb.AppendLine("- 省いたもの: 甲子園・センバツ・秋の地区大会の試合、練習試合、スカウト、施設、AI校の年次進化、勢い・バッテリーの相性・対左投手の経験・監督成長の記録（これらは足していない＝出場側にだけ付く小さな効きが入らず、出場の得はやや小さめに出る）。");
        sb.AppendLine();

        void Table(string? pref)
        {
            sb.AppendLine("| 指標 | 出場 | 辞退 | 差（出場−辞退） |");
            sb.AppendLine("|---|---:|---:|---:|");
            foreach (var (name, unit, metric) in Metrics)
            {
                var d = Paired(runs, metric, pref);
                var diff = string.Create(c, $"{d.Diff:+0.00;-0.00;0.00} ± {d.StdErr:0.00}{unit}");
                sb.AppendLine(c, $"| {name} | {d.Enter:0.00} | {d.Decline:0.00} | {(d.Clear ? "**" + diff + "**" : diff)} |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## 全県まとめ");
        sb.AppendLine();
        Table(null);
        foreach (var pref in runs.Select(r => r.Pref).Distinct())
        {
            var size = runs.First(r => r.Pref == pref).FieldSize;
            sb.AppendLine(c, $"## {PrefectureNames.JapaneseOf(PrefectureNames.IdOf(pref))}（{size}校）");
            sb.AppendLine();
            Table(pref);
        }

        sb.AppendLine("## 年ごとの名声（全県の平均）");
        sb.AppendLine();
        sb.AppendLine("| 年 | 出場 | 辞退 | 差 |");
        sb.AppendLine("|---|---:|---:|---:|");
        for (var y = 0; y < o.Years; y++)
        {
            var yi = y;
            var d = Paired(runs, r => r.Years[yi].FameEnd);
            sb.AppendLine(c, $"| {y + 1} | {d.Enter:0.0} | {d.Decline:0.0} | {d.Diff:+0.0;-0.0;0.0} ± {d.StdErr:0.0} |");
        }
        return sb.ToString();
    }
}
