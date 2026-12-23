using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// 旧セーブの読み込みで足りない値を埋めるとき、選手ごとに違う乱数を配ること（issue #2492）。
/// 入部予定者とスカウト候補は、入部するまで選手ID が全員 0 なので、ID を鍵にすると全員が同じ値になる。
/// </summary>
public sealed class SaveFillTargetsTests
{
    private static SaveState State()
    {
        var s = SaveTestFixtures.BuildRichState();
        Assert.True(s.Incoming!.Players.Count >= 5 && s.Scouting!.Candidates.Count >= 3, "素材の人数が足りない");
        Assert.All(s.Incoming.Players, p => Assert.Equal(0, p.Id));   // 前提: 入部前は採番されていない
        return s;
    }

    private static List<DevelopingPlayer> Incoming(SaveState s) => s.Incoming!.Players.ToList();
    private static List<DevelopingPlayer> Candidates(SaveState s) => s.Scouting!.Candidates.Select(c => c.Player).ToList();

    private static void FillAll(SaveState s)
    {
        foreach (var p in s.Roster.Concat(Incoming(s)).Concat(Candidates(s))) p.Hidden = HiddenTraits.Empty;
        HiddenTraitSaveFill.Apply(s, Array.Empty<string>());
        DeliveryQuirkSaveMigration.Apply(s);
        PitcherSenseSaveMigration.Apply(s);
    }

    [Fact]
    public void EveryPlayerGetsItsOwnKey_AndRosterKeysStayTheSame()
    {
        var s = State();
        var keys = SaveFillTargets.OwnPlayers(s).ToList();

        Assert.Equal(s.Roster.Count + Incoming(s).Count + Candidates(s).Count, keys.Count);
        Assert.Equal(keys.Count, keys.Select(k => k.Key).Distinct().Count());
        for (var i = 0; i < s.Roster.Count; i++)   // 部員の鍵＝選手ID（直す前と同じ＝読み込んだときの値が変わらない）
        {
            Assert.Same(s.Roster[i], keys[i].Player);
            Assert.Equal((ulong)(uint)s.Roster[i].Id, keys[i].Key);
        }
    }

    [Fact]
    public void IncomingAndCandidates_GetDifferentValues()
    {
        var s = State();
        FillAll(s);

        foreach (var group in new[] { Incoming(s), Candidates(s) })
        {
            var trait = HiddenTraitCatalog.All[0];
            Assert.True(group.Select(p => p.Hidden.Get(trait)).Distinct().Count() >= group.Count - 1, "隠し能力が揃っている");
            Assert.True(group.Select(p => p.SpinTiltQuirkDeg).Distinct().Count() >= group.Count - 1, "投げ方の癖が揃っている");
            // 投手センスは整数なので少しは重なる。直す前は個体差が全員同じで、能力の差だけが残っていた
            Assert.True(group.Select(p => p.PitcherSense).Distinct().Count() >= 2, "投手センスが揃っている");
        }
    }

    [Fact]
    public void SameSave_GivesTheSameValuesEveryTime()
    {
        SaveState a = State(), b = State();
        FillAll(a);
        FillAll(b);

        foreach (var pick in new Func<SaveState, List<DevelopingPlayer>>[] { s => s.Roster, Incoming, Candidates })
        {
            var x = pick(a);
            var y = pick(b);
            for (var i = 0; i < x.Count; i++) Assert.Empty(ObjectProbe.Diff(x[i], y[i]));
        }
    }
}
