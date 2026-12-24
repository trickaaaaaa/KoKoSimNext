using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Broadcast;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// issue #1473: プレイヤーの采配に足した4つ（申告敬遠・ウエスト・バントシフト・セーフティバント。バスターは作らない＝2026-11-23 オーナー判断）。
///
/// <para>①指示がエンジンへ届く（結果が変わる・意図した形で） ②指示しない試合は1ビットも変わらない
/// ③中断保存→復元で再現する、の3点を見る。チームは brain を持たない（両軍とも手動）＝AI の判断が混ざらない。</para>
/// </summary>
public sealed class PlayerSignsAndShiftTests
{
    // ── 申告敬遠 ──

    [Fact]
    public void IntentionalWalk_AtHeadWindow_WalksWithoutAPitch()
    {
        var prog = NewGame(42);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 1回表・先頭打者の頭の窓
        prog.SetIntentionalWalk(teamIsAway: false);                     // 守備は後攻
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());
        Assert.Equal(PlateAppearanceResult.Walk, prog.Current!.Result);
        Assert.True(prog.Current.BaseFirstAfter);
        Assert.Empty(prog.Current.PitchSeq.Pitches);   // 申告敬遠＝敬遠ボールを描かない
        Assert.True(prog.Current.IntentionalWalk);      // 画面が「申告敬遠」と言い分けられる印

        while (prog.Advance()) { }
        var r = prog.BuildResult();
        Assert.Equal(1, r.IntentionalWalkCount);
        Assert.Equal(0, r.Log[0].Pitches);
        Assert.True(r.Log[0].IntentionalWalk);
    }

    // 申告敬遠は投球が無いので、画面に出す手がかりは対決ビュー中央のテロップだけ（issue #1856）。
    [Fact]
    public void IntentionalWalk_ShowsTheCenterTelop()
    {
        var prog = NewGame(42);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        prog.SetIntentionalWalk(teamIsAway: false);
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());
        Assert.True(IntentionalWalkTelop.ShouldShow(prog.Current!));
    }

    [Fact]
    public void OrdinaryWalk_DoesNotShowTheIntentionalWalkTelop()
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var prog = NewGame(seed);
            while (prog.Advance())
            {
                var cur = prog.Current!;
                Assert.False(IntentionalWalkTelop.ShouldShow(cur));
                if (cur.Result == PlateAppearanceResult.Walk) return;
            }
        }
        Assert.Fail("四球が200シードで見つからない");
    }

    [Fact]
    public void IntentionalWalkTelop_ScoreCallWaitsForTheTelopToLeave()
    {
        // 押し出しの得点コールはテロップが退いてから（テロップ→得点の順）。テロップが無ければ既定のまま
        Assert.Equal(IntentionalWalkTelop.DurationSeconds, IntentionalWalkTelop.ScoreCallDelaySeconds(1.0, telopShown: true));
        Assert.Equal(2.5, IntentionalWalkTelop.ScoreCallDelaySeconds(2.5, telopShown: true));
        Assert.Equal(1.0, IntentionalWalkTelop.ScoreCallDelaySeconds(1.0, telopShown: false));
        Assert.True(PlaybackDisplaySync.NonBattedScoreDelaySeconds >= IntentionalWalkTelop.DurationSeconds - 0.3);
    }

    [Fact]
    public void OrdinaryWalk_IsNotMarkedIntentional()
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var prog = NewGame(seed);
            while (prog.Advance())
            {
                var cur = prog.Current!;
                Assert.False(cur.IntentionalWalk);   // 敬遠を指示していない試合では一度も立たない
                if (cur.Result == PlateAppearanceResult.Walk) return;
            }
        }
        Assert.Fail("四球が200シードで見つからない");
    }

    /// <summary>カウントの途中で押しても、次の球を投げずにその打席を四球で終える（投げた球はそのまま数える）。</summary>
    [Fact]
    public void IntentionalWalk_MidPlateAppearance_EndsBeforeTheNextPitch()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var prog = NewGame(seed);
            Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;   // 初球で決着した打席は使わない
            var at = prog.CurrentAtBat!;
            Assert.Equal(2, at.PitchNumberInPa);
            prog.SetIntentionalWalk(teamIsAway: false);
            Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());
            Assert.Equal(PlateAppearanceResult.Walk, prog.Current!.Result);
            Assert.Single(prog.Current.PitchSeq.Pitches);   // 初球だけ。敬遠の後は1球も投げない
            while (prog.Advance()) { }
            var r = prog.BuildResult();
            Assert.Equal(1, r.IntentionalWalkCount);
            Assert.Equal(1, r.Log[0].Pitches);
            return;
        }
        Assert.Fail("初球で打席が終わらない試合が20シードで見つからない");
    }

    [Fact]
    public void IntentionalWalk_ReproducesViaSaveRestore()
    {
        AssertReproduces(prog =>
        {
            prog.AdvancePitch();
            prog.SetIntentionalWalk(teamIsAway: false);
        }, GameDecisionKind.IntentionalWalk);
    }

    /// <summary>
    /// issue #2471: 半回をまたいで敬遠・ウエストの予約が残らない。3アウト目の打席が確定した直後（次の半回の頭の前）に
    /// 守備側が押した予約は、その側が次に守る回の先頭打者へ飛ばない（普通に投げる）。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingIntentionalWalkAndPitchout_DoNotCarryAcrossHalfInnings(bool pitchout)
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var prog = NewGame(seed);
            var armed = false;
            while (!armed)
            {
                var r = prog.AdvancePitch();
                if (r == AdvancePitchResult.Finished) break;
                if (r != AdvancePitchResult.PlateAppearance) continue;
                var cur = prog.Current!;
                if (!cur.IsTop || cur.Inning != 1 || cur.OutsBefore != 2 || cur.Result != PlateAppearanceResult.Strikeout) continue;
                // 1回表が3アウトで終わった直後＝次の半回の頭の前。後攻（次に攻撃する側）が守備側のつもりで押す
                if (pitchout) prog.SetPitchout(teamIsAway: false); else prog.SetIntentionalWalk(teamIsAway: false);
                armed = true;
            }
            if (!armed) continue;

            // 裏の攻撃を終え、2回表（後攻が再び守る）の先頭打者の窓まで進める
            AdvancePitchResult res;
            while ((res = prog.AdvancePitch()) == AdvancePitchResult.PlateAppearance
                   || (res == AdvancePitchResult.Pitch && !(prog.CurrentAtBat!.Inning == 2 && prog.CurrentAtBat.IsTop)))
            {
                Assert.False(prog.Current!.Inning == 2 && prog.Current.IsTop);
            }
            Assert.Equal(AdvancePitchResult.Pitch, res);
            var at = prog.CurrentAtBat!;
            Assert.Equal(1, at.PitchNumberInPa);
            // 窓の次の1球は普通に投げられる＝予約が残っていれば敬遠（投球なしの四球）になる
            var next = prog.AdvancePitch();
            if (next == AdvancePitchResult.PlateAppearance)
            {
                Assert.False(prog.Current!.IntentionalWalk);
                Assert.NotEmpty(prog.Current.PitchSeq.Pitches);
                Assert.False(prog.Current.PitchSeq.Pitches[0].Pitchout, "前の半回で押したウエストが、次に守る回の初球に効いた");
            }
            else
            {
                Assert.Equal(AdvancePitchResult.Pitch, next);
                Assert.False(prog.LastPitch!.Pitch.Pitchout, "前の半回で押したウエストが、次に守る回の初球に効いた");
            }
            return;
        }
        Assert.Fail("1回表が三振で終わる試合が200シードで見つからない");
    }

    // ── ウエスト ──

    /// <summary>
    /// 毎球ウエストを予約すると、どの打席も3ボールまで外し、3ボールからは外さない（四球にしない＝AI の読みと同じ規則）。
    /// </summary>
    [Fact]
    public void Pitchout_WastesUntilThreeBalls_NeverForBallFour()
    {
        var prog = NewGame(7);
        var r = PlayPitchwise(prog, (p, at) => { if (at.IsTop) p.SetPitchout(teamIsAway: false); });
        var top = r.Log.Where(e => e.IsTop && e.PitchLog is { Count: > 0 }).ToList();
        Assert.NotEmpty(top);
        foreach (var e in top)
        {
            var log = e.PitchLog!;
            for (var i = 0; i < log.Count; i++)
            {
                if (i < 3) Assert.True(log[i].Pitchout, $"{i + 1}球目が外されていない");
                else Assert.False(log[i].Pitchout, "3ボールからも外している（四球になる）");
                if (log[i].Pitchout) Assert.Equal(PitchKind.Ball, log[i].Kind);
            }
        }
        // 外した球は打者が振れない＝外した球では打席が終わらない（4球目以降の普通の球で決着する）。
        Assert.All(top, e => Assert.True(e.PitchLog!.Count >= 4));
    }

    /// <summary>ウエストは打者の外角側へ外す（#1859）。右打者は一塁側(+x)・左打者は三塁側(−x)・ゾーンの外で、打者の体の側には来ない。</summary>
    [Theory]
    [InlineData(Handedness.Right, 1.0)]
    [InlineData(Handedness.Left, -1.0)]
    public void Pitchout_GoesToTheOutsideOfTheBatter(Handedness bats, double outsideSign)
    {
        var prog = NewGame(7, bats);
        var r = PlayPitchwise(prog, (p, at) => { if (at.IsTop) p.SetPitchout(teamIsAway: false); });
        var wasted = r.Log.Where(e => e.IsTop && e.PitchLog is { Count: > 0 })
            .SelectMany(e => e.PitchLog!).Where(x => x.Pitchout).ToList();
        Assert.NotEmpty(wasted);
        var zone = new StrikeZone();
        Assert.All(wasted, x =>
        {
            Assert.True(outsideSign * x.LocationX > zone.HalfWidthM, $"外角側へ外れていない x={x.LocationX}");
            Assert.False(zone.Contains(x.LocationX, x.LocationY));
        });
    }

    /// <summary>着弾点の位置: 右打者は +x・左打者は −x・スイッチは投手の逆の打席側で決まる。高さは全員同じ（ゾーン上端の少し上）。</summary>
    [Theory]
    [InlineData(Handedness.Right, Handedness.Right, 1.0)]
    [InlineData(Handedness.Left, Handedness.Right, -1.0)]
    [InlineData(Handedness.Switch, Handedness.Right, -1.0)]   // 右投手相手＝左打席
    [InlineData(Handedness.Switch, Handedness.Left, 1.0)]     // 左投手相手＝右打席
    public void PitchoutLocation_FollowsTheSideTheBatterStandsOn(Handedness bats, Handedness pitcherThrows, double outsideSign)
    {
        var zone = new StrikeZone();
        var loc = AtBatSession.PitchoutLocation(zone, bats.EffectiveBats(pitcherThrows));
        Assert.Equal(outsideSign * (zone.HalfWidthM + 0.45), loc.X, 9);
        Assert.Equal(zone.TopM + 0.15, loc.Y, 9);
        Assert.False(zone.Contains(loc.X, loc.Y));
        Assert.False(new KokoSim.Engine.Match.Pitching.PitchingCoefficients().IsInHbpWindow(bats.EffectiveBats(pitcherThrows), loc.X, loc.Y));
    }

    /// <summary>ウエストとスクイズが重なると、外された三塁走者が挟まれてアウトになる（設計書09 §1）。</summary>
    [Fact]
    public void Pitchout_AgainstSqueeze_CatchesTheThirdRunner()
    {
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var prog = NewGame(seed);
            var res = prog.AdvancePitch();
            while (res != AdvancePitchResult.Finished)
            {
                if (res == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true, BaseThird: true, Outs: < 2, Balls: < 3 } at)
                {
                    prog.SetPitchBattingOverride(true, PitchBattingOverride.Squeeze);
                    prog.SetPitchout(teamIsAway: false);
                    prog.AdvancePitch();
                    var thrown = prog.LastPitch!;
                    Assert.Equal(PitchKind.Ball, thrown.Pitch.Kind);
                    Assert.False(thrown.BaseThird, "外されたのに三塁走者が残っている");
                    Assert.Equal(at.Outs + 1, thrown.Outs);
                    return;
                }
                res = prog.AdvancePitch();
            }
        }
        Assert.Fail("無死・一死で三塁に走者がいる窓が60シードで見つからない");
    }

    /// <summary>ウエストと盗塁が重なると、捕手が優位に立って刺しやすい（StealResolver へピッチアウトとして渡る）。</summary>
    [Fact]
    public void Pitchout_AgainstSteal_CatchesMoreRunners()
    {
        var (plainTry, plainSafe) = StealTally(pitchout: false);
        var (outTry, outSafe) = StealTally(pitchout: true);
        Assert.True(plainTry > 20 && outTry > 20, $"盗塁の企図が少ない（{plainTry}/{outTry}）");
        Assert.True((double)outSafe / outTry < (double)plainSafe / plainTry,
            $"ウエストで盗塁の成功率が下がっていない（なし{plainSafe}/{plainTry} → あり{outSafe}/{outTry}）");
    }

    private static (int Attempts, int Safe) StealTally(bool pitchout)
    {
        int attempts = 0, safe = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var r = PlayPitchwise(NewGame(seed), (p, at) =>
            {
                if (!at.IsTop || !at.BaseFirst || at.BaseSecond || at.Balls >= 3) return;
                p.SetStealAttempt(true, StartType.Normal);
                if (pitchout) p.SetPitchout(teamIsAway: false);
            });
            attempts += r.AwayTactics.StealAttempts;
            safe += r.AwayTactics.StealSuccesses;
        }
        return (attempts, safe);
    }

    /// <summary>
    /// ウエストとエンドランが重なった球（2026-11-23 オーナー判断）: 外した球で捕手が優位なまま、一塁走者を二塁で判定する
    /// ＝盗塁と同じ解決。打者は外された球に当てられない（ボール1つ）。
    /// </summary>
    [Fact]
    public void Pitchout_AgainstHitAndRun_DecidesTheRunnerAtSecond()
    {
        int decided = 0;
        for (ulong seed = 1; seed <= 40 && decided < 3; seed++)
        {
            var prog = NewGame(seed);
            var res = prog.AdvancePitch();
            while (res != AdvancePitchResult.Finished)
            {
                if (res == AdvancePitchResult.Pitch
                    && prog.CurrentAtBat is { IsTop: true, BaseFirst: true, BaseSecond: false, BaseThird: false, Balls: < 3, Outs: < 2 } at)
                {
                    prog.SetOffensiveSign(true, OffensiveSign.HitAndRun);
                    prog.SetPitchout(teamIsAway: false);
                    prog.AdvancePitch();
                    var thrown = prog.LastPitch!;
                    Assert.Equal(PitchKind.Ball, thrown.Pitch.Kind);
                    Assert.False(thrown.BaseFirst, "一塁走者が一塁に残っている（二塁で判定されていない）");
                    // 二塁でセーフか、アウトが1つ増えたかのどちらか
                    Assert.True(thrown.BaseSecond ^ (thrown.Outs == at.Outs + 1), "二塁の判定が付いていない");
                    decided++;
                    break;
                }
                res = prog.AdvancePitch();
            }
        }
        Assert.True(decided >= 3, $"無死・一死で一塁だけに走者がいる窓が足りない（{decided}）");
    }

    [Fact]
    public void Pitchout_ReproducesViaSaveRestore()
    {
        AssertReproduces(prog =>
        {
            prog.AdvancePitch();
            prog.SetPitchout(teamIsAway: false);
        }, GameDecisionKind.Pitchout);
    }

    // ── 取り消し・既定は恒等 ──

    /// <summary>取り消し（on=false）と未指示は「一度も押していない試合」とバイト一致する＝既定は乱数を引かない。</summary>
    [Fact]
    public void CancelledSigns_MatchUntouchedGame()
    {
        var plain = Sha(PlayPitchwise(NewGame(42), null));
        var cancelled = Sha(PlayPitchwise(NewGame(42), (p, at) =>
        {
            p.SetIntentionalWalk(!at.IsTop, on: false);
            p.SetPitchout(!at.IsTop, on: false);
            p.SetPitchDefenseOverride(at.IsTop, null, null, buntShift: null);
        }));
        Assert.Equal(plain, cancelled);
    }

    // ── バントシフト ──

    /// <summary>
    /// バントシフトは一・三塁手の初期守備位置を前へ出す＝送りバントの結果が変わる（効果は幾何＝物理から出る）。
    /// 陣形と同じく単一シードでは判定しない（境目のプレーが無い試合は同じ結果になる）。
    /// </summary>
    [Fact]
    public void BuntShift_ChangesBuntOutcomes()
    {
        var changed = false;
        for (ulong seed = 1; seed <= 8 && !changed; seed++)
        {
            var plain = Sha(PlayPitchwise(NewGame(seed), (p, at) => BuntAgainst(p, at, shift: false)));
            var shifted = Sha(PlayPitchwise(NewGame(seed), (p, at) => BuntAgainst(p, at, shift: true)));
            changed = plain != shifted;
        }
        Assert.True(changed, "バントシフトを敷いてもバントの結果が一切変わらない");
    }

    /// <summary>先攻は走者がいれば毎球バント、後攻（守備）はバントシフトを毎球再予約（UI と同じ「解除するまで続く」形）。</summary>
    private static void BuntAgainst(MatchProgression p, LiveAtBat at, bool shift)
    {
        if (!at.IsTop) return;
        if (at.BaseFirst || at.BaseSecond) p.SetPitchBattingOverride(true, PitchBattingOverride.Bunt);
        if (shift) p.SetPitchDefenseOverride(true, null, null, buntShift: true);
    }

    /// <summary>
    /// バントシフト＋バントのサインを毎球予約した試合が、セーブ（決定列）から1ビットも同じに解き直せる（issue #2275）。
    /// 固定シード1つだと際どい球の判定（#2072）などで乱数の流れが変わるたびに見逃すので、シードを振って見る
    /// （直す前は 3・9・14 がずれていた＝半回の1球目の窓で押したシフトが、再生では半回の頭で捨てられていた）。
    /// </summary>
    [Fact]
    public void BuntShift_ReproducesViaSaveRestore()
    {
        var mismatched = new List<ulong>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var prog = NewGame(seed);
            var direct = PlayPitchwise(prog, (p, at) => BuntAgainst(p, at, shift: true));
            var save = prog.Save();
            Assert.Contains(save.Decisions, d => d.Kind == GameDecisionKind.PitchDefenseOverride && d.BuntShift == true);
            if (Sha(direct) != RestoredSha(save)) mismatched.Add(seed);
        }
        Assert.True(mismatched.Count == 0, $"保存から解き直すと結果がずれるシード: {string.Join(",", mismatched)}");
    }

    // ── セーフティバント ──

    /// <summary>走者がいなくてもセーフティバントは転がせる（内野安打狙い）。犠打には数えない。</summary>
    [Fact]
    public void SafetyBunt_WorksWithBasesEmpty_AndIsNotASacrifice()
    {
        int buntsInPlay = 0, infieldHits = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var r = PlayPitchwise(NewGame(seed), (p, at) =>
            {
                if (at.IsTop && !at.BaseFirst && !at.BaseSecond && !at.BaseThird && at.Strikes < 2)
                    p.SetPitchBattingOverride(true, PitchBattingOverride.SafetyBunt);
            });
            foreach (var e in r.Log.Where(e => e.IsTop && !e.BaseFirstBefore && !e.BaseSecondBefore && !e.BaseThirdBefore))
            {
                Assert.False(e.IsSacBunt, "走者なしのセーフティバントが犠打になっている");
                if (e.PitchLog is { Count: > 0 } log && log[^1].Kind == PitchKind.InPlay
                    && log[^1].Sign == PitchBattingOverride.SafetyBunt)
                {
                    buntsInPlay++;
                    if (e.Result == PlateAppearanceResult.Single) infieldHits++;
                }
            }
        }
        Assert.True(buntsInPlay > 10, $"セーフティバントが転がっていない（{buntsInPlay}）");
        Assert.True(infieldHits > 0, "セーフティバントの内野安打が1本も無い");
    }

    // ── ヘルパ ──

    /// <summary>1球ずつ進め、采配窓ごとに perWindow を呼んで最後まで流す。</summary>
    private static GameResult PlayPitchwise(MatchProgression prog, Action<MatchProgression, LiveAtBat>? perWindow)
    {
        var res = prog.AdvancePitch();
        var guard = 0;
        while (res != AdvancePitchResult.Finished && guard++ < 5000)
        {
            if (res == AdvancePitchResult.Pitch && prog.CurrentAtBat is { } at) perWindow?.Invoke(prog, at);
            res = prog.AdvancePitch();
        }
        Assert.Equal(AdvancePitchResult.Finished, res);
        return prog.BuildResult();
    }

    private static void AssertReproduces(Action<MatchProgression> setup, GameDecisionKind kind)
    {
        var prog = NewGame(42);
        setup(prog);
        while (prog.Advance()) { }
        var direct = Sha(prog.BuildResult());
        var save = prog.Save();
        Assert.Contains(save.Decisions, d => d.Kind == kind);
        Assert.Equal(direct, RestoredSha(save));
    }

    private static string RestoredSha(GameSaveState save)
    {
        var resumed = GameReplay.Restore(Team("A"), Team("H"), Ctx, save);
        while (resumed.Steps.MoveNext()) { }
        return Sha(GameEngine.BuildResult(resumed.Progress));
    }

    private static string Sha(GameResult r) => GameResultDigest.Sha256Of(r);

    // 1球の窓（CurrentAtBat）と投げた球（LastPitch）を観測できるようにする（観測専用＝結果は変えない）。
    private static GameContext Ctx => new() { CaptureTimelines = true, CapturePitches = true };

    private static MatchProgression NewGame(ulong seed, Handedness bats = Handedness.Right) => new(Team("A", bats), Team("H", bats), Ctx, seed);

    private static Team Team(string name, Handedness bats = Handedness.Right)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order.Select(o => o with { Bats = bats }).ToList(), PitcherSlot = 8 };
    }

    private static Player Pos(FieldPosition p) => new()
    {
        Name = p.ToString(),
        Position = p,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50,
    };
}
