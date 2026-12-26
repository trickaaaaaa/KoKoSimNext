using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 投手疲労の係数（設計書02 §1.1e）。目安投球数（PitcherAttributes.StaminaPitches）を超えた
/// 球数に応じて球速天井・制球が低下する。目安投球数そのものは選手側が持つ。
/// </summary>
public sealed record FatigueCoefficients
{
    public double VelocityDropPerOverPitch { get; init; } = 0.05;   // km/h（目安超過1球あたり）
    public double ControlDropPerOverPitch { get; init; } = 0.12;    // 能力ポイント（目安超過1球あたり）
    public double RelievePitchMargin { get; init; } = 25.0;          // 目安を何球超えたら継投

    // --- 目安の手前から徐々に効く消耗カーブ（issue fatigue-gradual-before-threshold・設計書02 §1.1e） ---
    // 旧実装は目安投球数まで完全ゼロの階段型（スタミナLv80は112球目も1球目と同じ球威）。
    // 目安の OnsetRatio から二次カーブで低下を始め、目安到達時に VelocityDropAtGuidelineKmh / ControlDropAtGuideline、
    // 超過後は従来勾配（PerOverPitch）で**段差なく**続く。目安の意味は「球威が明確に落ち始める球数」。
    /// <summary>低下が始まる球数の比（目安投球数×これ）。1.0 以上なら従来の階段型に一致。</summary>
    public double OnsetRatio { get; init; } = 0.6;
    /// <summary>目安到達時の球速天井の低下[km/h]。</summary>
    public double VelocityDropAtGuidelineKmh { get; init; } = 2.0;
    /// <summary>目安到達時の制球の低下[能力ポイント]。</summary>
    public double ControlDropAtGuideline { get; init; } = 5.0;
    // --- 疲れでキレ・球威も落とす（issue #2153・2026-12-08 オーナー決定 B）。球速・制球と同じ曲線（目安×OnsetRatio から二次・
    //     目安到達時に AtGuideline・超過後は1球ごとに PerOverPitch）。変化球はキレ（Sharpness→rpm→変化量）、ストレートは
    //     球威（Power→rpm→ホップ量）を下げる（調子の補正 FormModel.ApplyPitchAxisForm と同じ「有効軸」）。0＝無効。
    //     大きさはキレ＝制球と同じ（目安で −5・超過1球 −0.12）、球威はその半分から（オーナー決定の初期値）。
    //     issue #2250: 回転数は代表の球速に比例するが、代表の球速は疲れる前の最速（NativeMaxVelocityKmh）で読む
    //     ＝疲れが回転を下げる経路はこの球威・キレの低下だけ（最速の低下と二重に下げない）。目安で球威 −2.5＝回転 約 −0.7%。
    /// <summary>目安到達時の変化球のキレの低下[能力ポイント]。</summary>
    public double SharpnessDropAtGuideline { get; init; } = 5.0;
    /// <summary>目安超過1球あたりの変化球のキレの低下[能力ポイント]。</summary>
    public double SharpnessDropPerOverPitch { get; init; } = 0.12;
    /// <summary>目安到達時のストレートの球威の低下[能力ポイント]。</summary>
    public double StuffDropAtGuideline { get; init; } = 2.5;
    /// <summary>目安超過1球あたりのストレートの球威の低下[能力ポイント]。</summary>
    public double StuffDropPerOverPitch { get; init; } = 0.06;
    // ハードキャップ（旧 HardCapPitches=130）は撤廃（issue #356・2026-07-30 監督判定）。降板は目安投球数からの
    // 相対マージン（RelievePitchMargin）と疲労による能力低下（Effective の球速天井・制球低下）だけで決まる。
}

/// <summary>
/// スタミナ＝目安投球数の消耗カーブ（設計書02 §1.1e）。
/// 1球ごとに消耗し（ギア「飛ばす/流す」は消耗の重みで反映, §1.1f）、
/// 目安投球数を超えると球速天井（§1.1dのサンプリング上限）と制球が低下する。
/// </summary>
public static class PitchingFatigue
{
    /// <summary>本来の力を保てる球数（＝目安投球数）。</summary>
    public static double FreshPitches(PitcherAttributes p) => p.StaminaPitches;

    /// <summary>消耗を反映した実効投手能力（球速天井・制球を減衰）。fatiguePitches はギア重み込みの実効消費球数。</summary>
    public static PitcherAttributes Effective(Player pitcher, double fatiguePitches, FatigueCoefficients c)
        => Effective(pitcher.Pitching, fatiguePitches, c, pitcher.Pitching.StaminaPitches);

    /// <summary>
    /// 試合間の回復モデル（<see cref="PitchRecoveryModel"/>・issue #41 本流配線）で調整された実効目安投球数を
    /// 使う版。<paramref name="effectiveStaminaPitches"/> は連戦の消耗を反映済みの目安投球数
    /// （フル回復なら <c>pitcher.Pitching.StaminaPitches</c> と同値＝一発トーナメント序盤は従来と完全一致）。
    /// </summary>
    public static PitcherAttributes Effective(
        Player pitcher, double fatiguePitches, FatigueCoefficients c, double effectiveStaminaPitches)
        => Effective(pitcher.Pitching, fatiguePitches, c, effectiveStaminaPitches);

    /// <summary>
    /// 消耗の適用（表示→物理の効きを通した土台に対して。設計書21）。効きは制球のLvを寝かせるが、消耗の落ち幅は
    /// 「目安球数を超えた分」で決まる実測単位なので寝かせない＝効き→消耗の順で掛ける。
    /// </summary>
    public static PitcherAttributes Effective(PitcherAttributes basep, double fatiguePitches, FatigueCoefficients c)
        => Effective(basep, fatiguePitches, c, basep.StaminaPitches);

    /// <summary>試合間の回復モデルで調整された目安投球数を使う版（<paramref name="effectiveStaminaPitches"/>）。</summary>
    public static PitcherAttributes Effective(
        PitcherAttributes basep, double fatiguePitches, FatigueCoefficients c, double effectiveStaminaPitches)
    {
        var (velDrop, ctrlDrop) = Drops(fatiguePitches, effectiveStaminaPitches, c);
        if (velDrop <= 0.0 && ctrlDrop <= 0.0) return basep;

        var vel = basep.MaxVelocityKmh - velDrop;
        var ctrl = (int)MathUtil.Clamp(System.Math.Round(basep.Control - ctrlDrop, System.MidpointRounding.AwayFromZero), 5, 100);
        var (sharpDrop, stuffDrop) = PitchAxisDrops(fatiguePitches, effectiveStaminaPitches, c);
        return basep with
        {
            MaxVelocityKmh = System.Math.Max(105, vel),
            NativeMaxVelocityKmh = basep.BaseMaxVelocityKmh, // 疲れる前の最速を残す＝回転数は最速の低下で下げない（issue #2250）
            Control = ctrl,
            NativeControl = basep.BaseControl, // 疲れる前の制球を残す（issue #1589）
            // キレ・球威（issue #2153）: 落ちる量が丸めて0なら球種表は元のまま（同じ参照）＝係数0・疲れの出始めは今と1ビットも同じ。
            PitchRank = AxisAfter(basep.PitchRank, stuffDrop),
            Repertoire = basep.Repertoire is null ? null : TiredRepertoire(basep.Repertoire, sharpDrop, stuffDrop),
        };
    }

    /// <summary>
    /// 疲れによる球種の有効軸の低下（issue #2153）: 消費球数 → (変化球のキレの低下, ストレートの球威の低下)[能力ポイント]。
    /// <see cref="Drops"/> と同じ曲線（目安×OnsetRatio まで0・目安まで二次・超過後は1球ごとの勾配）。
    /// </summary>
    public static (double Sharpness, double Stuff) PitchAxisDrops(double fatiguePitches, double staminaPitches, FatigueCoefficients c)
    {
        var over = fatiguePitches - staminaPitches;
        if (over >= 0.0)
            return (c.SharpnessDropAtGuideline + over * c.SharpnessDropPerOverPitch,
                    c.StuffDropAtGuideline + over * c.StuffDropPerOverPitch);
        var ramp = Ramp(fatiguePitches, staminaPitches, c);
        return (c.SharpnessDropAtGuideline * ramp, c.StuffDropAtGuideline * ramp);
    }

    /// <summary>有効軸（ストレート＝球威・変化球＝キレ）を疲れの分だけ下げた球種表。どれも変わらなければ元の参照を返す。</summary>
    private static IReadOnlyList<PitchSlot> TiredRepertoire(IReadOnlyList<PitchSlot> rep, double sharpDrop, double stuffDrop)
    {
        PitchSlot[]? result = null;
        for (var i = 0; i < rep.Count; i++)
        {
            var slot = rep[i];
            var tired = PitchSlot.IsSpinByPower(slot.Type)
                ? slot with { Power = AxisAfter(slot.Power, stuffDrop) }
                : slot with { Sharpness = AxisAfter(slot.Sharpness, sharpDrop) };
            if (tired.Power == slot.Power && tired.Sharpness == slot.Sharpness) continue;
            result ??= rep.ToArray();
            result[i] = tired;
        }
        return result ?? rep;
    }

    /// <summary>能力ポイントを下げて四捨五入し 1〜100 に収める（下げる量0なら元の値）。</summary>
    private static int AxisAfter(int value, double drop)
        => drop <= 0.0 ? value : (int)MathUtil.Clamp(System.Math.Round(value - drop, System.MidpointRounding.AwayFromZero), 1, 100);

    /// <summary>目安の手前の二次の立ち上がり（0..1）。目安×OnsetRatio まで0。</summary>
    private static double Ramp(double fatiguePitches, double staminaPitches, FatigueCoefficients c)
    {
        var onset = staminaPitches * MathUtil.Clamp(c.OnsetRatio, 0.0, 1.0);
        if (fatiguePitches <= onset || staminaPitches <= onset) return 0.0;
        var t = (fatiguePitches - onset) / (staminaPitches - onset);   // 0..1
        return t * t;
    }

    /// <summary>
    /// 消耗カーブ（issue fatigue-gradual-before-threshold）: 消費球数 → (球速天井の低下[km/h], 制球の低下[pt])。
    /// 目安×OnsetRatio まで 0、そこから目安まで二次カーブで目安時の低下量へ、超過後は従来勾配で連続。
    /// テストから直接呼べるよう Effective と分離。
    /// </summary>
    public static (double VelocityKmh, double Control) Drops(double fatiguePitches, double staminaPitches, FatigueCoefficients c)
    {
        var over = fatiguePitches - staminaPitches;
        if (over >= 0.0)
            return (c.VelocityDropAtGuidelineKmh + over * c.VelocityDropPerOverPitch,
                    c.ControlDropAtGuideline + over * c.ControlDropPerOverPitch);

        var ramp = Ramp(fatiguePitches, staminaPitches, c);
        return (c.VelocityDropAtGuidelineKmh * ramp, c.ControlDropAtGuideline * ramp);
    }

    /// <summary>継投すべきか（実効消費球数ベース）。目安投球数＋マージンだけで判断（ハードキャップ撤廃, issue #356）。</summary>
    public static bool ShouldRelieve(Player pitcher, double fatiguePitches, FatigueCoefficients c)
        => ShouldRelieve(pitcher, fatiguePitches, c, pitcher.Pitching.StaminaPitches);

    /// <summary>試合間の回復モデルで調整された目安投球数（<paramref name="effectiveStaminaPitches"/>）を使う版。</summary>
    public static bool ShouldRelieve(
        Player pitcher, double fatiguePitches, FatigueCoefficients c, double effectiveStaminaPitches)
        => fatiguePitches >= effectiveStaminaPitches + c.RelievePitchMargin;
}
