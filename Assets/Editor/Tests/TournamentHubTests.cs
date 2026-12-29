using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>作り直した大会・全国の画面（設計書06 §3.5・2026-12-30 オーナー決定「大会の一年」）の中身と配置。</summary>
    public class TournamentHubTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/TournamentPreview.uss", "Assets/Editor/Tests/TournamentHubTests.uss",
        };
        private const string LongSchool = "いちき串木野中央高校";

        private readonly List<string> _pressed = new List<string>();
        private EditorWindow _window;

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(20261230UL);
            NationService.Reset();
            NationService.SetSchoolIdentity("桜丘", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
            SaveGameIO.ResetForNewGame();
        }

        // ── 仕込み ──

        private const int Own = NationService.ManagerSchoolId;
        private static GameSession Session => GameSession.Current;
        private static List<School> Rivals => NationService.PrefectureSchools.Where(s => s.Id != Own).OrderBy(s => s.Id).ToList();
        private static void At(int year, int week) => GameClock.Restore(new SaveState { YearIndex = year, Week = week });
        private static void SetIds(string name, IEnumerable<int> ids) => typeof(GameSession).GetProperty(name).SetValue(Session, ids.ToList());

        private static void Result(TournamentKind kind, int year, string round, bool champion = false)
            => Session.History.Add(new TournamentHistoryEntry(year, kind, round, champion,
                champion ? Own : Rivals[3].Id, champion ? NationService.ManagerSchoolName : Rivals[3].Name, NationService.PrefectureId));

        private static void Match(TournamentKind kind, int year)
            => Session.MatchHistory.Add(new MatchRecord { Year = year, Kind = kind, Month = 9, Day = 12, RoundName = "リーグ第1戦", OwnRuns = 1, OpponentRuns = 5 });

        /// <summary>5年目の5月。春は1回戦で敗れ、去年は夏3回戦・秋は地区予選で敗退。</summary>
        private static void FifthMay()
        {
            var r = Rivals;
            At(5, 5);
            Result(TournamentKind.Summer, 4, "3回戦");
            Match(TournamentKind.AutumnDistrict, 4);
            Result(TournamentKind.Spring, 5, "1回戦");
            SetIds(nameof(GameSession.LastSummerPlacementIds), r.Take(40).Select(s => s.Id));
            SetIds(nameof(GameSession.LastAutumnPlacementIds), r.Take(40).Select(s => s.Id).Reverse());
            Session.SetSpectatedSpringPlacement(r.Skip(3).Take(20).Select(s => s.Id).Concat(new[] { Own }).ToList());
        }

        private static YearView Year() => new TournamentHubState().BuildYear();
        private static string Cards(YearView v)
            => string.Join("|", v.Cards.Select(c => (c.State == YearCardState.Next ? "*" : "") + c.Name + " " + c.Text + (c.Cup > 0 ? " カップ" + c.Cup : "") + (c.Sub == "" ? "" : "／" + c.Sub)));

        // ── 大会の無い時期 ──

        [Test]
        public void NewGame_ShowsTheYearAhead_WithNothingBehind()
        {
            At(1, 0);
            var v = Year();
            Assert.AreEqual("*春の大会 上位2校が関東へ／あと2週|春季関東大会 県の上位校|夏の大会 優勝で甲子園へ|甲子園 全国49代表|秋の大会 上位2校が関東へ|秋季関東大会 優勝で神宮大会へ|神宮大会 各地区の優勝校|センバツ 選考で32校", Cards(v));
            Assert.AreEqual(("春の大会", "4月16日", 2, "上位2校が関東へ", "spring"), (v.NextName, v.NextDate, v.WeeksLeft, v.NextGoal, v.NextPicture));
            Assert.AreEqual((0, 0, ""), (v.Past.Count, v.Seasons.Count, v.PastTitle));
            Assert.IsTrue(v.Cards.All(c => !c.HasResult && !c.Selected));
            Assert.AreEqual(TournamentHubState.StrongCount, v.Strong.Count);
        }

        [Test]
        public void Cards_TellHowWeDid_AndWhatComesNext()
        {
            FifthMay();
            var v = Year();
            var winner = SchoolNames.Stem(Rivals[3].Name);
            Assert.AreEqual("春の大会 1回戦／優勝 " + winner + "|春季関東大会 出場なし|*夏の大会 優勝で甲子園へ／あと8週|甲子園 全国49代表|秋の大会 上位2校が関東へ／前回 地区予選|秋季関東大会 優勝で神宮大会へ|神宮大会 各地区の優勝校|センバツ 選考で32校", Cards(v));
            CollectionAssert.AreEqual(new[] { false, true, false, false, false, false, false, false }, v.Cards.Select(c => c.Absent));
            CollectionAssert.AreEqual(new[] { "夏", "秋", "春" }, v.Seasons);
        }

        /// <summary>冬は、今年の秋から来年の甲子園まで。前の成績は「前回」と言う（今年の夏を去年と呼ばない）。</summary>
        [Test]
        public void Winter_RollsOverToNextYear()
        {
            At(5, 30);
            Result(TournamentKind.Summer, 5, "決勝", champion: true);
            Result(TournamentKind.SummerKoshien, 5, "2回戦");
            Result(TournamentKind.Autumn, 5, "準決勝");
            Session.SetSpectatedAutumnPlacement(Rivals.Take(8).Select(s => s.Id).ToList());
            var v = Year();
            var winner = SchoolNames.Stem(Rivals[3].Name);
            StringAssert.StartsWith("秋の大会 ベスト4 カップ3／優勝 " + winner + "|秋季関東大会 出場なし|神宮大会 出場なし|センバツ 出場なし|*春の大会 上位2校が関東へ／あと22週|", Cards(v));
            StringAssert.EndsWith("|夏の大会 優勝で甲子園へ／前回 優勝|甲子園 全国49代表／前回 2回戦", Cards(v));
            Assert.AreEqual("2030年 秋の大会", v.PastTitle, "次の春の前回が無ければ、いちばん最近の大会");
        }

        [Test]
        public void AfterTheDistrictLoss_WeStillSeeWhoWon()
        {
            At(5, 30);
            Match(TournamentKind.AutumnDistrict, 5);
            Session.SetSpectatedAutumnPlacement(Rivals.Take(8).Select(s => s.Id).ToList());
            var card = Year().Cards[0];
            Assert.AreEqual(("地区予選敗退", "優勝 " + SchoolNames.Stem(Rivals[0].Name), true), (card.Text, card.Sub, card.Absent));
        }

        [Test]
        public void Koshien_NamesTheChampion_EvenWhenWeWereNotThere()
        {
            At(3, 20);
            Result(TournamentKind.Summer, 3, "2回戦");
            var champion = NationService.Nation.Schools.First(s => s.PrefectureId != NationService.PrefectureId);
            NationService.YearLedger.SetChampion(champion.Id);
            var card = Year().Cards.Single(c => c.Kind == TournamentKind.SummerKoshien);
            Assert.AreEqual(("出場なし", "優勝 " + SchoolNames.Stem(champion.Name)), (card.Text, card.Sub));
        }

        [Test]
        public void Past_ShowsTheLastEdition_AndChangesWithTheCard()
        {
            FifthMay();
            var state = new TournamentHubState();
            var v = state.BuildYear();
            Assert.AreEqual("2029年 夏の大会", v.PastTitle, "次の大会の前回から始める");
            CollectionAssert.AreEqual(Rivals.Take(8).Select(s => s.Id), v.Past.Select(p => p.SchoolId));
            CollectionAssert.AreEqual(new[] { "優勝", "準優勝", "ベスト4", "ベスト4", "ベスト8", "ベスト8", "ベスト8", "ベスト8" }, v.Past.Select(p => p.Placing.Label));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 3, 0, 0, 0, 0 }, v.Past.Select(p => p.Placing.Cup));
            state.Select(TournamentKind.Spring);
            v = state.BuildYear();
            Assert.AreEqual("2030年 春の大会", v.PastTitle);
            Assert.AreEqual(Rivals[3].Id, v.Past[0].SchoolId);
            Assert.AreEqual(TournamentKind.Spring, v.Cards.Single(c => c.Selected).Kind);
            state.Select(TournamentKind.SummerKoshien);
            Assert.AreEqual("2029年 夏の大会", state.BuildYear().PastTitle, "結果を持っていない大会は選べない");
        }

        /// <summary>何年も前の順位が残っていても、「前の大会」として出さない。</summary>
        [Test]
        public void OldResults_AreNotShown()
        {
            At(5, 5);
            Session.SetSpectatedSpringPlacement(Rivals.Take(8).Select(s => s.Id).ToList());
            CollectionAssert.AreEqual(new[] { "春" }, Year().Seasons);
            At(6, 5);
            CollectionAssert.AreEqual(new[] { "春" }, Year().Seasons, "1年前までは前回");
            At(7, 5);
            Assert.AreEqual(0, Year().Seasons.Count);
        }

        /// <summary>自校が何番目かは出さない（オーナー決定）＝県でいちばん強くなっても、一覧に自校は混ざらない。</summary>
        [Test]
        public void StrongSchools_NeverIncludeUs_EvenAtTheTop()
        {
            FifthMay();
            foreach (var p in RosterService.Roster)
                foreach (var k in AbilityKinds.All)
                {
                    p.SetCap(k, 99);
                    p.SetLevel(k, 99);
                }
            Assert.Greater(NationService.ManagerSchool().Strength, Rivals.Max(s => s.Strength), "前提: 自校が県でいちばん強い");
            CollectionAssert.DoesNotContain(Year().Strong.Select(s => s.SchoolId), Own);
        }

        /// <summary>学校に付いた強さと、実際に出るチームの総合は順番が食い違う。総合がいちばん高い学校を取りこぼさない。</summary>
        [Test]
        public void StrongSchools_FindTheBestTeam_BelowTheTopNineByRating()
        {
            FifthMay();
            var best = Rivals.OrderByDescending(s => OpponentRank.ProfileOf(s).Overall).First();   // 全校の総合は、この時点で決まる
            var others = Rivals.Where(s => s != best).OrderByDescending(s => s.Strength).ToList();
            best.Strength = (others[11].Strength + others[12].Strength) / 2;   // 強さでは13番目
            Assert.AreEqual(best.Id, Year().Strong[0].SchoolId);
        }

        [Test]
        public void StrongSchools_AreSortedByTheTeamTheyField()
        {
            FifthMay();
            var v = Year();
            var overall = v.Strong.Select(s => OpponentRank.ProfileOf(NationService.SchoolById(s.SchoolId)).Overall).ToList();
            CollectionAssert.AreEqual(overall.OrderByDescending(x => x), overall);
            Assert.IsTrue(v.Strong.All(s => s.Placings.Count == 3));
            var ids = Session.LastSummerPlacementIds.ToList();
            foreach (var s in v.Strong) Assert.AreEqual(KnockoutPlacement.LabelOf(ids.IndexOf(s.SchoolId)), s.Placings[0].Label, s.Name);
        }

        // ── 転任 ──

        [Test]
        public void Transfer_InThePrefecture_HandsThePlacementsToTheRightSchool()
        {
            var r = Rivals;
            var order = new[] { Own, r[0].Id, r[1].Id };
            SetIds(nameof(GameSession.LastSummerPlacementIds), order);
            SetIds(nameof(GameSession.LastAutumnPlacementIds), order);
            Session.SetSpectatedSpringPlacement(order);
            Session.HandOverPrefecturePlacements(oldSchoolId: 9999, targetSchoolId: r[0].Id, samePrefecture: true);
            var moved = new[] { 9999, Own, r[1].Id };
            CollectionAssert.AreEqual(moved, Session.LastSummerPlacementIds);
            CollectionAssert.AreEqual(moved, Session.LastAutumnPlacementIds);
            CollectionAssert.AreEqual(moved, Session.LastSpringPlacementIds);
            CollectionAssert.AreEqual(moved, Session.SpringSeedRanks.OrderBy(kv => kv.Value).Select(kv => kv.Key));
        }

        [Test]
        public void Transfer_ToAnotherPrefecture_ForgetsTheOldPlacements()
        {
            FifthMay();
            Session.HandOverPrefecturePlacements(9999, 8888, samePrefecture: false);
            var v = Year();
            Assert.AreEqual((0, 0), (v.Seasons.Count, v.Past.Count));
        }

        // ── 大会中 ──

        private static List<School> Field(int count)
            => new List<School> { NationService.ManagerSchool() }.Concat(Rivals.OrderByDescending(s => s.Strength).Take(count - 1)).ToList();

        private static TournamentRunner Enter(int count = 16)
        {
            At(2, 13);
            var field = Field(count);
            var runner = new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(42), TournamentEntry.Schedule, "2027年 選手権神奈川大会");
            Session.EnterTournament(TournamentKind.Summer, "2027年 選手権神奈川大会", runner, field);
            return runner;
        }

        private static LiveView Live(TournamentHubState state = null)
            => (state ?? new TournamentHubState()).BuildLive(Session.Display, NationService.DisplayBracket(Session.Display.Runner.BuildBracketView()));

        [Test]
        public void Live_PutsTheNextOpponentAndTheFavoritesBesideTheBracket()
        {
            var runner = Enter();
            var v = Live();
            Assert.AreEqual(("2027年 選手権神奈川大会", 16, "summer", "", "", false), (v.Title, v.FieldCount, v.Picture, v.Status, v.Champion, v.IsLeague));
            Assert.AreEqual(Session.MomentumLevel, v.Momentum);
            Assert.AreEqual((runner.NextOpponent.Id, runner.NextOpponent.Name), (v.Next.SchoolId, v.Next.Name));
            StringAssert.StartsWith(runner.RoundName + "　", v.Next.When);
            Assert.AreEqual(2, v.Next.KeyPlayers.Count);
            var contenders = new TournamentPreviewState().Build().Contenders;
            CollectionAssert.AreEqual(contenders.Select(c => (c.SchoolId, c.MarkClass, "")), v.Favorites.Select(f => (f.SchoolId, f.MarkClass, f.Result)), "大会展望と同じ4校");
        }

        /// <summary>自校が出ていない大会は、次の相手の代わりに最近の試合。決まった結果は優勝候補の横に出る。</summary>
        [Test]
        public void Spectated_ShowsRecentGames_ThenTheChampion()
        {
            At(2, 15);
            var field = Rivals.OrderByDescending(s => s.Strength).Take(16).ToList();
            var runner = TournamentRunner.Spectated(field, new NationCoefficients(), new Xoshiro256Random(5), TournamentEntry.Schedule, "全国大会");
            Session.EnterSpectatedKoshien("全国大会", runner, field);
            var state = new TournamentHubState();
            var v = Live(state);
            Assert.IsNull(v.Next);
            Assert.AreEqual((0, -1, ""), (v.Recent.Count, v.Momentum, v.Status));
            runner.DrainBracketResolution();
            v = Live(state);
            var bracket = runner.BuildBracketView();
            Assert.AreEqual(bracket.ChampionName, v.Champion);
            Assert.AreEqual(1, v.Recent[0].RoundsRemaining, "新しい試合（決勝）が上");
            foreach (var f in v.Favorites)
            {
                var lost = bracket.Matches.FirstOrDefault(m => m.LoserId == f.SchoolId);
                Assert.AreEqual(lost == null ? "優勝" : lost.RoundsRemaining == 1 ? "準優勝" : lost.RoundsRemaining == 2 ? "ベスト4" : lost.RoundsRemaining == 3 ? "ベスト8" : lost.RoundName + "敗退", f.Result, f.Name);
            }
        }

        /// <summary>49代表の大会は、段の幅を詰めれば横に送らず入る。200校の県は詰めずに送って見る。</summary>
        [Test]
        public void Bracket_IsSqueezedOnlyWhenThatMakesItFit()
        {
            TournamentBracketView View(int n) => TournamentRunner.Spectated(NationService.Nation.Schools.Take(n).ToList(), new NationCoefficients(), new Xoshiro256Random(3), TournamentEntry.Schedule, "").BuildBracketView();
            var usual = NewspaperBracketElement.Metrics;
            foreach (var available in new[] { 1148.0, 1066.0 })   // 1600 と 1518 の画面で、表の欄に使える幅
            {
                var fitted = NewspaperBracketElement.MetricsFor(View(49), available);
                Assert.Less(fitted.RoundWidth, usual.RoundWidth);
                Assert.LessOrEqual(NewspaperBracketLayout.Build(View(49), fitted).Width, available);
            }
            Assert.AreSame(usual, NewspaperBracketElement.MetricsFor(View(200), 1116.0));
            Assert.AreSame(usual, NewspaperBracketElement.MetricsFor(View(16), 1116.0));
            Assert.AreSame(usual, NewspaperBracketElement.MetricsFor(View(49), double.NaN), "幅がまだ決まっていない");
        }

        // ── 学校の詳細 ──

        [Test]
        public void SchoolPage_OpensInAndOutOfTheSeason()
        {
            FifthMay();
            var school = Rivals[0];
            Session.Records.RecordKoshienAppearance(school.Id, KoshienKind.Summer, 2028);
            var p = TournamentHubState.BuildSchool(school.Id);
            Assert.AreEqual((school.Name, "通算", "", "", false), (p.Name, p.StatsCaption, p.Blurb, p.Tag, p.IsOwn), "大会の無い時期は、シードも寸評も無い");
            Assert.AreEqual(OpponentRank.Of(school).ToString(), p.Tier);
            Assert.AreEqual(20, p.Members.Count);
            CollectionAssert.AreEqual(Enumerable.Range(1, 20).Select(i => i.ToString()), p.Members.Select(m => m.Number));
            CollectionAssert.AreEqual(new[] { ("夏", "優勝"), ("秋", "ベスト64"), ("春", "") }, p.Placings.Select(x => (x.Season, x.Placing.Label)), "古い順");
            Assert.AreEqual(("夏1回・春0回", TournamentHubState.None, 2), (p.Koshien, p.Meetings, p.KeyPlayers.Count));

            var own = TournamentHubState.BuildSchool(Own);
            Assert.AreEqual((true, NationService.ManagerSchoolDisplayName, 0), (own.IsOwn, own.Name, own.KeyPlayers.Count));
            Assert.IsNull(TournamentHubState.BuildSchool(123456789));

            Enter();
            var opponent = Session.Runner.NextOpponent;
            p = TournamentHubState.BuildSchool(opponent.Id);
            Assert.AreNotEqual("", p.Blurb);
            StringAssert.StartsWith("今大会", p.StatsCaption);
            Assert.IsNull(TournamentHubState.BuildSchool(NationService.Nation.Schools.First(s => s.PrefectureId != NationService.PrefectureId).Id), "出場していない学校は開かない");
        }

        // ── 見え方 ──

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void Year_Fits(int width, int height)
        {
            At(1, 0);
            AssertFits(YearScreen(Year(), width, height));
            FifthMay();
            AssertFits(YearScreen(Year(), width, height));
            AssertFits(YearScreen(Extreme(Year()), width, height));
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void Live_Fits(int width, int height)
        {
            Enter();
            AssertFits(LiveScreen(Live(), width, height));
            var v = Live();
            v.Title = "2045年 秋季神奈川県地区予選（横浜北・川崎地区）";
            (v.FieldCount, v.Status, v.Champion) = (289, "県大会進出", "");
            (v.Next.When, v.Next.Name, v.Next.PrefectureName, v.Next.Tier) = ("準々決勝　12月31日　あと18日", LongSchool, "神奈川県", "S");
            foreach (var f in v.Favorites) (f.Name, f.PrefectureName, f.Result) = (LongSchool, "神奈川県", f == v.Favorites[0] ? "" : "3回戦敗退");
            AssertFits(LiveScreen(v, width, height));
            v.Next = null;
            v.Title = "2045年 全国高等学校野球選手権大会";
            (v.Status, v.Champion, v.Momentum) = ("", LongSchool, -1);
            v.Recent = Enumerable.Range(0, 9).Select(_ => new BracketMatch("準々決勝", 3, LongSchool, LongSchool, 1, 2, 24, 13, false)).ToList();
            AssertFits(LiveScreen(v, width, height));
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void School_Fits(int width, int height)
        {
            FifthMay();
            AssertFits(SchoolScreen(TournamentHubState.BuildSchool(Rivals[0].Id), width, height));
            AssertFits(SchoolScreen(TournamentHubState.BuildSchool(Own), width, height));
            Enter(64);
            AssertFits(SchoolScreen(TournamentHubState.BuildSchool(Own), width, height));
            // どの出場校の寸評も、いちばん長い成績と一緒に欄へ入る
            foreach (var s in Session.Field.OrderByDescending(s => (TournamentHubState.BuildSchool(s.Id).Blurb ?? "").Length).Take(4))
            {
                var p = TournamentHubState.BuildSchool(s.Id);
                (p.Name, p.IsCentury, p.Tag, p.StatsCaption) = (LongSchool, true, "第1シード", "今大会 12試合");
                (p.Koshien, p.Meetings) = ("夏28回・春19回", "12勝 34敗");
                p.Placings = new[] { "夏", "秋", "春" }.Select(x => (x, TournamentHubState.PlacingAt(3))).ToList();
                foreach (var k in p.KeyPlayers) k.Name = "長谷川　龍之介";
                AssertFits(SchoolScreen(p, width, height));
            }
        }

        private static YearView Extreme(YearView v)
        {
            (v.NextName, v.NextDate, v.WeeksLeft, v.NextGoal) = ("センバツ選考発表", "12月31日", 48, "上位10校が北信越へ");
            foreach (var c in v.Cards) (c.Date, c.Name, c.Text, c.Cup, c.Sub) = ("12月31日", "春季北信越大会", "優勝で神宮大会へ", 0, "優勝 いちき串木野中央");
            (v.Cards[0].Text, v.Cards[0].Cup) = ("準優勝", 2);
            v.Cards[1].Text = "上位10校が北信越へ";
            v.Past = Enumerable.Range(0, 8).Select(i => new PastSchool { Name = LongSchool, Tier = "S", Placing = TournamentHubState.PlacingAt(i) }).ToList();
            foreach (var s in v.Strong) (s.Name, s.KoshienCount, s.Placings) = (LongSchool, 47, new[] { 3, 1, 63 }.Select(TournamentHubState.PlacingAt).ToList());
            return v;
        }

        /// <summary>絵のファイルが見つからないと、警告の印が出るだけでほかのテストは通ってしまう。</summary>
        [Test]
        public void EveryPicture_IsFound()
        {
            FifthMay();
            var seen = new HashSet<string>();
            void Look(VisualElement main)
            {
                foreach (var icon in main.Query(className: "tn-ic").ToList())
                {
                    var name = icon.GetClasses().Single(c => c.StartsWith("tn-ic--") && !c.StartsWith("tn-ic--at-") && c != "tn-ic--none").Substring("tn-ic--".Length);
                    var image = icon.resolvedStyle.backgroundImage;
                    var picture = image.sprite != null ? image.sprite.texture : image.texture;
                    Assert.IsNotNull(picture, name);
                    Assert.AreEqual(name, System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(picture)));
                    seen.Add(name);
                }
            }
            var main = YearScreen(Year(), 1600, 900);
            Look(main);
            Assert.Less(main.Q("tn-card-SpringRegional").Q(className: "tn-ic").resolvedStyle.unityBackgroundImageTintColor.a, 0.9f, "出ていない大会は影だけ");
            Assert.Greater(main.Q("tn-card-Summer").Q(className: "tn-ic").resolvedStyle.unityBackgroundImageTintColor.a, 0.9f);
            Enter();
            var v = Live();
            v.Momentum = 1;
            Look(LiveScreen(v, 1600, 900));
            CollectionAssert.AreEquivalent(new[] { "spring", "summer", "autumn", "koshien", "cup-1", "cup-2", "cup-3", "ball-on", "ball-off" }, seen);
        }

        [Test]
        public void Pressing_ChangesTheResult_AndOpensTheSchool()
        {
            FifthMay();
            var v = Year();
            var main = YearScreen(v, 1600, 900);
            Click(main.Q("tn-card-Autumn"));
            Click(main.Q("tn-card-SummerKoshien"));
            Click(main.Q("tn-past-2"));
            Click(main.Q("tn-strong-" + v.Strong[1].SchoolId));
            CollectionAssert.AreEqual(new[] { "Autumn", "school " + v.Past[2].SchoolId, "school " + v.Strong[1].SchoolId }, _pressed, "前回の結果が無い大会は押せない");

            Enter();
            var live = Live();
            main = LiveScreen(live, 1600, 900);
            Click(main.Q("tn-favorite-" + live.Favorites[0].SchoolId));
            Click(main.Q(className: "tn-next__head"));
            foreach (var name in new[] { "tp-back", "tp-go-preview", "tp-go-map" }) Submit(main.Q<Button>(name));
            CollectionAssert.AreEqual(new[] { "school " + live.Favorites[0].SchoolId, "school " + live.Next.SchoolId, "tp-back", "tp-go-preview", "tp-go-map" }, _pressed);
        }

        private static void Click(VisualElement e)
        {
            using (var click = ClickEvent.GetPooled())
            {
                click.target = e;
                e.SendEvent(click);
            }
        }

        private static void Submit(Button b)
        {
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        // ── 画面を組む ──

        private VisualElement YearScreen(YearView v, int width, int height) => Screen("tn-view-year", width, height, main =>
        {
            TournamentHubBoard.FillBand(main.Q("tn-band"), v);
            TournamentHubBoard.FillYear(main.Q("tn-view-year"), v, k => _pressed.Add(k.ToString()), id => _pressed.Add("school " + id));
        });

        private VisualElement LiveScreen(LiveView v, int width, int height) => Screen("tp-view-bracket", width, height, main =>
        {
            TournamentHubBoard.FillBand(main.Q("tn-band"), v, new (string, string, bool, System.Action)[]
            {
                ("tp-back", "トーナメント表", true, () => _pressed.Add("tp-back")), ("tp-go-preview", "大会展望", false, () => _pressed.Add("tp-go-preview")),
                ("tp-go-map", "勢力図", false, () => _pressed.Add("tp-go-map")),
            });
            TournamentHubBoard.FillSide(main.Q("tn-side"), v, id => _pressed.Add("school " + id));
        });

        private VisualElement SchoolScreen(SchoolPage p, int width, int height) => Screen("tp-view-detail", width, height, main =>
        {
            TournamentHubBoard.FillBand(main.Q("tn-band"), Year());
            TournamentHubBoard.FillSchool(main.Q("tp-view-detail"), p, () => _pressed.Add("back"), TournamentPreviewController.MemberRow, TournamentPreviewController.MemberHeader());
        });

        /// <summary>器を画面と同じ UXML から取り、1つの面だけを出して組む。</summary>
        private VisualElement Screen(string view, int width, int height, System.Action<VisualElement> fill)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            if (_window != null) _window.Close();
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();

            // 上の124は共通トップバー
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height - 124 } };
            foreach (var c in new[] { "ui-root", "sbk", "tn-root" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var main = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/TournamentPreview.uxml").CloneTree().Q("tn-main");
            foreach (var v in main.Query(className: "tn-view").ToList()) if (v.name != view) v.RemoveFromHierarchy();
            root.Add(main);
            _window.rootVisualElement.Add(root);
            _pressed.Clear();
            fill(main);
            for (var i = 0; i < 4; i++) Layout();
            Assert.That(main.Q(view).worldBound.height, Is.GreaterThan(600f), "前提: 面の高さが決まっている");
            return main;
        }

        /// <summary>文字が自分の欄に収まり、どの部品も親の外へ出ず、隣と重ならず、14px より小さい字が無いことを確かめる。</summary>
        private static void AssertFits(VisualElement main)
        {
            var bad = new List<string>();
            foreach (var l in main.Query<TextElement>().ToList())
            {
                if (l.text == "" || l.resolvedStyle.whiteSpace == WhiteSpace.Normal) continue;
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(0f), "前提: 文字の幅が測れている " + l.text);
                var room = l.parent.ClassListContains("tn-fit") ? l.parent.contentRect.width : l.contentRect.width;
                if (need > room + 1f) bad.Add("「" + l.text + "」 必要 " + need.ToString("F0") + " > 欄 " + room.ToString("F0") + " " + l.GetClasses().FirstOrDefault(c => c.StartsWith("t")));
                if (l.resolvedStyle.fontSize < 13.9f && !l.GetClasses().Any(c => c.StartsWith("grade-chip")))   // 学年の札は共通の部品
                     bad.Add("「" + l.text + "」 の字が " + l.resolvedStyle.fontSize + "px");
            }
            foreach (var e in main.Query<VisualElement>().ToList())
            {
                if (e == main || e.GetClasses().Any(c => c.StartsWith("unity-scroll") || c.StartsWith("unity-base-slider")) || e.GetFirstAncestorOfType<ScrollView>() != null) continue;
                if (e.resolvedStyle.position == Position.Absolute) continue;   // 6角形の名前・地図の凡例は、欄の外へは出ないことを下で見る
                var p = e.parent.worldBound;
                var r = e.worldBound;
                if (r.xMax > p.xMax + 1f || r.yMax > p.yMax + 1f || r.xMin < p.xMin - 1f || r.yMin < p.yMin - 1f)
                    bad.Add(string.Join(".", e.GetClasses()) + " が親からはみ出す " + r + " / " + p);
            }
            foreach (var label in main.Query(className: "tn-radar__label").ToList())
            {
                var panel = label.GetFirstAncestorWithClass("tn-panel").worldBound;
                var r = label.worldBound;
                if (r.xMin < panel.xMin || r.xMax > panel.xMax || r.yMin < panel.yMin || r.yMax > panel.yMax) bad.Add("6角形の名前が欄の外 " + r);
            }
            // 縦に積んだ欄: 中身が多いと、はみ出さずに詰まって重なる
            foreach (var column in main.Query(className: "tn-school__body").ToList().Concat(main.Query(className: "tn-next__body").ToList()))
                for (var i = 1; i < column.childCount; i++)
                    if (column[i].worldBound.yMin < column[i - 1].worldBound.yMax - 1f) bad.Add(string.Join(".", column[i].GetClasses()) + " が上の行と重なる");
            foreach (var blurb in main.Query<Label>(className: "tn-school__blurb").ToList())
            {
                var need = blurb.MeasureTextSize(blurb.text, blurb.contentRect.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined).y;
                if (need > blurb.contentRect.height + 1f) bad.Add("寸評が切れる 必要 " + need + " > " + blurb.contentRect.height + "「" + blurb.text.Length + "字」");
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

    internal static class HubTestExtensions
    {
        public static VisualElement GetFirstAncestorWithClass(this VisualElement e, string cls)
        {
            for (var p = e.parent; p != null; p = p.parent) if (p.ClassListContains(cls)) return p;
            return null;
        }
    }
}
