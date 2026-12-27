using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// issue #3064（全コードレビューの軽い指摘のまとめ）のうち、試合の流れで確かめる項目。
/// ②2ストライクからの代打の三振の帰属・③読まれたピッチアウトのスクイズ・④一塁が空いた三盗死＋四球・⑤スクイズの野選の犠打。
/// （①は FlyReadModelTests、⑥は PitcherRoundTripTests／TwoWayDhTests）
/// </summary>
public sealed class LightSpecMismatchBatch3064Tests
{
    // ---- ② 2ストライクから代打 → 三振は退いた打者に付く（規則 9.15(b)） ----

    [Fact]
    public void PinchHitterAtTwoStrikes_StrikeoutIsChargedToTheDepartedBatter()
    {
        var checkedAny = 0;
        for (ulong seed = 1; seed <= 400 && checkedAny < 3; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H", bench: 0),
                new GameContext { CapturePitches = true }, seed,
                new ScenarioStart { Inning = 3, IsTop = true, Strikes = 1, BatterOrder = 4 });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            // 1球投げて、打席が続いていて2ストライクになったところで代打を送る
            var guard = 0;
            while (prog.LastPitch is null && guard++ < 3) prog.AdvancePitch();
            if (prog.LastPitch is not { EndsPlateAppearance: false } || prog.CurrentAtBat is not { Strikes: >= 2 }) continue;
            if (prog.ConfirmedPlateAppearances > 0) continue;
            var original = prog.CurrentAtBat!.BatterName;
            var sub = prog.SubstitutionOptions(teamIsAway: true).Reserves.FirstOrDefault(p => p.Name == "代打");
            if (sub is null || !prog.PinchHit(teamIsAway: true, sub)) continue;
            while (prog.ConfirmedPlateAppearances == 0) prog.AdvancePitch();
            var r = prog.BuildResult();
            if (r.Log[0].Result != PlateAppearanceResult.Strikeout) continue;
            checkedAny++;
            var orig = r.AwayBatting.Single(b => b.Name == original);
            var ph = r.AwayBatting.SingleOrDefault(b => b.Name == "代打");
            Assert.Equal(1, orig.StrikeOuts);
            Assert.Equal(1, orig.AtBats);
            Assert.True(ph is null || (ph.StrikeOuts == 0 && ph.AtBats == 0 && ph.PlateAppearances == 0));
            Assert.Equal("代打", r.Log[0].BatterName);   // 打席の記録は実際に打席を終えた代打のまま
        }
        Assert.True(checkedAny >= 1, "2ストライクからの代打の三振が起きない");
    }

    /// <summary>
    /// 打席途中に <paramref name="pinchHits"/> 人の代打を送り、打席が終わるまで進めて結果を返す。
    /// 代打は「カウントが <paramref name="minStrikes"/> 以上になった球の直後」に送る。送れなかった・打席が先に終わった場面は null。
    /// </summary>
    private static (GameResult R, string Original, PlayLogEntry Pa)? PinchAt(ulong seed, int minStrikes, int pinchHits)
    {
        var prog = new MatchProgression(Team("A", bench: 2), Team("H", bench: 0),
            new GameContext { CapturePitches = true }, seed,
            new ScenarioStart { Inning = 3, IsTop = true, Strikes = minStrikes, BatterOrder = 4 });
        if (prog.AdvancePitch() != AdvancePitchResult.Pitch) return null;
        var guard = 0;
        while (prog.LastPitch is null && guard++ < 3) prog.AdvancePitch();
        if (prog.LastPitch is not { EndsPlateAppearance: false } || prog.CurrentAtBat is not { } ab || ab.Strikes < minStrikes) return null;
        if (minStrikes < 2 && ab.Strikes >= 2) return null;   // 2ストライク未満のうちに送る
        if (prog.ConfirmedPlateAppearances > 0) return null;
        var original = ab.BatterName;
        for (var i = 0; i < pinchHits; i++)
        {
            var sub = prog.SubstitutionOptions(teamIsAway: true).Reserves.FirstOrDefault(p => p.Name == "代打");
            if (sub is null || !prog.PinchHit(teamIsAway: true, sub)) return null;
        }
        while (prog.ConfirmedPlateAppearances == 0) prog.AdvancePitch();
        var r = prog.BuildResult();
        return (r, original, r.Log[0]);
    }

    [Fact]
    public void PinchHitterBeforeTwoStrikes_StrikeoutStaysWithThePinchHitter()
    {
        var n = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            if (PinchAt(seed, minStrikes: 0, pinchHits: 1) is not { } x || x.Pa.Result != PlateAppearanceResult.Strikeout) continue;
            n++;
            Assert.Equal(1, x.R.AwayBatting.Single(b => b.Name == "代打").StrikeOuts);   // 2ストライク未満で替えた→代打の三振
            Assert.True(x.R.AwayBatting.SingleOrDefault(b => b.Name == x.Original) is null or { StrikeOuts: 0 });
        }
        Assert.True(n >= 3, $"2ストライク未満の代打の三振が起きない: {n}");
    }

    [Fact]
    public void PinchHitterAtTwoStrikes_NonStrikeoutResultIsChargedToThePinchHitter()
    {
        var n = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            if (PinchAt(seed, minStrikes: 2, pinchHits: 1) is not { } x || x.Pa.Result == PlateAppearanceResult.Strikeout) continue;
            if (x.Pa.Result is PlateAppearanceResult.Walk) continue;   // 四球は打数に入らないので別
            n++;
            var ph = x.R.AwayBatting.Single(b => b.Name == "代打");
            Assert.Equal(1, ph.PlateAppearances);   // 三振以外は打席を終えた代打に付く
            Assert.Equal(0, ph.StrikeOuts);
            Assert.True(x.R.AwayBatting.SingleOrDefault(b => b.Name == x.Original) is null or { StrikeOuts: 0, AtBats: 0 });
        }
        Assert.True(n >= 3, $"2ストライクからの代打の三振以外の結果が起きない: {n}");
    }

    [Fact]
    public void TwoPinchHittersInARow_StrikeoutGoesToTheBatterAtTwoStrikes()
    {
        var n = 0;
        for (ulong seed = 1; seed <= 800; seed++)
        {
            if (PinchAt(seed, minStrikes: 2, pinchHits: 2) is not { } x || x.Pa.Result != PlateAppearanceResult.Strikeout) continue;
            n++;
            // 2ストライクになった時点の打者（最初に退いた選手）に付く。途中の代打（1人目）には付かない
            Assert.Equal(1, x.R.AwayBatting.Single(b => b.Name == x.Original).StrikeOuts);
            Assert.True(x.R.AwayBatting.Where(b => b.Name == "代打").All(b => b.StrikeOuts == 0));
        }
        Assert.True(n >= 2, $"連続代打の三振が起きない: {n}");
    }

    // ---- ③ 読まれたピッチアウトのスクイズ: 三塁走者は挟殺される ----

    [Fact]
    public void StealReadPitchout_WithSqueezeOn_RundownsTheThirdBaseRunner()
    {
        var start = new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnFirst = true, OnThird = true };
        var n = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed, start);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
            prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Squeeze);
            prog.AdvancePitch();
            var steal = prog.BuildResult().StealLog;
            if (steal.Count == 0 || !steal[0].Pitchout || prog.LastPitch is not { } lp) continue;
            n++;
            Assert.NotNull(lp.SqueezeRundownPlay);   // 外された球に飛び出した三塁走者は挟殺される
            Assert.False(lp.BaseThird);
            Assert.True(lp.Outs <= 3);
        }
        Assert.True(n >= 3, $"読まれたピッチアウトが起きない: {n}");
    }

    // ---- ④ 一塁が空いた三盗死: 四球の球でも盗塁死は成立して3アウト・四球は記録・次の回は次の打者から ----

    [Fact]
    public void TwoOutsThirdSteal_CaughtOnAWalkPitch_StandsAndEndsTheInning()
    {
        var n = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 2, OnSecond = true, Balls = 3, BatterOrder = 3 });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Third);
            prog.AdvancePitch();
            if (prog.LastPitch is not { EndsPlateAppearance: true, Pitch.Kind: PitchKind.Ball } lp) continue;
            var steal = prog.BuildResult().StealLog;
            if (steal.Count == 0 || steal[0].Success) continue;
            n++;
            Assert.Equal(3, lp.Outs);   // 盗塁死が取り消されず3アウト
            // 四球は記録され、次の回は次の打者（4番目）から
            var result = prog.BuildResult();
            Assert.Equal(1, result.AwayBatting.Single(b => b.Order == 3).Walks);
            // 記録のアウト数は決着した球の直前＝2（画面に「3死」と出さない）。打席のアウトは0のまま、回が終わった印が立つ（issue #3290）
            var pa = result.Log[^1];
            Assert.Equal((PlateAppearanceResult.Walk, 2, 0, true), (pa.Result, pa.OutsBefore, pa.OutsThisPa, pa.RunnerOutEndedHalf));
            Assert.Equal(2, prog.Current!.OutsBefore);
            Assert.DoesNotContain(MatchInvariants.Check(result, new GameContext()), x => x.Name is "outs-range" or "outs-over-three");
            // 勝率は次の半回（3回裏の頭）の値＝2アウト一塁が続いている扱いにしない
            Assert.Equal(LiveWinProbability.HomeWinProbability(0, 0, 3, false, 0, false, false, false),
                LiveWinProbability.HomeWinProbability(pa, 0, 0), 12);
            var guard = 0;
            while (prog.AdvancePitch() != AdvancePitchResult.Finished && guard++ < 400)
                if (prog.CurrentAtBat is { IsTop: true, Inning: 4, PitchNumberInPa: 1 } next)
                {
                    Assert.Equal(4, next.BatterOrder);
                    break;
                }
        }
        Assert.True(n >= 1, $"一塁が空いた三盗死＋四球が起きない: {n}");
    }

    // ---- ⑤ スクイズで本塁へ投げて間に合わなかった形は犠打（打数に入れない） ----

    [Theory]
    [InlineData(BuntResult.SacrificeSuccess, 1, 0, true)]
    [InlineData(BuntResult.SacrificeSuccess, 1, 1, true)]
    [InlineData(BuntResult.FieldersChoice, 1, 0, true)]    // 本塁へ投げて間に合わず生還
    [InlineData(BuntResult.FieldersChoice, 1, 1, true)]
    [InlineData(BuntResult.FieldersChoice, 1, 2, false)]   // 2アウトでは犠打にしない
    [InlineData(BuntResult.SacrificeSuccess, 1, 2, false)]
    [InlineData(BuntResult.FieldersChoice, 0, 0, false)]   // 得点が無ければ犠打でない
    [InlineData(BuntResult.InfieldHit, 1, 0, false)]       // 元の結果が内野安打なら安打のまま
    [InlineData(BuntResult.ForceOutAtSecond, 1, 0, false)] // 別の塁で封殺した形は従来どおり
    public void SqueezeSacrifice_Rule(BuntResult bunt, int runs, int outs, bool expected)
        => Assert.Equal(expected, GameEngine.IsSqueezeSacrifice(bunt, runs, outs));

    [Fact]
    public void Squeeze_ThrownHome_IsRecordedAsASacrificeInTheGame()
    {
        var sacrifices = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"),
                new GameContext { CapturePitches = true }, seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnThird = true });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Squeeze);
            while (prog.ConfirmedPlateAppearances == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
            var line = prog.BuildResult().AwayBatting.Single(b => b.Order == 1);
            if (line.SacrificeHits == 1)
            {
                sacrifices++;
                Assert.Equal(0, line.AtBats);   // 犠打は打数に入れない
            }
        }
        Assert.True(sacrifices >= 3, $"スクイズの犠打が起きない: {sacrifices}");
    }

    private static Player Pos(FieldPosition pos, string name = "") => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Bunt = 70,
        Speed = 30, ArmStrength = 80, Fielding = 50, Catching = 50, Steal = 30, Lead = 90, Name = name,
    };

    private static Team Team(string name, int bench = 1)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher, name + "1"), Pos(FieldPosition.FirstBase, name + "2"), Pos(FieldPosition.SecondBase, name + "3"),
            Pos(FieldPosition.ThirdBase, name + "4"), Pos(FieldPosition.Shortstop, name + "5"), Pos(FieldPosition.LeftField, name + "6"),
            Pos(FieldPosition.CenterField, name + "7"), Pos(FieldPosition.RightField, name + "8"),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        var reserves = new List<Player>();
        for (var i = 0; i < bench; i++) reserves.Add(Pos(FieldPosition.LeftField, "代打"));
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, Reserves = reserves };
    }
}
