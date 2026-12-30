using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// F2 配線（設計書12 §3, Slice C）: 本塁生還が確率テーブルから「送り判定＋時間の勝負」に切り替わる。
/// null コンテキストは従来テーブルへフォールバック（決定論・後方互換）。
/// </summary>
public sealed class BaserunningHomePlayTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    private static HomePlayContext Context(
        double distanceM, double fieldedAt, int arm, double aggression,
        DefenseDepth depth = DefenseDepth.Normal, bool isFly = false)
    {
        var situation = new HomePlaySituation(
            new Vector3D(0, 0, distanceM), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps);
        return new HomePlayContext(Field, situation, new TacticsCoefficients(), aggression, depth, isFly);
    }

    [Fact]
    public void WithHomeContext_ContestedPlay_ProducesBothScoresAndHomeOuts()
    {
        // 接戦帯（浅い当たり・積極送り）を多数試行 → 生還と憤死の両方が出る。憤死は追加アウト＋本塁Outレッグ。
        var home = Context(distanceM: 15, fieldedAt: 0.85, arm: 60, aggression: 1.0);
        var rng = new Xoshiro256Random(5);
        int scored = 0, homeOuts = 0, outMoves = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Third = new Player { Speed = 50, Baserunning = 50 } };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, C, rng, collectMoves: true, home);
            scored += runs;
            homeOuts += extraOuts;
            outMoves += moves.Count(m => m is { FromBase: 3, ToBase: 4, Out: true });
        }
        Assert.True(scored > 0, "本塁生還が一度も出ない");
        Assert.True(homeOuts > 0, "本塁憤死が一度も出ない（送球 vs 走者が機能していない）");
        Assert.Equal(homeOuts, outMoves); // 追加アウトは本塁Outレッグと一致
    }

    // --- 本塁でのダブルタッチアウト（issue #984, OPEN-QUESTIONS Q27選択肢2, 監督決定2026-11-15）---
    // 二・三塁の単打で三塁走者を本塁で刺した直後、本塁へ送られた二塁走者は「新しい送球」でなく
    // 「ボールを持って本塁に居る捕手（1人目のタッチ完了＋切り替え秒）」との勝負になる。
    // 修正前は送球使用済み（outThrowUsed）の例外で、二塁走者は判定を通らず無条件に生還していた。
    //
    // 既定係数では「三塁走者が刺される浅い当たり」と「二塁走者が送られる深い当たり」がほぼ重ならない
    // （2人の到達差は約2.8秒・margin→確率の幅は0.25秒）。場面を作るため、判定の幅（HomeMarginScale）を
    // 2.0秒へ広げ、送り判定の閾値を下限まで下げた「全部回す」采配にする。ダブルタッチの式そのものは既定のまま。
    private static readonly BaserunningCoefficients Wide = C with { HomeMarginScale = 2.0 };

    private static HomePlayContext SendEveryoneContext(double distanceM, double fieldedAt, int arm)
    {
        var situation = new HomePlaySituation(
            new Vector3D(0, 0, distanceM), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps);
        // 安打の本塁送り（issue #2333）も含めて全員送る
        var sendAll = new TacticsCoefficients
        {
            SendHomeMinSuccess = 0.0, SendHomeAggressionSpan = 0.0,
            SendHomeOnHitMinSuccess = 0.0, SendHomeOnHitOneOutMinSuccess = 0.0, SendHomeOnHitTwoOutMinSuccess = 0.0,
        };
        return new HomePlayContext(Field, situation, sendAll, 1.0, DefenseDepth.Normal, false);
    }

    private static (int DoubleOuts, int LeadOutTrailingScored, int Checked) RunDoubleTagPlays(ulong seed, int trials)
    {
        // 外野前ヒット・強肩: 鈍足の三塁走者は刺されうるし、俊足の二塁走者は送られる。
        var home = SendEveryoneContext(distanceM: 40, fieldedAt: 2.2, arm: 90);
        var rng = new Xoshiro256Random(seed);
        int doubleOuts = 0, trailingScored = 0, checkedPlays = 0;
        for (var i = 0; i < trials; i++)
        {
            var r2 = new Player { Name = "R2", Speed = 95, Baserunning = 90 };
            var r3 = new Player { Name = "R3", Speed = 5, Baserunning = 10 };
            var bases = new BaseState { Second = r2, Third = r3 };
            var (_, extraOuts, baseOuts, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, Wide, rng, collectMoves: true, home);

            var lead = moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r3) && m.ToBase == 4);
            if (lead is not { Out: true }) continue;
            var trailing = moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r2) && m.ToBase == 4);
            if (trailing is null) continue; // 送られなかった（このプレーでは起きない）
            checkedPlays++;

            var leadArrive = HomePlayResolver.RunnerTimeSeconds(r3, 3, 4, Field, Wide, lead.ExtraStartDelaySeconds);
            var trailingArrive = HomePlayResolver.RunnerTimeSeconds(r2, 2, 4, Field, Wide, trailing.ExtraStartDelaySeconds);
            if (trailing.Out)
            {
                doubleOuts++;
                Assert.Equal(2, extraOuts);
                Assert.Equal(2, baseOuts.Home);
                // 判定＝絵（#316）: 2人目は1人目のタッチの後、切り替え秒を置いてから刺される。
                Assert.True(trailingArrive >= leadArrive + C.HomeDoubleTagSeconds - 1e-9,
                    $"2人目が1人目のタッチより前に刺されている: lead={leadArrive:F3} trailing={trailingArrive:F3}");
                Assert.Null(trailing.ThrowScatter); // 新しい送球は無い
            }
            else
            {
                trailingScored++;
            }
        }
        return (doubleOuts, trailingScored, checkedPlays);
    }

    [Fact]
    public void DoubleTag_LeadOutAtHome_TrailingRunnerCanAlsoBeTaggedOut()
    {
        var (doubleOuts, trailingScored, checkedPlays) = RunDoubleTagPlays(seed: 5, trials: 5000);
        Assert.True(checkedPlays > 200, $"三塁走者憤死＋二塁走者突入の場面が少なすぎる＝テストが空回り: {checkedPlays}");
        // 成立する場面（捕手が2人目にも間に合う）と、成立しない場面（2人目が先に還る）の両方が出る。
        Assert.True(doubleOuts > 0, $"ダブルタッチアウトが一度も出ない（checked={checkedPlays}）");
        Assert.True(trailingScored > 0, $"2人目が一度も還らない＝切り替え秒が判定に効いていない（checked={checkedPlays}）");
    }

    [Fact]
    public void DoubleTag_SameSeed_SameResult()
    {
        Assert.Equal(RunDoubleTagPlays(seed: 77, trials: 800), RunDoubleTagPlays(seed: 77, trials: 800));
    }

    [Fact]
    public void DoubleTag_LongerSwitchSeconds_LetsMoreTrailingRunnersScore()
    {
        // 切り替え秒（物理層の係数）が判定に効いている: 捕手の持ち替えが遅いほど2人目は還る。
        double ScoreShare(double switchSeconds)
        {
            var c = Wide with { HomeDoubleTagSeconds = switchSeconds };
            var home = SendEveryoneContext(distanceM: 40, fieldedAt: 2.2, arm: 90);
            var rng = new Xoshiro256Random(9);
            int scored = 0, n = 0;
            for (var i = 0; i < 5000; i++)
            {
                var r2 = new Player { Speed = 95, Baserunning = 90 };
                var r3 = new Player { Speed = 5, Baserunning = 10 };
                var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                    new BaseState { Second = r2, Third = r3 }, PlateAppearanceResult.Single, new Player(), 0, c, rng,
                    collectMoves: true, home);
                if (moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r3) && m.ToBase == 4) is not { Out: true }) continue;
                if (moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r2) && m.ToBase == 4) is not { } t) continue;
                n++;
                if (!t.Out) scored++;
            }
            Assert.True(n > 100, $"場面が少なすぎる: {n}");
            return (double)scored / n;
        }
        var quick = ScoreShare(0.0);
        var slow = ScoreShare(2.0);
        Assert.True(slow > quick + 0.10, $"切り替え秒を延ばしても2人目の生還が増えない: quick={quick:F3} slow={slow:F3}");
    }

    // --- バックホーム悪送球（2026-08-30, design-14 P1-6型の二値ロールをバックホームへ拡張）---
    // 「外野からのバックホームが毎回ドンピシャで届く」違和感の是正。RelayThrowErrorBaseProb=1.0（極端値）で
    // 「守備が勝つ場面は必ず悪送球に転じる」ことを固定し、既存の WithHomeContext_ContestedPlay_... と
    // 同じ接戦コンテキストで「本塁憤死が消える」ことを検証する。

    [Fact]
    public void WildThrow_GuaranteedError_HugeScatter_EliminatesHomeOuts_ConvertsToScores()
    {
        // 逸れ幅を極端に大きくして回収が絶対に間に合わない境界を固定する（design-12 §3.8の回収レースが
        // 「逸れ幅が十分大きければ結局セーフ」という極限で従来の二値モデルへ縮退することの契約）。
        var home = Context(distanceM: 15, fieldedAt: 0.85, arm: 60, aggression: 1.0);
        var coeff = C with { RelayThrowErrorBaseProb = 1.0, WildThrowScatterSigmaM = 500.0 };
        var rng = new Xoshiro256Random(5);
        int scored = 0, homeOuts = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Third = new Player { Speed = 50, Baserunning = 50 } };
            var (runs, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, coeff, rng, collectMoves: true, home);
            scored += runs;
            homeOuts += extraOuts;
        }
        Assert.True(scored > 0, "本塁生還が一度も出ない");
        // logistic は 0.01/0.99 にクランプされるため厳密に0にはならない（極端に不利でも1%は残る）。
        // 「ほぼ全滅している」ことだけを確認する。
        Assert.True(homeOuts <= 40, $"逸れ幅が極端に大きいのに本塁憤死が残りすぎている: {homeOuts}/2000");
    }

    [Fact]
    public void WildThrow_GuaranteedError_TinyScatter_RecoveryOftenSavesTheOut()
    {
        // design-12 §3.8の核心: 悪送球が確定しても「毎回即セーフ」にはしない。逸れ幅が小さければ
        // 受け手自身がすぐ拾い直し、アウトのまま残るケースが（逸れ幅が大きい場合と比べて）相応に増える。
        var home = Context(distanceM: 15, fieldedAt: 0.85, arm: 60, aggression: 1.0); // 生還・憤死の両方が出る接戦
        var coeff = C with { RelayThrowErrorBaseProb = 1.0, WildThrowScatterSigmaM = 0.05 };
        var rng = new Xoshiro256Random(5);
        int homeOuts = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Third = new Player { Speed = 50, Baserunning = 50 } };
            var (_, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, coeff, rng, collectMoves: true, home);
            homeOuts += extraOuts;
        }
        Assert.True(homeOuts > 40, $"逸れ幅が小さいのに拾い直しで守れているアウトが少なすぎる（回収レースが機能していない）: {homeOuts}/2000");
    }

    [Fact]
    public void WildThrow_Disabled_MatchesPreExistingBehavior_NoOutsEliminated()
    {
        // 悪送球を無効にする(RelayThrowErrorBaseProb=0)と、憤死が1件以上出る（見ているのはこれだけ）。
        var home = Context(distanceM: 15, fieldedAt: 0.85, arm: 60, aggression: 1.0);
        var coeff = C with { RelayThrowErrorBaseProb = 0.0 };
        var rng = new Xoshiro256Random(5);
        int homeOuts = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Third = new Player { Speed = 50, Baserunning = 50 } };
            var (_, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, coeff, rng, collectMoves: true, home);
            homeOuts += extraOuts;
        }
        Assert.True(homeOuts > 0, "悪送球オフでも本塁憤死が出ない（既存挙動が壊れている）");
    }

    [Fact]
    public void WildThrow_OnGroundBallForceAtHome_NearlyNeverEndsInHomeOut_AndSecondRunnerReachesThird()
    {
        // 内野前進×本塁封殺（ゴロ, design-12 G1）でも同じ悪送球連鎖が効く。二塁走者が同時に居れば
        // 悪送球1本で三塁まで押し上がる（design-14型の連鎖のバックホームへの拡張）。
        // 注: 本塁へ投げた時点で二塁走者は必ず三塁へ進む（BaserunningModel）ので、押し上げ自体は悪送球の有無を見分けない。
        // ここで見るのは「逸れ幅が極端なら本塁憤死がほぼ消える」ことと、その連鎖で2→3の移動が出ること。
        var coeff = C with { RelayThrowErrorBaseProb = 1.0, WildThrowScatterSigmaM = 500.0 }; // 回収が絶対に間に合わない極端値
        var runner = new Player { Speed = 85, Baserunning = 80 }; // 積極的に本塁を狙う快足走者
        var rng = new Xoshiro256Random(5);
        var homeOuts = 0;
        var sawExtraAdvance = 0;
        for (var i = 0; i < 2000; i++)
        {
            var second = new Player { Speed = 50, Baserunning = 50 };
            var bases = new BaseState { Second = second, Third = runner };
            var (_, _, baseOuts, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, coeff, rng, collectMoves: true, Grounder(DefenseDepth.In));
            homeOuts += baseOuts.Home;
            if (moves.Any(m => m.Runner == second && m.FromBase == 2 && m.ToBase == 3 && !m.Out)) sawExtraAdvance++;
        }
        Assert.True(homeOuts <= 40, $"逸れ幅が極端に大きいのに本塁憤死が残りすぎている: {homeOuts}/2000"); // clamp下限(1%)の残り分
        Assert.True(sawExtraAdvance > 0, "本塁への悪送球で二塁走者が三塁へ押し上がるケースが一度も出ない");
    }

    [Fact]
    public void NullContext_ThirdRunner_AlwaysScores_NoOuts()
    {
        // 回帰: home=null は従来テーブル＝三塁走者は単打で無条件生還・アウトは出ない。
        var rng = new Xoshiro256Random(5);
        int totalRuns = 0, totalOuts = 0;
        for (var i = 0; i < 500; i++)
        {
            var bases = new BaseState { Third = new Player { Baserunning = 50 } };
            var (runs, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, C, rng, collectMoves: true, home: null);
            totalRuns += runs;
            totalOuts += extraOuts;
        }
        Assert.Equal(500, totalRuns); // 毎回 三塁走者が生還
        Assert.Equal(0, totalOuts);   // 安打で走塁アウトは出ない
    }

    [Fact]
    public void SafeDeepPlay_RunnerScores_OverwhelminglySafe()
    {
        // 深い当たり（長い送球・遅い処理）は三塁走者が悠々生還。生還確率は上限0.99クランプなので
        // ごく稀（≈1%）に刺されるが、圧倒的多数は生還する。
        var home = Context(distanceM: 100, fieldedAt: 3.8, arm: 50, aggression: 0.5);
        var rng = new Xoshiro256Random(1);
        int runsTotal = 0;
        for (var i = 0; i < 500; i++)
        {
            var bases = new BaseState { Third = new Player { Speed = 50, Baserunning = 50 } };
            var (runs, _, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 0, C, rng, collectMoves: false, home);
            runsTotal += runs;
        }
        Assert.True(runsTotal >= 485, $"深い当たりで生還が少なすぎる: {runsTotal}/500");
    }

    // --- G1: 内野深さ×ゴロ×本塁（設計書12 §4/§5, 深さの相互参照） ---

    // 内野ゴロ（処理点35m・肩50）の三塁走者。前進は浅く処理（fielded早い）を模す。
    // earlier=強い当たりで、どの深さでも処理がそのぶん早い[s]。
    private static HomePlayContext Grounder(DefenseDepth depth, double earlier = 0.0)
    {
        var fielded = (depth == DefenseDepth.In ? 1.3 : depth == DefenseDepth.Deep ? 1.7 : 1.5) - earlier;
        return new(Field,
            new HomePlaySituation(new Vector3D(0, 0, 35), fielded, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, depth, IsFly: false);
    }

    private static (int runs, int homeOuts) GrounderR3(DefenseDepth depth, Player runner, int trials = 3000, ulong seed = 5, double earlier = 0.0)
    {
        var rng = new Xoshiro256Random(seed);
        int runs = 0, homeOuts = 0;
        for (var i = 0; i < trials; i++)
        {
            var bases = new BaseState { Third = runner };
            var (r, _, baseOuts, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: false, Grounder(depth, earlier));
            runs += r; homeOuts += baseOuts.Home;
        }
        return (runs, homeOuts);
    }

    [Fact]
    public void InfieldDepth_OrdersGrounderScoring_DeepConcedes_InSuppresses()
    {
        var avg = new Player { Speed = 50, Baserunning = 50 };
        // 強いゴロ（通常守備で0.85秒の処理）で比べる。普通の当たりは、通常守備なら守備が1点を渡す（issue #3520）。
        const double hard = 0.65;
        var deep = GrounderR3(DefenseDepth.Deep, avg, earlier: hard);
        var normal = GrounderR3(DefenseDepth.Normal, avg, earlier: hard);
        var inn = GrounderR3(DefenseDepth.In, avg, earlier: hard);

        Assert.Equal(3000, deep.runs);       // 後退＝献上＝無条件生還
        Assert.Equal(0, deep.homeOuts);
        // 通常＝本塁の時間の勝負（issue #1788）。前進より送球が長い分、生還しやすく憤死も出る。
        Assert.InRange(normal.runs, 1700, 2200);
        Assert.True(normal.homeOuts > 0, "通常守備で本塁憤死が一度も出ない（送球vs走者の時間の勝負になっていない）");
        // 前進＝本塁で勝負。平均走者は自重が多く生還を抑える（通常より下）＝AIの前進が報われる。
        Assert.True(inn.runs < normal.runs, $"内野前進が生還を抑えていない: In={inn.runs} Normal={normal.runs}");
        // 深さの順（後退＞通常＞前進）を保つ。
        Assert.True(deep.runs > normal.runs, $"後退が通常より生還を抑えていない: Deep={deep.runs} Normal={normal.runs}");
    }

    [Fact]
    public void InfieldIn_FastRunner_ChallengesAndCanBeGunnedDown()
    {
        // 快足走者は内野前進でも本塁へ突入＝生還も憤死も出る（際どいクロスプレーのドラマ）。
        var fast = new Player { Speed = 85, Baserunning = 80 };
        var (runs, homeOuts) = GrounderR3(DefenseDepth.In, fast);
        Assert.True(runs > 0, "快足でも一度も生還しない");
        Assert.True(homeOuts > 0, "内野前進で本塁憤死(タッチアウト)が一度も出ない");
    }

    // --- Issue #90: 犠飛のタッチアップ（フライ捕球の実試合経路で r3 が捕球時刻起点の物理レース） ---

    // 犠飛の外野フライ捕球（処理点 distanceM・肩 arm・捕球時刻 fieldedAt）。IsFly:true・ゴロ深さは無関係。
    private static HomePlayContext SacFly(double distanceM, double fieldedAt, int arm = 50, double aggression = 0.5)
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, distanceM), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), aggression, DefenseDepth.Normal, IsFly: true);

    private static (int runs, int homeOuts, int outMoves, int scoreMoves) SacFlyR3(
        HomePlayContext home, Player runner, int trials = 3000, ulong seed = 5)
    {
        var rng = new Xoshiro256Random(seed);
        int runs = 0, homeOuts = 0, outMoves = 0, scoreMoves = 0;
        for (var i = 0; i < trials; i++)
        {
            var bases = new BaseState { Third = runner };
            var (r, _, baseOuts, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, home);
            runs += r;
            homeOuts += baseOuts.Home;
            outMoves += moves.Count(m => m is { FromBase: 3, ToBase: 4, Out: true });
            scoreMoves += moves.Count(m => m is { FromBase: 3, ToBase: 4, Out: false });
        }
        return (runs, homeOuts, outMoves, scoreMoves);
    }

    [Fact]
    public void SacFly_DeepOutfieldFly_ScoresRunnerFromThird()
    {
        // 深い中堅フライ（95m・遅い捕球）＝送球が長く、平均走者は悠々タッチアップ生還。
        var (runs, homeOuts, _, _) = SacFlyR3(SacFly(distanceM: 95, fieldedAt: 3.6), new Player { Speed = 50, Baserunning = 50 });
        Assert.True(runs >= 2850, $"深い犠飛で生還が少なすぎる: {runs}/3000");
        Assert.True(homeOuts < 150, $"深い犠飛で憤死が多すぎる（送球が長く圧倒的に生還・ごく稀な刺殺のみ想定）: {homeOuts}/3000");
    }

    [Fact]
    public void SacFly_ShallowFly_RunnerHolds_NoRunNoOut()
    {
        // 浅い左翼フライ（30m・早い捕球・強肩）＝送球が短く自重。生還も憤死も出ず三塁に残る（RNG非消費の流儀）。
        var runner = new Player { Speed = 50, Baserunning = 50 };
        var rng = new Xoshiro256Random(5);
        int runs = 0, outs = 0, heldAtThird = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Third = runner };
            var (r, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: false,
                SacFly(distanceM: 30, fieldedAt: 1.2, arm: 85));
            runs += r; outs += extraOuts;
            if (ReferenceEquals(bases.Third, runner)) heldAtThird++;
        }
        Assert.Equal(0, runs);         // 浅いフライでは自重＝生還ゼロ
        Assert.Equal(0, outs);         // 自重なので憤死も出ない
        Assert.Equal(2000, heldAtThird); // 走者は三塁に残る
    }

    [Fact]
    public void SacFly_ContestedFly_ProducesBothScoresAndHomeOuts()
    {
        // 接戦帯（中程度の深さ・積極送り）＝タッチアップ生還と本塁憤死の両方が出る。憤死は追加アウト＋本塁Outレッグ。
        var (runs, homeOuts, outMoves, scoreMoves) = SacFlyR3(
            SacFly(distanceM: 58, fieldedAt: 2.4, arm: 70, aggression: 1.0), new Player { Speed = 55, Baserunning = 50 });
        Assert.True(runs > 0, "接戦帯の犠飛で生還が一度も出ない");
        Assert.True(homeOuts > 0, "タッチアップ失敗（本塁走塁死）が一度も出ない");
        Assert.Equal(homeOuts, outMoves);   // 追加アウトは本塁Outレッグと一致
        Assert.Equal(runs, scoreMoves);     // 生還数は本塁Safeレッグと一致
    }

    [Fact]
    public void SacFly_FasterRunner_ScoresMoreThanSlow()
    {
        // 同じ中程度の深さのフライで、快足＞鈍足の順に生還が単調。
        var context = SacFly(distanceM: 55, fieldedAt: 2.3, arm: 60, aggression: 0.7);
        var slow = SacFlyR3(context, new Player { Speed = 20, Baserunning = 30 });
        var fast = SacFlyR3(context, new Player { Speed = 90, Baserunning = 85 });
        Assert.True(fast.runs > slow.runs, $"快足が鈍足より生還していない: slow={slow.runs} fast={fast.runs}");
    }

    [Fact]
    public void SacFly_NullContext_FallsBackToTable_Unchanged()
    {
        // 回帰: home=null（純テーブル経路・単体テスト）は従来の SacFlyScoreProb（≈0.30）のまま。憤死は出ない。
        var rng = new Xoshiro256Random(5);
        int runs = 0, outs = 0;
        for (var i = 0; i < 5000; i++)
        {
            var bases = new BaseState { Third = new Player { Speed = 50, Baserunning = 50 } };
            var (r, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: false, home: null);
            runs += r; outs += extraOuts;
        }
        Assert.InRange(runs / 5000.0, 0.26, 0.34); // SacFlyScoreProb=0.30 近傍
        Assert.Equal(0, outs);                       // テーブル経路では走塁死は出ない
    }

    // --- G2: ライナー併殺（コンタクト始動の一塁走者が空中で捕られ戻れない, 設計書12 §4） ---

    // 接戦帯のライナー捕球（処理点15m・肩30・滞空0.5s）。一塁走者ありの内野ゴロ凡打を想定。
    private static HomePlayContext LinerCatch(bool isFly)
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, 15), 0.5, new Player { ArmStrength = 30 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: isFly);

    private static (int extraOuts, int linerOutMoves) ContactR1OnFly(
        StartType r1Start, bool isFly, int trials = 3000, ulong seed = 5)
    {
        var rng = new Xoshiro256Random(seed);
        var extraOuts = 0;
        var linerOutMoves = 0;
        for (var i = 0; i < trials; i++)
        {
            var bases = new BaseState { First = new Player { Speed = 50 } };
            var (_, outs, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng,
                collectMoves: true, LinerCatch(isFly), r1Start);
            extraOuts += outs;
            linerOutMoves += moves.Count(m => m is { FromBase: 1, ToBase: 1, Out: true });
        }
        return (extraOuts, linerOutMoves);
    }

    [Fact]
    public void ContactStart_CaughtLiner_CanDoubleOffTheRunner()
    {
        // extraOuts には既存の一般併殺(DoublePlayProb, r1の有無だけで独立に発生)も混ざるため、
        // 新メカニズム固有の判定は「一塁へ戻れず」のレッグ数(linerOutMoves)で見る。
        var (_, linerOutMoves) = ContactR1OnFly(StartType.Contact, isFly: true);
        Assert.True(linerOutMoves > 0, "コンタクト始動のライナー併殺が一度も出ない");
    }

    [Fact]
    public void NormalStart_SameCatch_NeverDoublesOff()
    {
        // 通常スタート（エンドラン無し）は同じ捕球でも戻る余裕がある前提＝この追加リスクの対象外。
        // extraOuts自体は既存の一般併殺で非ゼロになり得るため、新メカニズム固有のレッグ数だけを見る。
        var (_, linerOutMoves) = ContactR1OnFly(StartType.Normal, isFly: true);
        Assert.Equal(0, linerOutMoves);
    }

    [Fact]
    public void ContactStart_GroundBall_NeverTriggersLinerDoubleOff()
    {
        // ゴロ（IsFly:false）は対象外。一般併殺(DoublePlayProb)以外の追加アウトは出ない。
        var (_, linerOutMoves) = ContactR1OnFly(StartType.Contact, isFly: false);
        Assert.Equal(0, linerOutMoves);
    }

    // --- #87: 満塁の単打で二塁走者が消失するバグの回帰 ---
    // (1) newSecond/newThird の2変数上書き (2) 安打側のフォース進塁の欠落、の両方を検出する。

    [Fact]
    public void BasesLoaded_Single_ForcedRunners_NoneVanish_ThirdCannotHoldAtThird()
    {
        // 三塁への送球が有利（近距離・速い処理・強肩）＋超慎重(aggression=0)＝二塁走者は本来なら自重したい
        // 状況。しかし満塁なのでフォース: 三塁走者は自重不可（無条件生還）、二塁走者は自重できず三塁へ、
        // 一塁走者は二塁へ確定する。誰も消えない。
        var home = Context(distanceM: 10, fieldedAt: 0.3, arm: 80, aggression: 0.0);
        var rng = new Xoshiro256Random(5);
        var r1 = new Player { Name = "R1", Baserunning = 50 };
        var r2 = new Player { Name = "R2", Baserunning = 50 };
        var r3 = new Player { Name = "R3", Baserunning = 50 };
        var batter = new Player { Name = "Batter" };
        var bases = new BaseState { First = r1, Second = r2, Third = r3 };

        var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
            bases, PlateAppearanceResult.Single, batter, 0, C, rng, collectMoves: true, home);

        Assert.Equal(1, runs);       // 三塁走者(フォース)は自重できず無条件生還
        Assert.Equal(0, extraOuts);
        Assert.Equal(3, bases.RunnerCount); // 誰も消えない: 二塁走者・一塁走者・打者が塁上に残る
        Assert.Same(r2, bases.Third);   // 二塁走者は自重できず三塁へ押し出される
        Assert.Same(r1, bases.Second);  // 一塁走者は二塁へ確定
        Assert.Same(batter, bases.First);
        Assert.Contains(moves, m => m.Runner == r3 && m.FromBase == 3 && m.ToBase == 4 && !m.Out);
        Assert.Contains(moves, m => m.Runner == r2 && m.FromBase == 2 && m.ToBase == 3 && !m.Out);
        Assert.Contains(moves, m => m.Runner == r1 && m.FromBase == 1 && m.ToBase == 2 && !m.Out);
    }

    // --- #87 完了条件: 打席の前後で 走者数 + 得点 + アウト が保存される（走者を落とさない） ---

    [Fact]
    public void RunnerAdvance_ConservesRunnerCountAcrossRandomConfigurations()
    {
        var rng = new Xoshiro256Random(2026);
        var results = new[]
        {
            PlateAppearanceResult.Single, PlateAppearanceResult.Double, PlateAppearanceResult.ReachedOnError,
        };

        for (var trial = 0; trial < 5000; trial++)
        {
            var r1 = rng.NextDouble() < 0.5 ? new Player { Name = "R1", Baserunning = rng.NextInt(20, 90) } : null;
            var r2 = rng.NextDouble() < 0.5 ? new Player { Name = "R2", Baserunning = rng.NextInt(20, 90) } : null;
            var r3 = rng.NextDouble() < 0.5 ? new Player { Name = "R3", Baserunning = rng.NextInt(20, 90) } : null;
            var batter = new Player { Name = "Batter" };
            var bases = new BaseState { First = r1, Second = r2, Third = r3 };
            var preRunners = bases.RunnerCount;

            HomePlayContext? home = rng.NextDouble() < 0.5
                ? Context(
                    distanceM: rng.NextInt(10, 100), fieldedAt: 0.3 + rng.NextDouble() * 3.0,
                    arm: rng.NextInt(30, 95), aggression: rng.NextDouble())
                : null;
            var result = results[rng.NextInt(0, results.Length)];

            var (runs, extraOuts) = BaserunningModel.Apply(bases, result, batter, currentOuts: 0, C, rng, home);

            var onBase = new[] { bases.First, bases.Second, bases.Third }.Where(p => p is not null).ToList();
            Assert.True(onBase.Count == onBase.Distinct().Count(), "同じ走者が複数の塁に重複している");
            Assert.Equal(preRunners + 1, onBase.Count + runs + extraOuts); // 元の走者+打者 = 塁上+得点+アウト
        }
    }

    // --- #88: 二塁打で一塁走者が一塁に残ってしまうバグの回帰 ---
    // 打者は二塁打で必ず二塁を占有するため、一塁走者は一塁にも二塁にも戻れない。三塁が先行走者(自重)
    // で塞がっている場合は、その先行走者を本塁へ押し出して一塁走者が三塁に入る（フォースの延長）。

    [Fact]
    public void Double_FirstAndSecondRunner_BothHold_SecondRunnerPushedHome_FirstTakesThird()
    {
        // 近距離・速い処理・強肩・超慎重＝二塁走者・一塁走者ともに本塁は自重したい状況。
        var home = Context(distanceM: 10, fieldedAt: 0.3, arm: 80, aggression: 0.0);
        var rng = new Xoshiro256Random(5);
        var r1 = new Player { Name = "R1", Baserunning = 50 };
        var r2 = new Player { Name = "R2", Baserunning = 50 };
        var batter = new Player { Name = "Batter" };
        var bases = new BaseState { First = r1, Second = r2 };

        var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
            bases, PlateAppearanceResult.Double, batter, 0, C, rng, collectMoves: true, home);

        Assert.Equal(1, runs);        // 二塁走者(先行)は三塁を明け渡すため押し出され本塁へ
        Assert.Equal(0, extraOuts);
        Assert.Null(bases.First);     // 一塁に残る結末は無い（#88の症状そのもの）
        Assert.Same(batter, bases.Second);
        Assert.Same(r1, bases.Third); // 一塁走者は三塁まで進む
        Assert.Single(moves, m => ReferenceEquals(m.Runner, r2)); // r2のmoveは1本(2→4)。2→3→4の2段階にしない
        Assert.Contains(moves, m => m.Runner == r2 && m.FromBase == 2 && m.ToBase == 4 && !m.Out);
        Assert.Contains(moves, m => m.Runner == r1 && m.FromBase == 1 && m.ToBase == 3 && !m.Out);
        Assert.Contains(moves, m => m.Runner == batter && m.FromBase == 0 && m.ToBase == 2 && !m.Out);
    }

    [Fact]
    public void Double_FirstAndThirdRunner_BothHold_ThirdRunnerPushedHome_FirstTakesThird()
    {
        // 二塁走者がいなくても、三塁走者(自重)が塞いでいれば同じ押し出しが起きる。
        var home = Context(distanceM: 10, fieldedAt: 0.3, arm: 80, aggression: 0.0);
        var rng = new Xoshiro256Random(5);
        var r1 = new Player { Name = "R1", Baserunning = 50 };
        var r3 = new Player { Name = "R3", Baserunning = 50 };
        var batter = new Player { Name = "Batter" };
        var bases = new BaseState { First = r1, Third = r3 };

        var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
            bases, PlateAppearanceResult.Double, batter, 0, C, rng, collectMoves: true, home);

        Assert.Equal(1, runs);
        Assert.Equal(0, extraOuts);
        Assert.Null(bases.First);
        Assert.Same(batter, bases.Second);
        Assert.Same(r1, bases.Third);
        Assert.Contains(moves, m => m.Runner == r3 && m.FromBase == 3 && m.ToBase == 4 && !m.Out);
        Assert.Contains(moves, m => m.Runner == r1 && m.FromBase == 1 && m.ToBase == 3 && !m.Out);
    }

    // --- #88 完了条件: RunnerMove の最終legの行き先と最終 BaseState が常に一致する ---

    [Fact]
    public void RunnerMoves_LastLegPerRunner_MatchesFinalBaseStateOrScoring()
    {
        var rng = new Xoshiro256Random(880088);
        var results = new[]
        {
            PlateAppearanceResult.Single, PlateAppearanceResult.Double, PlateAppearanceResult.ReachedOnError,
        };

        for (var trial = 0; trial < 5000; trial++)
        {
            var r1 = rng.NextDouble() < 0.5 ? new Player { Name = "R1", Baserunning = rng.NextInt(20, 90) } : null;
            var r2 = rng.NextDouble() < 0.5 ? new Player { Name = "R2", Baserunning = rng.NextInt(20, 90) } : null;
            var r3 = rng.NextDouble() < 0.5 ? new Player { Name = "R3", Baserunning = rng.NextInt(20, 90) } : null;
            var batter = new Player { Name = "Batter" };
            var bases = new BaseState { First = r1, Second = r2, Third = r3 };

            HomePlayContext? home = rng.NextDouble() < 0.5
                ? Context(
                    distanceM: rng.NextInt(10, 100), fieldedAt: 0.3 + rng.NextDouble() * 3.0,
                    arm: rng.NextInt(30, 95), aggression: rng.NextDouble())
                : null;
            var result = results[rng.NextInt(0, results.Length)];

            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, result, batter, currentOuts: 0, C, rng, collectMoves: true, home);

            var runnersWithOrigin = new (Player? Runner, int OriginBase)[]
                { (r1, 1), (r2, 2), (r3, 3), (batter, 0) };

            foreach (var (runner, originBase) in runnersWithOrigin)
            {
                if (runner is null) continue;
                var lastLeg = moves.LastOrDefault(m => ReferenceEquals(m.Runner, runner));
                int? finalBase = ReferenceEquals(bases.First, runner) ? 1
                    : ReferenceEquals(bases.Second, runner) ? 2
                    : ReferenceEquals(bases.Third, runner) ? 3
                    : null;

                if (lastLeg is null)
                {
                    Assert.True(originBase == finalBase,
                        $"move記録が無いのに元の塁からいなくなった: {runner.Name} origin={originBase} final={finalBase}");
                    continue;
                }
                if (lastLeg.Out || lastLeg.ToBase == 4)
                {
                    Assert.True(finalBase is null,
                        $"得点/アウトのはずが塁上に残っている: {runner.Name} final={finalBase}");
                }
                else
                {
                    Assert.True(lastLeg.ToBase == finalBase,
                        $"最終move(ToBase={lastLeg.ToBase})と塁状態(final={finalBase})が不一致: {runner.Name}");
                }
            }
        }
    }
}
