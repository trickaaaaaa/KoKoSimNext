using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// issue #626: 盗塁が成立しない球（ファウル＝ボールデッド／打球＝打球優先）では盗塁を無かったことにする。
///
/// <para>engine は盗塁を実球より前に完全解決してから投げるため、その球が無効だったと判るのは後になる。
/// 乱数消費順を動かさないよう「解決はそのまま走らせて適用結果だけ巻き戻す」実装なので、
/// ここでは<b>巻き戻しが漏れなく効いているか</b>を球単位の観測（<see cref="LivePitch"/>）で固定する。</para>
///
/// <para>強制発動にファウルを作る手段が無いので、狙い撃ちではなく「全球で盗塁を試みる試合」を回して
/// 不変条件で殺す。</para>
/// </summary>
public sealed class StealOnDeadBallTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 70, ArmStrength = 50, Fielding = 50, Catching = 50,   // 走力高め＝盗塁企図を増やす
    };

    private static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = TeamReserves.Merge(
                new[] { Pos(FieldPosition.Pitcher) with { Name = name + "R", Pitching = PitcherAttributes.LeagueAverage } },
                System.Array.Empty<Player>()),
        };
    }

    /// <summary>全球で盗塁を試みながら1試合を回し、球ごとの観測を集める。</summary>
    private static (GameResult Result, List<LivePitch> Pitches) PlayStealingEveryPitch(
        ulong seed, StealTarget target)
    {
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, seed);
        var pitches = new List<LivePitch>();
        LivePitch? seen = null;
        while (true)
        {
            var r = prog.AdvancePitch();
            var lp = prog.LastPitch;
            if (lp is not null && !ReferenceEquals(lp, seen)) { seen = lp; pitches.Add(lp); }
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.Pitch)
            {
                // 攻守どちらの窓かを問わず両軍へ予約する（守備側の予約はその回では発火しない）。
                prog.SetStealAttempt(true, StartType.Gamble, target);
                prog.SetStealAttempt(false, StartType.Gamble, target);
            }
        }
        return (prog.BuildResult(), pitches);
    }

    /// <summary>ファウル・打球の球には盗塁の再生データが載らない（＝絵にも出ない）。</summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    [InlineData(42UL)]
    [InlineData(2026UL)]
    public void FoulOrInPlayPitch_NeverCarriesStealPlay(ulong seed)
    {
        var (_, pitches) = PlayStealingEveryPitch(seed, StealTarget.Second);

        foreach (var p in pitches)
        {
            if (p.Pitch.Kind is PitchKind.Foul or PitchKind.InPlay)
                Assert.Null(p.StealPlay);
        }
        // 前提の確認: そもそもファウル/打球の球が試合に含まれていること（空振り検証を防ぐ）。
        Assert.Contains(pitches, p => p.Pitch.Kind == PitchKind.Foul);
        Assert.Contains(pitches, p => p.Pitch.Kind == PitchKind.InPlay);
    }

    /// <summary>全球で盗塁を試みながら1試合回し、(投げる前の局面, 投げた球) を集める。</summary>
    private static List<(LiveAtBat Before, LivePitch Pitch)> PlayStealingEveryPitchWithBefore(ulong seed, StealTarget target)
    {
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, seed);
        var list = new List<(LiveAtBat, LivePitch)>();
        LiveAtBat? before = null;
        LivePitch? seen = null;
        while (true)
        {
            var r = prog.AdvancePitch();
            var lp = prog.LastPitch;
            if (lp is not null && !ReferenceEquals(lp, seen) && before is not null) { seen = lp; list.Add((before, lp)); }
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.Pitch)
            {
                before = prog.CurrentAtBat;
                prog.SetStealAttempt(true, StartType.Gamble, target);
                prog.SetStealAttempt(false, StartType.Gamble, target);
            }
        }
        return list;
    }

    /// <summary>
    /// ファウルはボールデッド＝盗塁企図だけではその球で塁・アウトが動かない。
    /// 比べる相手は<b>投げる前の局面</b>（LivePitch の塁・アウトは投げ終えた直後の値）。
    /// 前の球と比べると、1球目で崩れていても2球目と一致してしまい巻き戻しの漏れを見逃す。
    /// </summary>
    [Fact]
    public void FoulPitch_LeavesBasesAndOutsUntouched()
    {
        // 一塁走者がいるファウルは1試合に0〜数球しか無い。1試合ごとに「あること」を求めると、打球が動くたびに種を選び直すことになる
        // （#3565 で 2026 が 0 球になった）ので、4試合を合わせて数える。
        var pitches = new[] { 1UL, 7UL, 42UL, 2026UL }.SelectMany(seed => PlayStealingEveryPitchWithBefore(seed, StealTarget.Second));

        var foulsWithRunnerOnFirst = 0;
        foreach (var (before, cur) in pitches)
        {
            if (cur.Pitch.Kind != PitchKind.Foul) continue;
            if (before.BaseFirst) foulsWithRunnerOnFirst++;
            Assert.Equal(before.Outs, cur.Outs);
            Assert.Equal(before.BaseFirst, cur.BaseFirst);
            Assert.Equal(before.BaseSecond, cur.BaseSecond);
            Assert.Equal(before.BaseThird, cur.BaseThird);
        }
        // 前提: 一塁に走者がいる局面のファウル（＝盗塁が取り消される球）が実際にあること。
        Assert.True(foulsWithRunnerOnFirst > 0, "一塁走者がいるファウルが無い＝巻き戻しを見ていない");
    }

    /// <summary>
    /// 絵が載った球の数と記録された盗塁の数は一致する（記録を消したのに絵だけ残る・絵だけ欠ける、が無い）。
    ///
    /// <para>#779 から、盗塁が3アウト目（盗塁死）になる球も実際に投げ、盗塁の絵を載せた観測を出してから攻守交代する
    /// （<c>TwoOutCaughtStealingTests</c> が固定）。絵の無い盗塁は無いので等号で締める。</para>
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    [InlineData(42UL)]
    [InlineData(2026UL)]
    public void StealPlayCount_EqualsRecordedSteals(ulong seed)
    {
        var (result, pitches) = PlayStealingEveryPitch(seed, StealTarget.Second);

        var withPlay = 0;
        // 走った球が暴投・捕逸になったときは、盗塁の絵でなく後逸の絵1本にまとめる（issue #2421）＝それも「絵のある盗塁」に数える。
        foreach (var p in pitches) if (p.StealPlay is not null || (p.BatteryMissPlay is not null && p.RunnersStarted != 0)) withPlay++;
        var recorded = result.AwayTactics.StealAttempts + result.HomeTactics.StealAttempts;

        Assert.True(withPlay == recorded, $"絵 {withPlay} 件 ≠ 記録 {recorded} 件＝記録と絵のどちらかだけが巻き戻された／欠けた");
        Assert.True(recorded > 0, "盗塁が一度も起きない試合では検証にならない");
    }

    /// <summary>
    /// ファウルの球で解決した盗塁は SB/CS に残らない（記録の巻き戻し）。
    ///
    /// <para>強制発動にファウルが無いので、一塁走者だけの場面から初球に盗塁を予約し、
    /// <b>初球がファウルになるシード</b>を探して狙い撃ちする（決定論なので毎回同じシードが当たる）。</para>
    /// </summary>
    [Fact]
    public void StealRecord_IsErasedWhenPitchIsFoul()
    {
        var hits = 0;
        for (ulong seed = 1; seed <= 400 && hits < 5; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed,
                new KokoSim.Engine.Debugging.ScenarioStart
                {
                    Inning = 1, IsTop = true, Outs = 0, OnFirst = true,
                });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Gamble, StealTarget.Second);
            prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceSwing);   // 盗塁の指示だけだと見送る（issue #3523）
            prog.AdvancePitch();

            var lp = prog.LastPitch;
            if (lp is null || lp.Pitch.Kind != PitchKind.Foul) continue;
            hits++;

            // ファウル＝ボールデッド。走者は一塁のまま、アウトも増えず、SB/CS も付かない。
            Assert.True(lp.BaseFirst, $"seed {seed}: 走者が一塁へ戻っていない");
            Assert.False(lp.BaseSecond, $"seed {seed}: 盗塁が成立したままになっている");
            Assert.Equal(0, lp.Outs);

            while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
            var r = prog.BuildResult();
            Assert.Equal(0, r.AwayTactics.StealAttempts);
            Assert.Equal(0, r.AwayTactics.StealSuccesses);
        }
        Assert.True(hits >= 5, $"初球がファウルになるシードが足りない（{hits} 件）");
    }
    /// <summary>
    /// issue #1144: 死球もボールデッド＝その球の盗塁は成立しない。走者は元の塁へ戻り、打者に一塁が与えられる
    /// （押し出しで進むのは塁が詰まっている走者だけ）。SB/CS も残らない。
    ///
    /// <para>強制発動の死球は打席結果を直に決めて1球の流れを通らないので、初球が死球になるシードを探して
    /// 狙い撃ちする（<see cref="StealRecord_IsErasedWhenPitchIsFoul"/> と同じ作法）。</para>
    /// </summary>
    [Theory]
    [InlineData(StealTarget.Third)]    // 走者二塁の三盗 → 死球で一・二塁（一・三塁ではない）
    [InlineData(StealTarget.Second)]   // 走者一塁の二盗 → 死球で一・二塁（押し出し）、盗塁は記録しない
    public void StealIsRolledBackWhenPitchHitsBatter(StealTarget target)
    {
        var hits = 0;
        for (ulong seed = 1; seed <= 20000 && hits < 3; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed,
                new KokoSim.Engine.Debugging.ScenarioStart
                {
                    Inning = 1, IsTop = true, Outs = 0,
                    OnFirst = target == StealTarget.Second,
                    OnSecond = target == StealTarget.Third,
                });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Gamble, target);
            prog.AdvancePitch();

            var lp = prog.LastPitch;
            if (lp is null || lp.Pitch.Kind != PitchKind.HitByPitch) continue;
            hits++;

            Assert.Null(lp.StealPlay);
            while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
            var r = prog.BuildResult();
            Assert.Equal(0, r.AwayTactics.StealAttempts);
            Assert.Equal(0, r.AwayTactics.StealSuccesses);

            // 死球の打席（この試合の最初の打席）の解決後の塁。
            var pa = r.Log[0];
            Assert.Equal(PlateAppearanceResult.HitByPitch, pa.Result);
            Assert.True(pa.BaseFirstAfter, $"seed {seed}: 一塁が空いている");
            Assert.True(pa.BaseSecondAfter, $"seed {seed}: 二塁が空いている（{target}）");
            Assert.False(pa.BaseThirdAfter, $"seed {seed}: 盗塁が成立したまま三塁に走者がいる（{target}）");
        }
        Assert.True(hits >= 3, $"初球が死球になるシードが足りない（{hits} 件）");
    }
}
