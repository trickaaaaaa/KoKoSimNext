using System.Linq;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Training;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 練習画面のリデザイン（一覧＋配分のポップアップを1画面に）で ViewModel が出すもの。
    /// 伸びる能力は今の能力値と「この配分での1週の伸び」を1行に持ち、棒の長さは取りうる最大の伸びで満タン。
    /// </summary>
    public class TrainingPlanViewTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        private static TrainingPlanState OpenFirst()
        {
            var state = new TrainingPlanState();
            state.SelectPlayer(0);
            return state;
        }

        private static void ClearAll(TrainingPlanState state, TrainingPlanView v)
        {
            state.SetPreset(0, TrainingPreset.Custom);
            foreach (var s in v.SelectedSlots) state.SetMinutes(0, s.Menu, 0);
            foreach (var d in v.DefenseSlots) state.SetMinutes(0, d.Menu, 0);
        }

        [Test]
        public void Growth_ListsFielderThenPitcher_WithoutPitchTypes_AndHiddenAbilities()
        {
            var v = OpenFirst().BuildView();
            var fielder = v.SelectedGrowth.Where(g => !g.Pitcher).Select(g => g.Kind).ToArray();
            var pitcher = v.SelectedGrowth.Where(g => g.Pitcher).Select(g => g.Kind).ToArray();
            CollectionAssert.AreEqual(new[]
            {
                AbilityKind.Contact, AbilityKind.Power, AbilityKind.Bunt,
                AbilityKind.Speed, AbilityKind.Steal, AbilityKind.ArmStrength, AbilityKind.ThrowAccuracy,
                AbilityKind.Fielding, AbilityKind.Catching,
            }, fielder);
            CollectionAssert.AreEqual(new[]
            {
                AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank,
            }, pitcher);
        }

        [Test]
        public void Growth_VelocityIsText_OthersCarryRank()
        {
            var v = OpenFirst().BuildView();
            foreach (var g in v.SelectedGrowth)
            {
                var isText = g.Kind == AbilityKind.Velocity;
                Assert.AreEqual(isText, g.Text.Length > 0, g.AbilityJp + " の文字表示");
                Assert.AreEqual(!isText, g.Grade.Length > 0, g.AbilityJp + " のランク");
            }
            StringAssert.EndsWith(" km/h", v.SelectedGrowth.First(g => g.Kind == AbilityKind.Velocity).Text);
        }

        [Test]
        public void AbilityFace_HasFielderPitcherAndDefenseGroups_AndPitchChart()
        {
            var v = OpenFirst().BuildView();
            CollectionAssert.AreEqual(new[]
            {
                AbilityKind.Contact, AbilityKind.Power, AbilityKind.Bunt,
                AbilityKind.Speed, AbilityKind.Steal, AbilityKind.ArmStrength, AbilityKind.ThrowAccuracy,
                AbilityKind.Fielding, AbilityKind.Catching,
            }.Select(AbilityLabels.Jp).ToArray(), v.SelFielderAbilities.Select(a => a.Jp).ToArray());
            CollectionAssert.AreEqual(new[]
            {
                AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank,
            }.Select(AbilityLabels.Jp).ToArray(), v.SelPitcherAbilities.Select(a => a.Jp).ToArray());
            Assert.AreEqual(9, v.SelDefenseAptitudes.Count, "守備適性は9ポジション");
            Assert.IsNotEmpty(v.SelPitches, "持ち球の球種チャート");
        }

        [Test]
        public void AbilityFace_VelocityIsKmh_OthersCarryRank()
        {
            var v = OpenFirst().BuildView();
            var velocity = v.SelPitcherAbilities.First(a => a.Jp == AbilityLabels.Jp(AbilityKind.Velocity));
            Assert.AreEqual("km/h", velocity.Unit);
            Assert.IsTrue(velocity.HideBar);
            Assert.IsEmpty(velocity.Grade);
            foreach (var a in v.SelFielderAbilities.Concat(v.SelPitcherAbilities).Concat(v.SelDefenseAptitudes))
            {
                if (a == velocity) continue;
                Assert.IsNotEmpty(a.Grade, a.Jp + " のランク");
            }
        }

        [Test]
        public void Growth_FractionIsNormalized_AndZeroPlanGrowsNothing()
        {
            var state = OpenFirst();
            var v = state.BuildView();
            Assert.That(v.SelectedGrowth.Any(g => g.Grows), "練習できない週（既定の配分で何も伸びない）");
            foreach (var g in v.SelectedGrowth)
            {
                Assert.That(g.Fraction, Is.InRange(0.0, 1.0), g.AbilityJp);
                Assert.AreEqual(g.Grows, g.Fraction > 0, g.AbilityJp + " の棒と伸びの有無");
            }

            ClearAll(state, v);
            var empty = state.BuildView();
            Assert.AreEqual(0, empty.SelectedTotal);
            Assert.IsFalse(empty.SelectedGrowth.Any(g => g.Grows), "0分なのに伸びる能力がある");
        }

        [Test]
        public void Growth_FullBar_IsReachedBySomeSingleMenu()
        {
            var state = OpenFirst();
            var v = state.BuildView();
            Assert.That(v.SelectedGrowth.Any(g => g.Grows), "既定の配分で何も伸びない（見込みが全部0）");
            var menus = v.SelectedSlots.Select(s => s.Menu).ToArray();
            var best = 0.0;
            foreach (var m in menus)
            {
                ClearAll(state, v);
                state.SetMinutes(0, m, v.Budget);
                var after = state.BuildView();
                Assert.AreEqual(v.Budget, after.SelectedTotal, m + " に全部注げない");
                foreach (var g in after.SelectedGrowth) best = System.Math.Max(best, g.Fraction);
            }
            // 満タン＝「どれか1つの練習に1日の全部を注いだときの、全能力の中で最大の伸び」。
            Assert.AreEqual(1.0, best, 1e-9);
        }

        [Test]
        public void Totals_SplitByGroup_AddUpToSelectedTotal()
        {
            var v = OpenFirst().BuildView();
            Assert.AreEqual(v.SelectedTotal, v.SelFielderMinutes + v.SelPitcherMinutes + v.SelDefenseMinutes);
            Assert.AreEqual(v.Budget - v.SelectedTotal, v.SelectedRemaining);
            // 守備練習は内野/外野/捕手の3行（issue #1636・位置別の練習は廃止）。
            CollectionAssert.AreEqual(
                new[] { TrainingMenu.InfieldDefense, TrainingMenu.OutfieldDefense, TrainingMenu.CatcherDefense },
                v.DefenseSlots.Select(d => d.Menu).ToArray());
            CollectionAssert.AreEqual(new[] { "内野守備", "外野守備", "捕手守備" }, v.DefenseSlots.Select(d => d.FullJp).ToArray());
            // 投手練習は実在の4つだけ（制球という練習は無い）。
            CollectionAssert.AreEqual(
                new[] { TrainingMenu.Pitching, TrainingMenu.BreakingBall, TrainingMenu.VelocityTraining, TrainingMenu.Running },
                v.SelectedSlots.Where(s => s.Pitcher).Select(s => s.Menu).ToArray());
        }

        [Test]
        public void Nominations_CarryPlayerDetails_AndCount()
        {
            var state = OpenFirst();
            Assert.That(state.ToggleNominate(0), Is.Not.EqualTo(NominationResult.Full), "前提: 指名枠が埋まっていない");
            var v = state.BuildView();
            var slot = v.Nominations.First(n => n.Index == 0);
            Assert.AreEqual(RosterService.Active[0].Name, slot.Name);
            Assert.That(slot.GradeYear, Is.InRange(1, 3));
            Assert.IsNotEmpty(slot.HandLabel);
            Assert.AreEqual(v.Nominations.Count(n => !n.Empty), v.NominatedCount);
        }

        [Test]
        public void ActiveTemplate_FollowsCurrentAllocation()
        {
            var state = OpenFirst();
            state.SetPreset(0, TrainingPreset.Custom);
            state.SaveTemplate();
            Assert.AreEqual("テンプレ1", state.BuildView().ActiveTemplate, "保存した直後は選択中");

            state.AdjustMinutes(0, TrainingMenu.Batting, -1);
            state.AdjustMinutes(0, TrainingMenu.Bunt, +1);
            var changed = state.BuildView();
            Assert.That(changed.SelectedSlots.First(s => s.Menu == TrainingMenu.Bunt).Minutes, Is.GreaterThan(0), "前提: バントの時間が配分されている");
            Assert.AreEqual("", changed.ActiveTemplate, "配分を変えたら選択中ではない");

            state.ApplyTemplate(0, "テンプレ1");
            Assert.AreEqual("テンプレ1", state.BuildView().ActiveTemplate);
        }

        /// <summary>issue #2636: 3つ保存→1つ消す→保存しても名前が重ならず、それぞれ自分の配分が当たり、消すと1つだけ消える。</summary>
        [Test]
        public void Templates_DeleteOneThenSave_KeepsNamesUniqueAndOwnPlans()
        {
            var state = OpenFirst();
            state.SetPreset(0, TrainingPreset.Custom);
            for (var i = 0; i < 3; i++)
            {
                state.AdjustMinutes(0, TrainingMenu.Batting, i == 0 ? 0 : -1);
                state.AdjustMinutes(0, TrainingMenu.Bunt, i == 0 ? 0 : +1);
                state.SaveTemplate();
            }
            state.RemoveTemplate("テンプレ1");
            state.AdjustMinutes(0, TrainingMenu.Batting, -1);
            state.AdjustMinutes(0, TrainingMenu.Bunt, +1);
            state.SaveTemplate();

            var names = state.BuildView().Templates;
            Assert.AreEqual(3, names.Count);
            CollectionAssert.AllItemsAreUnique(names);

            foreach (var t in TrainingTemplateService.All)
            {
                state.ApplyTemplate(0, t.Name);
                Assert.AreEqual(t.Name, state.BuildView().ActiveTemplate, t.Name + " を選ぶと自分の配分が当たる");
            }

            state.RemoveTemplate(names[0]);
            Assert.AreEqual(2, state.BuildView().Templates.Count, "削除は1つだけ");
        }

        /// <summary>素振り（issue #2044）は打撃系の最後＝ゴロ打撃の直後に並ぶ。主効果（スイングスピード）は見えない能力なので名前を出さない。</summary>
        [Test]
        public void SwingPractice_FollowsGroundBallHitting_WithoutNamingItsHiddenEffect()
        {
            var slots = OpenFirst().BuildView().SelectedSlots;
            var i = slots.FindIndex(s => s.Menu == TrainingMenu.SwingPractice);
            Assert.GreaterOrEqual(i, 1, "素振りが練習メニューに無い");
            Assert.AreEqual(TrainingMenu.GroundBallHitting, slots[i - 1].Menu);
            Assert.AreEqual("素振り", slots[i].MenuJp);
            Assert.AreEqual("振", slots[i].Icon);
            Assert.AreEqual("", slots[i].MainEffectJp);
        }

        /// <summary>シート打撃（issue #2046）は選球の直後に並ぶ。主効果（積極性）は見えない能力なので名前を出さない。</summary>
        [Test]
        public void ScrimmageBatting_FollowsPlateDiscipline_WithoutNamingItsHiddenEffect()
        {
            var slots = OpenFirst().BuildView().SelectedSlots;
            var i = slots.FindIndex(s => s.Menu == TrainingMenu.ScrimmageBatting);
            Assert.GreaterOrEqual(i, 1, "シート打撃が練習メニューに無い");
            Assert.AreEqual(TrainingMenu.PlateDiscipline, slots[i - 1].Menu);
            Assert.AreEqual("シート打撃", slots[i].MenuJp);
            Assert.AreEqual("実", slots[i].Icon);
            Assert.AreEqual("", slots[i].MainEffectJp);
        }

        [Test]
        public void RowChips_HaveShortNames_AndAlternateDefenseShade()
        {
            var state = OpenFirst();
            state.SetPreset(0, TrainingPreset.Custom);
            var v = state.BuildView();
            ClearAll(state, v);
            state.SetMinutes(0, TrainingMenu.FlyBallHitting, 30);
            state.SetMinutes(0, TrainingMenu.InfieldDefense, 30);
            state.SetMinutes(0, TrainingMenu.OutfieldDefense, 30);
            var chips = state.BuildView().Rows.First(r => r.Index == 0).Chips;
            CollectionAssert.AreEqual(new[] { "フライ", "内守", "外守" }, chips.Select(c => c.ShortJp).ToArray());
            CollectionAssert.AreEqual(new[] { false, false, true }, chips.Select(c => c.AltShade).ToArray());
        }
    
        [Test]
        public void Rows_DelegatedFlagFollowsDelegation_ForCopyButtonDisable()
        {
            var state = OpenFirst();
            Assert.IsFalse(state.BuildView().Rows.First(r => r.Index == 0).Delegated);
            state.ToggleDelegate(0);
            var v = state.BuildView();
            Assert.IsTrue(v.Rows.First(r => r.Index == 0).Delegated, "委任中の行は複製ボタンを無効にする（issue #2638）");
            Assert.IsTrue(v.DelegateOn, "委任中は「元に戻す」を無効にする（issue #2638）");
        }
}
}
