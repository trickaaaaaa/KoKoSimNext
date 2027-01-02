using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.EditorTools;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>投手への投球フォームの割り当て（design-18 §4.6・オーナー決定 2027-01-01）。</summary>
    public class PitcherFormsTests
    {
        private static readonly PitcherFormKind[] All = (PitcherFormKind[])Enum.GetValues(typeof(PitcherFormKind));
        private static readonly PitcherFormKind[] Shaped = All.Where(k => k != PitcherFormKind.Usual && k != PitcherFormKind.Sidearm).ToArray();

        private static string Name(int i) => "投手" + (char)('あ' + i % 40) + (char)('ア' + i / 40 % 40) + (char)('一' + i / 1600);

        private static DuelStageRig NewRig(bool left = false)
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48);
            rig.SetHandedness(false, left);
            rig.Tick(0.001f);
            return rig;
        }

        // ===== 誰がどれか =====

        /// <summary>投げ方は名前から決まり、変わらない。いつもの投げ方は5人に1人ほど、ほかの7つは同じくらい。横手の投手は必ず横手。</summary>
        [Test]
        public void Form_BelongsToThePitcher_InTheChosenShares()
        {
            const int n = 8000;
            var kinds = Enumerable.Range(0, n).Select(i => PitcherForms.For(Name(i), false)).ToList();
            float Share(PitcherFormKind k) => kinds.Count(x => x == k) / (float)n;
            for (int i = 0; i < n; i += 97) Assert.That(PitcherForms.For(Name(i), false), Is.EqualTo(kinds[i]));
            Assert.That(Share(PitcherFormKind.Usual), Is.InRange(0.18f, 0.22f));
            Assert.That(Shaped.Length, Is.EqualTo(8));
            foreach (var k in Shaped) Assert.That(Share(k), Is.InRange(0.087f, 0.114f), k.ToString());
            Assert.That(Share(PitcherFormKind.Sidearm), Is.Zero, "横手でない投手に、横手の形を渡さない");
            for (int i = 0; i < 200; i++) Assert.That(PitcherForms.For(Name(i), true), Is.EqualTo(PitcherFormKind.Sidearm));
            Assert.That(PitcherForms.For(null, false), Is.EqualTo(PitcherFormKind.Usual));
            Assert.That(PitcherForms.For("", false), Is.EqualTo(PitcherFormKind.Usual));
        }

        /// <summary>投げ方を足しても、ほとんどの投手の投げ方は変わらない（変わるのは、後から足した投げ方になる投手だけ）。前の6種類だけの割り当てを控えて比べる。</summary>
        [Test]
        public void AddingAForm_LeavesTheOtherPitchersAlone()
        {
            // 2027-01-01 の割り当て（6種類）での投げ方
            const string before = "152056651351643651102351643265204160406366303616011600606302"; int moved = 0;
            for (int i = 0; i < before.Length; i++)
            {
                PitcherFormKind was = (PitcherFormKind)(before[i] - '0'), now = PitcherForms.For(Name(i * 53), false); if (now == was) continue;
                moved++; Assert.That(now, Is.GreaterThan(PitcherFormKind.DeepStride).And.LessThan(PitcherFormKind.Sidearm), Name(i * 53)); Assert.That(was, Is.Not.EqualTo(PitcherFormKind.Usual), "いつもの投げ方の投手は変わらない");
            }
            Assert.That(moved, Is.InRange(1, before.Length / 3));
        }

        /// <summary>投げ方と、投げる前の癖・打席での構えは、同じ名前から決めるが、組み合わせは偏らない。</summary>
        [Test]
        public void Form_DoesNotFixTheHabitOrTheStance()
        {
            var names = Enumerable.Range(0, 8000).Select(Name).ToList();
            var sway = new PitcherSwayPlan();
            var rows = names.Select(x => { sway.SetPitcher(x, 1); return (Form: PitcherForms.For(x, false), sway.Rate, Stance: BatterStances.For(x)); }).ToList();
            foreach (var k in Shaped)
            {
                var of = rows.Where(r => r.Form == k).ToList();
                Assert.That(of.Average(r => r.Rate), Is.EqualTo(rows.Average(r => r.Rate)).Within(0.015f), k + " の投手だけ、癖の出やすさが偏っている");
                Assert.That(of.Count(r => r.Stance == BatterStanceKind.Standard) / (float)of.Count, Is.InRange(0.15f, 0.25f), k.ToString());
            }
        }

        /// <summary>どの投げ方にもファイルがあり、中の名前も合っている（名前が違うと、黙って収録のまま投げる）。</summary>
        [Test]
        public void EveryForm_HasItsFile()
        {
            PitcherForms.Forget();
            foreach (var k in All)
            {
                var form = PitcherForms.Load(k, false);
                Assert.IsNotNull(form, PitcherForms.NameOf(k));
                Assert.IsNotNull(PitchingFormFiles.Load(PitcherForms.NameOf(k)), PitcherForms.NameOf(k) + " のファイル名");
                Assert.That(form.Sidearm, Is.EqualTo(k == PitcherFormKind.Sidearm));
            }
        }

        // ===== 走者がいるとき =====

        /// <summary>走者がいるときは、どの投げ方も約1.3秒以内で投げる。縮めるのは足を上げて止まる所だけで、踏み出してからの速さと体の形は同じ。</summary>
        [Test]
        public void WithRunnersOn_OnlyThePauseGetsShorter()
        {
            foreach (var k in All)
            {
                PitchingForm calm = PitcherForms.Load(k, false), quick = PitcherForms.Load(k, true);
                Assert.That(quick.WindupSeconds, Is.LessThanOrEqualTo(PitcherForms.QuickSeconds + 0.01f), k.ToString());
                if (calm.WindupSeconds <= PitcherForms.QuickSeconds + 0.005f) { Assert.AreSame(calm, quick, k + " は縮める所が無い"); continue; }
                Assert.That(quick.WindupSeconds, Is.GreaterThan(PitcherForms.QuickSeconds - 0.15f), k + " を縮めすぎ");
                Assert.That(quick.FollowSeconds, Is.EqualTo(calm.FollowSeconds).Within(1e-4f), k.ToString());
                for (float t = 2.72f; t < 3.1f; t += 0.05f) Assert.That(quick.SpeedAt(t), Is.EqualTo(calm.SpeedAt(t)).Within(0.06f), $"{k} {t:0.00}");
                foreach (PitchingFormPart part in Enum.GetValues(typeof(PitchingFormPart)))
                    if (part != PitchingFormPart.Tempo) for (float t = 1.8f; t < 4.5f; t += 0.3f) Assert.That(quick.Evaluate(part, t), Is.EqualTo(calm.Evaluate(part, t)), $"{k} {part} {t:0.0}");
            }
            Assert.That(PitcherForms.Load(PitcherFormKind.TwoStage, false).WindupSeconds, Is.GreaterThan(1.9f), "走者がいなければ、溜めはそのまま");
        }

        // ===== 形 =====

        /// <summary>どの投げ方でも、球を離した後の手が太ももを通り抜けず、両腕が重ならない。土台より悪くなった所も無い。</summary>
        [Test]
        public void EveryForm_FollowsThrough_WithoutPassingThroughTheBody([ValueSource(nameof(All))] PitcherFormKind kind)
        {
            using var rig = NewRig();
            var form = PitcherForms.Load(kind, false);
            var s = rig.SamplePitchingForm(form);
            float release = rig.UsualBallReleaseClipTime + form.ReleaseShift;
            foreach (var x in s.Where(x => x.Time > release && x.Time < release + PitchingFormChecks.FollowWindow))
            {
                Assert.That(PitchingFormChecks.ThrowingHandToThigh(x), Is.GreaterThan(PitchingFormChecks.ThighRoom), $"{kind} 太もも {x.Time:0.00}");
                Assert.That(PitchingFormChecks.ArmToArm(x), Is.GreaterThan(PitchingFormChecks.ArmRoom), $"{kind} 両腕 {x.Time:0.00}");
            }
            var basis = rig.SamplePitchingForm(new PitchingForm { Sidearm = form.Sidearm });
            Assert.IsEmpty(PitchingFormChecks.Run(s, basis, release, rig.UsualBallReleaseClipTime).Select(f => $"{f.Time:0.00} {f.Text}"), kind.ToString());
        }

        /// <summary>
        /// 「上から投げ下ろす左腕」は、対決画面で見分けが付く（オーナー指摘 2027-01-01「作ったフォームの違いがわからなくなってきた」）。
        /// 離すときの腕がほかのどれよりも立っていて、足を上げて止まる間の両手が首より高い。以前は名前に反して「いつもの投げ方」より腕が低かった。
        /// </summary>
        [Test]
        public void OverTheTop_StandsOutFromTheOtherForms()
        {
            using var rig = NewRig(); var angle = new Dictionary<PitcherFormKind, float>(); var hands = new Dictionary<PitcherFormKind, float>();
            foreach (var kind in All)
            {
                var form = PitcherForms.Load(kind, false); var s = rig.SamplePitchingForm(form); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift;
                PitchingFormSample At(float t) => s.OrderBy(x => Mathf.Abs(x.Time - t)).First();
                var r = At(release); var arm = rig.PitcherFrame.ToForm(r.ThrowHand - r.ThrowShoulder); angle[kind] = Mathf.Atan2(arm.y, Mathf.Abs(arm.x)) * Mathf.Rad2Deg;
                var hold = At(2.12f); hands[kind] = Mathf.Min(hold.ThrowHand.y, hold.GloveHand.y) - hold.Neck.y;
            }
            string all = string.Join(" / ", All.Select(k => $"{k} 腕{angle[k]:0}度 両手{hands[k] * 100f:+0;-0}cm"));
            foreach (var kind in All.Where(k => k != PitcherFormKind.OverTheTop))
            {
                Assert.That(angle[PitcherFormKind.OverTheTop], Is.GreaterThan(angle[kind] + 8f), all);
                Assert.That(hands[kind], Is.LessThan(0f), all);
            }
            Assert.That(hands[PitcherFormKind.OverTheTop], Is.GreaterThan(0.05f), all);
        }

        /// <summary>
        /// グラブの腕は、踏み出しながらひじが肩の高さ近くまで上がり、球を離すまで体の後ろへ抜けない（オーナー指摘 2027-01-01「グラブの腕が上手く使えてないように見える」）。
        /// 以前の「沈み込む左腕」は、ひじが肩の12cm下までしか上がらず、足が着くとすぐ体の後ろへ抜けていた＝腰の横に隠れて、体の回転に付いていくだけに見えた。
        /// 「ひじから上がる本格派」も、ひじが肩より高く上がらず、着くとすぐ後ろへ抜けていた。
        /// </summary>
        [TestCase(PitcherFormKind.LowSink, -0.05f)]
        [TestCase(PitcherFormKind.ElbowFirst, 0.05f)]
        public void GloveArm_LeadsWithTheElbow_AndStaysInFront(PitcherFormKind kind, float atLeast)
        {
            using var rig = NewRig(); var form = PitcherForms.Load(kind, false); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift;
            var s = rig.SamplePitchingForm(form); Vector3 Elbow(PitchingFormSample x) => rig.PitcherFrame.ToForm(x.GloveElbow - x.GloveShoulder);
            float top = s.Where(x => x.Time > release - 0.4f && x.Time < release).Max(x => Elbow(x).y), late = Elbow(s.OrderBy(x => Mathf.Abs(x.Time - release)).First()).z;
            string say = $"{kind} いちばん高いひじ 肩から{top * 100f:+0;-0}cm・球を離す瞬間のひじ 肩より前へ{late * 100f:+0;-0}cm";
            Assert.That(top, Is.GreaterThan(atLeast), say);
            Assert.That(late, Is.GreaterThan(-0.03f), say);
        }

        /// <summary>
        /// 「片足で止まって腕を隠す左腕」は、腰が先に回り、腕は後から振られる（オーナー指摘 2027-01-02「腕の振りはもっと溜めて、腰の回転でくるっと投げるように」）。
        /// 球を離す直前に腰はもう打者へ正対していて、そのとき投げる手はまだ頭より後ろにある。
        /// </summary>
        [Test]
        public void StillBalance_TurnsTheHipsWhileTheHandStaysBehindTheHead()
        {
            using var rig = NewRig(); var form = PitcherForms.Load(PitcherFormKind.StillBalance, false); float at = rig.UsualBallReleaseClipTime + form.ReleaseShift - 0.035f;
            var x = rig.SamplePitchingForm(form).OrderBy(v => Mathf.Abs(v.Time - at)).First();
            var hips = rig.PitcherFrame.ToForm(x.PivotHip - x.StrideHip); float turn = Mathf.Atan2(hips.z, hips.x) * Mathf.Rad2Deg, hand = rig.PitcherFrame.ToForm(x.ThrowHand - x.Head).z;
            string say = $"腰の向き {turn:0}度（0=打者へ正対・負=まだ横向き）・手は頭から前へ {hand * 100f:0}cm";
            Assert.That(turn, Is.InRange(-15f, 25f), say);
            Assert.That(hand, Is.LessThan(-0.08f), say);
        }

        /// <summary>
        /// 「片足で止まって腕を隠す左腕」は、投げ終わりに勢いで前へ軽く跳ぶ（オーナー指摘 2027-01-02「勢いで軽くジャンプするような形に」）。
        /// 両足がそろって浮いている間があり、踏み出した足は少し前へ着き直す。ほかの投げ方は、踏み出した足を着けたまま終わる。
        /// </summary>
        [Test]
        public void StillBalance_HopsForwardAfterTheThrow()
        {
            using var rig = NewRig();
            foreach (var kind in All)
            {
                var form = PitcherForms.Load(kind, false); var s = rig.SamplePitchingForm(form); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift; var (up, down) = PitchingFormChecks.StrideHop(s);
                if (kind != PitcherFormKind.StillBalance) { Assert.That(up, Is.EqualTo(float.MaxValue), kind.ToString()); continue; }
                PitchingFormSample At(float t) => s.OrderBy(x => Mathf.Abs(x.Time - t)).First();
                float ground = At(release).StrideFoot.y, step = rig.PitcherFrame.ToForm(At(down).StrideFoot - At(release).StrideFoot).z;
                var air = s.Where(x => x.Time > release && x.Time < release + 0.8f && x.StrideFoot.y > ground + 0.04f && x.PivotFoot.y > ground + 0.04f).ToList();
                float aloft = air.Count == 0 ? 0f : air.Last().Real - air.First().Real;
                string say = $"離してから {up - release:0.00}〜{down - release:0.00}秒・両足が浮いている間 {aloft:0.00}秒・前へ {step * 100f:0}cm";
                Assert.That(up - release, Is.InRange(0.2f, 0.45f), say);
                Assert.That(aloft, Is.InRange(0.08f, 0.25f), say);
                Assert.That(step, Is.InRange(0.12f, 0.30f), say);
            }
        }

        /// <summary>
        /// 「片足で止まって腕を隠す左腕」が跳んで着くとき、後から着く足のつま先は、先に着いた足と同じ向き（オーナー指摘 2027-01-02「着地の瞬間、左足が外向いている」）。
        /// 着く直前に、つま先が外から後ろ（127度）まで回っていた。地面に近づいてからずっと見る。
        /// </summary>
        [Test]
        public void StillBalance_LandsWithBothFeetPointingTheSameWay([Values(false, true)] bool left)
        {
            using var rig = NewRig(left); var form = PitcherForms.Load(PitcherFormKind.StillBalance, false); rig.SetPitchingForm(form); var s = rig.SamplePitchingForm(form); float down = PitchingFormChecks.StrideHop(s).Down;
            float ground = s.Where(x => x.Time > down).Min(x => x.PivotFoot.y), near = s.First(x => x.Time > down - 0.1f && x.PivotFoot.y < ground + 0.08f).Time; int seen = 0;
            for (float t = near; t < down + 0.35f; t += 0.02f, seen++)
            {
                rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                float Toe(HumanBodyBones foot, HumanBodyBones toe) { var v = rig.PitcherFrame.ToForm(rig.PitcherAnimator.GetBoneTransform(toe).position - rig.PitcherAnimator.GetBoneTransform(foot).position); return Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg; }
                float a = Toe(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes), b = Toe(HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(a, b)), Is.LessThan(20f), $"{t:0.00}秒 左足 {a:0}度・右足 {b:0}度");
            }
            Assert.That(seen, Is.GreaterThan(10));
        }

        /// <summary>
        /// 「後ろ足が高く跳ね上がる右腕」は、投げた後に背中が水平近くまで倒れ、後ろ足が腰より高く上がる。後ろ足が腰より高く上がるのは、ほかに「上から投げ下ろす左腕」だけ。
        /// </summary>
        [Test]
        public void HighKick_ThrowsTheBodyFlat_AndKicksTheBackFootAboveTheHips()
        {
            using var rig = NewRig(); var form = PitcherForms.Load(PitcherFormKind.HighKick, false); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift;
            var after = rig.SamplePitchingForm(form).Where(x => x.Time > release && x.Time < release + 0.5f).ToList();
            float lean = after.Max(x => { var v = x.Neck - x.Hips; return Mathf.Atan2(new Vector2(v.x, v.z).magnitude, v.y) * Mathf.Rad2Deg; });
            float kick = after.Max(x => x.PivotFoot.y - x.Hips.y);
            string say = $"体の倒れ {lean:0}度（90=水平）・後ろ足は腰より {kick * 100f:+0;-0}cm";
            Assert.That(lean, Is.GreaterThan(70f), say);
            Assert.That(kick, Is.GreaterThan(0.05f), say);
        }

        /// <summary>「後ろ足が高く跳ね上がる右腕」は、足を上げたとき、ひざが腰より高く、足先は軸足より二塁側へ伸びる（そこでためる）。</summary>
        [Test]
        public void HighKick_LiftsTheKneeHigh_AndReachesBackWithTheFoot()
        {
            using var rig = NewRig(); var form = PitcherForms.Load(PitcherFormKind.HighKick, false);
            var lift = rig.SamplePitchingForm(form).Where(x => x.Time > 2.0f && x.Time < 2.75f).ToList();
            float knee = lift.Max(x => x.StrideKnee.y - x.Hips.y), back = lift.Max(x => rig.PitcherFrame.ToForm(x.PivotFoot - x.StrideFoot).z);
            string say = $"ひざは腰より {knee * 100f:+0;-0}cm・足先は軸足より二塁側へ {back * 100f:0}cm";
            Assert.That(knee, Is.GreaterThan(0.15f), say);
            Assert.That(back, Is.GreaterThan(0.15f), say);
        }

        /// <summary>
        /// どの投げ方でも、投げ始めに両手を合わせている間、投げる手はグラブの中にある（オーナー指摘 2027-01-02「グラブに右手が入ってない」）。
        /// 土台の収録は、構えた瞬間は手がグラブの外に添えてあり、少し後で中へ入る。構えた瞬間の両手の位置関係で作った2つの投げ方が、外に添えたままになっていた（指の付け根どうしが8〜9cm）。
        /// </summary>
        [Test]
        public void EveryForm_HoldsTheBallInsideTheGlove([ValueSource(nameof(All))] PitcherFormKind kind)
        {
            using var rig = NewRig(); rig.SetPitchingForm(PitcherForms.Load(kind, false) ?? new PitchingForm());
            foreach (float t in new[] { 1.90f, 1.93f, 1.96f })
            {
                rig.PosePitcherAt(0f); rig.PosePitcherAt(t); var an = rig.PitcherAnimator;
                float gap = Vector3.Distance(an.GetBoneTransform(HumanBodyBones.RightMiddleProximal).position, an.GetBoneTransform(HumanBodyBones.LeftMiddleProximal).position);
                Assert.That(gap, Is.LessThan(0.072f), $"{kind} {t:0.00}秒 指の付け根どうし {gap * 100f:0.0}cm");
            }
        }

        /// <summary>「後ろ足が高く跳ね上がる右腕」は、足を高く上げている間、軸足をほぼまっすぐ伸ばして立つ（オーナー指摘 2027-01-02「軸足が折れてる」）。27度曲がり、ひざが本塁側へ横に折れていた。</summary>
        [Test]
        public void HighKick_StandsOnAStraightLeg()
        {
            using var rig = NewRig(); var s = rig.SamplePitchingForm(PitcherForms.Load(PitcherFormKind.HighKick, false));
            foreach (var x in s.Where(x => x.Time > 2.05f && x.Time < 2.20f))   // この後は腰が前へ出て、軸足で押し始める
                Assert.That(Vector3.Angle(x.PivotKnee - x.PivotHip, x.PivotFoot - x.PivotKnee), Is.LessThan(17f), $"{x.Time:0.00}秒");
        }

        /// <summary>
        /// 「後ろ足が高く跳ね上がる右腕」は、腰から先に本塁へ出る（オーナー指摘 2027-01-02「もっとヒップファーストがいいな」）。
        /// 球を離す約0.55秒前、まだ足を下ろす前に、腰は軸足より35cm以上前へ出ていて、首は腰より20cm以上後ろに残っている。ほかの投げ方は、腰が前へ出るのも首が残るのもこれより小さい。
        /// </summary>
        [Test]
        public void HighKick_LeadsWithTheHips()
        {
            using var rig = NewRig(); var out_ = new Dictionary<PitcherFormKind, (float Hips, float Neck)>();
            foreach (var kind in All)
            {
                var form = PitcherForms.Load(kind, false) ?? new PitchingForm(); var s = rig.SamplePitchingForm(form); float release = s.OrderBy(x => Mathf.Abs(x.Time - rig.UsualBallReleaseClipTime - form.ReleaseShift)).First().Real;
                var x = s.OrderBy(v => Mathf.Abs(v.Real - (release - 0.55f))).First(); var hips = (x.PivotHip + x.StrideHip) * 0.5f;
                out_[kind] = (rig.PitcherFrame.ToForm(hips - x.PivotFoot).z, rig.PitcherFrame.ToForm(x.Neck - hips).z);
            }
            string all = string.Join(" / ", out_.Select(k => $"{k.Key} 腰{k.Value.Hips * 100f:0} 首{k.Value.Neck * 100f:0}"));
            Assert.That(out_[PitcherFormKind.HighKick].Hips, Is.GreaterThan(0.35f), all);
            Assert.That(out_[PitcherFormKind.HighKick].Neck, Is.LessThan(-0.20f), all);
            foreach (var kind in All.Where(k => k != PitcherFormKind.HighKick)) Assert.That(out_[kind].Hips, Is.LessThan(out_[PitcherFormKind.HighKick].Hips - 0.05f), all);
        }

        /// <summary>
        /// 「後ろ足が高く跳ね上がる右腕」は、踏み出した足が内側へ着き（インステップ）、着いてから投げ終わるまで、ひざがグラブ側へ開かない
        /// （オーナー指摘 2027-01-02「左足はもっとインステップ気味で、膝が一塁方向に開かないようにして」）。
        /// </summary>
        [Test]
        public void HighKick_StepsInside_AndKeepsTheFrontKneeClosed()
        {
            using var rig = NewRig(); var form = PitcherForms.Load(PitcherFormKind.HighKick, false); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift; var s = rig.SamplePitchingForm(form);
            Vector3 F(Vector3 v) => rig.PitcherFrame.ToForm(v);
            float inside = F(s.OrderBy(x => Mathf.Abs(x.Time - release)).First().StrideFoot - s[0].PivotFoot).x;
            Assert.That(inside, Is.GreaterThan(0.10f), $"軸足から利き腕側へ {inside * 100f:0}cm");
            foreach (var x in s.Where(x => x.Time > release - 0.05f && x.Time < release + 0.6f))
            {
                var leg = (x.StrideFoot - x.StrideHip).normalized; var knee = F(Vector3.ProjectOnPlane(x.StrideKnee - x.StrideHip, leg)); float turn = Mathf.Atan2(knee.x, knee.z) * Mathf.Rad2Deg;
                Assert.That(turn, Is.GreaterThan(-12f), $"{x.Time:0.00}秒 ひざの向き {turn:0}度（負＝グラブ側へ開く）");
            }
        }

        /// <summary>「後ろ足が高く跳ね上がる右腕」は縦振り（オーナー確認 2027-01-02「腕は縦振りになってる？」）。正面から見て、手がいちばん高い所から肩の下まで、ほぼまっすぐ落ちる。これより縦なのは「上から投げ下ろす左腕」だけ。</summary>
        [Test]
        public void HighKick_SwingsTheArmDownVertically()
        {
            using var rig = NewRig(); var fall = new Dictionary<PitcherFormKind, float>();
            foreach (var kind in All.Where(k => k != PitcherFormKind.Sidearm))
            {
                var form = PitcherForms.Load(kind, false) ?? new PitchingForm(); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift;
                var s = rig.SamplePitchingForm(form).Where(x => x.Time > release - 0.12f && x.Time < release + 0.2f).ToList(); int top = Enumerable.Range(0, s.Count).OrderByDescending(i => s[i].ThrowHand.y).First();
                var low = s.Skip(top).FirstOrDefault(x => x.ThrowHand.y < x.ThrowShoulder.y - 0.25f) ?? s.Last(); var d = rig.PitcherFrame.ToForm(low.ThrowHand - s[top].ThrowHand); fall[kind] = Mathf.Atan2(-d.y, Mathf.Abs(d.x)) * Mathf.Rad2Deg;
            }
            string all = string.Join(" / ", fall.Select(k => $"{k.Key} {k.Value:0}度"));
            Assert.That(fall[PitcherFormKind.HighKick], Is.GreaterThan(68f), all);
            Assert.That(fall.Where(k => k.Key != PitcherFormKind.HighKick && k.Key != PitcherFormKind.OverTheTop).Max(k => k.Value), Is.LessThan(fall[PitcherFormKind.HighKick]), all);
        }

        /// <summary>
        /// 「後ろ足が高く跳ね上がる右腕」の投げ終わりで、後ろ足のひざが横へねじれて曲がらない（オーナー指摘 2027-01-02「フィニッシュの右足の曲がり方が変」）。
        /// ひざの曲がる軸と、腰の線とのずれで見る。跳ね上げる所と着いた後に、40度を超えてねじれていた。
        /// </summary>
        [Test]
        public void HighKick_FoldsTheBackLegStraight()
        {
            using var rig = NewRig(); var form = PitcherForms.Load(PitcherFormKind.HighKick, false); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift; int seen = 0;
            foreach (var x in rig.SamplePitchingForm(form).Where(x => x.Time > release + 0.17f && x.Time < release + 0.8f))
            {
                Vector3 thigh = (x.PivotKnee - x.PivotHip).normalized, shin = (x.PivotFoot - x.PivotKnee).normalized; if (Vector3.Angle(thigh, shin) < 30f) continue;
                float twist = Vector3.Angle(Vector3.Cross(thigh, shin), Vector3.ProjectOnPlane(x.PivotHip - x.StrideHip, thigh)); seen++;
                Assert.That(Mathf.Min(twist, 180f - twist), Is.LessThan(30f), $"{x.Time:0.00}秒");
            }
            Assert.That(seen, Is.GreaterThan(10));
        }

        /// <summary>どの投げ方でも、胸が腰に置いていかれない（オーナー指摘 2027-01-01「肩が後ろに入りすぎなのかな？」。「深く沈む速球派」が77度あった）。</summary>
        [Test]
        public void EveryForm_TurnsTheChestWithTheHips([ValueSource(nameof(All))] PitcherFormKind kind)
        {
            using var rig = NewRig(); var form = PitcherForms.Load(kind, false); float release = rig.UsualBallReleaseClipTime + form.ReleaseShift;
            var most = rig.SamplePitchingForm(form).Where(x => x.Time > release - 0.5f && x.Time < release).Max(PitchingFormChecks.ChestBehindHips);
            Assert.That(most, Is.InRange(25f, PitchingFormChecks.ChestBehindLimit), kind.ToString());
        }

        /// <summary>
        /// どの投げ方でも、投げ始めから投げ終わりまで、腰が反ってお尻が突き出ない（オーナー指摘 2027-01-02「お尻がプリッと突き出てて変だ」）。
        /// 「片足で止まって腕を隠す左腕」は、体を起こしても骨盤だけが前へ倒れたままで、78度まで反っていた。
        /// </summary>
        [Test]
        public void EveryForm_KeepsTheHipsUnderTheBack([ValueSource(nameof(All))] PitcherFormKind kind)
        {
            using var rig = NewRig(); float set = PitchingFormChecks.Arch(rig.SamplePitchingForm(new PitchingForm())[0]);
            var worst = rig.SamplePitchingForm(PitcherForms.Load(kind, false)).OrderByDescending(PitchingFormChecks.Arch).First();
            Assert.That(PitchingFormChecks.Arch(worst) - set, Is.LessThan(PitchingFormChecks.ArchLimit), $"{kind} {worst.Time:0.00}秒");
        }

        /// <summary>骨盤だけを前へ倒した形は、点検で見つかる。</summary>
        [Test]
        public void Checks_FindHipsStickingOut()
        {
            using var rig = NewRig(); var form = new PitchingForm(); float release = rig.UsualBallReleaseClipTime;
            foreach (var (t, turn) in new[] { (3.3f, 0f), (3.5f, 65f), (3.8f, 65f), (4.1f, 0f) })
            {
                form.SetKey(PitchingFormPart.Hips, t, new PitchingFormPose { Turn = new Vector3(turn, 0f, 0f) });
                form.SetKey(PitchingFormPart.Waist, t, new PitchingFormPose { Turn = new Vector3(-turn, 0f, 0f) });
            }
            var basis = rig.SamplePitchingForm(new PitchingForm());
            bool Out(PitchingForm f) => PitchingFormChecks.Run(rig.SamplePitchingForm(f), basis, release, release).Any(x => x.Text.Contains("お尻が突き出る"));
            Assert.That(Out(form), Is.True); Assert.That(Out(new PitchingForm()), Is.False);
        }

        /// <summary>胸だけを後ろに残した形は、点検で見つかる。</summary>
        [Test]
        public void Checks_FindAChestLeftBehind()
        {
            using var rig = NewRig(); var form = new PitchingForm(); float release = rig.UsualBallReleaseClipTime;
            foreach (var part in new[] { PitchingFormPart.Waist, PitchingFormPart.Chest })
                foreach (var (t, turn) in new[] { (2.5f, 0f), (2.85f, 22f), (2.9f, 22f), (3.03f, 0f) }) form.SetKey(part, t, new PitchingFormPose { Turn = new Vector3(0f, turn, 0f) });
            var basis = rig.SamplePitchingForm(new PitchingForm());
            bool Left(PitchingForm f) => PitchingFormChecks.Run(rig.SamplePitchingForm(f), basis, release, release).Any(x => x.Text.Contains("胸が腰に置いていかれる"));
            Assert.That(Left(form), Is.True); Assert.That(Left(new PitchingForm()), Is.False);
        }

        /// <summary>直す前の収録は、手が太ももを通り抜け、両腕が重なる（＝上の検査が、本当にその場面を見ている）。</summary>
        [Test]
        public void TheRecording_ItselfFailsThoseChecks()
        {
            using var rig = NewRig();
            var s = rig.SamplePitchingForm(new PitchingForm()).Where(x => x.Time > rig.UsualBallReleaseClipTime && x.Time < rig.UsualBallReleaseClipTime + PitchingFormChecks.FollowWindow).ToList();
            Assert.That(s.Min(PitchingFormChecks.ThrowingHandToThigh), Is.LessThan(0.06f));
            Assert.That(s.Min(PitchingFormChecks.ArmToArm), Is.LessThan(PitchingFormChecks.ArmRoom));
        }

        // ===== 試合の画面 =====

        /// <summary>投げ方が変わると、投手はセットに戻って次の球を最初から投げる。同じ投げ方を渡し直しても何も起きない。</summary>
        [Test]
        public void Changing_TheForm_StartsFromTheSet_AndTheSameFormDoesNothing()
        {
            using var rig = NewRig();
            rig.SetPitcherForm(PitcherFormKind.Usual, false);
            rig.OnPitchWindup(0.45f);
            for (int i = 0; i < 20; i++) rig.Tick(1f / 60f);
            rig.SetPitcherForm(PitcherFormKind.Usual, false);
            Assert.IsFalse(rig.PitcherAwaitsWindup, "同じ投げ方で、投げている途中を切らない");
            rig.SetPitcherForm(PitcherFormKind.Usual, true);
            Assert.IsFalse(rig.PitcherAwaitsWindup, "走者がいても形が同じなら切らない");
            Assert.IsTrue(rig.PitcherFormDiffers(PitcherFormKind.TwoStage, true));
            rig.SetPitcherForm(PitcherFormKind.TwoStage, true);
            Assert.IsTrue(rig.PitcherAwaitsWindup);
            Assert.That(rig.PitcherWindupSeconds, Is.EqualTo(PitcherForms.Load(PitcherFormKind.TwoStage, true).WindupSeconds).Within(1e-4f));
            rig.SetPitcherForm(PitcherFormKind.TwoStage, false);
            Assert.That(rig.PitcherWindupSeconds, Is.GreaterThan(1.9f));
        }

        /// <summary>左投手は、同じ投げ方の鏡写し。</summary>
        [Test]
        public void Lefties_MirrorTheSameForm([ValueSource(nameof(All))] PitcherFormKind kind)
        {
            List<Vector3> Hands(bool left)
            {
                using var rig = NewRig(left);
                rig.SetPitcherForm(kind, false);
                rig.PosePitcherAt(1.76f);
                var frame = rig.PitcherFrame;
                var list = new List<Vector3>();
                foreach (var t in new[] { 2.1f, 2.5f, 2.97f, 3.2f, 3.6f })
                {
                    rig.PosePitcherAt(t);
                    var s = rig.PitcherAnimator;
                    list.Add(frame.ToForm(s.GetBoneTransform(HumanBodyBones.RightHand).position - s.GetBoneTransform(HumanBodyBones.Neck).position));
                }
                return list;
            }
            List<Vector3> r = Hands(false), l = Hands(true);
            for (int i = 0; i < r.Count; i++) Assert.That(Vector3.Distance(r[i], l[i]), Is.LessThan(0.04f), $"{kind} {i}");
        }
    }
}
