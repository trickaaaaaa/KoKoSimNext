using KokoSim.Unity.Audio;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// Edit mode で効果音を鳴らそうとしても、スピーカーを作らず何も溜めない。
    /// 溜めると、次に再生ボタンを押した瞬間に打球音・捕球音がまとめて鳴っていた（2026-11-17）。
    /// </summary>
    public class MatchSfxEditModeTests
    {
        [Test]
        public void EditMode_PlayCreatesNoAudioSource()
        {
            int before = Resources.FindObjectsOfTypeAll<AudioSource>().Length;

            MatchSfx.PlayBat(1f, false);
            MatchSfx.PlayCatch(140f);
            MatchSfx.PlayCheer();

            Assert.AreEqual(before, Resources.FindObjectsOfTypeAll<AudioSource>().Length);
        }

        /// <summary>捕球音の段は、画面に出る球速（四捨五入）で決まる。旧は小数のまま比べていて、画面が 140 でも中くらいの音の球があった。</summary>
        [TestCase(119.4f, "catch_light")]
        [TestCase(119.6f, "catch_mid")]
        [TestCase(120f, "catch_mid")]
        [TestCase(139.4f, "catch_mid")]
        [TestCase(139.6f, "catch_strong")]
        [TestCase(140f, "catch_strong")]
        [TestCase(151.2f, "catch_strong")]
        public void CatchSound_FollowsTheSpeedOnTheScreen(float kmh, string bank)
            => Assert.AreEqual(bank, MatchSfx.CatchBank(kmh), $"画面の球速 {Mathf.RoundToInt(kmh)}km/h");
    }
}
