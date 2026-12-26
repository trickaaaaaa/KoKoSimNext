using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.AtBat;

/// <summary>
/// 設計書15 Phase D-2b の合否テスト。バントを AtBatSession の投球ループへ統一したことで
/// (1) 2ストライクへ達しても実カウントを保ったまま強攻へ切り替わる（旧: 0-0にリセットされていた）、
/// (2) PopOut/SacrificeSuccess/InfieldHit を区別できる（AtBatResult.BuntOutcome）、
/// (3) GameEngine 側で正しい進塁（ApplyBunt）に分岐する、ことを固定する。
/// </summary>
public sealed class BuntUnificationTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BatterAttributes Batter = new() { Contact = 55 };
    private static readonly PitcherAttributes Pitcher = PitcherAttributes.LeagueAverage;
    private static readonly Player BunterPlayer = new() { Bunt = 55, Speed = 60 };

    private static AtBatContext Ctx() => new() { Fielders = Field.StandardAlignment() };

    // ── AtBatSession レベル ──

    /// <summary>
    /// 2球連続でミス/ファウルとなり2ストライクへ達した後、無指示（battingOverride=null）で続けると
    /// 実カウント（2ストライク）を保ったまま通常の打者判断パイプラインへ入る（旧: カウントリセット）。
    /// </summary>
    [Fact]
    public void TwoStrikesFromBuntAttempts_CarryOverIntoNormalPipeline()
    {
        var strikeout = 0;
        var foul = 0;
        var ball = 0;
        for (ulong seed = 1; seed <= 3000 && !(strikeout > 0 && foul > 0 && ball > 0); seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: BunterPlayer);

            var r1 = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt);
            if (r1.EndsPlateAppearance) continue; // 1球目で決着（PopOut/Sac/Infield）→別シードへ
            if (session.Strikes != 1) continue;   // ボール等ではなく必ずミス/ファウルであることを要求

            var r2 = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt);
            if (r2.EndsPlateAppearance) continue;
            if (session.Strikes != 2) continue;

            // ここまでで2ストライク・PA継続中。以降は方針側（GameEngine）がバント上書きを止める想定なので
            // battingOverride=null で通常の打者判断へフォールバックする。
            Assert.False(session.IsComplete);
            Assert.Equal(2, session.Strikes);
            Assert.Equal(2, session.PitchLog.Count);
            Assert.True(session.PitchLog[0].Kind is PitchKind.SwingingStrike or PitchKind.Foul);
            Assert.True(session.PitchLog[1].Kind is PitchKind.SwingingStrike or PitchKind.Foul);

            // 肝心の3球目（指示なし）。カウントが 0-0 へ戻らず、2ストライクのまま続くことを見る。
            var balls = session.Balls;
            var r3 = session.ThrowNextPitch(rng);
            var kind = session.PitchLog[^1].Kind;
            if (r3.EndsPlateAppearance)
            {
                // 打席が終わるなら、2ストライクから戻っていれば三振にならない球（見逃し・空振り）はここで確かめる。
                if (kind is PitchKind.CalledStrike or PitchKind.SwingingStrike)
                {
                    Assert.Equal(PlateAppearanceResult.Strikeout, session.Result.Result);
                    strikeout++;
                }
                Assert.Null(session.Result.BuntOutcome);
            }
            else
            {
                Assert.Equal(2, session.Strikes);
                if (kind == PitchKind.Foul) foul++;
                else if (kind == PitchKind.Ball)
                {
                    Assert.Equal(balls + 1, session.Balls);
                    ball++;
                }
            }
        }
        Assert.True(strikeout > 0, "3球目が三振で終わるシードが見つからなかった");
        Assert.True(foul > 0, "3球目がファウルで2ストライクのまま続くシードが見つからなかった");
        Assert.True(ball > 0, "3球目がボールで2ストライクのまま続くシードが見つからなかった");
    }

    /// <summary>2ストライクからのバントのファウル・空振りは三振（スリーバント失敗）で打席が終わる（issue #1140）。</summary>
    [Fact]
    public void BuntFoulOrMissWithTwoStrikes_IsStrikeout()
    {
        var foulChecked = false;
        var missChecked = false;
        for (ulong seed = 1; seed <= 3000 && !(foulChecked && missChecked); seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: BunterPlayer);
            while (!session.IsComplete && session.Strikes < 2)
                session.ThrowNextPitch(rng, PitchBattingOverride.Bunt);
            if (session.IsComplete || session.Strikes != 2) continue;

            var res = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt);
            var kind = session.PitchLog[^1].Kind;
            if (kind == PitchKind.Foul) foulChecked = true;
            else if (kind == PitchKind.SwingingStrike) missChecked = true;
            else continue;

            Assert.True(res.EndsPlateAppearance);
            Assert.True(session.IsComplete);
            Assert.Equal(PlateAppearanceResult.Strikeout, session.Result.Result);
        }
        Assert.True(foulChecked, "2ストライクからのバントファウルが見つからなかった");
        Assert.True(missChecked, "2ストライクからのバント空振りが見つからなかった");
    }

    /// <summary>PopOut は打席を凡打（InPlayOut）で確定し、BuntOutcome にその区別を残す。</summary>
    [Fact]
    public void PopOut_EndsAtBat_WithBuntOutcomeSet()
    {
        BuntResult? found = null;
        for (ulong seed = 1; seed <= 200 && found is null; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: BunterPlayer);
            PitchResolution res;
            do { res = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt); }
            while (!res.EndsPlateAppearance && session.Strikes < 2);

            if (session.IsComplete && session.Result.BuntOutcome == BuntResult.PopOut) found = BuntResult.PopOut;
        }
        Assert.NotNull(found);
    }

    /// <summary>SacrificeSuccess と InfieldHit は同じ InPlayOut 域ではなく、Result と BuntOutcome で正しく区別される。</summary>
    [Fact]
    public void SacrificeSuccessAndInfieldHit_AreDistinguishable()
    {
        var seenSac = false;
        var seenHit = false;
        for (ulong seed = 1; seed <= 400 && !(seenSac && seenHit); seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: BunterPlayer);
            PitchResolution res;
            do { res = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt); }
            while (!res.EndsPlateAppearance && session.Strikes < 2);
            if (!session.IsComplete) continue;

            if (session.Result.BuntOutcome == BuntResult.SacrificeSuccess)
            {
                Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                seenSac = true;
            }
            else if (session.Result.BuntOutcome == BuntResult.InfieldHit)
            {
                Assert.Equal(PlateAppearanceResult.Single, session.Result.Result);
                seenHit = true;
            }
        }
        Assert.True(seenSac, "SacrificeSuccess のケースが見つからなかった");
        Assert.True(seenHit, "InfieldHit のケースが見つからなかった");
    }

    /// <summary>バント指示が無い（battingOverride=Bunt を渡さない）打席は従来どおり通常パイプラインのまま。</summary>
    [Fact]
    public void WithoutBuntOverride_BehavesAsNormalAtBat()
    {
        var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: BunterPlayer);
        var rng = new Xoshiro256Random(1);
        while (!session.IsComplete) session.ThrowNextPitch(rng);
        Assert.Null(session.Result.BuntOutcome);
    }

    /// <summary>
    /// ボール球見送り（issue bunt-no-take-on-ball-pitches の①）: バント方針中でも、ゾーン外の投球が
    /// バントを試みずボールとして記録されるケースがある（従来はコース不問で必ずバントを試みていた）。
    /// </summary>
    [Fact]
    public void BallOutsideZone_CanBeTaken_WithoutAttemptingBunt()
    {
        var zone = new StrikeZone();
        var found = false;
        for (ulong seed = 1; seed <= 500 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: BunterPlayer);
            var res = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt);
            if (session.PitchLog.Count != 1) continue;
            var p = session.PitchLog[0];
            if (p.Kind != PitchKind.Ball) continue;
            Assert.False(zone.Contains(p.LocationX, p.LocationY), "見送ったボールがゾーン内座標になっている");
            Assert.False(res.EndsPlateAppearance);
            found = true;
        }
        Assert.True(found, "ボール球を見送るケースが見つからなかった（探索範囲を広げる必要あり）");
    }

    /// <summary>
    /// 一塁走者の封殺（issue bunt-no-take-on-ball-pitches の③）: 一塁走者が渡されていると、快足打者×
    /// 鈍足一塁走者の組み合わせで ForceOutAtSecond が出る（打者は一塁生存＝InPlayOut、犠打扱いにはならない）。
    /// </summary>
    [Fact]
    public void ForceOutAtSecond_Reachable_WhenFirstBaseRunnerIsSlow()
    {
        var fastBatter = new Player { Bunt = 90, Speed = 99 };
        var slowRunner = new Player { Speed = 1 };
        var found = false;
        for (ulong seed = 1; seed <= 300 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: fastBatter, firstBaseRunner: slowRunner);
            PitchResolution res;
            do { res = session.ThrowNextPitch(rng, PitchBattingOverride.SafetyBunt); }
            while (!res.EndsPlateAppearance && session.Strikes < 2);

            if (session.IsComplete && session.Result.BuntOutcome == BuntResult.ForceOutAtSecond)
            {
                Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                found = true;
            }
        }
        Assert.True(found, "二塁封殺（ForceOutAtSecond）のケースが見つからなかった");
    }

    /// <summary>1・2塁の真のフォースで二塁走者が三塁封殺されるケース（ForceOutAtThird）が
    /// AtBatSession経由でも再現すること。</summary>
    [Fact]
    public void ForceOutAtThird_Reachable_WhenSecondBaseRunnerIsSlow()
    {
        var fastBatter = new Player { Bunt = 90, Speed = 99 };
        var midRunner = new Player { Speed = 50 };
        var slowRunner = new Player { Speed = 1 };
        var found = false;
        for (ulong seed = 1; seed <= 300 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: fastBatter,
                firstBaseRunner: midRunner, secondBaseRunner: slowRunner);
            PitchResolution res;
            do { res = session.ThrowNextPitch(rng, PitchBattingOverride.SafetyBunt); }
            while (!res.EndsPlateAppearance && session.Strikes < 2);

            if (session.IsComplete && session.Result.BuntOutcome == BuntResult.ForceOutAtThird)
            {
                Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                found = true;
            }
        }
        Assert.True(found, "三塁封殺（ForceOutAtThird）のケースが見つからなかった");
    }

    /// <summary>満塁の真のフォースで三塁走者が本塁封殺されるケース（ForceOutAtHome）が
    /// AtBatSession経由でも再現すること（通常バント=SafetyBunt。スクイズではない）。</summary>
    [Fact]
    public void ForceOutAtHome_Reachable_WhenThirdBaseRunnerIsSlow()
    {
        var fastBatter = new Player { Bunt = 90, Speed = 99 };
        var midRunner = new Player { Speed = 50 };
        var slowRunner = new Player { Speed = 1 };
        var found = false;
        for (ulong seed = 1; seed <= 300 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: fastBatter,
                firstBaseRunner: midRunner, secondBaseRunner: midRunner, thirdBaseRunner: slowRunner);
            PitchResolution res;
            do { res = session.ThrowNextPitch(rng, PitchBattingOverride.SafetyBunt); }
            while (!res.EndsPlateAppearance && session.Strikes < 2);

            if (session.IsComplete && session.Result.BuntOutcome == BuntResult.ForceOutAtHome)
            {
                Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                found = true;
            }
        }
        Assert.True(found, "本塁封殺（ForceOutAtHome）のケースが見つからなかった");
    }

    /// <summary>小フライからのライナー併殺（PopOutDoubledOff, design-09）がAtBatSession経由でも再現すること。</summary>
    [Fact]
    public void PopOutDoubledOff_Reachable_WhenFirstBaseRunnerIsSlow()
    {
        var batter = new Player { Bunt = 55 };
        var slowRunner = new Player { Speed = 1 };
        var found = false;
        for (ulong seed = 1; seed <= 300 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: batter,
                firstBaseRunner: slowRunner);
            PitchResolution res;
            do { res = session.ThrowNextPitch(rng, PitchBattingOverride.Bunt); }
            while (!res.EndsPlateAppearance && session.Strikes < 2);

            if (session.IsComplete && session.Result.BuntOutcome == BuntResult.PopOutDoubledOff)
            {
                Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                found = true;
            }
        }
        Assert.True(found, "小フライ併殺（PopOutDoubledOff）のケースが見つからなかった");
    }

    // ── GameEngine レベル（AI brain を経由した実試合での統合） ──

    private static Player Pos(FieldPosition pos, int bunt = 50, int speed = 50) => new()
        { Position = pos, Contact = 50, Power = 50, Bunt = bunt, Speed = speed };

    private static Team TeamOf(string name, ITacticsBrain? tactics = null)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField, bunt: 70, speed: 70), Pos(FieldPosition.RightField),
            new() { Name = name + "P", Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, Tactics = tactics };
    }

    /// <summary>常に送りバントを指示するブレイン（CallPitchAction は実装しない＝方針だけが効くのを確認）。</summary>
    private sealed class AlwaysSacBuntBrain : ITacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.SacrificeBunt;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;
    }

    /// <summary>常に送りバントを指示するチームで複数試合流すと、犠打が実際に記録される（配線が生きている）。</summary>
    [Fact]
    public void AlwaysSacBunt_RecordsSacrificeBuntsAcrossGames()
    {
        var totalSacs = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var home = TeamOf("H", new AlwaysSacBuntBrain());
            var away = TeamOf("A");
            var r = GameEngine.Play(away, home, new GameContext(), rng);
            totalSacs += r.HomeTactics.SacrificeBunts;
        }
        Assert.True(totalSacs > 0, "常時送りバント指示なのに一度も犠打が記録されなかった（配線切れの疑い）");
    }

    /// <summary>
    /// issue #490: CaptureTimelines オンで常時送りバント指示のチームを回すと、バント打席の
    /// PlayLogEntry に Timeline が乗る（GameEngine→TimelineBuilder.BuildBunt の配線が生きている）。
    /// </summary>
    [Fact]
    public void AlwaysSacBunt_WithCaptureTimelines_RecordsBuntTimeline()
    {
        PlayLogEntry? found = null;
        for (ulong seed = 1; seed <= 30 && found is null; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var home = TeamOf("H", new AlwaysSacBuntBrain());
            var away = TeamOf("A");
            var r = GameEngine.Play(away, home, new GameContext { CaptureTimelines = true }, rng);
            found = r.Log.FirstOrDefault(e =>
                e.PitchLog is { Count: > 0 } pl
                && pl[^1].Sign is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt);
        }
        Assert.NotNull(found);
        Assert.NotNull(found!.Timeline);
    }
}
