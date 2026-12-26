using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 継投の三層采配化（issue #209 Phase A, 設計書11 §4）。継投を <see cref="ITacticsBrain.CallPitchingChange"/> に載せ、
/// Standard＝従来の疲労球数トリガーそのまま（恒等・RNG不使用）、AI＝高度トリガー（崩れ・僅差終盤・動揺）＋三層を
/// 被せる。三層AIの効果は本テスト（AI vs AI 相当の直接検証＋GameEngine 結線）で確認する。
/// 既定係数は #1046 で実戦投入済み＝崩れ（全ティア）・僅差終盤と動揺（E 以上）の継投は既定で有効
/// （<see cref="Ai_DefaultCoefficients_EnableAdvancedTriggers_ByTier"/>）。
/// games_10k／games_10k_tactics の帯が動かないのは、既定が無効だからでなく、帯を回す
/// <see cref="StandardTacticsBrain"/> が高度な継投の条件を持たないから
/// （<see cref="Standard_HasNoAdvancedTriggers_SoTacticsBandsUnaffected"/>）。
/// 相手校の采配を使う経路（AI 同士の決定論ベースライン・BrainFor を使う帯）は、この既定で動く。
/// </summary>
public sealed class PitchingChangeTacticsTests
{
    private static PitchingChangeSituation Sit(
        bool fatigueTriggered = false, bool atWeekly = false, bool reliefAvailable = true,
        int runsThisInning = 0, bool rattled = false, int inning = 5, int scoreDiff = 0,
        double fatiguePitches = 0, double staminaTarget = 90, double relieveMargin = 25,
        System.Collections.Generic.IReadOnlyList<Player>? candidates = null, bool pitcherIsStarter = true)
        => new(inning, 9, 0, scoreDiff, runsThisInning, rattled, fatigueTriggered, atWeekly,
               fatiguePitches, staminaTarget, relieveMargin, reliefAvailable,
               candidates ?? System.Array.Empty<Player>(), PitcherIsStarter: pitcherIsStarter);

    // ---- Phase B 人選テスト用の候補ビルダ ----
    private static PitcherAttributes Attr(int velLevel, int control, int staminaLevel, int pitchRank)
        => new()
        {
            MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel(velLevel),
            Control = control,
            StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel(staminaLevel),
            PitchRank = pitchRank,
        };

    private static Player Reliever(string name, PitcherAttributes attr)
        => new() { Name = name, Position = FieldPosition.Pitcher, Pitching = attr };

    /// <summary>投手として置かれていない控え（投手能力は全選手が持つ＝#381）。</summary>
    private static Player FielderWithLatent(string name, PitcherAttributes latent)
        => new() { Name = name, Position = FieldPosition.FirstBase, Pitching = latent };

    /// <summary>異なるシードの独立rngで n 回問い合わせ、継投が返った回数を数える（①能力値ミスの分布を見る）。</summary>
    private static int CountFires(ITacticsBrain brain, PitchingChangeSituation s, int n = 300)
    {
        var count = 0;
        for (ulong seed = 1; seed <= (ulong)n; seed++)
        {
            if (brain.CallPitchingChange(s, new Xoshiro256Random(seed)) is not null) count++;
        }
        return count;
    }

    // ===== Standard: 従来トリガーの恒等再現（RNG不使用） =====

    [Fact]
    public void Standard_ReproducesFatigueAndWeeklyTriggers_WithoutRng()
    {
        var brain = new StandardTacticsBrain();
        var rng = new Xoshiro256Random(7);
        var before = rng.CaptureState();

        Assert.Null(brain.CallPitchingChange(Sit(), rng));
        Assert.Equal(PitchingChangeReason.Fatigue,
            brain.CallPitchingChange(Sit(fatigueTriggered: true), rng)!.Value.Reason);
        Assert.Equal(PitchingChangeReason.WeeklyLimit,
            brain.CallPitchingChange(Sit(atWeekly: true), rng)!.Value.Reason);

        // Standard は継投判断で一切 RNG を引かない（＝従来の engine 直判定と1ビットも変わらない）。
        Assert.Equal(before, rng.CaptureState());
    }

    // ===== AI: 既定係数で高度トリガーが有効（issue #1046 で実戦投入） =====

    [Fact]
    public void Ai_DefaultCoefficients_EnableAdvancedTriggers_ByTier()
    {
        // #1046: 既定を崩れ=0(G-F)・僅差終盤=2(E)・動揺=2(E) へ下げて実戦投入した。
        // 崩れは最下位ティアでも発火する（基本の火消し。既定 BlowupRunsInInning=5）。
        var g = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard));
        Assert.True(CountFires(g, Sit(runsThisInning: 5)) > 240, "既定で崩れ火消しが発火するはず（崩れ=0）");

        // 動揺・僅差終盤は E(2) 以上の引き出し。F(1) は持たない＝発火しない。
        var e = new AiTacticsBrain(new AiProfile(100, 2, SchoolStyle.Standard));
        var f = new AiTacticsBrain(new AiProfile(100, 1, SchoolStyle.Standard));
        Assert.True(CountFires(e, Sit(rattled: true, runsThisInning: 0)) > 240, "E は動揺で継投するはず");
        Assert.Equal(0, CountFires(f, Sit(rattled: true, runsThisInning: 0)));  // F は動揺の引き出しを持たない

        // 基本トリガー（疲労）は従来どおり全ティアで尊重（RNG不使用）。
        Assert.NotNull(f.CallPitchingChange(Sit(fatigueTriggered: true), new Xoshiro256Random(3)));
    }

    [Fact]
    public void Standard_HasNoAdvancedTriggers_SoTacticsBandsUnaffected()
    {
        // 帯の担保は「AI既定が99」ではなく「StandardTacticsBrain は高度トリガーを持たない」になった（#1046）。
        // games_10k/games_10k_tactics は StandardTacticsBrain 駆動＝崩れ・動揺・僅差終盤では一切継投せず RNG も引かない。
        var std = new StandardTacticsBrain();
        var rng = new Xoshiro256Random(5);
        var before = rng.CaptureState();
        Assert.Null(std.CallPitchingChange(
            Sit(runsThisInning: 12, rattled: true, inning: 9, scoreDiff: 1, fatiguePitches: 200), rng));
        Assert.Equal(before, rng.CaptureState());
    }

    // ===== AI: 崩れ（連打・大量失点の火消し） =====

    [Fact]
    public void Ai_Blowup_FiresWhenEnabledAndTierAllows()
    {
        var enabled = new EnemyAiCoefficients { BlowupReliefMinTier = 0, BlowupRunsInInning = 4 };
        var s = Sit(runsThisInning: 5);

        // ティア0・采配能力100（optimalProb≈0.95）→ ほぼ毎回発火。
        var ok = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: enabled);
        Assert.True(CountFires(ok, s) > 240, "有効時は崩れで高頻度に継投するはず");
        Assert.Equal(PitchingChangeReason.Blowup,
            ok.CallPitchingChange(s, new Xoshiro256Random(1))!.Value.Reason);

        // ②引き出しに無い（MinTier=3, tier0）→ 一切発火しない。
        var gated = new EnemyAiCoefficients { BlowupReliefMinTier = 3, BlowupRunsInInning = 4 };
        Assert.Equal(0, CountFires(new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: gated), s));

        // 既定係数でも崩れは発火する（#1046 で実戦投入。既定 BlowupRunsInInning=5 なので runs=5 で発火）。
        Assert.True(CountFires(new AiTacticsBrain(new AiProfile(100, 7, SchoolStyle.Standard)), s) > 240);

        // 失点が閾値未満 → 発火しない。
        Assert.Equal(0, CountFires(ok, Sit(runsThisInning: 3)));

        // 交代先がいなければ発火しない。
        Assert.Equal(0, CountFires(ok, Sit(runsThisInning: 5, reliefAvailable: false)));
    }

    // ===== AI: 動揺・僅差終盤 =====

    [Fact]
    public void Ai_RattledAndCloseLate_FireWhenEnabled()
    {
        var coeff = new EnemyAiCoefficients
        {
            RattledReliefMinTier = 0,
            CloseLateReliefMinTier = 0,
            CloseLateFromInning = 7,
            CloseLateMaxScoreDiff = 2,
            CloseLateReliefMarginFactor = 0.6,
        };
        var ai = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: coeff);

        // 動揺投手 → 継投。
        Assert.True(CountFires(ai, Sit(rattled: true)) > 240);

        // 僅差終盤（8回・1点差・実効消費 105 ≥ 目安90 + margin25×0.6=15）→ 早め継投。
        Assert.True(CountFires(ai, Sit(inning: 8, scoreDiff: 1, fatiguePitches: 105)) > 240);
        Assert.Equal(PitchingChangeReason.CloseLate,
            ai.CallPitchingChange(Sit(inning: 8, scoreDiff: 1, fatiguePitches: 105), new Xoshiro256Random(1))!.Value.Reason);

        // 僅差でない（5点差）かつ動揺なし → 発火しない。
        Assert.Equal(0, CountFires(ai, Sit(inning: 8, scoreDiff: 5, fatiguePitches: 105)));

        // 終盤でない（6回）→ 早め継投は発火しない。
        Assert.Equal(0, CountFires(ai, Sit(inning: 6, scoreDiff: 1, fatiguePitches: 105)));
    }

    // ===== 序盤の動揺では先発を替えない（issue #2306・案A） =====

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Ai_EarlyInnings_RattledStarterStaysIn(int inning)
    {
        var coeff = new EnemyAiCoefficients { RattledReliefMinTier = 0 };
        var ai = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: coeff);
        Assert.Equal(0, CountFires(ai, Sit(rattled: true, inning: inning)));
    }

    [Fact]
    public void Ai_FromTheFourthInning_RattledStarterCanBeReplaced()
    {
        var coeff = new EnemyAiCoefficients { RattledReliefMinTier = 0 };
        var ai = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: coeff);
        Assert.Equal(4, coeff.RattledReliefFromInning);
        Assert.True(CountFires(ai, Sit(rattled: true, inning: 4)) > 240);
        Assert.Equal(PitchingChangeReason.Rattled,
            ai.CallPitchingChange(Sit(rattled: true, inning: 4), new Xoshiro256Random(1))!.Value.Reason);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Ai_EarlyInnings_RattledRelieverCanStillBeReplaced(int inning)
    {
        // 歯止めは先発だけ（issue #2370）＝救援投手は3回まででも動揺で替えられる。
        var coeff = new EnemyAiCoefficients { RattledReliefMinTier = 0 };
        var ai = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: coeff);
        var s = Sit(rattled: true, inning: inning, pitcherIsStarter: false);
        Assert.True(CountFires(ai, s) > 240);
        Assert.Equal(PitchingChangeReason.Rattled, ai.CallPitchingChange(s, new Xoshiro256Random(1))!.Value.Reason);
    }

    [Fact]
    public void Ai_EarlyInnings_StillPullsTheStarterForBlowupWeeklyLimitAndFatigue()
    {
        // 崩れ・週の球数の上限・疲れは歯止めの対象外＝1回でも替える（issue #2306 の範囲外）。
        var coeff = new EnemyAiCoefficients { RattledReliefMinTier = 0, BlowupReliefMinTier = 0 };
        var ai = new AiTacticsBrain(new AiProfile(100, 0, SchoolStyle.Standard), aiCoeff: coeff);
        Assert.Equal(PitchingChangeReason.Blowup,
            ai.CallPitchingChange(Sit(inning: 1, runsThisInning: 5, rattled: true), new Xoshiro256Random(1))!.Value.Reason);
        Assert.Equal(PitchingChangeReason.WeeklyLimit,
            ai.CallPitchingChange(Sit(inning: 1, atWeekly: true), new Xoshiro256Random(1))!.Value.Reason);
        Assert.Equal(PitchingChangeReason.Fatigue,
            ai.CallPitchingChange(Sit(inning: 1, fatigueTriggered: true), new Xoshiro256Random(1))!.Value.Reason);
    }

    // ===== ③ 校風による実効ティア補正（豪腕依存＝引っ張る／守り勝つ＝早め） =====

    [Fact]
    public void Ai_SchoolStyle_ShiftsAdvancedReliefTierGate()
    {
        var coeff = new EnemyAiCoefficients
        {
            CloseLateReliefMinTier = 5,
            CloseLateFromInning = 7,
            CloseLateMaxScoreDiff = 2,
            CloseLateReliefMarginFactor = 0.6,
            AceDependentReliefTierPenalty = 2,
            DefensiveMindedReliefTierBonus = 1,
        };
        var s = Sit(inning: 8, scoreDiff: 0, fatiguePitches: 105);

        var standard = new AiTacticsBrain(new AiProfile(100, 5, SchoolStyle.Standard), aiCoeff: coeff);
        var aceDependent = new AiTacticsBrain(new AiProfile(100, 5, SchoolStyle.AceDependent), aiCoeff: coeff);
        var defensive = new AiTacticsBrain(new AiProfile(100, 5, SchoolStyle.DefensiveMinded), aiCoeff: coeff);

        Assert.True(CountFires(standard, s) > 240);   // 実効ティア5 ≥5 → 発火
        Assert.Equal(0, CountFires(aceDependent, s));  // 実効ティア3 <5 → 引っ張る（発火せず）
        Assert.True(CountFires(defensive, s) > 240);   // 実効ティア6 ≥5 → 早め（発火）
    }

    // ===== GameEngine 結線: 専用Fork による決定論保存 =====

    [Fact]
    public void Game_AdvancedRelief_IsDeterministic()
    {
        var coeff = new EnemyAiCoefficients
        {
            BlowupReliefMinTier = 0, RattledReliefMinTier = 0, CloseLateReliefMinTier = 0, BlowupRunsInInning = 2,
        };
        Team Make(string n) => DeterminismCards.Team(n) with
        {
            Tactics = new AiTacticsBrain(new AiProfile(80, 6, SchoolStyle.DefensiveMinded), aiCoeff: coeff),
        };

        for (ulong seed = 1; seed <= 20; seed++)
        {
            var r1 = GameEngine.Play(Make("A"), Make("H"), new GameContext(), new Xoshiro256Random(seed));
            var r2 = GameEngine.Play(Make("A"), Make("H"), new GameContext(), new Xoshiro256Random(seed));
            Assert.Equal(GameResultDigest.Sha256Of(r1), GameResultDigest.Sha256Of(r2));
        }
    }

    // ===== GameEngine 結線: 高度継投を有効化すると継投回数が無指示ベースラインを上回る =====

    [Fact]
    public void Game_AdvancedRelief_IncreasesPitcherChangesVsBaseline()
    {
        var coeff = new EnemyAiCoefficients
        {
            BlowupReliefMinTier = 0, RattledReliefMinTier = 0, CloseLateReliefMinTier = 0,
            BlowupRunsInInning = 1, CloseLateFromInning = 6, CloseLateReliefMarginFactor = 0.4,
        };

        var baseline = 0;
        var advanced = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            // 無指示（Brain=null）＝従来の疲労球数トリガーだけ。
            var b = GameEngine.Play(
                DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), new Xoshiro256Random(seed));
            baseline += b.PitcherChanges;

            // 高度継投を有効化した AI 同士。
            Team Make(string n) => DeterminismCards.Team(n) with
            {
                Tactics = new AiTacticsBrain(new AiProfile(90, 7, SchoolStyle.DefensiveMinded), aiCoeff: coeff),
            };
            var a = GameEngine.Play(Make("A"), Make("H"), new GameContext(), new Xoshiro256Random(seed));
            advanced += a.PitcherChanges;
        }

        Assert.True(advanced > baseline, $"高度継投有効={advanced} が 無指示ベースライン={baseline} を上回るはず");
    }

    // ===== Phase B: 横断ランキング人選（issue #209 Phase B） =====

    /// <summary>基本トリガーで決定を得た時、Reliever に横断ランキングの最良投手が入る（RNG非依存で決定論）。</summary>
    private static Player? PickedReliever(ITacticsBrain brain, params Player[] candidates)
        => brain.CallPitchingChange(
            Sit(fatigueTriggered: true, candidates: candidates), new Xoshiro256Random(1))!.Value.Reliever;

    [Fact]
    public void Ai_PicksHighestScoringReservePitcher_NotFirst()
    {
        var weak = Reliever("R1", Attr(velLevel: 30, control: 30, staminaLevel: 30, pitchRank: 30));
        var strong = Reliever("R2", Attr(velLevel: 75, control: 75, staminaLevel: 70, pitchRank: 72));
        var ai = new AiTacticsBrain(new AiProfile(60, 5, SchoolStyle.Standard));

        // 登板順の先頭(weak)でなく、投手能力が最良の R2 を選ぶ。
        Assert.Equal("R2", PickedReliever(ai, weak, strong)!.Name);
    }

    [Fact]
    public void Ai_PicksFielder_WhenAbilityOutranksReservePitchers()
    {
        var weakPitcher = Reliever("R1", Attr(velLevel: 30, control: 30, staminaLevel: 30, pitchRank: 30));
        // 強肩の野手（投手枠の控えの最上位を上回る）。
        var acePosition = FielderWithLatent("SS", Attr(velLevel: 78, control: 60, staminaLevel: 45, pitchRank: 55));
        var ai = new AiTacticsBrain(new AiProfile(60, 5, SchoolStyle.Standard));

        // D2: 投手枠の控えの最上位を1点でも上回るなら守備の選手を登板させる。
        Assert.Equal("SS", PickedReliever(ai, weakPitcher, acePosition)!.Name);
    }

    [Fact]
    public void Ai_PrefersPlacedPitcher_OnScoreTie()
    {
        var attr = Attr(velLevel: 60, control: 55, staminaLevel: 50, pitchRank: 58);
        var pitcher = Reliever("R1", attr);
        var fielder = FielderWithLatent("SS", attr); // 同一スコア
        var ai = new AiTacticsBrain(new AiProfile(60, 5, SchoolStyle.Standard));

        // 同点は本職投手を優先（D2 は「上回った時だけ」＝厳密超過）。
        Assert.Equal("R1", PickedReliever(ai, pitcher, fielder)!.Name);
    }

    [Fact]
    public void Ai_FallsBackToFielder_WhenNoReservePitcher()
    {
        var fielder = FielderWithLatent("SS", Attr(velLevel: 40, control: 30, staminaLevel: 25, pitchRank: 28));
        var ai = new AiTacticsBrain(new AiProfile(60, 5, SchoolStyle.Standard));

        // 投手枠の控えゼロ＝緊急登板で守備の選手を選ぶ。
        Assert.Equal("SS", PickedReliever(ai, fielder)!.Name);
    }

    [Fact]
    public void Standard_LeavesRelieverNull_EvenWithStrongFielderCandidate()
    {
        // Standard／無指示は人選しない＝Reliever=null（engine 既定＝名簿順で最初の投手枠の控え）。帯不変の担保。
        var strongFielder = FielderWithLatent("SS", Attr(velLevel: 90, control: 80, staminaLevel: 70, pitchRank: 80));
        var std = new StandardTacticsBrain();
        var decision = std.CallPitchingChange(
            Sit(fatigueTriggered: true, candidates: new[] { strongFielder }), new Xoshiro256Random(1));

        Assert.NotNull(decision);
        Assert.Null(decision!.Value.Reliever);
    }

    // ===== 全選手が投手能力を持つ（issue #381 / #366。旧「潜在投手能力の材料化」） =====

    [Fact]
    public void Roster_ProjectsPitching_ForEveryone_FromTrueLevels()
    {
        var dp = new DevelopingPlayer();
        dp.SetLevel(AbilityKind.Velocity, 80);
        dp.SetLevel(AbilityKind.Control, 75);
        dp.SetLevel(AbilityKind.Stamina, 60);
        dp.SetLevel(AbilityKind.PitchRank, 70);

        // 投手として置くかに関わらず、隠しの真の投手レベルがそのまま投手能力になる（#381）。
        // 旧実装は野手だけ LatentPitching という別の口へ入れていたが、材料も値も同一だった。
        var fielder = RosterTeamBuilder.ToPlayer(dp, FieldPosition.Shortstop);
        Assert.Equal(PitcherAttributes.VelocityKmhFromLevel(80), fielder.Pitching.MaxVelocityKmh, 3);
        Assert.Equal(75, fielder.Pitching.Control);

        // 配置が変わっても能力は変わらない＝「投手か否か」で能力を作り分けない。
        var pitcher = RosterTeamBuilder.ToPlayer(dp, FieldPosition.Pitcher);
        Assert.Equal(fielder.Pitching.MaxVelocityKmh, pitcher.Pitching.MaxVelocityKmh, 3);
        Assert.Equal(fielder.Pitching.Control, pitcher.Pitching.Control);
    }

    [Fact]
    public void StrengthFactory_PositionPlayer_HasPitching_AndIsDeterministic()
    {
        var pc = new PersonalityCoefficients();
        var a = StrengthTeamFactory.PositionPlayer(FieldPosition.CenterField, 60, new Xoshiro256Random(123), pc, 0xABCUL, "手");
        var b = StrengthTeamFactory.PositionPlayer(FieldPosition.CenterField, 60, new Xoshiro256Random(123), pc, 0xABCUL, "手");

        // AI校のマウンド外の選手も投手能力を持つ（肩からの推定＝低いだけで欠けてはいない）。
        Assert.True(a.Pitching.Control < PitcherAttributes.LeagueAverage.Control);   // 投げ慣れていない前提
        // 同シード同salt＝同じ能力（決定論）。
        Assert.Equal(a.Pitching.MaxVelocityKmh, b.Pitching.MaxVelocityKmh);
        Assert.Equal(a.Pitching.Control, b.Pitching.Control);
    }

    [Fact]
    public void StrengthFactory_UntrainedPitchingFork_DoesNotConsumeMainRng()
    {
        var pc = new PersonalityCoefficients();
        var rng1 = new Xoshiro256Random(99);
        _ = StrengthTeamFactory.PositionPlayer(FieldPosition.CenterField, 60, rng1, pc, 0x3UL, "手");
        var afterFactory = rng1.CaptureState();

        // PositionPlayer が主ストリームで引くのは能力8ドロー（contact/power/launch(50)/discipline/speed/arm/fielding/catching）
        // だけ。性格・マウンド外の投手能力はどちらも Fork＝主RNG非消費なので、能力8ドローだけ再現すれば状態は一致する。
        var rng2 = new Xoshiro256Random(99);
        foreach (var center in new[] { 60.0, 60, 50, 60, 60, 60, 60, 60 }) rng2.NextGaussian(center, 6);
        var afterAbilitiesOnly = rng2.CaptureState();

        Assert.Equal(afterAbilitiesOnly, afterFactory);
    }

    // ===== 誰が登板しても本人の投手能力で投げる（issue #209 Phase B → #381） =====

    [Fact]
    public void ChangePitcherTo_Fielder_PitchesWithOwnAbility()
    {
        Player F(string n, FieldPosition pos) => new() { Name = n, Position = pos };
        var order = new System.Collections.Generic.List<Player>
        {
            F("捕", FieldPosition.Catcher), F("一", FieldPosition.FirstBase), F("二", FieldPosition.SecondBase),
            F("三", FieldPosition.ThirdBase), F("遊", FieldPosition.Shortstop), F("左", FieldPosition.LeftField),
            F("中", FieldPosition.CenterField), F("右", FieldPosition.RightField),
            new() { Name = "先発", Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        var strongLatent = Attr(velLevel: 90, control: 60, staminaLevel: 45, pitchRank: 55);
        var superFielder = FielderWithLatent("二刀流", strongLatent);
        var team = new Team
        {
            Name = "T", BattingOrder = order, PitcherSlot = 8,
            Reserves = new[] { superFielder },
        };
        var st = new TeamState(team);

        Assert.True(st.ChangePitcherTo(superFielder));
        // 投手として置かれていない控えが登板しても、リーグ平均でなく本人の能力で投げる。
        Assert.Equal(strongLatent.MaxVelocityKmh, st.CurrentPitcher.Pitching.MaxVelocityKmh, 3);
        Assert.NotEqual(PitcherAttributes.LeagueAverage.MaxVelocityKmh, st.CurrentPitcher.Pitching.MaxVelocityKmh);
        // 能力の詰め替え（旧 Materialize）は無い＝能力値の実体は本人のまま。変わるのは守備位置（投手）だけ（issue #1063）。
        Assert.Same(superFielder.Pitching, st.CurrentPitcher.Pitching);
        Assert.Equal(FieldPosition.Pitcher, st.CurrentPitcher.Position);
        Assert.Equal(superFielder.Name, st.CurrentPitcher.Name);
    }

    /// <summary>
    /// 同点の継投優先は<b>配置</b>で決まる（#381 / オーナー判断 2026-08-02「現状維持＝同点は本職投手」）。
    /// 投手能力は全選手が持つので「能力を持っているか」では表現できない＝守備位置が投手枠かで判定する。
    /// </summary>
    [Fact]
    public void PickReliever_Tie_PrefersThePlayerPlacedAsPitcher()
    {
        var same = Attr(velLevel: 60, control: 50, staminaLevel: 40, pitchRank: 50);
        var placed = Reliever("投手枠の控え", same);
        var unplaced = FielderWithLatent("守備の控え", same);   // 同一能力＝ReliefScore が同点
        var ai = new AiTacticsBrain(new AiProfile(60, 5, SchoolStyle.Standard));

        // 名簿では配置外が先。それでも投手枠の控えが選ばれる＝並び順でなく配置で決まっている。
        Assert.Equal("投手枠の控え", PickedReliever(ai, unplaced, placed)!.Name);

        // 1点でも上回れば配置外が選ばれる（優先はあくまで同点時のタイブレークであって、能力順の上書きではない）。
        var better = FielderWithLatent("守備の控え強", Attr(velLevel: 61, control: 50, staminaLevel: 40, pitchRank: 50));
        Assert.Equal("守備の控え強", PickedReliever(ai, better, placed)!.Name);
    }
}
