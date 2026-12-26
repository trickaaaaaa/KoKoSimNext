using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// フェンスの距離の数字（DuelFenceDetail.shader の桁の取り出し）が、80〜130 の全部の値で元の値と一致すること（issue #2921）。
    /// GPU のコンパイル後と同じく「割り算を逆数（1/10 等）との掛け算」に置き換えて float で回す。
    /// 旧式 floor(fmod(v / 10^k, 10)) は 122 を 121 と読んでいた（122×0.1f=12.1999998）。
    /// </summary>
    public class DuelFenceDigitsTests
    {
        private static float Fract(float x) { return x - Mathf.Floor(x); }

        // 旧式（GPU の展開）: floor(fract(v * 逆数(10^(k+1))) * 10)。k は下から数えた桁
        private static int OldDigit(float v, int k)
        {
            float p = Mathf.Pow(10f, k);
            float x = v * (1f / p);              // v / 10^k
            return (int)Mathf.Floor(Fract(x * (1f / 10f)) * 10f);   // fmod(x, 10)
        }

        // 新式（シェーダと同じ）: 整数にしてから一の位。割り算は逆数の掛け算で置き換わる前提で回す
        private static int NewDigit(float v, int k)
        {
            float p = Mathf.Pow(10f, k);
            float t = Mathf.Floor(v * (1f / p) + 0.001f);
            return (int)(t - 10f * Mathf.Floor(t * (1f / 10f) + 0.001f));
        }

        private static int Read(float v, System.Func<float, int, int> digit)
        {
            int n = v >= 100 ? 3 : 2;
            int read = 0;
            for (int i = 0; i < n; i++) read = read * 10 + digit(v, n - 1 - i);
            return read;
        }

        [Test]
        public void Digits_MatchValue_For80To130()
        {
            for (int v = 80; v <= 130; v++)
                Assert.AreEqual(v, Read(v, NewDigit), "value " + v);
        }

        [Test]
        public void OldFormula_MisreadsSomeValue_SoTheTestCatchesRegression()
        {
            int wrong = 0;
            for (int v = 80; v <= 130; v++)
                if (Read(v, OldDigit) != v) wrong++;
            Assert.Greater(wrong, 0, "旧式でも全部合うなら、このテストは退行を検出できない");
        }
    }
}
