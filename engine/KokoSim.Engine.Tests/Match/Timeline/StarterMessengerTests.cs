using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 伝令役にスタメンも出せる（issue #2305・オーナー決定 2026-12-12）。部員10人の新設校は DH を使うと控えが0人になり、
/// 伝令役に選べる選手が居ないまま記録員が走っていた。
/// <list type="bullet">
/// <item>守備伝令：DH の選手（守備の間はベンチに居る）を候補に足す。</item>
/// <item>攻撃伝令：打者本人と塁上の走者以外のスタメン（ネクストを含む）を候補に足す。</item>
/// <item>足すのは控え→退いた選手の並びの後ろ＝既存の決定列（#718）の添字は同じ人を指す。</item>
/// <item>主将の上乗せはベンチの主将だけ（スタメンの主将は普通の伝令役＝上限1.4）。</item>
/// </list>
/// </summary>
public sealed class StarterMessengerTests
{
    private static Player P(FieldPosition pos, string name, int leadership = 50, int grade = 0) => new()
    {
        Position = pos, Name = name, Leadership = leadership, Grade = grade,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Player Rp(string name) => P(FieldPosition.Pitcher, name) with { Pitching = PitcherAttributes.LeagueAverage };

    /// <summary>DH 制・控え0人（新設校の部員10人＝スタメン9人＋DH の先発投手）。</summary>
    private static Team TenMenWithDh(string n, Player? captain = null, IReadOnlyList<Player>? reserves = null)
    {
        var order = new List<Player>
        {
            P(FieldPosition.Catcher, n + "捕"), P(FieldPosition.FirstBase, n + "一"),
            P(FieldPosition.SecondBase, n + "二"), P(FieldPosition.ThirdBase, n + "三"),
            P(FieldPosition.Shortstop, n + "遊"), P(FieldPosition.LeftField, n + "左"),
            P(FieldPosition.CenterField, n + "中"), P(FieldPosition.RightField, n + "右"),
            P(FieldPosition.DesignatedHitter, n + "指"),
        };
        return new Team
        {
            Name = n,
            BattingOrder = order,
            DhSlot = 8,
            StartingPitcher = Rp(n + "先発P"),
            Reserves = reserves ?? new List<Player>(),
            Captain = captain,
        };
    }

    private static IEnumerable<string> Names(IEnumerable<Player> ps) => ps.Select(p => p.Name);

    [Fact]
    public void TenMenWithDh_HasNoBenchCandidates()
    {
        var ts = new TeamState(TenMenWithDh("H"));
        Assert.Empty(ts.MessengerCandidates);   // 前提: 従来の候補（控え＋退いた選手）は0人＝記録員が走っていた
    }

    [Fact]
    public void DefenseTimeout_OffersTheDh_Only()
    {
        var ts = new TeamState(TenMenWithDh("H"));
        Assert.Equal(new[] { "H指" }, Names(ts.MessengerCandidatesFor(asOffense: false)));
    }

    [Fact]
    public void OffenseTimeout_OffersStartersButNotTheBatter()
    {
        var ts = new TeamState(TenMenWithDh("H"));
        var batter = ts.PeekBatter().Name;   // 1番＝捕
        var names = Names(ts.MessengerCandidatesFor(asOffense: true)).ToList();

        Assert.DoesNotContain(batter, names);
        Assert.Contains("H一", names);        // ネクスト（2番）も出せる
        Assert.Contains("H指", names);        // DH も打順の中の1人として出せる
        Assert.Contains("H先発P", names);     // DH 制の投手（打順外）は最後
        Assert.Equal("H先発P", names.Last());
        Assert.Equal(9, names.Count);         // 10人−打者1人
    }

    [Fact]
    public void OffenseTimeout_SkipsRunnersOnBase()
    {
        var ts = new TeamState(TenMenWithDh("H"));
        var runners = new[] { ts.CurrentLineup[4], ts.CurrentLineup[6] };   // 遊・中が塁上
        var names = Names(ts.MessengerCandidatesFor(asOffense: true, runners)).ToList();

        Assert.DoesNotContain("H遊", names);
        Assert.DoesNotContain("H中", names);
        Assert.DoesNotContain(ts.PeekBatter().Name, names);
        Assert.Equal(7, names.Count);
    }

    [Fact]
    public void Starters_AreAppended_AfterTheBench_SoOldIndicesKeepTheirPlayer()
    {
        var reserves = new[] { P(FieldPosition.FirstBase, "H控1"), P(FieldPosition.LeftField, "H控2") };
        var ts = new TeamState(TenMenWithDh("H", reserves: reserves));
        Assert.True(ts.DefensiveSub(ts.CurrentLineup[5], ts.Reserves.First(r => r.Name == "H控2")));   // 左が退く

        var bench = Names(ts.MessengerCandidates).ToList();
        foreach (var asOffense in new[] { true, false })
        {
            var all = Names(ts.MessengerCandidatesFor(asOffense)).ToList();
            Assert.Equal(bench, all.Take(bench.Count));   // 先頭は従来の並びのまま（決定列の添字が同じ人を指す）
            Assert.True(all.Count > bench.Count);
        }
    }

    [Fact]
    public void CallTimeout_OnDefense_CanSendTheDh()
    {
        var progress = GameEngine.NewProgress(TenMenWithDh("A"), TenMenWithDh("H"), new GameContext(), new Xoshiro256Random(5));
        var home = progress.Home;
        // 1回表＝後攻（home）は守備。候補は DH だけ＝添字0。
        Assert.Equal(2, SubstitutionCommands.CallTimeout(progress, teamIsAway: false, messengerIndex: 0));
        Assert.Equal("H指", home.DefenseMessenger?.Name);
        Assert.False(home.DefenseMessengerFromBench);
    }

    [Fact]
    public void CallTimeout_OnOffense_CanSendTheNextBatter()
    {
        var progress = GameEngine.NewProgress(TenMenWithDh("A"), TenMenWithDh("H"), new GameContext(), new Xoshiro256Random(5));
        var away = progress.Away;
        var cands = SubstitutionCommands.MessengerCandidates(progress, teamIsAway: true, asOffense: true);
        var idx = cands.ToList().FindIndex(p => p.Name == "A一");   // 1回表の打者は1番（捕）＝ネクストの一

        Assert.Equal(1, SubstitutionCommands.CallTimeout(progress, teamIsAway: true, idx));
        Assert.Equal("A一", away.OffenseMessenger?.Name);
    }

    [Fact]
    public void StarterCaptain_IsAnOrdinaryMessenger_BenchCaptainKeepsTheBonus()
    {
        var c = new TacticsCoefficients();
        var pc = new PersonalityCoefficients();
        var strongLeader = P(FieldPosition.DesignatedHitter, "H指", leadership: 99, grade: 3) with { Mental = 99 };
        var receiver = Rp("投");

        // スタメンの主将（DH）：ベンチに居ない＝主将の上乗せなし（呼び手は captain を渡さない）。
        var ts = new TeamState(TenMenWithDh("H", captain: null));
        ts.StartDefenseCalm(3, ts.MessengerCandidatesFor(asOffense: false)[0]);
        Assert.False(ts.DefenseMessengerFromBench);
        var starter = TimeoutMessenger.Factor(strongLeader, receiver, toPitcher: true, c, pc, captain: null);
        Assert.True(starter <= c.MessengerFactorMax + 1e-9, $"スタメンの主将の係数 {starter} が上限 {c.MessengerFactorMax} を超えた");

        // ベンチの主将：上乗せ込みで 1.4 を超えて 2.4 まで届く（#860 B のまま）。
        var bench = TimeoutMessenger.Factor(strongLeader, receiver, toPitcher: true, c, pc, captain: strongLeader);
        Assert.True(bench > c.MessengerFactorMax, $"ベンチの主将の係数 {bench} が上乗せされていない");
        Assert.True(bench <= c.CaptainMessengerFactorMax + 1e-9);
    }

    [Fact]
    public void BenchMessenger_IsFlaggedFromBench()
    {
        var reserves = new[] { P(FieldPosition.FirstBase, "H控1") };
        var ts = new TeamState(TenMenWithDh("H", reserves: reserves));
        ts.StartOffenseCalm(3, ts.MessengerCandidates[0]);
        Assert.True(ts.OffenseMessengerFromBench);
        ts.StartOffenseCalm(3, null);
        Assert.False(ts.OffenseMessengerFromBench);
    }
}
