using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Match.Timeline;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 外野から本塁・三塁への悪送球（issue #2327・A1）。判断事項 ①A 打者は安打のまま・失策は送球者に1つ／③A 送球を受けるはずだった
/// 塁の走者と後ろの走者（打者を含む）が1つずつ進む。
/// </summary>
public sealed class OutfieldWildThrowErrorTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly TacticsCoefficients SendAll = new()
    {
        SendHomeMinSuccess = 0.0, SendHomeAggressionSpan = 0.0, SendThirdMinSuccess = 0.0, SendThirdAggressionSpan = 0.0,
        SendHomeOnHitMinSuccess = 0.0, SendHomeOnHitOneOutRelax = 0.0, SendHomeOnHitTwoOutRelax = 0.0, // 安打の本塁送り（#2333）
    };

    private static HomePlayContext Context(FieldPosition role, double distanceM = 40, double fieldedAt = 2.0, int arm = 90)
        => new(Field, new HomePlaySituation(new Vector3D(-15, 0, distanceM), fieldedAt,
                new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps),
            SendAll, 1.0, DefenseDepth.Normal, false, FielderRole: role);

    [Fact]
    public void WildThrowToThird_RunnerLivesAtThirdThenScores_BatterTakesSecond_ThrowerCharged()
    {
        var c = new BaserunningCoefficients { ThirdThrowErrorBaseProb = 1.0, RelayThrowErrorAccuracySlope = 0.0 };
        var rng = new Xoshiro256Random(11);
        var hit = 0;
        for (var i = 0; i < 300; i++)
        {
            var r1 = new Player { Name = "R1" };
            var batter = new Player { Name = "B" };
            var bases = new BaseState { First = r1 };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, batter, 0, c, rng, collectMoves: true,
                Context(FieldPosition.LeftField, distanceM: 75, fieldedAt: 3.0, arm: 40));
            if (moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r1) && m.ToBase == 3) is not { } toThird) continue;
            hit++;
            Assert.Equal(FieldPosition.LeftField, toThird.WildThrowBy);
            Assert.False(toThird.Out);
            // 三塁の走者は1つ進んで生還、打者は二塁へ
            Assert.Equal(1, runs);
            Assert.Equal(0, extraOuts);
            Assert.Same(batter, bases.Second);
            Assert.Null(bases.First);
            Assert.Null(bases.Third);
        }
        Assert.True(hit > 50, $"三塁へ送った場面が少ない（{hit}）");
    }

    [Fact]
    public void ReachedOnError_NeverAddsAWildThrowToThird()
    {
        // 失策出塁の打席では、打球の処理の失策に三塁への悪送球を重ねない（issue #2360。同じ野手に失策が2つ付いていた）
        var c = new BaserunningCoefficients { ThirdThrowErrorBaseProb = 1.0, RelayThrowErrorAccuracySlope = 0.0 };
        var rng = new Xoshiro256Random(11);
        var toThird = 0;
        for (var i = 0; i < 300; i++)
        {
            var r1 = new Player { Name = "R1" };
            var bases = new BaseState { First = r1 };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.ReachedOnError, new Player { Name = "B" }, 0, c, rng, collectMoves: true,
                Context(FieldPosition.LeftField, distanceM: 75, fieldedAt: 3.0, arm: 40));
            if (moves.Any(m => ReferenceEquals(m.Runner, r1) && m.ToBase >= 3)) toThird++;
            Assert.DoesNotContain(moves, m => m.WildThrowBy is not null);
        }
        Assert.True(toThird > 0, "失策出塁で一塁走者が三塁を狙う場面が無い（探索を広げる）");
    }

    [Fact]
    public void NoWildThrow_WhenProbabilityIsZero_KeepsOldResult()
    {
        var c = new BaserunningCoefficients { ThirdThrowErrorBaseProb = 0.0, RelayThrowErrorBaseProb = 0.0 };
        var rng = new Xoshiro256Random(12);
        for (var i = 0; i < 200; i++)
        {
            var bases = new BaseState { First = new Player(), Second = new Player() };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, c, rng, collectMoves: true, Context(FieldPosition.CenterField));
            Assert.DoesNotContain(moves, m => m.WildThrowBy is not null);
        }
    }

    [Fact]
    public void WildThrowHome_ChargesTheThrower_AndRunnersAreConserved()
    {
        // 本塁の悪送球は「刺せるはずだった送球」で引く。必ず逸れる設定で、刺される場面を作る（近い外野・強肩・鈍足）。
        // 送り判断の見込みが広く散るよう勝負の幅を広げる（刺せるはずの送球でも送られる）
        var c = new BaserunningCoefficients
            { RelayThrowErrorBaseProb = 1.0, RelayThrowErrorAccuracySlope = 0.0, ThirdThrowErrorBaseProb = 0.0, HomeMarginScale = 2.0 };
        var rng = new Xoshiro256Random(13);
        var wild = 0;
        for (var i = 0; i < 500; i++)
        {
            var r1 = new Player { Name = "R1" };
            var r2 = new Player { Name = "R2", Speed = 5, Baserunning = 5 };
            var batter = new Player { Name = "B" };
            var bases = new BaseState { First = r1, Second = r2 };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, batter, 0, c, rng, collectMoves: true,
                Context(FieldPosition.CenterField, distanceM: 30, fieldedAt: 1.2, arm: 95));
            // 走者の保存則：塁上＋得点＋アウト＝もともとの走者2人＋打者
            var onBase = new[] { bases.First, bases.Second, bases.Third }.Count(p => p is not null);
            Assert.Equal(3, onBase + runs + extraOuts);
            if (moves.FirstOrDefault(m => m.WildThrowBy is not null) is not { } w) continue;
            wild++;
            Assert.Same(r2, w.Runner);
            Assert.Equal(4, w.ToBase);
            Assert.False(w.Out);
            Assert.Equal(FieldPosition.CenterField, w.WildThrowBy);
        }
        Assert.True(wild > 20, $"本塁の悪送球が出ない（{wild}）");
    }

    [Fact]
    public void ThrowerRole_IsTheCutoffManOnARelay()
    {
        var c = new BaserunningCoefficients();
        var far = Context(FieldPosition.RightField, distanceM: 95, arm: 10);
        var near = Context(FieldPosition.RightField, distanceM: 40, arm: 90);
        Assert.Equal(FieldPosition.SecondBase, BaserunningModel.HomeThrowerRole(far, c));
        Assert.Equal(FieldPosition.RightField, BaserunningModel.HomeThrowerRole(near, c));
        Assert.Equal(FieldPosition.Shortstop, BaserunningModel.HomeThrowerRole(far with { FielderRole = FieldPosition.LeftField }, c));
        // 中堅の打球は二塁手が中継に入る（絵の陣形と同じ。issue #2359 で遊撃手から直した）
        Assert.Equal(FieldPosition.SecondBase, BaserunningModel.HomeThrowerRole(far with { FielderRole = FieldPosition.CenterField }, c));
        // 呼び出し側が陣形の表から引いた中継役があれば、それに従う
        Assert.Equal(FieldPosition.Shortstop,
            BaserunningModel.HomeThrowerRole(far with { FielderRole = FieldPosition.CenterField, RelayRole = FieldPosition.Shortstop }, c));
    }

    [Theory]
    [InlineData(-60.0, 80.0, FieldPosition.Shortstop)]   // 左翼寄り
    [InlineData(0.0, 95.0, FieldPosition.SecondBase)]    // 中堅
    [InlineData(5.0, 70.0, FieldPosition.SecondBase)]    // 中堅（左中間寄りだがゾーンは中堅）
    [InlineData(60.0, 80.0, FieldPosition.SecondBase)]   // 右翼寄り
    public void CutoffRoleAt_MatchesTheFormationTheTimelineDraws(double x, double z, FieldPosition expected)
    {
        // 判定（失策の帰属）と絵（陣形の Cutoff）は同じ表・同じ点で中継役を引く（issue #2359）
        Assert.Equal(expected, FormationTable.Default.CutoffRoleAt(x, z, runnersOn: true));
        var yaml = KokoSim.Config.FormationsLoader.LoadFromFile(KokoSim.Engine.Tests.Balance.BalanceRegressionTests.FindDataFile("defensive-formations.yaml"));
        Assert.Equal(expected, yaml.CutoffRoleAt(x, z, runnersOn: true));
        // 内野の打球には中継が無い
        Assert.Null(FormationTable.Default.CutoffRoleAt(5.0, 30.0, runnersOn: true));
    }

    [Fact]
    public void GameErrors_MatchIndividualErrors_WithWildThrowsOn()
    {
        // 悪送球を多めにした試合で、チーム計と個人の失策の合計が合う（走塁中の失策も個人へ帰属する）。
        var b = new BaserunningCoefficients { RelayThrowErrorBaseProb = 0.6, ThirdThrowErrorBaseProb = 0.5 };
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var r = AnalyticsObservationTests.Play(seed, ctx => ctx with { Baserunning = b });
            Assert.Equal(r.AwayErrors, r.AwayFielding.Sum(l => l.Errors));
            Assert.Equal(r.HomeErrors, r.HomeFielding.Sum(l => l.Errors));
        }
    }
}
