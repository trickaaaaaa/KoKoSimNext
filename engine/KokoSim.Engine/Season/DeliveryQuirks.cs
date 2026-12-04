using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 投げ方の癖4つ（issue #1975）の1人ぶん。意味・符号は <see cref="PitcherAttributes"/> の同名の値。
/// 既定（すべて0）＝投法の中心どおり。
/// </summary>
public readonly record struct DeliveryQuirk(
    double SpinTiltQuirkDeg, double ReleaseHeightOffsetM, double ReleaseSideOffsetM, double ExtensionOffsetM)
{
    /// <summary>4つとも0か（癖の無い選手＝旧来の選手・手で作った選手）。</summary>
    public bool IsZero => SpinTiltQuirkDeg == 0.0 && ReleaseHeightOffsetM == 0.0
                          && ReleaseSideOffsetM == 0.0 && ExtensionOffsetM == 0.0;

    public static DeliveryQuirk Of(PitcherAttributes a)
        => new(a.SpinTiltQuirkDeg, a.ReleaseHeightOffsetM, a.ReleaseSideOffsetM, a.ExtensionOffsetM);

    public static DeliveryQuirk Of(DevelopingPlayer p)
        => new(p.SpinTiltQuirkDeg, p.ReleaseHeightOffsetM, p.ReleaseSideOffsetM, p.ExtensionOffsetM);

    /// <summary>投手能力へ書き込んだ写しを返す（ほかの値は変えない）。</summary>
    public PitcherAttributes ApplyTo(PitcherAttributes a) => a with
    {
        SpinTiltQuirkDeg = SpinTiltQuirkDeg,
        ReleaseHeightOffsetM = ReleaseHeightOffsetM,
        ReleaseSideOffsetM = ReleaseSideOffsetM,
        ExtensionOffsetM = ExtensionOffsetM,
    };

    /// <summary>育成選手へ書き込む。</summary>
    public void ApplyTo(DevelopingPlayer p)
    {
        p.SpinTiltQuirkDeg = SpinTiltQuirkDeg;
        p.ReleaseHeightOffsetM = ReleaseHeightOffsetM;
        p.ReleaseSideOffsetM = ReleaseSideOffsetM;
        p.ExtensionOffsetM = ExtensionOffsetM;
    }
}

/// <summary>
/// 投げ方の癖の生成（issue #1975）。投法の中心のまわりに、4つを独立な正規分布（平均0・σ）から引き、
/// ±打ち切りの外は引き直す（打ち切り正規分布）。σ・打ち切りは <see cref="RosterCoefficients"/> の <c>Quirk*</c>
/// （<c>data/coefficients.yaml</c> の <c>roster: quirk_*</c>）。
///
/// <para><b>乱数は呼び出し側が専用の Fork（<see cref="StreamSalt"/> を混ぜた streamId）で渡す</b>＝既存の生成の
/// 乱数列を1つも消費しない（不変条件#2）。全選手に振る（投手らしさ wRole で薄めない）: 役は能力から毎回導出され
/// （#1792）後から投手になる選手もいるうえ、平均0のずれなので野手が持っていても配分（打撃⇔投球）を動かさない。</para>
///
/// <para>値は 1mm・0.01° に丸める（セーブを短くする。σ に対して十分細かい）。</para>
/// </summary>
public static class DeliveryQuirks
{
    /// <summary>癖の生成ストリームの目印（issue 番号）。各生成器はこれを自分の streamId の上位に混ぜる。</summary>
    public const ulong StreamSalt = 0x1975UL;

    /// <summary>打ち切りの外を引き直す最大回数。σの約2倍で切るので1回あたりの外れは約5%＝実際にはまず届かない。</summary>
    private const int MaxRedraws = 32;

    /// <summary>4つを引く（高さ→横→軸→エクステンションの順で固定）。</summary>
    public static DeliveryQuirk Sample(IRandomSource rng, RosterCoefficients c)
    {
        var height = RoundMm(Truncated(rng, c.QuirkReleaseHeightSigmaM, c.QuirkReleaseHeightClipM));
        var side = RoundMm(Truncated(rng, c.QuirkReleaseSideSigmaM, c.QuirkReleaseSideClipM));
        var tilt = Math.Round(Truncated(rng, c.QuirkSpinTiltSigmaDeg, c.QuirkSpinTiltClipDeg), 2);
        var extension = RoundMm(Truncated(rng, c.QuirkExtensionSigmaM, c.QuirkExtensionClipM));
        return new DeliveryQuirk(tilt, height, side, extension);
    }

    /// <summary>平均0・σ の正規分布を ±clip で打ち切る（外は引き直し。上限回数に届いたら中心の0）。</summary>
    internal static double Truncated(IRandomSource rng, double sigma, double clip)
    {
        if (sigma <= 0.0 || clip <= 0.0) return 0.0;
        for (var i = 0; i < MaxRedraws; i++)
        {
            var v = rng.NextGaussian(0.0, sigma);
            if (Math.Abs(v) <= clip) return v;
        }
        return 0.0;
    }

    private static double RoundMm(double m) => Math.Round(m, 3);
}
