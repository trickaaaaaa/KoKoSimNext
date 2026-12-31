using System;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 投球と同時に走り出した走者。2アウト・フルカウントの自動スタート（issue #3567・設計書12 §4.7.3・オーナー指示 2026-12-31）と、
/// 打ったときに限りエンドラン・盗塁のサインで走っていた走者（§4.7.4・<see cref="FullCountStart.WithSigns"/>）。
/// 既定（default）＝だれも走っていない。
/// </summary>
/// <param name="First">一塁走者が走った。</param>
/// <param name="Second">二塁走者が走った。</param>
/// <param name="Third">三塁走者が走った。</param>
/// <param name="PitcherQuickOffsetSeconds">投手ごとのクイックの差[s]（<see cref="SkillModel.QuickDeliveryOffsetSeconds"/>）。遅い投手ほど早く出られる。</param>
public readonly record struct PitchStartRunners(bool First, bool Second, bool Third, double PitcherQuickOffsetSeconds = 0.0)
{
    /// <summary>その塁の走者が走ったか（1=一塁・2=二塁・3=三塁）。</summary>
    public bool From(int baseNo) => baseNo switch { 1 => First, 2 => Second, 3 => Third, _ => false };
}

/// <summary>
/// 2アウト・フルカウントの自動スタートの約束。<b>走る条件も、早く出た秒もここにしか置かない</b>（判定と絵が同じ値を読む）。
/// 三振ならチェンジ・四球なら安全に進む・ファウルなら戻るだけ＝走って損をすることが無いので、両校とも指示なしで必ず走る。
/// 乱数は引かない。
/// </summary>
public static class FullCountStart
{
    /// <summary>この球で走る走者。後ろの塁が全部埋まっている（四球で押し出される）走者だけ。</summary>
    public static PitchStartRunners Runners(int outs, int balls, int strikes, bool onFirst, bool onSecond, bool onThird,
        double pitcherQuickOffsetSeconds = 0.0)
        => outs == 2 && balls == 3 && strikes == 2 && onFirst
            ? new PitchStartRunners(true, onSecond, onSecond && onThird, pitcherQuickOffsetSeconds)
            : default;

    /// <summary>
    /// 打った球で、エンドラン・盗塁のサインで走っていた走者も加える（オーナー決定 2026-12-31・設計書12 §4.7.4）。早く出た分は自動スタートと同じ。
    /// 安打・失策の進塁だけが読む（ゴロの読みの遅れ・空中で捕られたときの戻りは、それぞれの解決が前から持っている）。
    /// </summary>
    public static PitchStartRunners WithSigns(in PitchStartRunners fullCount, bool first, bool second, bool third, double pitcherQuickOffsetSeconds)
        => new(fullCount.First || first, fullCount.Second || second, fullCount.Third || third, pitcherQuickOffsetSeconds);

    /// <summary>
    /// 打った瞬間に走り出す走者と比べた、スタートの遅れ[s]（早く出ているので負。0より大きくはしない）。
    /// 盗塁と同じ走り出し＝<b>次の塁に着く時刻が、二盗の走者と同じ</b>（<see cref="StealResolver.RunnerTimeSeconds"/>−投球の秒）になる分だけ早める。
    /// 二塁・三塁の走者も、投球の間に稼ぐ分は同じとみなす（塁ごとのリードの差は、走者の時計が持っていない）。
    /// </summary>
    public static double StartDelaySeconds(Player runner, FieldGeometry field, BaserunningCoefficients c, double pitcherQuickOffsetSeconds = 0.0)
        => Math.Min(0.0, StealResolver.RunnerTimeSeconds(runner, c) - (c.PitcherQuickSeconds + pitcherQuickOffsetSeconds)
                         - HomePlayResolver.RunnerTimeSeconds(runner, 1, 2, field, c));

    /// <summary>走った走者なら <see cref="StartDelaySeconds"/>、走っていない・走者がいない塁は 0。</summary>
    public static double DelayFor(in PitchStartRunners started, int baseNo, Player? runner, FieldGeometry field, BaserunningCoefficients c)
        => runner is not null && started.From(baseNo) ? StartDelaySeconds(runner, field, c, started.PitcherQuickOffsetSeconds) : 0.0;
}
