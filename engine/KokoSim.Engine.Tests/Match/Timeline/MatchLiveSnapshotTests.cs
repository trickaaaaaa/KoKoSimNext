using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// ライブ観戦のスナップショット露出（3カラムのスタメン列＋マッチアップHUD用の観測データ）の受け入れ。
/// すべて観測データ＝試合結果に影響しない（決定論は <see cref="Game.MatchLiveSnapshotDeterminismTests"/> 相当を
/// 既存の EngineDeterminismGate が担保）。ここでは「UIが引く数値がエンジン集計と一致すること」を検証する。
/// </summary>
public sealed class MatchLiveSnapshotTests
{
    private const string PinchHitterName = "代打ヒーロー";

    private static Player Pos(FieldPosition pos, string name, int? sourceId = null) =>
        new()
        {
            Position = pos, Name = name, SourceId = sourceId,
            Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
            Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
        };

    // 打順1〜9に識別しやすい名前を付ける。home 側は SourceId を焼き込む（自校相当）。away は null（相手校相当）。
    private static Team Team(string name, bool withSourceIds, bool withBench)
    {
        int? Sid(int i) => withSourceIds ? (name == "H" ? 100 : 200) + i : null;
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher,     name + "1", Sid(1)),
            Pos(FieldPosition.FirstBase,   name + "2", Sid(2)),
            Pos(FieldPosition.SecondBase,  name + "3", Sid(3)),
            Pos(FieldPosition.ThirdBase,   name + "4", Sid(4)),
            Pos(FieldPosition.Shortstop,   name + "5", Sid(5)),
            Pos(FieldPosition.LeftField,   name + "6", Sid(6)),
            Pos(FieldPosition.CenterField, name + "7", Sid(7)),
            Pos(FieldPosition.RightField,  name + "8", Sid(8)),
            Pos(FieldPosition.Pitcher,     name + "P", Sid(9)) with { Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = KokoSim.Engine.Match.Game.TeamReserves.Merge(new[] { Pos(FieldPosition.Pitcher, name + "R", Sid(10)) with { Pitching = PitcherAttributes.LeagueAverage } }, withBench
                ? new[] { Pos(FieldPosition.FirstBase, PinchHitterName, withSourceIds ? 777 : null) with { Contact = 60 } }
                : System.Array.Empty<Player>()),
        };
    }

    // 標準の進行（シード43・固定）。代打の打順が回る局面は下の NewPinchHitProg が受け持つ。
    private static MatchProgression NewProg() =>
        new(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true }, 43UL);

    // 代打シナリオ専用の進行（「7回到達後に代打の打順が回る」局面のシード）。
    // Issue #24 で 42→43、Issue #169 の送球エラー2段階化で rng 消費が変わり 43→1 に更新。
    // issue #976 追補（外野後退の相対基準・壁際の跳ね返りの秒）で試合の流れが変わり 1→2 に更新。
    private static MatchProgression NewPinchHitProg(ulong seed = 2UL) =>
        new(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true }, seed);

    // スタメン列は打順1〜9で、名前・守備位置・SourceId が現ラインナップと一致する。
    [Fact]
    public void Snapshot_LineupIsBattingOrder_WithIdentity()
    {
        var prog = NewProg();
        for (var i = 0; i < 20 && prog.Advance(); i++) { }

        var snap = prog.Snapshot();
        Assert.Equal(9, snap.Home.Lineup.Count);
        Assert.Equal(9, snap.Away.Lineup.Count);
        Assert.Equal(Enumerable.Range(1, 9), snap.Home.Lineup.Select(s => s.Order));

        // home は自校相当＝SourceId を持つ。away は相手校相当＝null。
        Assert.All(snap.Home.Lineup, s => Assert.NotNull(s.SourceId));
        Assert.All(snap.Away.Lineup, s => Assert.Null(s.SourceId));

        // 名前・守備位置が打順どおり（無交代なら初期打順）。
        Assert.Equal("H1", snap.Home.Lineup[0].Name);
        Assert.Equal(FieldPosition.Catcher, snap.Home.Lineup[0].Position);

        // 控え（代打候補にも継投候補にもなる1本の名簿）も露出する。
        Assert.Contains(snap.Home.Reserves, s => s.Name == PinchHitterName);
        Assert.NotEmpty(snap.Home.Reserves);
    }

    // 今日の打数・安打がエンジン集計から引ける（UI再計算なし）。現ラインナップ9人＝ボックススコアの部分集合で、
    // 継投も途中出場も無ければ完全一致する。
    [Fact]
    public void Snapshot_TodaysBattingMatchesBoxScore()
    {
        var prog = NewProg();
        while (prog.Advance()) { }          // 完走
        var result = prog.BuildResult();
        var snap = prog.Snapshot();

        var snapAb = snap.Home.Lineup.Sum(s => s.AtBats);
        var snapHits = snap.Home.Lineup.Sum(s => s.Hits);
        var boxAb = result.HomeBatting.Sum(b => b.AtBats);
        var boxHits = result.HomeBatting.Sum(b => b.Hits);

        Assert.True(snapAb > 0, "打数が計上されていない");
        // 現ラインナップは box の部分集合（退いた選手＝継投された先発投手などは含まない）。
        Assert.True(snapAb <= boxAb, $"snapAb={snapAb} > boxAb={boxAb}");
        Assert.True(snapHits <= boxHits, $"snapHits={snapHits} > boxHits={boxHits}");

        // 継投・途中出場があっても比べる＝打順の行を名前でボックススコアの行に突き合わせる（件数の下限つき）。
        var matched = 0;
        foreach (var slot in snap.Home.Lineup)
        {
            var line = result.HomeBatting.FirstOrDefault(b => b.Name == slot.Name);
            if (line is null)
            {
                // 継投で入ったばかりの投手など、まだ打席に立っていない行はボックススコアに行が無い＝打数・安打も0。
                Assert.Equal(0, slot.AtBats);
                Assert.Equal(0, slot.Hits);
                continue;
            }
            Assert.Equal(line.AtBats, slot.AtBats);
            Assert.Equal(line.Hits, slot.Hits);
            matched++;
        }
        Assert.True(matched >= 8, $"突き合わせた打順の行が少なすぎる（{matched}）");
    }

    /// <summary>一塁走者・二塁空きの間、常に盗塁を試みるブレイン（PlayerAttributionTests と同型）。</summary>
    private sealed class AlwaysStealBrain : ITacticsBrain, IPitchTacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.Swing;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;

        public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng)
            => s.Base.OnFirst is not null && s.Base.OnSecond is null
                ? new PitchTacticsDirective(StealAttempt: StartType.Normal)
                : null;
    }

    // 風（issue #1810）: 掲示板が引く風は、試合に実際に効いた風（ResolvedWind）そのもの。無効・屋内なら null。
    [Fact]
    public void Snapshot_Wind_IsTheWindThatActuallyAppliedToTheMatch()
    {
        var ctx = new GameContext { Weather = new WeatherCoefficients { Enabled = true } };
        var withWind = new MatchProgression(Team("A", false, false), Team("H", true, false), ctx, 7UL);
        Assert.NotNull(withWind.Snapshot().Wind);
        Assert.Equal(withWind.Snapshot().Wind, withWind.Snapshot().Wind);

        var calm = new MatchProgression(Team("A", false, false), Team("H", true, false), new GameContext(), 7UL);
        Assert.Null(calm.Snapshot().Wind);

        var indoor = new MatchProgression(Team("A", false, false), Team("H", true, false),
            ctx with { Field = new FieldGeometry { Indoor = true } }, 7UL);
        Assert.Null(indoor.Snapshot().Wind);
    }

    // 打者の帯に出す今日の本塁打・盗塁（issue #1743）がエンジン集計から引け、打席ごとに増える。
    [Fact]
    public void Snapshot_TodaysHomeRunsAndStolenBases_MatchBoxScoreAndGrowPerPlateAppearance()
    {
        var sawHr = false;
        var sawSb = false;
        for (var seed = 1UL; seed <= 40UL; seed++)
        {
            var prog = new MatchProgression(
                Team("A", withSourceIds: false, withBench: false),
                Team("H", withSourceIds: true, withBench: false) with { Tactics = new AlwaysStealBrain() },
                new GameContext(), seed);
            var before = prog.Snapshot();
            while (prog.Advance())
            {
                var after = prog.Snapshot();
                var cur = prog.Current;
                var lineup = cur.IsTop ? after.Away.Lineup : after.Home.Lineup;
                var lineupBefore = cur.IsTop ? before.Away.Lineup : before.Home.Lineup;
                var slot = lineup[cur.BatterOrder - 1];
                var slotBefore = lineupBefore[cur.BatterOrder - 1];
                Assert.Equal(
                    slotBefore.HomeRuns + (cur.Result == PlateAppearanceResult.HomeRun ? 1 : 0), slot.HomeRuns);
                Assert.True(slot.StolenBases >= slotBefore.StolenBases);
                before = after;
            }

            var result = prog.BuildResult();
            var snap = prog.Snapshot();
            foreach (var (lineup, box) in new[] { (snap.Home.Lineup, result.HomeBatting), (snap.Away.Lineup, result.AwayBatting) })
            {
                var snapHr = lineup.Sum(s => s.HomeRuns);
                var snapSb = lineup.Sum(s => s.StolenBases);
                Assert.True(snapHr <= box.Sum(b => b.HomeRuns));
                Assert.True(snapSb <= box.Sum(b => b.StolenBases));
                if (result.PitcherChanges == 0 && box.Count == 9)
                {
                    Assert.Equal(box.Sum(b => b.HomeRuns), snapHr);
                    Assert.Equal(box.Sum(b => b.StolenBases), snapSb);
                }
                sawHr |= snapHr > 0;
                sawSb |= snapSb > 0;
            }
        }
        Assert.True(sawHr, "40試合で本塁打が1本も出ていない＝検証が空");
        Assert.True(sawSb, "40試合で盗塁が1回も無い＝検証が空");
    }

    // 現投手の今日の成績が打席消化で計上され、球数・投球回が最終ボックススコアの先発投手と一致する。
    [Fact]
    public void Snapshot_PitcherTodayMatchesBoxScore()
    {
        var prog = NewProg();
        var sawPitches = false;
        for (var i = 0; i < 30 && prog.Advance(); i++)
        {
            var snap = prog.Snapshot();
            var pitcher = snap.OffenseIsTop ? snap.Home.Pitcher : snap.Away.Pitcher; // 守備側投手
            if (pitcher.Pitches > 0) sawPitches = true;
        }
        Assert.True(sawPitches, "投球数が計上されていない");

        // 完走後、home 先発投手の今日の球数がボックススコアと一致（無交代なら先発1人）。
        while (prog.Advance()) { }
        var result = prog.BuildResult();
        var final = prog.Snapshot();
        // スナップショットは「現投手」1人分。継投があっても、名前でボックススコアの行を引いて比べる。
        var box = result.HomePitching.FirstOrDefault(p => p.Name == final.Home.Pitcher.Name);
        Assert.True(box != null, $"現投手 {final.Home.Pitcher.Name} がボックススコアに無い");
        Assert.True(box!.Pitches > 0, "現投手の球数が0＝比べる中身が無い");
        Assert.Equal(box.Pitches, final.Home.Pitcher.Pitches);
    }

    // Current の対戦アイデンティティ（打順・投手名・左右）が埋まり、スナップショットの攻撃側スロットと整合する。
    [Fact]
    public void Current_CarriesMatchupIdentity_AndAlignsWithSnapshot()
    {
        var prog = NewProg();
        Assert.True(prog.Advance());
        var cur = prog.Current!;

        Assert.InRange(cur.BatterOrder, 1, 9);
        Assert.False(string.IsNullOrEmpty(cur.PitcherName));

        var snap = prog.Snapshot();
        Assert.Equal(cur.IsTop, snap.OffenseIsTop);
        Assert.Equal(cur.BatterOrder, snap.CurrentBatterOrder);

        // 攻撃側列の該当打順スロットが、まさに今打った打者。
        var offense = cur.IsTop ? snap.Away.Lineup : snap.Home.Lineup;
        Assert.Equal(cur.BatterName, offense[cur.BatterOrder - 1].Name);
    }

    // 代打を送ると、スナップショットの該当スロットが代打選手へ入れ替わり、退いた選手は打順から消える。
    [Fact]
    public void PinchHit_SwapsSlot()
    {
        // 代打の打順が回る前に試合が終わる種もある＝回るまで種を替える（試合の並びは係数の変更で動く）。
        for (ulong seed = 2; seed <= 20; seed++) if (PinchHitSwaps(NewPinchHitProg(seed))) return;
        Assert.Fail("代打が打席に立つ試合が見つからない");
    }

    /// <summary>7回に代打を送り、打席に立ったら打順の枠が入れ替わったことを確かめて true。打席が回る前に試合が終わったら false。</summary>
    private static bool PinchHitSwaps(MatchProgression prog)
    {
        while (prog.Advance() && prog.Current!.Inning < 7) { }
        if (prog.IsFinished) return false;

        // 代打前: 該当打順スロットの元選手名を控えておく。
        var before = prog.Snapshot();

        // 控えは1本の名簿（issue #381）＝添字は名簿順。代打要員の位置を名前で引いてから指名する
        // （0番は投手枠に置かれた控えなので、旧「ベンチの0番」とは別人になる）。
        var reserveIdx = prog.SubstitutionOptions(teamIsAway: false)!.Reserves
            .Select((p, i) => (p, i)).First(x => x.p.Name == PinchHitterName).i;
        Assert.True(prog.PinchHitUpcoming(offenseIsAway: false, benchIndex: reserveIdx), "代打を送れなかった");

        // 代打が実際に打席に立つまで進める。
        var appeared = false;
        while (prog.Advance())
        {
            if (prog.Current!.BatterName == PinchHitterName) { appeared = true; break; }
        }
        if (!appeared) return false;

        var after = prog.Snapshot();
        var slot = after.Home.Lineup.FirstOrDefault(s => s.Name == PinchHitterName);
        Assert.NotNull(slot);
        // 代打前に同じ打順スロットにいた選手が、代打と入れ替わっている。
        var slotIndex = after.Home.Lineup.ToList().IndexOf(slot!);
        var replaced = before.Home.Lineup[slotIndex].Name;
        Assert.NotEqual(PinchHitterName, replaced); // 代打前には居なかった
        // 退いた選手は打順に残っていない。
        Assert.DoesNotContain(after.Home.Lineup, s => s.Name == replaced);
        return true;
    }

    // 設計書16 §4-2 LineScorePanel の観測データ。完走後のラインスコアがボックススコアと一致すること
    // （UI側で回別得点を組み立てさせない＝数値はエンジン集計から引く、の担保）。
    [Fact]
    public void Snapshot_LineScoreMatchesResult()
    {
        var prog = NewProg();
        while (prog.Advance()) { }
        var result = prog.BuildResult();
        var snap = prog.Snapshot();

        Assert.Equal(result.AwayName, snap.AwayLine.Name);
        Assert.Equal(result.HomeName, snap.HomeLine.Name);
        Assert.Equal(result.AwayRuns, snap.AwayLine.Runs);
        Assert.Equal(result.HomeRuns, snap.HomeLine.Runs);
        Assert.Equal(result.AwayHits, snap.AwayLine.Hits);
        Assert.Equal(result.HomeHits, snap.HomeLine.Hits);
        Assert.Equal(result.AwayErrors, snap.AwayLine.Errors);
        Assert.Equal(result.HomeErrors, snap.HomeLine.Errors);
        Assert.Equal(result.AwayLineScore, snap.AwayLine.InningRuns);
        Assert.Equal(result.HomeLineScore, snap.HomeLine.InningRuns);

        // 試合終了後は進行中の半回が無いので、回別得点の合計＝総得点（PendingRuns は 0）。
        Assert.Equal(0, snap.AwayLine.PendingRuns);
        Assert.Equal(0, snap.HomeLine.PendingRuns);
        Assert.Equal(result.AwayRuns, snap.AwayLine.InningRuns.Sum());
    }

    // 試合中は「確定した半回の得点（InningRuns）＋進行中の半回の得点（PendingRuns）＝総得点 R」が常に成り立つ。
    // 進行中の半回はまだ InningRuns に載らないので、この不変式が破れると掲示板の合計が狂う。
    [Fact]
    public void Snapshot_LineScoreSplitsPendingHalfInning()
    {
        var prog = NewProg();
        var checkedMidGame = 0;

        while (prog.Advance())
        {
            var snap = prog.Snapshot();
            Assert.Equal(snap.AwayLine.Runs, snap.AwayLine.InningRuns.Sum() + snap.AwayLine.PendingRuns);
            Assert.Equal(snap.HomeLine.Runs, snap.HomeLine.InningRuns.Sum() + snap.HomeLine.PendingRuns);

            // 守備側に進行中の半回は無い（＝PendingRuns は必ず0）。
            if (snap.OffenseIsTop) Assert.Equal(0, snap.HomeLine.PendingRuns);
            else Assert.Equal(0, snap.AwayLine.PendingRuns);

            checkedMidGame++;
        }

        Assert.True(checkedMidGame > 20, $"試合中の検証回数が少なすぎる: {checkedMidGame}");
    }

    // ===== issue #397: 対決ビューの球数が打者交代までまとめて据え置かれる問題の受け入れ =====
    // engine の球数集計（TeamState.AddPitches）は打席確定時にまとめて加算されるので、対決ビューは
    // MatchLiveSnapshot が持つ「進行中の打席で既に投げた球数」（LivePitcherToday.PendingPitches）を
    // 別枠で足し込んで連続に見せる（LiveLineScore の InningRuns/PendingRuns と同型）。

    // 1球ごとの采配窓を進めるたびに、守備側投手の PendingPitches が「これから投げる球の1つ前まで」
    // （PitchNumberInPa-1）と厳密に一致する＝据え置きが解消され1球ずつ増える。
    [Fact]
    public void Snapshot_PendingPitches_IncreasesPitchByPitch_WithinPa()
    {
        var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 43UL);

        var windows = 0;
        var sawPendingIncrease = false;
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r != AdvancePitchResult.Pitch) continue; // 打席確定の瞬間は別テストで検証する

            var atBat = prog.CurrentAtBat!;
            var snap = prog.Snapshot();
            var defender = atBat.IsTop ? snap.Home.Pitcher : snap.Away.Pitcher;
            var attacker = atBat.IsTop ? snap.Away.Pitcher : snap.Home.Pitcher;

            // 攻撃側チームの現投手は今投げていない＝進行中ぶんは常に0。
            Assert.Equal(0, attacker.PendingPitches);
            Assert.Equal(atBat.PitchNumberInPa - 1, defender.PendingPitches);
            if (defender.PendingPitches > 0) sawPendingIncrease = true;

            windows++;
        }

        Assert.True(windows > 100, $"検査した窓が少なすぎる（{windows}）");
        Assert.True(sawPendingIncrease, "進行中の球数が一度も増えなかった（1球で終わる打席ばかりの可能性）");
    }

    // issue #2468: 盗塁死で未決着のまま半回が終わっても、次の半回の先頭打者の窓（PitchNumberInPa==1）では
    // 守備側投手の PendingPitches が0。決定列の鍵 PendingPitchIndex は持ち越す（再生の数え方）＝表示だけ切り離す。
    [Fact]
    public void Snapshot_PendingPitches_ZeroAtFirstWindow_AfterHalfEndedByCaughtStealing()
    {
        var start = new KokoSim.Engine.Debugging.ScenarioStart
        {
            Inning = 3, IsTop = true, Outs = 2, OnFirst = true, Balls = 1, Strikes = 1,
        };
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        var seen = 0;
        for (ulong seed = 1; seed <= 80 && seen < 3; seed++)
        {
            var prog = new MatchProgression(SlowTeam("A"), SlowTeam("H"), ctx, seed, start);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
            // 盗塁死で3アウト＝打席は未決着のまま裏へ。次の窓まで進める。
            var r = AdvancePitchResult.Pitch;
            while (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true }) r = prog.AdvancePitch();
            if (r != AdvancePitchResult.Pitch || prog.CurrentAtBat is not { IsTop: false } bottom) continue;
            if (bottom.PitchNumberInPa != 1 || prog.PendingPitchIndex <= 0) continue; // 持ち越しが起きた場合だけ検査
            seen++;
            Assert.Equal(0, prog.Snapshot().Away.Pitcher.PendingPitches);
            Assert.Equal(0, prog.Snapshot().Home.Pitcher.PendingPitches);
            // 能力ビューア側（TodayPitchingOf）も同じ値
            var cur = prog.SubstitutionOptions(true).CurrentPitcher;
            Assert.Equal(prog.Snapshot().Away.Pitcher.Pitches, prog.TodayPitchingOf(true, cur)?.Pitches ?? 0);
            // 次の球でも先頭打者の窓の数え方（1球目を投げた後の2球目＝1）に戻る
            if (prog.AdvancePitch() == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: false } b2 && b2.PitchNumberInPa == 2)
                Assert.Equal(1, prog.Snapshot().Away.Pitcher.PendingPitches);
        }
        Assert.True(seen > 0, "盗塁死で半回が終わり、持ち越しが起きた試合が無い（シナリオを見直す）");
    }

    private static Team SlowTeam(string name)
    {
        Player Pos(FieldPosition pos) => new()
        {
            Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
            Speed = 20, Steal = 20, ArmStrength = 80, Fielding = 50, Catching = 50,
        };
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    // issue #2468: 試合が終わったら PendingPitches は0＝終わった後の Pitches＋PendingPitches は BuildResult の球数と一致する
    // （打席の途中のサヨナラ＝暴投などで最後の球だけ二重に足されない）。
    [Fact]
    public void Snapshot_AfterFinish_PendingZero_AndPitchesMatchBuildResult()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true),
                Team("H", withSourceIds: true, withBench: true),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed);
            while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }

            var snap = prog.Snapshot();
            Assert.Equal(0, snap.Away.Pitcher.PendingPitches);
            Assert.Equal(0, snap.Home.Pitcher.PendingPitches);
            var result = prog.BuildResult();
            var awayLast = result.AwayPitching.Last(l => l.Name == snap.Away.Pitcher.Name);
            var homeLast = result.HomePitching.Last(l => l.Name == snap.Home.Pitcher.Name);
            Assert.Equal(awayLast.Pitches, snap.Away.Pitcher.Pitches + snap.Away.Pitcher.PendingPitches);
            Assert.Equal(homeLast.Pitches, snap.Home.Pitcher.Pitches + snap.Home.Pitcher.PendingPitches);
        }
    }

    // 打席が確定した瞬間、進行中ぶん（PendingPitches）は0へ戻り、確定球数（Pitches）は
    // 「確定前の球数＋直前まで見えていた進行中ぶん＋最後の1球」に一致する＝二重計上も取りこぼしも無い。
    // 打席の直後に継投が挟まった場合は新投手の確定球数が0から始まることも併せて確認する。
    [Fact]
    public void Snapshot_PendingPitches_ResolveIntoConfirmedPitches_OnPaConfirm_NoDoubleCounting()
    {
        var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 43UL);

        var checkedSamePitcher = 0;
        var checkedReliefReset = 0;
        var havePendingSample = false;
        var lastPendingBeforeConfirm = 0;
        var lastConfirmedPitches = 0;
        var lastDefenseWasHome = false;
        var lastPitcherName = "";

        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;

            if (r == AdvancePitchResult.Pitch)
            {
                var atBat = prog.CurrentAtBat!;
                var snap = prog.Snapshot();
                var defender = atBat.IsTop ? snap.Home.Pitcher : snap.Away.Pitcher;
                lastPendingBeforeConfirm = defender.PendingPitches;
                lastConfirmedPitches = defender.Pitches;
                lastDefenseWasHome = atBat.IsTop;
                lastPitcherName = defender.Name;
                havePendingSample = true;
                continue;
            }

            // AdvancePitchResult.PlateAppearance: 直前の窓で見ていた守備側の投手について検証する。
            if (havePendingSample)
            {
                var confirmedSnap = prog.Snapshot();
                var confirmedDefender = lastDefenseWasHome ? confirmedSnap.Home.Pitcher : confirmedSnap.Away.Pitcher;
                Assert.Equal(0, confirmedDefender.PendingPitches);

                if (confirmedDefender.Name == lastPitcherName)
                {
                    Assert.Equal(lastConfirmedPitches + lastPendingBeforeConfirm + 1, confirmedDefender.Pitches);
                    checkedSamePitcher++;
                }
                else
                {
                    // 打席確定の直後に継投＝新投手の確定球数は0から（旧投手の進行中ぶんは引き継がない）。
                    Assert.Equal(0, confirmedDefender.Pitches);
                    checkedReliefReset++;
                }
            }
            havePendingSample = false;
        }

        Assert.True(checkedSamePitcher > 20, $"検査した打席確定（継投なし）が少なすぎる（{checkedSamePitcher}）");
    }

    // 打席境界で投手交代を指名すると、新投手は次の1球目の窓から進行中ぶり・確定球数とも0で始まる
    // （旧投手の球数を引き継がない）。
    [Fact]
    public void Snapshot_PendingPitches_StartsAtZero_ForNewPitcherAfterChange()
    {
        var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 43UL);

        SubstitutionOptions? opt = null;
        while (prog.Advance())
        {
            opt = prog.SubstitutionOptions(teamIsAway: false);
            if (opt.CanChangePitcher) break;
        }
        Assert.NotNull(opt);
        Assert.True(opt!.CanChangePitcher, "継投候補が見つからない（シード調整が必要）");
        var reliever = opt.Reserves.First(p => p.Position == FieldPosition.Pitcher);
        Assert.True(prog.ChangePitcher(teamIsAway: false, reliever));

        var r = prog.AdvancePitch();
        Assert.Equal(AdvancePitchResult.Pitch, r);
        var snap = prog.Snapshot();
        Assert.Equal(reliever.Name, snap.Home.Pitcher.Name);
        Assert.Equal(0, snap.Home.Pitcher.PendingPitches);
        Assert.Equal(0, snap.Home.Pitcher.Pitches);
    }

    // issue #2957: 打席の途中で継投すると、その打席でそこまでに投げた球数は前の投手に付き、新投手は0球から始まる。
    // 打席の後も前の投手は実際に投げた数・新投手は残りだけになる。
    [Fact]
    public void MidPaRelief_PitchesBeforeChangeBelongToOutgoingPitcher()
    {
        var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 43UL);

        // 表の守備＝ホームの投手。3球投げて未決着の窓まで進める。
        AdvancePitchResult r;
        do
        {
            r = prog.AdvancePitch();
        } while (r != AdvancePitchResult.Finished
            && !(r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true, PitchNumberInPa: >= 4 }));
        Assert.Equal(AdvancePitchResult.Pitch, r);

        var before = prog.Snapshot().Home.Pitcher;
        var thrown = prog.CurrentAtBat!.PitchNumberInPa - 1;
        Assert.Equal(thrown, before.PendingPitches);
        var outgoing = prog.SubstitutionOptions(teamIsAway: false).CurrentPitcher;
        var reliever = prog.SubstitutionOptions(teamIsAway: false).Reserves.First(p => p.Position == FieldPosition.Pitcher);
        Assert.True(prog.ChangePitcher(teamIsAway: false, reliever));

        var after = prog.Snapshot().Home.Pitcher;
        Assert.Equal(reliever.Name, after.Name);
        Assert.Equal(0, after.PendingPitches);
        Assert.Equal(0, after.Pitches);
        // 前の投手には確定済みの球数として付いている
        Assert.Equal(before.Pitches + thrown, prog.TodayPitchingOf(teamIsAway: false, outgoing)!.Pitches);

        // 打席が終わるまで進める。前の投手は交代までの球数のまま・新投手は残りの球ちょうど。
        // 打席の総球数は確定した打席の記録（PlayLog）の最後の1行から取る。
        var plateAppearancesBefore = prog.PlayLog.Count;
        AdvancePitchResult next;
        do
        {
            next = prog.AdvancePitch();
        } while (next == AdvancePitchResult.Pitch);
        Assert.Equal(AdvancePitchResult.PlateAppearance, next);
        Assert.Equal(plateAppearancesBefore + 1, prog.PlayLog.Count);
        var paPitches = prog.PlayLog[^1].Pitches;
        Assert.True(paPitches > thrown, "交代の後も1球以上投げて決着するはず");
        var oldLine = prog.TodayPitchingOf(teamIsAway: false, outgoing)!;
        Assert.Equal(before.Pitches + thrown, oldLine.Pitches);
        var newLine = prog.TodayPitchingOf(teamIsAway: false, reliever);
        Assert.Equal(paPitches - thrown, newLine?.Pitches ?? 0);
    }

    // 打席の途中で継投した試合を最後まで進めると、両投手の球数の合計が試合の総投球数（守る側ぶん）と合う。
    [Fact]
    public void MidPaRelief_PitchesAcrossBothPitchersSumToGameTotal()
    {
        var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true),
            Team("H", withSourceIds: true, withBench: true),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 43UL);
        AdvancePitchResult r;
        do
        {
            r = prog.AdvancePitch();
        } while (r != AdvancePitchResult.Finished
            && !(r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true, PitchNumberInPa: >= 4 }));
        Assert.Equal(AdvancePitchResult.Pitch, r);
        var reliever = prog.SubstitutionOptions(teamIsAway: false).Reserves.First(p => p.Position == FieldPosition.Pitcher);
        Assert.True(prog.ChangePitcher(teamIsAway: false, reliever));

        while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
        var result = prog.BuildResult();
        // 両チームの投手の球数の合計 ＝ 試合の総投球数（未決着で終わった打席の球も含む）
        var sum = result.HomePitching.Sum(l => l.Pitches) + result.AwayPitching.Sum(l => l.Pitches);
        Assert.Equal(result.TotalPitches, sum);
        Assert.Contains(result.HomePitching, l => l.Name == reliever.Name);
    }

    // ===== issue #407: 対決ビューの投手HUDに与四死球を出す（LivePitcherToday.Walks/HitByPitch）=====
    // 与四球と与死球は別カウントで持つ（表示側で合算する。記録としては正しい形にしておく＝issue本文の要求）。

    // 四球で+1・死球で+1・両方混ざっても取り違えずに合算が合う。他の結果（三振等）は加算しない。
    [Fact]
    public void LivePitcherLine_WalksAndHitByPitch_AccumulateSeparately_AndIgnoreOtherResults()
    {
        var team = Team("A", withSourceIds: false, withBench: false);
        var state = new TeamState(team);
        var pitcher = state.CurrentPitcher;

        state.RecordPitching(pitcher, PlateAppearanceResult.Walk, runs: 0, outs: 0, pitches: 5);
        state.RecordPitching(pitcher, PlateAppearanceResult.HitByPitch, runs: 0, outs: 0, pitches: 1);
        state.RecordPitching(pitcher, PlateAppearanceResult.Walk, runs: 0, outs: 0, pitches: 6);
        state.RecordPitching(pitcher, PlateAppearanceResult.Strikeout, runs: 0, outs: 1, pitches: 3);

        var line = state.LivePitcherLine();
        Assert.Equal(2, line.Walks);
        Assert.Equal(1, line.HitByPitch);
        Assert.Equal(3, line.Walks + line.HitByPitch); // 表示側の合算値（与四死球）
    }

    // 継投で退いた控え投手（LiveReservePitchers）も同じ形で今日の与四死球を持つ。
    [Fact]
    public void LiveReservePitchers_CarriesWalksAndHitByPitch_ForPitcherWhoAlreadyAppeared()
    {
        var team = Team("A", withSourceIds: false, withBench: false);
        var state = new TeamState(team);
        var reservePitcher = team.Reserves.Single(p => p.Position == FieldPosition.Pitcher);

        state.RecordPitching(reservePitcher, PlateAppearanceResult.HitByPitch, runs: 0, outs: 0, pitches: 1);
        state.RecordPitching(reservePitcher, PlateAppearanceResult.HitByPitch, runs: 0, outs: 0, pitches: 1);
        state.RecordPitching(reservePitcher, PlateAppearanceResult.Walk, runs: 0, outs: 0, pitches: 4);

        var line = state.LiveReservePitchers().Single(p => p.Name == reservePitcher.Name);
        Assert.Equal(1, line.Walks);
        Assert.Equal(2, line.HitByPitch);
    }

    // フルゲーム完走後、現投手（継投なしなら先発＝スナップショットの現投手）の与四死球がボックススコア
    // （PitchingLine.Walks/HitBatters）と一致する（不変条件: 数値はエンジン集計から引く）。
    [Fact]
    public void Snapshot_PitcherWalksAndHitByPitch_MatchBoxScore_WhenNoPitchingChange()
    {
        var prog = NewProg();
        while (prog.Advance()) { }
        var result = prog.BuildResult();
        var final = prog.Snapshot();

        // 継投があっても、現投手の名前でボックススコアの行を引いて比べる。
        var box = result.HomePitching.FirstOrDefault(p => p.Name == final.Home.Pitcher.Name);
        Assert.True(box != null, $"現投手 {final.Home.Pitcher.Name} がボックススコアに無い");
        Assert.True(box!.BattersFaced > 0, "現投手が1人も打者と対戦していない＝比べる中身が無い");
        Assert.Equal(box.Walks, final.Home.Pitcher.Walks);
        Assert.Equal(box.HitBatters, final.Home.Pitcher.HitByPitch);
    }

    // タイムのポップアップが投手の左右打を出す（DH制では投手が打順に居ない＝打順の行から引けない）。
    [Fact]
    public void LivePitcherLine_And_ReservePitchers_CarryBats()
    {
        var team = Team("A", withSourceIds: false, withBench: false);
        var state = new TeamState(team);
        Assert.Equal(state.CurrentPitcher.Bats, state.LivePitcherLine().Bats);
        var reservePitcher = team.Reserves.Single(p => p.Position == FieldPosition.Pitcher);
        Assert.Equal(reservePitcher.Bats,
            state.LiveReservePitchers().Single(p => p.Name == reservePitcher.Name).Bats);
    }

    // ===== issue #449: 対決ビューHUDの防御率ライブ更新（LivePitcherToday.EarnedRuns）=====
    // TeamState の個人成績集計（_pit accumulator）は issue #69 から自責点を追跡済み。ここでは
    // ライブ観戦スナップショットへ正しく配管されることだけを確認する（失点=Runsと自責点=EarnedRunsを
    // 取り違えない・失策絡みの失点は自責から除外される）。

    // 失策絡みの失点（unearnedRuns）は Runs には入るが EarnedRuns からは除外される。
    [Fact]
    public void LivePitcherLine_EarnedRuns_ExcludesUnearnedRuns_FromRecordPitching()
    {
        var team = Team("A", withSourceIds: false, withBench: false);
        var state = new TeamState(team);
        var pitcher = state.CurrentPitcher;

        state.RecordPitching(pitcher, PlateAppearanceResult.Single, runs: 2, outs: 0, pitches: 4, unearnedRuns: 1);
        state.RecordPitching(pitcher, PlateAppearanceResult.Strikeout, runs: 0, outs: 1, pitches: 3);

        var line = state.LivePitcherLine();
        Assert.Equal(2, line.Runs);
        Assert.Equal(1, line.EarnedRuns); // 2失点のうち1つは失策絡み＝自責から除外
    }

    // 継投で退いた控え投手（LiveReservePitchers）も同じ形で今日の自責点を持つ。
    [Fact]
    public void LiveReservePitchers_CarriesEarnedRuns_ForPitcherWhoAlreadyAppeared()
    {
        var team = Team("A", withSourceIds: false, withBench: false);
        var state = new TeamState(team);
        var reservePitcher = team.Reserves.Single(p => p.Position == FieldPosition.Pitcher);

        state.RecordPitching(reservePitcher, PlateAppearanceResult.HomeRun, runs: 1, outs: 0, pitches: 1);

        var line = state.LiveReservePitchers().Single(p => p.Name == reservePitcher.Name);
        Assert.Equal(1, line.EarnedRuns);
    }

    // フルゲーム完走後、現投手の今日の自責点がボックススコア（PitchingLine.EarnedRuns）と一致する
    // （不変条件: 数値はエンジン集計から引く）。
    [Fact]
    public void Snapshot_PitcherEarnedRuns_MatchBoxScore_WhenNoPitchingChange()
    {
        var prog = NewProg();
        while (prog.Advance()) { }
        var result = prog.BuildResult();
        var final = prog.Snapshot();

        var box = result.HomePitching.FirstOrDefault(p => p.Name == final.Home.Pitcher.Name);
        Assert.True(box != null, $"現投手 {final.Home.Pitcher.Name} がボックススコアに無い");
        Assert.True(box!.BattersFaced > 0, "現投手が1人も打者と対戦していない＝比べる中身が無い");
        Assert.Equal(box.EarnedRuns, final.Home.Pitcher.EarnedRuns);
    }

    /// <summary>
    /// 打順の各枠は選手の投げる手を運ぶ（issue #795: 3D守備ビューが左投げの野手を鏡に映して描く材料）。
    /// 控えの一覧も同じ。観測データ＝試合結果に影響しない。
    /// </summary>
    [Fact]
    public void LineupSlots_CarryTheThrowingHand()
    {
        var home = Team("H", withSourceIds: true, withBench: true);
        // 一塁手と左翼手を左投げにする（並びは Team() と同じ: 2番＝一塁、6番＝左翼）
        var order = home.BattingOrder.ToList();
        order[1] = order[1] with { Throws = Handedness.Left };
        order[5] = order[5] with { Throws = Handedness.Left };
        home = home with { BattingOrder = order };
        var prog = new MatchProgression(Team("A", withSourceIds: false, withBench: true), home,
            new GameContext(), 43UL);

        var lineup = prog.Snapshot().Home.Lineup;
        var lefties = lineup.Where(s => s.Throws == Handedness.Left).Select(s => s.Position).ToList();
        Assert.Equal(new[] { FieldPosition.FirstBase, FieldPosition.LeftField }, lefties);
        Assert.All(prog.Snapshot().Home.Reserves, r => Assert.Equal(Handedness.Right, r.Throws));
    }
}
