using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 打撃姿勢（<see cref="BattingApproach"/>）の効果（2026-07-31・采配カードの拡充）。
/// 毎球評価する純関数で、効果は実効能力（ミート/パワー/弾道）への倍率にしか落ちない。
/// 待球策と積極的には能力を動かさない。待球策はストライクが2つ未満の球を見送り（GameEngine が1球ごとに見送りを指示する）、
/// 積極的にはその反対で、2ストライクになるまで早く振る（<see cref="SwingLeanFor"/>）。
///
/// <para>確率へ直接触らず、表示能力→物理層の変換の前段で能力を動かすだけ（不変条件#1）。
/// エンドラン（<see cref="TacticsCoefficients.HitAndRunContactBoost"/> 等）とまったく同じ流儀で、
/// 既定 <see cref="BattingApproach.Normal"/> は恒等＝AI駆動のシムは1ビットも変わらない。</para>
/// </summary>
public static class BattingApproachModel
{
    /// <summary>打撃姿勢を実効打者能力へ載せる。<see cref="BattingApproach.Normal"/>／待球策は恒等。</summary>
    public static BatterAttributes Apply(BatterAttributes batter, BattingApproach approach, TacticsCoefficients c)
        => approach switch
        {
            BattingApproach.GroundBall => batter with
            {
                Contact = Clamp(batter.Contact * (1.0 + c.GroundBallContactBoost)),
                Power = Clamp(batter.Power * (1.0 - c.GroundBallPowerPenalty)),
                LaunchTendency = Clamp(batter.LaunchTendency * (1.0 - c.GroundBallLaunchPenalty)),
            },
            BattingApproach.Slug => batter with
            {
                Contact = Clamp(batter.Contact * (1.0 - c.SlugContactPenalty)),
                Power = Clamp(batter.Power * (1.0 + c.SlugPowerBoost)),
                LaunchTendency = Clamp(batter.LaunchTendency * (1.0 + c.SlugLaunchBoost)),
            },
            _ => batter,   // Normal / WorkCount / Aggressive は能力を動かさない
        };

    /// <summary>
    /// 待球策で見送る球への、相手バッテリーの投げ方（issue #3687）。いつもの配球 <paramref name="usual"/> に、ストライクを置きにいく分を重ねる。
    /// 際どい所を突くと決めている打席（<see cref="PitchDirective.Edge"/>）は変えない。1球ずつの「待て」は、続けて気づかれたときだけここを通る（<see cref="TacticsCoefficients.TakeNoticeCount"/>）。
    /// </summary>
    public static PitchDirective PitcherAgainstWorkCount(PitchDirective usual, TacticsCoefficients c)
        => Challenge(usual, c.WorkCountPitcherAimFactor, c.WorkCountPitcherScatterFactor, c.WorkCountPitcherStraightShareDelta);

    /// <summary>
    /// ボール先行で待ってくると気づかれたカウントへの投げ方（issue #3694）。待球策への投げ方より、はっきり真ん中へ直球を投げてくる。
    /// </summary>
    public static PitchDirective PitcherAgainstAheadTakes(PitchDirective usual, TacticsCoefficients c)
        => Challenge(usual, c.AheadTakePitcherAimFactor, c.AheadTakePitcherScatterFactor, c.AheadTakePitcherStraightShareDelta);

    /// <summary>いつもの配球に、ストライクを取りにいく分を重ねる。際どい所を突くと決めている打席は変えない。</summary>
    private static PitchDirective Challenge(PitchDirective usual, double aim, double scatter, double straight)
        => usual.Edge is not null
            ? usual
            : usual with
            {
                AimSigmaFactor = usual.AimSigmaFactor * aim,
                StraightShareDelta = usual.StraightShareDelta + straight,
                ScatterFactor = (usual.ScatterFactor ?? 1.0) * scatter,
            };

    /// <summary>
    /// 「積極的に」の、この球のスイング判断への効き（2ストライク前だけ。ほかの姿勢・追い込まれた後は恒等）。
    /// 甘い球は隠し能力「積極性」と同じ口で早く振り、ボール球にも手が出やすくなる。
    /// </summary>
    public static SwingLean SwingLeanFor(BattingApproach approach, int strikes, TacticsCoefficients c)
        => approach == BattingApproach.Aggressive && strikes < 2
            ? new SwingLean(c.AggressiveSwingLv, c.AggressiveChaseFactor)
            : SwingLean.None;

    // 丸めない（issue #1631）: 打撃姿勢はエンドラン・チャンスと同じ経路で double のまま積み重なる。
    private static double Clamp(double v) => Math.Clamp(v, 1.0, 100.0);
}

/// <summary>1球のスイング判断のずれ（「積極的に」・issue #3683）。</summary>
/// <param name="AggressivenessLv">隠し能力「積極性」の実効Lvのずれに足す量。</param>
/// <param name="ChaseFactor">ボール球を振る率の倍率。</param>
public readonly record struct SwingLean(double AggressivenessLv, double ChaseFactor)
{
    /// <summary>ずれなし（恒等）。</summary>
    public static readonly SwingLean None = new(0.0, 1.0);
}
