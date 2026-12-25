using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

public sealed class GameEngineTests
{
    private static Player Runner(int speed = 50) => new() { Speed = speed };
    private static readonly BaserunningCoefficients BR = new();

    // --- 走塁モデル ---

    [Fact]
    public void HomeRun_WithBasesLoaded_ScoresFour_AndClearsBases()
    {
        var bases = new BaseState { First = Runner(), Second = Runner(), Third = Runner() };
        var (runs, extra) = BaserunningModel.Apply(
            bases, PlateAppearanceResult.HomeRun, Runner(), 0, BR, new Xoshiro256Random(1));
        Assert.Equal(4, runs);
        Assert.Equal(0, extra);
        Assert.Equal(0, bases.RunnerCount);
    }

    [Fact]
    public void Triple_ScoresAllRunners_AndBatterToThird()
    {
        var bases = new BaseState { First = Runner(), Second = Runner() };
        var (runs, _) = BaserunningModel.Apply(
            bases, PlateAppearanceResult.Triple, Runner(), 0, BR, new Xoshiro256Random(1));
        Assert.Equal(2, runs);
        Assert.NotNull(bases.Third);
        Assert.Null(bases.First);
        Assert.Null(bases.Second);
    }

    [Fact]
    public void Walk_BasesLoaded_ForcesInOneRun()
    {
        var bases = new BaseState { First = Runner(), Second = Runner(), Third = Runner() };
        var (runs, _) = BaserunningModel.Apply(
            bases, PlateAppearanceResult.Walk, Runner(), 1, BR, new Xoshiro256Random(1));
        Assert.Equal(1, runs);
        Assert.Equal(3, bases.RunnerCount); // 依然として満塁
    }

    [Fact]
    public void Walk_RunnerOnFirstOnly_NoRun()
    {
        var bases = new BaseState { First = Runner() };
        var (runs, _) = BaserunningModel.Apply(
            bases, PlateAppearanceResult.Walk, Runner(), 0, BR, new Xoshiro256Random(1));
        Assert.Equal(0, runs);
        Assert.NotNull(bases.First);
        Assert.NotNull(bases.Second);
    }

    [Fact]
    public void InPlayOut_WithTwoOuts_NoAdvance()
    {
        var bases = new BaseState { Third = Runner() };
        var (runs, extra) = BaserunningModel.Apply(
            bases, PlateAppearanceResult.InPlayOut, Runner(), 2, BR, new Xoshiro256Random(1));
        Assert.Equal(0, runs);
        Assert.Equal(0, extra);
        Assert.NotNull(bases.Third);
    }

    // --- チーム状態 ---

    [Fact]
    public void TeamState_BattingOrderRotatesAndWraps()
    {
        var team = BuildTeam("T");
        var state = new TeamState(team);
        var first9 = new List<Player>();
        for (var i = 0; i < 9; i++) first9.Add(state.NextBatter());
        Assert.Equal(first9[0], state.NextBatter()); // 10人目=1番に戻る
    }

    [Fact]
    public void TeamState_PitcherChangeSwapsAndResetsCount()
    {
        var team = BuildTeam("T");
        var state = new TeamState(team);
        var starter = state.CurrentPitcher;
        state.AddPitches(100);
        Assert.True(state.TryChangePitcher());
        Assert.NotEqual(starter, state.CurrentPitcher);
        Assert.Equal(0, state.PitchesThrown);
        Assert.Equal(1, state.PitcherChanges);
    }

    // --- 試合エンジン ---

    [Fact]
    public void Game_ProducesValidResult()
    {
        var ctx = new GameContext();
        for (ulong seed = 0; seed < 30; seed++)
        {
            var r = GameEngine.Play(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(seed));
            Assert.True(r.InningsPlayed >= ctx.RegulationInnings);
            Assert.True(r.AwayRuns >= 0 && r.HomeRuns >= 0);
            Assert.True(r.TotalPitches > 0);
            // 規定回内で決着 or 延長上限での引き分けのみ。
            if (r.InningsPlayed < ctx.MaxInnings) Assert.False(r.Tied);
        }
    }

    [Fact]
    public void Game_IsDeterministic()
    {
        var ctx = new GameContext();
        var a = GameEngine.Play(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(555));
        var b = GameEngine.Play(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(555));
        Assert.Equal(a.AwayRuns, b.AwayRuns);
        Assert.Equal(a.HomeRuns, b.HomeRuns);
        Assert.Equal(a.InningsPlayed, b.InningsPlayed);
        Assert.Equal(a.TotalPitches, b.TotalPitches);
    }

    // --- コールドゲーム（マーシールール, 設計書05 §1.3, OPEN-QUESTIONS Q18） ---

    [Theory]
    [InlineData(5, 0, 9, false)]    // 5回9点差はまだ継続
    [InlineData(5, 0, 10, true)]   // 5回10点差で成立
    [InlineData(4, 0, 15, false)]  // 4回はどれだけ点差があっても未成立（5回未満）
    [InlineData(6, 0, 6, false)]   // 7回未満は7点差では未成立
    [InlineData(7, 0, 7, true)]    // 7回7点差で成立
    [InlineData(7, 0, 6, false)]   // 7回6点差はまだ継続
    public void IsMercy_BoundaryConditions(int inning, int away, int home, bool expected)
        => Assert.Equal(expected, GameEngine.IsMercy(inning, away, home, new MercyRuleCoefficients()));

    [Fact]
    public void MercyRuleEnabled_EndsGameEarly_WhenLopsided()
    {
        // 弱小チーム相手なら早々に大差がつき、有効時は規定回(9)前に打ち切られるはずの試合を探す。
        var ctx = new GameContext { MercyRuleEnabled = true };
        var strong = BuildTeam("強豪");
        var weak = BuildWeakTeam("弱小");
        var foundMercyEnded = false;
        for (ulong seed = 0; seed < 50; seed++)
        {
            var r = GameEngine.Play(strong, weak, ctx, new Xoshiro256Random(seed));
            if (!r.MercyEnded) continue;
            foundMercyEnded = true;
            Assert.True(r.InningsPlayed < ctx.RegulationInnings || GameEngine.IsMercy(r.InningsPlayed, r.AwayRuns, r.HomeRuns, ctx.MercyRule));
            Assert.True(GameEngine.IsMercy(r.InningsPlayed, r.AwayRuns, r.HomeRuns, ctx.MercyRule));
        }
        Assert.True(foundMercyEnded, "大差の対戦カードなのにコールドが一度も成立しなかった（設定または閾値を見直す）。");
    }

    [Fact]
    public void MercyRuleDisabled_NeverSetsMercyEnded()
    {
        var ctx = new GameContext { MercyRuleEnabled = false };
        var strong = BuildTeam("強豪");
        var weak = BuildWeakTeam("弱小");
        for (ulong seed = 0; seed < 50; seed++)
        {
            var r = GameEngine.Play(strong, weak, ctx, new Xoshiro256Random(seed));
            Assert.False(r.MercyEnded);
        }
    }

    [Fact]
    public void HomeLeadingAfterTop9_DoesNotBatBottom()
    {
        // 9回表・後攻が1点リードの場面から始め、先攻が追いつけなかった試合では9回裏を行わない
        // （打席が無い＝HomeLineScore は8回ぶん・サヨナラ扱いにもならない）。
        // GameEngine の「最終回以降、後攻がリードなら裏を省く」を消すと、9回裏に1打席入って赤になる。
        var ctx = new GameContext();
        var scenario = new ScenarioStart { Inning = 9, IsTop = true, AwayScore = 0, HomeScore = 1 };
        var checkedGames = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var p = GameEngine.NewProgress(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(seed), scenarioStart: scenario);
            foreach (var _ in GameEngine.Steps(p)) { }
            var r = GameEngine.BuildResult(p);
            if (r.AwayRuns > 0) continue; // 先攻が得点した試合は裏に入るのが正しい＝対象外
            checkedGames++;
            Assert.Equal(9, r.InningsPlayed);
            Assert.Equal(8, r.HomeLineScore.Count);
            Assert.False(r.WalkoffWin);
            Assert.True(r.HomeWon);
        }
        Assert.True(checkedGames > 0, "先攻が無得点の試合が1つも無い（シード範囲を見直す）。");
    }

    /// <summary>issue #537: 5回表を終えた時点で後攻が10点差リード → 5回裏を行わず終了する。</summary>
    [Fact]
    public void MercyEnabled_HomeLeadsAfterTop5By10_EndsWithoutPlayingBottom()
    {
        var ctx = new GameContext { MercyRuleEnabled = true };
        var scenario = new ScenarioStart { Inning = 5, IsTop = false, AwayScore = 0, HomeScore = 10 };
        var p = GameEngine.NewProgress(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(1), scenarioStart: scenario);
        foreach (var _ in GameEngine.Steps(p)) { }
        var r = GameEngine.BuildResult(p);

        Assert.True(r.MercyEnded);
        Assert.Equal(5, r.InningsPlayed);
        Assert.Equal(5, r.AwayLineScore.Count);
        Assert.Equal(4, r.HomeLineScore.Count); // 5回裏は消化しない
    }

    /// <summary>issue #537: 7回表を終えた時点で後攻が7点差リード → 7回裏を行わず終了する。</summary>
    [Fact]
    public void MercyEnabled_HomeLeadsAfterTop7By7_EndsWithoutPlayingBottom()
    {
        var ctx = new GameContext { MercyRuleEnabled = true };
        var scenario = new ScenarioStart { Inning = 7, IsTop = false, AwayScore = 0, HomeScore = 7 };
        var p = GameEngine.NewProgress(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(2), scenarioStart: scenario);
        foreach (var _ in GameEngine.Steps(p)) { }
        var r = GameEngine.BuildResult(p);

        Assert.True(r.MercyEnded);
        Assert.Equal(7, r.InningsPlayed);
        Assert.Equal(7, r.AwayLineScore.Count);
        Assert.Equal(6, r.HomeLineScore.Count); // 7回裏は消化しない
    }

    /// <summary>issue #537 回帰: 先攻がコールド差でリードしている場合は、従来どおり裏を消化してから成立する。</summary>
    [Fact]
    public void MercyEnabled_AwayLeadsAfterTop5By10_StillPlaysBottom()
    {
        var ctx = new GameContext { MercyRuleEnabled = true };
        var scenario = new ScenarioStart { Inning = 5, IsTop = true, AwayScore = 10, HomeScore = 0 };
        var p = GameEngine.NewProgress(BuildTeam("A"), BuildTeam("H"), ctx, new Xoshiro256Random(3), scenarioStart: scenario);
        foreach (var _ in GameEngine.Steps(p)) { }
        var r = GameEngine.BuildResult(p);

        Assert.True(r.HomeLineScore.Count >= 5); // 5回裏は消化されている
    }

    private static Player Position(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Player Pitcher(string name) => Position(FieldPosition.Pitcher) with
    {
        Name = name,
        Pitching = PitcherAttributes.LeagueAverage,
    };

    private static Team BuildTeam(string name)
    {
        var order = new List<Player>
        {
            Position(FieldPosition.Catcher),
            Position(FieldPosition.FirstBase),
            Position(FieldPosition.SecondBase),
            Position(FieldPosition.ThirdBase),
            Position(FieldPosition.Shortstop),
            Position(FieldPosition.LeftField),
            Position(FieldPosition.CenterField),
            Position(FieldPosition.RightField),
            Pitcher(name + "P"),
        };
        return new Team
        {
            Name = name,
            BattingOrder = order,
            PitcherSlot = 8,
            Reserves = new[] { Pitcher(name + "R1"), Pitcher(name + "R2") },
        };
    }

    // --- コールドゲーム統合テスト用: 平均チーム相手に大差がつく極端な弱小チーム ---

    private static Player WeakPosition(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 5, Power = 5, LaunchTendency = 50, Discipline = 5,
        Speed = 20, ArmStrength = 20, Fielding = 5, Catching = 5,
    };

    private static Player WeakPitcher(string name) => WeakPosition(FieldPosition.Pitcher) with
    {
        Name = name,
        Pitching = new PitcherAttributes { MaxVelocityKmh = 110, Control = 1, StaminaPitches = 45, PitchRank = 1 },
    };

    private static Team BuildWeakTeam(string name)
    {
        var order = new List<Player>
        {
            WeakPosition(FieldPosition.Catcher),
            WeakPosition(FieldPosition.FirstBase),
            WeakPosition(FieldPosition.SecondBase),
            WeakPosition(FieldPosition.ThirdBase),
            WeakPosition(FieldPosition.Shortstop),
            WeakPosition(FieldPosition.LeftField),
            WeakPosition(FieldPosition.CenterField),
            WeakPosition(FieldPosition.RightField),
            WeakPitcher(name + "P"),
        };
        return new Team
        {
            Name = name,
            BattingOrder = order,
            PitcherSlot = 8,
            Reserves = new[] { WeakPitcher(name + "R1"), WeakPitcher(name + "R2") },
        };
    }
}
