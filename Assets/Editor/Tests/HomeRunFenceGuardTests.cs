using System.Collections.Generic;
using System.Text;
using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 本塁打を見送る外野手の体（人型の全ての骨）が、描いたフェンスの面の内側にあること（issue #2451・#771 の再発の見張り）。
    /// 実試合の本塁打を左・中・右ぶん流し、毎コマ全ての骨から面までの余白を測る。
    /// 描いた面と判定の FenceR が一致していること（原因＝描いたフェンスのずれ）も同じ球場で確かめる。
    /// 素体・装備が無い端末ではリグが組めないので Ignore（＝この端末では測れない）。
    /// </summary>
    public class HomeRunFenceGuardTests
    {
        /// <summary>骨がこれより面へ近づいたら赤。engine の移動先は面の1.0m手前＋手足の張り出しで、実測の最小は約0.5m。</summary>
        private const float MinClearanceM = 0.2f;

        [TestCase("standard_01")]
        [TestCase("municipal_small_01")]
        [TestCase("akita_final")]
        public void HomeRunWatchers_BonesStayInsideTheFence(string stadiumId)
        {
            var st = HomeRunFenceProbe.FindStadium(stadiumId);
            Assert.NotNull(st, "前提: 球場がある");
            var plays = HomeRunFenceProbe.CollectHomeRuns(st, 12, 1, 6);
            Assert.That(plays.Count, Is.GreaterThanOrEqualTo(4), "前提: 本塁打が拾えた");
            var rig = HomeRunFenceProbe.NewRigFor(st);
            if (rig == null) Assert.Ignore("この端末ではリグが組めない");
            var bad = new StringBuilder();
            var seen = new HashSet<string>();
            try
            {
                foreach (var (seed, pa, play) in plays)
                {
                    var row = HomeRunFenceProbe.Measure(rig, play, seed, pa);
                    seen.Add(row.Pos);
                    if (row.MinClear < MinClearanceM)
                        bad.AppendLine($"seed={seed} pa={pa} {row.Pos} の {row.Bone} が面の {row.MinClear:F2}m（t={row.At:F2} {row.Stage}）");
                }
            }
            finally { rig.Dispose(); }
            Assert.That(seen.Count, Is.GreaterThanOrEqualTo(2), "前提: 複数の方向を流した");
            Assert.That(bad.Length, Is.EqualTo(0), "フェンスの面へ入った（または寄りすぎた）外野手:\n" + bad);
        }

        [TestCase("standard_01")]
        [TestCase("pref_large_01")]
        [TestCase("akita_final")]
        public void DrawnFenceSurface_MatchesTheJudgedFence(string stadiumId)
        {
            var st = HomeRunFenceProbe.FindStadium(stadiumId);
            Assert.NotNull(st, "前提: 球場がある");
            var rig = HomeRunFenceProbe.NewRigFor(st);
            if (rig == null) Assert.Ignore("この端末ではリグが組めない");
            try
            {
                foreach (var deg in new[] { -40f, -20f, 0f, 20f, 40f })
                {
                    float th = deg * UnityEngine.Mathf.Deg2Rad;
                    float fr = rig.FenceRadiusForCapture(th);
                    float r = rig.StadiumSurfaceRadius(th, 1.0f);
                    Assert.That(r, Is.GreaterThan(0f), $"{deg}° の高さ1mでフェンスの面に当たらない");
                    Assert.That(r, Is.GreaterThan(fr - 0.3f), $"{deg}°: 描いた面 {r:F2}m が判定のフェンス {fr:F2}m より手前にある");
                }
            }
            finally { rig.Dispose(); }
        }
    }
}
