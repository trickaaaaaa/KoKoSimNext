using KokoSim.Engine.Match.Timeline.Playback;
using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// チームの勢い（issue #863）。GameResult から1試合ぶんの増分を出す純関数（MomentumModel）と、
/// サヨナラ勝ちの印（GameResult.WalkoffWin）を検証する。大会の敗退・大会の終了で0に戻す処理は
/// 「大会の進行状態」を知っている Unity 側 GameSession の仕事なので、ここでは対象外
/// （NextLevel は敗戦・引き分けでは現状を維持するだけ＝呼び出し側が明示的に0へ戻す）。
/// </summary>
public sealed class MomentumModelTests
{
    private static readonly MomentumCoefficients C = new();

    private static GameResult Result(
        int awayRuns, int homeRuns, IReadOnlyList<int> awayLine, IReadOnlyList<int> homeLine, bool mercyEnded = false)
        => new()
        {
            AwayName = "A", HomeName = "H",
            AwayRuns = awayRuns, HomeRuns = homeRuns,
            InningsPlayed = awayLine.Count,
            TotalPitches = 0,
            PitcherChanges = 0,
            MercyEnded = mercyEnded,
            AwayLineScore = awayLine,
            HomeLineScore = homeLine,
        };

    // ===== GameResult.WalkoffWin =====

    [Fact]
    public void WalkoffWin_HomeWinsInBottomOfFinalInning_IsTrue()
    {
        // 0-0のまま9回裏まで進み、裏に1点を返してサヨナラ勝ち（両軍とも9イニングぶん記録が残る）。
        var r = Result(0, 1,
            awayLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        Assert.True(r.WalkoffWin);
    }

    [Fact]
    public void WalkoffWin_HomeAlreadyLeadingSkipsBottomHalf_IsFalse()
    {
        // 後攻が表の時点で既にリードしており、裏の攻撃をせずに終わった「サヨナラでない後攻勝ち」。
        // 裏が1イニング少ない（HomeLineScore.Count < AwayLineScore.Count）のが目印。
        var r = Result(1, 5,
            awayLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 5, 0, 0, 0, 0, 0, 0, 0 });
        Assert.False(r.WalkoffWin);
    }

    [Fact]
    public void WalkoffWin_MercyEnded_IsNotCountedAsWalkoff()
    {
        // 規則上「サヨナラ」はコールドゲームと呼び分ける（MercyEnded=true は除外）。
        var r = Result(0, 10,
            awayLine: new[] { 0, 0, 0, 0, 0 },
            homeLine: new[] { 0, 0, 0, 0, 10 },
            mercyEnded: true);
        Assert.False(r.WalkoffWin);
    }

    [Fact]
    public void WalkoffWin_AwayWins_IsFalse()
    {
        var r = Result(3, 1,
            awayLine: new[] { 3, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 });
        Assert.False(r.WalkoffWin);
    }

    // ===== MomentumModel.LateComeback =====

    [Fact]
    public void LateComeback_SelfBehindByThreeFromInning7_ThenWins_IsTrue()
    {
        // 自軍=先攻（managerIsAway=true）。7回に後攻が4点を返して自軍がビハインドになり、最終的に逆転勝ち。
        var away = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 7 };
        var home = new[] { 0, 0, 0, 0, 0, 0, 4, 0, 0 };
        Assert.True(MomentumModel.LateComeback(away, home, managerIsAway: true, fromInning: 7, minDeficit: 3));
    }

    [Fact]
    public void LateComeback_DeficitBeforeInning7_ResolvedBeforeInning7_DoesNotCount()
    {
        // 1回に4点ビハインドでも、2回のうちに2点差まで詰めて以降動かない＝7回以降は常に3点差未満
        // （終盤に残っていないビハインドは「終盤の逆転」に数えない）。
        var away = new[] { 0, 2, 0, 0, 0, 0, 0, 0, 3 };
        var home = new[] { 4, 0, 0, 0, 0, 0, 0, 0, 0 };
        Assert.False(MomentumModel.LateComeback(away, home, managerIsAway: true, fromInning: 7, minDeficit: 3));
    }

    [Fact]
    public void LateComeback_DeficitUnderThreshold_DoesNotCount()
    {
        // 7回以降に2点差（閾値未満）止まりなら逆転扱いにしない。
        var away = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 3 };
        var home = new[] { 0, 0, 0, 0, 0, 0, 2, 0, 0 };
        Assert.False(MomentumModel.LateComeback(away, home, managerIsAway: true, fromInning: 7, minDeficit: 3));
    }

    // ===== MomentumModel.WinBonus / NextLevel =====

    [Fact]
    public void WinBonus_PlainWin_NoTriggers_IsZero()
    {
        var r = Result(5, 1,
            awayLine: new[] { 1, 1, 1, 1, 1, 0, 0, 0, 0 },
            homeLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 });
        Assert.Equal(0, MomentumModel.WinBonus(r, managerIsAway: true, selfStrength: 50, opponentStrength: 50, C));
    }

    [Fact]
    public void WinBonus_Loss_IsZero()
    {
        var r = Result(1, 5,
            awayLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 1, 1, 1, 1, 1, 0, 0, 0, 0 });
        Assert.Equal(0, MomentumModel.WinBonus(r, managerIsAway: true, selfStrength: 50, opponentStrength: 50, C));
    }

    [Theory]
    [InlineData(50, 60, 1)] // D vs C: ティア差1段 → +1
    [InlineData(50, 80, 2)] // D vs A: ティア差3段（2段以上）→ +2（1段ぶんとの合算ではない）
    [InlineData(60, 50, 0)] // 格下に勝利: 加点なし
    public void WinBonus_UpsetByTierGap(double selfStrength, double opponentStrength, int expected)
    {
        var r = Result(5, 1,
            awayLine: new[] { 1, 1, 1, 1, 1, 0, 0, 0, 0 },
            homeLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 });
        Assert.Equal(expected, MomentumModel.WinBonus(r, managerIsAway: true, selfStrength, opponentStrength, C));
    }

    [Fact]
    public void WinBonus_WalkoffWin_AddsWalkoffBonus()
    {
        var r = Result(0, 1,
            awayLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        // 自軍=後攻（managerIsAway=false）・同格（gap0）・逆転トリガー無しで分離。
        Assert.Equal(C.WalkoffBonus, MomentumModel.WinBonus(r, managerIsAway: false, selfStrength: 50, opponentStrength: 50, C));
    }

    [Fact]
    public void WinBonus_ComebackWin_AddsComebackBonus()
    {
        var r = Result(7, 4,
            awayLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 7 },
            homeLine: new[] { 0, 0, 0, 0, 0, 0, 4, 0, 0 });
        Assert.Equal(C.ComebackBonus, MomentumModel.WinBonus(r, managerIsAway: true, selfStrength: 50, opponentStrength: 50, C));
    }

    [Fact]
    public void WinBonus_TriggersStack_UpsetAndWalkoff()
    {
        // 格上(ティア差1段)に、サヨナラで勝つ＝+1(格上)+1(サヨナラ)。
        var r = Result(0, 1,
            awayLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        Assert.Equal(2, MomentumModel.WinBonus(r, managerIsAway: false, selfStrength: 50, opponentStrength: 60, C));
    }

    [Fact]
    public void NextLevel_PlainWin_MaintainsCurrentLevel_NoDecay()
    {
        var r = Result(5, 1,
            awayLine: new[] { 1, 1, 1, 1, 1, 0, 0, 0, 0 },
            homeLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 });
        Assert.Equal(2, MomentumModel.NextLevel(2, r, managerIsAway: true, selfStrength: 50, opponentStrength: 50, C));
    }

    [Fact]
    public void NextLevel_Loss_MaintainsCurrentLevel()
    {
        var r = Result(1, 5,
            awayLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 1, 1, 1, 1, 1, 0, 0, 0, 0 });
        Assert.Equal(2, MomentumModel.NextLevel(2, r, managerIsAway: true, selfStrength: 50, opponentStrength: 50, C));
    }

    [Fact]
    public void NextLevel_ClampsAtMaxLevel()
    {
        // ティア差2段以上(+2)の勝利を現在2段で迎えても、上限(既定3)を超えない。
        var r = Result(5, 1,
            awayLine: new[] { 1, 1, 1, 1, 1, 0, 0, 0, 0 },
            homeLine: new[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 });
        Assert.Equal(3, MomentumModel.NextLevel(2, r, managerIsAway: true, selfStrength: 50, opponentStrength: 80, C));
    }

    [Fact]
    public void NextLevel_FromZero_UpsetWalkoffCombo_Increases()
    {
        var r = Result(0, 1,
            awayLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            homeLine: new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        Assert.Equal(2, MomentumModel.NextLevel(0, r, managerIsAway: false, selfStrength: 50, opponentStrength: 60, C));
    }

    // ===== MomentumModel.Multiplier / ApplyBatter / ApplyPitcher =====

    [Fact]
    public void Multiplier_LevelZero_IsIdentity() => Assert.Equal(1.0, MomentumModel.Multiplier(0, C));

    [Fact]
    public void Multiplier_IncreasesMonotonically_WithLevel()
    {
        var m0 = MomentumModel.Multiplier(0, C);
        var m1 = MomentumModel.Multiplier(1, C);
        var m2 = MomentumModel.Multiplier(2, C);
        var m3 = MomentumModel.Multiplier(3, C);
        Assert.True(m0 < m1 && m1 < m2 && m2 < m3);
        Assert.Equal(1.06, m3, 10);
    }

    // 本番の適用（GameEngine の実効ミート・制球）は、倍率だけを掛けて最後に1回だけ丸める。
    // 勢いの段階だけを変えた同じシードの試合で、初球の1球トレースの実効ミート・実効制球が倍率どおりに変わる。
    private static Player Pos(KokoSim.Engine.Match.Field.FieldPosition pos) => new()
    {
        Name = pos.ToString(), Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Team MakeTeam(string name, int momentum)
    {
        return new Team
        {
            Name = name,
            MomentumLevel = momentum,
            BattingOrder = new List<Player>
            {
                Pos(KokoSim.Engine.Match.Field.FieldPosition.Catcher), Pos(KokoSim.Engine.Match.Field.FieldPosition.FirstBase),
                Pos(KokoSim.Engine.Match.Field.FieldPosition.SecondBase), Pos(KokoSim.Engine.Match.Field.FieldPosition.ThirdBase),
                Pos(KokoSim.Engine.Match.Field.FieldPosition.Shortstop), Pos(KokoSim.Engine.Match.Field.FieldPosition.LeftField),
                Pos(KokoSim.Engine.Match.Field.FieldPosition.CenterField), Pos(KokoSim.Engine.Match.Field.FieldPosition.RightField),
                Pos(KokoSim.Engine.Match.Field.FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
            },
            PitcherSlot = 8,
        };
    }

    private static (double Contact, double Control) FirstPitchTrace(int awayMomentum, int homeMomentum)
    {
        var sink = new KokoSim.Engine.Tests.Debugging.RecordingTraceSink();
        var prog = new MatchProgression(MakeTeam("A", awayMomentum), MakeTeam("H", homeMomentum),
            new GameContext { CaptureTimelines = true, CapturePitches = true, CaptureTrace = true, TraceSink = sink }, 20261226);
        for (var i = 0; i < 4 && sink.Pitches.Count == 0; i++) prog.AdvancePitch();
        Assert.NotEmpty(sink.Pitches);
        var t = sink.Pitches[0];
        Assert.True(t.Inputs.TryGet("contact", out var contact));
        Assert.True(t.Inputs.TryGet("pitcher_control", out var control));
        return (contact, control);
    }

    [Fact]
    public void Match_OffenseMomentum_RaisesEffectiveContactByTheMultiplier()
    {
        var baseline = FirstPitchTrace(0, 0);
        var boosted = FirstPitchTrace(3, 0);
        Assert.True(boosted.Contact > baseline.Contact);
        Assert.Equal(baseline.Contact * MomentumModel.Multiplier(3, C), boosted.Contact, 6);
        Assert.Equal(baseline.Control, boosted.Control);
    }

    [Fact]
    public void Match_DefenseMomentum_RaisesEffectiveControlByTheMultiplier()
    {
        var baseline = FirstPitchTrace(0, 0);
        var boosted = FirstPitchTrace(0, 3);
        Assert.True(boosted.Control > baseline.Control);
        Assert.Equal(baseline.Control * MomentumModel.Multiplier(3, C), boosted.Control, 0);
        Assert.Equal(baseline.Contact, boosted.Contact);
    }

    // ===== Team.MomentumLevel 既定 =====

    [Fact]
    public void Team_MomentumLevel_DefaultsToZero()
    {
        var team = new Team { BattingOrder = System.Array.Empty<Player>() };
        Assert.Equal(0, team.MomentumLevel);
    }
}
