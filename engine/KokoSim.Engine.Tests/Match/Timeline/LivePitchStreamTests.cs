using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 1球ぶんの観測（<see cref="LivePitch"/>・設計書15 Phase D-1 のUI採用）の受け入れ。
///
/// <para>試合画面を打席単位から1球単位へ移すための供給口。守るべき性質は2つ:
/// ①<b>観測でしかない</b>——ゲートの ON/OFF で試合結果が1ビットも変わらない
/// ②<b>同じ球を2通りに描かない</b>——1球ずつ受け取った列が、打席確定時の
/// <see cref="LivePlateAppearance.PitchSeq"/> と一致する。</para>
/// </summary>
public sealed class LivePitchStreamTests
{
    /// <summary>ゲートを開けても試合は変わらない（観測は乱数を1回も消費しない）。</summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    [InlineData(42UL)]
    public void CapturePitches_DoesNotChangeTheGame(ulong seed)
    {
        var off = new MatchProgression(Team("A"), Team("H"), new GameContext(), seed);
        while (off.Advance()) { }
        var on = new MatchProgression(Team("A"), Team("H"), new GameContext { CapturePitches = true }, seed);
        while (on.Advance()) { }

        Assert.Equal(GameResultDigest.Sha256Of(off.BuildResult()), GameResultDigest.Sha256Of(on.BuildResult()));
    }

    /// <summary>ゲートが閉じているあいだは1球も載らない（統計シム・裏試合のゼロコストの担保）。</summary>
    [Fact]
    public void CapturePitches_Off_LeavesLastPitchNull()
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext(), 42UL);
        var seen = 0;
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (prog.LastPitch != null) seen++;
        }
        Assert.Equal(0, seen);
    }

    /// <summary>
    /// 1球ずつ受け取った列＝打席確定時の投球列。<b>ファウルの打球再生（FoulFlight）だけは別扱い</b>——
    /// 走者は打席途中に盗塁で動くので、1球ごとの版はその時点の塁、打席確定時の版は打球解決直前の塁を載せる。
    /// 判定に使う値ではなく絵の走者位置なので、ここでは「有無が一致すること」だけを見る。
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    [InlineData(42UL)]
    public void PitchByPitchStream_MatchesConfirmedPitchSequence(ulong seed)
    {
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CapturePitches = true }, seed);

        var streamed = new List<PitchToken>();
        var comparedPa = 0;
        var comparedPitches = 0;
        while (true)
        {
            var before = prog.LastPitch;
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;

            // 采配窓を1つ抜けた＝1つ前の球が投げ終わっている。同じ球を二度積まないよう参照で見る。
            var last = prog.LastPitch;
            if (last != null && !ReferenceEquals(last, before)) streamed.Add(last.Pitch);

            if (r != AdvancePitchResult.PlateAppearance) continue;

            var confirmed = prog.Current!.PitchSeq.Pitches;
            // 敬遠など1球も投げない打席は投球列が空。合成列（PitchSequenceSynthesizer）へ落ちた打席も
            // 実記録が無いので比較対象から外す（実データのある打席だけを突き合わせる）。
            // 実記録（PlayLog の PitchLog）が1球以上ある打席は、1球抜け・二重に流れを見逃さないよう件数を必ず課す。
            var recorded = prog.PlayLog[^1].PitchLog;
            if (recorded is { Count: > 0 })
            {
                Assert.True(confirmed.Count > 0, "実記録があるのに確定の投球列が空");
                Assert.Equal(confirmed.Count, streamed.Count);
            }
            if (confirmed.Count == streamed.Count && confirmed.Count > 0)
            {
                for (var i = 0; i < confirmed.Count; i++)
                {
                    var a = confirmed[i];
                    var b = streamed[i];
                    Assert.Equal(a.Kind, b.Kind);
                    Assert.Equal(a.BallsAfter, b.BallsAfter);
                    Assert.Equal(a.StrikesAfter, b.StrikesAfter);
                    Assert.Equal(a.PitchType, b.PitchType);
                    Assert.Equal(a.VelocityKmh, b.VelocityKmh);
                    Assert.Equal(a.LocationX, b.LocationX);
                    Assert.Equal(a.LocationY, b.LocationY);
                    Assert.Equal(a.FoulFlight is null, b.FoulFlight is null);
                    comparedPitches++;
                }
                comparedPa++;
            }
            streamed.Clear();
        }

        Assert.True(comparedPa > 20, $"突き合わせた打席が少なすぎる（{comparedPa}）");
        Assert.True(comparedPitches > 60, $"突き合わせた球数が少なすぎる（{comparedPitches}）");
    }

    /// <summary>
    /// 1球ごとの観測は、その球を投げ終えた時点のアウトとカウントを正しく載せている。
    /// 打席のログ（PlayLog）と突き合わせる: アウトは打席前〜打席後の範囲・球の通し番号は1から連番・
    /// 四球で終えた打席の最後の球は4ボール／三振で終えた打席の最後の球は3ストライク。
    /// （塁は投球後の盗塁・暴投で動くため、打席前後の塁とは突き合わせない。）
    /// </summary>
    [Fact]
    public void LivePitch_CarriesTheOutsAndCountOfThatPitch()
    {
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CapturePitches = true }, 42UL);

        LivePitch? prev = null;
        var paPitches = new List<LivePitch>();
        var logged = 0;
        var checkedPa = 0;
        var checkedEnds = 0;
        while (true)
        {
            var r = prog.AdvancePitch();
            var last = prog.LastPitch;
            if (last != null && !ReferenceEquals(last, prev)) { prev = last; paPitches.Add(last); }
            while (logged < prog.PlayLog.Count)
            {
                var e = prog.PlayLog[logged++];
                if (paPitches.Count == 0) continue;
                for (var i = 0; i < paPitches.Count; i++)
                {
                    var p = paPitches[i];
                    Assert.Equal(i + 1, p.PitchNumberInPa);
                    Assert.InRange(p.Outs, e.OutsBefore, e.OutsBefore + e.OutsThisPa);
                    Assert.InRange(p.Pitch.BallsAfter, 0, 4);
                    Assert.InRange(p.Pitch.StrikesAfter, 0, 3);
                }
                var end = paPitches[^1];
                if (e.Result == PlateAppearanceResult.Walk && !e.IntentionalWalk) { Assert.Equal(4, end.Pitch.BallsAfter); checkedEnds++; }
                if (e.Result == PlateAppearanceResult.Strikeout) { Assert.Equal(3, end.Pitch.StrikesAfter); checkedEnds++; }
                checkedPa++;
                paPitches.Clear();
            }
            if (r == AdvancePitchResult.Finished) break;
        }
        Assert.True(checkedPa > 30, $"検査した打席が少なすぎる（{checkedPa}）");
        Assert.True(checkedEnds > 5, $"四球・三振で終えた打席が少なすぎる（{checkedEnds}）");
    }

    /// <summary>
    /// <b>打席の頭の窓でも局面が埋まっている</b>——1球目を投げる前に打者・投手・塁・アウトが分かる。
    /// これが無いとUIは打席の頭でサイン（バント・盗塁・エンドラン）を受け付けられない
    /// （投げ終えた球しか観測が無いと、1球目までは前の打席の情報しか手に入らないため）。
    /// </summary>
    [Fact]
    public void EveryTacticsWindow_IncludingTheHeadOfThePa_CarriesTheMatchup()
    {
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CapturePitches = true }, 42UL);

        var heads = 0;
        var windows = 0;
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r != AdvancePitchResult.Pitch) continue;

            var at = prog.CurrentAtBat;
            Assert.NotNull(at);
            windows++;
            Assert.InRange(at!.Outs, 0, 2);
            Assert.InRange(at.BatterOrder, 1, 9);
            Assert.False(string.IsNullOrEmpty(at.BatterName));
            Assert.False(string.IsNullOrEmpty(at.PitcherName));
            Assert.InRange(at.Balls, 0, 3);
            Assert.InRange(at.Strikes, 0, 2);
            Assert.True(at.PitchNumberInPa >= 1);

            if (at.PitchNumberInPa != 1) continue;
            // 打席の頭＝まだ1球も投げていない。カウントは必ず0-0。
            heads++;
            Assert.Equal(0, at.Balls);
            Assert.Equal(0, at.Strikes);
        }

        Assert.True(windows > 100, $"采配窓が少なすぎる（{windows}）");
        Assert.True(heads > 30, $"打席の頭の窓が少なすぎる（{heads}）");
    }

    /// <summary>ゲートが閉じていれば窓の局面も載らない（統計シムのゼロコスト）。</summary>
    [Fact]
    public void CapturePitches_Off_LeavesCurrentAtBatNull()
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext(), 42UL);
        while (prog.AdvancePitch() != AdvancePitchResult.Finished)
            Assert.Null(prog.CurrentAtBat);
    }

    /// <summary>
    /// 窓（CurrentAtBat）が出ている間、スナップショットの攻撃側・打順は窓と一致する（issue #1215）。
    /// 旧実装は直前に確定した打席（Current）から取っていたので、表の3アウト直後に裏の投球窓へ入っても
    /// 表のまま＝守備側（窓由来）と食い違った。食い違いが起きる局面を実際に踏むことも確かめる。
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    public void Snapshot_OffenseSideAndOrder_FollowThePitchWindow(ulong seed)
    {
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CapturePitches = true }, seed);

        var windows = 0;
        var halfInningSwitches = 0;
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r != AdvancePitchResult.Pitch) continue;

            var at = prog.CurrentAtBat!;
            var snap = prog.Snapshot();
            Assert.Equal(at.IsTop, snap.OffenseIsTop);
            Assert.Equal(at.BatterOrder, snap.CurrentBatterOrder);
            windows++;
            if (prog.Current is { } cur && cur.IsTop != at.IsTop) halfInningSwitches++;
        }

        Assert.True(windows > 0);
        Assert.True(halfInningSwitches > 0, "半回の切り替わり直後の窓を一度も踏んでいない");
    }

    private static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    private static Player Pos(FieldPosition p) => new()
    {
        Name = p.ToString(),
        Position = p,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50,
    };
}
