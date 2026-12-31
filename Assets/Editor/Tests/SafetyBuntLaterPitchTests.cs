using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打席の途中の球で出したセーフティバント（設計書18 §4.5-52・2026-12-31 オーナーが2倍速で発見）。旧は、打者が先に「打つための足上げ」を
    /// 始めていて、それが終わる約0.8秒後まで構えに移れず、球が転がった後でバットを出していた。初球だけは予約が入っていて正しかった。
    /// 素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class SafetyBuntLaterPitchTests
    {
        private const float Flight = 0.47f, Interval = 3.6f;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        /// <summary>バットが寝ているほど0に近い（立てて構えると1に近い）。</summary>
        private float BatUp => _rig.BatterRootForTest.InverseTransformDirection(_rig.BatTransformForTest.up).y;

        /// <summary>1球目を投げ、2球目のリリースの直前まで進める。呼ぶ順は本番（MatchLiveController）と同じ。</summary>
        /// <param name="reserve">2球目のセーフティを、振りかぶりに入ったところで予約するか（本番の通り道）。</param>
        private void PlayToSecondRelease(bool left, float dt, bool reserve, bool firstWasSafety)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { DisposeRig(); Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48);
            _rig.SetHandedness(left, false);
            for (int i = 0; i < 12; i++) _rig.Tick(dt);
            _rig.ResetForNewPlateAppearance();
            _rig.PrepareBatterBunt(true, DuelStageRig.WindupSeconds);
            if (!_rig.BatterBuntingForCapture) { DisposeRig(); Assert.Ignore("バントの収録が無い端末"); }
            _rig.PrepareBatterBunt(false);
            _rig.ResetForNewPlateAppearance();
            _rig.OnPitchWindup(Flight);
            if (firstWasSafety) _rig.ScheduleBatterSafetySquare(DuelStageRig.WindupSeconds);
            for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += dt) _rig.Tick(dt);
            var flight = new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, Flight, 0.4f, 0.1f, 138f);
            _rig.OnPitchReleased(Interval, firstWasSafety ? DuelPitchOutcome.FoulContact : DuelPitchOutcome.Take, flight, null, firstWasSafety);
            float call = _rig.CallMomentSeconds;
            bool called = false, cut = false;
            for (float t = 0f; t < Interval - 1e-3f; t += dt)
            {
                if (firstWasSafety && !called && t >= call) { called = true; _rig.PrepareBatterBunt(false, Interval - t); }
                if (!cut && t >= call && _rig.HasCutToNextWindup)
                {
                    cut = true;
                    if (reserve)
                    {
                        _rig.PrepareBatterBunt(false, Interval - t);
                        _rig.ScheduleBatterSafetySquare(Interval - t);
                    }
                }
                _rig.Tick(dt);
            }
            Assert.That(cut, Is.True, "前提: 次の振りかぶりまで進んでいる");
        }

        /// <summary>2球目を離す（本番の BeginPitchRender → OnPitchReleased と同じ順）。</summary>
        private void ReleaseSafety()
        {
            if (!_rig.SafetySquareStarted) _rig.PrepareBatterBunt(false);
            _rig.ScheduleBatterSafetySquare(0f);
            _rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, Flight, 0.4f, 0.1f, 138f), null, true);
        }

        /// <summary>どの速さでも、離す前にバットを出し始め、球が来る時にはバットが寝ていて、球に届く。</summary>
        [Test]
        public void TheBatIsOut_BeforeTheBallArrives([Values(false, true)] bool left, [Values(1, 2, 4)] int speed, [Values(false, true)] bool firstWasSafety)
        {
            float dt = speed / 60f;
            PlayToSecondRelease(left, dt, reserve: true, firstWasSafety);
            Assert.That(_rig.SafetySquareStarted, Is.True, "離す前に構え直しが始まっていない");
            StringAssert.Contains("Bunt_Loop", _rig.BatterClipDiagForCapture(), "足上げなど、別の動きをしている");
            ReleaseSafety();
            float meet = -1f;
            for (float t = dt; t < Flight + 0.02f; t += dt)
            {
                StringAssert.Contains("Bunt", _rig.BatterClipDiagForCapture().Split('\t')[0], $"離して {t:F2} 秒で、バントの構えを解いた");
                _rig.Tick(dt);
                if (t > Flight * 0.75f && t < Flight) Assert.That(Mathf.Abs(BatUp), Is.LessThan(0.45f), $"離して {t:F2} 秒でも、バットが寝ていない");
                if (meet < 0f && t >= Flight - 0.01f) meet = _rig.BuntBallToBatForTest();
            }
            if (speed == 1) Assert.That(meet, Is.InRange(0f, 0.05f), "当たる瞬間の、球とバットの中心線の距離[m]");
        }

        /// <summary>予約が入らない通り道（タイムを待たせている間など）で足上げに入っていても、離したらすぐバットを出す。</summary>
        [Test]
        public void EvenFromTheLegKick_TheBatComesOutAtOnce([Values(false, true)] bool left)
        {
            const float dt = 1f / 60f;
            PlayToSecondRelease(left, dt, reserve: false, firstWasSafety: false);
            StringAssert.Contains("Strike", _rig.BatterClipDiagForCapture().Split('\t')[0], "前提: 打つための足上げに入っている");
            ReleaseSafety();
            StringAssert.Contains("Bunt_Loop", _rig.BatterClipDiagForCapture().Split('\t')[0], "足上げが終わるのを待っている");
            for (float t = dt; t < Flight - 0.02f; t += dt) _rig.Tick(dt);
            Assert.That(Mathf.Abs(BatUp), Is.LessThan(0.45f), "球が来ても、バットが寝ていない");
        }

        /// <summary>同じ打席でセーフティのあとに送りバントを出したら、送りの形で構える（セーフティの体の形を持ち越さない）。</summary>
        [Test]
        public void APlainBunt_AfterASafety_IsNotASafety()
        {
            PlayToSecondRelease(left: false, 1f / 60f, reserve: true, firstWasSafety: false);
            Assert.That(_rig.SafetySquareStarted, Is.True, "前提: セーフティに構えた");
            _rig.PrepareBatterBunt(false);
            _rig.PrepareBatterBunt(true);
            Assert.That(_rig.BatterBuntingForCapture, Is.True);
            Assert.That(_rig.SafetySquareStarted, Is.False);
        }
    }
}
