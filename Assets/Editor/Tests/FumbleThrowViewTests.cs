using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 弾いた球を、拾う → 握り替える → 投げる → 離れる、の順に見せる（issue #3641・design-18 §4.5-60）。以前は拾った瞬間に球だけが飛び出し、
    /// 投げる動きがあとから来た。素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class FumbleThrowViewTests
    {
        private const float Dt = 1f / 30f;
        private DuelStageRig _rig;

        [SetUp]
        public void BuildRig()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        [TestCase("fumble-out-short-lab", FieldPosition.Shortstop)]
        [TestCase("fumble-out-third-lab", FieldPosition.ThirdBase)]
        [TestCase("fumble-out-second-lab", FieldPosition.SecondBase)]
        [TestCase("fumble-out-pitcher-lab", FieldPosition.Pitcher)]
        [TestCase("fumble-first-receive-lab", FieldPosition.FirstBase)]
        public void TheArmIsUp_WhenTheBallLeaves(string id, FieldPosition who)
        {
            _rig.BeginFieldPlay(StealSlideViewTests.SlidePlay(id), 0f);
            float pick = _rig.CatchPlanForTest().Last(c => c.Pos == who && c.Kind == "Catch").TCatch;
            var thrown = _rig.ThrowPlanForTest().First(e => e.From == who && e.TRelease >= pick - 0.01f);
            Assert.That(thrown.TRelease - Mathf.Max(pick, thrown.TFire), Is.GreaterThanOrEqualTo(0.45f), "投げる動きの頭が切れている");

            float handUp = float.NaN, ballOff = float.NaN, jump = 0f, jumpAt = 0f; var last = Vector3.zero; bool seen = false;
            for (float t = 0f; t < thrown.TRelease + 0.3f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t);
                if (t < pick) continue;
                var head = _rig.FielderHeadForTest(who);
                if (seen && (head - last).magnitude > jump) { jump = (head - last).magnitude; jumpAt = t; }
                last = head; seen = true;
                if (t >= thrown.TRelease - 0.001f || t < thrown.TRelease - Dt - 0.001f) continue;
                var hand = _rig.ThrowHandForTest(who); handUp = hand.y; ballOff = Vector3.Distance(hand, _rig.BallLocalPointForTest());
            }
            Assert.That(handUp, Is.GreaterThan(1.0f), $"球が離れる直前に、投げる手が上がっていない（高さ {handUp:F2}m・球まで {ballOff:F2}m・頭の跳び {jump:F2}m）");
            Assert.That(ballOff, Is.LessThan(0.25f), "球が離れる直前に、投げる手の中に無い");
            Assert.That(jump, Is.LessThan(0.20f), $"拾ってから投げるまでに、頭が1コマで {jump:F2}m 跳んだ（拾って {jumpAt - pick:F2} 秒後・投げる {thrown.TRelease - jumpAt:F2} 秒前）");
        }
    }
}
