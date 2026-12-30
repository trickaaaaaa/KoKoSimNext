#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 優勝の号外の見本の試合（撮影と検査用・エディタだけ）。紙面の形ごとに1試合。紙面の文字は本番と同じ <see cref="ChampionExtra.Compose"/> が作る
    /// ＝ここに置くのは試合の記録だけ。
    /// </summary>
    public static class ChampionPaperSamples
    {
        private const string OwnName = "宮前商工高校";
        private static readonly string[] Names =
        {
            "遠藤　琉生", "山縣　悠仁", "杉浦　大河", "藤崎　瑛太", "浅沼　琉惺", "中田　颯人", "根来　瑛大", "藤木　優希", "堀口　歩", "庄司　亮太",
            "檜山　陸", "越川　遥斗", "沖　大智", "山下　陽", "斎藤　悠大", "酒井　大地", "塩崎　優斗", "野中　秀斗", "太田　悠月", "志賀　蒼大",
        };
        private static readonly int[] Grades = { 2, 3, 3, 2, 3, 3, 2, 3, 3, 2, 3, 3, 1, 2, 3, 2, 2, 3, 2, 1 };

        public static readonly IReadOnlyList<ChampionMember> Members = Names.Select((n, i) => new ChampionMember(i + 1, n, Grades[i])).ToList();

        /// <summary>自校の打線（打順, 位置, 背番号, 打数, 安打, 打点）。</summary>
        private static readonly (int Order, FieldPosition At, int Id, int Ab, int Hits, int Rbi)[] Lineup =
        {
            (1, FieldPosition.Catcher, 2, 5, 3, 2), (2, FieldPosition.FirstBase, 3, 6, 3, 3), (3, FieldPosition.CenterField, 8, 5, 2, 1),
            (4, FieldPosition.RightField, 9, 5, 4, 5), (5, FieldPosition.LeftField, 7, 5, 2, 2), (6, FieldPosition.Shortstop, 6, 4, 1, 0),
            (7, FieldPosition.ThirdBase, 5, 5, 2, 1), (8, FieldPosition.SecondBase, 4, 4, 2, 1), (9, FieldPosition.Pitcher, 1, 4, 1, 1),
        };

        /// <summary>
        /// その紙面になる試合。<paramref name="longest"/>＝割り付けがいちばん苦しい中身（いちばん長い校名・3文字の姓・延長12回・6連覇・1つの回に2桁の点）。
        /// </summary>
        public static (ChampionExtraInput Input, bool National) For(ChampionLayout layout, bool longest = false)
        {
            var (source, result, national) = Make(layout);
            if (!longest) return (source.With(result, ownIsAway: false), national);
            (source.OwnName, source.OpponentName) = ("いちき串木野中央高校", "城山学院大付属高校");
            source.KoshienAppearance = "12年ぶり15回目";
            if (layout == ChampionLayout.Streak) source.Past = new ChampionPast(5, 1, 5, false, true);
            else if (layout != ChampionLayout.Team && layout != ChampionLayout.Vintage) source.KoshienAppearance = "2年ぶり15回目";
            string Longer(string name) => name.Replace("遠藤", "長谷川").Replace("堀口", "五十嵐").Replace("越川", "佐々木").Replace("山縣", "小野寺");
            source.Members = Members.Select(m => m with { Name = Longer(m.Name) }).ToList();
            source.Road = source.Road.Append(R("4回戦", "いちき串木野中央", 12, 10)).ToArray();
            bool extra = layout is ChampionLayout.Stadium or ChampionLayout.Vintage or ChampionLayout.Shutout;
            var own = result.HomeLineScore.ToList();
            var other = result.AwayLineScore.ToList();
            if (layout == ChampionLayout.Rout) own[4] = 12;
            if (extra)   // 自校が先攻で、12回の表に勝ち越して守り切る
            {
                own = new List<int> { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 };
                other = new List<int>(new int[12]);
            }
            var hit = result.Log[0];
            result = result with
            {
                HomeLineScore = own, AwayLineScore = other, HomeRuns = own.Sum(), AwayRuns = other.Sum(), InningsPlayed = other.Count,
                HomeBatting = result.HomeBatting.Select(b => b with { Name = Longer(b.Name) }).ToList(),
                HomePitching = result.HomePitching.Select((p, i) => p with { Name = Longer(p.Name), Outs = extra && i == 0 ? 36 - result.HomePitching.Skip(1).Sum(q => q.Outs) : p.Outs, Runs = extra ? 0 : p.Runs }).ToList(),
                Log = result.Log.Select(e => e with { BatterName = Longer(e.BatterName) }).ToList(),
            };
            if (!extra) return (source.With(result, ownIsAway: false), national);
            if (layout == ChampionLayout.Stadium) result = result with { HomePitching = new[] { P(1, 27, 0, 9), P(12, 9, 0, 3) } };
            result = result with
            {
                AwayLineScore = own, HomeLineScore = other, AwayRuns = 1, HomeRuns = 0, AwayBatting = result.HomeBatting, HomeBatting = result.AwayBatting,
                AwayPitching = result.HomePitching, HomePitching = result.AwayPitching,
                Log = new[]
                {
                    hit with { Inning = 12, IsTop = true, RunsScored = 1, BatterName = Longer(hit.BatterName) },
                    new PlayLogEntry(12, false, "室田　漣", PlateAppearanceResult.InPlayOut, 0, BatterOrder: 4, BatterSourceId: 109, BatterPosition: FieldPosition.RightField,
                        FieldedBy: FieldPosition.Shortstop, BattedClass: BattedBallClass.Grounder),
                },
            };
            return (source.With(result, ownIsAway: true), national);
        }

        private static (ChampionTitle.ExtraSource Source, GameResult Result, bool National) Make(ChampionLayout layout)
        {
            var none = ChampionPast.None;
            var again = new ChampionPast(1, 3, 0, false, true);
            var ace = new[] { P(1, 27, 3, 7) };
            var relay = new[] { P(1, 18, 1, 5), P(12, 9, 0, 3) };
            var single = Hit(8, 9, PlateAppearanceResult.Single, 1, FieldPosition.RightField);
            var last = Last(9);
            switch (layout)
            {
                case ChampionLayout.Team:
                    return Of(TournamentKind.SummerKoshien, none, "北都大付属高校", new[] { 0, 0, 0, 0, 0, 1, 0, 0, 0 }, new[] { 0, 2, 0, 0, 1, 0, 1, 0 }, relay,
                        Hit(2, 2, PlateAppearanceResult.Single, 2, FieldPosition.CenterField), last);
                case ChampionLayout.Stadium:
                    return Of(TournamentKind.Summer, none, "青雲学院高校", new[] { 0, 1, 0, 0, 0, 0, 0, 0, 0 }, new[] { 0, 0, 0, 0, 0, 1, 0, 1 },
                        new[] { P(1, 27, 1, 14, 168) }, single, last);
                case ChampionLayout.Local:
                    return Of(TournamentKind.Spring, again, "青雲学院高校", new int[9], new[] { 0, 1, 0, 0, 0, 0, 1, 0 },
                        new[] { P(1, 15, 0, 4), P(20, 6, 0, 2), P(12, 6, 0, 3) }, Hit(2, 9, PlateAppearanceResult.Double, 1, FieldPosition.LeftField), last);
                case ChampionLayout.Walkoff:
                    return Of(TournamentKind.Summer, none, "青雲学院高校", new[] { 0, 1, 0, 0, 2, 0, 0, 1, 0 }, new[] { 0, 0, 1, 0, 0, 0, 1, 0, 3 },
                        new[] { P(1, 27, 4, 7) }, Hit(9, 9, PlateAppearanceResult.HomeRun, 3, null));
                case ChampionLayout.Comeback:
                    return Of(TournamentKind.SummerKoshien, none, "北都大付属高校", new[] { 2, 0, 3, 0, 0, 0, 0, 0, 1 }, new[] { 0, 0, 0, 0, 1, 0, 1, 5 }, relay,
                        Hit(8, 9, PlateAppearanceResult.Double, 5, FieldPosition.RightField), last);
                case ChampionLayout.Shutout:
                    return Of(TournamentKind.Summer, none, "青雲学院高校", new int[9], new[] { 0, 0, 2, 0, 0, 0, 0, 0 }, new[] { P(1, 27, 0, 9, 117, 3) },
                        Hit(3, 3, PlateAppearanceResult.Double, 2, FieldPosition.LeftField), last);
                case ChampionLayout.Rout:
                    return Of(TournamentKind.Autumn, none, "青雲学院高校", new[] { 0, 0, 0, 1, 0, 0, 0, 0, 0 }, new[] { 4, 0, 2, 0, 7, 0, 2, 1 }, new[] { P(1, 27, 1, 8) },
                        Hit(1, 9, PlateAppearanceResult.HomeRun, 4, null), last);
                case ChampionLayout.Members:
                    return Of(TournamentKind.SummerKoshien, again, "北都大付属高校", new[] { 0, 0, 0, 1, 0, 0, 0, 0, 0 }, new[] { 0, 0, 0, 0, 0, 1, 0, 1 }, relay, single, last);
                case ChampionLayout.Streak:
                    return Of(TournamentKind.SummerKoshien, new ChampionPast(2, 1, 2, false, true), "北都大付属高校", new[] { 1, 0, 0, 0, 2, 0, 0, 0, 0 }, new[] { 0, 0, 0, 3, 0, 0, 0, 2 }, ace,
                        Hit(8, 9, PlateAppearanceResult.HomeRun, 2, null), last);
                case ChampionLayout.Vintage:
                    return Of(TournamentKind.SummerKoshien, new ChampionPast(1, 12, 0, false, true), "北都大付属高校", new[] { 1, 0, 0, 0, 2, 0, 0, 0, 0 }, new[] { 0, 0, 0, 3, 0, 0, 0, 2 }, ace,
                        Hit(8, 9, PlateAppearanceResult.HomeRun, 2, null), last);
                default:
                    return Of(TournamentKind.Summer, none, "青雲学院高校", new[] { 0, 1, 0, 0, 0, 1, 0, 0, 0 }, new[] { 0, 0, 2, 0, 0, 0, 1, 0 }, new[] { P(1, 27, 2, 11) }, single, last);
            }
        }

        private static (ChampionTitle.ExtraSource, GameResult, bool) Of(TournamentKind kind, ChampionPast past, string opponent, int[] away, int[] home, PitchingLine[] pitching,
            params PlayLogEntry[] log)
        {
            bool national = kind == TournamentKind.SummerKoshien, spring = kind == TournamentKind.Spring, autumn = kind == TournamentKind.Autumn;
            bool rout = home.Sum() >= 10;
            var result = new GameResult
            {
                AwayName = opponent, HomeName = OwnName, AwayRuns = away.Sum(), HomeRuns = home.Sum(), AwayLineScore = away, HomeLineScore = home,
                InningsPlayed = away.Length, TotalPitches = 240, PitcherChanges = pitching.Length - 1, Log = log, HomePitching = pitching,
                AwayPitching = new[] { new PitchingLine("三宅　陸", 24, 36, 9, home.Sum(), 4, 2, 120, 101) },
                AwayBatting = new[] { new BattingLine(1, FieldPosition.Catcher, "岸　俊介", 4, 4, 1, 0, 0, 0, 0, 0, 1, 102) { Positions = new[] { FieldPosition.Catcher } } },
                HomeBatting = Lineup.Select(b => new BattingLine(b.Order, b.At, Names[b.Id - 1], b.Ab, b.Ab, rout ? b.Hits : 1,
                    b.Id == 3 && !rout ? 1 : 0, 0, b.Id == 9 && log[0].Result == PlateAppearanceResult.HomeRun ? 1 : 0, rout ? b.Rbi : b.Id == 9 ? 2 : 0, 0, 1, b.Id)
                    { Positions = new[] { b.At } }).ToList(),
            };
            var source = new ChampionTitle.ExtraSource
            {
                Kind = kind, OwnName = OwnName, OpponentName = opponent, Area = "神奈川", HomeArea = "神奈川", KoshienAppearance = "初出場", Past = past,
                Year = 2028, Month = national ? 8 : spring ? 4 : autumn ? 10 : 7, Day = national ? 22 : spring ? 30 : autumn ? 8 : 28,
                TournamentTitle = national ? "2028年 全国高等学校野球選手権大会" : "2028年 選手権神奈川大会",
                Members = Members, Grades = Members.ToDictionary(m => m.Number, m => m.Grade),
                Road = national
                    ? new[] { R("1回戦", "阿蘇学園", 6, 2), R("2回戦", "能登西", 4, 3), R("3回戦", "いちき串木野中央", 8, 1), R("準々決勝", "奥羽第一", 3, 1), R("準決勝", "浪速台", 5, 4) }
                    : new[] { R("1回戦", "多摩川台", 7, 1), R("2回戦", "湘洋学園", 4, 2), R("3回戦", "鶴見橋商", 5, 0), R("4回戦", "三浦岬", 3, 2), R("準々決勝", "城山学院大付属", 6, 5), R("準決勝", "秦野台", 2, 1) },
            };
            return (source, result, national);
        }

        private static ChampionRoadGame R(string round, string opponent, int own, int other) => new ChampionRoadGame(round, opponent, own, other);

        private static PitchingLine P(int id, int outs, int runs, int strikeOuts, int pitches = 110, int hits = 6)
            => new PitchingLine(Names[id - 1], outs, outs + hits + 2, hits, runs, strikeOuts, 2, pitches, id);

        private static PlayLogEntry Hit(int inning, int id, PlateAppearanceResult result, int runs, FieldPosition? by)
        {
            var b = Lineup.First(x => x.Id == id);
            return new PlayLogEntry(inning, false, Names[id - 1], result, runs, BatterOrder: b.Order, BatterSourceId: id, BatterPosition: b.At, FieldedBy: by,
                BattedBearingDeg: by == null ? 31 : (double?)null);
        }

        private static PlayLogEntry Last(int inning) => new PlayLogEntry(inning, true, "室田　漣", PlateAppearanceResult.InPlayOut, 0, BatterOrder: 4, BatterSourceId: 109,
            BatterPosition: FieldPosition.RightField, FieldedBy: FieldPosition.Shortstop, BattedClass: BattedBallClass.Grounder);
    }
}
#endif
