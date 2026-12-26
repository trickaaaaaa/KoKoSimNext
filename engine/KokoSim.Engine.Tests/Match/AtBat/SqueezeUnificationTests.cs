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
/// 設計書15 Phase D-2c の合否テスト。スクイズを AtBatSession の投球ループへ統一したことで
/// (1) 三塁走者が挟殺される場合（ウエストを読まれた／打者がバントを空振り）は打席を確定させず
///     打者続行させる（<see cref="PitchResolution.SqueezeRunnerCaughtAtThird"/>）。バントファウルは走者が戻る別経路（SqueezeFailureTests）、
/// (2) SacrificeSuccess/InfieldHit/PopOut は <see cref="AtBatResult.Squeeze"/> で打席を確定・区別できる、
/// (3) 実球（PitchSelection→ControlScatter）を経て実PitchLogが残る、
/// (4) 常時スクイズで試合を流すと企図が記録され、例外なく最後まで進む、ことを固定する。
/// 塁の後始末（アウトになった走者を塁から消すこと）は見ていない＝挟殺の直後に三塁が空くことは
/// <c>SqueezeFailureTests.RundownPitch_CarriesThePlay_AndTheStateAfterIt</c> が固定する。
/// </summary>
public sealed class SqueezeUnificationTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BatterAttributes Batter = new() { Contact = 55 };
    private static readonly PitcherAttributes Pitcher = PitcherAttributes.LeagueAverage;
    private static readonly Player Bunter = new() { Bunt = 55, Speed = 60 };
    private static readonly Player ThirdRunner = new() { Speed = 55 };

    private static AtBatContext Ctx() => new() { Fielders = Field.StandardAlignment() };

    // ── AtBatSession レベル ──

    /// <summary>
    /// ウエスト確率1.0（必ず読まれる）なら、打席は確定せず（打者は打席続行）、三塁走者だけが挟殺されたことが
    /// <see cref="PitchResolution.SqueezeRunnerCaughtAtThird"/> で通知される。この球はBallとして実記録される。
    /// </summary>
    [Fact]
    public void WasteAlwaysRead_RunnerCaughtAtThird_ButAtBatContinues()
    {
        var rng = new Xoshiro256Random(1);
        var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter,
            thirdBaseRunner: ThirdRunner, squeezeWasteProbability: 1.0);

        var res = session.ThrowNextPitch(rng, PitchBattingOverride.Squeeze);

        Assert.False(res.EndsPlateAppearance);
        Assert.True(res.SqueezeRunnerCaughtAtThird);
        Assert.False(session.IsComplete);
        Assert.Equal(1, session.Balls);
        Assert.Single(session.PitchLog);
        Assert.Equal(PitchKind.Ball, session.PitchLog[0].Kind);

        // 以降は方針（Squeeze）を渡さない＝通常の打者判断パイプラインへ復帰する。
        while (!session.IsComplete) session.ThrowNextPitch(rng);
        Assert.Null(session.Result.Squeeze);
    }

    /// <summary>
    /// ウエスト確率0でも、打者がバントを空振りすれば三塁走者は挟殺され、ウエストを読まれた場合と同じ
    /// 「打席は確定せず打者続行」の経路（<see cref="PitchResolution.SqueezeRunnerCaughtAtThird"/>）を通る。
    /// ただしカウントはストライク（issue #1061: 空振りはボールではない）。
    /// </summary>
    [Fact]
    public void NoWasteButBuntFails_RunnerCaughtAtThird_SameContinuePathAsWaste()
    {
        var found = false;
        for (ulong seed = 1; seed <= 400 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter,
                thirdBaseRunner: ThirdRunner, squeezeWasteProbability: 0.0);
            var res = session.ThrowNextPitch(rng, PitchBattingOverride.Squeeze);
            if (!res.SqueezeRunnerCaughtAtThird) continue;

            Assert.False(res.EndsPlateAppearance);
            Assert.False(session.IsComplete);
            Assert.Equal(0, session.Balls);
            Assert.Equal(1, session.Strikes);
            Assert.Equal(PitchKind.SwingingStrike, session.PitchLog[0].Kind);
            found = true;
        }
        Assert.True(found, "ウエストなしでバントが不成立（挟殺）になるケースが見つからなかった");
    }

    /// <summary>
    /// 打席が確定する（<see cref="PitchResolution.SqueezeRunnerCaughtAtThird"/> ではない）場合は
    /// SacrificeSuccess/InfieldHit/PopOut のいずれかで、Result（InPlayOut/Single）と Squeeze.Bunt で正しく区別される。
    /// </summary>
    [Fact]
    public void DecidedOutcomes_SacrificeSuccessInfieldHitPopOut_AreDistinguishable()
    {
        var seenSac = false;
        var seenHit = false;
        var seenPop = false;
        for (ulong seed = 1; seed <= 400 && !(seenSac && seenHit && seenPop); seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter,
                thirdBaseRunner: ThirdRunner, squeezeWasteProbability: 0.0);
            var res = session.ThrowNextPitch(rng, PitchBattingOverride.Squeeze);
            if (!res.EndsPlateAppearance) continue; // 打席未確定（挟殺・ファウル。別テストでカバー）

            Assert.True(res.EndsPlateAppearance);
            Assert.True(session.IsComplete);
            Assert.Single(session.PitchLog);
            var sq = session.Result.Squeeze!.Value;
            // ボールが実際にプレーされた場合でも、三塁走者は本塁レースで刺されうる（RunnerOut=true,
            // issue bunt-no-take-on-ball-pitches の④＝design-02 §4.4「三塁走者スタート」）。その場合 Runs=0。

            switch (sq.Bunt)
            {
                case BuntResult.SacrificeSuccess:
                    Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                    Assert.True(sq.BatterOut);
                    Assert.Equal(sq.RunnerOut ? 0 : 1, sq.Runs);
                    seenSac = true;
                    break;
                case BuntResult.InfieldHit:
                    Assert.Equal(PlateAppearanceResult.Single, session.Result.Result);
                    Assert.False(sq.BatterOut);
                    Assert.Equal(sq.RunnerOut ? 0 : 1, sq.Runs);
                    seenHit = true;
                    break;
                case BuntResult.PopOut:
                    Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                    Assert.True(sq.BatterOut);
                    Assert.Equal(0, sq.Runs);
                    Assert.False(sq.RunnerOut); // 小フライは走者釘付け（本塁レースは発生しない）
                    seenPop = true;
                    break;
            }
        }
        Assert.True(seenSac, "SacrificeSuccess のケースが見つからなかった");
        Assert.True(seenHit, "InfieldHit のケースが見つからなかった");
        Assert.True(seenPop, "PopOut のケースが見つからなかった");
    }

    /// <summary>
    /// 1・3塁でのスクイズ: 小フライ（PopOut）から一塁走者が併殺されるケース（PopOutDoubledOff, design-09
    /// 「小フライ併殺」）でも三塁走者は釘付けのまま（RunnerOut=false）＝一塁側の併殺と三塁走者の運命は独立。
    /// </summary>
    [Fact]
    public void PopOutDoubledOff_OnFirstBaseRunner_LeavesThirdRunnerUnaffected()
    {
        var slowFirstRunner = new Player { Speed = 1 };
        var found = false;
        for (ulong seed = 1; seed <= 400 && !found; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter,
                thirdBaseRunner: ThirdRunner, firstBaseRunner: slowFirstRunner, squeezeWasteProbability: 0.0);
            var res = session.ThrowNextPitch(rng, PitchBattingOverride.Squeeze);
            if (!res.EndsPlateAppearance) continue;

            var sq = session.Result.Squeeze!.Value;
            if (sq.Bunt == BuntResult.PopOutDoubledOff)
            {
                Assert.Equal(PlateAppearanceResult.InPlayOut, session.Result.Result);
                Assert.True(sq.BatterOut);
                Assert.False(sq.RunnerOut); // 三塁走者は影響されない
                Assert.Equal(0, sq.Runs);
                found = true;
            }
        }
        Assert.True(found, "PopOutDoubledOff のケースが見つからなかった");
    }

    /// <summary>スクイズ指示が無い（battingOverride=Squeeze を渡さない）打席は従来どおり通常パイプラインのまま。</summary>
    [Fact]
    public void WithoutSqueezeOverride_BehavesAsNormalAtBat()
    {
        var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter, thirdBaseRunner: ThirdRunner);
        var rng = new Xoshiro256Random(1);
        while (!session.IsComplete) session.ThrowNextPitch(rng);
        Assert.Null(session.Result.Squeeze);
    }

    // ── issue #492 C: スクイズの三塁走者を打席頭でスナップショットせず毎球取り直す ──

    /// <summary>
    /// 打席頭スナップショット（Begin の thirdBaseRunner）が null でも、スクイズを投げる球で thirdRunnerOverride を
    /// 渡せば例外を投げずに解決する（打席途中＝三盗・暴投等で三塁へ来た走者の再現・issue #492 C）。
    /// </summary>
    [Fact]
    public void Squeeze_ThirdRunnerRefetchedPerPitch_NoException()
    {
        var rng = new Xoshiro256Random(7);
        var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter, thirdBaseRunner: null);
        var res = session.ThrowNextPitch(rng, PitchBattingOverride.Squeeze,
            thirdRunnerOverride: ThirdRunner, squeezeWasteOverride: 0.0);
        // 例外を投げないことが本題。1球で決着（EndsPlateAppearance）か三塁走者挟殺（送りバント不成立）のどちらか。
        Assert.True(res.EndsPlateAppearance || res.SqueezeRunnerCaughtAtThird);
    }

    /// <summary>
    /// 三塁走者がどこにも無い（Begin スナップショットも override も null）スクイズは従来どおり弾く
    /// ＝本当に走者不在のプログラマエラーはガードで検出する（issue #492 C の「例外を投げない」は
    /// 走者がいる場合の話で、居ないのに投げたら従来どおり例外）。
    /// </summary>
    [Fact]
    public void Squeeze_NoThirdRunnerAnywhere_StillThrows()
    {
        var rng = new Xoshiro256Random(7);
        var session = AtBatSession.Begin(Batter, Pitcher, Ctx(), batterPlayer: Bunter, thirdBaseRunner: null);
        Assert.Throws<System.InvalidOperationException>(
            () => session.ThrowNextPitch(rng, PitchBattingOverride.Squeeze));
    }

    // ── GameEngine レベル（実試合での統合。bases.Third の消去バグ修正込みの回帰確認） ──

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

    /// <summary>常にスクイズを指示するブレイン（三塁走者がいない場面では GameEngine 側のガードで素通りする）。</summary>
    private sealed class AlwaysSqueezeBrain : ITacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.Squeeze;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;
    }

    /// <summary>
    /// 常にスクイズを指示するチームで複数試合流すと、犠打企図が実際に記録され（配線が生きている）、かつ試合が
    /// 例外なく最後まで進む。見ているのは企図の数が1以上であることだけで、走者の消し忘れは検出しない
    /// （挟殺後の三塁の後始末は SqueezeFailureTests が見ている）。
    /// </summary>
    [Fact]
    public void AlwaysSqueeze_RecordsSqueezesAndCompletesGamesAcrossSeeds()
    {
        var totalSqueezes = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var home = TeamOf("H", new AlwaysSqueezeBrain());
            var away = TeamOf("A");
            var r = GameEngine.Play(away, home, new GameContext(), rng);
            totalSqueezes += r.HomeTactics.Squeezes;
        }
        Assert.True(totalSqueezes > 0, "常時スクイズ指示なのに一度も企図が記録されなかった（配線切れの疑い）");
    }

    /// <summary>
    /// issue #490: CaptureTimelines オンで常時スクイズ指示のチームを回すと、決着したスクイズ打席の
    /// PlayLogEntry に Timeline が乗る（GameEngine→TimelineBuilder.BuildBunt(isSqueeze:true) の配線が生きている）。
    /// </summary>
    [Fact]
    public void AlwaysSqueeze_WithCaptureTimelines_RecordsSqueezeTimeline()
    {
        PlayLogEntry? found = null;
        for (ulong seed = 1; seed <= 30 && found is null; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var home = TeamOf("H", new AlwaysSqueezeBrain());
            var away = TeamOf("A");
            var r = GameEngine.Play(away, home, new GameContext { CaptureTimelines = true }, rng);
            // 転がったスクイズだけ（死球・四球で終わったスクイズの打席は打球のタイムラインを持たない）。
            found = r.Log.FirstOrDefault(e =>
                e.PitchLog is { Count: > 0 } pl && pl[^1].Sign == PitchBattingOverride.Squeeze && pl[^1].Kind == PitchKind.InPlay);
        }
        Assert.NotNull(found);
        Assert.NotNull(found!.Timeline);
    }
}
