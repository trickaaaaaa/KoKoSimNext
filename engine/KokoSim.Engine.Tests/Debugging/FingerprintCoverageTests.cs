using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>issue #2556: 再現トークンの指紋と係数の識別子に、後から足した項目が入っていること。</summary>
public sealed class FingerprintCoverageTests
{
    private static Player Pos(FieldPosition pos) => new() { Position = pos, Name = pos.ToString() };

    private static Team Team(Func<Player, Player>? edit = null, Func<Team, Team>? teamEdit = null)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Pitching = PitcherAttributes.LeagueAverage },
        };
        if (edit is not null) order[0] = edit(order[0]);
        var t = new Team { Name = "A", BattingOrder = order, PitcherSlot = 8 };
        return teamEdit is null ? t : teamEdit(t);
    }

    private static string Fp(Func<Player, Player>? edit = null, Func<Team, Team>? teamEdit = null, GameContext? ctx = null)
        => ReproToken.Fingerprint(Team(edit, teamEdit), Team(), ctx ?? new GameContext());

    public static IEnumerable<object[]> PlayerEdits()
    {
        yield return new object[] { "PitcherSense", (Func<Player, Player>)(p => p with { PitcherSense = 70 }) };
        yield return new object[] { "Condition", (Func<Player, Player>)(p => p with { Condition = Condition.Good }) };
        yield return new object[] { "ConditionValue", (Func<Player, Player>)(p => p with { ConditionValue = 0.4 }) };
        yield return new object[] { "LeftExperiencePa", (Func<Player, Player>)(p => p with { LeftExperiencePa = 30.0 }) };
        yield return new object[] { "BuntSuccessBonus", (Func<Player, Player>)(p => p with { BuntSuccessBonus = 0.1 }) };
        yield return new object[] { "ChanceHitFactor", (Func<Player, Player>)(p => p with { ChanceHitFactor = 1.1 }) };
        yield return new object[] { "Leadership", (Func<Player, Player>)(p => p with { Leadership = 80 }) };
        yield return new object[] { "Receptiveness", (Func<Player, Player>)(p => p with { Receptiveness = 20 }) };
        yield return new object[] { "Diligence", (Func<Player, Player>)(p => p with { Diligence = 20 }) };
        yield return new object[] { "Selflessness", (Func<Player, Player>)(p => p with { Selflessness = 20 }) };
        yield return new object[] { "InjuryResistance", (Func<Player, Player>)(p => p with { InjuryResistance = 20.0 }) };
        yield return new object[] { "Hidden", (Func<Player, Player>)(p => p.WithHidden(p.Hidden.With(HiddenTraitCatalog.All[0].Id, HiddenTraitCatalog.All[0].Neutral + 3.0))) };
        yield return new object[] { "Injury", (Func<Player, Player>)(p => p with { Injury = InjurySeverity.Minor }) };
        yield return new object[] { "Grade", (Func<Player, Player>)(p => p with { Grade = 2 }) };
        yield return new object[] { "FieldingByPosition", (Func<Player, Player>)(p => p with { FieldingByPosition = new[] { 50, 60, 55 } }) };
        yield return new object[] { "PositionAptitudes", (Func<Player, Player>)(p => p with { PositionAptitudes = new[] { 1, 2, 3 } }) };
    }

    [Theory]
    [MemberData(nameof(PlayerEdits))]
    public void Fingerprint_ChangesWhenTheLaterAddedPlayerFieldChanges(string field, Func<Player, Player> edit)
    {
        Assert.True(Fp() != Fp(edit), field + " を変えても指紋が変わらない");
    }

    public static IEnumerable<object[]> TeamEdits()
    {
        yield return new object[] { "ManagerTacticalSense", (Func<Team, Team>)(t => t with { ManagerTacticalSense = 70 }) };
        yield return new object[] { "RelieveMarginFactor", (Func<Team, Team>)(t => t with { RelieveMarginFactor = 1.2 }) };
        yield return new object[] { "MomentumLevel", (Func<Team, Team>)(t => t with { MomentumLevel = 2 }) };
        yield return new object[] { "SchoolStrength", (Func<Team, Team>)(t => t with { SchoolStrength = 55.0 }) };
        yield return new object[] { "Morale", (Func<Team, Team>)(t => t with { Morale = 0.3 }) };
        yield return new object[] { "ExtraPressure", (Func<Team, Team>)(t => t with { ExtraPressure = 2 }) };
        yield return new object[] { "CohesionDelta", (Func<Team, Team>)(t => t with { CohesionDelta = 3.0 }) };
        yield return new object[] { "Captain", (Func<Team, Team>)(t => t with { Captain = t.BattingOrder[1] }) };
        yield return new object[] { "BatteryInnings", (Func<Team, Team>)(t => t with
        {
            BatteryInnings = new Dictionary<(int PitcherId, int CatcherId), double> { [(1, 2)] = 12.0 },
        }) };
        yield return new object[] { "PromiseGuard", (Func<Team, Team>)(t => t with
        {
            PromiseGuard = new MatchPromiseGuard(new[] { 5 }, Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>()),
        }) };
    }

    [Theory]
    [MemberData(nameof(TeamEdits))]
    public void Fingerprint_ChangesWhenTheLaterAddedTeamFieldChanges(string field, Func<Team, Team> edit)
    {
        Assert.True(Fp() != Fp(teamEdit: edit), field + " を変えても指紋が変わらない");
    }

    public static IEnumerable<object[]> ContextEdits()
    {
        yield return new object[] { "Weather", (Func<GameContext, GameContext>)(c => c with { Weather = new WeatherCoefficients { MeanTemperatureC = 30 } }) };
        yield return new object[] { "PressureStageBonus", (Func<GameContext, GameContext>)(c => c with { PressureStageBonus = 2 }) };
        yield return new object[] { "RetirementOnLine", (Func<GameContext, GameContext>)(c => c with { RetirementOnLine = true }) };
        yield return new object[] { "MatchSalt", (Func<GameContext, GameContext>)(c => c with { MatchSalt = 7UL }) };
        yield return new object[] { "WindBiasBearingDeg", (Func<GameContext, GameContext>)(c => c with { Field = c.Field with { WindBiasBearingDeg = 90.0 } }) };
        yield return new object[] { "Indoor", (Func<GameContext, GameContext>)(c => c with { Field = c.Field with { Indoor = true } }) };
    }

    [Theory]
    [MemberData(nameof(ContextEdits))]
    public void Fingerprint_ChangesWhenTheLaterAddedContextFieldChanges(string field, Func<GameContext, GameContext> edit)
    {
        Assert.True(Fp() != Fp(ctx: edit(new GameContext())), field + " を変えても指紋が変わらない");
    }

    [Fact]
    public void Fingerprint_OfADefaultFixture_IsUnchanged()
    {
        // 既定値だけの対戦カードの指紋は、#2556 より前の実装が出した値のまま（古いトークンが生き残る）。
        // 値は追加前の実装（コミット 9c95c78d）で同じ対戦カードから採った固定値。
        Assert.Equal(LegacyDefaultFingerprint, Fp());
        // 既定を明示しても同じ。
        var explicitDefaults = Fp(
            p => p with { PitcherSense = AbilityScale.AverageDisplay, Condition = Condition.Normal, ConditionValue = 0.0,
                LeftExperiencePa = double.PositiveInfinity, BuntSuccessBonus = 0.0, ChanceHitFactor = 1.0,
                Leadership = 50, Receptiveness = 50, Diligence = 50, Selflessness = 50, Injury = InjurySeverity.None,
                Grade = 0, FieldingByPosition = null, PositionAptitudes = null },
            t => t with { RelieveMarginFactor = 1.0, MomentumLevel = 0, ExtraPressure = 0, CohesionDelta = 0.0 },
            new GameContext { PressureStageBonus = 0, MatchSalt = 0UL });
        Assert.Equal(LegacyDefaultFingerprint, explicitDefaults);
    }

    private const string LegacyDefaultFingerprint = "da9cd510";

    [Fact]
    public void EveryPlayerProperty_IsInTheFingerprintOrIntentionallyLeftOut()
    {
        var covered = new HashSet<string>
        {
            "Name", "Position", "SourceId", "UniformNumber", "Grade", "Throws", "Bats", "LeftExperiencePa",
            "Contact", "Power", "LaunchTendency", "Discipline", "Speed", "ArmStrength", "ThrowAccuracy", "Fielding",
            "FieldingByPosition", "PositionAptitudes", "Catching", "Lead", "PitcherSense", "Bunt", "Steal", "Baserunning",
            "Mental", "Leadership", "Receptiveness", "Diligence", "Selflessness", "BuntSuccessBonus", "ChanceHitFactor",
            "Skills", "Condition", "ConditionValue", "Injury", "InjuryResistance", "Pitching", "Hidden",
        };
        // 意図して外す: 育成と表示の出自（試合の解決は能力値に反映済みの結果だけを読む）・導出（Personality は4軸から）。
        var leftOut = new HashSet<string>
        {
            "Phenom", "BatterArchetype", "BatterArchetypeFocus", "BatterArchetypeIntensity", "SelfGrowthJitter",
            "StyleOffset", "Personality", "LegLift",
        };
        var actual = typeof(Player).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name).ToHashSet();

        Assert.Empty(actual.Except(covered).Except(leftOut));
        Assert.Empty(covered.Except(actual));
    }

    [Fact]
    public void EveryTeamProperty_IsInTheFingerprintOrIntentionallyLeftOut()
    {
        var covered = new HashSet<string>
        {
            "Name", "BattingOrder", "PitcherSlot", "Reserves", "DhSlot", "StartingPitcher", "Captain",
            "ManagerTacticalSense", "RelieveMarginFactor", "MomentumLevel", "SchoolStrength", "Morale", "ExtraPressure",
            "BatteryInnings", "CohesionDelta", "PromiseGuard",
        };
        // 意図して外す: Tactics は采配の頭脳（敵AIは ReplayBrainSpec・自校は決定列で再現するので対戦カードの同一性ではない）。
        // BenchEntry・UsesDh は導出。
        var leftOut = new HashSet<string> { "Tactics", "BenchEntry", "UsesDh" };
        var actual = typeof(Team).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name).ToHashSet();

        Assert.Empty(actual.Except(covered).Except(leftOut));
        Assert.Empty(covered.Except(actual));
    }

    // ===== 投手能力と球種の中（issue #3070）=====

    /// <summary>指紋に入れた投手能力の項目。値を変えると指紋が変わることまで確かめる。</summary>
    private static readonly Dictionary<string, Func<PitcherAttributes, PitcherAttributes>> PitcherCovered = new()
    {
        ["MaxVelocityKmh"] = a => a with { MaxVelocityKmh = a.MaxVelocityKmh + 5.0 },
        ["Control"] = a => a with { Control = a.Control + 7 },
        ["StaminaPitches"] = a => a with { StaminaPitches = a.StaminaPitches + 12.0 },
        ["PitchRank"] = a => a with { PitchRank = a.PitchRank + 9 },
        ["Style"] = a => a with { Style = ThrowingStyle.Sidearm },
        ["Repertoire"] = a => a with { Repertoire = new[] { PitchSlot.FastballOf(61), new PitchSlot { Type = PitchType.Slider, Power = 50, Sharpness = 55 } } },
        ["SpinTiltQuirkDeg"] = a => a with { SpinTiltQuirkDeg = 4.0 },
        ["ReleaseHeightOffsetM"] = a => a with { ReleaseHeightOffsetM = 0.05 },
        ["ReleaseSideOffsetM"] = a => a with { ReleaseSideOffsetM = 0.05 },
        ["ExtensionOffsetM"] = a => a with { ExtensionOffsetM = 0.1 },
    };

    // 意図して外す項目と理由。
    private static readonly HashSet<string> PitcherLeftOut = new()
    {
        "NativeMaxVelocityKmh", "NativeControl", "ReactionVelocityOffsetKmh", // 試合中だけ入る値（育成レイヤの投手では常に null/0）
        "Archetype", "ArchetypeWeight",                                      // 結果に影響しない（型の効果は能力へ焼き込み済み）
        "Hidden",                                                            // Player.Hidden で入る（投手の写し）
        "BaseMaxVelocityKmh", "BaseControl", "EffectiveRepertoire",          // 導出（中身の球種は Repertoire 経由で入っている）
    };

    private static IEnumerable<string> Props(Type t) => typeof(PitcherAttributes) == t || typeof(PitchSlot) == t
        ? t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name)
        : throw new ArgumentException(t.Name);

    [Fact]
    public void EveryPitcherAttributesProperty_IsInTheFingerprintOrIntentionallyLeftOut()
    {
        var actual = Props(typeof(PitcherAttributes)).ToHashSet();
        Assert.Empty(actual.Except(PitcherCovered.Keys).Except(PitcherLeftOut));
        Assert.Empty(PitcherCovered.Keys.Except(actual));
        Assert.Empty(PitcherLeftOut.Except(actual));
    }

    public static IEnumerable<object[]> PitcherEditNames() => PitcherCovered.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(PitcherEditNames))]
    public void Fingerprint_ChangesWhenThePitcherAttributeChanges(string field)
    {
        var edit = PitcherCovered[field];
        Assert.True(Fp() != Fp(p => p with { Pitching = edit(p.Pitching) }), field + " を変えても指紋が変わらない");
        // 投げ方の癖は「どれかが0でなければ4つまとめて書く」ので、別の癖が立っている選手でも値の変化が指紋に出ること
        // （癖の欄が無い基準との比較だけだと、欄の有無の差で通ってしまう）。
        Func<PitcherAttributes, PitcherAttributes> other = field == "SpinTiltQuirkDeg"
            ? a => a with { ReleaseHeightOffsetM = 0.02 } : a => a with { SpinTiltQuirkDeg = 1.0 };
        Assert.True(Fp(p => p with { Pitching = other(p.Pitching) }) != Fp(p => p with { Pitching = edit(other(p.Pitching)) }),
            field + " を変えても指紋が変わらない（別の癖が立っている選手）");
    }

    private static readonly Dictionary<string, Func<PitchSlot, PitchSlot>> SlotCovered = new()
    {
        ["Type"] = s => s with { Type = PitchType.Slider },
        ["Power"] = s => s with { Power = s.Power + 6 },
        ["Sharpness"] = s => s with { Sharpness = s.Sharpness + 6 },
    };

    [Fact]
    public void EveryPitchSlotProperty_IsInTheFingerprintOrIntentionallyLeftOut()
    {
        var leftOut = new HashSet<string> { "Rank" }; // 導出（球種に応じて Power か Sharpness）
        var actual = Props(typeof(PitchSlot)).ToHashSet();
        Assert.Empty(actual.Except(SlotCovered.Keys).Except(leftOut));
        Assert.Empty(SlotCovered.Keys.Except(actual));
    }

    [Theory]
    [InlineData("Type")]
    [InlineData("Power")]
    [InlineData("Sharpness")]
    public void Fingerprint_ChangesWhenThePitchSlotChanges(string field)
    {
        var edit = SlotCovered[field];
        var baseSlot = new PitchSlot { Type = PitchType.Curve, Power = 50, Sharpness = 50 };
        string With(PitchSlot slot) => Fp(p => p with { Pitching = p.Pitching with { Repertoire = new[] { PitchSlot.FastballOf(50), slot } } });
        Assert.True(With(baseSlot) != With(edit(baseSlot)), field + " を変えても指紋が変わらない");
    }

    [Fact]
    public void CoefficientFingerprint_ChangesWhenWindMercyOrInjuryCatalogChange()
    {
        var baseId = CoefficientFingerprint.Of(new GameContext());
        Assert.NotEqual(baseId, CoefficientFingerprint.Of(new GameContext { Wind = new WindCoefficients { MaxSpeedMps = 9.0 } }));
        Assert.NotEqual(baseId, CoefficientFingerprint.Of(new GameContext { MercyRule = new MercyRuleCoefficients { EarlyDiff = 12 } }));
        var edited = new InjuryCatalog(InjuryCatalog.Default.Types.Select(t => t with { MinorShare = t.MinorShare + 0.01 }).ToList());
        Assert.NotEqual(baseId, CoefficientFingerprint.Of(new GameContext { InjuryCatalog = edited }));
    }

    [Fact]
    public void EveryGameContextProperty_IsInTheFingerprintOrIntentionallyLeftOut()
    {
        // 対戦カード指紋（ReproToken）か係数の識別子（CoefficientFingerprint）に入れたもの。
        var covered = new HashSet<string>
        {
            "Aerodynamics", "Mound", "StrikeZone", "Field", "Pitching", "Batting", "Fielding", "Baserunning", "Fatigue",
            "PitchRecovery", "Weather", "Wind", "Form", "Skills", "Pressure", "Momentum", "MatchInjury", "Cramp", "InjuryCatalog",
            "PressureStageBonus", "RetirementOnLine", "Tactics", "Personalities", "Chemistry", "Cohesion", "ReliefBackfill",
            "RegulationInnings", "MaxInnings", "MercyRuleEnabled", "MercyRule", "TieBreakEnabled", "TieBreakStartInning",
            "WeeklyPitchLimit", "MatchSalt",
        };
        // 意図して外す: 試合の中で Weather から引く結果（ResolvedWeather/ResolvedWind は元の係数と乱数で決まる）・
        // 球場の表示名と ID（寸法は Field が持つ）・観測と撮影の入口（結果を動かさない）・采配の入口の切替・
        // 守備の陣形表（係数ではなく試合ごとの配置の写し）・導出（TracingEnabled）。
        var leftOut = new HashSet<string>
        {
            "ResolvedWeather", "ResolvedWind", "StadiumName", "StadiumId", "CaptureTimelines", "CapturePitches",
            "PlayerControlsPitcherChanges", "Formations", "CaptureTrace", "TraceSink", "ScenarioId", "TraceSeed",
            "TraceCoefficientsId", "TracingEnabled",
        };

        var actual = typeof(GameContext).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name).ToHashSet();

        Assert.Empty(actual.Except(covered).Except(leftOut));
        Assert.Empty(covered.Except(actual));
    }
}
