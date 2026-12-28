using System.Collections.Generic;
using System.Text;
using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// フェンス際の外野手の体（人型の全ての骨）が、描いたフェンスの面の内側にあること（issue #2451・#771 の再発の見張り）。
    /// 実試合の打球を左・中・右ぶん流し、毎コマ全ての骨から面までの余白を測る。
    /// 描いた面と判定のフェンスが一致していることも同じ球場で確かめる。
    /// 素体・装備が無い端末ではリグが組めないので Ignore（＝この端末では測れない）。
    /// ⚠ 既定の上限（1本3分）だと、Editor が他の仕事で固まった夜に時間切れで赤になる（2026-12-24）＝上限を延ばしてある。
    /// </summary>
    [Timeout(600000)]
    public class HomeRunFenceGuardTests
    {
        /// <summary>骨がこれより面へ近づいたら赤。engine の移動先は面の1.0m手前で、手足の張り出しを引いた実測の最小は約0.5m。</summary>
        private const float HomeRunClearanceM = 0.2f;

        /// <summary>フェンス際で拾って投げる外野手。体は骨が面の0.15mまで寄ったらずれる（グラブの手とコマの間の動きは残る）。</summary>
        private const float WallSideClearanceM = 0.05f;

        [TestCase("standard_01")]
        [TestCase("municipal_small_01")]
        [TestCase("pref_large_01")]
        [TestCase("akita_final")]
        public void HomeRunWatchers_BonesStayInsideTheFence(string stadiumId)
            => AssertInside(stadiumId, HomeRunFenceProbe.Kind.HomeRun, 2, HomeRunClearanceM);

        /// <summary>
        /// フェンス際の長打を拾って投げる外野手（<see cref="DuelStageRig.FenceKeepOut"/>）。engine は体の中心を面の0.6m手前で止め、
        /// 送球の後ろ足は中心から約0.85m下がる＝ずらしを外すと足が最大25cm入って赤になる。
        /// </summary>
        [TestCase("standard_01")]
        [TestCase("municipal_small_01")]
        [TestCase("pref_large_01")]
        [TestCase("akita_final")]
        public void WallSideFielders_BonesStayInsideTheFence(string stadiumId)
            => AssertInside(stadiumId, HomeRunFenceProbe.Kind.AtTheWall, 6, WallSideClearanceM);

        private static void AssertInside(string stadiumId, HomeRunFenceProbe.Kind kind, int perDirection, float clearance)
        {
            var st = HomeRunFenceProbe.FindStadium(stadiumId);
            Assert.NotNull(st, "前提: 球場がある");
            var rig = HomeRunFenceProbe.NewRigFor(st);
            if (rig == null) Assert.Ignore("この端末ではリグが組めない");
            var bad = new StringBuilder();
            var measured = new HashSet<string>();
            try
            {
                foreach (var shot in HomeRunFenceProbe.Collect(st, kind, perDirection))
                {
                    var row = HomeRunFenceProbe.Measure(rig, shot);
                    if (row.Frames > 0) measured.Add(shot.Dir);
                    if (row.MinDrawn < clearance || row.MinJudged < clearance)
                        bad.AppendLine($"seed={shot.Seed} pa={shot.Pa} {shot.Dir}: {row.Pos} の {row.Bone} が描いた面の {row.MinDrawn:F2}m 手前"
                            + $"（判定のフェンスまで {row.MinJudged:F2}m・t={row.At:F2} {row.Stage}）");
                }
            }
            finally { rig.Dispose(); }
            Assert.That(measured, Is.EquivalentTo(HomeRunFenceProbe.Directions), "前提: 左・中・右の打球を実際に測った");
            Assert.That(bad.Length, Is.EqualTo(0), "フェンスの面へ入った（または寄りすぎた）外野手:\n" + bad);
        }

        [TestCase("standard_01")]
        [TestCase("municipal_small_01")]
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
                for (int deg = -44; deg <= 44; deg++)
                    for (int h = 0; h < DuelStageRig.FenceScanHeights.Length; h++)
                        // 手前に出ていたら体が入る。奥はよい（市営の球場は低い塀の上の金網が0.3m下がっている）
                        Assert.That(rig.DrawnFenceGapForCapture(deg, h), Is.InRange(-0.1f, 0.5f),
                            $"{deg}°・高さ {DuelStageRig.FenceScanHeights[h]}m: 描いた面が判定のフェンスとずれている（NaN＝面に当たらない）");
            }
            finally { rig.Dispose(); }
        }
    }
}
