using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 地区大会の出場校決定戦（2校の一発勝負）の進行体は、残りラウンドが1でも決勝として扱わない（issue #3000）。
/// ラウンド名は「出場校決定戦」・コールドあり・重圧は予選の +1。本番の地区大会の決勝は今のまま（「決勝」・コールドなし・+3）。
/// </summary>
public sealed class QualifierPlayoffRunnerTests
{
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();

    private static School Sch(int id, double strength) => new() { Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength };

    /// <summary>呼ばれた条件を控えて投げるだけの resolver（試合の中身は要らない）。</summary>
    private sealed class RecordingResolver : IPlayerMatchResolver
    {
        public bool? Mercy;
        public TournamentMatchContext? Context;

        public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            Mercy = mercyRuleEnabled;
            Context = context;
            throw new System.NotSupportedException();
        }

        public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            Mercy = mercyRuleEnabled;
            Context = context;
            return new(null!, ManagerIsAway: false);
        }
    }

    private static TournamentRunner Runner(bool playoff, RecordingResolver? resolver = null)
    {
        var field = new System.Collections.Generic.List<School> { Sch(1, 60), Sch(2, 55) };
        return new TournamentRunner(field, field[0], Coeff, new Xoshiro256Random(7), Schedule, "テスト決定戦",
            playerResolver: resolver, qualifierPlayoff: playoff);
    }

    [Fact]
    public void Playoff_IsNotTreatedAsTheFinal()
    {
        var res = new RecordingResolver();
        var r = Runner(playoff: true, res);

        Assert.Equal(TournamentRunner.QualifierPlayoffRoundName, r.RoundName);
        Assert.NotEqual("決勝", r.RoundName);
        var peek = r.PeekNextMatchContext()!;
        Assert.NotEqual(1, peek.Context.RoundsRemaining);
        Assert.Equal(TournamentPressure.QualifierBonus, TournamentPressure.StageBonus(TournamentKind.Regional, peek.Context.RoundsRemaining));
        Assert.NotEqual(1, r.NextMatchRoundsRemaining);

        r.BeginNextPlayerMatch();
        Assert.True(res.Mercy);   // コールドあり
        Assert.NotEqual(1, res.Context!.RoundsRemaining);
    }

    [Fact]
    public void RealFinal_KeepsFinalTreatment()
    {
        var res = new RecordingResolver();
        var r = Runner(playoff: false, res);

        Assert.Equal("決勝", r.RoundName);
        Assert.Equal(1, r.PeekNextMatchContext()!.Context.RoundsRemaining);
        Assert.Equal(TournamentPressure.FinalBonus, TournamentPressure.StageBonus(TournamentKind.Regional, 1));
        r.BeginNextPlayerMatch();
        Assert.False(res.Mercy);   // 決勝はコールドなし
    }

    [Fact]
    public void Playoff_SurvivesSaveAndReload()
    {
        var r = Runner(playoff: true);
        var state = r.CaptureState();
        Assert.True(state.QualifierPlayoff);

        var field = new System.Collections.Generic.List<School> { Sch(1, 60), Sch(2, 55) };
        var back = TournamentRunner.FromSaved(state, field, field[0], Coeff, Schedule);
        Assert.Equal(TournamentRunner.QualifierPlayoffRoundName, back.RoundName);
        Assert.True(back.CaptureState().QualifierPlayoff);

        // セーブの文字列（JSON）を通しても印が残る。旧セーブ（印なし）は決勝のまま読める。
        var json = TournamentSaves.ToJson(new TournamentSaveState { Runner = state });
        var viaJson = TournamentSaves.FromJson(KokoSim.Engine.Saves.Json.JsonValue.Parse(json.ToString()))!;
        Assert.True(viaJson.Runner.QualifierPlayoff);
        var plain = TournamentSaves.ToJson(new TournamentSaveState { Runner = Runner(playoff: false).CaptureState() });
        Assert.False(TournamentSaves.FromJson(KokoSim.Engine.Saves.Json.JsonValue.Parse(plain.ToString()))!.Runner.QualifierPlayoff);
    }
}
