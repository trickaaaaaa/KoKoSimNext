using System.Reflection;
using KokoSim.Unity.Audio;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>応援の得点の曲を Rest（FadeAll）で絞って止める（issue #2630）。</summary>
    public class BrassBandHostTests
    {
        private GameObject _go;
        private BrassBandHost _host;
        private AudioClip _score, _theme;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("BrassBandHostTest");
            _host = _go.AddComponent<BrassBandHost>();
            Call("Awake");
            _score = AudioClip.Create("score", 44100 * 20, 1, 44100, false);
            _theme = AudioClip.Create("theme", 44100 * 20, 1, 44100, false);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_go);
            if (_score != null) Object.DestroyImmediate(_score);
            if (_theme != null) Object.DestroyImmediate(_theme);
        }

        private void Call(string name) =>
            typeof(BrassBandHost).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_host, null);

        private T Field<T>(string name) =>
            (T)typeof(BrassBandHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_host);

        private AudioSource Fanfare => Field<AudioSource>("_fanfare");
        private AudioSource ThemeSrc => Field<AudioSource>("_theme");

        [Test]
        public void FadeAll_DuringFanfare_StopsFanfareQuickly()
        {
            _host.PlayFanfare(_score);
            _host.Step(0.1f);
            Assert.GreaterOrEqual(Field<float>("_fanfareClock"), 0f, "前提: 得点の曲が鳴っている");

            _host.FadeAll();
            for (int i = 0; i < 10; i++) _host.Step(0.1f);   // 計1秒（絞りは約0.6秒）

            Assert.Less(Field<float>("_fanfareClock"), 0f, "得点の曲が残っている");
            Assert.IsNull(Fanfare.clip);
        }

        [Test]
        public void SetTheme_WhileFadingFanfare_DoesNotRestoreFanfare()
        {
            _host.PlayFanfare(_score);
            _host.Step(0.1f);
            _host.FadeAll();
            _host.SetTheme(_theme);   // Rest の直後に SetOffense が来る
            for (int i = 0; i < 10; i++) _host.Step(0.1f);

            Assert.Less(Field<float>("_fanfareClock"), 0f, "絞りが戻って得点の曲が再開した");
            Assert.IsNull(Fanfare.clip);
        }

        [Test]
        public void ThemeStarts_AfterFanfareFadedOut()
        {
            _host.PlayFanfare(_score);
            _host.Step(0.1f);
            _host.FadeAll();
            _host.SetTheme(_theme);
            for (int i = 0; i < 20; i++) _host.Step(0.1f);

            Assert.AreSame(_theme, ThemeSrc.clip, "次の攻撃の曲が始まらない");
        }
    }
}
