using System;
using KokoSim.Engine.Match.Timeline.Playback;

namespace KokoSim.Engine.Match.Broadcast;

/// <summary>
/// 申告敬遠の対決ビュー中央テロップ（issue #1856）。投球が無いので、画面に手がかりを残すのはこのテロップだけ。
/// UIは「出すか」「どれだけ出すか」「押し出しの得点コールをいつ掲げるか」をここから引く（画面に依らない判定）。
/// </summary>
public static class IntentionalWalkTelop
{
    public const string Text = "申告敬遠";

    /// <summary>テロップの寿命（再生速度1倍の秒）。投球なしの打席の据え置きはこれ以上に伸ばす。
    /// 画像のテロップ（判定テロップと同じ動き）にしたときに 1.6→1.9 秒（オーナー判断 2026-12-13）。</summary>
    public const double DurationSeconds = 1.9;

    /// <summary>投球なしの打席の結果として「申告敬遠」を掲げるか。普通の四球は4球のカウントで分かるので出さない。</summary>
    public static bool ShouldShow(LivePlateAppearance pa) => pa.IntentionalWalk && pa.Play == null;

    /// <summary>押し出しの得点コールを掲げるまでの待ち。テロップが退いてから＝テロップ→得点の順（既定の待ちがテロップより短ければ延ばす）。</summary>
    public static double ScoreCallDelaySeconds(double baseDelaySeconds, bool telopShown)
        => telopShown ? Math.Max(baseDelaySeconds, DurationSeconds) : baseDelaySeconds;
}
