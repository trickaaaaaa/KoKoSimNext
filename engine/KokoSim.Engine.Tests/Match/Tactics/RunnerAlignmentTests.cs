using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 走者状況の初期守備位置（issue #2122・設計書09 §2.1 追補）。
/// 一塁手のベース付き／併殺態勢／二塁けん制の3つと、守備指示との重ね方（指示を優先・ベース付きは残る）。
/// </summary>
public sealed class RunnerAlignmentTests
{
    private static readonly TacticsCoefficients C = new();

    private static IReadOnlyList<Fielder> Standard() => new FieldGeometry().StandardAlignment();

    private static Vector3D LocOf(IReadOnlyList<Fielder> fielders, FieldPosition pos)
        => fielders.First(f => f.Position == pos).Location;

    [Fact]
    public void NoRunners_ReturnsSameInstance()
    {
        var fielders = Standard();
        var adjusted = RunnerAlignment.Adjust(fielders, onFirst: false, onSecond: false, outs: 0, DefensiveTactics.Default, C);
        Assert.Same(fielders, adjusted);
    }

    [Fact]
    public void RunnerOnThirdOnly_DoesNotChangeAnything()
    {
        // onThird は引数そのものが無い＝一塁手のベース付き・併殺態勢・二塁けん制のどれも三塁走者だけでは動かない。
        var fielders = Standard();
        var adjusted = RunnerAlignment.Adjust(fielders, onFirst: false, onSecond: false, outs: 0, DefensiveTactics.Default, C);
        Assert.Same(fielders, adjusted);
    }

    // ===== 一塁手のベース付き（二塁が空きのときだけ） =====

    [Fact]
    public void FirstBaseOnly_FirstBasemanMovesToTheBag()
    {
        var standard = Standard();
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: false, outs: 0, DefensiveTactics.Default, C);
        var before = LocOf(standard, FieldPosition.FirstBase);
        var after = LocOf(adjusted, FieldPosition.FirstBase);
        // ベースに付く＝定位置（線際・深め, Z≈24.7）より塁（Z≈19.4）へ大きく寄る。
        Assert.True(after.Z < before.Z - 3.0, $"一塁手が塁へ寄っていない（before Z={before.Z}, after Z={after.Z}）");
    }

    [Fact]
    public void FirstAndSecond_FirstBasemanStaysAtStandardPosition()
    {
        // 一二塁: 二塁が空いていない＝一塁手は定位置のまま（オーナー決定）。
        var standard = Standard();
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: true, outs: 0, DefensiveTactics.Default, C);
        Assert.Equal(LocOf(standard, FieldPosition.FirstBase).X, LocOf(adjusted, FieldPosition.FirstBase).X, 6);
        Assert.Equal(LocOf(standard, FieldPosition.FirstBase).Z, LocOf(adjusted, FieldPosition.FirstBase).Z, 6);
    }

    [Fact]
    public void FirstBaseOnly_TwoOuts_FirstBasemanStillHolds()
    {
        // アウト数では一塁手のベース付きを外さない（オーナー決定）。併殺態勢は退くが付き位置は変わらない。
        var standard = Standard();
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: false, outs: 2, DefensiveTactics.Default, C);
        var before = LocOf(standard, FieldPosition.FirstBase);
        var after = LocOf(adjusted, FieldPosition.FirstBase);
        Assert.True(after.Z < before.Z - 3.0);
    }

    // ===== 併殺態勢（走者一塁・2アウト未満でいつも） =====

    [Fact]
    public void FirstBaseLessThanTwoOuts_SecondAndShortstopShiftTowardSecondAndIn()
    {
        var standard = Standard();
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: false, outs: 1, DefensiveTactics.Default, C);

        var sb0 = LocOf(standard, FieldPosition.SecondBase);
        var sb1 = LocOf(adjusted, FieldPosition.SecondBase);
        Assert.True(sb1.X < sb0.X, "二塁手が二塁方向へ寄っていない");
        Assert.True(sb1.Z < sb0.Z, "二塁手が前へ寄っていない");

        var ss0 = LocOf(standard, FieldPosition.Shortstop);
        var ss1 = LocOf(adjusted, FieldPosition.Shortstop);
        Assert.True(ss1.X > ss0.X, "遊撃手が二塁方向へ寄っていない");
        Assert.True(ss1.Z < ss0.Z, "遊撃手が前へ寄っていない");
    }

    [Fact]
    public void FirstBaseTwoOuts_DoublePlayShiftNotApplied()
    {
        var standard = Standard();
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: false, outs: 2, DefensiveTactics.Default, C);
        Assert.Equal(LocOf(standard, FieldPosition.SecondBase).X, LocOf(adjusted, FieldPosition.SecondBase).X, 6);
        Assert.Equal(LocOf(standard, FieldPosition.Shortstop).X, LocOf(adjusted, FieldPosition.Shortstop).X, 6);
    }

    [Fact]
    public void NoFirstBaseRunner_DoublePlayShiftNotApplied()
    {
        var standard = Standard();
        // 走者二塁のみ（一塁は空き）: 併殺態勢は一塁の走者が条件＝退く。二塁手は無風。
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: false, onSecond: true, outs: 0, DefensiveTactics.Default, C);
        Assert.Equal(LocOf(standard, FieldPosition.SecondBase).X, LocOf(adjusted, FieldPosition.SecondBase).X, 6);
    }

    // ===== 二塁走者へのけん制位置（遊撃手だけ） =====

    [Fact]
    public void SecondBaseOnly_ShortstopLeansButSecondBasemanAndFirstBasemanUnchanged()
    {
        var standard = Standard();
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: false, onSecond: true, outs: 0, DefensiveTactics.Default, C);

        var ss0 = LocOf(standard, FieldPosition.Shortstop);
        var ss1 = LocOf(adjusted, FieldPosition.Shortstop);
        Assert.True(ss1.X > ss0.X, "遊撃手が二塁方向へ寄っていない");

        // 二塁手は「遊撃手だけ」の決定どおり動かない。一塁手も走者一塁でないので動かない。
        Assert.Equal(LocOf(standard, FieldPosition.SecondBase).X, LocOf(adjusted, FieldPosition.SecondBase).X, 6);
        Assert.Equal(LocOf(standard, FieldPosition.FirstBase).X, LocOf(adjusted, FieldPosition.FirstBase).X, 6);
        Assert.Equal(LocOf(standard, FieldPosition.FirstBase).Z, LocOf(adjusted, FieldPosition.FirstBase).Z, 6);
    }

    [Fact]
    public void FirstAndSecond_ShortstopCombinesButCapsTowardSecondBase()
    {
        // 一二塁・2アウト未満: 併殺態勢（一塁の条件）＋二塁けん制（二塁の条件）が遊撃手に重なる。
        // 単純加算なら DoublePlayLateralShiftM(2.5) + SecondBasePickoffLateralShiftM(2.0) = 4.5 だが、
        // 上限 ShortstopMaxLateralShiftTowardSecondM(3.0) で止まる。
        // 既定の寄り（issue #2249 で 1.5＋1.0＝2.5）は上限に届かないので、上限の仕組みは旧値で確かめる。
        var c = C with { DoublePlayLateralShiftM = 2.5, SecondBasePickoffLateralShiftM = 2.0 };
        var standard = Standard();
        var onlyFirst = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: false, outs: 0, DefensiveTactics.Default, c);
        var onlySecond = RunnerAlignment.Adjust(standard, onFirst: false, onSecond: true, outs: 0, DefensiveTactics.Default, c);
        var both = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: true, outs: 0, DefensiveTactics.Default, c);

        var ssBase = LocOf(standard, FieldPosition.Shortstop).X;
        var ssOnlyFirstShift = LocOf(onlyFirst, FieldPosition.Shortstop).X - ssBase;
        var ssOnlySecondShift = LocOf(onlySecond, FieldPosition.Shortstop).X - ssBase;
        var ssBothShift = LocOf(both, FieldPosition.Shortstop).X - ssBase;

        Assert.True(ssBothShift > ssOnlyFirstShift, "一二塁の寄りが一塁だけより大きくない");
        Assert.True(ssBothShift > ssOnlySecondShift, "一二塁の寄りが二塁だけより大きくない");
        Assert.True(ssBothShift <= c.ShortstopMaxLateralShiftTowardSecondM + 1e-9, "遊撃手が二塁へ寄りすぎている（上限超え）");
        Assert.True(ssBothShift < ssOnlyFirstShift + ssOnlySecondShift - 1e-9, "単純加算のまま＝上限が効いていない");
    }

    // ===== 守備指示との重ね方（指示を優先・ベース付きは残る） =====

    [Fact]
    public void ManualInfieldIn_CancelsDoublePlayAndPickoffLean_ButFirstBaseHoldPersists()
    {
        var standard = Standard();
        var tactics = new DefensiveTactics { Infield = DefenseDepth.In };
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: true, outs: 0, tactics, C);

        // 二塁けん制（走者二塁の条件）は内野前進の指示で退く。
        Assert.Equal(LocOf(standard, FieldPosition.Shortstop).X, LocOf(adjusted, FieldPosition.Shortstop).X, 6);
        Assert.Equal(LocOf(standard, FieldPosition.SecondBase).X, LocOf(adjusted, FieldPosition.SecondBase).X, 6);
    }

    [Fact]
    public void ManualInfieldIn_WithFirstBaseOpenSecond_StillHoldsFirstBase()
    {
        var standard = Standard();
        var tactics = new DefensiveTactics { Infield = DefenseDepth.In };
        var adjusted = RunnerAlignment.Adjust(standard, onFirst: true, onSecond: false, outs: 0, tactics, C);
        var before = LocOf(standard, FieldPosition.FirstBase);
        var after = LocOf(adjusted, FieldPosition.FirstBase);
        Assert.True(after.Z < before.Z - 3.0, "内野前進の指示でも一塁手のベース付きは続く");
    }

    [Fact]
    public void BuntShift_CancelsFirstBaseHold_ChargeWins()
    {
        // バントシフトで一塁手がチャージするときだけ、ベース付きが負ける（オーナー決定）。
        // AlignmentTactics 済みの配置（チャージ後）をそのまま渡し、RunnerAlignment がそれを上書きしないことを見る。
        var standard = Standard();
        var tactics = new DefensiveTactics { BuntShift = true };
        var charged = AlignmentTactics.Adjust(standard, tactics, C);
        var adjusted = RunnerAlignment.Adjust(charged, onFirst: true, onSecond: false, outs: 0, tactics, C);

        var chargedFirst = LocOf(charged, FieldPosition.FirstBase);
        var afterFirst = LocOf(adjusted, FieldPosition.FirstBase);
        Assert.Equal(chargedFirst.X, afterFirst.X, 6);
        Assert.Equal(chargedFirst.Z, afterFirst.Z, 6);
    }

    // ===== 判定が使う配置＝組み立て方そのもの（AlignmentTactics の後に重ねる） =====

    [Fact]
    public void ComposesAfterAlignmentTactics_InfieldInThenFirstBaseHold()
    {
        var standard = Standard();
        var tactics = new DefensiveTactics { Infield = DefenseDepth.In };
        var composed = RunnerAlignment.Adjust(AlignmentTactics.Adjust(standard, tactics, C),
            onFirst: true, onSecond: false, outs: 0, tactics, C);

        // 一塁手は「内野前進した位置」ではなく「ベースに付く位置」(Z小さい)。
        var afterFirst = LocOf(composed, FieldPosition.FirstBase);
        Assert.True(afterFirst.Z < LocOf(standard, FieldPosition.FirstBase).Z - 3.0);
        // 三塁手は内野前進の倍率がそのまま効く（併殺態勢・ベース付きの対象外）。
        var thirdIn = LocOf(AlignmentTactics.Adjust(standard, tactics, C), FieldPosition.ThirdBase);
        var thirdComposed = LocOf(composed, FieldPosition.ThirdBase);
        Assert.Equal(thirdIn.Z, thirdComposed.Z, 6);
    }

    // ===== 判定の野手配列と守備ビューの開始位置が一致する（issue #2122 完了条件） =====
    //
    // GameEngine が打球解決（FieldingResolver）とタイムライン生成（TimelineBuilder.BuildBattedBall）の両方へ
    // 渡す fielders は同じ1つの参照（AtBatSession.ThrowNextPitch 内の `fielders` 変数）なので、判定とタイムラインの
    // FielderStarts は構造的に食い違わない。ここでは「その fielders が実際に走者状況を反映しているか」を、
    // 手動（brain無し）の試合を多数走らせて実測で確かめる。

    [Fact]
    public void LiveGames_FirstBaseOnlyPlateAppearances_TimelineShowsFirstBasemanHoldingTheBag()
    {
        const int games = 40;
        var sawHeld = new bool[games];
        var sawStandardWithSecondOccupied = new bool[games];
        Parallel.For(0, games, i =>
        {
            var rng = new Xoshiro256Random(55000UL + (ulong)i);
            var away = ManualTeam("A");
            var home = ManualTeam("H");
            var r = GameEngine.Play(away, home, new GameContext { CaptureTimelines = true }, rng);
            foreach (var e in r.Log)
            {
                if (e.Timeline?.FielderStarts is not { } starts || !starts.TryGetValue(FieldPosition.FirstBase, out var fb))
                    continue;
                if (e.BaseFirstBefore && !e.BaseSecondBefore)
                {
                    // 塁（本塁から対角≈19.4m）へ寄っている＝定位置（Z≈24.7）より明確に浅い。
                    if (fb.Z < 22.0) sawHeld[i] = true;
                }
                else if (e.BaseFirstBefore && e.BaseSecondBefore)
                {
                    // 一二塁: 一塁手は定位置のまま（Z≈24.7 近辺）。
                    if (fb.Z > 22.0) sawStandardWithSecondOccupied[i] = true;
                }
            }
        });
        Assert.True(sawHeld.Count(x => x) >= 3, $"一塁手が塁へ寄った打席が少なすぎる（{sawHeld.Count(x => x)}/{games} 試合）");
        Assert.True(sawStandardWithSecondOccupied.Count(x => x) >= 1,
            $"一二塁で一塁手が定位置のままの打席が見つからない（{sawStandardWithSecondOccupied.Count(x => x)}/{games} 試合）");
    }

    private static Team ManualTeam(string name)
    {
        var order = new List<Player>
        {
            PosPlayer(FieldPosition.Catcher), PosPlayer(FieldPosition.FirstBase), PosPlayer(FieldPosition.SecondBase),
            PosPlayer(FieldPosition.ThirdBase), PosPlayer(FieldPosition.Shortstop), PosPlayer(FieldPosition.LeftField),
            PosPlayer(FieldPosition.CenterField), PosPlayer(FieldPosition.RightField),
            PosPlayer(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    private static Player PosPlayer(FieldPosition p) => new()
    {
        Name = p.ToString(),
        Position = p,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50,
    };
}
