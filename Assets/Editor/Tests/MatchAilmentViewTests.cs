using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Match;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>試合中の怪我・足つりの知らせと、強制交代のパネル（issue #3305）。</summary>
    public class MatchAilmentViewTests
    {
        private static readonly SubstitutionPlayer Who = new SubstitutionPlayer(7, 7, "浅沼 琉惺");

        private static MatchAilmentEvent Event(MatchAilmentKind kind, MatchAilmentOutcome outcome, InjurySeverity severity = InjurySeverity.Moderate)
            => new MatchAilmentEvent
            {
                PlateAppearance = 3, Inning = 5, IsTop = true, IsAway = true, Kind = kind, Outcome = outcome, Player = Who,
                Injury = kind == MatchAilmentKind.Injury ? new InjuryDraw(InjuryType.Sprain, InjurySite.Ankle, severity, 0.8) : (InjuryDraw?)null,
            };

        [Test]
        public void Card_ShowsNumberName_AndDiagnosisOnTheSecondLine()
        {
            var card = MatchAilmentDisplay.Card(Event(MatchAilmentKind.Injury, MatchAilmentOutcome.MustLeave));
            Assert.IsTrue(card.TeamIsAway);
            var row = card.Rows.Single();
            Assert.AreEqual(("負傷", 7, "浅沼 琉惺", "足首 捻挫（中度）"), (row.Kind, row.Number, row.Name, row.Detail));

            var cramp = MatchAilmentDisplay.Card(Event(MatchAilmentKind.Cramp, MatchAilmentOutcome.PlaysOn)).Rows.Single();
            Assert.AreEqual(("足がつった", ""), (cramp.Kind, cramp.Detail));

            Assert.AreEqual("足首 捻挫（中度）　控えがいないため続行",
                MatchAilmentDisplay.Card(Event(MatchAilmentKind.Injury, MatchAilmentOutcome.PlaysThrough)).Rows.Single().Detail);
        }

        [Test]
        public void HistoryLine_IsOneLine()
        {
            Assert.AreEqual("5回表 負傷 浅沼 琉惺 足首 捻挫（軽度）",
                MatchAilmentDisplay.HistoryLine(Event(MatchAilmentKind.Injury, MatchAilmentOutcome.PlaysOn, InjurySeverity.Minor)));
            Assert.AreEqual("5回表 足がつった 浅沼 琉惺", MatchAilmentDisplay.HistoryLine(Event(MatchAilmentKind.Cramp, MatchAilmentOutcome.PlaysOn)));
        }

        [Test]
        public void Chip_IsForThatPlayerOnly_AndInjuryWinsOverCramp()
        {
            var log = new List<MatchAilmentEvent>
            {
                Event(MatchAilmentKind.Injury, MatchAilmentOutcome.PlaysOn, InjurySeverity.Minor),
                Event(MatchAilmentKind.Cramp, MatchAilmentOutcome.PlaysOn),
            };
            var p = new Player { Name = "浅沼 琉惺", UniformNumber = 7, SourceId = 7 };
            Assert.AreEqual("捻挫・軽度", MatchAilmentDisplay.Chip(log, true, p).Head);
            Assert.IsTrue(MatchAilmentDisplay.Chip(log, false, p).IsEmpty, "相手校の同じ番号の選手には付けない");
            Assert.IsTrue(MatchAilmentDisplay.Chip(log, true, p with { SourceId = 8 }).IsEmpty);
            log.RemoveAt(0);
            Assert.AreEqual("足がつった", MatchAilmentDisplay.Chip(log, true, p).Head);
        }

        [Test]
        public void AfterTheGame_NoticeSaysThePlayerPlayedThrough()
        {
            SaveGameIO.ResetForNewGame();
            try
            {
                var notices = (List<MatchInjuryOutcome>)typeof(GameSession)
                    .GetField("_injuryNotices", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(GameSession.Current);
                notices.Add(new MatchInjuryOutcome(9999, "テスト選手", MatchInjuryOutcomeKind.Occurred, InjuryType.Sprain, InjurySite.Ankle,
                    InjurySeverity.Moderate, 5) { PlayedThrough = true });
                HomeState.Current.PushPracticeMatchFeed();
                StringAssert.EndsWith("（中度・全治 5 週）。無理をして出場を続けた",
                    HomeState.Current.BuildView().Feed.Single(f => f.Text.Contains("テスト選手")).Text);
            }
            finally { SaveGameIO.ResetForNewGame(); }
        }

        // ── 強制交代のパネル ──

        private static VisualElement Tree()
        {
            var root = new VisualElement();
            foreach (var n in new[] { "sub-modal", "msub-kinds", "msub-guide", "msub-out-rows", "msub-in-rows", "msub-cmp-rows", "msub-cmp-toggle",
                         "msub-cmp-a", "msub-cmp-b", "msub-apt", "msub-note", "msub-cmp-arrow" })
                root.Add(new VisualElement { name = n });
            foreach (var n in new[] { "msub-phase", "msub-outs-cap", "msub-ins-cap", "msub-ins-count", "msub-cap-a", "msub-cap-b", "msub-queue" })
                root.Add(new Label { name = n });
            foreach (var n in new[] { "msub-ok", "msub-close", "msub-cancel", "msub-commit" }) root.Add(new Button { name = n });
            return root;
        }

        /// <summary>
        /// 自校（先攻）の打者が続けられなくなった試合。<paramref name="asThirdOut"/>＝3アウト目（自校はこのあと守備）。
        /// <paramref name="dh"/>＝その打者が指名打者。
        /// </summary>
        private static MatchProgression Hurt(ForcedOutcome force, bool asThirdOut = false, bool dh = false)
        {
            var built = DebugMatchFactory.Build(Stadium.Koshien, new DebugMatchOptions { Seed = 7 });
            var away = built.Away with { Tactics = null };
            if (dh) away = WithDh(away);
            var prog = new MatchProgression(away, built.Home, built.Ctx, built.Seed);
            var outs = 0;
            for (var i = 0; i < 120; i++)
            {
                var opt = prog.SubstitutionOptions(true);
                var mine = opt.IsOffense;
                var ready = mine && (!asThirdOut || outs == 2) && (!dh || opt.UsesDh && opt.UpcomingBatterSlot == opt.DhSlot);
                var next = ready ? force : mine && outs == 2 && (asThirdOut || dh) ? ForcedOutcome.Walk : ForcedOutcome.Strikeout;
                prog.ForceNext(next);
                Assert.IsTrue(prog.Advance(), "前提: 試合が続いている");
                if (ready) return prog;
                outs = !mine ? 0 : next == ForcedOutcome.Strikeout ? (outs + 1) % 3 : outs;
            }
            Assert.Fail("前提: 狙った場面にならなかった");
            return null;
        }

        /// <summary>投手の打順に、控えの野手を指名打者として入れる。</summary>
        private static KokoSim.Engine.Match.Game.Team WithDh(KokoSim.Engine.Match.Game.Team t)
        {
            var order = t.BattingOrder.ToList();
            var starter = order[t.PitcherSlot];
            var hitter = t.Reserves.First(p => p.Position != FieldPosition.Pitcher);
            order[t.PitcherSlot] = hitter.AtPosition(FieldPosition.DesignatedHitter);
            return t with
            {
                BattingOrder = order, DhSlot = t.PitcherSlot, StartingPitcher = starter,
                Reserves = t.Reserves.Where(p => !p.Equals(hitter)).ToList(),
            };
        }

        [TestCase(ForcedOutcome.HitByPitchInjury, false, false, ForcedSubRole.BatterRunner, " は負傷で続けられない：交代してください")]
        [TestCase(ForcedOutcome.BatterCrampOut, false, false, ForcedSubRole.Fielder, " は足がつって続けられない：交代してください")]
        [TestCase(ForcedOutcome.BatterCrampOut, true, false, ForcedSubRole.Fielder, " は足がつって続けられない：交代してください")]
        [TestCase(ForcedOutcome.BatterCrampOut, true, true, ForcedSubRole.DesignatedHitter, " は足がつって続けられない：交代してください")]
        public void ForcedPanel_DoesNotCloseUntilSomeoneComesIn(ForcedOutcome force, bool thirdOut, bool dh, ForcedSubRole role, string guide)
        {
            var prog = Hurt(force, thirdOut, dh);
            var req = prog.PendingForcedSub;
            Assert.NotNull(req, "前提: 人選を待っている");
            Assert.AreEqual(role, req.Role);

            var root = Tree();
            var panel = new MatchSubstitutionPanel(root, () => { });
            panel.Bind();
            panel.SetMatch(prog, teamIsAway: true);
            panel.Open();
            Assert.AreEqual(req.Player.Name + guide, root.Q("msub-guide").Q<Label>().text);
            Assert.IsFalse(root.Q<Button>("msub-commit").enabledSelf, "代えるまで試合へ戻れない");
            Assert.IsFalse(root.Q<Button>("msub-ok").enabledSelf, "控えを選ぶまで確定できない");
            panel.Close();
            Assert.IsTrue(panel.IsOpen, "代えるまで閉じない");

            panel.PickCandidateForCapture(0);
            Assert.IsTrue(root.Q<Button>("msub-ok").enabledSelf, "控えを1人選ぶだけで確定できる（退く選手は選んである）");
            panel.ApplyForCapture();
            Assert.IsNull(prog.PendingForcedSub);
            Assert.IsTrue(root.Q<Button>("msub-commit").enabledSelf);
            panel.CommitForCapture();
            Assert.IsFalse(panel.IsOpen);
            Assert.IsFalse(prog.SubstitutionOptions(true).Lineup.Any(p => p.Name == req.Player.Name && p.UniformNumber == req.Player.UniformNumber),
                "続けられない選手は打順にいない");
            Assert.IsTrue(prog.Advance(), "試合が続く");
        }

        [Test]
        public void ForcedPanel_CancelGoesBackToChoosing()
        {
            var prog = Hurt(ForcedOutcome.HitByPitchInjury);
            var panel = new MatchSubstitutionPanel(Tree(), () => { });
            panel.Bind();
            panel.SetMatch(prog, teamIsAway: true);
            panel.Open();
            panel.PickCandidateForCapture(0);
            panel.ApplyForCapture();
            Assert.IsNull(prog.PendingForcedSub);
            panel.CancelAllForCapture();
            Assert.NotNull(prog.PendingForcedSub, "取り消すと人選待ちに戻る");
            Assert.IsTrue(panel.IsOpen);
        }
    }
}
