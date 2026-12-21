namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 抜けた変化球（issue #2445・2026-12-21 オーナー決定）。狙いより上に外れた変化球は、回転がうまく掛からずに
/// 落ちきらなかった球として扱い、**直球との変化量の差**を縮める（曲がりが小さく、高めに残る）。
///
/// 因果は「上に外れた量から決める」（決定①B）＝乱数を足さない。制球・疲れ・プレッシャーは散布の大きさに
/// 効いているので、抜けやすさにもそのまま出る。弱めるのは回転でなく直球との差（決定②）: 回転の少ない
/// フォークの回転を弱めると逆にもっと落ちてしまう。実物の抜けたフォークは直球に近づいて浮く。
/// 対象は変化球すべて（決定③・ストレートは直球の基準を持たないので素通り）。打たれやすさは
/// この変化量の経由だけで出す（決定⑤・空振りの判定は <see cref="Batting.PitchDeception"/> が直球との差で読む）。
/// </summary>
public static class HangingBreak
{
    /// <summary>
    /// 直球との差を何割残すか（1＝抜けていない）。上へのずれ d＝実際の高さ−狙いの高さ[m] が
    /// <see cref="PitchingCoefficients.HangStartM"/> 以下なら1、<see cref="PitchingCoefficients.HangFullM"/> 以上で
    /// <see cref="PitchingCoefficients.HangMinKeep"/>、その間は直線でつなぐ。
    /// </summary>
    public static double Keep(double aimY, double actualY, PitchingCoefficients c)
    {
        var d = actualY - aimY;
        if (d <= c.HangStartM) return 1.0;
        var span = c.HangFullM - c.HangStartM;
        var h = span <= 0.0 ? 1.0 : System.Math.Min(1.0, (d - c.HangStartM) / span);
        return 1.0 - (1.0 - c.HangMinKeep) * h;
    }

    /// <summary>
    /// 判定用の特徴量の変化量を、直球との差が <paramref name="keep"/> 倍になるよう直球側へ寄せる。
    /// 直球の基準が無い球（ストレート）と keep≥1 はそのまま返す＝今までと1ビットも同じ。飛翔時間は変えない。
    /// </summary>
    public static PitchTrajectoryFeatures Apply(PitchTrajectoryFeatures f, double keep)
    {
        if (keep >= 1.0 || f.Fastball is not { } fb) return f;
        return f with
        {
            InducedVerticalBreakM = fb.InducedVerticalBreakM + keep * (f.InducedVerticalBreakM - fb.InducedVerticalBreakM),
            InducedHorizontalBreakM = fb.InducedHorizontalBreakM + keep * (f.InducedHorizontalBreakM - fb.InducedHorizontalBreakM),
        };
    }
}
