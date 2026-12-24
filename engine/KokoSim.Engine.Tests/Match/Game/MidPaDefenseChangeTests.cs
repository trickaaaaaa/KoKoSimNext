using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 打席の途中の窓で守備位置を入れ替えたら、次の球から入った選手の守備で判定する（issue #2510）。
/// 以前は打者・投手の実体が替わったときだけ束縛し直していたので、打席の終わりまで退いた捕手の能力で解いていた。
/// 観測は各球に刻まれる捕手の SourceId（<see cref="Match.AtBat.PitchRecord.CatcherSourceId"/>）。
/// </summary>
public sealed class MidPaDefenseChangeTests
{
    private static (Team Away, Team Home) Teams(ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var away = StrengthTeamFactory.Create(62.0, "相手校", rng.Fork(1));
        var home = StrengthTeamFactory.Create(58.0, "自校", rng.Fork(2));
        home = home with { BattingOrder = home.BattingOrder.Select((p, i) => p with { SourceId = 100 + i }).ToList() };
        return (away, home);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void SwappingCatcherMidAtBat_UsesTheNewCatcherFromTheNextPitch(ulong seed)
    {
        var (away, home) = Teams(seed);
        var ctx = new GameContext { CapturePitches = true };
        var prog = new MatchProgression(away, home, ctx, seed);
        var catcherSlot = home.BattingOrder.ToList().FindIndex(p => p.Position == FieldPosition.Catcher);
        var otherSlot = home.BattingOrder.ToList().FindIndex(p => p.Position == FieldPosition.FirstBase);
        Assert.True(catcherSlot >= 0 && otherSlot >= 0);
        var oldId = home.BattingOrder[catcherSlot].SourceId!.Value;
        var newId = home.BattingOrder[otherSlot].SourceId!.Value;

        var swapped = false;
        for (var guard = 0; guard < 20000 && !swapped; guard++)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true, PitchNumberInPa: 2 })
                swapped = prog.SwapDefensivePositions(teamIsAway: false, catcherSlot, otherSlot);
        }
        Assert.True(swapped);
        Assert.Equal(2, prog.CurrentAtBat!.PitchNumberInPa);
        while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
        var result = prog.BuildResult();
        // 窓の前の1球は退いた捕手、窓の後の球は入った選手＝1打席の中で捕手が切り替わる打席がちょうど1つある
        var mixed = result.Log.Where(e => e.PitchLog is { Count: > 1 }
            && e.PitchLog[0].CatcherSourceId == oldId && e.PitchLog[^1].CatcherSourceId == newId).ToList();
        var pa = Assert.Single(mixed);
        Assert.Equal(oldId, pa.PitchLog![0].CatcherSourceId);
        Assert.All(pa.PitchLog.Skip(1), rec => Assert.Equal(newId, rec.CatcherSourceId));
    }

    // ===== 守備の解決に入った選手の能力が渡る（打席の途中の窓で替える＝その打席の頭で替えておくのと同じ結果）=====
    // 1球目の窓は束縛の前に開く（打席の頭）ので、ここで替えても束縛し直しの経路は通らない。2球目以降の窓で替える。
    // 1球目が打球・四死球で終わる打席には2球目の窓が無い＝窓で替えた打席だけ控え、同じ打席の頭で替える側と比べる。

    /// <summary>遊撃手＝強い・二塁手＝弱い。入れ替えると遊ゴロ・二ゴロの結果が動く。</summary>
    private static (Team Away, Team Home) SkewedTeams(ulong seed)
    {
        var (away, home) = Teams(seed);
        var order = home.BattingOrder.Select(p => p.Position switch
        {
            FieldPosition.Shortstop => p with { Fielding = 99, Catching = 99, ArmStrength = 99 },
            FieldPosition.SecondBase => p with { Fielding = 1, Catching = 1, ArmStrength = 1 },
            _ => p,
        }).ToList();
        return (away, home with { BattingOrder = order });
    }

    private static string Digest(MatchProgression p)
    {
        var r = p.BuildResult();
        return string.Join("|", r.Log.Select(e => $"{e.Inning}{(e.IsTop ? 'T' : 'B')}:{e.Result}:{e.RunsScored}:{e.PitchLog?.Count}"))
               + $"#{p.AwayScore}-{p.HomeScore}E{r.AwayErrors}/{r.HomeErrors}F{string.Join(",", r.HomeFielding)}";
    }

    /// <summary>
    /// 自校の遊撃手と二塁手の守備位置を打席ごとに入れ替え続ける。
    /// atWindow=true: 打席の2球目の窓で入れ替える（打席の途中）。入れ替えた打席の番号（確定打席数）を <paramref name="paIndexes"/> へ控える。
    /// atWindow=false: <paramref name="paIndexes"/> の打席の頭（直前の打席が確定した直後）に入れ替える。
    /// </summary>
    private static MatchProgression PlayToggling(Team away, Team home, ulong seed, bool atWindow, List<int> paIndexes, int stopAfterPa = int.MaxValue)
    {
        var prog = new MatchProgression(away, home, new GameContext { CapturePitches = true }, seed);
        var order = home.BattingOrder.ToList();
        var a = order.FindIndex(p => p.Position == FieldPosition.Shortstop);
        var b = order.FindIndex(p => p.Position == FieldPosition.SecondBase);
        var pas = 0;
        void ToggleIfDue()
        {
            if (!atWindow && paIndexes.Contains(pas)) Assert.True(prog.SwapDefensivePositions(false, a, b));
        }
        ToggleIfDue();
        for (var guard = 0; guard < 40000 && pas < stopAfterPa; guard++)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.PlateAppearance) { pas++; ToggleIfDue(); }
            else if (r == AdvancePitchResult.Pitch && atWindow && prog.CurrentAtBat is { PitchNumberInPa: 2 })
            {
                Assert.True(prog.SwapDefensivePositions(false, a, b));
                paIndexes.Add(pas);
            }
        }
        return prog;
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    [InlineData(4UL)]
    public void SwappingPositionsMidAtBat_ResolvesLikeSwappingAtTheStartOfThatAtBat(ulong seed)
    {
        var (away, home) = SkewedTeams(seed);
        var due = new List<int>();
        var window = PlayToggling(away, home, seed, atWindow: true, due);
        while (window.AdvancePitch() != AdvancePitchResult.Finished) { }
        Assert.True(due.Count > 20);   // 打席の途中で何度も替わった試合になっている
        var boundary = PlayToggling(away, home, seed, atWindow: false, due);
        while (boundary.AdvancePitch() != AdvancePitchResult.Finished) { }
        Assert.Equal(Digest(boundary), Digest(window));
    }

    /// <summary>保存→復元: 打席の途中で入れ替えた試合を決定列から解き直しても、そのまま続けた試合と同じ。</summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void SaveAndRestore_AfterMidAtBatSwaps_ReproducesTheSameGame(ulong seed)
    {
        var (away, home) = SkewedTeams(seed);
        var live = PlayToggling(away, home, seed, atWindow: true, new List<int>(), stopAfterPa: 23);
        var save = live.Save();
        while (live.AdvancePitch() != AdvancePitchResult.Finished) { }
        var liveResult = live.BuildResult();

        var (away2, home2) = SkewedTeams(seed);
        var resumed = GameReplay.Restore(away2, home2, new GameContext { CapturePitches = true }, save);
        while (resumed.Steps.MoveNext()) { }
        var result = GameEngine.BuildResult(resumed.Progress);
        string Lines(GameResult r) => string.Join("|", r.Log.Select(e => $"{e.Inning}{(e.IsTop ? 'T' : 'B')}:{e.Result}:{e.RunsScored}:{e.PitchLog?.Count}"))
            + $"E{r.AwayErrors}/{r.HomeErrors}F{string.Join(",", r.HomeFielding)}";
        Assert.Equal(Lines(liveResult), Lines(result));
    }

    /// <summary>
    /// 遊撃手を控えの守備のうまい選手へ（issue の再現手順）: 打席の途中の窓で替えても、その打席の頭で替えておいたのと同じ結果になる。
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    [InlineData(4UL)]
    [InlineData(5UL)]
    [InlineData(6UL)]
    public void ShortstopDefensiveSubMidAtBat_ResolvesLikeSubAtTheStartOfThatAtBat(ulong seed)
    {
        var (away, home0) = Teams(seed);
        var ss = home0.BattingOrder.First(p => p.Position == FieldPosition.Shortstop);
        var weakSs = ss with { Fielding = 1, Catching = 1, ArmStrength = 1 };
        var sub = ss with { SourceId = 900, Name = "守備固め", Fielding = 99, Catching = 99, ArmStrength = 99 };
        var home = home0 with
        {
            BattingOrder = home0.BattingOrder.Select(p => p.Position == FieldPosition.Shortstop ? weakSs : p).ToList(),
            Reserves = home0.Reserves.Concat(new[] { sub }).ToList(),
        };

        // 2打席目以降で、最初に2球目の窓まで続いた打席（1回表の2人目以降＝自校の守り）で替える
        MatchProgression Play(int? subAtPa, bool atWindow, out int paUsed)
        {
            var prog = new MatchProgression(away, home, new GameContext { CapturePitches = true }, seed);
            var pas = 0;
            paUsed = -1;
            var done = false;
            for (var guard = 0; guard < 40000; guard++)
            {
                if (!atWindow && !done && subAtPa == pas && pas > 0)
                {
                    Assert.True(prog.DefensiveSub(false, prog.SubstitutionOptions(false).Lineup.First(p => p.Position == FieldPosition.Shortstop), sub));
                    done = true;
                }
                var r = prog.AdvancePitch();
                if (r == AdvancePitchResult.Finished) break;
                if (r == AdvancePitchResult.PlateAppearance) pas++;
                else if (r == AdvancePitchResult.Pitch && atWindow && !done && pas > 0
                    && prog.CurrentAtBat is { IsTop: true, PitchNumberInPa: 2 })
                {
                    Assert.True(prog.DefensiveSub(false, prog.SubstitutionOptions(false).Lineup.First(p => p.Position == FieldPosition.Shortstop), sub));
                    done = true;
                    paUsed = pas;
                }
            }
            return prog;
        }

        var window = Play(null, atWindow: true, out var pa);
        Assert.True(pa > 0);
        var boundary = Play(pa, atWindow: false, out _);
        Assert.Equal(Digest(boundary), Digest(window));
    }
}
