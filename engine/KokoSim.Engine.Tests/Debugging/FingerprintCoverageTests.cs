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
        yield return new object[] { "Injury", (Func<Player, Player>)(p => p with { Injury = InjurySeverity.Minor }) };
    }

    [Theory]
    [MemberData(nameof(PlayerEdits))]
    public void Fingerprint_ChangesWhenTheLaterAddedPlayerFieldChanges(string field, Func<Player, Player> edit)
    {
        Assert.NotEqual(Fp(), Fp(edit));
        Assert.False(string.IsNullOrEmpty(field));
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
        Assert.NotEqual(Fp(), Fp(teamEdit: edit));
        Assert.False(string.IsNullOrEmpty(field));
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
        Assert.NotEqual(Fp(), Fp(ctx: edit(new GameContext())));
        Assert.False(string.IsNullOrEmpty(field));
    }

    [Fact]
    public void Fingerprint_OfADefaultFixture_IsUnchanged()
    {
        // 既定値だけの対戦カードは、追加分が何も足されない＝従来と同じ文字列から作られる。
        // ここでは「既定を明示しても変わらない」ことで、既定の取り扱いを固定する。
        var explicitDefaults = Fp(
            p => p with { PitcherSense = AbilityScale.AverageDisplay, Condition = Condition.Normal, ConditionValue = 0.0,
                LeftExperiencePa = double.PositiveInfinity, BuntSuccessBonus = 0.0, ChanceHitFactor = 1.0,
                Leadership = 50, Receptiveness = 50, Diligence = 50, Selflessness = 50, Injury = InjurySeverity.None },
            t => t with { RelieveMarginFactor = 1.0, MomentumLevel = 0, ExtraPressure = 0, CohesionDelta = 0.0 },
            new GameContext { PressureStageBonus = 0, MatchSalt = 0UL });
        Assert.Equal(Fp(), explicitDefaults);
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
            "PitchRecovery", "Weather", "Wind", "Form", "Skills", "Pressure", "Momentum", "MatchInjury", "InjuryCatalog",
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
