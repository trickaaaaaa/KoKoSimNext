using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// A-6: 球数制限の実適用（設計書05 §1.3, 現代ルール）。ModernRules.EffectiveWeeklyPitchLimit を
/// GameContext.WeeklyPitchLimit に流し込み、週の持ち越し球数＋当試合の球数が上限に達した投手を継投へ回す。
/// 既定（上限なし）では従来の継投挙動・統計帯を一切変えないことを合わせて検証する。
/// </summary>
public sealed class PitchLimitTests
{
    private static (Team Away, Team Home, Player HomeStarter) Teams(ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var away = StrengthTeamFactory.Create(52, "A", rng);
        var home = StrengthTeamFactory.Create(52, "B", rng);
        return (away, home, home.BattingOrder[home.PitcherSlot]);
    }

    [Fact]
    public void PitchLimit_WithHighWeeklyCarry_ForcesEarlyRelief()
    {
        var (away, home, starter) = Teams(5);
        // 先発は今週すでに480球を投げている。上限500 → 当試合は20球前後で継投へ。
        var prior = new Dictionary<Player, int> { [starter] = 480 };
        var limited = GameEngine.Play(away, home, new GameContext { WeeklyPitchLimit = 500 }, new Xoshiro256Random(9),
            homePriorWeekPitches: prior);
        var free = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9));

        // 先発は上限で早々に降板（残り20球ぶんだけ）＝ 上限なしの完投級より大幅に少ない。
        Assert.True(limited.HomePitching[0].Pitches < 45,
            $"上限で降板した先発の球数が多すぎる: {limited.HomePitching[0].Pitches}");
        Assert.True(free.HomePitching[0].Pitches > limited.HomePitching[0].Pitches + 30,
            $"上限なしの先発({free.HomePitching[0].Pitches})が上限あり({limited.HomePitching[0].Pitches})より十分多くない");
        Assert.True(limited.HomePitching.Count >= 2, "継投が発生していない（先発のみ）");
    }

    /// <summary>
    /// 守備から回った投手（中堅で先発→登板）でも、持ち越し＋当日ぶんの合計で上限を数える（issue #2475）。
    /// 登板で選手は守備位置を書き換えた別の実体になるが、辞書は元の実体で引く。
    /// </summary>
    [Fact]
    public void WeeklyPitches_CountForFielderTurnedPitcher()
    {
        Player F(string n, FieldPosition pos, PitcherAttributes? arm = null)
            => arm is null ? new Player { Name = n, Position = pos } : new Player { Name = n, Position = pos, Pitching = arm };
        var cf = F("中", FieldPosition.CenterField, new PitcherAttributes { MaxVelocityKmh = 140, Control = 60, StaminaPitches = 60, PitchRank = 55 });
        var order = new List<Player>
        {
            F("捕", FieldPosition.Catcher), F("一", FieldPosition.FirstBase), F("二", FieldPosition.SecondBase),
            F("三", FieldPosition.ThirdBase), F("遊", FieldPosition.Shortstop), F("左", FieldPosition.LeftField),
            cf, F("右", FieldPosition.RightField),
            F("先発", FieldPosition.Pitcher, new PitcherAttributes { MaxVelocityKmh = 145, Control = 60, StaminaPitches = 60, PitchRank = 55 }),
        };
        var team = new Team { Name = "T", BattingOrder = order, PitcherSlot = 8 };
        var st = new TeamState(team);
        st.SetWeeklyPitchBudget(500, new Dictionary<Player, int> { [cf] = 490 });
        st.NoteInning(5);
        Assert.True(st.RelieveWith(st.CurrentLineup.First(p => p.Name == "中"), null, allowBenchBackfill: false));
        Assert.Equal("中", st.CurrentPitcher.Name);
        Assert.Equal(490, st.PriorWeekPitchesOf(st.CurrentPitcher));
        Assert.False(st.CurrentPitcherAtWeeklyLimit());
        st.RecordPitching(st.CurrentPitcher, KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Strikeout, 0, 1, 30);
        Assert.Equal(520, st.WeeklyPitchesFor(st.CurrentPitcher));
        Assert.True(st.CurrentPitcherAtWeeklyLimit());
    }

    private static Player Pit(string n, int vel) => new()
    {
        Name = n, Position = FieldPosition.Pitcher,
        Pitching = new PitcherAttributes { MaxVelocityKmh = vel, Control = 60, StaminaPitches = 60, PitchRank = 55 },
    };

    /// <summary>控えは投手E（最良）と投手Fの2人。<paramref name="dh"/>＝DH制（投手は打順外）。</summary>
    private static Team ReserveTeam(string prefix, bool dh = false)
    {
        Player Fld(string n, FieldPosition pos) => new() { Name = prefix + n, Position = pos };
        var starter = Pit(prefix + "先発", 140);
        var order = new List<Player>
        {
            Fld("捕", FieldPosition.Catcher), Fld("一", FieldPosition.FirstBase), Fld("二", FieldPosition.SecondBase),
            Fld("三", FieldPosition.ThirdBase), Fld("遊", FieldPosition.Shortstop), Fld("左", FieldPosition.LeftField),
            Fld("中", FieldPosition.CenterField), Fld("右", FieldPosition.RightField),
            dh ? Fld("指", FieldPosition.DesignatedHitter) : starter,
        };
        var team = new Team
        {
            Name = "T" + prefix, BattingOrder = order, PitcherSlot = 8,
            Reserves = new List<Player> { Pit(prefix + "E", 150), Pit(prefix + "F", 130) },
        };
        return dh ? team with { DhSlot = 8, StartingPitcher = starter } : team;
    }

    private static (TeamState St, Player E, Player F) ReserveSetup(int eCarry, int fCarry, int limit = 500)
    {
        var team = ReserveTeam("");
        var e = team.Reserves[0]; var f = team.Reserves[1];
        var st = new TeamState(team);
        st.SetWeeklyPitchBudget(limit, new Dictionary<Player, int> { [e] = eCarry, [f] = fCarry });
        return (st, e, f);
    }

    [Fact]
    public void AiReliefCandidates_SkipPitcherAtWeeklyLimit()
    {
        var (st, _, _) = ReserveSetup(500, 0);
        var names = st.ReliefCandidatesForAi(new FatigueCoefficients(), 7).Select(p => p.Name).ToList();
        Assert.DoesNotContain("E", names);
        Assert.Contains("F", names);
    }

    [Fact]
    public void AiReliefCandidates_FallBackWhenEveryoneAtLimit()
    {
        var (st, _, _) = ReserveSetup(500, 500);
        // 控えが全員上限でも、候補は空にならない（余裕のある在場の野手が残る）
        Assert.NotEmpty(st.ReliefCandidatesForAi(new FatigueCoefficients(), 7));
    }

    [Fact]
    public void Game_WhenEveryPitcherAtLimit_StillFinishes()
    {
        var (away, home, _) = Teams(5);
        var prior = new Dictionary<Player, int>();
        foreach (var p in home.BattingOrder.Concat(home.Reserves)) prior[p] = 500;
        var r = GameEngine.Play(away, home, new GameContext { WeeklyPitchLimit = 500 }, new Xoshiro256Random(9),
            homePriorWeekPitches: prior);
        Assert.True(r.TotalPitches > 0);
    }

    [Fact]
    public void TryChangePitcher_SkipsReserveAtWeeklyLimit_AndFallsBackWhenAllSpent()
    {
        var (st, _, _) = ReserveSetup(500, 0);
        Assert.True(st.TryChangePitcher());
        Assert.Equal("F", st.CurrentPitcher.Name);

        var (st2, _, _) = ReserveSetup(500, 500);
        Assert.True(st2.TryChangePitcher());   // 全員上限でも試合は止めない
    }

    /// <summary>AI の継投（<see cref="AiTacticsBrain"/>）は、最良の控えEが上限に達していれば次点から選ぶ。</summary>
    [Fact]
    public void AiGame_NeverSendsTheBestReserveAtLimit()
    {
        int AppearancesOfE(int limit)
        {
            var n = 0;
            for (var seed = 1UL; seed <= 12; seed++)
            {
                var home = ReserveTeam("H") with { Tactics = new AiTacticsBrain(new AiProfile(60, 4, SchoolStyle.Standard)) };
                var r = GameEngine.Play(ReserveTeam("A"), home, new GameContext { WeeklyPitchLimit = limit }, new Xoshiro256Random(seed),
                    homePriorWeekPitches: new Dictionary<Player, int> { [home.Reserves[0]] = 500 });
                Assert.True(r.HomePitching.Count >= 2 || limit == int.MaxValue, $"seed {seed}: 継投が起きていない");
                n += r.HomePitching.Count(p => p.Name == "HE");
            }
            return n;
        }

        Assert.Equal(0, AppearancesOfE(500));
        Assert.True(AppearancesOfE(int.MaxValue) > 0, "上限なしでもEが投げない＝検査が空振り");
    }

    // ===== 手動の継投（交代パネルが通る MatchProgression の経路）。上限に達した選手は投手に選べない =====

    private const int Limit = 500;

    /// <summary>後攻が自校（1回表を守っている・自動継投なし）。<paramref name="spent"/> の選手だけ週の球数が上限。</summary>
    private static MatchProgression LiveOwnDefense(System.Func<Player, bool> spent, bool dh = false, int limit = Limit)
    {
        var own = ReserveTeam("H", dh);
        var prior = own.BattingOrder.Concat(own.Reserves).Where(spent).ToDictionary(p => p, _ => Limit);
        var prog = new MatchProgression(ReserveTeam("A"), own,
            new GameContext { WeeklyPitchLimit = limit, PlayerControlsPitcherChanges = true, CapturePitches = true },
            new Xoshiro256Random(7UL), homePriorWeekPitches: prior);
        Assert.True(prog.Advance());
        return prog;
    }

    private static Player Candidate(MatchProgression prog, string name)
        => prog.SubstitutionOptions(teamIsAway: false).ReliefCandidates.Single(p => p.Name == name);

    public static IEnumerable<object[]> ManualPaths() => new[]
    {
        new object[] { "Relieve" }, new object[] { "ChangePitcher" }, new object[] { "Convert" }, new object[] { "Swap" },
    };

    private static bool Nominate(MatchProgression prog, string path, string reserve, string fielder) => path switch
    {
        "Relieve" => prog.Relieve(false, Candidate(prog, reserve)),
        "ChangePitcher" => prog.ChangePitcher(false, Candidate(prog, reserve)),
        "Convert" => prog.ConvertPitcherAndRelieve(false, FieldPosition.LeftField, Candidate(prog, reserve)),
        _ => prog.SwapPitcherWithFielder(false, Candidate(prog, fielder)),
    };

    [Theory]
    [MemberData(nameof(ManualPaths))]
    public void ManualRelief_RefusesAnyoneAtLimit_AndChangesNothing(string path)
    {
        // 控えEと、守備に就いている中堅手が上限。
        var prog = LiveOwnDefense(p => p.Name is "HE" or "H中");
        Assert.False(prog.MayNominateAsPitcher(false, Candidate(prog, "HE")));
        Assert.False(prog.MayNominateAsPitcher(false, Candidate(prog, "H中")));

        Assert.False(Nominate(prog, path, reserve: "HE", fielder: "H中"));

        var after = prog.SubstitutionOptions(false);
        Assert.Equal("H先発", after.CurrentPitcher.Name);
        Assert.Contains(after.Reserves, p => p.Name == "HE");   // 1球も投げないまま退場しない
        Assert.Empty(prog.PitchingChanges);
        Assert.Empty(prog.Save().Decisions);

        // 余裕のある選手は、同じ操作でそのまま替えられる。
        Assert.True(prog.MayNominateAsPitcher(false, Candidate(prog, "HF")));
        Assert.True(Nominate(prog, path, reserve: "HF", fielder: "H左"));
        Assert.Equal(path == "Swap" ? "H左" : "HF", prog.SubstitutionOptions(false).CurrentPitcher.Name);
        Assert.False(prog.PendingForcedPitcherChange);
        Assert.True(prog.Advance());
    }

    /// <summary>
    /// issue #2518: 「この打席で試合が終わったか」の述語は Steps の実際の終わりと一致する
    /// （サヨナラ・9回裏3アウト・コールド・延長上限・後攻リードで裏を省く）。
    /// </summary>
    [Fact]
    public void IsGameOverAfterPlate_MatchesWhereStepsActuallyEnds()
    {
        var ended = 0;
        var kinds = new HashSet<string>();
        const ulong seeds = 180;   // 60→180（issue #3434 で延長上限の引き分けが60シードに出なくなった）
        for (var seed = 1UL; seed <= seeds; seed++)
        foreach (var mercy in new[] { false, true })
        {
            // 延長上限の引き分けを通すため、上限10回の試合も混ぜる（9 だと bottom3Out に入る）。
            var ctx = new GameContext { MercyRuleEnabled = mercy, MaxInnings = seed % 2 == 0 ? 10 : 12 };
            var p = GameEngine.NewProgress(ReserveTeam("A"), ReserveTeam("H"), ctx, new Xoshiro256Random(seed));
            using var e = GameEngine.Steps(p).GetEnumerator();
            var lastPa = false;
            var predicted = false;
            var midPlateAppearance = false;
            while (e.MoveNext())
            {
                midPlateAppearance = e.Current.Kind == GameStepKind.Pitch;
                if (e.Current.Kind != GameStepKind.PlateAppearance) continue;
                Assert.False(predicted, $"seed {seed} mercy {mercy}: 終わると言った後に打席が出た");
                lastPa = true;
                predicted = GameEngine.IsGameOverAfterPlate(p);
            }
            Assert.True(lastPa);
            // 打席の途中の球（サヨナラの暴投など）で終わった試合は、その前に確定した打席を「終わり」と答えないのが正しい。
            Assert.True(predicted != midPlateAppearance,
                $"seed {seed} mercy {mercy}: {(midPlateAppearance ? "打席の途中で終わったのに、前の打席を終わりと答えた" : "最後の打席を終わりと答えていない")}");
            // どの終わり方を通ったかを数える（終わり方ごとに1回は通らないと一致を見たことにならない）。
            var homeLeads = p.Home.Runs > p.Away.Runs;
            kinds.Add(p.MercyEnded ? "mercy"
                : p.Inning > ctx.RegulationInnings && p.Home.Runs == p.Away.Runs ? "maxInnings"
                : p.CurrentIsTop && homeLeads ? "skipBottom"
                : homeLeads && p.CurrentOuts < 3 ? "walkoff"
                : "bottom3Out");
            ended++;
        }
        Assert.Equal((int)seeds * 2, ended);
        foreach (var k in new[] { "mercy", "skipBottom", "walkoff", "bottom3Out", "maxInnings" })
            Assert.True(kinds.Contains(k), $"終わり方 {k} が{seeds}シードに出なかった（通ったのは {string.Join(",", kinds)}）");
    }

    /// <summary>
    /// issue #2518: 自校の投手が試合の最後の1球で週の上限に届いても、決着した試合は交代待ちにならず Finished へ進む。
    /// 1回目は上限なしで最後まで回して最後の投手の球数 N を測り、2回目は同じ試合を「持ち越し＝上限−N」で回す
    /// （上限は最後の1球ちょうどで届く＝それまでの試合は変わらない）。サヨナラ／後攻リードで裏を省く・
    /// 裏3アウトの負け・コールドを自校が先攻／後攻の両方で通す。
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DecidedGame_WithOwnPitcherAtLimit_FinishesInsteadOfAwaitingChange(bool ownIsHome, bool mercy)
    {
        var kinds = new HashSet<string>();
        var checkedGames = 0;
        for (var seed = 1UL; seed <= 80; seed++)
        {
            // 球数制限の待ちだけを見る＝怪我の交代待ち（issue #3305）が混ざらないよう、怪我は起こさない。
            var ctx0 = new GameContext { MercyRuleEnabled = mercy, MaxInnings = 12, PlayerControlsPitcherChanges = true, InjuryCatalog = InjuryCatalog.Empty };
            var probe = new MatchProgression(ReserveTeam("A"), ReserveTeam("H"), ctx0, new Xoshiro256Random(seed));
            var free = probe.FinishRemaining();
            var pitching = ownIsHome ? free.HomePitching : free.AwayPitching;
            if (pitching.Count != 1) continue;   // 継投があった試合は「最後の1球で届く」を作れない
            var n = pitching[0].Pitches;

            var away = ReserveTeam("A"); var home = ReserveTeam("H");
            var ownStarter = (ownIsHome ? home : away).BattingOrder[8];
            var prior = new Dictionary<Player, int> { [ownStarter] = Limit - n };
            var ctx = new GameContext
            {
                MercyRuleEnabled = mercy, MaxInnings = 12, PlayerControlsPitcherChanges = true, WeeklyPitchLimit = Limit, InjuryCatalog = InjuryCatalog.Empty,
            };
            var prog = new MatchProgression(away, home, ctx, new Xoshiro256Random(seed),
                awayPriorWeekPitches: ownIsHome ? null : prior, homePriorWeekPitches: ownIsHome ? prior : null);
            var guard = 0;
            AdvancePitchResult r;
            while ((r = prog.AdvancePitch()) != AdvancePitchResult.Finished)
            {
                Assert.True(r != AdvancePitchResult.AwaitingForcedPitcherChange,
                    $"seed {seed} home={ownIsHome} mercy={mercy}: 決着した試合で交代待ちになった");
                Assert.True(++guard < 5000, "進行が終わらない");
            }
            var res = prog.BuildResult();
            Assert.Equal(free.AwayRuns, res.AwayRuns);   // 上限が最後の1球ちょうどなら試合は変わらない
            Assert.Equal(free.HomeRuns, res.HomeRuns);
            kinds.Add(res.MercyEnded ? "mercy" : res.HomeRuns > res.AwayRuns ? "homeWin" : "awayWinOrDraw");
            checkedGames++;
        }
        Assert.True(checkedGames >= 20, $"検査できた試合が少ない: {checkedGames}");
        Assert.Contains("homeWin", kinds);
        Assert.Contains("awayWinOrDraw", kinds);
        if (mercy) Assert.Contains("mercy", kinds);
    }

    /// <summary>issue の手順4: 強制交代の待ちで上限の控えを指名しても登板せず、待ちのまま。余裕のある控えで解ける。</summary>
    [Fact]
    public void ForcedChange_StaysPendingUntilSomeoneWithRoomIsChosen()
    {
        var prog = LiveOwnDefense(p => p.Name is "H先発" or "HE");
        Assert.True(prog.PendingForcedPitcherChange);
        Assert.False(prog.Relieve(false, Candidate(prog, "HE")));
        Assert.True(prog.PendingForcedPitcherChange);
        Assert.Equal("H先発", prog.SubstitutionOptions(false).CurrentPitcher.Name);
        Assert.True(prog.Relieve(false, Candidate(prog, "HF")));
        Assert.False(prog.PendingForcedPitcherChange);
    }

    /// <summary>控えも守備も全員が上限のときだけは、試合を止めないため指名を通す。1人でも余裕があれば通さない。</summary>
    [Theory]
    [MemberData(nameof(ManualPaths))]
    public void ManualRelief_IsAllowedOnlyWhenEveryoneIsAtLimit(string path)
    {
        Assert.True(Nominate(LiveOwnDefense(_ => true), path, reserve: "HE", fielder: "H中"));
        Assert.False(Nominate(LiveOwnDefense(p => p.Name != "H右"), path, reserve: "HE", fielder: "H中"));
        Assert.True(Nominate(LiveOwnDefense(_ => true, limit: int.MaxValue), path, reserve: "HE", fielder: "H中"));   // 上限なし
    }

    [Fact]
    public void DhToMound_RefusesDhAtLimit()
    {
        var spent = LiveOwnDefense(p => p.Name == "H指", dh: true);
        Assert.False(spent.PromoteDhToMound(false));
        Assert.True(spent.SubstitutionOptions(false).UsesDh);
        Assert.Equal("H先発", spent.SubstitutionOptions(false).CurrentPitcher.Name);
        Assert.True(LiveOwnDefense(_ => false, dh: true).PromoteDhToMound(false));
    }

    /// <summary>AI が使う <see cref="TeamState.RelieveWith"/> は上限を見ない（人選の段階で外す）＝AI の試合の経路は変わらない。</summary>
    [Fact]
    public void RelieveWith_ItselfDoesNotJudgeTheLimit()
    {
        var (st, e, _) = ReserveSetup(500, 0);
        Assert.False(st.MayNominateAsPitcher(e));
        Assert.True(st.RelieveWith(e));
        Assert.Equal("E", st.CurrentPitcher.Name);
    }

    [Fact]
    public void NoLimit_PriorPitchesHaveNoEffect_BandUnchanged()
    {
        // 上限なし（既定 int.MaxValue）なら、持ち越し球数を渡しても試合は1ビットも変わらない＝帯保護。
        var (away, home, starter) = Teams(5);
        var prior = new Dictionary<Player, int> { [starter] = 9_999 };
        var baseline = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9));
        var withCarry = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9), homePriorWeekPitches: prior);

        Assert.Equal(baseline.AwayRuns, withCarry.AwayRuns);
        Assert.Equal(baseline.HomeRuns, withCarry.HomeRuns);
        Assert.Equal(baseline.TotalPitches, withCarry.TotalPitches);
        Assert.Equal(baseline.PitcherChanges, withCarry.PitcherChanges);
        Assert.Equal(baseline.HomePitching[0].Pitches, withCarry.HomePitching[0].Pitches);
    }

    [Fact]
    public void PitchLimit_IsDeterministic()
    {
        var (away, home, starter) = Teams(5);
        var prior = new Dictionary<Player, int> { [starter] = 470 };
        var ctx = new GameContext { WeeklyPitchLimit = 500 };
        var a = GameEngine.Play(away, home, ctx, new Xoshiro256Random(3), homePriorWeekPitches: prior);
        var b = GameEngine.Play(away, home, ctx, new Xoshiro256Random(3), homePriorWeekPitches: prior);
        Assert.Equal(a.HomeRuns, b.HomeRuns);
        Assert.Equal(a.AwayRuns, b.AwayRuns);
        Assert.Equal(a.HomePitching[0].Pitches, b.HomePitching[0].Pitches);
        Assert.Equal(a.PitcherChanges, b.PitcherChanges);
    }

    /// <summary>
    /// 持ち越し球数の辞書は<b>チームごとに別</b>（issue: 球数制限の可視化）。相手チームの辞書へ入れた
    /// 持ち越しが自チームの投手に効いてはいけない（Player は値等価の record なので、1本に merge すると
    /// 別校の選手が全属性一致したとき潰れる＝dayForm / PitchRecovery と同じ理由で2本に割った）。
    /// </summary>
    [Fact]
    public void PriorWeekPitches_AreScopedToTheirOwnTeam()
    {
        var (away, home, starter) = Teams(5);
        var prior = new Dictionary<Player, int> { [starter] = 480 };
        var ctx = new GameContext { WeeklyPitchLimit = 500 };

        // home の先発の持ち越しを **away 側の辞書** に入れても、home の継投は一切変わらない。
        var misplaced = GameEngine.Play(away, home, ctx, new Xoshiro256Random(9), awayPriorWeekPitches: prior);
        var baseline = GameEngine.Play(away, home, ctx, new Xoshiro256Random(9));
        Assert.Equal(baseline.HomePitching[0].Pitches, misplaced.HomePitching[0].Pitches);
        Assert.Equal(baseline.PitcherChanges, misplaced.PitcherChanges);

        // 正しい側（home）へ入れたときだけ効く。
        var correct = GameEngine.Play(away, home, ctx, new Xoshiro256Random(9), homePriorWeekPitches: prior);
        Assert.True(correct.HomePitching[0].Pitches < baseline.HomePitching[0].Pitches,
            $"home 側の持ち越しが効いていない: {correct.HomePitching[0].Pitches} vs {baseline.HomePitching[0].Pitches}");
    }

    /// <summary>
    /// HUD が「87 / 118球」「週残N球」を出すための観測値（issue: 球数制限の可視化）。
    /// 持ち越し・上限・実効目安投球数が現投手の LivePitcherToday に載ること。
    /// </summary>
    [Fact]
    public void LivePitcherToday_ExposesWeeklyBudgetAndStaminaTarget()
    {
        var (away, home, starter) = Teams(5);
        var prior = new Dictionary<Player, int> { [starter] = 300 };
        var ctx = new GameContext { WeeklyPitchLimit = 500 };
        var p = GameEngine.NewProgress(away, home, ctx, new Xoshiro256Random(9), homePriorWeekPitches: prior);

        var line = p.Home.LivePitcherLine();
        Assert.Equal(300, line.WeeklyPitchesPrior);
        Assert.Equal(500, line.WeeklyPitchLimit);
        // 分母はスタミナバーの分母（実効目安投球数）そのもの＝素の目安投球数と一致（回復モデル未注入）。
        Assert.Equal(starter.Pitching.StaminaPitches, line.StaminaTarget, 6);

        // 上限なし（既定）なら int.MaxValue＝UI は残り球数を出さない。
        var free = GameEngine.NewProgress(away, home, new GameContext(), new Xoshiro256Random(9));
        Assert.Equal(int.MaxValue, free.Home.LivePitcherLine().WeeklyPitchLimit);
        Assert.Equal(0, free.Home.LivePitcherLine().WeeklyPitchesPrior);
    }

    /// <summary>
    /// 相手校（AI采配つき）の投手も球数制限を受ける。自校は engine 直判定／相手校は Brain 経由と
    /// 経路が分かれる（<see cref="GameEngine.MaybeChangePitcher"/>）ので、AI 側も
    /// <see cref="PitchingChangeSituation.AtWeeklyLimit"/> を尊重することを固定する
    /// （<see cref="StandardTacticsBrain.CallPitchingChange"/> が無条件に返し、AiTacticsBrain は
    /// それを人選だけ載せ替えて通す）。
    /// </summary>
    [Fact]
    public void PitchLimit_AppliesToOpponentWithAiBrain()
    {
        var (awayRaw, homeRaw, homeStarter) = Teams(5);
        Team WithAi(Team t) => t with
        {
            Tactics = new AiTacticsBrain(new AiProfile(90, 7, SchoolStyle.DefensiveMinded)),
        };
        var away = WithAi(awayRaw);
        var home = WithAi(homeRaw);
        var prior = new Dictionary<Player, int> { [homeStarter] = 480 };
        var ctx = new GameContext { WeeklyPitchLimit = 500 };

        var limited = GameEngine.Play(away, home, ctx, new Xoshiro256Random(9), homePriorWeekPitches: prior);
        var free = GameEngine.Play(away, home, ctx, new Xoshiro256Random(9));

        Assert.True(limited.HomePitching[0].Pitches < 45,
            $"AI采配の先発が上限で降りていない: {limited.HomePitching[0].Pitches}");
        Assert.True(free.HomePitching[0].Pitches > limited.HomePitching[0].Pitches + 30,
            $"持ち越しなし({free.HomePitching[0].Pitches})と差が出ていない({limited.HomePitching[0].Pitches})");
        Assert.True(limited.HomePitching.Count >= 2, "継投が発生していない（先発のみ）");
    }

    [Fact]
    public void ModernRules_FeedsWeeklyPitchLimit_ByYear()
    {
        var rules = new ModernRules();
        // 導入年（2020）以降は500、それ以前は上限なし（int.MaxValue）。
        Assert.Equal(500, new GameContext { WeeklyPitchLimit = rules.EffectiveWeeklyPitchLimit(2021) }.WeeklyPitchLimit);
        Assert.Equal(int.MaxValue, new GameContext { WeeklyPitchLimit = rules.EffectiveWeeklyPitchLimit(2019) }.WeeklyPitchLimit);
    }
}
