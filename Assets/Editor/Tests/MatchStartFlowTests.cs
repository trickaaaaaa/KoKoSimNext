using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合の準備が例外で落ちたときの戻り道（issue #3012。大会戦と同じく押し直せる状態へ戻す）。</summary>
    public class MatchStartFlowTests
    {
        [Test]
        public void BeginPractice_WhenPreparationThrows_RestoresAwaitingAndCallsOnFailed()
        {
            var session = GameSession.Current;
            var saved = session.AwaitingMatchStart;
            try
            {
                session.AwaitingMatchStart = false;   // Begin が消費した後の状態
                var failed = 0;
                LogAssert.Expect(UnityEngine.LogType.Error, new System.Text.RegularExpressions.Regex("練習試合の準備に失敗"));
                var handled = MatchStartFlow.BeginPractice(session, () => failed++,
                    _ => throw new System.InvalidOperationException("boom"));
                Assert.That(handled, Is.True);
                Assert.That(failed, Is.EqualTo(1));
                Assert.That(session.AwaitingMatchStart, Is.True);
            }
            finally
            {
                session.AwaitingMatchStart = saved;
            }
        }
    }
}
