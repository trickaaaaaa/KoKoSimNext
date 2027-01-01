using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Components;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Records;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>作り直した記録の画面（設計書06 §3.8・2026-12-30 オーナー決定「A+C」）の中身と配置。</summary>
    public class RecordsBoardTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/RecordsScreen.uss", "Assets/Editor/Tests/RecordsBoardTests.uss",
        };

        private readonly List<string> _pressed = new List<string>();
        private EditorWindow _window;

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(20261230UL);
            NationService.Reset();
        }

        [TearDown]
        public void Cleanup()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
            SaveGameIO.ResetForNewGame();
        }

        private static RecordsView View() => new RecordsState().BuildView();
        private static string Own => NationService.ManagerSchoolDisplayName;

        private static string RowText(RecordsView v, string row)
            => string.Join("|", v.Rows.Single(r => r.Name == row).Cells.Select(c =>
                (c.Stage + " " + c.Label + (c.Cup > 0 ? " カップ" + c.Cup : "") + (c.Flag ? " 旗" : "") + (c.Depth > 0 ? " " + c.Depth : "")).Trim()));

        // ── 歩みの表 ──

        /// <summary>9年目の5月。2030年までは前の学校。表は「秋〜夏」のチームの年の列に入る（秋の大会だけ翌年の列）。</summary>
        [Test]
        public void Grid_ShowsHowFarWeWent_InTheYearItWasPlayed()
        {
            RecordsSeeds.Career(9);
            var v = View();
            CollectionAssert.AreEqual(Enumerable.Range(2026, 10), v.Years, "始めたうちは10年ぶんを並べる");
            Assert.AreEqual((2034, false, false), (v.LastYear, v.CanGoOlder, v.CanGoNewer));
            CollectionAssert.AreEqual(new[] { "秋", "センバツ", "春", "夏", "甲子園" }, v.Rows.Select(r => r.Name));
            Assert.AreEqual("||||||ベスト8 旗 6|||", RowText(v, "センバツ"));
            Assert.AreEqual("地区予選 1|3回戦 3|地区予選 1|準優勝 カップ2 7|地区予選 1|3回戦 3|地区予選 1|準優勝 カップ2 7|2回戦 2|", RowText(v, "春"));
            Assert.AreEqual("2回戦 2|3回戦 3|ベスト8 5|優勝 カップ1 8|準優勝 カップ2 7|1回戦 1|2回戦 2|優勝 カップ1 8||", RowText(v, "夏"));
            Assert.AreEqual("|||2回戦 旗 6||||優勝 カップ1 8||", RowText(v, "甲子園"));
            Assert.AreEqual("|地区予選 1|地区予選 1|地区大会 ベスト8 6|地区予選 1|地区予選 1|神宮大会 ベスト4 カップ3 6|地区予選 1|地区予選 1|", RowText(v, "秋"), "秋の大会は1つ後ろの列（最初の年の秋は空）");
        }

        [Test]
        public void Cells_KeepTheDetailInTheHover()
        {
            RecordsSeeds.Career(9);
            var v = View();
            string Tip(string row, int year) => v.Rows.Single(r => r.Name == row).Cells[year - 2026].Tip;
            var pref = PrefectureNames.ShortOf(NationService.PrefectureId);
            StringAssert.IsMatch("^夏 " + pref + " 3回戦敗退\n（優勝 .+高校）$", Tip("夏", 2027));
            Assert.AreEqual("夏 " + pref + " 優勝", Tip("夏", 2029), "自分が優勝した年は、優勝校を繰り返さない");
            Assert.AreEqual("春季地区予選 1勝 2敗", Tip("春", 2026));
            var autumn = Tip("秋", 2032).Split('\n');
            Assert.AreEqual(5, autumn.Length, "県大会・地区大会・神宮大会と、負けた2つの大会の優勝校");
            StringAssert.StartsWith("秋 " + pref + " 準優勝", autumn[0]);
            StringAssert.StartsWith("（優勝 ", autumn[1]);
            Assert.AreEqual("地区大会 優勝", autumn[2]);
            Assert.AreEqual("明治神宮大会 準決勝敗退", autumn[3]);
            Assert.AreEqual("", Tip("甲子園", 2026));
        }

        /// <summary>まだ終わっていない県大会の年に「地区予選」と出さない（予選は勝ち抜いている）。</summary>
        [Test]
        public void Grid_LeavesAnUnfinishedTournamentBlank()
        {
            var book = GameSession.Current.MatchHistory;
            void Add(TournamentKind kind) => book.Add(new MatchRecord { Year = 1, Kind = kind, Month = 9, Day = 12, RoundName = "1回戦", OwnRuns = 3, OpponentRuns = 1 });
            Add(TournamentKind.AutumnDistrict);
            StringAssert.StartsWith("|地区予選 1|", RowText(View(), "秋"));
            Add(TournamentKind.Autumn);
            StringAssert.StartsWith("||", RowText(View(), "秋"));
        }

        [Test]
        public void Schools_CoverTheYearsWeWereThere_AndAddUpToTheCareer()
        {
            RecordsSeeds.Career(9);
            var v = View();
            var closed = GameSession.Current.PostingHistory.Closed.Single();
            CollectionAssert.AreEqual(new[] { (closed.SchoolName, 5), (Own, 4) }, v.Schools.Select(s => (s.Name, s.Columns)),
                "これからの年（2035年）には帯を伸ばさない");
            Assert.AreEqual(RecordsState.OwnSchool, v.Schools[1].SchoolId);
            Assert.AreEqual(closed.SchoolName, NationService.SchoolById(v.Schools[0].SchoolId).Name, "前の学校の色で塗れる");
            var old = v.Schools[0].Tip.Split('\n');
            var now = v.Schools[1].Tip.Split('\n');
            CollectionAssert.AreEqual(new[] { closed.SchoolName, "2026年〜2030年", closed.Wins + "勝 " + closed.Losses + "敗", "甲子園 夏1回・春0回" }, old);
            CollectionAssert.AreEqual(new[] { Own, "2031年から 4年目", (v.Wins - closed.Wins) + "勝 " + (v.Losses - closed.Losses) + "敗", "甲子園 夏1回・春1回" }, now);
        }

        [Test]
        public void Grid_ShowsSeventeenYears_AndMovesToTheYearWePick()
        {
            RecordsSeeds.Career(23);
            var state = new RecordsState();
            (int, int, bool, bool) Shown()
            {
                var v = state.BuildView();
                Assert.AreEqual(RecordsState.Columns, v.Years.Count);
                Assert.AreEqual(v.Years.Count, v.Schools.Sum(s => s.Columns));
                Assert.IsTrue(v.Rows.All(r => r.Cells.Count == v.Years.Count));
                return (v.Years[0], v.Years[v.Years.Count - 1], v.CanGoOlder, v.CanGoNewer);
            }
            Assert.AreEqual((2032, 2048, true, false), Shown());
            state.Turn(-1);
            Assert.AreEqual((2026, 2042, false, true), Shown(), "端で止まる");
            state.SelectYear(2030);
            Assert.AreEqual((2026, 2042, false, true), Shown(), "見えている年を選んでも表は動かない");
            state.SelectYear(2046);
            Assert.AreEqual((2030, 2046, true, true), Shown());
            Assert.AreEqual(2046, state.BuildView().Year);
            state.SelectYear(2027);
            Assert.AreEqual((2027, 2043, true, true), Shown());
            state.SelectYear(2049);
            state.SelectYear(2025);
            Assert.AreEqual(2027, state.BuildView().Year, "これからの年と、始める前の年は選べない");
            state.Turn(1);
            Assert.AreEqual((2032, 2048, true, false), Shown());
            state.Reset();
            Assert.AreEqual(2048, state.BuildView().Year);
        }

        // ── カードと帯 ──

        [Test]
        public void Cards_AreTheBestOfTheWholeCareer_AndPointToTheirYear()
        {
            RecordsSeeds.Career(9);
            var v = View();
            RecordsCard Card(string id) => v.Cards.Single(c => c.Id == id);
            Assert.AreEqual(8, v.Cards.Count);
            var best = Card("best");
            Assert.AreEqual(("優勝", "cup-1", Own, "2033年 甲子園", 2033), (best.Value, best.Icon, best.Who, best.When, best.Year));

            var records = GameSession.Current.MatchHistory.Records;
            int Cal(MatchRecord r) => SeasonClock.TeamYear(r.Kind, r.Year);
            var most = records.Where(r => r.Won).OrderBy(r => r.OwnRuns).ThenByDescending(r => r.OpponentRuns).Last();
            Assert.AreEqual((most.OwnRuns + "-" + most.OpponentRuns, Cal(most)), (Card("runs").Value, Card("runs").Year));
            Assert.AreEqual(most.OpponentName, Card("runs").Who, "打った相手の学校");
            var year = records.Where(r => r.Won).GroupBy(Cal).OrderBy(g => g.Count()).ThenBy(g => g.Key).Last();
            Assert.AreEqual((year.Count().ToString(), "勝", year.Key), (Card("wins").Value, Card("wins").Unit, Card("wins").Year));
            Assert.AreEqual("連勝", Card("streak").Unit);
            Assert.That(int.Parse(Card("streak").Value), Is.InRange(12, records.Count(r => r.Won)), "県と甲子園を続けて優勝した年がある");
            Assert.IsTrue(new[] { "average", "homers", "strikeouts", "era" }.All(id => Card(id).Empty && Card(id).Year == 0), "試合をさせていないので個人記録は無い");
        }

        [Test]
        public void NewGame_HasNothingToBoastYet()
        {
            var v = View();
            Assert.AreEqual((1, 0, 0, RecordsState.None), (v.CareerYears, v.Wins, v.Losses, v.WinRate));
            Assert.IsTrue(v.Cards.All(c => c.Empty && c.Unit == "" && c.Year == 0));
            Assert.IsTrue(v.Rows.All(r => r.Cells.All(c => c.Depth == 0 && c.Tip == "")));
            Assert.AreEqual((2026, Own, "", 0, 0), (v.Year, v.YearSchool, v.YearResult, v.Matches.Count, v.Categories.Count));
            Assert.AreEqual(("2026年のチーム", ""), (v.YearTitle, v.YearSpan), "最初の年は春に赴任するので、存在しない前年の秋を書かない");
            Assert.AreEqual((Own, 1), (v.Schools.Single().Name, v.Schools.Single().Columns));
            Assert.AreEqual("教員監督\n" + Own + " 1年目", v.StatusTip);
        }

        [Test]
        public void Band_CountsTheWholeCareer()
        {
            RecordsSeeds.Career(9);
            var v = View();
            var records = GameSession.Current.MatchHistory.Records;
            Assert.AreEqual((9, records.Count(r => r.Won), records.Count(r => r.Lost), 2, 1), (v.CareerYears, v.Wins, v.Losses, v.Summer, v.Spring));
            Assert.AreEqual(RecordRoom.Rate3((double)v.Wins / (v.Wins + v.Losses)), v.WinRate);
            CollectionAssert.AreEqual(new[] { "打撃指導", "投手指導", "守備指導", "采配", "育成眼", "名声" }, v.Skills.Select(s => s.Name));
            var national = records.Where(r => r.Kind is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien).ToList();
            var tip = v.KoshienTip.Split('\n');
            Assert.AreEqual(national.Count(r => r.Won) + "勝 " + national.Count(r => r.Lost) + "敗", tip[0]);
            StringAssert.StartsWith("夏 2033年 4年ぶり", tip[1]);
            StringAssert.StartsWith("春 2032年 初出場", tip[2]);
            Assert.AreEqual("", RecordsState.KoshienTip(new SchoolRecord()));
        }

        // ── その年の試合 ──

        [Test]
        public void Year_ListsEveryMatchOfTheTeamYear_InOrder()
        {
            RecordsSeeds.Career(9);
            var state = new RecordsState();
            state.SelectYear(2032);
            var v = state.BuildView();
            Assert.AreEqual("9/18", v.Matches[0].Date, "前の年の秋の大会から始まる");
            CollectionAssert.AreEqual(new[] { 9, 10, 11, 3, 4, 7 }, v.Matches.Select(m => m.Record.Month).Distinct());
            Assert.AreEqual(("2032年のチーム", "2031年秋〜2032年夏"), (v.YearTitle, v.YearSpan));
            Assert.AreEqual(v.Matches.Count(m => m.Record.Won) + "勝 " + v.Matches.Count(m => m.Record.Lost) + "敗", v.YearResult);
            Assert.AreEqual(GameSession.Current.MatchHistory.Count, Enumerable.Range(2026, 9).Sum(y =>
            {
                state.SelectYear(y);
                return state.BuildView().Matches.Count;
            }), "どの試合も、ちょうど1つの年に入る");
        }

        /// <summary>センバツまで率いて3月末に転任した年は、2校の名前が並ぶ。</summary>
        [Test]
        public void Year_NamesBothSchools_WhenWeMovedAfterTheSenbatsu()
        {
            GameSession.Current.MatchHistory.Add(new MatchRecord
            { Year = RecordsSeeds.TransferEvery, Kind = TournamentKind.SenbatsuKoshien, Month = 3, Day = 20, RoundName = "1回戦", OwnRuns = 1, OpponentRuns = 1 });
            RecordsSeeds.Career(7);
            var state = new RecordsState();
            state.SelectYear(2031);
            var v = state.BuildView();
            Assert.AreEqual(GameSession.Current.PostingHistory.Closed.Single().SchoolName + "・" + Own, v.YearSchool);
            StringAssert.EndsWith(" 1分", v.YearResult);
        }

        private static void Played(int yearIndex, TournamentKind kind, int month, bool won = true)
            => GameSession.Current.MatchHistory.Add(new MatchRecord
            {
                Year = yearIndex, Kind = kind, Month = month, Day = 10, RoundName = "1回戦",
                OwnRuns = won ? 3 : 1, OpponentRuns = won ? 1 : 3,
            });

        /// <summary>2028年の秋（年度3）は2029年の列へ、2028年の夏までは2028年の列へ。</summary>
        [Test]
        public void Year_StartsInTheAutumn_AndEndsAtTheSummer()
        {
            GameClock.Restore(new SaveState { Week = 5, YearIndex = 5 });
            Played(3, TournamentKind.Summer, 7);
            Played(3, TournamentKind.AutumnDistrict, 9);
            Played(3, TournamentKind.AutumnDistrict, 10, false);
            Played(3, TournamentKind.SenbatsuKoshien, 3);
            Played(4, TournamentKind.Spring, 4);
            Played(4, TournamentKind.Summer, 7);
            var state = new RecordsState();
            state.SelectYear(2028);
            var y2028 = state.BuildView();
            Assert.AreEqual(1, y2028.Matches.Count, "2028年の夏まで＝年度3の夏（前の年の秋と春は無い）");
            Assert.AreEqual(("2028年のチーム", "2027年秋〜2028年夏"), (y2028.YearTitle, y2028.YearSpan));
            state.SelectYear(2029);
            var y2029 = state.BuildView();
            CollectionAssert.AreEqual(new[] { 9, 10, 3, 4, 7 }, y2029.Matches.Select(m => m.Record.Month), "秋の試合が先頭");
            Assert.AreEqual("4勝 1敗", y2029.YearResult);
            Assert.AreEqual(1, y2029.Rows.Single(r => r.Name == "秋").Cells[3].Depth, "秋の大会は2029年の列");
            Assert.AreEqual(0, y2028.Rows.Single(r => r.Name == "秋").Cells[2].Depth, "2028年の列に2028年の秋は入らない");
        }

        /// <summary>全部の列の勝敗を足すと、通算と一致する。</summary>
        [Test]
        public void Year_ColumnsAddUpToTheCareer()
        {
            RecordsSeeds.Career(9);
            var state = new RecordsState();
            int wins = 0, losses = 0;
            for (var y = 2026; y <= 2034; y++)
            {
                state.SelectYear(y);
                var v = state.BuildView();
                wins += v.Matches.Count(m => m.Record.Won);
                losses += v.Matches.Count(m => m.Record.Lost);
            }
            var records = GameSession.Current.MatchHistory.Records;
            Assert.AreEqual((records.Count(r => r.Won), records.Count(r => r.Lost)), (wins, losses));
        }

        /// <summary>夏が終わると新チームの列が1つ増える。秋の大会の前は空欄。</summary>
        [Test]
        public void Year_NewTeamColumnAppears_RightAfterTheSummer()
        {
            GameClock.Restore(new SaveState { Week = 16, YearIndex = 3 });
            Played(3, TournamentKind.Summer, 7);
            Assert.AreEqual(2028, View().LastYear);
            GameClock.Restore(new SaveState { Week = 18, YearIndex = 3 });
            var state = new RecordsState();
            Assert.AreEqual(2029, state.BuildView().LastYear, "代替わりで列が増える");
            state.SelectYear(2029);
            var v = state.BuildView();
            Assert.AreEqual(0, v.Matches.Count);
            Assert.AreEqual(("2029年のチーム", "2028年秋〜2029年夏"), (v.YearTitle, v.YearSpan));
            Assert.IsTrue(v.Rows.All(r => r.Cells[3].Depth == 0), "秋の大会が始まる前は空欄");
        }

        /// <summary>カードの日付は実際に試合をした年のまま。押すとその試合が入っている列を選ぶ。</summary>
        [Test]
        public void Cards_KeepThePlayedYear_AndPickTheTeamYear()
        {
            GameClock.Restore(new SaveState { Week = 5, YearIndex = 5 });
            Played(3, TournamentKind.Autumn, 9);
            var v = View();
            var streak = v.Cards.Single(c => c.Id == "streak");
            Assert.AreEqual(("2028年", 2029), (streak.When, streak.Year), "年度3の秋＝2028年の秋（列は2029年）");
            var runs = v.Cards.Single(c => c.Id == "runs");
            Assert.AreEqual(2029, runs.Year);
            StringAssert.StartsWith("2028年 ", runs.When);
            Assert.AreEqual(2029, v.Cards.Single(c => c.Id == "wins").Year);
        }

        // ── 個人記録 ──

        [Test]
        public void People_ShowTheTopThree_AndTheAlumni()
        {
            PracticeMatchSeeds.Play(2);
            var state = new RecordsState();
            var v = state.BuildView();
            Assert.AreEqual(RecordRoom.BattingCategories.Count + RecordRoom.PitchingCategories.Count, v.Categories.Count);
            var average = v.Categories.Single(c => c.Label == RecordRoom.LabelOf(RecordCategory.Average));
            Assert.AreEqual(3, average.Top.Count);
            Assert.AreEqual((average.Top[0].Value, average.Top[0].Name), (v.Cards.Single(c => c.Id == "average").Value, v.Cards.Single(c => c.Id == "average").Who),
                "カードと1位は同じ人");
            Assert.IsTrue(v.Categories.SelectMany(c => c.Top).All(t => t.Name != RecordsState.None && t.Year == ""));

            // 誰も載らない部門（練習試合2試合では本塁打が出ていない）は「―」。空白のままにしない
            foreach (var c in v.Categories.Take(2)) c.Top = c.Top.Take(0).ToList();
            var values = BuildScreen(v, 1600, 900).Q("rc-people").Query(className: "rc-person").ToList().Select(r => r.Q<Label>(className: "rc-holder__value").text).ToList();
            Assert.AreEqual(RecordsState.None, values[0]);
            Assert.IsTrue(values.All(x => x != ""));

            state.SelectPage(1);
            Assert.AreEqual(0, state.BuildView().Categories.Count, "練習試合だけではシーズン記録は無い");
            RecordsSeeds.Alumni(5);
            state.SelectPage(RecordsState.AlumniPage);
            v = state.BuildView();
            CollectionAssert.AreEqual(new[] { "2028年", "2027年", "2027年", "2026年", "2026年" }, v.Alumni.Select(a => a.Year));
            Assert.AreEqual(("森　悠", "2位指名", "背番号 2"), (v.Alumni[4].Name, v.Alumni[4].Round, v.Alumni[4].Number));
            Assert.AreEqual("", v.Alumni[3].Number, "背番号の無かった選手");
        }

        // ── 見え方 ──

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void EverythingFits(int width, int height)
        {
            AssertFits(View(), width, height);
            AssertFits(Extreme(View()), width, height);
            PracticeMatchSeeds.Play(1);
            RecordsSeeds.Career(9);
            AssertFits(View(), width, height);
            var state = new RecordsState();
            state.SelectPage(RecordsState.AlumniPage);
            RecordsSeeds.Alumni(8);
            AssertFits(state.BuildView(), width, height);
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void EverythingFits_AfterALongCareer(int width, int height)
        {
            RecordsSeeds.Career(23);
            var state = new RecordsState();
            AssertFits(state.BuildView(), width, height);
            state.Turn(-1);
            AssertFits(state.BuildView(), width, height);
        }

        /// <summary>あり得るいちばん長い名前と数字。</summary>
        private static RecordsView Extreme(RecordsView v)
        {
            const string school = "いちき串木野中央高校";
            (v.CareerYears, v.Wins, v.Losses, v.WinRate, v.Summer, v.Spring) = (40, 1234, 567, "1.000", 28, 19);
            foreach (var c in v.Cards) (c.Value, c.Unit, c.Who, c.When) = ("ベスト8", "", school, "2045年 春季地区大会");
            (v.Cards[1].Value, v.Cards[2].Value, v.Cards[2].Unit, v.Cards[4].Value, v.Cards[6].Value, v.Cards[6].Unit) = ("32-10", "108", "連勝", "1.000", "1234", "個");
            v.Years = Enumerable.Range(2026, 17).ToList();
            v.LastYear = 2042;
            v.Schools = new[] { 1, 2, 5, 9 }.Select(n => new RecordsSchool { Name = school, Columns = n }).ToList();
            var cells = new[]
            {
                new RecordsCell { Stage = "地区大会", Label = "ベスト8", Depth = 6 }, new RecordsCell { Stage = "神宮大会", Label = "準優勝", Depth = 7, Cup = 2 },
                new RecordsCell { Stage = "神宮大会", Label = "ベスト4", Depth = 6, Cup = 3 }, new RecordsCell { Label = "ベスト4", Depth = 6, Cup = 3 },
                new RecordsCell { Label = "ベスト8", Depth = 6, Flag = true }, new RecordsCell { Label = "地区予選", Depth = 1 },
                new RecordsCell { Label = "3回戦", Depth = 6, Flag = true }, new RecordsCell { Label = "準優勝", Depth = 7, Cup = 2 },
            };
            foreach (var r in v.Rows) r.Cells = Enumerable.Range(0, 17).Select(i => cells[i % cells.Length]).ToList();
            (v.YearTitle, v.YearSpan, v.YearSchool, v.YearResult) = ("2045年のチーム", "2044年秋〜2045年夏", school + "・" + school, "38勝 12敗 1分");
            var rounds = new[] { "1回戦", "準々決勝", "3位決定戦", "リーグ第3戦", "出場校決定戦" };
            v.Matches = System.Enum.GetValues(typeof(TournamentKind)).Cast<TournamentKind>().SelectMany(k => rounds.Select(n => new RecordsMatch
            {
                Date = "12/31", Cup = TournamentKindNames.Of(k) + " " + n, Opponent = school, Score = "32-10", Record = new MatchRecord { OwnRuns = 32, OpponentRuns = 10 },
            })).ToList();
            v.Categories = RecordRoom.BattingCategories.Concat(RecordRoom.PitchingCategories).Select(c => new RecordsCategory
            {
                Label = RecordRoom.LabelOf(c),
                Top = new[] { "138 1/3", "1.872", "128 2/3" }.Select(value => (value, "長谷川　龍之介", "2041")).ToList(),
            }).ToList();
            return v;
        }

        /// <summary>絵のファイルが見つからないと、警告の印が出るだけでほかのテストは通ってしまう。</summary>
        [Test]
        public void EveryPicture_IsFound_AndTheEmptyCardsAreOnlyShadows()
        {
            RecordsSeeds.Career(9);
            var main = BuildScreen(View(), 1600, 900);
            var seen = new HashSet<string>();
            foreach (var icon in main.Query(className: "rc-ic").ToList())
            {
                var name = icon.GetClasses().Single(c => c.StartsWith("rc-ic--") && !c.StartsWith("rc-ic--at-") && c != "rc-ic--none").Substring("rc-ic--".Length);
                var image = icon.resolvedStyle.backgroundImage;
                var picture = image.sprite != null ? image.sprite.texture : image.texture;
                Assert.IsNotNull(picture, name);
                Assert.AreEqual(name, System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(picture)));
                seen.Add(name);
            }
            CollectionAssert.AreEquivalent(new[] { "coach_batting", "coach_pitching", "gear_batting", "gear_pitching", "ball-on", "koshien", "cup-1", "cup-2", "cup-3" }, seen);
            bool Shadow(string card) => main.Q("rc-card-" + card).Q(className: "rc-ic").resolvedStyle.unityBackgroundImageTintColor.a < 0.9f;
            Assert.IsFalse(Shadow("best"));
            Assert.IsTrue(Shadow("era"));
        }

        /// <summary>勝ち進むほど濃い色になり、字は地に埋もれない。</summary>
        [Test]
        public void DeeperRounds_AreDarker_AndTheTextStaysReadable()
        {
            var v = View();
            v.Rows.Single(r => r.Name == "センバツ").Cells = Enumerable.Range(0, 10).Select(i => new RecordsCell { Label = i == 0 ? "" : "優勝", Depth = System.Math.Min(i, 8) }).ToList();
            var main = BuildScreen(v, 1600, 900);
            float Luminance(Color c)
            {
                float Lin(float x) => x <= 0.03928f ? x / 12.92f : Mathf.Pow((x + 0.055f) / 1.055f, 2.4f);
                return 0.2126f * Lin(c.r) + 0.7152f * Lin(c.g) + 0.0722f * Lin(c.b);
            }
            var last = 2f;
            for (var depth = 0; depth <= 8; depth++)
            {
                var body = main.Q("rc-cell-センバツ-" + (2026 + depth)).Q(className: "rc-cell__body");
                var ground = Luminance(body.resolvedStyle.backgroundColor);
                Assert.That(ground, Is.LessThan(last), "深さ " + depth);
                last = ground;
                if (depth == 0) continue;
                var ink = Luminance(body.Q<Label>().resolvedStyle.color);
                var contrast = (Mathf.Max(ink, ground) + 0.05f) / (Mathf.Min(ink, ground) + 0.05f);
                Assert.That(contrast, Is.GreaterThan(4f), "深さ " + depth + " の字の読みやすさ");
            }
        }

        [Test]
        public void Pressing_PicksTheYear_TurnsThePages_AndOpensTheMatch()
        {
            RecordsSeeds.Career(23);
            var v = View();
            var detail = v.Matches[0];
            var side = (MatchRecordSide)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(MatchRecordSide));   // 中身は見ない
            detail.Record = new MatchRecord { OwnRuns = 1, Away = side, Home = side };
            var main = BuildScreen(v, 1600, 900);
            Click(main.Q("rc-year-2040"));
            Click(main.Q("rc-cell-夏-2041"));
            Click(main.Q("rc-card-best"));
            Click(main.Q("rc-card-era"));
            var rows = main.Query(className: "rc-match").ToList();
            Click(rows[0]);
            Click(rows[1]);
            foreach (var b in new[] { "rc-older", "rc-newer", "rc-page-1" })
                using (var e = NavigationSubmitEvent.GetPooled())
                {
                    e.target = main.Q<Button>(b);
                    main.Q<Button>(b).SendEvent(e);
                }
            CollectionAssert.AreEqual(new[] { "year 2040", "year 2041", "year " + v.Cards[0].Year, "match", "turn -1", "page 1" }, _pressed,
                "まだ無い記録のカード・内訳の無い試合・これより先が無いボタンは、押しても何も起きない");

            _pressed.Clear();
            var young = View();
            (young.Years, young.LastYear, young.CanGoOlder) = (young.Years.Take(10).ToList(), young.Years[4], false);
            foreach (var r in young.Rows) r.Cells = r.Cells.Take(10).ToList();
            main = BuildScreen(young, 1600, 900);
            Click(main.Q("rc-year-" + young.Years[6]));
            CollectionAssert.IsEmpty(_pressed, "これからの年は選べない");
            Assert.AreEqual(Visibility.Hidden, main.Q("rc-older").resolvedStyle.visibility, "1画面に収まるうちは出さない");
        }

        private static void Click(VisualElement e)
        {
            using (var click = ClickEvent.GetPooled())
            {
                click.target = e;
                e.SendEvent(click);
            }
        }

        /// <summary>画面の本体を、ゲームと同じ見た目の指定で組む。</summary>
        private VisualElement BuildScreen(RecordsView v, int width, int height)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            if (_window != null) _window.Close();
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();

            // 器は画面と同じ UXML から取る。上の124は共通トップバー
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height - 124 } };
            foreach (var c in new[] { "ui-root", "sbk", "rc-root" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var main = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/RecordsScreen.uxml").CloneTree().Q("rc-main");
            root.Add(main);
            _window.rootVisualElement.Add(root);
            RecordsBoard.Fill(main, v, new RecordsActions
            {
                SelectYear = y => _pressed.Add("year " + y), Turn = d => _pressed.Add("turn " + d),
                SelectPage = p => _pressed.Add("page " + p), OpenMatch = _ => _pressed.Add("match"),
            });
            for (var i = 0; i < 4; i++) Layout();
            Assert.That(main.Q("rc-year").worldBound.height, Is.GreaterThan(200f), "前提: 下の欄に、5行が入る高さがある");
            return main;
        }

        /// <summary>文字が自分の欄に収まり、どの部品も親の外へ出ず、14px より小さい字が無いことを確かめる。</summary>
        private void AssertFits(RecordsView v, int width, int height)
        {
            var main = BuildScreen(v, width, height);
            var bad = new List<string>();
            foreach (var l in main.Query<TextElement>().ToList())
            {
                if (l.text == "" || l.resolvedStyle.visibility == Visibility.Hidden) continue;
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(0f), "前提: 文字の幅が測れている " + l.text);
                var narrowBand = l.ClassListContains("rc-school__name--narrow");   // 1年だけ率いた学校の帯。入らない名前は「…」（全部の名前は乗せると出る）
                var room = l.parent.ClassListContains("rc-fit")
                    ? l.parent.contentRect.width - l.parent.Children().Where(c => c != l)
                        .Sum(c => c.resolvedStyle.width + c.resolvedStyle.marginLeft + c.resolvedStyle.marginRight)
                    : l.contentRect.width;
                if (need > room + 1f && !narrowBand) bad.Add("「" + l.text + "」 必要 " + need.ToString("F0") + " > 欄 " + room.ToString("F0") + " " + l.GetClasses().First());
                if (l.resolvedStyle.fontSize < 13.9f) bad.Add("「" + l.text + "」 の字が " + l.resolvedStyle.fontSize + "px");
            }
            foreach (var e in main.Query<VisualElement>().ToList())
            {
                if (e == main || e.GetClasses().Any(c => c.StartsWith("unity-scroll") || c.StartsWith("unity-base-slider"))) continue;
                var p = e.parent.worldBound;
                var r = e.worldBound;
                var scrolls = e.GetFirstAncestorOfType<ScrollView>() != null;   // 一覧は縦に送れる
                if (r.xMax > p.xMax + 1f || r.xMin < p.xMin - 1f || (!scrolls && (r.yMax > p.yMax + 1f || r.yMin < p.yMin - 1f)))
                    bad.Add(string.Join(".", e.GetClasses()) + " が親からはみ出す " + r + " / " + p);
            }
            Assert.IsEmpty(bad, string.Join("\n", bad.Distinct().Take(14)));
        }

        /// <summary>予約された処理と配置計算を1回ぶん進める（窓の描画を待たない）。</summary>
        private void Layout()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var type = panel.GetType();
            var scheduler = type.GetProperty("scheduler", any)?.GetValue(panel);
            scheduler?.GetType().GetMethod("UpdateScheduledEvents", any)?.Invoke(scheduler, null);
            type.GetMethod("ValidateLayout", any).Invoke(panel, null);
        }
    }
}
