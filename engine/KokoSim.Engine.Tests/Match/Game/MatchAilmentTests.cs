using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 試合中の怪我・足つりをその試合に効かせる（設計書03 §3.5・設計書09 §6・issue #3305）。
/// 中度以上と2回目の足つりは強制交代、軽度と1回目の足つりは残って能力が下がる、控えがいなければ痛みを押して残る。
/// </summary>
public sealed class MatchAilmentTests
{
    // ---- 試合の組み立て ----

    private static Team TeamOf(string name, ulong seed, bool ai = false, bool bench = true)
    {
        var t = StrengthTeamFactory.Create(62.0, name, new Xoshiro256Random(seed));
        if (ai) t = t with { Tactics = new AiTacticsBrain(new AiProfile(55, 4, SchoolStyle.Standard)) };
        return bench ? t : t with { Reserves = Array.Empty<Player>() };
    }

    /// <summary>程度を1つに決めた傷病表（捻挫・足首）。</summary>
    private static InjuryCatalog CatalogOf(InjurySeverity s) => new(new[]
    {
        new InjuryTypeEntry
        {
            Id = InjuryType.Sprain, Name = "捻挫", Sites = new[] { new InjurySiteWeight(InjurySite.Ankle, 1.0) },
            MinorShare = s == InjurySeverity.Minor ? 1.0 : 0.0, ModerateShare = s == InjurySeverity.Moderate ? 1.0 : 0.0,
            SceneWeights = Enum.GetValues<InjuryScene>().ToDictionary(x => x, _ => 1.0),
        },
    });

    private static readonly MatchInjuryCoefficients NoInjury = new()
    {
        HitByPitchProb = 0, HomeCollisionProb = 0, FenceCrashProb = 0, SlidingProb = 0, OveruseProb = 0,
    };

    private static readonly MatchCrampCoefficients NoCramp = new() { PitcherProb = 0, BatterProb = 0, FielderProb = 0 };

    /// <summary>その場面だけ、起きれば必ず怪我をする係数。</summary>
    private static MatchInjuryCoefficients Only(InjuryScene scene) => scene switch
    {
        InjuryScene.HitByPitch => NoInjury with { HitByPitchProb = 1.0 },
        InjuryScene.HomeCollision => NoInjury with { HomeCollisionProb = 1.0, HomeCollisionCatcherShare = 1.0 },
        InjuryScene.FenceCrash => NoInjury with { FenceCrashProb = 1.0, FenceCrashMarginM = 12.0 },
        InjuryScene.Sliding => NoInjury with { SlidingProb = 1.0 },
        InjuryScene.Overuse => NoInjury with { OveruseProb = 1.0, OveruseOverPitches = -40.0 },
        _ => throw new ArgumentOutOfRangeException(nameof(scene)),
    };

    private static GameContext Ctx(MatchInjuryCoefficients injury, InjurySeverity severity, bool player = false) => new()
    {
        MatchInjury = injury, InjuryCatalog = CatalogOf(severity), Cramp = NoCramp,
        CapturePitches = true, PlayerControlsPitcherChanges = player,
    };

    private static WeatherCoefficients Hot(double c) => new()
    {
        Enabled = true, MeanTemperatureC = c, TemperatureStdDevC = 0, MinTemperatureC = c, MaxTemperatureC = c,
    };

    private static bool Same(SubstitutionPlayer a, Player b) => a.Name == b.Name && a.Number == b.UniformNumber;

    /// <summary>
    /// その学校でいま出ている選手（打順9人＋次にマウンドに立つ投手）。投手に代走を出した直後は、次の守備の頭まで
    /// CurrentPitcher に退いた投手が残るので、NextMoundPitcher で見る。
    /// </summary>
    private static IEnumerable<Player> OnField(MatchProgression prog, bool away)
    {
        var o = prog.SubstitutionOptions(away);
        return o.Lineup.Append(o.NextMoundPitcher);
    }

    // ===== 中度以上は強制交代 =====

    [Theory]
    [InlineData(InjuryScene.HitByPitch, false, ForcedSubRole.BatterRunner)]
    [InlineData(InjuryScene.HitByPitch, true, ForcedSubRole.BatterRunner)]
    [InlineData(InjuryScene.Sliding, true, ForcedSubRole.Runner)]
    [InlineData(InjuryScene.HomeCollision, false, ForcedSubRole.Fielder)]
    [InlineData(InjuryScene.HomeCollision, true, ForcedSubRole.Fielder)]
    [InlineData(InjuryScene.FenceCrash, false, ForcedSubRole.Fielder)]
    [InlineData(InjuryScene.FenceCrash, true, ForcedSubRole.Fielder)]
    [InlineData(InjuryScene.Overuse, false, ForcedSubRole.Pitcher)]
    [InlineData(InjuryScene.Overuse, true, ForcedSubRole.Pitcher)]
    public void ModerateInjury_IsReplacedBeforeTheNextPlay(InjuryScene scene, bool ai, ForcedSubRole expected)
    {
        var roles = new List<ForcedSubRole>();
        var sides = new HashSet<bool>();
        // 本塁のクロスプレーは1試合に何度も起きないので試合数を増やす（issue #3434 で安打が減り、24試合では3件に届かなくなった）。
        var games = scene == InjuryScene.HomeCollision ? 96UL : 24UL;
        for (ulong seed = 1; seed <= games; seed++)
        {
            var prog = new MatchProgression(TeamOf("先攻", seed, ai), TeamOf("後攻", seed + 500, ai),
                Ctx(Only(scene), InjurySeverity.Moderate), seed);
            var seen = 0;
            while (prog.AdvancePitch() is var r && r != AdvancePitchResult.Finished)
            {
                Assert.True(r is AdvancePitchResult.Pitch or AdvancePitchResult.PlateAppearance, "自動の試合が人選待ちで止まった");
                for (; seen < prog.Ailments.Count; seen++)
                {
                    var e = prog.Ailments[seen];
                    if (e.Outcome == MatchAilmentOutcome.PlaysThrough) continue;   // 控えを使い切った後
                    if (e.Outcome == MatchAilmentOutcome.MustLeave)
                    {
                        // 打席が確定した直後はまだ出ている（画面がその打席を描く前に、代わりの選手を見せない）。
                        // 次の球の手前の窓（Pitch）まで残っていたら、ここで落ちる
                        Assert.Equal(AdvancePitchResult.PlateAppearance, r);
                        Assert.Contains(OnField(prog, e.IsAway), p => Same(e.Player, p));
                        break;
                    }
                    Assert.Equal(MatchAilmentOutcome.Replaced, e.Outcome);
                    Assert.DoesNotContain(OnField(prog, e.IsAway), p => Same(e.Player, p));
                    // 代わりの選手は控えから出ている（入った直後に、采配AIがさらに代打を送ることはある）
                    Assert.DoesNotContain(prog.SubstitutionOptions(e.IsAway).Reserves, p => Same(e.ReplacedBy!, p));
                    Assert.DoesNotContain(prog.SubstitutionOptions(e.IsAway).Runners, x => Same(e.Player, x.Runner));
                    roles.Add(e.Role!.Value);
                    sides.Add(e.IsAway);
                }
            }
        }
        Assert.True(roles.Count(x => x == expected) >= 3, $"{scene} で {expected} の強制交代がほとんど起きていない: {string.Join(",", roles.GroupBy(x => x).Select(g => g.Key + "=" + g.Count()))}");
        Assert.Equal(2, sides.Count);   // 相手校でも同じ
    }

    [Fact]
    public void InjuredCatcher_IsReplacedByAPlayerWhoCanCatch()
    {
        var found = 0;
        for (ulong seed = 1; seed <= 90; seed++)   // 30→90試合（issue #3434 で安打が減り、本塁のクロスプレーが減った）
        {
            var away = TeamOf("先攻", seed);
            var home = TeamOf("後攻", seed + 500);
            var r = GameEngine.Play(away, home, Ctx(Only(InjuryScene.HomeCollision), InjurySeverity.Severe), new Xoshiro256Random(seed));
            foreach (var e in r.Ailments.Where(x => x.Outcome == MatchAilmentOutcome.Replaced).GroupBy(x => x.IsAway).Select(g => g.First()))
            {
                var bench = (e.IsAway ? away : home).Reserves;
                var sub = bench.Single(p => Same(e.ReplacedBy!, p));
                Assert.NotEqual(FieldPosition.Pitcher, sub.Position);
                Assert.NotEqual(Handedness.Left, sub.Throws);
                found++;
            }
        }
        Assert.True(found >= 5, $"捕手の交代が {found} 件しか起きていない");
    }

    // ===== 軽度・1回目の足つりは残る =====

    [Fact]
    public void MinorInjury_StaysInTheGame_AndAllAbilitiesDrop()
    {
        var checkedAny = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var away = TeamOf("先攻", seed);
            var home = TeamOf("後攻", seed + 500);
            var prog = new MatchProgression(away, home, Ctx(Only(InjuryScene.HitByPitch), InjurySeverity.Minor), seed);
            var seen = 0;
            while (prog.Advance())
            {
                for (; seen < prog.Ailments.Count; seen++)
                {
                    var e = prog.Ailments[seen];
                    Assert.Equal(MatchAilmentOutcome.PlaysOn, e.Outcome);
                    var before = (e.IsAway ? away : home).BattingOrder.FirstOrDefault(p => Same(e.Player, p));
                    if (before is null) continue;
                    var now = OnField(prog, e.IsAway).First(p => Same(e.Player, p));   // 代わっていない
                    int Expected(int lv) => AbilityScale.Disp((int)Math.Clamp(Math.Round(AbilityScale.Phys(lv) * 0.95), 1, AbilityScale.PhysMax100));
                    Assert.Equal(Expected(before.Contact), now.Contact);
                    Assert.Equal(Expected(before.Power), now.Power);
                    Assert.Equal(Expected(before.Speed), now.Speed);
                    Assert.Equal(Expected(before.ArmStrength), now.ArmStrength);
                    Assert.True(now.Pitching.MaxVelocityKmh < before.Pitching.MaxVelocityKmh);
                    Assert.Equal(before.Mental, now.Mental);   // 精神は動かない
                    checkedAny++;
                }
            }
        }
        Assert.True(checkedAny >= 5, $"軽い怪我が {checkedAny} 件しか起きていない");
    }

    [Fact]
    public void FirstCramp_SlowsLegsAndFastballOnly_SecondCramp_ForcesTheChange()
    {
        var first = 0;
        var second = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var away = TeamOf("先攻", seed);
            var home = TeamOf("後攻", seed + 500);
            var ctx = Ctx(NoInjury, InjurySeverity.Minor) with
            {
                Weather = Hot(33), Cramp = new MatchCrampCoefficients { PitcherProb = 0.02, BatterProb = 0.25, FielderProb = 0.25, FromInning = 1, LateSpanInnings = 1 },
            };
            var prog = new MatchProgression(away, home, ctx, seed);
            var seen = 0;
            while (prog.Advance())
            {
                for (; seen < prog.Ailments.Count; seen++)
                {
                    var e = prog.Ailments[seen];
                    if (e.Outcome == MatchAilmentOutcome.MustLeave) break;   // 次の打席の前に代わる
                    Assert.Equal(MatchAilmentKind.Cramp, e.Kind);
                    Assert.Null(e.Injury);
                    var now = OnField(prog, e.IsAway).FirstOrDefault(p => Same(e.Player, p));
                    if (e.CrampCount >= 2)
                    {
                        Assert.True(e.Outcome is MatchAilmentOutcome.Replaced or MatchAilmentOutcome.PlaysThrough);
                        if (e.Outcome == MatchAilmentOutcome.Replaced) { Assert.Null(now); second++; }
                        continue;
                    }
                    Assert.Equal(MatchAilmentOutcome.PlaysOn, e.Outcome);
                    var before = (e.IsAway ? away : home).BattingOrder.FirstOrDefault(p => Same(e.Player, p));
                    if (before is null || now is null) continue;   // 控えの選手・同じ打席でもう1回つって代わった選手
                    Assert.True(now.Speed < before.Speed);
                    Assert.True(now.Pitching.MaxVelocityKmh < before.Pitching.MaxVelocityKmh);
                    Assert.Equal((before.Contact, before.Power, before.ArmStrength, before.Pitching.Control),
                        (now.Contact, now.Power, now.ArmStrength, now.Pitching.Control));
                    first++;
                }
            }
            Assert.Empty(prog.BuildResult().Injuries);   // 足つりは試合後に残さない（怪我の記録へ入れない）
        }
        Assert.True(first >= 5 && second >= 5, $"1回目 {first} 件・2回目 {second} 件");
    }

    // ===== 控えがいない =====

    [Theory]
    [InlineData(InjurySeverity.Moderate, 0.85)]
    [InlineData(InjurySeverity.Severe, 0.70)]
    public void NoReserves_PlaysThrough_ToTheEnd_WithBigDrop(InjurySeverity severity, double factor)
    {
        var checkedAny = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var away = TeamOf("先攻", seed, bench: false);
            var home = TeamOf("後攻", seed + 500, bench: false);
            var prog = new MatchProgression(away, home, Ctx(Only(InjuryScene.HitByPitch), severity, player: true), seed);
            while (prog.Advance()) { }
            Assert.True(prog.IsFinished, "控えのいない試合が途中で止まった");
            var r = prog.BuildResult();
            Assert.Equal(0, r.AwaySubstitutions + r.HomeSubstitutions);
            foreach (var e in r.Ailments)
            {
                Assert.Equal(MatchAilmentOutcome.PlaysThrough, e.Outcome);
                var before = (e.IsAway ? away : home).BattingOrder.First(p => Same(e.Player, p));
                var now = OnField(prog, e.IsAway).First(p => Same(e.Player, p));
                Assert.Equal(AbilityScale.Disp((int)Math.Max(1, Math.Round(AbilityScale.Phys(before.Contact) * factor))), now.Contact);
                Assert.Contains(r.Injuries, i => i.PlayedThrough && i.IsAway == e.IsAway && i.PlayerName == e.Player.Name);
                checkedAny++;
            }
        }
        Assert.True(checkedAny >= 5, $"控えのいない怪我が {checkedAny} 件しか起きていない");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void PlayedThrough_ExtendsTheRecoveryAfterTheGame(double worsen)
    {
        var c = new InjuryCoefficients { PlayThroughWorsenProb = worsen };
        MatchInjuryOutcome Run(bool playedThrough)
        {
            var dp = new DevelopingPlayer { Id = 7, Name = "主将" };
            var detail = new GameResult
            {
                AwayName = "A", HomeName = "H", AwayRuns = 0, HomeRuns = 0, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                Injuries = new[]
                {
                    new MatchInjuryEvent(5, true, InjuryScene.HitByPitch, "A", "主将", 7, 3,
                        new InjuryDraw(InjuryType.Sprain, InjurySite.Ankle, InjurySeverity.Moderate, 1.0), IsAway: true)
                    { PlayedThrough = playedThrough },
                },
            };
            return Assert.Single(MatchInjuryLedger.Apply(detail, managerIsAway: true, new[] { dp }, new Xoshiro256Random(1), c));
        }
        var rested = Run(false);
        var pushed = Run(true);
        Assert.False(rested.PlayedThrough);
        Assert.True(pushed.PlayedThrough);
        Assert.Equal(MatchInjuryOutcomeKind.Occurred, pushed.Kind);
        Assert.True(pushed.WeeksRemaining > rested.WeeksRemaining, $"{rested.WeeksRemaining} → {pushed.WeeksRemaining}");
    }

    // ===== 起きない試合は変わらない =====

    [Fact]
    public void GamesWithoutAnyAilment_AreIdentical_ToTheGameWithTheSystemOff()
    {
        var off = new GameContext { Weather = Hot(33), InjuryCatalog = InjuryCatalog.Empty, Cramp = NoCramp };
        var on = new GameContext { Weather = Hot(33) };
        var same = 0;
        var hurt = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            GameResult Play(GameContext ctx) => GameEngine.Play(
                TeamOf("先攻", seed, ai: true), TeamOf("後攻", seed + 500, ai: true), ctx, new Xoshiro256Random(seed));
            var b = Play(on);
            if (b.Ailments.Count > 0) { hurt++; continue; }
            // 決着の打席だけで起きた怪我は、反映しない＝結果も同じ
            Assert.Equal(GameResultDigest.Sha256Of(Play(off)), GameResultDigest.Sha256Of(b));
            same++;
        }
        Assert.True(same >= 20 && hurt >= 5, $"一致 {same} 試合・起きた試合 {hurt}");
    }

    // ===== 足つりの頻度 =====

    private static double CrampsPerGame(double temperatureC, int games)
    {
        var counts = new int[games];
        Parallel.For(0, games, i =>
        {
            var seed = (ulong)(i + 1);
            counts[i] = GameEngine.Play(TeamOf("先攻", seed, ai: true), TeamOf("後攻", seed + 90000, ai: true),
                new GameContext { Weather = Hot(temperatureC) }, new Xoshiro256Random(seed * 7919))
                .Ailments.Count(e => e.Kind == MatchAilmentKind.Cramp);
        });
        return counts.Sum() / (double)games;
    }

    [Fact]
    public void Cramps_HappenAboutOnceInThreeHotGames()
    {
        // 1600試合ずつでも ±0.02 ほど揺れる。8000試合ずつの実測は 0.418（2026-12-30・issue #3446 の前後で 0.418／0.419＝差なし）で、
        // 上限を 0.42 にしていると、関係の無い変更で試合の中身が動いただけで赤くなる
        var mean = new[] { 32.0, 33.0, 34.0 }.Average(t => CrampsPerGame(t, 1600));
        Assert.InRange(mean, 0.25, 0.45);
    }

    [Theory]
    [InlineData(20.0)]
    [InlineData(30.0)]
    public void Cramps_DoNotHappen_WhenItIsNotHot(double temperatureC)
        => Assert.Equal(0.0, CrampsPerGame(temperatureC, 60));

    [Fact]
    public void Cramps_DoNotHappen_WithoutWeather()
        => Assert.DoesNotContain(
            Enumerable.Range(1, 60).SelectMany(i => GameEngine.Play(TeamOf("先攻", (ulong)i), TeamOf("後攻", (ulong)i + 500), new GameContext(), new Xoshiro256Random((ulong)i)).Ailments),
            e => e.Kind == MatchAilmentKind.Cramp);

    [Fact]
    public void Proneness_FallsWithStaminaAndResistance()
    {
        var c = new MatchCrampCoefficients();
        double Of(double stamina, int resistance) => MatchCrampModel.Proneness(
            new Player { Pitching = new PitcherAttributes { StaminaPitches = stamina }, InjuryResistance = resistance }, c, 0.01, null);
        Assert.True(Of(130, 50) < Of(100, 50) && Of(100, 50) < Of(75, 50));
        Assert.True(Of(100, 80) < Of(100, 50) && Of(100, 50) < Of(100, 20));
        Assert.Equal(1.0, Of(100, 50), 6);
        Assert.Equal(1.0, MatchCrampModel.Heat(33, c), 6);
        Assert.Equal(1.0, MatchCrampModel.Late(9, c), 6);
        Assert.Equal(0.0, MatchCrampModel.Late(4, c));
    }

    // ===== プレイヤーが選ぶ試合 =====

    /// <summary>強制交代を待つ所まで進めた自校（両校とも采配AIなし）の試合。</summary>
    private static MatchProgression UntilPending(InjuryScene scene, ulong seed0, Func<ForcedSubRequest, bool>? want = null, bool ai = false)
    {
        for (var seed = seed0; seed < seed0 + 60; seed++)
        {
            var prog = new MatchProgression(TeamOf("先攻", seed), TeamOf("後攻", seed + 500, ai),
                Ctx(Only(scene), InjurySeverity.Moderate, player: true), seed);
            AdvancePitchResult r;
            while ((r = prog.AdvancePitch()) is AdvancePitchResult.Pitch or AdvancePitchResult.PlateAppearance) { }
            if (r == AdvancePitchResult.AwaitingForcedSub && (want is null || want(prog.PendingForcedSub!))) return prog;
        }
        throw new InvalidOperationException("人選待ちの試合が見つからない");
    }

    [Theory]
    [InlineData(InjuryScene.HitByPitch, ForcedSubRole.BatterRunner)]
    [InlineData(InjuryScene.HomeCollision, ForcedSubRole.Fielder)]
    [InlineData(InjuryScene.FenceCrash, ForcedSubRole.Fielder)]
    [InlineData(InjuryScene.Overuse, ForcedSubRole.Pitcher)]
    public void PlayersTeam_WaitsForTheChoice_OnEveryPath(InjuryScene scene, ForcedSubRole role)
    {
        var prog = UntilPending(scene, 1, r => r.Role == role);
        var req = prog.PendingForcedSub!;
        Assert.Equal(MatchAilmentKind.Injury, req.Reason);
        Assert.Equal(InjurySeverity.Moderate, req.Injury!.Value.Severity);
        Assert.Equal(MatchAilmentOutcome.MustLeave, prog.Ailments[^1].Outcome);
        Assert.Equal(role == ForcedSubRole.BatterRunner, req.BaseIndex >= 0);

        var at = prog.Position;
        Assert.False(prog.Advance());
        Assert.Equal(AdvancePitchResult.AwaitingForcedSub, prog.AdvancePitch());
        Assert.Equal(0, prog.AdvanceUntilInningEnd());
        Assert.Equal(0, prog.AdvancePa(3));
        Assert.Equal(at, prog.Position);
        Assert.False(prog.IsFinished);

        Assert.False(prog.ResolveForcedSub(req.Player));   // 候補にいない選手は受け付けない
        var sub = req.Candidates[0];
        Assert.True(prog.ResolveForcedSub(sub));
        Assert.Null(prog.PendingForcedSub);
        Assert.Contains(OnField(prog, req.TeamIsAway), p => p.Name == sub.Name && p.UniformNumber == sub.UniformNumber);
        Assert.DoesNotContain(OnField(prog, req.TeamIsAway), p => p.Name == req.Player.Name && p.UniformNumber == req.Player.UniformNumber);
        if (role == ForcedSubRole.BatterRunner)
            Assert.Contains(prog.SubstitutionOptions(req.TeamIsAway).Runners, x => x.BaseIndex == req.BaseIndex && x.Runner.Name == sub.Name);
        Assert.NotEqual(AdvancePitchResult.AwaitingForcedSub, prog.AdvancePitch());
    }

    /// <summary>
    /// 盗塁死で半回が終わった（打席が確定しない）ときの怪我も、次の打席の前に人選を待つ。1球ずつ・打席ごとのどちらでも止まり、
    /// 保存→再生でも同じ試合になる。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InjuryOnTheCaughtStealingThatEndsTheHalf_WaitsBeforeTheNextPlateAppearance(bool byPitch)
    {
        var found = 0;
        for (ulong seed = 1; seed <= 120 && found < 3; seed++)
        {
            var ctx = Ctx(Only(InjuryScene.Sliding), InjurySeverity.Moderate, player: true);
            var prog = new MatchProgression(TeamOf("先攻", seed), TeamOf("後攻", seed + 500), ctx, seed);
            while (true)
            {
                var pas = prog.ConfirmedPlateAppearances;
                var r = prog.AdvancePitch();
                if (r == AdvancePitchResult.Finished) break;
                if (r == AdvancePitchResult.AwaitingForcedSub) { Assert.True(prog.ResolveForcedSub(prog.PendingForcedSub!.Candidates[0])); continue; }
                if (r != AdvancePitchResult.Pitch || prog.CurrentAtBat is not { } at) continue;
                if (at.Outs == 2 && at.BaseFirst && !at.BaseSecond) prog.SetStealAttempt(at.IsTop, StartType.Normal);
                if (!byPitch && at.Outs == 2 && at.BaseFirst && !at.BaseSecond)
                {
                    // 打席ごとに進める: 盗塁死で半回が終わり、怪我をしていれば、次の打席を解決せずに false で止まる
                    if (prog.Advance() || prog.PendingForcedSub is null || prog.ConfirmedPlateAppearances != pas) continue;
                }
                else if (prog.PendingForcedSub is null) continue;

                // ここは次の半回の最初の窓。まだ1打席も確定していない。
                Assert.True(prog.IsAtPitchWindow);
                var req = prog.PendingForcedSub!;
                Assert.Equal(-1, req.BaseIndex);
                Assert.Equal(AdvancePitchResult.AwaitingForcedSub, prog.AdvancePitch());
                Assert.True(prog.ResolveForcedSub(req.Candidates[0]));
                Assert.DoesNotContain(OnField(prog, req.TeamIsAway), p => p.Name == req.Player.Name && p.UniformNumber == req.Player.UniformNumber);
                found++;
            }
            var replay = GameReplay.Restore(TeamOf("先攻", seed), TeamOf("後攻", seed + 500), ctx, prog.Save());
            while (replay.Steps.MoveNext()) { }
            Assert.Equal(GameResultDigest.Sha256Of(prog.BuildResult()), GameResultDigest.Sha256Of(GameEngine.BuildResult(replay.Progress)));
        }
        Assert.True(found >= 3, $"盗塁死で終わった半回の怪我が {found} 件");
    }

    [Fact]
    public void OrdinarySubstitution_AlsoClearsTheWait()
    {
        var prog = UntilPending(InjuryScene.HitByPitch, 1);
        var req = prog.PendingForcedSub!;
        Assert.True(prog.PinchRun(req.TeamIsAway, req.BaseIndex, req.Candidates[^1]));
        Assert.Null(prog.PendingForcedSub);
    }

    [Fact]
    public void CancelledDraft_BringsTheWaitBack()
    {
        var prog = UntilPending(InjuryScene.HitByPitch, 1);
        var name = prog.PendingForcedSub!.Player.Name;
        var count = prog.Ailments.Count;
        prog.BeginSubstitutionDraft();
        Assert.True(prog.ResolveForcedSub(prog.PendingForcedSub!.Candidates[0]));
        prog.CancelSubstitutionDraft();
        Assert.Equal(name, prog.PendingForcedSub?.Player.Name);
        Assert.Equal(count, prog.Ailments.Count);
    }

    [Fact]
    public void OpponentWithAi_ChangesByItself_WhilePlayersTeamWaits()
    {
        var opponentChanged = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var prog = new MatchProgression(TeamOf("自校", seed), TeamOf("相手", seed + 500, ai: true),
                Ctx(Only(InjuryScene.HitByPitch), InjurySeverity.Moderate, player: true), seed);
            AdvancePitchResult r;
            while ((r = prog.AdvancePitch()) != AdvancePitchResult.Finished)
            {
                if (r != AdvancePitchResult.AwaitingForcedSub) continue;
                Assert.True(prog.PendingForcedSub!.TeamIsAway);
                Assert.True(prog.ResolveForcedSub(prog.PendingForcedSub.Candidates[0]));
            }
            opponentChanged += prog.Ailments.Count(e => !e.IsAway && e.Outcome == MatchAilmentOutcome.Replaced);
        }
        Assert.True(opponentChanged >= 5, $"相手校の強制交代 {opponentChanged} 件");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LeavingWithoutAChoice_PicksOneAutomatically(bool delegateToAi)
    {
        var prog = UntilPending(InjuryScene.HitByPitch, 1, r => r.TeamIsAway);
        var name = prog.PendingForcedSub!.Player.Name;
        var r = delegateToAi ? prog.SkipDelegateToAi(managerIsAway: true, managerTacticalSense: 50) : prog.FinishRemaining();
        Assert.Contains(r.Ailments, e => e.Outcome == MatchAilmentOutcome.Replaced && e.IsAway && e.Player.Name == name);
    }

    /// <summary>決着した打席で怪我をしても、終わった試合の選手は代えず、人選も待たない（怪我の記録は残る）。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InjuryOnTheDecidingPlate_ChangesNothing(bool player)
    {
        var hurtAtTheEnd = 0;
        for (ulong seed = 1; seed <= 15; seed++)
        {
            var ctx = Ctx(Only(InjuryScene.Overuse) with { OveruseOverPitches = -120 }, InjurySeverity.Moderate, player);
            var prog = new MatchProgression(TeamOf("先攻", seed), TeamOf("後攻", seed + 500), ctx, seed);
            AdvancePitchResult r;
            var last = AdvancePitchResult.Finished;
            while ((r = prog.AdvancePitch()) != AdvancePitchResult.Finished)
            {
                last = r;
                if (r == AdvancePitchResult.AwaitingForcedSub) Assert.True(prog.ResolveForcedSub(prog.PendingForcedSub!.Candidates[0]));
            }
            // 打席の途中の暴投・本盗・盗塁死で終わった試合は、記録の最後の打席が決着の打席ではない
            if (last != AdvancePitchResult.PlateAppearance) continue;
            var g = prog.BuildResult();
            Assert.Null(prog.PendingForcedSub);
            Assert.DoesNotContain(g.Ailments, e => e.PlateAppearance == g.Log.Count - 1);
            if (g.Injuries.Count > g.Ailments.Count) hurtAtTheEnd++;   // 反映しなかった怪我がある
        }
        Assert.True(hurtAtTheEnd >= 3, $"決着の打席で怪我をした試合が {hurtAtTheEnd} 件");
    }

    // ===== 中断保存・再生 =====

    [Theory]
    [InlineData(InjuryScene.HitByPitch)]
    [InlineData(InjuryScene.HomeCollision)]
    [InlineData(InjuryScene.Overuse)]
    public void SavedGame_RestoresTheWait_AndTheSameResult(InjuryScene scene)
    {
        var live = UntilPending(scene, 1);
        var name = live.PendingForcedSub!.Player.Name;
        // 待っている間に保存 → 復元しても、同じ選手を待っている
        var ctx = Ctx(Only(scene), InjurySeverity.Moderate, player: true);
        var saved = live.Save();
        var (away, home) = (TeamOf("先攻", saved.Seed), TeamOf("後攻", saved.Seed + 500));
        var back = GameReplay.Restore(away, home, ctx, saved);
        Assert.Contains(new[] { back.Progress.Away, back.Progress.Home }, t => t.NextToLeave()?.Name == name);

        // 選びながら最後まで進めた試合と、決定列からの再生が一致する
        while (true)
        {
            var r = live.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.AwaitingForcedSub) Assert.True(live.ResolveForcedSub(live.PendingForcedSub!.Candidates[^1]));
        }
        var end = live.Save();
        Assert.Contains(end.Decisions, d => d.Kind == GameDecisionKind.ForcedSub);
        var replay = GameReplay.Restore(TeamOf("先攻", saved.Seed), TeamOf("後攻", saved.Seed + 500), ctx, end);
        while (replay.Steps.MoveNext()) { }
        Assert.Equal(GameResultDigest.Sha256Of(live.BuildResult()), GameResultDigest.Sha256Of(GameEngine.BuildResult(replay.Progress)));
        Assert.Equal(live.Ailments, replay.Progress.Ailments);
    }

    // ===== DH・投手兼DH・約束 =====

    /// <summary>DH制のチーム（投手は打順の外。twoWay なら先発投手が DH も兼ねる）。</summary>
    private static Team DhTeam(string name, ulong seed, bool twoWay)
    {
        var t = TeamOf(name, seed);
        var starter = t.BattingOrder[t.PitcherSlot];
        var order = t.BattingOrder.ToList();
        var hitter = t.Reserves.First(p => p.Position != FieldPosition.Pitcher);
        order[t.PitcherSlot] = twoWay ? starter : hitter.AtPosition(FieldPosition.DesignatedHitter);
        return t with
        {
            BattingOrder = order, DhSlot = t.PitcherSlot, StartingPitcher = starter,
            Reserves = twoWay ? t.Reserves : t.Reserves.Where(p => !p.Equals(hitter)).ToList(),
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DesignatedHitter_AndTwoWayPlayer_LeaveEveryRole(bool twoWay)
    {
        var dh = 0;
        for (ulong seed = 1; seed <= 160 && dh < 3; seed++)
        {
            var away = DhTeam("先攻", seed, twoWay);
            Assert.True(away.UsesDh);
            var prog = new MatchProgression(away, DhTeam("後攻", seed + 500, twoWay),
                // 投手兼DHは、死球（打者として）と投げすぎ（投手として）の両方から
                Ctx(Only(InjuryScene.HitByPitch) with { OveruseProb = seed % 2 == 0 ? 1.0 : 0.0, OveruseOverPitches = -30 }, InjurySeverity.Moderate), seed);
            var seen = 0;
            while (prog.Advance())
                for (; seen < prog.Ailments.Count; seen++)
                {
                    var e = prog.Ailments[seen];
                    if (e.Outcome == MatchAilmentOutcome.MustLeave) break;   // 次の打席の前に代わる
                    if (e.Outcome != MatchAilmentOutcome.Replaced) continue;
                    Assert.DoesNotContain(OnField(prog, e.IsAway), p => Same(e.Player, p));
                    if (e.IsAway && Same(e.Player, away.BattingOrder[away.DhSlot])) dh++;
                }
        }
        Assert.True(dh >= 3, $"DH の強制交代が {dh} 件しか起きていない");
    }

    /// <summary>怪我と足つりが次々に起きる試合を、でたらめな人選で最後まで進める（同じ選手が2か所にいない・止まらない）。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayersTeam_WithManyInjuries_NeverStops_AndKeepsAValidLineup(bool twoWay)
    {
        var chosen = 0;
        for (ulong seed = 1; seed <= 25; seed++)
        {
            var rng = new Xoshiro256Random(seed * 31);
            var ctx = new GameContext
            {
                Weather = Hot(35), CapturePitches = true, PlayerControlsPitcherChanges = true, TieBreakEnabled = true,
                WeeklyPitchLimit = seed % 3 == 0 ? 60 : int.MaxValue,
                MatchInjury = new MatchInjuryCoefficients
                {
                    HitByPitchProb = 0.6, HomeCollisionProb = 0.8, FenceCrashProb = 0.5, FenceCrashMarginM = 12, SlidingProb = 0.5,
                    OveruseProb = 0.3, OveruseOverPitches = -50,
                },
                Cramp = new MatchCrampCoefficients { FromInning = 1, LateSpanInnings = 1, PitcherProb = 0.05, BatterProb = 0.1, FielderProb = 0.1 },
            };
            var prog = new MatchProgression(DhTeam("先攻", seed, twoWay), TeamOf("後攻", seed + 500, ai: seed % 2 == 0), ctx, seed);
            var steps = 0;
            while (true)
            {
                Assert.True(++steps < 5000, "試合が終わらない");
                var r = prog.AdvancePitch();
                if (r == AdvancePitchResult.Finished) break;
                if (r == AdvancePitchResult.AwaitingForcedSub)
                {
                    var req = prog.PendingForcedSub!;
                    Assert.True(prog.ResolveForcedSub(req.Candidates[rng.NextInt(0, req.Candidates.Count)]), $"{req.Role} の交代が断られた");
                    chosen++;
                }
                if (r == AdvancePitchResult.AwaitingForcedPitcherChange)
                    foreach (var side in new[] { true, false })
                    {
                        var o = prog.SubstitutionOptions(side);
                        if (o.PitcherCandidates.Count > 0) prog.ChangePitcher(side, o.PitcherCandidates.FirstOrDefault(p => p.Position == FieldPosition.Pitcher) ?? o.PitcherCandidates[0]);
                    }
                if (r == AdvancePitchResult.AwaitingForcedPitcherChange && prog.PendingForcedPitcherChange) break;   // 投げられる控えがいない（従来の待ち）
                foreach (var side in new[] { true, false })
                {
                    var o = prog.SubstitutionOptions(side);
                    Assert.Empty(KokoSim.Engine.Debugging.MatchInvariants.CheckLineup(side ? "先攻" : "後攻", o.Lineup, o.UsesDh, o.CurrentPitcher, o.IsTwoWay));
                }
            }
        }
        Assert.True(chosen >= 30, $"人選 {chosen} 回");
    }

    [Fact]
    public void AutomaticChoice_NeverBreaksAPromise()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var t = TeamOf("先攻", seed, ai: true);
            var blocked = t.Reserves.Select((p, i) => p with { SourceId = 9000 + i }).ToList();
            var keep = blocked.Where((_, i) => i % 2 == 0).Select(p => p.SourceId!.Value).ToHashSet();
            t = t with { Reserves = blocked, PromiseGuard = new MatchPromiseGuard(Array.Empty<int>(), Array.Empty<int>(), keep, Array.Empty<int>()) };
            var r = GameEngine.Play(t, TeamOf("後攻", seed + 500, ai: true), Ctx(Only(InjuryScene.HitByPitch), InjurySeverity.Moderate), new Xoshiro256Random(seed));
            Assert.DoesNotContain(r.Ailments, e => e.IsAway && e.ReplacedBy?.SourceId is { } id && keep.Contains(id));
        }
    }

    [Fact]
    public void BrainsBadAnswer_FallsBackToTheDefaultChoice()
    {
        var changed = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var away = TeamOf("先攻", seed) with { Tactics = new WrongChoiceBrain() };
            var r = GameEngine.Play(away, TeamOf("後攻", seed + 500), Ctx(Only(InjuryScene.HitByPitch), InjurySeverity.Moderate), new Xoshiro256Random(seed));
            foreach (var e in r.Ailments.Where(x => x.IsAway && x.Outcome == MatchAilmentOutcome.Replaced))
            {
                Assert.Contains(away.Reserves, p => Same(e.ReplacedBy!, p));
                changed++;
            }
        }
        Assert.True(changed > 0);
    }

    /// <summary>名簿にいない選手を返す采配。</summary>
    private sealed class WrongChoiceBrain : ITacticsBrain
    {
        private readonly StandardTacticsBrain _inner = new();
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => _inner.CallOffense(s, rng);
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => _inner.CallDefense(s, rng);
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng) => _inner.CallPitchingChange(s, rng);
        public Player? CallForcedSub(in ForcedSubSituation s, IRandomSource rng) => new Player { Name = "名簿にいない選手" };
    }

    /// <summary>撮影用の強制発動（issue #3305）: 先頭打者の1打席で、宣言した異変と扱いになる。</summary>
    [Theory]
    [InlineData(KokoSim.Engine.Debugging.ForcedOutcome.HitByPitchInjury, MatchAilmentKind.Injury, MatchAilmentOutcome.MustLeave)]
    [InlineData(KokoSim.Engine.Debugging.ForcedOutcome.HitByPitchBruise, MatchAilmentKind.Injury, MatchAilmentOutcome.PlaysOn)]
    [InlineData(KokoSim.Engine.Debugging.ForcedOutcome.BatterCramp, MatchAilmentKind.Cramp, MatchAilmentOutcome.PlaysOn)]
    [InlineData(KokoSim.Engine.Debugging.ForcedOutcome.BatterCrampOut, MatchAilmentKind.Cramp, MatchAilmentOutcome.MustLeave)]
    public void ForcedAilment_HappensToTheLeadoffBatter(KokoSim.Engine.Debugging.ForcedOutcome force, MatchAilmentKind kind, MatchAilmentOutcome outcome)
    {
        var built = KokoSim.Engine.Debugging.DebugMatchFactory.Build(Stadium.Koshien, new KokoSim.Engine.Debugging.DebugMatchOptions { Seed = 7 });
        var prog = new MatchProgression(built.Away with { Tactics = null }, built.Home, built.Ctx, built.Seed);
        prog.ForceNext(force);
        Assert.True(prog.Advance());
        var e = Assert.Single(prog.Ailments);
        Assert.Equal((kind, outcome, true), (e.Kind, e.Outcome, e.IsAway));
        Assert.Equal(outcome == MatchAilmentOutcome.MustLeave, prog.PendingForcedSub is not null);
    }
}
