using System.Collections.Generic;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者の足上げ（PreLoad）を予約するときの「次の球が届くまでの秒」の見込み（issue #2246）。
    ///
    /// 足上げはリリースの前に始めるので、次の球の速さはまだ分からない（球は1球ずつ解決される）。
    /// 見込みが実際より短いと、トップに早く着きすぎて、リリースで残りをゆっくり流して合わせる
    /// ＝毎球「速い→急にゆっくり→速い」になる（旧は 0.45 秒の固定で、実測の中央値 0.536 秒より短く、
    /// 合わせ直しの倍率の中央値が 0.6 倍だった）。
    ///
    /// 見込みは投手ごとの直近の到達時間の中央値（球速が速い投手ほど短い）。中央値なのは、たまの変化球
    /// （0.6〜0.7 秒）で見込みが振れないようにするため。数がたまるまでは実測の中央値（<see cref="DefaultSeconds"/>）。
    /// 表示専用（engine・判定・乱数には触れない）。
    /// </summary>
    public sealed class DuelPreLoadFlight
    {
        /// <summary>
        /// 履歴が無いときの見込み[秒]。実測（2026-12-10・自動の試合 524 球）: 中央値 0.535・
        /// 下から1割 0.503・上から1割 0.630。
        /// </summary>
        public const float DefaultSeconds = 0.54f;

        /// <summary>投手ごとに残す直近の球数。</summary>
        public const int Window = 7;

        /// <summary>中央値を使い始める球数（これ未満は <see cref="DefaultSeconds"/>）。</summary>
        public const int MinSamples = 3;

        /// <summary>見込みとして受け付ける範囲[秒]（範囲外＝弾道の無い球・異常値は記録しない）。</summary>
        public const float MinSeconds = 0.30f, MaxSeconds = 1.00f;

        private readonly Dictionary<int, List<float>> _byPitcher = new Dictionary<int, List<float>>();

        /// <summary>投手 <paramref name="pitcherKey"/> が投げた球の到達時間を記録する。</summary>
        public void Record(int pitcherKey, float seconds)
        {
            if (!(seconds >= MinSeconds && seconds <= MaxSeconds)) return;
            if (!_byPitcher.TryGetValue(pitcherKey, out var list))
            {
                list = new List<float>(Window);
                _byPitcher[pitcherKey] = list;
            }
            if (list.Count >= Window) list.RemoveAt(0);
            list.Add(seconds);
        }

        /// <summary>投手 <paramref name="pitcherKey"/> の次の球の見込み[秒]。</summary>
        public float Estimate(int pitcherKey)
        {
            if (!_byPitcher.TryGetValue(pitcherKey, out var list) || list.Count < MinSamples) return DefaultSeconds;
            var sorted = new List<float>(list);
            sorted.Sort();
            int n = sorted.Count;
            return n % 2 == 1 ? sorted[n / 2] : 0.5f * (sorted[n / 2 - 1] + sorted[n / 2]);
        }

        public void Clear() => _byPitcher.Clear();
    }
}
