using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>チームの結束（設計書23 §3・issue #934）。U0 の式・ΔU の減衰・合宿・効き先（U=50 で恒等）。</summary>
public sealed class CohesionTests
{
    private static readonly CohesionCoefficients C = new();

    private static Player M(int leadership = 50, Personality type = Personality.Normal, int mental = 50)
        => new Player { Name = "m", Leadership = leadership, Mental = mental - AbilityScale.Delta }.WithAxes(type);   // mental は今の物差し（issue #1080）

    // ===== U0 =====

    [Fact]
    public void BaseValue_NeutralRosterIsFifty()
    {
        var members = Enumerable.Range(0, 20).Select(_ => M()).ToList();
        Assert.Equal(50.0, Cohesion.BaseValue(members, captain: null, C), 12);
        Assert.Equal(50.0, Cohesion.BaseValue(new List<Player>(), null, C), 12);
    }

    [Fact]
    public void BaseValue_FollowsDesignTerms()
    {
        // 土台: 献身・控えめな20人（引っ張る0・目立ちたがり0・一匹狼0）＝各割合の基準からの差がそのまま出る。
        List<Player> Base() => Enumerable.Range(0, 20).Select(_ => M(30, Personality.Hardworker)).ToList();
        var u = 50.0 - C.LeaderShareWeight * C.LeaderShareNeutral + C.SelfishShareWeight * C.SelfishShareNeutral
                + C.LoneWolfShareWeight * C.LoneWolfShareNeutral;
        Assert.Equal(u, Cohesion.BaseValue(Base(), null, C), 9);

        // 引っ張る選手（統率65以上）1人＝割合 1/20 ぶん上乗せ（人数の上限は無い）
        var leaders = Base();
        leaders[0] = M(70, Personality.Hardworker);
        leaders[1] = M(70, Personality.Hardworker);
        Assert.Equal(u + 2 * C.LeaderShareWeight / 20, Cohesion.BaseValue(leaders, null, C), 9);

        // 目立ちたがり（④<50）1人＝割合 1/20 ぶん減点
        var selfish = Base();
        selfish[0] = M(30, Personality.Genius);
        Assert.Equal(u - C.SelfishShareWeight / 20, Cohesion.BaseValue(selfish, null, C), 9);

        // 一匹狼は目立ちたがりでもある＝両方の減点
        var wolves = Base();
        wolves[0] = M(30, Personality.LoneWolf);
        Assert.Equal(u - (C.SelfishShareWeight + C.LoneWolfShareWeight) / 20, Cohesion.BaseValue(wolves, null, C), 9);

        // 主将の統率力（統率80×精神力50/100＝40）の基準からの差 × b1
        var withCaptain = Base();
        var captain = M(80, Personality.HonorStudent);
        withCaptain[0] = captain;
        Assert.Equal(u + C.LeaderShareWeight / 20 + C.CaptainPowerWeight * (40 - C.CaptainPowerNeutral),
            Cohesion.BaseValue(withCaptain, captain, C), 9);

        // 性格を持たない手組みの選手は顔ぶれに数えない（主将でも）＝全員手組みなら主将がいても50（Q57）
        var handMade = Enumerable.Range(0, 20).Select(_ => M(80)).ToList();
        Assert.Equal(50.0, Cohesion.BaseValue(handMade, handMade[0], C), 12);
    }

    // ===== 効き先（U=50 で恒等） =====

    [Fact]
    public void Effects_AreIdentityAtFifty()
    {
        Assert.Equal(0, Cohesion.RattledThresholdStep(50, C));
        Assert.Equal(1.0, Cohesion.MessengerMultiplier(50, C), 12);
        Assert.Equal(1.0, Cohesion.ErrorStreakMultiplier(50, C), 12);
        Assert.Equal(1.0, Cohesion.TrainingMultiplier(50, C), 12);
        Assert.Equal(1.0, Cohesion.EventWeightMultiplier(50, C), 12);
        Assert.Equal(1.0, Cohesion.FlyMixupMultiplier(50, C), 12);
    }

    // ===== 効き先⑥: フライのお見合い（オーナー決定 2026-12-30） =====

    [Fact]
    public void FlyMixupMultiplier_ThirtyPercentMoreAtU30_AndLessAtU70()
    {
        Assert.Equal(1.3, Cohesion.FlyMixupMultiplier(30, C), 9);
        Assert.Equal(0.7, Cohesion.FlyMixupMultiplier(70, C), 9);
        Assert.True(Cohesion.FlyMixupMultiplier(0, C) < 2.0 && Cohesion.FlyMixupMultiplier(100, C) > 0.0);
        var c = new FieldingCoefficients();
        Assert.Same(c, Cohesion.ApplyFlyMixup(c, 1.0));   // ふつうの部は今と1ビットも変わらない
    }

    /// <summary>試合に配線されているか: 同じ力の2校で、守る側の結束だけを変えるとお見合いの数が変わる。</summary>
    [Fact]
    public void FlyMixup_HappensMoreForATeamWithLowCohesion()
    {
        // 動揺・失策の倍率を止めて、お見合いだけを動かす
        var ctx = new GameContext { Cohesion = new CohesionCoefficients { LowThreshold = -1, HighThreshold = 101, ErrorStreakCap = 1.0 } };
        ctx = ctx with { Fielding = ctx.Fielding with { FlyMixupBaseProb = 0.4, FlyMixupMaxProb = 0.5 } };
        int Count(double delta)
        {
            var n = 0;
            for (ulong seed = 1; seed <= 150; seed++)
                n += GameEngine.Play(TeamOf("A"), TeamOf("H", delta), ctx, new Xoshiro256Random(seed)).Log.Count(e => e.IsTop && e.MixupBy is not null);
            return n;
        }
        int apart = Count(-100), close = Count(100);
        Assert.True(apart > close * 2, $"結束の差が出ていない（バラバラ {apart}・まとまり {close}）");
    }

    [Fact]
    public void Effects_FollowCohesion()
    {
        Assert.Equal(1, Cohesion.RattledThresholdStep(70, C));
        Assert.Equal(0, Cohesion.RattledThresholdStep(69.9, C));
        Assert.Equal(0, Cohesion.RattledThresholdStep(30, C));
        Assert.Equal(-1, Cohesion.RattledThresholdStep(29.9, C));
        Assert.Equal(1.06, Cohesion.MessengerMultiplier(80, C), 12);
        Assert.Equal(0.94, Cohesion.MessengerMultiplier(20, C), 12);
    }

    // ===== issue #1601 ②: エラー後の失策倍率（その回の終わりまで） =====

    [Fact]
    public void ErrorStreakMultiplier_WorsensBelowFiftyAndCapsAtU15()
    {
        // U=15 で丁度オーナー決定の上限 ×1.5 に達する。
        Assert.Equal(C.ErrorStreakCap, Cohesion.ErrorStreakMultiplier(15, C), 9);
        // それより低くても頭打ち（珍プレー化しない＝一度エラーしたら崩壊する、にしない）。
        Assert.Equal(C.ErrorStreakCap, Cohesion.ErrorStreakMultiplier(0, C), 9);
        // U=15 と 50 の中間（U=32.5）は半分だけ悪化。
        Assert.Equal(1.0 + (C.ErrorStreakCap - 1.0) / 2.0, Cohesion.ErrorStreakMultiplier(32.5, C), 9);
        // 良いチーム（U高）は立て直す＝倍率1未満。対称に底打ちする。
        Assert.True(Cohesion.ErrorStreakMultiplier(85, C) < 1.0);
        Assert.Equal(2.0 - C.ErrorStreakCap, Cohesion.ErrorStreakMultiplier(85, C), 9);
        Assert.Equal(2.0 - C.ErrorStreakCap, Cohesion.ErrorStreakMultiplier(100, C), 9);
    }

    [Fact]
    public void ApplyErrorStreak_ScalesAllFiveErrorProbs_AndIsIdentityAtOne()
    {
        var baseC = new FieldingCoefficients();
        Assert.Same(baseC, Cohesion.ApplyErrorStreak(baseC, 1.0));   // 恒等は同一参照（大多数の打席が従来と1ビット一致）

        var scaled = Cohesion.ApplyErrorStreak(baseC, 1.5);
        Assert.Equal(baseC.ErrorBaseProb * 1.5, scaled.ErrorBaseProb, 12);
        Assert.Equal(baseC.FlyErrorBaseProb * 1.5, scaled.FlyErrorBaseProb, 12);
        Assert.Equal(baseC.ThrowErrorBaseProb * 1.5, scaled.ThrowErrorBaseProb, 12);
        Assert.Equal(baseC.ReceiveErrorBaseProb * 1.5, scaled.ReceiveErrorBaseProb, 12);
        Assert.Equal(baseC.OutfieldFumbleBaseProb * 1.5, scaled.OutfieldFumbleBaseProb, 12);
    }

    // ===== issue #1601 ④: 練習の伸び（自校だけ・上限なし） =====

    [Fact]
    public void TrainingMultiplier_U85IsPlusFivePercent_AndIsSymmetric()
    {
        Assert.Equal(1.05, Cohesion.TrainingMultiplier(85, C), 9);
        // オーナー決定「U=85で+5%」と対称（U=15で−5%）。
        Assert.Equal(0.95, Cohesion.TrainingMultiplier(15, C), 9);
        Assert.True(Cohesion.TrainingMultiplier(100, C) > Cohesion.TrainingMultiplier(85, C));
    }

    // ===== issue #1601 ⑤: 悪いイベントの抽選重み（自校だけ・頭打ち） =====

    [Fact]
    public void EventWeightMultiplier_IdentityAtAndAboveFifty_DoubledAtU15AndBelow()
    {
        Assert.Equal(1.0, Cohesion.EventWeightMultiplier(50, C), 9);
        Assert.Equal(1.0, Cohesion.EventWeightMultiplier(70, C), 9);   // 良いチームがさらに得をする設計ではない
        Assert.Equal(C.EventWeightCap, Cohesion.EventWeightMultiplier(15, C), 9);
        Assert.Equal(C.EventWeightCap, Cohesion.EventWeightMultiplier(0, C), 9);   // 頭打ち（悪循環の歯止め）
        Assert.Equal(1.0 + (C.EventWeightCap - 1.0) / 2.0, Cohesion.EventWeightMultiplier(32.5, C), 9);
    }

    // ===== ΔU =====

    [Fact]
    public void Camp_RaisesCohesion_ThenDecaysBackOverWeeks()
    {
        var cal = new SeasonCalendar();
        var delta = 0.0;
        delta = Cohesion.AdvanceWeek(delta, cal.SummerCampWeek, cal, C);
        Assert.Equal(C.SummerCampDelta, delta, 12);
        var prev = delta;
        for (var w = cal.SummerCampWeek + 1; w < cal.SummerCampWeek + 20; w++)
        {
            delta = Cohesion.AdvanceWeek(delta, w, cal, C);
            Assert.True(delta < prev && delta > 0);
            prev = delta;
        }
        // 20週で 0.965^19 ≈ 51% まで戻る（issue #2038: 戻りを遅くして積み重ねが残る。ゼロには戻りきらない）
        Assert.InRange(delta / C.SummerCampDelta, 0.45, 0.58);

        // 冬合宿（強化）は夏より大きい
        Assert.Equal(C.WinterCampDelta, Cohesion.AdvanceWeek(0.0, cal.WinterCampWeek, cal, C), 12);
        Assert.True(C.WinterCampDelta > C.SummerCampDelta);
    }

    /// <summary>
    /// 対応ごとの振れ幅（issue #1599）そのものを足し引きする。式の組み立ては
    /// <see cref="KokoSim.Engine.Season.Events.EventChoiceResolver.CohesionDelta"/> 側（EventChoiceTests）で検証する。
    /// </summary>
    [Fact]
    public void Events_MoveDelta()
    {
        Assert.Equal(1.5, Cohesion.AfterEvent(0, 1.5), 12);
        Assert.Equal(-2.5, Cohesion.AfterEvent(0, -2.5), 12);
        Assert.Equal(100.0, Cohesion.Value(95, 30), 12);
        Assert.Equal(0.0, Cohesion.Value(5, -30), 12);
    }

    // ===== issue #2038: 1回では段が変わらず、積み重ねでじわじわ動く =====

    /// <summary>
    /// 言葉の段は 85／60／40／30（ChemistryDisplay・Assets 側）。ふつうの部（U0≈50）は「まあまあ」（40〜60）の真ん中＝
    /// どちら側の境目まで10。どの対応・どの主将でも1回の動きは10に届かず、同じ方向に5回続けば届く。
    /// </summary>
    [Fact]
    public void EventDelta_OneEventNeverCrossesBand_FiveInARowDoes()
    {
        const double halfBand = 10.0;
        var captainPowers = new double?[] { null, C.CaptainPowerNeutral - C.ChoiceCaptainPowerScale, C.CaptainPowerNeutral,
            C.CaptainPowerNeutral + C.ChoiceCaptainPowerScale };
        double maxUp = 0, maxDown = 0;
        foreach (var stance in new[] { EventStance.Scold, EventStance.Listen, EventStance.Captain })
        foreach (var cap in captainPowers)
        {
            maxUp = System.Math.Max(maxUp, EventChoiceResolver.CohesionDelta(stance, true, cap, C));
            maxDown = System.Math.Min(maxDown, EventChoiceResolver.CohesionDelta(stance, false, cap, C));
        }
        Assert.True(maxUp > 0 && maxUp * 3 < halfBand, $"上振れ最大 {maxUp}");
        Assert.True(maxUp * 5 >= halfBand, $"上振れ最大 {maxUp} を5回続けても1段動かない");
        Assert.True(maxDown < 0 && -maxDown * 3 < halfBand, $"下振れ最大 {maxDown}");
        Assert.True(-maxDown * 5 >= halfBand, $"下振れ最大 {maxDown} を5回続けても1段動かない");

        // 合宿1回（冬合宿が最大）・合宿中の会話も、1回では段を動かさない。
        Assert.True(C.WinterCampDelta + 2.0 < halfBand);
    }

    /// <summary>1回の合宿の翌週までの戻りは緩く（週3.5%）、続けて手を打てば効果が積み上がる。</summary>
    [Fact]
    public void Decay_IsSlow_SoRepeatedEventsAccumulate()
    {
        var delta = 0.0;
        for (var week = 0; week < 5; week++)
            delta = Cohesion.DecayWeek(Cohesion.AfterEvent(delta, 1.5), C);
        // 毎週 +1.5 を5週続けると、週ごとの戻りがあっても 6 以上は残る
        Assert.True(delta > 6.0, $"積み上がらない: {delta}");
    }

    // ===== 試合への配線 =====

    private static Team TeamOf(string name, double delta = 0.0, Player? captain = null)
    {
        var slots = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        };
        var order = slots.Select((pos, i) => new Player { Name = name + i, Position = pos }).ToList();
        order.Add(new Player
        {
            Name = name + "P", Position = FieldPosition.Pitcher,
            Pitching = new PitcherAttributes { MaxVelocityKmh = 135, Control = 50, StaminaPitches = 140, PitchRank = 50 },
        });
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, CohesionDelta = delta, Captain = captain };
    }

    [Fact]
    public void TeamState_CombinesBaseAndDelta()
    {
        Assert.Equal(50.0, new TeamState(TeamOf("A")).CohesionValue(C), 12);
        Assert.Equal(60.0, new TeamState(TeamOf("A", delta: 10)).CohesionValue(C), 12);
    }

    [Fact]
    public void NeutralTeam_PlaysTheSameGame()
    {
        // 全員中立・ΔU=0 のチームは U=50＝恒等。ΔU を入れた試合とは結果が変わりうるが、決定論は保つ。
        // ΔU=0 と 40 は別の試合になるシードが1つ以上あること（issue #2684: 同じ引数どうしの比較だけでは配線が切れても緑だった）。
        string Play(double delta, ulong seed)
        {
            var r = GameEngine.Play(TeamOf("A", delta), TeamOf("H"), new GameContext(), new Xoshiro256Random(seed));
            return GameResultDigest.Sha256Of(r);
        }
        Assert.Equal(Play(0, 5), Play(0, 5));
        Assert.Equal(Play(40, 5), Play(40, 5));
        Assert.Contains(Enumerable.Range(0, 40), i => Play(0, 100UL + (ulong)i) != Play(40, 100UL + (ulong)i));
    }

    [Fact]
    public void LowCohesionDefense_ChangesGames_AndNeutralIsUnchanged()
    {
        // issue #2514: 回の中で失策が出たあと、U が低い守備では失策の基準確率が上がる（U=50 は恒等）。
        // 失策の種類（送りバント・バックホームの悪送球）を問わず立つ。ここでは U=50 が不変・低Uで試合が動くことを固定する。
        int[] Run(double delta) => Enumerable.Range(0, 60)
            .Select(i => GameEngine.Play(TeamOf("A"), TeamOf("H", delta), new GameContext(), new Xoshiro256Random(100UL + (ulong)i)))
            .Select(r => r.HomeErrors * 10000 + r.TotalPitches).ToArray();
        Assert.NotEqual(Run(0), Run(-100));
    }

    // issue #2949: エラー後の倍率（ErrorStreakCap）の配線を試合で見張る。動揺の段（LowThreshold/HighThreshold）を
    // 止めて、動く係数を ErrorStreakCap だけにする（そうしないと ΔU の差が動揺の閾値経由でも試合を変えてしまう）。
    private static GameContext StreakCtx(double cap) => new()
    {
        Cohesion = new CohesionCoefficients { LowThreshold = -1, HighThreshold = 101, ErrorStreakCap = cap },
    };

    private static GameResult PlayStreak(double homeDelta, double cap, ulong seed)
        => GameEngine.Play(TeamOf("A"), TeamOf("H", homeDelta), StreakCtx(cap), new Xoshiro256Random(seed));

    private static (int Errors, int Runs, int Pitches) Key(GameResult r) => (r.HomeErrors, r.AwayRuns, r.TotalPitches);

    [Fact]
    public void ErrorStreakCap_LowCohesion_ChangesOnlyGamesWithErrors()
    {
        var withError = 0;
        var changed = 0;
        for (ulong seed = 1; seed <= 150; seed++)
        {
            var off = PlayStreak(-100, 1.0, seed);
            var on = PlayStreak(-100, 1.5, seed);
            if (off.HomeErrors == 0 && on.HomeErrors == 0)
            {
                // 失策が1つも無い試合は倍率が一度も使われない＝完全一致
                Assert.Equal(Key(off), Key(on));
                Assert.Equal(off.HomeRuns, on.HomeRuns);
            }
            else withError++;
            if (!Key(off).Equals(Key(on)) || off.HomeRuns != on.HomeRuns) changed++;
        }
        Assert.True(withError > 0, "失策のある試合が1つも出なかった");
        Assert.True(changed > 0, "ErrorStreakCap を変えても低結束の試合が1つも変わらない＝倍率が配線されていない");
    }

    [Fact]
    public void ErrorStreakCap_AfterWildBuntForce_TakesEffectFromTheNextPlateAppearanceInTheSameInning()
    {
        // 送りバントの封殺の悪送球は 877 行の「打席頭で失策数が増えていたら立てる」でしか合図が立たない失策（issue #2514）。
        // 1回表・無死満塁で最初の打席にそれを起こし、同じ回の以降の打席で倍率が効く（＝試合が変わる）ことを見る。
        // 比べるのは悪送球の次の1打席（結果・得点・アウト・塁）だけ。2打席目以降は自然な失策で合図が立って
        // 877 行が無くても差が出るので、直後の1打席に絞る（それまでの失策は封殺の悪送球だけ＝合図が立つのは 877 行だけ）。
        string? Run(double cap, ulong seed)
        {
            var prog = new MatchProgression(TeamOf("A"), TeamOf("H", -100), StreakCtx(cap), seed,
                new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnFirst = true, OnSecond = true, OnThird = true });
            prog.ForceNext(ForcedOutcome.WildBuntForce);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) return null;
            prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Bunt);
            if (prog.AdvancePitch() != AdvancePitchResult.PlateAppearance || prog.Current is not { Result: PlateAppearanceResult.ReachedOnError })
                return null;
            for (var i = 0; i < 400 && !prog.IsFinished; i++)
            {
                if (prog.AdvancePitch() != AdvancePitchResult.PlateAppearance) continue;
                return prog.Current is { } pa && pa.Inning == 1 && pa.IsTop
                    ? $"{pa.Result}/{pa.RunsScored}/{pa.OutsBefore}/{pa.BaseFirstAfter}{pa.BaseSecondAfter}{pa.BaseThirdAfter}"
                    : null;
            }
            return null;
        }

        var seen = 0;
        var changed = 0;
        for (ulong seed = 1; seed <= 3000; seed++)
        {
            var off = Run(1.0, seed);
            if (off is null) continue;
            seen++;
            if (off != Run(1.5, seed)) changed++;
        }
        Assert.True(seen > 0, "封殺の悪送球の打席が1度も出なかった");
        Assert.True(changed > 0, "封殺の悪送球のあとで ErrorStreakCap を変えても直後の打席が変わらない＝877行の合図が効いていない");
    }

    [Fact]
    public void ErrorStreakCap_NeutralCohesion_DoesNotChangeGames()
    {
        // U=50 の倍率は恒等（1.0）＝Cap を変えても試合は1ビットも変わらない。
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var a = PlayStreak(0, 1.0, seed);
            var b = PlayStreak(0, 1.5, seed);
            Assert.Equal(Key(a), Key(b));
            Assert.Equal(a.HomeRuns, b.HomeRuns);
        }
    }

    // ===== 保存 =====

    [Fact]
    public void Delta_RoundTripsThroughSave_AndOldSaveIsZero()
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(new SaveState { CohesionDelta = 7.25 }), out var s, out var err), err);
        Assert.Equal(7.25, s.CohesionDelta, 12);

        var json = SaveCodec.Serialize(new SaveState()).Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":28")
            .Replace(",\"cohesionDelta\":0", "");
        Assert.True(SaveCodec.TryDeserialize(json, out var old, out var err2), err2);
        Assert.Equal(0.0, old.CohesionDelta);
    }
}
