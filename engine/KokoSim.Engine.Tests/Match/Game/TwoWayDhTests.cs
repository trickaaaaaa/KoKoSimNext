using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 大谷ルール（公認野球規則5.11(b)・issue #2330）。先発投手が DH の打順にも入る。投手を降りても DH として残り再登板はできない。
/// DH に代打・代走が出ても投手は続ける。一度退いた役には戻れない。
/// </summary>
public sealed class TwoWayDhTests
{
    private static Player At(FieldPosition pos, string name) => new() { Position = pos, Name = name, Contact = 50 };

    private static readonly Player Ace = At(FieldPosition.Pitcher, "大谷") with { Pitching = PitcherAttributes.LeagueAverage, Contact = 80 };

    private static Team MakeTwoWay(IEnumerable<Player>? bench = null)
    {
        var fielders = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        }.Select(p => At(p, $"{p}先発")).ToList();
        var order = new List<Player>(fielders);
        order.Insert(3, Ace); // 4番・投手兼DH
        return new Team
        {
            Name = "テスト校",
            BattingOrder = order,
            DhSlot = 3,
            StartingPitcher = Ace,
            Reserves = bench?.ToList() ?? new List<Player>(),
        };
    }

    [Fact]
    public void StartingPitcherInTheDhSlot_IsTwoWay()
    {
        var s = new TeamState(MakeTwoWay());
        Assert.True(s.IsTwoWay);
        Assert.True(s.TwoWayStillPitching);
        Assert.True(s.TwoWayStillBatting);
        Assert.Equal("大谷", s.CurrentPitcher.Name);
        Assert.Equal("大谷", s.CurrentLineup[3].Name);
    }

    [Fact]
    public void AfterLeavingTheMound_StaysAsDh_AndCannotPitchAgain()
    {
        var reliever = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { reliever }));
        Assert.True(s.ChangePitcherTo(reliever));

        Assert.Equal("二番手", s.CurrentPitcher.Name);
        Assert.Equal("大谷", s.CurrentLineup[3].Name);   // DH として打順に残る
        Assert.True(s.UsesDh);
        Assert.False(s.IsRetired(Ace));
        Assert.False(s.MayPitch(Ace));                    // 再登板はできない
        Assert.False(s.TwoWayStillPitching);
        Assert.False(s.PromoteDhToMound());               // DH から登板させる交代も弾く
    }

    [Fact]
    public void PinchHitterForTheDh_KeepsHimPitching()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var s = new TeamState(MakeTwoWay(new[] { ph }));
        for (var i = 0; i < 3; i++) s.NextBatter(); // 4番（大谷）の手前まで
        Assert.Equal("大谷", s.PeekBatter().Name);
        Assert.True(s.PinchHitNext(ph));

        Assert.Equal("代打", s.CurrentLineup[3].Name);    // 代打が新しい DH
        Assert.Equal("大谷", s.CurrentPitcher.Name);      // 投手は続ける
        Assert.False(s.IsRetired(Ace));
        Assert.True(s.UsesDh);
        Assert.False(s.TwoWayStillBatting);
        Assert.True(s.TwoWayStillPitching);
    }

    [Fact]
    public void LeavingBothRoles_RetiresHim()
    {
        var ph = At(FieldPosition.LeftField, "代打");
        var reliever = At(FieldPosition.Pitcher, "二番手") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { ph, reliever }));
        for (var i = 0; i < 3; i++) s.NextBatter();
        Assert.True(s.PinchHitNext(ph));
        Assert.True(s.ChangePitcherTo(reliever));
        Assert.True(s.IsRetired(Ace));
        Assert.False(s.MayPitch(Ace));
    }

    [Fact]
    public void FineGrainedSubstitutions_AreRejectedWhileHePitches()
    {
        var bench = At(FieldPosition.Pitcher, "控え") with { Pitching = PitcherAttributes.LeagueAverage };
        var s = new TeamState(MakeTwoWay(new[] { bench }));
        Assert.False(s.ReleaseDh(FieldPosition.LeftField));                 // 本人（DH）を守備へ
        Assert.False(s.ConvertPitcherAndRelieve(FieldPosition.LeftField, bench)); // 本人を守備へ回して継投
        Assert.False(s.RelieveWith(s.CurrentLineup[0]));                    // 野手を登板させる
        Assert.Equal("大谷", s.CurrentPitcher.Name);
    }

    [Fact]
    public void OrdinaryDhTeam_IsNotTwoWay()
    {
        var t = MakeTwoWay() with { StartingPitcher = At(FieldPosition.Pitcher, "別の先発") with { Pitching = PitcherAttributes.LeagueAverage } };
        Assert.False(new TeamState(t).IsTwoWay);
    }

    [Fact]
    public void DhStartsIn2026()
    {
        var m = new ModernRules();
        Assert.False(m.DhEnabled(2025));
        Assert.True(m.DhEnabled(2026));
    }
}
