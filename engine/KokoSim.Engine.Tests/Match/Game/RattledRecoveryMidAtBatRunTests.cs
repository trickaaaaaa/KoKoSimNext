using System.Collections.Generic;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 打席の途中の失点（暴投の生還）が、動揺からの立ち直りの「無失点のアウト」に数えられないこと（issue #2985）。
/// 打席の終わりに渡す得点は打球の得点だけだと暴投の分が抜けるので、試合の進行を通して確かめる
/// （<see cref="TeamState.NotePitchingResult"/> 単体の数え方は <c>TacticsTests</c>）。
/// </summary>
public sealed class RattledRecoveryMidAtBatRunTests
{
    private const int Seeds = 200;

    /// <param name="runnerOnThird">true＝先頭打者の打席の途中に暴投で三塁走者が生還する。false＝比べる側（走者なし・無失点）。</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoOuts_SettleThePitcher_OnlyWhenTheFirstOutAllowedNoRun(bool runnerOnThird)
    {
        var start = new ScenarioStart { Inning = 3, IsTop = true, OnThird = runnerOnThird, PitcherRattled = true };
        var ctx = new GameContext { CapturePitches = true };
        ctx = ctx with { Baserunning = ctx.Baserunning with
        {
            WildPitchProb = 1.0, WildPitchControlSlope = 0.0, PassedBallProb = 0.0, BatteryMissLowY = 99.0, DropThirdStrikeReachProb = 0.0,
        } };
        var seen = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"), ctx, seed, start);
            if (!PlayOneOut(prog)) continue;                                      // 打席がアウト1つ・打球の得点なしのときだけ見る
            Assert.True(prog.Snapshot().Home.PitcherRattled);                     // まだ1アウト
            if (!PlayOneOut(prog)) continue;
            seen++;
            Assert.Equal(runnerOnThird ? 1 : 0, prog.LastPitch!.AwayScore);       // 三塁走者は1人目の打席の途中に生還している
            Assert.Equal(runnerOnThird, prog.Snapshot().Home.PitcherRattled);     // 失点した打席は数え直し＝まだ無失点1アウト
        }
        Assert.True(seen > 10, $"アウトが2つ続いた試合が少なすぎる（{seen}件）");
    }

    /// <summary>打席を1つ進める。アウト1つで終わり、打球の得点が無く、塁に誰も残らなければ true。</summary>
    private static bool PlayOneOut(MatchProgression prog)
    {
        AdvancePitchResult r;
        do r = prog.AdvancePitch(); while (r == AdvancePitchResult.Pitch);
        return r == AdvancePitchResult.PlateAppearance
            && prog.PlayLog[^1] is { OutsThisPa: 1, RunsScored: 0, BaseFirstAfter: false, BaseSecondAfter: false, BaseThirdAfter: false };
    }

    private static Team Team(string name)
    {
        var order = new List<Player>();
        foreach (var pos in new[]
                 {
                     FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
                     FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
                 })
            order.Add(new Player { Name = name + pos, Position = pos });
        order.Add(new Player { Name = name + "P", Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage });
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }
}
