using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Analytics;
using KokoSim.Unity.MatchResult;
using KokoSim.Unity.Member;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>選手一覧の作り直し（issue #3454）: 名簿の並べ替え・固定、守備力の図、公式戦の歩み、選手分析の試合の行。</summary>
    public class PlayerListScreenTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        // ===== 名簿 =====

        private static readonly PlayerSort[] PowerColumns = { PlayerSort.Batting, PlayerSort.Mobility, PlayerSort.Defense, PlayerSort.Pitching };

        [Test]
        public void Sort_StartsWithSeniorsFirst_ThenByName()
        {
            var v = new PlayerListState().BuildView();
            Assert.AreEqual(PlayerSort.Grade, v.Sort);
            Assert.IsTrue(v.Descending);
            var expected = RosterService.Active.OrderByDescending(p => p.Grade).ThenBy(p => p.Name, System.StringComparer.Ordinal).Select(p => p.Name);
            CollectionAssert.AreEqual(expected.ToList(), v.Rows.Select(r => r.Name).ToList());
        }

        [Test]
        public void Sort_EveryPowerColumn_BestFirst_AndReverses()
        {
            for (var c = 0; c < PowerColumns.Length; c++)
            {
                var state = new PlayerListState();
                state.Press(PowerColumns[c]);
                var down = state.BuildView().Rows.Select(r => r.Powers[c].Value).ToList();
                CollectionAssert.AreEqual(down.OrderByDescending(x => x).ToList(), down, PowerColumns[c] + " は高い順から");
                state.Press(PowerColumns[c]);
                var up = state.BuildView().Rows.Select(r => r.Powers[c].Value).ToList();
                CollectionAssert.AreEqual(up.OrderBy(x => x).ToList(), up, PowerColumns[c] + " をもう一度押すと低い順");
            }
        }

        [Test]
        public void Sort_NumberAndInjury_KeepBlanksAtTheBottom_InBothDirections()
        {
            var roster = RosterService.Active;
            for (var i = 0; i < roster.Count; i++) roster[i].UniformNumber = i == 0 ? 0 : 30 - i;
            Injure(roster[1], 2);
            Injure(roster[2], 9);

            var state = new PlayerListState();
            state.Press(PlayerSort.Number);
            var rows = state.BuildView().Rows;
            Assert.AreEqual(rows.Where(r => r.UniformNumber > 0).Min(r => r.UniformNumber), rows[0].UniformNumber, "番号は小さい順から");
            Assert.AreEqual(0, rows.Last().UniformNumber);
            state.Press(PlayerSort.Number);
            Assert.AreEqual(0, state.BuildView().Rows.Last().UniformNumber, "逆順でもベンチ外は末尾");

            state.Press(PlayerSort.Injury);
            rows = state.BuildView().Rows;
            Assert.AreEqual(roster[2].Name, rows[0].Name, "長くかかる故障から");
            Assert.AreEqual(roster[1].Name, rows[1].Name);
            state.Press(PlayerSort.Injury);
            rows = state.BuildView().Rows;
            Assert.AreEqual(roster[1].Name, rows[0].Name);
            Assert.AreEqual(0, rows.Last().InjuryWeeks, "逆順でも健常者が上に来ない");
        }

        private static void Injure(DevelopingPlayer p, int weeks)
        {
            p.Injury = InjurySeverity.Minor;
            p.InjuryType = InjuryType.Sprain;
            p.InjuryWeeksRemaining = weeks;
        }

        [Test]
        public void Sort_Name_BothDirections()
        {
            var state = new PlayerListState();
            state.Press(PlayerSort.Name);
            var names = state.BuildView().Rows.Select(r => r.Name).ToList();
            CollectionAssert.AreEqual(names.OrderBy(n => n, System.StringComparer.Ordinal).ToList(), names);
            state.Press(PlayerSort.Name);
            CollectionAssert.AreEqual(names.AsEnumerable().Reverse().ToList(), state.BuildView().Rows.Select(r => r.Name).ToList());
        }

        [Test]
        public void Power_GradeComesFromTheShownNumber()
        {
            var p = new PlayerPower(39.6);
            Assert.AreEqual(40, p.Value);
            Assert.AreEqual("E", p.Grade, "39.6 は「E 40」（数字と食い違う「F 40」にしない）");
            Assert.AreEqual("F", new PlayerPower(39.4).Grade);
        }

        [Test]
        public void Pick_HoverPreviews_PressLocks_AndPressAgainUnlocks()
        {
            var state = new PlayerListState();
            var pick = new PlayerListPick();
            PlayerSelection.Index = 0;
            Assert.IsFalse(pick.Chosen, "選ぶまでは先頭の行");
            Assert.IsTrue(pick.Hover(3, state), "乗せると替わる");
            Assert.IsTrue(pick.Chosen);
            Assert.IsFalse(pick.Hover(3, state), "同じ行なら描き直さない");

            pick.Press(3, state);
            Assert.AreEqual(3, pick.Locked);
            Assert.IsFalse(pick.Hover(5, state), "固定中は乗せても替わらない");
            Assert.AreEqual(3, PlayerSelection.Index);
            Assert.IsTrue(pick.Press(5, state), "別の行を押すと、そちらへ固定し直す");
            Assert.AreEqual((5, 5), (pick.Locked, PlayerSelection.Index));

            pick.Press(5, state);
            Assert.AreEqual(-1, pick.Locked);
            Assert.IsTrue(pick.Hover(1, state), "外したら、また乗せるだけで替わる");
        }

        [Test]
        public void Pick_Open_KeepsTheChoice_ButNotAcrossGames()
        {
            var state = new PlayerListState();
            var pick = new PlayerListPick();
            pick.Press(2, state);
            pick.Open(new PlayerListState());
            Assert.AreEqual((true, 2), (pick.Chosen, pick.Locked), "ほかの画面から戻っても選んだまま");

            PlayerSelection.Index = 4;   // 選手分析の名簿で替えた
            pick.Open(state);
            Assert.AreEqual((true, -1), (pick.Chosen, pick.Locked), "別の選手に替わっていたら固定だけ外す");

            pick.Press(2, state);
            SaveGameIO.ResetForNewGame();
            pick.Open(new PlayerListState());
            Assert.AreEqual((false, -1), (pick.Chosen, pick.Locked), "新しいゲームでは前の選択と固定を持ち越さない");

            PlayerSelection.Index = 3;
            PlayerSelection.Pinned = true;   // 通知から指名して開いた
            pick.Open(new PlayerListState());
            Assert.IsTrue(pick.Chosen, "先頭の行に戻さない");
            Assert.IsFalse(PlayerSelection.Pinned);
            Assert.AreEqual(3, PlayerSelection.Index);
        }

        [Test]
        public void Layout_HasEveryElementTheControllersBind()
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/PlayerList.uxml").Instantiate();
            foreach (var name in new[]
            {
                "roster-head", "player-rows", "number", "name", "meta-grade", "captain-badge", "meta-tb", "meta-injury", "meta-promise",
                "tab-abilities-btn", "tab-stats-btn", "open-analytics", "fielder-abils", "field-map", "pitcher-abils", "pitch-chart",
                "growth", "growth-tab-batting", "growth-tab-pitching", "growth-tab-defense", "radar", "hidden-list", "skills-list", "skills-empty",
                "scope-official", "scope-career", "career-totals", "stats-empty", "career-walk-panel", "career-walk", "tab-abilities", "tab-stats",
            })
                Assert.NotNull(tree.Q(name), "PlayerList.uxml に " + name + " が無い");
        }

        // ===== 守備力の図 =====

        [Test]
        public void FieldMap_MatchesTheAptitudeOfMemberSetting()
        {
            for (var i = 0; i < RosterService.Active.Count; i++)
            {
                var cards = new PlayerDetailState().BuildView(i).Field;
                var member = new MemberSettingState();
                member.SetHovered(i);
                var v = member.BuildView();
                var apt = v.HasAptB ? v.AptB : v.AptA;
                Assert.AreEqual(9, cards.Count);
                Assert.AreEqual(9, apt.Count, "前提: メンバー設定に守備適性が出ている");
                CollectionAssert.AreEqual(apt, cards.Select(c => Tiers.FromStrength(c.Value.Value).ToString()).ToList(), RosterService.Active[i].Name);
                Assert.IsTrue(cards.All(c => !c.IsNow), "どの位置も勧めない（赤枠は試合中だけ）");
            }
        }

        // ===== 公式戦の歩み =====

        private const string Name = "北大路　虎次郎";
        private const FieldPosition P = FieldPosition.Pitcher;

        private static MatchRecord Game(int year, TournamentKind kind, int month, int day, bool won = false, string round = "1回戦",
            string name = Name, BoxEntry entry = BoxEntry.Starter, int order = 5, FieldPosition[] positions = null, int atBats = 4, int hits = 1,
            int outs = 0, int runs = 0, string starter = null)
        {
            positions = positions ?? new[] { FieldPosition.CenterField };
            var batting = new List<MatchRecordBatter>();
            if (starter != null) batting.Add(new MatchRecordBatter(order, P, BoxEntry.Starter, new[] { P }, starter, 1, 0, 0, 0, 0, 0, 0, 0, 0));
            batting.Add(new MatchRecordBatter(order, positions.Length > 0 ? positions[0] : P, entry, positions, name, atBats, hits, hits, 0, 0, 0, 0, 0, 0));
            var pitching = new List<MatchRecordPitcher>();
            if (starter != null) pitching.Add(new MatchRecordPitcher(starter, 9, 30, 1, 1, 0, 0));
            if (outs > 0) pitching.Add(new MatchRecordPitcher(name, outs, 20, 2, 3, 1, runs));
            var cells = Enumerable.Range(1, atBats).Select(k => new MatchRecordPa(k,
                k <= hits ? PlateAppearanceResult.Single : PlateAppearanceResult.Strikeout, false, false, false)).ToList();
            var own = new MatchRecordSide(1, 1, 0, new[] { 1 }, batting, pitching, new[] { new MatchRecordPaRow(order, name, cells) });
            var opp = new MatchRecordSide(1, 1, 0, new[] { 1 }, new MatchRecordBatter[0], new MatchRecordPitcher[0], new MatchRecordPaRow[0]);
            return new MatchRecord
            {
                Year = year, Kind = kind, Month = month, Day = day, RoundName = round, OpponentName = "北嶺高校",
                ManagerIsAway = true, OwnRuns = won ? 5 : 1, OpponentRuns = won ? 1 : 5, Away = own, Home = opp,
            };
        }

        private static List<CareerCup> Cups(List<MatchRecord> records, int grade, int year, params TournamentHistoryEntry[] history)
            => OfficialCareer.Cups(records, OfficialCareer.GamesOf(records, Name, grade, year), history, (g, y, s) => g * 10, _ => 2);

        [Test]
        public void GamesOf_IgnoresGraduatesWithTheSameName_AndGamesWithoutHim()
        {
            var records = new List<MatchRecord>
            {
                Game(3, TournamentKind.Summer, 7, 10),               // 同じ名前の卒業生（5年度の2年生はまだ入学前）
                Game(4, TournamentKind.Summer, 7, 10),
                Game(4, TournamentKind.Autumn, 9, 10, name: "別の選手"),
                new MatchRecord { Year = 5, Kind = TournamentKind.Summer, OwnRuns = 1 },   // スコアだけの試合
                Game(5, TournamentKind.Summer, 7, 10),
            };
            var games = OfficialCareer.GamesOf(records, Name, grade: 2, currentYear: 5);
            CollectionAssert.AreEqual(new[] { 4, 5 }, games.Select(g => g.Record.Year).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 2 }, games.Select(g => g.GradeYear).ToArray(), "当時の学年");
        }

        [Test]
        public void Cups_NewestFirst_AutumnAsOne_AndSummerNationalApart()
        {
            var records = new List<MatchRecord>
            {
                Game(4, TournamentKind.Summer, 7, 10, won: true), Game(4, TournamentKind.Summer, 7, 14, round: "2回戦"),
                Game(4, TournamentKind.SummerKoshien, 8, 10),
                Game(4, TournamentKind.AutumnDistrict, 9, 10, won: true), Game(4, TournamentKind.Autumn, 9, 20, name: "別の選手"),
                Game(5, TournamentKind.Spring, 4, 20),
            };
            var cups = Cups(records, grade: 2, year: 5,
                new TournamentHistoryEntry(4, TournamentKind.Summer, "2回戦", false, 1, "x"),
                new TournamentHistoryEntry(3, TournamentKind.SummerKoshien, "決勝", true, 1, "x"));

            CollectionAssert.AreEqual(new[] { "春の大会", "秋の大会", "夏の" + DisplayNames.Current.Koshien, "夏の県大会" }, cups.Select(c => c.Title).ToArray());
            CollectionAssert.AreEqual(new[] { 2, 1, 1, 1 }, cups.Select(c => c.GradeYear).ToArray());
            Assert.AreEqual("1勝1敗", cups[1].Result, "大会の結果の記録が無い秋は勝敗の数（出ていない試合も数える）");
            Assert.AreEqual("0勝1敗", cups[2].Result, "別の年度の結果を拾わない");
            Assert.AreEqual("2回戦敗退", cups[3].Result);
            CollectionAssert.AreEqual(new[] { "7/14", "7/10" }, cups[3].Games.Select(g => g.Date).ToArray(), "大会の中も新しい順");
            Assert.AreEqual(10, cups[3].UniformNumber);
        }

        [Test]
        public void Cups_SummaryAddsUpTheRowsItHeads()
        {
            var records = new List<MatchRecord>
            {
                Game(5, TournamentKind.Summer, 7, 10, atBats: 4, hits: 1, outs: 9, runs: 3),
                Game(5, TournamentKind.Summer, 7, 14, atBats: 2, hits: 1, outs: 9),
            };
            var cup = Cups(records, 1, 5).Single();
            string Of(string label) => cup.Summary.Single(c => c.Label == label).Value;
            Assert.AreEqual(".333", Of("打率"));
            Assert.AreEqual("2", Of("打点"));
            Assert.AreEqual("6", Of("奪三振"));
            Assert.AreEqual("6.00", Of("防御率"), "自責点2＋2・6回");

            var unknown = OfficialCareer.Cups(records, OfficialCareer.GamesOf(records, Name, 1, 5), new TournamentHistoryEntry[0], (g, y, s) => 0, _ => null).Single();
            Assert.IsFalse(unknown.Summary.Any(c => c.Label == "防御率"), "自責点の記録が無ければ防御率を出さない");
        }

        [Test]
        public void EveryTournamentKind_HasASection()
        {
            foreach (TournamentKind kind in System.Enum.GetValues(typeof(TournamentKind)))
                Assert.DoesNotThrow(() => OfficialCareer.SeasonOf(kind), kind.ToString());
        }

        [Test]
        public void Appearance_TextAndColor()
        {
            AppearanceView Of(MatchRecord r) => AppearanceView.Of(GameAppearance.Find(r, Name));
            var moved = Of(Game(5, TournamentKind.Summer, 7, 10, positions: new[] { FieldPosition.CenterField, P }));
            Assert.AreEqual(("5番", "", "中投", MatchResultPosKind.Pitcher), (moved.Order, moved.How, moved.Positions, moved.PositionKind));
            var relief = Of(Game(5, TournamentKind.Summer, 7, 10, order: 9, positions: new[] { P }, outs: 9, starter: "先発の選手"));
            Assert.AreEqual(("9番", "リリーフ", "投"), (relief.Order, relief.How, relief.Positions));
            var runner = Of(Game(5, TournamentKind.Summer, 7, 10, entry: BoxEntry.PinchRun, positions: new FieldPosition[0], atBats: 0, hits: 0, starter: "先発の選手"));
            Assert.AreEqual(("5番", "代走", ""), (runner.Order, runner.How, runner.Positions));
            Assert.AreEqual("代打", AppearanceView.HowText(AppearanceEntry.PinchHit));
            Assert.AreEqual("守備", AppearanceView.HowText(AppearanceEntry.Defense));
        }

        // ===== 選手分析の試合の行 =====

        private static PlayerGameLogRow Log(MatchRecord r, BattingCounts batting, PitchingGameLine pitching = null) => new PlayerGameLogRow
        {
            Year = r.Year, Month = r.Month, Day = r.Day, Kind = r.Kind, RoundName = r.RoundName, OpponentName = r.OpponentName,
            OwnRuns = r.OwnRuns, OpponentRuns = r.OpponentRuns, Batting = batting, Pitching = pitching,
        };

        [Test]
        public void AnalyticsRows_AgreeWithTheWalk_AndAddGamesWithoutAPlateAppearance()
        {
            var batted = Game(5, TournamentKind.Summer, 7, 10, order: 3);
            var ran = Game(5, TournamentKind.Summer, 7, 14, order: 8, entry: BoxEntry.PinchRun, positions: new FieldPosition[0], atBats: 0, hits: 0, starter: "先発の選手");
            var fielded = Game(5, TournamentKind.Autumn, 9, 10, order: 2, entry: BoxEntry.DefensiveSub, positions: new[] { FieldPosition.LeftField }, atBats: 0, hits: 0, starter: "先発の選手");
            var pitched = Game(5, TournamentKind.Autumn, 9, 17, order: 9, positions: new[] { P }, atBats: 0, hits: 0, outs: 9, starter: "先発の選手");
            var records = new List<MatchRecord> { batted, ran, fielded, pitched };
            var official = OfficialCareer.GamesOf(records, Name, 1, 5);
            var practice = new PlayerGameLogRow { Year = 5, Month = 8, Day = 1, Kind = null, RoundName = "練習試合", Batting = new BattingCounts { AtBats = 3 } };
            // 1球の記録は新しい順。代走・守備だけの試合は載らない
            var log = new[] { Log(pitched, null, new PitchingGameLine { Outs = 9 }), practice, Log(batted, new BattingCounts { AtBats = 4, Hits = 1 }) };

            var (batting, pitching) = PlayerAnalyticsState.GameRows(log, official, 20);

            CollectionAssert.AreEqual(new[] { "9/17", "9/10", "8/1", "7/14", "7/10" }, batting.Select(b => b.Date).ToArray(), "日付の新しい順に差し込む");
            CollectionAssert.AreEqual(new[] { "9番", "2番", null, "8番", "3番" }, batting.Select(b => b.Appearance?.Order).ToArray(), "練習試合は空");
            CollectionAssert.AreEqual(new[] { "リリーフ", "守備", null, "代走", "" }, batting.Select(b => b.Appearance?.How).ToArray());
            Assert.AreEqual(0, batting[1].Row.Batting.AtBats);
            Assert.AreEqual(1, pitching.Count);
            Assert.AreEqual("投", pitching[0].Appearance.Positions);

            // 選手一覧の［成績］と同じ試合・同じ中身
            var walk = Cups(records, 1, 5).SelectMany(c => c.Games).ToList();
            CollectionAssert.AreEqual(walk.Select(g => (g.Date, g.Appearance.Order, g.Appearance.How, g.Appearance.Positions)).ToList(),
                batting.Where(b => b.Appearance != null).Select(b => (b.Date, b.Appearance.Order, b.Appearance.How, b.Appearance.Positions)).ToList());
        }

        [Test]
        public void AnalyticsRows_LimitCountsTheAddedGames()
        {
            var records = Enumerable.Range(1, 5).Select(d => Game(5, TournamentKind.Summer, 7, d, entry: BoxEntry.PinchRun,
                positions: new FieldPosition[0], atBats: 0, hits: 0, starter: "先発の選手")).ToList();
            var (batting, _) = PlayerAnalyticsState.GameRows(new PlayerGameLogRow[0], OfficialCareer.GamesOf(records, Name, 1, 5), 3);
            CollectionAssert.AreEqual(new[] { "7/5", "7/4", "7/3" }, batting.Select(b => b.Date).ToArray());
        }

        // ===== 通算 =====

        [Test]
        public void Totals_FourPerSide_OrEightWhenOnlyOneSide_WithTeamRankForOfficialGames()
        {
            var p = RosterService.Active[0];
            var line = new BattingLine(1, FieldPosition.CenterField, p.Name, 4, 4, 2, 0, 0, 1, 2, 0, 0, SourceId: p.Id);
            GameSession.Current.Stats.FoldGame(new GameResult
            {
                AwayName = "相手", HomeName = "自校", AwayRuns = 0, HomeRuns = 1, InningsPlayed = 9, TotalPitches = 100, PitcherChanges = 0,
                HomeBatting = new[] { line },
            }, managerIsAway: false);

            var state = new PlayerDetailState();
            var official = state.BuildTotals(0, withPractice: false);
            CollectionAssert.AreEqual(new[] { "打率", "本塁打", "打点", "OPS", "出塁率", "安打", "四球", "盗塁" }, official.Batting.Select(t => t.Label).ToArray());
            Assert.IsEmpty(official.Pitching);
            Assert.AreEqual(1, official.Batting.Single(t => t.Label == "本塁打").TeamRank);
            Assert.AreEqual(0, state.BuildTotals(0, withPractice: true).Batting.Single(t => t.Label == "本塁打").TeamRank, "練習試合も含む通算には順位を付けない");
            Assert.IsTrue(state.BuildTotals(1, withPractice: false).IsEmpty, "出ていない選手は空");
        }
    }
}
