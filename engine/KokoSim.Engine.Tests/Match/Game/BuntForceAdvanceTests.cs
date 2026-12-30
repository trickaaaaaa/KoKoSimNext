using System.Collections.Generic;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// バント決着の塁の付け替え（issue #1205）。押し出し（フォース）を扱う: 満塁の内野安打・犠打は三塁走者が生還し、
/// 封殺の後も押し出される走者は進み、誰も進まないバントは犠打にしない。
/// </summary>
public sealed class BuntForceAdvanceTests
{
    private static Player P(string n) => new() { Name = n };

    private static (BaseState Bases, Player B, Player? R1, Player? R2, Player? R3) Setup(bool first, bool second, bool third)
    {
        var r1 = first ? P("r1") : null;
        var r2 = second ? P("r2") : null;
        var r3 = third ? P("r3") : null;
        return (new BaseState { First = r1, Second = r2, Third = r3 }, P("b"), r1, r2, r3);
    }

    [Fact]
    public void InfieldHit_BasesLoaded_PushesEveryoneAndThirdRunnerScores()
    {
        var (bases, b, r1, r2, r3) = Setup(true, true, true);
        var (scorer, advanced) = BaserunningModel.ApplyBunt(bases, b, BuntResult.InfieldHit);
        Assert.Same(r3, scorer);
        Assert.True(advanced);
        Assert.Same(b, bases.First);
        Assert.Same(r1, bases.Second);
        Assert.Same(r2, bases.Third);
    }

    [Fact]
    public void Sacrifice_BasesLoaded_ThirdRunnerScoresAndBatterIsOut()
    {
        var (bases, b, r1, r2, r3) = Setup(true, true, true);
        var (scorer, advanced) = BaserunningModel.ApplyBunt(bases, b, BuntResult.SacrificeSuccess);
        Assert.Same(r3, scorer);
        Assert.True(advanced);
        Assert.Null(bases.First);
        Assert.Same(r1, bases.Second);
        Assert.Same(r2, bases.Third);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void Sacrifice_NobodyCanAdvance_IsNotAdvance(bool first, bool second, bool third)
    {
        var (bases, b, r1, r2, r3) = Setup(first, second, third);
        var (scorer, advanced) = BaserunningModel.ApplyBunt(bases, b, BuntResult.SacrificeSuccess);
        Assert.Null(scorer);
        Assert.False(advanced);
        Assert.Same(r1, bases.First);
        Assert.Same(r2, bases.Second);
        Assert.Same(r3, bases.Third);
    }

    [Fact]
    public void Sacrifice_FirstAndThird_FirstAdvancesThirdHolds()
    {
        var (bases, b, r1, _, r3) = Setup(true, false, true);
        var (scorer, advanced) = BaserunningModel.ApplyBunt(bases, b, BuntResult.SacrificeSuccess);
        Assert.Null(scorer);
        Assert.True(advanced);
        Assert.Null(bases.First);
        Assert.Same(r1, bases.Second);
        Assert.Same(r3, bases.Third);
    }

    [Fact]
    public void Sacrifice_SecondOnly_AdvancesToThird()
    {
        var (bases, b, _, r2, _) = Setup(false, true, false);
        var (_, advanced) = BaserunningModel.ApplyBunt(bases, b, BuntResult.SacrificeSuccess);
        Assert.True(advanced);
        Assert.Same(r2, bases.Third);
        Assert.Null(bases.Second);
    }

    [Fact]
    public void ForceOutAtSecond_FirstAndSecond_SecondRunnerIsPushedToThird()
    {
        var (bases, b, _, r2, _) = Setup(true, true, false);
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, BuntResult.ForceOutAtSecond);
        Assert.Null(scorer);
        Assert.Same(b, bases.First);
        Assert.Null(bases.Second);
        Assert.Same(r2, bases.Third);
    }

    [Fact]
    public void ForceOutAtSecond_BasesLoaded_ThirdRunnerScores()
    {
        var (bases, b, _, r2, r3) = Setup(true, true, true);
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, BuntResult.ForceOutAtSecond);
        Assert.Same(r3, scorer);
        Assert.Same(b, bases.First);
        Assert.Null(bases.Second);
        Assert.Same(r2, bases.Third);
    }

    [Fact]
    public void ForceOutAtSecond_FirstAndThird_ThirdRunnerHolds()
    {
        var (bases, b, _, _, r3) = Setup(true, false, true);
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, BuntResult.ForceOutAtSecond);
        Assert.Null(scorer);
        Assert.Same(b, bases.First);
        Assert.Null(bases.Second);
        Assert.Same(r3, bases.Third);
    }

    [Fact]
    public void ForceOutAtThird_BasesLoaded_ThirdRunnerScores()
    {
        var (bases, b, r1, _, r3) = Setup(true, true, true);
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, BuntResult.ForceOutAtThird);
        Assert.Same(r3, scorer);
        Assert.Same(b, bases.First);
        Assert.Same(r1, bases.Second);
        Assert.Null(bases.Third);
    }

    [Fact]
    public void ForceOutAtHome_BasesLoaded_NoRunAndOthersAdvance()
    {
        var (bases, b, r1, r2, _) = Setup(true, true, true);
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, BuntResult.ForceOutAtHome);
        Assert.Null(scorer);
        Assert.Same(b, bases.First);
        Assert.Same(r1, bases.Second);
        Assert.Same(r2, bases.Third);
    }

    [Fact]
    public void Squeeze_ThirdRunnerAlreadyResolved_ChainSeesFirstAndSecondOnly()
    {
        // スクイズは三塁走者を別途裁定して外してから呼ぶ。
        var (bases, b, r1, r2, _) = Setup(true, true, true);
        bases.Third = null;
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, BuntResult.InfieldHit);
        Assert.Null(scorer);
        Assert.Same(b, bases.First);
        Assert.Same(r1, bases.Second);
        Assert.Same(r2, bases.Third);
    }

    [Fact]
    public void PopOut_LeavesRunnersAndDoubledOffRemovesFirst()
    {
        var (bases, b, _, r2, r3) = Setup(true, true, true);
        BaserunningModel.ApplyBunt(bases, b, BuntResult.PopOut);
        Assert.Equal(3, bases.RunnerCount);
        BaserunningModel.ApplyBunt(bases, b, BuntResult.PopOutDoubledOff);
        Assert.Null(bases.First);
        Assert.Same(r2, bases.Second);
        Assert.Same(r3, bases.Third);
    }

    // ── 試合を通した確認 ──

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50, Bunt = 50,
    };

    private static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    private static LivePlateAppearance? BuntOnce(ulong seed, int outs)
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
            new ScenarioStart { Inning = 1, IsTop = true, Outs = outs, OnFirst = true, OnSecond = true, OnThird = true });
        prog.ForceNext(ForcedOutcome.BuntInPlay);
        if (prog.AdvancePitch() != AdvancePitchResult.Pitch) return null;
        prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Bunt);
        return prog.AdvancePitch() == AdvancePitchResult.PlateAppearance ? prog.Current : null;
    }

    /// <summary>
    /// サヨナラの打ち切り（issue #2360・規則 5.08(b)）: 9回裏・同点・満塁で送りバントの本塁封殺の送球が抜けても、
    /// 勝ち越しの1点で試合が終わる＝2点目は認めない。
    /// </summary>
    [Fact]
    public void WalkOff_WildBuntForceAtHome_CountsOnlyTheWinningRun()
    {
        var seen = 0;
        for (ulong seed = 1; seed <= 200 && seen < 5; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"), new GameContext(), seed,
                new ScenarioStart { Inning = 9, IsTop = false, Outs = 0, OnFirst = true, OnSecond = true, OnThird = true, AwayScore = 2, HomeScore = 2 });
            prog.ForceNext(ForcedOutcome.WildBuntForce);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetPitchBattingOverride(offenseIsAway: false, PitchBattingOverride.Bunt);
            if (prog.AdvancePitch() != AdvancePitchResult.PlateAppearance || prog.Current is not { } pa) continue;
            if (pa.Result != PlateAppearanceResult.ReachedOnError) continue;
            seen++;
            Assert.Equal(1, pa.RunsScored);
            var result = prog.BuildResult();
            Assert.Equal(3, result.HomeRuns);
            Assert.Equal(2, result.AwayRuns);
        }
        Assert.True(seen > 0, "9回裏・満塁で送りバントの封殺の送球が抜けた打席が1度も出なかった");
    }

    [Fact]
    public void BasesLoaded_BuntInfieldHit_BatterStaysOnAndThirdRunnerScores()
    {
        var singles = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var pa = BuntOnce(seed, outs: 0);
            if (pa is null || pa.Result != PlateAppearanceResult.Single) continue;
            singles++;
            Assert.Equal(1, pa.RunsScored);
            Assert.True(pa.BaseFirstAfter && pa.BaseSecondAfter && pa.BaseThirdAfter);
        }
        Assert.True(singles > 0, "満塁の内野安打が1度も出なかった（探索範囲を広げる必要あり）");
    }

    [Fact]
    public void BasesLoaded_TwoOuts_BuntOutThatEndsTheInning_ScoresNothing()
    {
        var outsSeen = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var pa = BuntOnce(seed, outs: 2);
            // 全員セーフの野選（issue #2614）も InPlayOut だが、アウトが無いので押し出しの得点が入る＝イニングを終えた凡打だけ見る
            if (pa is null || pa.Result != PlateAppearanceResult.InPlayOut || pa.Play?.Result == "野選") continue;
            outsSeen++;
            Assert.Equal(0, pa.RunsScored);
        }
        Assert.True(outsSeen > 0);
    }

    /// <summary>3アウト目で得点にならないとき、押し出された走者も元の塁へ戻す＝誰も記録から消えない（issue #3533）。</summary>
    [Theory]
    [InlineData(BuntResult.SacrificeSuccess)]
    [InlineData(BuntResult.ForceOutAtSecond)]
    [InlineData(BuntResult.ForceOutAtThird)]
    public void BasesLoaded_ThirdOut_KeepsEveryRunnerWhoWasNotPutOut(BuntResult outcome)
    {
        var (bases, b, r1, r2, r3) = Setup(true, true, true);
        var (scorer, _) = BaserunningModel.ApplyBunt(bases, b, outcome);
        Assert.Same(r3, scorer);
        BaserunningModel.HoldAtThird(bases, scorer!);

        Assert.Same(r3, bases.Third);
        Assert.Same(outcome == BuntResult.ForceOutAtThird ? r1 : r2, bases.Second);
        Assert.Same(outcome == BuntResult.SacrificeSuccess ? r1 : b, bases.First);
    }

    /// <summary>二三塁のスクイズ: 三塁走者を外してから進めるので、二塁走者が三塁へ来ている。得点にならなければ二塁へ戻す。</summary>
    [Fact]
    public void SecondAndThird_ThirdOut_TheRunnerFromSecondGoesBack()
    {
        var (bases, b, _, r2, r3) = Setup(false, true, true);
        bases.Third = null;
        BaserunningModel.ApplyBunt(bases, b, BuntResult.SacrificeSuccess);
        BaserunningModel.HoldAtThird(bases, r3!);
        Assert.Null(bases.First);
        Assert.Same(r2, bases.Second);
        Assert.Same(r3, bases.Third);
    }

    /// <summary>2アウトからの小フライは、捕った時点で終わり＝一塁走者を刺す送球も、2回目のアウトの宣告も出さない（issue #3533）。</summary>
    [Fact]
    public void PopUp_WithTwoOuts_IsNeverADoublePlay()
    {
        int popups = 0, doubled = 0;
        for (ulong seed = 1; seed <= 1500; seed++)
            foreach (var outs in new[] { 0, 2 })
            {
                var play = BuntOnce(seed, outs)?.Play;
                if (play?.Result is not ("小フライ" or "小フライ併殺")) continue;
                if (outs == 0) { if (play.Result == "小フライ併殺") doubled++; continue; }
                popups++;
                Assert.Equal("小フライ", play.Result);
                Assert.Single(play.Judgements, j => j.Kind == KokoSim.Engine.Match.Timeline.JudgementKind.Out);
            }
        Assert.True(popups > 5, $"2アウトの小フライが足りない {popups}");
        Assert.True(doubled > 0, "前提: 0アウトなら小フライ併殺は起きる");
    }
}
