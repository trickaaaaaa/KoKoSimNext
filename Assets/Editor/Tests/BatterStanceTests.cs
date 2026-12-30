using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打者の構えの種類（design-18 §4.5-㊼）。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// 振り出しから後が変わらないことは、ふつうの構えの打者を先に録っておき、同じ球を見せて比べる（リグは同時に1体だけ）。
    /// </summary>
    public class BatterStanceTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps, Flight = 0.47f;
        private DuelStageRig _rig;

        private static readonly BatterStanceKind[] Shaped = System.Enum.GetValues(typeof(BatterStanceKind)).Cast<BatterStanceKind>().Where(k => k != BatterStanceKind.Standard).ToArray();
        private static readonly BatterHabitKind[] Habits = { BatterHabitKind.Waggle, BatterHabitKind.DigIn, BatterHabitKind.PlateTap };

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private DuelStageRig AtHead(BatterStanceKind kind, bool left)
        {
            DisposeRig(); var rig = _rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(64, 48); rig.SetHandedness(left, false); rig.Stance = kind;
            for (int i = 0; i < 12; i++) rig.Tick(Pose);
            rig.ResetForNewPlateAppearance(); rig.Tick(Pose); rig.Tick(Pose);
            return rig;
        }

        /// <summary>打者の骨とバット。場所は（本塁側, 上, 投手側）で、左打者も同じ向きに写してある。</summary>
        private struct Shot
        {
            public Vector3 Head, Neck, RearShoulder, Hips, LeadToe, RearToe, LeadAnkle, LeadKnee, Tip, Knob, Axis, Face, LeadHand, RearHand, LeadElbow, RearElbow, LeadGrip, RearGrip;
            public float Clip, Contact, T, Gap; public bool OnSwing;
            public Vector3 Grip => Vector3.Lerp(LeadGrip, RearGrip, 0.5f);
            public float FurthestFrom(Shot o) => new[] { (Head, o.Head), (Hips, o.Hips), (LeadToe, o.LeadToe), (RearToe, o.RearToe), (LeadKnee, o.LeadKnee), (Tip, o.Tip), (Knob, o.Knob), (LeadHand, o.LeadHand), (RearHand, o.RearHand), (LeadElbow, o.LeadElbow), (RearElbow, o.RearElbow) }.Max(p => Vector3.Distance(p.Item1, p.Item2));
        }

        private static Shot Look(DuelStageRig rig, bool left)
        {
            var an = rig.BatterAnimatorForTest; var root = rig.BatterRootForTest; var bat = rig.BatTransformForTest; float h = rig.BatHalfLengthForTest, s = left ? -1f : 1f;
            Vector3 P(Vector3 w) { var l = root.InverseTransformPoint(w); l.x *= s; return l; }
            Vector3 J(HumanBodyBones b) => P(an.GetBoneTransform(b).position);
            var clip = rig.BatterClipForTest; var face = rig.BatterFaceForTest; face.x *= s;
            var shot = new Shot
            {
                Head = J(HumanBodyBones.Head), Neck = J(HumanBodyBones.Neck), RearShoulder = J(HumanBodyBones.RightUpperArm), Hips = J(HumanBodyBones.Hips), LeadToe = J(HumanBodyBones.LeftToes), RearToe = J(HumanBodyBones.RightToes),
                LeadAnkle = J(HumanBodyBones.LeftFoot), LeadKnee = J(HumanBodyBones.LeftLowerLeg), Tip = P(bat.position + bat.up * h), Knob = P(bat.position - bat.up * h), Face = face,
                LeadHand = J(HumanBodyBones.LeftHand), RearHand = J(HumanBodyBones.RightHand), LeadElbow = J(HumanBodyBones.LeftLowerArm), RearElbow = J(HumanBodyBones.RightLowerArm),
                LeadGrip = Vector3.Lerp(J(HumanBodyBones.LeftHand), J(HumanBodyBones.LeftMiddleProximal), 0.8f), RearGrip = Vector3.Lerp(J(HumanBodyBones.RightHand), J(HumanBodyBones.RightMiddleProximal), 0.8f),
                Clip = clip.Time, OnSwing = clip.OnSwingClip, Contact = rig.SwingForTest.Contact,
            };
            shot.Axis = (shot.Tip - shot.Knob).normalized;
            return shot;
        }

        private static float ToSegment(Vector3 p, Vector3 a, Vector3 b) { var d = b - a; return Vector3.Distance(p, a + d * Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude)); }

        // ---- 形 ----

        /// <summary>どの構えも、手がバットを握り、投手を見て、後ろの足は同じ場所に立っている。</summary>
        [Test]
        public void EveryStance_HoldsTheBat_LooksAtThePitcher_AndKeepsTheRearFoot([ValueSource(nameof(Shaped))] BatterStanceKind kind, [Values(false, true)] bool left)
        {
            const int loop = 55;   // 構えの収録の1周ぶん
            var plain = AtHead(BatterStanceKind.Standard, left); var stills = new List<Shot>(); for (int i = 0; i < loop; i++) { stills.Add(Look(plain, left)); plain.Tick(Pose); }
            var rig = AtHead(kind, left); var gap = new BatHelmetGap(rig);
            for (int i = 0; i < loop; i++)
            {
                var s = Look(rig, left); var still = stills[i];
                Assert.That(ToSegment(s.LeadGrip, s.Knob, s.Tip), Is.LessThan(0.03f), "下の手がバットから離れた"); Assert.That(ToSegment(s.RearGrip, s.Knob, s.Tip), Is.LessThan(0.03f), "上の手がバットから離れた");
                Assert.That(Vector3.Angle(s.Face, still.Face), Is.LessThan(8f), "投手から目を離した");
                Assert.That(Vector3.Distance(s.RearToe, still.RearToe), Is.LessThan(0.002f), "後ろの足（軸足）が動いた");
                Assert.That(s.LeadToe.y, Is.InRange(-0.01f, 0.05f), "前の足が地面から離れた");
                Assert.That(gap.Metres(), Is.GreaterThan(0.03f), "バットがヘルメットに近すぎる");
                // 前腕とバットが一直線に近いと、手がバットの周りをくるっと回る
                Assert.That(Vector3.Angle(s.LeadHand - s.LeadElbow, s.Axis), Is.GreaterThan(25f), "前の腕とバットが一直線"); Assert.That(Vector3.Angle(s.RearHand - s.RearElbow, s.Axis), Is.InRange(25f, 155f), "後ろの腕とバットが一直線");
                rig.Tick(Pose);
            }
        }

        /// <summary>それぞれの構えの特徴が出ている（ふつうの構えとの差で見る）。</summary>
        [Test]
        public void EachStance_ShowsItsOwnShape([Values(false, true)] bool left)
        {
            var b = Look(AtHead(BatterStanceKind.Standard, left), left);
            Shot S(BatterStanceKind k) => Look(AtHead(k, left), left);
            var over = S(BatterStanceKind.PointOverHead); Assert.That(over.Axis.z, Is.GreaterThan(0.75f), "バットの先が投手へ向く（頭の上）"); Assert.That(over.Grip.y, Is.GreaterThan(over.Neck.y + 0.08f), "手は顔の高さ");
            var front = S(BatterStanceKind.PointInFront); Assert.That(front.Axis.z, Is.GreaterThan(0.70f), "バットの先が投手へ向く（体の前）"); Assert.That(front.Grip.y, Is.LessThan(front.Neck.y + 0.03f), "手は胸の高さ");
            var open = S(BatterStanceKind.Open); Assert.That(open.LeadToe.x, Is.LessThan(b.LeadToe.x - 0.25f), "前の足を外へ引く");
            var closed = S(BatterStanceKind.Closed); Assert.That(closed.LeadToe.x, Is.GreaterThan(b.LeadToe.x + 0.12f), "前の足を本塁側へ出す"); Assert.That(closed.RearShoulder.x, Is.LessThan(b.RearShoulder.x - 0.04f), "背中を投手へ見せる");
            var carry = S(BatterStanceKind.OnShoulder); Assert.That(ToSegment(carry.RearShoulder, carry.Knob, carry.Tip), Is.LessThan(0.17f), "バットが後ろの肩に乗る"); Assert.That(carry.Axis.y, Is.InRange(0.05f, 0.35f), "バットは水平に近い");
            foreach (var elbow in new[] { carry.LeadElbow, carry.RearElbow }) Assert.That(elbow.y, Is.LessThan(carry.RearShoulder.y - 0.15f), "脇を締めて、ひじを下ろす");
            Assert.That(carry.Tip.x, Is.LessThan(carry.Neck.x - 0.15f), "バットの先は背中の側");
            var kan = S(BatterStanceKind.Kannushi); Assert.That(Mathf.Atan2(kan.Axis.x, kan.Axis.y) * Mathf.Rad2Deg, Is.InRange(18f, 42f), "バットを立てて、本塁の側へ傾ける"); Assert.That(kan.Grip.x, Is.GreaterThan(kan.Neck.x + 0.35f), "体の前へ出す"); Assert.That(kan.Grip.y, Is.LessThan(kan.Neck.y - 0.15f), "手は胸から下");
            var high = S(BatterStanceKind.HighHands); Assert.That(high.Tip.y, Is.GreaterThan(b.Tip.y + 0.15f), "バットを高く立てる");
            var low = S(BatterStanceKind.Crouch); Assert.That(low.Head.y, Is.LessThan(b.Head.y - 0.12f), "低く構える");
            var tip = S(BatterStanceKind.TipToe); Assert.That(tip.LeadToe.z - tip.RearToe.z, Is.LessThan(b.LeadToe.z - b.RearToe.z - 0.2f), "足をそろえ気味"); Assert.That(tip.LeadAnkle.y, Is.GreaterThan(b.LeadAnkle.y + 0.03f), "前のかかとが上がる");
            var wide = S(BatterStanceKind.KneesOut); Assert.That(wide.LeadKnee.z, Is.GreaterThan(b.LeadKnee.z + 0.05f), "前ひざを外へ割る"); Assert.That(wide.Hips.y, Is.LessThan(b.Hips.y - 0.04f), "腰を落とす");
        }

        /// <summary>神主打法だけは、構えている間バットがゆらゆら揺れる（オーナー依頼 2026-12-30）。速く振れたり、止まったりしない。</summary>
        [Test]
        public void Kannushi_SwaysTheBat_AndTheOthersStandStill([ValueSource(nameof(Shaped))] BatterStanceKind kind)
        {
            var rig = AtHead(kind, false); var log = new List<Shot>(); for (int i = 0; i < Mathf.RoundToInt(5.2f / Pose); i++) { log.Add(Look(rig, false)); rig.Tick(Pose); }
            float Tilt(Shot s) => Mathf.Atan2(s.Axis.x, s.Axis.y) * Mathf.Rad2Deg;
            float swing = log.Max(Tilt) - log.Min(Tilt), fastest = 0f; for (int i = 1; i < log.Count; i++) fastest = Mathf.Max(fastest, Vector3.Angle(log[i].Axis, log[i - 1].Axis) / Pose);
            TestContext.WriteLine($"{kind} 揺れ {swing:F1}度 速さ {fastest:F0}度/秒");
            if (kind != BatterStanceKind.Kannushi) { Assert.That(swing, Is.LessThan(2f)); return; }
            Assert.That(swing, Is.InRange(12f, 22f), "揺れの大きさ"); Assert.That(fastest, Is.LessThan(32f), "ゆらゆらでなく、振っている");
            int turns = 0; for (int i = 5; i < log.Count - 5; i++) if ((Tilt(log[i]) - Tilt(log[i - 5])) * (Tilt(log[i + 5]) - Tilt(log[i])) < 0f && (Tilt(log[i - 1]) - Tilt(log[i - 6 < 0 ? 0 : i - 6])) * (Tilt(log[i + 4]) - Tilt(log[i - 1])) >= 0f) turns++;
            Assert.That(turns, Is.InRange(3, 5), "5秒で2往復ほど");
        }

        // ---- つながり ----

        /// <summary>
        /// トップへの入り方は構えごとに違うが、当たる瞬間は、ふつうの構えの打者と同じ姿勢になる＝当たる場所は変わらない。
        /// そこまでと、構えへ戻る間に、バットが頭に当たらず、手がバットから離れず、着いた足が滑らず、急に跳ばない。
        /// </summary>
        [Test]
        public void EveryStance_MeetsTheBallTheSame([ValueSource(nameof(Shaped))] BatterStanceKind kind, [Values(DuelPitchOutcome.Take, DuelPitchOutcome.SwingMiss)] DuelPitchOutcome outcome)
        {
            bool left = ((int)kind & 1) == 0;
            var plain = PitchTo(BatterStanceKind.Standard, left, outcome); var mine = PitchTo(kind, left, outcome); int same = 0; float worst = 0f, plainWorst = 0f;
            for (int i = 0; i < mine.Count; i++)
            {
                var m = mine[i]; var p = plain[i]; string at = $"{kind} t={m.T:F2}（収録 {m.Clip:F2}）";
                if (outcome != DuelPitchOutcome.Take && m.OnSwing && Mathf.Abs(m.Clip - m.Contact) < 0.02f) { same++; Assert.That(m.FurthestFrom(p), Is.LessThan(0.002f), "当たる瞬間がふつうの構えと違う " + at); }
                if (m.OnSwing && m.Clip < m.Contact) { Assert.That(ToSegment(m.LeadGrip, m.Knob, m.Tip), Is.LessThan(0.03f), "下の手がバットから離れた " + at); Assert.That(Vector3.Dot(m.LeadHand - m.Knob, m.Axis), Is.LessThan(0.15f), "手がバットの上を滑った " + at); }
                Assert.That(m.Gap, Is.GreaterThan(Mathf.Min(0.01f, p.Gap - 0.001f)), "バットがヘルメットに当たる " + at);
                if (i < 2) continue;
                worst = Mathf.Max(worst, Jerk(mine, i)); plainWorst = Mathf.Max(plainWorst, Jerk(plain, i));
                Assert.That(Slip(mine, i), Is.LessThan(Slip(plain, i) + 0.04f), "着いた前足が滑った " + at);
            }
            if (outcome != DuelPitchOutcome.Take) Assert.That(same, Is.GreaterThanOrEqualTo(1), "前提: 当たる瞬間が録れている");
            Assert.That(mine[^1].FurthestFrom(plain[^1]), Is.GreaterThan(0.05f), "前提: 構えへ戻ったら、また自分の形になる");
            TestContext.WriteLine($"{kind} 急な動き {worst:F3}m（ふつう {plainWorst:F3}m）");
            Assert.That(worst, Is.LessThan(plainWorst + 0.025f), "ふつうの構えより急に動いた");
        }

        private List<Shot> PitchTo(BatterStanceKind kind, bool left, DuelPitchOutcome outcome, BatterLoadKind? load = null)
        {
            var rig = AtHead(kind, left); if (load is { } forced) rig.Load = forced; var gap = new BatHelmetGap(rig); var log = new List<Shot>(); bool released = false; float x = left ? -0.05f : 0.05f;
            rig.OnPitchWindup(Flight);
            for (float t = -DuelStageRig.WindupSeconds; t < 3.2f;)
            {
                if (!released && t >= -1e-4f) { released = true; rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(x, 0.75f, x, 0.75f, Flight, 0.4f, 0.1f, 135f)); }
                rig.Tick(Pose); t += Pose; var s = Look(rig, left); s.T = t; s.Gap = gap.Metres(); log.Add(s);
            }
            return log;
        }

        /// <summary>前後のコマから見た、急な動き[m]。</summary>
        private static float Jerk(List<Shot> l, int i)
        {
            float J(System.Func<Shot, Vector3> f) => (f(l[i]) - 2f * f(l[i - 1]) + f(l[i - 2])).magnitude;
            return new[] { J(x => x.Tip) / 3f, J(x => x.Head), J(x => x.LeadHand), J(x => x.RearHand), J(x => x.LeadElbow), J(x => x.RearElbow) }.Max();
        }

        private static float Slip(List<Shot> l, int i) => l[i].LeadToe.y < 0.035f && l[i - 1].LeadToe.y < 0.035f ? new Vector2(l[i].LeadToe.x - l[i - 1].LeadToe.x, l[i].LeadToe.z - l[i - 1].LeadToe.z).magnitude : 0f;

        /// <summary>足を上げるときの手とバットの動きが、種類ごとに違う（旧は全員同じ。オーナー指摘 2026-12-30）。ふつうの構えから始めて比べる。</summary>
        [Test]
        public void EachLoad_MovesTheHandsAndTheBatItsOwnWay([Values(false, true)] bool left)
        {
            List<Shot> Up(BatterLoadKind k) => PitchTo(BatterStanceKind.Standard, left, DuelPitchOutcome.Take, k).Where(s => s.OnSwing && s.Clip < 0.93f).ToList();
            float Elev(Shot s) => Mathf.Asin(s.Axis.y) * Mathf.Rad2Deg; float Top(List<Shot> l) => l.Where(s => s.Clip > 0.72f).Average(s => s.Grip.y); float TopElev(List<Shot> l) => l.Where(s => s.Clip > 0.72f).Average(Elev);
            var plain = Up(BatterLoadKind.Standard); Assert.That(TopElev(plain), Is.InRange(36f, 46f), "前提: いまの動き");
            var hitch = Up(BatterLoadKind.Hitch); Assert.That(hitch.Min(s => s.Grip.y), Is.LessThan(plain.Min(s => s.Grip.y) - 0.09f), "手を一度下げる"); Assert.That(Top(hitch), Is.EqualTo(Top(plain)).Within(0.03f), "そこから引き上げる");
            var quiet = Up(BatterLoadKind.Quiet); Assert.That(quiet.Min(Elev), Is.GreaterThan(55f), "バットを立てたまま");
            var lift = Up(BatterLoadKind.HighLift); Assert.That(Top(lift), Is.GreaterThan(Top(plain) + 0.10f), "手を高く振りかぶる");
            var loop = Up(BatterLoadKind.Loop); Assert.That(loop.Max(s => s.Axis.x), Is.GreaterThan(plain.Max(s => s.Axis.x) + 0.30f), "先が本塁の側へ回る");
            var wrap = Up(BatterLoadKind.Wrap); Assert.That(TopElev(wrap), Is.LessThan(30f), "バットを寝かせる"); Assert.That(wrap.Min(s => s.Axis.x), Is.LessThan(-0.55f), "先が頭の後ろへ入る");
        }

        /// <summary>動きは構えとセット。5種類の新しい動きは、どれも2つの構えが使う。</summary>
        [Test]
        public void EveryLoadIsPairedWithAStance()
        {
            Assert.That(BatterStances.LoadOf(BatterStanceKind.Standard), Is.EqualTo(BatterLoadKind.Standard));
            foreach (BatterLoadKind k in System.Enum.GetValues(typeof(BatterLoadKind))) if (k != BatterLoadKind.Standard) Assert.That(Shaped.Count(s => BatterStances.LoadOf(s) == k), Is.EqualTo(2), k.ToString());
        }

        /// <summary>構え直すしぐさは、自分の構えから始まってそこへ戻る。途中でバットが頭に当たらず、手もひじも跳ばない。</summary>
        [Test]
        public void Habits_WorkFromEveryStance([ValueSource(nameof(Shaped))] BatterStanceKind kind, [ValueSource(nameof(Habits))] BatterHabitKind habit)
        {
            var rig = AtHead(kind, false); var gap = new BatHelmetGap(rig); var before = Look(rig, false); rig.StartBatterHabit(habit, 1.1f); var log = new List<Shot>(); int n = Mathf.CeilToInt((DuelStageRig.BatterHabitSeconds(habit) + 0.2f) / Pose);
            for (int i = 0; i < n; i++)
            {
                rig.Tick(Pose); var s = Look(rig, false); log.Add(s); string at = $"{kind} {habit} t={(i + 1) * Pose:F2}";
                Assert.That(gap.Metres(), Is.GreaterThan(0.03f), "バットがヘルメットに当たる " + at);
                Assert.That(ToSegment(s.LeadGrip, s.Knob, s.Tip), Is.LessThan(0.05f), "下の手がバットから離れた " + at); Assert.That(ToSegment(s.RearGrip, s.Knob, s.Tip), Is.LessThan(0.05f), "上の手がバットから離れた " + at);
                Assert.That(Vector3.Distance(s.LeadToe, before.LeadToe), Is.LessThan(0.02f), "前の足が滑った " + at);
                if (i < 2) continue;
                float J(System.Func<Shot, Vector3> f) => (f(log[i]) - 2f * f(log[i - 1]) + f(log[i - 2])).magnitude;
                Assert.That(Mathf.Max(J(x => x.Tip) / 3f, J(x => x.Head)), Is.LessThan(0.035f), "バットか頭が跳んだ " + at); Assert.That(new[] { J(x => x.LeadHand), J(x => x.RearHand), J(x => x.LeadElbow), J(x => x.RearElbow), J(x => x.LeadKnee) }.Max(), Is.LessThan(0.08f), "腕かひざが跳んだ " + at);
            }
            Assert.That(log[^1].FurthestFrom(before), Is.LessThan(kind == BatterStanceKind.Kannushi ? 0.35f : 0.07f), "自分の構えへ戻っていない（構えの揺れが4cmほど、神主打法はバットの先が30cmほどある）");
        }

        /// <summary>バントの構えは、どの打者も同じ（構えの形を持ち込まない）。</summary>
        [Test]
        public void Bunting_DropsTheStance([ValueSource(nameof(Shaped))] BatterStanceKind kind)
        {
            Shot[] StandThenBunt(BatterStanceKind k)
            {
                var rig = AtHead(k, false); var stand = Look(rig, false); rig.PrepareBatterBunt(true); for (int i = 0; i < Mathf.RoundToInt(1.2f / Pose); i++) rig.Tick(Pose);
                return new[] { stand, Look(rig, false) };
            }
            var plain = StandThenBunt(BatterStanceKind.Standard); var mine = StandThenBunt(kind);
            Assert.That(mine[0].FurthestFrom(plain[0]), Is.GreaterThan(0.05f), "前提: 構えは違う"); Assert.That(mine[1].FurthestFrom(plain[1]), Is.LessThan(0.002f), "バントの構えが違う");
        }

        // ---- 決め方 ----

        private static string Name(int i) => "打者" + (char)('あ' + i % 40) + (char)('ア' + i / 40 % 40) + (char)('一' + i / 1600);

        /// <summary>構えは名前から決まり、変わらない。ふつうの構えは5人に1人ほど、がに股は100人に1〜2人、ほかの9種類は同じくらい（オーナー決定 2026-12-30）。</summary>
        [Test]
        public void Stance_BelongsToTheBatter_AndKneesOutIsRare()
        {
            const int n = 8000; var kinds = Enumerable.Range(0, n).Select(i => BatterStances.For(Name(i))).ToList(); float Share(BatterStanceKind k) => kinds.Count(x => x == k) / (float)n;
            for (int i = 0; i < n; i += 97) Assert.That(BatterStances.For(Name(i)), Is.EqualTo(kinds[i]));
            Assert.That(Share(BatterStanceKind.Standard), Is.InRange(0.18f, 0.22f)); Assert.That(Share(BatterStanceKind.KneesOut), Is.InRange(0.009f, 0.021f));
            foreach (var k in Shaped.Where(k => k != BatterStanceKind.KneesOut)) Assert.That(Share(k), Is.InRange(0.074f, 0.101f), k.ToString());
            Assert.That(BatterStances.For(null), Is.EqualTo(BatterStanceKind.Standard)); Assert.That(BatterStances.For(""), Is.EqualTo(BatterStanceKind.Standard));
        }

        /// <summary>構えと、構え直す癖は、同じ名前から決めるが、組み合わせは偏らない。</summary>
        [Test]
        public void Stance_DoesNotFixTheHabit()
        {
            var pairs = Enumerable.Range(0, 8000).Select(Name).Select(x => { var p = new BatterHabitPlan(); p.SetBatter(x, 1); return (Stance: BatterStances.For(x), p.Kind); }).ToList();
            foreach (var k in Shaped.Where(k => k != BatterStanceKind.KneesOut)) foreach (var h in Habits)
            {
                var of = pairs.Where(x => x.Stance == k).ToList(); Assert.That(of.Count(x => x.Kind == h) / (float)of.Count, Is.InRange(0.25f, 0.42f), $"{k} と {h}");
            }
        }

        /// <summary>ヘルメットの頂点から、その位置のバットの太さを引いたすき間[m]。</summary>
        private sealed class BatHelmetGap
        {
            private const int Bins = 60;
            private readonly Transform _bat; private readonly (Transform T, Vector3[] V)[] _shell; private readonly float[] _radius = new float[Bins]; private readonly float _lo, _hi;

            public BatHelmetGap(DuelStageRig rig)
            {
                var (bat, helmet) = rig.BatAndHelmetForTest; _bat = bat;
                var all = bat.GetComponentsInChildren<MeshFilter>().SelectMany(f => f.sharedMesh.vertices.Select(v => ToBat(f.transform.TransformPoint(v)))).ToArray();
                _lo = all.Min(v => v.y); _hi = all.Max(v => v.y);
                foreach (var v in all) _radius[Bin(v.y)] = Mathf.Max(_radius[Bin(v.y)], new Vector2(v.x, v.z).magnitude);
                for (int i = 1; i < Bins; i++) if (_radius[i] <= 0f) _radius[i] = _radius[i - 1];
                _shell = helmet.GetComponentsInChildren<MeshFilter>().Select(f => (f.transform, f.sharedMesh.vertices.Where((_, i) => i % 3 == 0).ToArray())).ToArray();
                Assert.That(all.Length, Is.GreaterThan(20), "前提: バットの形がある"); Assert.That(_shell.Length, Is.GreaterThan(0), "前提: ヘルメットの形がある");
            }

            private Vector3 ToBat(Vector3 world) => Quaternion.Inverse(_bat.rotation) * (world - _bat.position);
            private int Bin(float y) => Mathf.Clamp((int)((y - _lo) / (_hi - _lo) * Bins), 0, Bins - 1);

            public float Metres()
            {
                float best = 9f;
                foreach (var (t, vs) in _shell) { var m = Matrix4x4.TRS(_bat.position, _bat.rotation, Vector3.one).inverse * t.localToWorldMatrix; foreach (var v in vs) { var p = m.MultiplyPoint3x4(v); if (p.y >= _lo && p.y <= _hi) best = Mathf.Min(best, new Vector2(p.x, p.z).magnitude - _radius[Bin(p.y)]); } }
                return best;
            }
        }
    }
}
