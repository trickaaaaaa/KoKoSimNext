using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// ゴロゴー（issue #3521）: 内野ゴロなら三塁走者が、相手の守備位置や見込みによらずホームへ走る。打った瞬間に出るので、
/// 前進守備では刺されることもあり、低いライナーでは戻れないこともある。高い飛球は見て戻り、タッチアップできる。
/// </summary>
public sealed class ContactPlayTests
{
    private readonly ITestOutputHelper _out;
    public ContactPlayTests(ITestOutputHelper output) => _out = output;

    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static Player Average() => new() { Speed = 50, Baserunning = 50 };

    /// <summary>内野ゴロを <paramref name="n"/> 回解き、三塁走者が（生還・本塁でアウト・三塁に残る）回数を数える。</summary>
    private static (int Scored, int Out, int Held) Grounder(DefenseDepth depth, bool contact, int n = 1000, double z = 32, double fieldedAt = 1.35)
    {
        var rng = new Xoshiro256Random(3521);
        int scored = 0, dead = 0, held = 0;
        for (var i = 0; i < n; i++)
        {
            var bases = new BaseState { Third = Average() };
            var home = new HomePlayContext(Field, new HomePlaySituation(new Vector3D(-8, 0, z), fieldedAt, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
                new TacticsCoefficients(), 0.5, depth, IsFly: false);
            var (runs, _, outs, _, _, _) = BaserunningModel.ApplyDetailed(bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, home, r3Contact: contact);
            if (runs > 0) scored++; else if (outs.Home > 0) dead++; else held++;
        }
        return (scored, dead, held);
    }

    [Fact]
    public void AgainstTheInfieldIn_TheRunnerGoes_AndItIsAGamble()
    {
        var without = Grounder(DefenseDepth.In, contact: false);
        var with = Grounder(DefenseDepth.In, contact: true);
        _out.WriteLine($"前進守備 指示なし {without}・ゴロゴー {with}");
        Assert.True(without.Held > 900, "指示なしなら、刺されそうな前進守備では残る");
        Assert.Equal(0, with.Held);
        Assert.True(with.Scored > 100 && with.Out > 100, "必ず還れる・必ず刺される、のどちらでもない");
    }

    [Fact]
    public void AtNormalDepth_TheRunnerAlwaysGoes_AndScoresMoreThanAgainstTheInfieldIn()
    {
        var normal = Grounder(DefenseDepth.Normal, contact: true);
        Assert.Equal(0, normal.Held);
        Assert.True(normal.Scored >= Grounder(DefenseDepth.In, contact: true, fieldedAt: 1.2).Scored);
    }

    /// <summary>捕られた飛球（捕球までの秒）で、三塁走者が三塁でアウト・本塁でアウト・生還した回数。</summary>
    private static (int DoubledOff, int Scored, int Out) Caught(double catchAt, double z, bool contact, int n = 1000)
    {
        var rng = new Xoshiro256Random(77);
        int doubled = 0, scored = 0, dead = 0;
        for (var i = 0; i < n; i++)
        {
            var at = new Vector3D(-12, 0, z);
            var runner = Average();
            var home = new HomePlayContext(Field, new HomePlaySituation(at, catchAt, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
                new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: true, FlyRead: new FlyReadSituation(at, catchAt, 0.6));
            var (runs, _, outs, _, _, moves) = BaserunningModel.ApplyDetailed(new BaseState { Third = runner }, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, home, r3Contact: contact);
            if (moves.Any(m => m.FromBase == 3 && m.ToBase == 3 && m.Out)) doubled++;
            if (runs > 0) scored++;
            if (outs.Home > 0) dead++;
        }
        return (doubled, scored, dead);
    }

    [Fact]
    public void ACaughtLiner_CanDoubleOffTheRunner_ButAHighFlyIsPlayedAsUsual()
    {
        Assert.Equal(0, Caught(catchAt: 0.7, z: 36, contact: false).DoubledOff);   // 指示なし: 内野のライナーは塁に付く
        Assert.True(Caught(catchAt: 0.7, z: 36, contact: true).DoubledOff > 100, "ライナーで戻れないことがある");
        // 高い飛球（滞空4秒）は見て戻れる＝指示なしと1つも変わらない（タッチアップもできる）
        var usual = Caught(catchAt: 4.0, z: 90, contact: false);
        Assert.Equal(usual, Caught(catchAt: 4.0, z: 90, contact: true));
        Assert.True(usual.Scored > 500, "深い飛球でタッチアップできていない");
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)]    // 2アウトは打った瞬間に全員が走る
    [InlineData(false, 0, false)]   // 三塁が空いている
    public void AvailableOnlyWithARunnerOnThird_AndFewerThanTwoOuts(bool third, int outs, bool expected)
        => Assert.Equal(expected, ContactPlayRules.IsAvailable(third, outs));

    private static Player Pos(FieldPosition pos) => new() { Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50 };

    private static Team Team(string name) => new()
    {
        Name = name, PitcherSlot = 8,
        BattingOrder = Enumerable.Range(1, 8).Select(i => Pos((FieldPosition)i))
            .Append(Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage }).ToList(),
    };

    private static MatchProgression Scene(ulong seed, int outs) => new(Team("A"), Team("H"), new GameContext(), seed,
        Start(outs));

    private static ScenarioStart Start(int outs) => new() { Inning = 5, IsTop = true, Outs = outs, OnThird = true };

    /// <summary>指示はその打席の間だけ続き、球が進んでも消えず、打席が終わると下りる。</summary>
    [Fact]
    public void LastsForThePlateAppearance_ThenGoesOff()
    {
        var stayed = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var prog = Scene(seed, outs: 0);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetContactPlay(offenseIsAway: true, on: true);
            while (prog.AdvancePitch() == AdvancePitchResult.Pitch && prog.PlayLog.Count == 0) { Assert.True(prog.ContactPlayOn(true), $"seed {seed}: 打席の途中で消えた"); stayed++; }
            Assert.False(prog.ContactPlayOn(true), $"seed {seed}: 次の打席へ持ち越した");
        }
        Assert.True(stayed > 20);
    }

    /// <summary>采配AIが使うのは、1アウト三塁・相手の内野が前進のときだけで、半分の割合。</summary>
    [Theory]
    [InlineData(1, DefenseDepth.In, true, true)]
    [InlineData(0, DefenseDepth.In, true, false)]
    [InlineData(1, DefenseDepth.Normal, true, false)]
    [InlineData(1, DefenseDepth.In, false, false)]
    public void AiUsesIt_OnlyWithOneOutAgainstTheInfieldIn(int outs, DefenseDepth infield, bool onThird, bool uses)
    {
        var s = new TacticsSituation(8, 9, outs, 0, null, null, onThird ? Average() : null, Average(), Average(), Average(), 50, false, 3, 3, false) { OpponentInfield = infield };
        var rng = new Xoshiro256Random(9);
        var brain = new StandardTacticsBrain();
        var n = Enumerable.Range(0, 4000).Count(_ => brain.CallContactPlay(s, rng));
        if (uses) Assert.InRange(n, 1850, 2150); else Assert.Equal(0, n);
    }

    /// <summary>走り出しを早めても、本塁の勝負の差（見込み）は変わらない＝絵の走者だけが早く着く。</summary>
    [Theory]
    [InlineData(false, false, DefenseDepth.In)]
    [InlineData(false, false, DefenseDepth.Normal)]
    [InlineData(false, true, DefenseDepth.In)]
    [InlineData(false, true, DefenseDepth.Normal)]
    [InlineData(true, false, DefenseDepth.In)]
    public void StartingEarlier_KeepsTheRaceTheSame(bool stealBreak, bool contact, DefenseDepth depth)
    {
        var (delay, race) = HomePlayResolver.HomeGrounderRace(C, stealBreak, contact, depth);
        var judged = C.ThirdRunnerGrounderDelay(stealBreak, contact, depth);
        Assert.True(delay <= judged);
        foreach (var z in new[] { 20.0, 37.0, 50.0 })
        {
            var at = new HomePlaySituation(new Vector3D(-8, 0, z), 1.2, 35.0);
            Assert.Equal(HomePlayResolver.Margin(Average(), 3, at, Field, C, judged), HomePlayResolver.Margin(Average(), 3, at, Field, C, race, delay), 9);
        }
    }

    /// <summary>本塁のアウトは、タッチが間に合うぎりぎりの物が多い。直す前は、ほとんどで捕手が球を持って1秒以上待っていた。</summary>
    [Fact]
    public void OutsAtHome_AreClose()
    {
        var gaps = new List<double>();
        var rng = new Xoshiro256Random(45);
        for (var i = 0; i < 1500; i++)
        {
            var at = new HomePlaySituation(new Vector3D(-8, 0, 26 + i % 12), 1.1 + i % 5 * 0.1, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps);
            var home = new HomePlayContext(Field, at, new TacticsCoefficients(), 0.5, DefenseDepth.In, IsFly: false);
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(new BaseState { Third = Average() }, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, home, r3Contact: true);
            if (moves.FirstOrDefault(m => m.FromBase == 3 && m.ToBase == 4 && m.Out) is not { } dead) continue;
            var ball = HomePlayResolver.ResolveThrowPath(at, new Vector3D(0, 0, 0), C).ArriveAtSeconds;
            var gap = HomePlayResolver.RunnerTimeSeconds(dead.Runner, 3, 4, Field, C, dead.ExtraStartDelaySeconds) - ball;
            var tag = HomeTagModel.TagSeconds(at.BallFieldedPoint, dead.ThrowScatter!.Value.LateralCm / 100.0, dead.ThrowScatter!.Value.VerticalCm, C);
            Assert.True(gap >= tag - 1e-9, $"タッチ（{tag:F2}秒）が間に合わないのにアウトになっている（{gap:F2}秒）");
            gaps.Add(gap);
        }
        gaps.Sort();
        _out.WriteLine($"アウト {gaps.Count} 本 まん中 {gaps[gaps.Count / 2]:F2}秒 最大 {gaps[^1]:F2}秒");
        Assert.True(gaps.Count > 200);
        Assert.True(gaps[gaps.Count / 2] < 0.7, "アウトの余裕がありすぎる");
    }

    /// <summary>撮影の場面（contact-*-lab）が狙いどおりになる。指示なしなら三塁に残り、アウトは打者の1つだけ。</summary>
    [Theory]
    [InlineData("contact-grounder-lab", 1, 0)]
    [InlineData("contact-grounder-out-lab", 0, 1)]
    [InlineData("contact-liner-lab", 0, 2)]
    public void FilmedScenes_ComeOutAsNamed(string id, int runs, int outs)
    {
        Assert.True(KokoSim.Config.DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        (int Runs, int Outs) Play(bool on)
        {
            var built = ScenarioBuilder.Build(def, new GameContext(), 1UL);
            var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
            if (ForcedOutcomes.TryParse(def.Force, out var force)) prog.ForceNext(force);
            if (on) prog.SetContactPlay(offenseIsAway: true, on: true);
            while (prog.PlayLog.Count == 0 && prog.AdvancePitch() != AdvancePitchResult.Finished) { }
            return (prog.PlayLog[0].RunsScored, prog.PlayLog[0].OutsThisPa);
        }
        Assert.Equal((runs, outs), Play(true));
        Assert.Equal((0, 1), Play(false));
    }

    /// <summary>三塁に走者がいる所から始まる場面で、1球目の前に押しても効く（回の頭で消えない）。</summary>
    [Fact]
    public void PressedBeforeTheFirstPitchOfAScenario_StillWorks()
    {
        var prog = Scene(1, 1);
        prog.SetContactPlay(offenseIsAway: true, on: true);
        prog.AdvancePitch();
        Assert.True(prog.ContactPlayOn(offenseIsAway: true) || prog.PlayLog.Count > 0);
        if (prog.PlayLog.Count > 0) return;
        while (prog.PlayLog.Count == 0 && prog.AdvancePitch() != AdvancePitchResult.Finished) { }
        Assert.False(prog.ContactPlayOn(offenseIsAway: true));   // 打席が終わると消える
    }

    /// <summary>2アウトでは押しても試合が変わらない。0アウトでは変わる試合がある。保存から再生しても同じ結果になる。</summary>
    [Fact]
    public void ChangesOnlyTheScenesItIsFor_AndReplaysTheSame()
    {
        string Play(ulong seed, int outs, bool on, out GameSaveState save)
        {
            var prog = Scene(seed, outs);
            prog.AdvancePitch();
            // 普通の守備では指示がなくても多くのゴロで走る（issue #3520）＝指示の差が出る前進守備で比べる。
            prog.SetStandingDefense(teamIsAway: false, null, null, DefenseDepth.In, null);
            if (on) prog.SetContactPlay(offenseIsAway: true, on: true);
            while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
            save = prog.Save();
            return GameResultDigest.Sha256Of(prog.BuildResult());
        }
        var changed = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            Assert.Equal(Play(seed, 2, false, out _), Play(seed, 2, true, out _));
            var with = Play(seed, 0, true, out var save);
            if (with != Play(seed, 0, false, out _)) changed++;
            Assert.Contains(save.Decisions, d => d is { Kind: GameDecisionKind.ContactPlay, On: true });
            var resumed = GameReplay.Restore(Team("A"), Team("H"), new GameContext(), save, Start(0));
            while (resumed.Steps.MoveNext()) { }
            Assert.Equal(with, GameResultDigest.Sha256Of(GameEngine.BuildResult(resumed.Progress)));
        }
        Assert.True(changed >= 3, $"指示で変わった試合が {changed} 件しか無い");
    }
}
