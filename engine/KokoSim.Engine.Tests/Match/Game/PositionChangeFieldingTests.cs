using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 試合中に守る位置が変わった自校の選手は、就いた位置の適性で守備力を作り直す（issue #2463）。
/// 采配AIの配置の評価（issue #2474）も、自校では位置ごとの実効守備力を読む。相手校は地力のまま（#1268）。
/// </summary>
public sealed class PositionChangeFieldingTests
{
    private static readonly FieldPosition[] EightFieldPos =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
        FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
    };

    private const int CatcherSlot = 0, ShortstopSlot = 4, LeftSlot = 5, RightSlot = 7, PitcherSlot = 8;

    private static DevelopingPlayer Dp(int id, FieldPosition natural, int fielding = 55)
    {
        var p = new DevelopingPlayer { Id = id, Name = $"選手{id}", UniformNumber = id };
        PitcherRoleResolver.SeedAptitudeForRole(p, natural == FieldPosition.Pitcher);
        p.SetLevel(AbilityKind.Fielding, fielding);
        foreach (var pos in EightFieldPos) p.SetAptitude(pos, pos == natural ? 90 : 15);
        p.SetAptitude(FieldPosition.Pitcher, natural == FieldPosition.Pitcher ? 95 : 5);
        return p;
    }

    /// <summary>自校: 8人が本職に就き、9番が投手。控えは捕手・遊撃手・投手が1人ずつ（id 10・11・12）。</summary>
    private sealed class Own
    {
        public readonly Dictionary<int, DevelopingPlayer> ById = new();
        public readonly TeamState State;

        public Own(bool dh = false)
        {
            var slots = new List<LineupSlot>(9);
            for (var i = 0; i < 8; i++) slots.Add(new LineupSlot(Add(Dp(i + 1, EightFieldPos[i])), EightFieldPos[i]));
            var pitcher = Add(Dp(9, FieldPosition.Pitcher));
            // UI は DH の枠に投手を渡す（LineupSettingState.ToLineupSpec）。id 13 は遊撃が本職の DH。
            slots.Add(new LineupSlot(dh ? Add(Dp(13, FieldPosition.Shortstop)) : pitcher, FieldPosition.Pitcher));
            var reserves = new[]
            {
                Add(Dp(10, FieldPosition.Catcher)), Add(Dp(11, FieldPosition.Shortstop, 70)), Add(Dp(12, FieldPosition.Pitcher)),
            };
            State = new TeamState(RosterTeamBuilder.BuildFromLineup(dh
                ? new LineupSpec(slots, DhSlot: 8, StartingPitcher: pitcher, Reserves: reserves)
                : new LineupSpec(slots, Reserves: reserves)));
        }

        private DevelopingPlayer Add(DevelopingPlayer p) => ById[p.Id] = p;

        public Player Reserve(int id) => State.Reserves.Single(p => p.SourceId == id);
        public Player At(FieldPosition pos) => State.PlayerAtPosition(pos)!;

        /// <summary>守備に就いている全員の守備力が、いまの位置の実効守備力と一致する。</summary>
        public void AssertEveryoneMatchesPosition()
        {
            foreach (var pos in EightFieldPos.Append(FieldPosition.Pitcher))
            {
                var p = At(pos);
                Assert.Equal(pos, p.Position);
                Assert.Equal(EffectiveFielding.Rank(ById[p.SourceId!.Value], pos, new FieldingCoefficients()), p.Fielding);
            }
        }
    }

    // ===== 就いた位置の実効守備力になる =====

    [Fact]
    public void DefensiveSub_ReserveCatcher_FieldsAsCatcher()
    {
        var own = new Own();
        Assert.True(own.State.DefensiveSub(own.At(FieldPosition.Catcher), own.Reserve(10)));
        Assert.Equal(10, own.At(FieldPosition.Catcher).SourceId);
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void Swap_BothFieldAtTheirNewPosition()
    {
        var own = new Own();
        Assert.True(own.State.SwapDefensivePositions(ShortstopSlot, LeftSlot));
        own.AssertEveryoneMatchesPosition();
        // 元の位置へ戻せば元の値に戻る。
        Assert.True(own.State.SwapDefensivePositions(ShortstopSlot, LeftSlot));
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void PinchHitter_StayingIn_FieldsAtInheritedPosition()
    {
        var own = new Own();
        Assert.True(own.State.SubstituteForTest(CatcherSlot, own.Reserve(10)));
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void PinchRunner_StayingIn_FieldsAtInheritedPosition()
    {
        var own = new Own();
        Assert.True(own.State.PinchRunFor(own.State.CurrentLineup[ShortstopSlot], own.Reserve(11)));
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void FielderRelief_BothMenFieldAtTheirNewPosition()
    {
        var own = new Own();
        Assert.True(own.State.RelieveWith(own.At(FieldPosition.RightField), null, allowBenchBackfill: false));
        Assert.Equal(9, own.At(FieldPosition.RightField).SourceId);
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void ConvertAndRelieve_BothMenFieldAtTheirNewPosition()
    {
        var own = new Own();
        Assert.True(own.State.ConvertPitcherAndRelieve(FieldPosition.LeftField, own.Reserve(12)));
        Assert.Equal(9, own.At(FieldPosition.LeftField).SourceId);
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void ReserveFielderOnMound_FieldsAsPitcher()
    {
        var own = new Own();
        Assert.True(own.State.ChangePitcherTo(own.Reserve(10)));
        own.AssertEveryoneMatchesPosition();
    }

    [Theory]
    [InlineData(0)]   // DH が登板し、先発は左翼へ残る
    [InlineData(1)]   // 右翼手が登板し、DH が右翼へ
    [InlineData(2)]   // 右翼手が登板し、先発が右翼へ残る
    [InlineData(3)]   // 先発が左翼へ、控え投手が登板
    [InlineData(4)]   // DH が遊撃へ就く（従来から正しい経路）
    public void DhGame_EveryRouteOutOfDh_FieldsAtTheNewPosition(int route)
    {
        var own = new Own(dh: true);
        var st = own.State;
        Assert.True(route switch
        {
            0 => st.PromoteDhToMound(FieldPosition.LeftField),
            1 => st.RelieveWith(own.At(FieldPosition.RightField), null, allowBenchBackfill: false),
            2 => st.RelieveWith(own.At(FieldPosition.RightField), null, allowBenchBackfill: false, starterToField: true),
            3 => st.ConvertPitcherAndRelieve(FieldPosition.LeftField, own.Reserve(12)),
            _ => st.ReleaseDh(FieldPosition.Shortstop),
        });
        Assert.False(st.UsesDh);
        own.AssertEveryoneMatchesPosition();
    }

    /// <summary>空いた守備を埋める控えは、その位置を守れる選手から選ぶ（中堅としての守備力で比べない）。</summary>
    [Fact]
    public void FielderRelief_BackfillPicksTheReserveWhoCanPlayThatPosition()
    {
        var own = new Own();
        Assert.True(own.State.RelieveWith(own.At(FieldPosition.Shortstop),
            new ReliefBackfillCoefficients { BaseFieldingMargin = 1, BattingRetentionWeight = 0 }));
        Assert.Equal(11, own.At(FieldPosition.Shortstop).SourceId);
        own.AssertEveryoneMatchesPosition();
    }

    // ===== 降板時の球数・疲労は、守備へ回っても本人に残る（#235・#1742） =====

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FormerPitcher_ReturningToMound_KeepsPitchesAndFatigue(bool movedAgainInField)
    {
        var own = new Own();
        var st = own.State;
        st.NoteInning(3);
        st.AddPitches(47);
        var fatigue = st.FatiguePitches;
        Assert.True(st.RelieveWith(own.At(FieldPosition.RightField), null, allowBenchBackfill: false));
        Assert.Equal(0, st.PitchesThrown);
        if (movedAgainInField) Assert.True(st.SwapDefensivePositions(PitcherSlot, LeftSlot));

        st.NoteInning(6);
        var former = st.CurrentLineup.Single(p => p.SourceId == 9);
        Assert.True(st.RelieveWith(former, null, allowBenchBackfill: false));

        Assert.Equal(9, st.CurrentPitcher.SourceId);
        Assert.Equal(47, st.PitchesThrown);
        Assert.Equal(fatigue, st.FatiguePitches);
        own.AssertEveryoneMatchesPosition();
    }

    [Fact]
    public void TiredFormerPitcher_IsNotOfferedToTheAi()
    {
        var own = new Own();
        var st = own.State;
        st.NoteInning(5);
        st.AddPitches(200);
        Assert.True(st.RelieveWith(own.At(FieldPosition.RightField), null, allowBenchBackfill: false));

        Assert.DoesNotContain(st.ReliefCandidatesForAi(new FatigueCoefficients(), 7), p => p.SourceId == 9);
    }

    // ===== 相手校は地力のまま（表を持たない） =====

    [Fact]
    public void OpponentWithoutTable_KeepsRawFielding()
    {
        var order = EightFieldPos.Select((pos, i) => new Player { Name = $"相{i}", Position = pos, Fielding = 40 + i, SourceId = i + 1 })
            .Append(new Player { Name = "相投", Position = FieldPosition.Pitcher, Fielding = 33, SourceId = 9 }).ToList();
        var sub = new Player { Name = "控", Position = FieldPosition.CenterField, Fielding = 61, SourceId = 10 };
        var st = new TeamState(new Team { Name = "相手", BattingOrder = order, PitcherSlot = 8, Reserves = new[] { sub } });

        Assert.True(st.SwapDefensivePositions(ShortstopSlot, LeftSlot));
        Assert.True(st.DefensiveSub(st.PlayerAtPosition(FieldPosition.Catcher)!, sub));
        Assert.True(st.RelieveWith(st.PlayerAtPosition(FieldPosition.RightField)!, null, allowBenchBackfill: false));

        Assert.Equal(45, st.PlayerAtPosition(FieldPosition.Shortstop)!.Fielding);
        Assert.Equal(44, st.PlayerAtPosition(FieldPosition.LeftField)!.Fielding);
        Assert.Equal(61, st.PlayerAtPosition(FieldPosition.Catcher)!.Fielding);
        Assert.Equal(33, st.PlayerAtPosition(FieldPosition.RightField)!.Fielding);
        Assert.Equal(47, st.CurrentPitcher.Fielding);
    }

    /// <summary>転任で旧校をAI校へ写すとき、位置ごとの表は持ち込まない（AI校は地力＋適性で評価する・保存すると消える値）。</summary>
    [Fact]
    public void ConvertedToAiSchool_DropsThePositionTable()
    {
        var dp = Dp(1, FieldPosition.Shortstop, 60);
        Assert.NotNull(RosterTeamBuilder.ToPlayer(dp, FieldPosition.Shortstop).FieldingByPosition);
        var ai = TransferRosterConversion.ToAiPlayer(dp, yearIndex: 1);
        Assert.Null(ai.Snapshot.FieldingByPosition);
        Assert.Equal(60, ai.Snapshot.Fielding);
    }

    // ===== 采配AI（委任）の守備位置の入替と守備固め =====

    private static AiTacticsBrain Brain()
        => new(new AiProfile(100, 5, SchoolStyle.Standard));

    private static bool SwapsOnAnySeed(TeamState st, out (int A, int B)? pick)
    {
        var lineup = st.CurrentLineup;
        var s = new DefenseSwapSituation(7, 9, 1, lineup, Enumerable.Range(0, 9).Select(st.IsSwappableDefenseSlot).ToList());
        pick = null;
        for (ulong seed = 1; seed <= 20 && pick is null; seed++) pick = Brain().CallDefenseSwap(s, new Xoshiro256Random(seed));
        return pick is not null;
    }

    /// <summary>issue #2474 の再現: 地力は低いが遊撃が本職の選手と、地力は高いが遊撃が苦手な左翼手を入れ替えない。</summary>
    [Fact]
    public void Delegated_DoesNotSwapIntoAWorseFit()
    {
        var slots = new List<LineupSlot>(9);
        for (var i = 0; i < 8; i++)
        {
            var dp = Dp(i + 1, EightFieldPos[i], 50);
            foreach (var pos in EightFieldPos) dp.SetAptitude(pos, 50);
            if (i == ShortstopSlot) { dp.SetLevel(AbilityKind.Fielding, 60); dp.SetAptitude(FieldPosition.Shortstop, 80); }
            if (i == LeftSlot)
            {
                dp.SetLevel(AbilityKind.Fielding, 75);
                foreach (var pos in EightFieldPos) dp.SetAptitude(pos, 20);
                dp.SetAptitude(FieldPosition.LeftField, 90);
            }
            slots.Add(new LineupSlot(dp, EightFieldPos[i]));
        }
        slots.Add(new LineupSlot(Dp(9, FieldPosition.Pitcher), FieldPosition.Pitcher));
        var st = new TeamState(RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots)));

        Assert.False(SwapsOnAnySeed(st, out var pick), $"入替 {pick} が出た");
    }

    /// <summary>配置が崩れていれば（遊撃手と左翼手が逆）、位置ごとの実効守備力を見て元へ戻す。</summary>
    [Fact]
    public void Delegated_FixesABrokenAlignment()
    {
        var own = new Own();
        Assert.False(SwapsOnAnySeed(own.State, out _));   // 全員が本職のままなら動かさない
        Assert.True(own.State.SwapDefensivePositions(ShortstopSlot, LeftSlot));
        Assert.True(SwapsOnAnySeed(own.State, out var pick));
        Assert.Equal((ShortstopSlot, LeftSlot), pick);
    }

    /// <summary>守備固めは、穴になった位置を守れる控えを出す（中堅としての守備力で選ばない）。</summary>
    [Fact]
    public void DefensiveSub_PicksTheReserveWhoFieldsThatPositionBetter()
    {
        var catcher = Dp(1, FieldPosition.Catcher, 20);
        catcher.SetAptitude(FieldPosition.Catcher, 30);
        var slots = new List<LineupSlot> { new(catcher, FieldPosition.Catcher) };
        for (var i = 1; i < 8; i++) slots.Add(new LineupSlot(Dp(i + 1, EightFieldPos[i], 60), EightFieldPos[i]));
        slots.Add(new LineupSlot(Dp(9, FieldPosition.Pitcher), FieldPosition.Pitcher));
        // 中堅手（地力75）は捕手が苦手、控え捕手（地力60）は捕手が本職。
        var reserves = new[] { Dp(10, FieldPosition.CenterField, 75), Dp(11, FieldPosition.Catcher, 60) };
        var st = new TeamState(RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots, Reserves: reserves)));

        var call = new StandardTacticsBrain().CallDefensiveSub(
            new SubstitutionSituation(9, 9, 0, 2, null, null, null, st.CurrentLineup[0], false, st.CurrentLineup, st.Reserves)
            { DefenseSlotSwappable = Enumerable.Range(0, 9).Select(st.IsSwappableDefenseSlot).ToList() },
            new Xoshiro256Random(1));

        Assert.NotNull(call);
        Assert.Equal(1, call!.Value.Out.SourceId);
        Assert.Equal(11, call.Value.Sub.SourceId);
    }
}
