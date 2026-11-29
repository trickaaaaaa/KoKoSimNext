using KokoSim.Engine.Match.Game;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 風の表示用データ（issue #1810）。試合前画面（球場俯瞰図の矢印）と試合中の掲示板が同じ値を使う。
    /// 向き・文字・段の写像は engine の <see cref="WindDisplay"/> が単一ソース＝ここは写すだけ。
    /// 段の言葉（無風/弱い/強い）は画面に出さず、矢印の長さと「試合中に出すか」にだけ使う。
    /// </summary>
    public sealed class MatchWindView
    {
        /// <summary>矢印の向き[度]。0＝本塁→中堅（上）、時計回り。風が吹いていく向き。</summary>
        public float ArrowDegrees;
        /// <summary>「4.1m/s」。</summary>
        public string Text = "";
        public WindStrength Strength;

        public static MatchWindView From(WindSample wind) => new MatchWindView
        {
            ArrowDegrees = (float)WindDisplay.ArrowDegrees(wind),
            Text = WindDisplay.SpeedText(wind),
            Strength = WindDisplay.StrengthOf(wind, WindModel.Base),
        };
    }
}
