using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Match;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 投球フォームの点検。作ったフォームと土台（収録のまま）を同じ物差しで測り、**土台より悪くなった所だけ**を知らせる
    /// ＝収録がもともと持っている癖で警告を出し続けない。目で見て気づきにくい物（足の滑り・1コマの跳び・届かない手足）が対象。
    /// </summary>
    public static class PitchingFormChecks
    {
        public readonly struct Finding
        {
            /// <summary>直した方がよい時刻[収録の秒]。</summary>
            public readonly float Time;
            public readonly string Text;
            public Finding(float time, string text) { Time = time; Text = text; }
        }

        /// <summary>球を離す瞬間の形と、腕の振り。</summary>
        public struct Release
        {
            /// <summary>球を離す高さ（グラウンドから）と、投手板から利き腕側・本塁側へどれだけ出たか[m]。</summary>
            public float Height, Side, Forward;
            /// <summary>肩から手への角度[度]。90＝真上・0＝真横・マイナス＝下手。</summary>
            public float ArmAngle;
            /// <summary>手がいちばん速い瞬間の速さ[m/s]と時刻[収録の秒]。球を離す瞬間の手の速さ[m/s]。</summary>
            public float PeakSpeed, PeakTime, HandSpeed;
        }

        /// <summary>踏み出した足が着く時刻[収録の秒]。</summary>
        public static float LandingTime(IReadOnlyList<PitchingFormSample> s)
        {
            float low = s.Where(x => x.Time > 2.3f && x.Time < DuelStageRig.ReleaseTime + 0.3f).Min(x => x.StrideFoot.y);
            for (int i = 1; i < s.Count; i++)
                if (s[i].Time > 2.3f && s[i].StrideFoot.y < low + 0.03f && Speed(s, i, x => x.StrideFoot) < 0.5f) return s[i].Time;
            return DuelStageRig.ReleaseTime;
        }

        /// <summary>
        /// 球を離した後に、踏み出した足が地面を離れる時刻と、着き直す時刻[収録の秒]。跳ばない投げ方は、どちらも <see cref="float.MaxValue"/>。
        /// </summary>
        public static (float Up, float Down) StrideHop(IReadOnlyList<PitchingFormSample> s)
        {
            float ground = s.Where(x => x.Time > 2.3f && x.Time < DuelStageRig.ReleaseTime + 0.3f).Min(x => x.StrideFoot.y);
            int top = -1;
            for (int i = 0; i < s.Count; i++)
                if (s[i].Time > DuelStageRig.ReleaseTime && s[i].StrideFoot.y > ground + 0.08f) { top = i; break; }
            if (top < 0) return (float.MaxValue, float.MaxValue);
            int up = top, down = top;
            while (up > 0 && s[up - 1].StrideFoot.y > ground + 0.03f) up--;
            while (down < s.Count - 1 && s[down].StrideFoot.y > ground + 0.01f) down++;
            return (s[up].Time, s[down].Time);
        }

        /// <summary>腰の反りの上限[度]（構えたときとの差）。今ある投げ方は、しなる所がいちばん大きくて17〜24度。</summary>
        public const float ArchLimit = 32f;

        /// <summary>腰の反り[度]: 骨盤に対して、背骨が後ろへ倒れている角度（腰の線に直角な面で測る）。構えたときとの差で使う。</summary>
        public static float Arch(PitchingFormSample x)
        {
            var side = (x.PivotHip - x.StrideHip).normalized;
            var pelvis = Vector3.ProjectOnPlane(x.Hips - (x.PivotHip + x.StrideHip) * 0.5f, side);
            var back = Vector3.ProjectOnPlane(x.Neck - x.Hips, side);
            return Vector3.SignedAngle(back, pelvis, side);
        }

        /// <summary>軸足が地面を離れる時刻[収録の秒]。</summary>
        public static float PivotLiftTime(IReadOnlyList<PitchingFormSample> s)
        {
            for (int i = 1; i < s.Count; i++)
                if (Vector3.Distance(s[i].PivotFoot, s[0].PivotFoot) > 0.04f) return s[i - 1].Time;
            return s[s.Count - 1].Time;
        }

        public static Release MeasureRelease(IReadOnlyList<PitchingFormSample> s, float releaseTime, PitchingFormFrame frame, Vector3 rubber)
        {
            var at = PathAt(s, x => x.ThrowHand, releaseTime);
            var hand = frame.ToForm(at - rubber);
            var arm = frame.ToForm(at - PathAt(s, x => x.ThrowShoulder, releaseTime));
            int peak = Enumerable.Range(1, s.Count - 1).OrderByDescending(i => Speed(s, i, x => x.ThrowHand)).First();
            return new Release
            {
                Height = hand.y, Side = hand.x, Forward = hand.z,
                ArmAngle = Mathf.Atan2(arm.y, new Vector2(arm.x, arm.z).magnitude) * Mathf.Rad2Deg,
                PeakSpeed = Speed(s, peak, x => x.ThrowHand), PeakTime = s[peak].Time, HandSpeed = SpeedAt(s, x => x.ThrowHand, releaseTime),
            };
        }

        /// <param name="releaseTime">このフォームが球を離す時刻と、土台が離す時刻[収録の秒]。</param>
        public static List<Finding> Run(IReadOnlyList<PitchingFormSample> form, IReadOnlyList<PitchingFormSample> basis, float releaseTime, float baseReleaseTime)
        {
            var found = new List<Finding>();
            // 手がいちばん速い所から離れた所で球を離すと、球だけが勝手に飛び出して見える
            float whip = Whip(form, releaseTime);
            if (whip < Whip(basis, baseReleaseTime) - 0.15f)
                found.Add(new Finding(releaseTime, $"球を離す瞬間の手が、いちばん速い時の {whip * 100f:0}% の速さしかない"));
            float land = LandingTime(basis), lift = PivotLiftTime(basis);
            // 投げた後に勢いで跳ぶ投げ方は、踏み出した足が地面を離れるまでと、着き直してからを別々に見る
            float strideEnd = Mathf.Min(DuelStageRig.ReleaseTime + 0.4f, StrideHop(form).Up);
            float again = StrideHop(form).Down;

            Slide("軸足", x => x.PivotFoot, basis[0].Time, lift);
            Slide("踏み出した足", x => x.StrideFoot, land, strideEnd);
            if (again < float.MaxValue) Slide("跳んで着き直した足", x => x.StrideFoot, again, again + 0.3f);
            Below("軸足", x => x.PivotFoot);
            Below("踏み出した足", x => x.StrideFoot);
            Reach("投げる手", x => x.Reach.ThrowHand);
            Reach("グラブの手", x => x.Reach.GloveHand);
            Reach("軸足", x => x.Reach.PivotFoot);
            Reach("踏み出した足", x => x.Reach.StrideFoot);
            Jerk("投げる手", x => x.ThrowHand);
            Jerk("投げるひじ", x => x.ThrowElbow);
            Jerk("グラブの手", x => x.GloveHand);
            Jerk("腰", x => x.Hips);
            Jerk("頭", x => x.Head);
            Jerk("軸足のひざ", x => x.PivotKnee);
            Jerk("踏み出す足のひざ", x => x.StrideKnee);
            Near2("投げる手が頭に当たる", x => Vector3.Distance(x.ThrowHand, HeadCenter(x)), 0.17f);
            Near2("投げるひじが頭に当たる", x => Vector3.Distance(x.ThrowElbow, HeadCenter(x)), 0.16f);
            Near2("グラブの手が頭に当たる", x => Vector3.Distance(x.GloveHand, HeadCenter(x)), 0.17f);
            Near2("投げる腕が胴にめり込む", x => SegmentToSegment(x.ThrowElbow, x.ThrowHand, x.Hips, x.Neck), 0.13f);
            Near2("グラブの腕が胴にめり込む", x => SegmentToSegment(x.GloveElbow, x.GloveHand, x.Hips, x.Neck), 0.13f);
            HandsInThigh();
            // 球を離した後、投げた手は前の太ももとグラブの腕のあいだを抜ける。収録のままだとどちらにもめり込むので、
            // ここだけは土台と比べず、決めた幅で見る（何も直していない土台そのものには言わない）
            if (!form.Zip(basis, (a, b) => Vector3.Distance(a.ThrowHand, b.ThrowHand) < 0.001f).All(x => x))
            {
                Through("投げた手が、踏み出した足の太ももを通り抜ける", ThrowingHandToThigh, ThighRoom);
                Through("投げた腕が、グラブの腕を通り抜ける", ArmToArm, ArmRoom);
            }
            var twisted = form.Where(x => x.Time > releaseTime - 0.5f && x.Time < releaseTime).OrderByDescending(ChestBehindHips).FirstOrDefault();
            if (twisted != null && ChestBehindHips(twisted) > ChestBehindLimit) found.Add(new Finding(twisted.Time, $"胸が腰に置いていかれる（ひねりの差 {ChestBehindHips(twisted):0}度）"));
            // 胸だけを起こして骨盤を前へ倒したままにすると、腰が反ってお尻が突き出る（オーナー指摘 2027-01-02）
            var arched = form.OrderByDescending(x => Arch(x)).First();
            if (Arch(arched) - Arch(basis[0]) > ArchLimit) found.Add(new Finding(arched.Time, $"腰が反って、お尻が突き出る（構えより {Arch(arched) - Arch(basis[0]):0}度）"));
            return found.OrderBy(f => f.Time).ToList();

            void Through(string text, Func<PitchingFormSample, float> gap, float room)
            {
                var worst = form.Where(x => x.Time > releaseTime && x.Time < releaseTime + FollowWindow).OrderBy(gap).FirstOrDefault();
                if (worst != null && gap(worst) < room) found.Add(new Finding(worst.Time, $"{text}（芯から {gap(worst) * 100f:0}cm）"));
            }

            // 足上げで太ももとグラブは元から近い＝全体の最小でなく、**同じ時刻の土台**と比べる
            void HandsInThigh()
            {
                PitchingFormSample worst = null;
                float by = 0f;
                foreach (var x in form)
                {
                    bool thrown = x.Time > releaseTime;   // 投げた後は両手が組まれることが無い＝手ごとに測る
                    float gap = HandsToThigh(x, thrown), usual = HandsToThigh(basis[NearestIndex(basis, x.Time)], thrown);
                    if (gap < 0.165f && usual - gap > Mathf.Max(0.03f, by)) { worst = x; by = usual - gap; }
                }
                if (worst != null) found.Add(new Finding(worst.Time, "グラブが、上げた足の太ももにめり込む"));
            }

            void Slide(string name, Func<PitchingFormSample, Vector3> p, float from, float to)
            {
                var (d, t) = Slip(form, p, from, to);
                var (d0, _) = Slip(basis, p, from, to);
                if (d > d0 + 0.02f) found.Add(new Finding(t, $"{name}が着いたまま {d * 100f:0}cm 滑る"));
            }

            void Below(string name, Func<PitchingFormSample, Vector3> p)
            {
                float floor = basis.Min(x => p(x).y);
                var worst = form.OrderBy(x => p(x).y).First();
                if (p(worst).y < floor - 0.02f) found.Add(new Finding(worst.Time, $"{name}が地面に {(floor - p(worst).y) * 100f:0}cm めり込む"));
            }

            void Reach(string name, Func<PitchingFormSample, float> miss)
            {
                var worst = form.OrderByDescending(miss).First();
                if (miss(worst) > 0.02f) found.Add(new Finding(worst.Time, $"{name}が、置きたい所まで {miss(worst) * 100f:0}cm 届かない"));
            }

            void Jerk(string name, Func<PitchingFormSample, Vector3> p)
            {
                var (a, t) = MaxJerk(form, p);
                var (a0, _) = MaxJerk(basis, p);
                if (a > a0 * 1.5f + 0.01f) found.Add(new Finding(t, $"{name}が1コマで急に動く"));
            }

            void Near2(string text, Func<PitchingFormSample, float> gap, float limit)
            {
                var worst = form.OrderBy(gap).First();
                if (gap(worst) < limit && gap(worst) < basis.Min(gap) - 0.01f) found.Add(new Finding(worst.Time, text));
            }
        }

        /// <summary>両手がこれより離れたら、もう組んでいない[m]。</summary>
        private const float HandsApart = 0.25f;

        /// <summary>グラブをはめていない手は、その厚みのぶん太ももに近づける[m]。</summary>
        private const float BareHandSlack = 0.06f;

        /// <summary>
        /// 両手（グラブの厚みの真ん中）から、上げた足の太ももまでの距離[m]。組んでいる間は両手の間も含めて測り、
        /// 割れた後は手ごとに測る（離れた両手の間には何も無い＝すり足で太ももの両側に手がある形を、めり込みと言わない）。
        /// </summary>
        internal static float HandsToThigh(PitchingFormSample x, bool eachHand = false)
        {
            if (!eachHand && Vector3.Distance(x.GloveHand, x.ThrowHand) < HandsApart) return SegmentToSegment(x.GloveHand, x.ThrowHand, x.StrideHip, x.StrideKnee);
            return Mathf.Min(SegmentToSegment(x.GloveHand, x.GloveHand, x.StrideHip, x.StrideKnee),
                SegmentToSegment(x.ThrowHand, x.ThrowHand, x.StrideHip, x.StrideKnee) + BareHandSlack);
        }

        /// <summary>球を離した後に見る長さ[収録の秒]と、あけておく幅[m]（骨の芯から芯。太もも・前腕の太さの分）。</summary>
        internal const float FollowWindow = 0.45f, ThighRoom = 0.09f, ArmRoom = 0.08f;

        /// <summary>胸と腰のひねりの差の上限[度]。これを超えて胸が後ろに残ると、しなった手が背中の向こうへ突き出て「肩が後ろに入りすぎ」に見える（オーナー指摘 2027-01-01）。</summary>
        internal const float ChestBehindLimit = 60f;

        /// <summary>胸が腰より何度後ろに残っているか（両肩の線と両方の股関節の線を、体の縦の軸から見た差）。</summary>
        internal static float ChestBehindHips(PitchingFormSample x)
        {
            var up = (x.Neck - x.Hips).normalized; Vector3 hips = Vector3.ProjectOnPlane(x.PivotHip - x.StrideHip, up), chest = Vector3.ProjectOnPlane(x.ThrowShoulder - x.GloveShoulder, up);
            return Vector3.Angle(hips, chest);
        }

        /// <summary>投げる腕のひじから指の付け根の先までと、踏み出した足の太ももの近さ[m]。</summary>
        internal static float ThrowingHandToThigh(PitchingFormSample x) => SegmentToSegment(x.ThrowElbow, Beyond(x.ThrowElbow, x.ThrowHand, 0.09f), x.StrideHip, x.StrideKnee);

        /// <summary>投げる腕のひじから先と、グラブの腕のひじから先（グラブの厚みまで）の近さ[m]。</summary>
        internal static float ArmToArm(PitchingFormSample x)
            => SegmentToSegment(x.ThrowElbow, Beyond(x.ThrowElbow, x.ThrowHand, 0.09f), x.GloveElbow, Beyond(x.GloveElbow, x.GloveHand, 0.18f));

        private static Vector3 Beyond(Vector3 elbow, Vector3 hand, float more) => hand + (hand - elbow).normalized * more;

        private static int NearestIndex(IReadOnlyList<PitchingFormSample> s, float t)
        {
            int i = 0;
            while (i < s.Count - 1 && Mathf.Abs(s[i + 1].Time - t) <= Mathf.Abs(s[i].Time - t)) i++;
            return i;
        }

        /// <summary>頭の骨は首の付け根寄りにある＝頭の中心はその少し上。</summary>
        private static Vector3 HeadCenter(PitchingFormSample x) => x.Head + (x.Head - x.Neck).normalized * 0.10f;

        /// <summary>
        /// 点の通り道の、この時刻の場所。測ったコマの間はなめらかな曲線でつなぐ
        /// （振っている手は1コマで30cm以上動くので、近いコマで代えると球を離す所がずれる）。
        /// </summary>
        public static Vector3 PathAt(IReadOnlyList<PitchingFormSample> s, Func<PitchingFormSample, Vector3> p, float t)
        {
            int i = 0;
            while (i < s.Count - 2 && s[i + 1].Time <= t) i++;
            float u = Mathf.Clamp01((t - s[i].Time) / Mathf.Max(1e-5f, s[i + 1].Time - s[i].Time));
            Vector3 a = p(s[Mathf.Max(0, i - 1)]), b = p(s[i]), c = p(s[i + 1]), d = p(s[Mathf.Min(s.Count - 1, i + 2)]);
            return 0.5f * (2f * b + (c - a) * u + (2f * a - 5f * b + 4f * c - d) * (u * u) + (3f * b - a - 3f * c + d) * (u * u * u));
        }

        /// <summary>実際の速さ[m/s]（テンポ込み）。</summary>
        private static float Speed(IReadOnlyList<PitchingFormSample> s, int i, Func<PitchingFormSample, Vector3> p)
            => Vector3.Distance(p(s[i]), p(s[i - 1])) / Mathf.Max(1e-4f, s[i].Real - s[i - 1].Real);

        private static float SpeedAt(IReadOnlyList<PitchingFormSample> s, Func<PitchingFormSample, Vector3> p, float t)
        {
            int i = 1;
            while (i < s.Count - 1 && s[i].Time < t) i++;
            return Speed(s, i, p);
        }

        /// <summary>球を離す瞬間の手の速さが、腕の振りでいちばん速い時の何割か。</summary>
        private static float Whip(IReadOnlyList<PitchingFormSample> s, float releaseTime)
            => SpeedAt(s, x => x.ThrowHand, releaseTime) / Mathf.Max(0.1f, Enumerable.Range(1, s.Count - 1).Max(i => Speed(s, i, x => x.ThrowHand)));

        /// <summary>着いている間に、着いた所から水平にいちばん離れた距離と時刻。</summary>
        private static (float Meters, float Time) Slip(IReadOnlyList<PitchingFormSample> s, Func<PitchingFormSample, Vector3> p, float from, float to)
        {
            Vector3? start = null; float worst = 0f, at = from;
            foreach (var x in s)
            {
                if (x.Time < from - 1e-4f || x.Time > to + 1e-4f) continue;
                start ??= p(x);
                var d = p(x) - start.Value; d.y = 0f;
                if (d.magnitude > worst) { worst = d.magnitude; at = x.Time; }
            }
            return (worst, at);
        }

        /// <summary>1コマの速さの変わり方（行き先の2階の差）の最大と、その時刻。</summary>
        private static (float Meters, float Time) MaxJerk(IReadOnlyList<PitchingFormSample> s, Func<PitchingFormSample, Vector3> p)
        {
            float worst = 0f, at = 0f;
            for (int i = 1; i < s.Count - 1; i++)
            {
                float a = (p(s[i + 1]) - 2f * p(s[i]) + p(s[i - 1])).magnitude;
                if (a > worst) { worst = a; at = s[i].Time; }
            }
            return (worst, at);
        }

        /// <summary>線分どうしの最短距離（両端と、互いへの垂線を細かく見れば腕と胴の太さに対して十分）。</summary>
        internal static float SegmentToSegment(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1)
        {
            float best = float.MaxValue;
            for (int i = 0; i <= 8; i++)
            {
                var p = Vector3.Lerp(a0, a1, i / 8f);
                var d = b1 - b0;
                float u = d.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - b0, d) / d.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector3.Distance(p, b0 + d * u));
            }
            return best;
        }
    }
}
