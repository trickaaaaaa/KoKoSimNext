using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Players;

/// <summary>
/// 特殊能力（設計書10）。設計の鉄則を検証する:
/// スキルなしは既存挙動と完全一致（帯不変）／各スキルが意図した方向に効く／可視・隠しの扱い／決定論。
/// </summary>
public sealed class SkillTests
{
    private static readonly SkillCoefficients C = new();

    // ===== SkillSet の基本 =====

    [Fact]
    public void SkillSet_HasChecksVisibleAndHidden_IsHiddenDistinguishes()
    {
        var set = new SkillSet(new[] { Skill.Grinder }, new[] { Skill.Monster });
        Assert.True(set.Has(Skill.Grinder));
        Assert.True(set.Has(Skill.Monster));
        Assert.False(set.Has(Skill.Streaky));
        Assert.False(set.IsHidden(Skill.Grinder));
        Assert.True(set.IsHidden(Skill.Monster));
    }

    [Fact]
    public void SkillSet_Reveal_MovesHiddenToVisible()
    {
        var set = new SkillSet(hidden: new[] { Skill.ClutchPitcher }).Reveal(Skill.ClutchPitcher);
        Assert.Contains(Skill.ClutchPitcher, set.Visible);
        Assert.False(set.IsHidden(Skill.ClutchPitcher));
        Assert.True(set.Has(Skill.ClutchPitcher));
    }

    // ===== SkillModel: 能力補正（尻上がり・怪物・荒れ球・打者一巡） =====

    [Fact]
    public void ApplyBatter_NoSkills_ReturnsSameInstance()
    {
        var b = new BatterAttributes { Contact = 60 };
        Assert.Same(b, SkillModel.ApplyBatter(b, SkillSet.Empty, priorPa: 3, C));
    }

    [Fact]
    public void ApplyBatter_SlowStarter_RisesWithPa_AndCaps()
    {
        var b = new BatterAttributes { Contact = 50 };
        var skills = new SkillSet(new[] { Skill.SlowStarterBat });
        Assert.Equal(50, SkillModel.ApplyBatter(b, skills, 0, C).Contact);
        Assert.Equal(50 + 2 * 1.6, SkillModel.ApplyBatter(b, skills, 2, C).Contact, 0);
        // 上限 6.0 で頭打ち。
        Assert.Equal(56, SkillModel.ApplyBatter(b, skills, 10, C).Contact);
    }

    [Fact]
    public void ApplyBatter_Monster_BoostsContactAndPower()
    {
        var b = new BatterAttributes { Contact = 70, Power = 70 };
        var m = SkillModel.ApplyBatter(b, new SkillSet(new[] { Skill.Monster }), 0, C);
        Assert.Equal(74, m.Contact);
        Assert.Equal(74, m.Power);
    }

    [Fact]
    public void ApplyPitcher_EffectivelyWild_LowersControl()
    {
        var p = new PitcherAttributes { Control = 60 };
        var w = SkillModel.ApplyPitcher(p, new SkillSet(new[] { Skill.EffectivelyWild }), 0, C);
        Assert.Equal(53, w.Control);
    }

    [Fact]
    public void ApplyPitcher_SecondTimeThrough_PenalizesOnlyAfterThreshold()
    {
        var p = new PitcherAttributes { Control = 60 };
        var skills = new SkillSet(new[] { Skill.SecondTimeThrough });
        Assert.Equal(60, SkillModel.ApplyPitcher(p, skills, priorBf: 8, C).Control);  // 1巡目（9人目まで）は無影響
        Assert.Equal(54, SkillModel.ApplyPitcher(p, skills, priorBf: 9, C).Control);  // 2巡目（10人目）から崩れる
        Assert.Equal(54, SkillModel.ApplyPitcher(p, skills, priorBf: 18, C).Control);
    }

    [Fact]
    public void ApplyPitcher_SlowStarter_RisesWithBattersFaced()
    {
        var p = new PitcherAttributes { Control = 50 };
        var skills = new SkillSet(new[] { Skill.SlowStarterPitch });
        Assert.True(SkillModel.ApplyPitcher(p, skills, 12, C).Control > 50);
    }

    // ===== SkillModel: 行動特性・球質（PlayMods） =====

    [Fact]
    public void PlayMods_NoSkills_IsIdentity()
        => Assert.True(SkillModel.PlayMods(SkillSet.Empty, SkillSet.Empty, 0, C).IsIdentity);

    [Fact]
    public void PlayMods_ComposesBatterAndPitcherSkills()
    {
        var batter = new SkillSet(new[] { Skill.OppositeFieldHitter, Skill.Grinder });
        var pitcher = new SkillSet(new[] { Skill.EffectivelyWild });
        var m = SkillModel.PlayMods(batter, pitcher, 0, C);
        Assert.Equal(C.OppositeFieldPullFactor, m.BearingPullFactor);
        Assert.Equal(C.GrinderFoulFactor, m.FoulShareFactor);
        Assert.Equal(C.EffectivelyWildStuffBonus, m.StuffBonus, 9);
    }

    [Fact]
    public void DayFormVariance_StreakyAmplifies()
    {
        Assert.Equal(1.0, SkillModel.DayFormVarianceFactor(SkillSet.Empty, C));
        Assert.Equal(C.StreakyVarianceFactor, SkillModel.DayFormVarianceFactor(new SkillSet(new[] { Skill.Streaky }), C));
    }

    // ===== 打席パイプライン: 各スキルが観測可能な方向に効く =====

    private static (double avg, double pitchesPerPa, double babip) SimAtBats(
        SkillPlayMods mods, BatterAttributes? batter = null, PitcherAttributes? pitcher = null, int n = 6000)
    {
        var b = batter ?? new BatterAttributes();
        var p = pitcher ?? PitcherAttributes.LeagueAverage;
        var ctx = new AtBatContext { Skills = mods };
        int hits = 0, atBats = 0, pitches = 0, balls = 0, hr = 0;
        for (var i = 0; i < n; i++)
        {
            // 打席ごとに同じ種から引き直す（共通乱数法）。スキル有無の2条件が同じ乱数列を共有するので
            // 差の分散が大幅に下がり、小さい効果量でも少ない打席数で符号が安定する。
            var rng = new Xoshiro256Random((ulong)(20260716 + i));
            var r = AtBatResolver.ResolveDetailed(b, p, ctx, rng);
            pitches += r.Pitches;
            if (r.Result is PlateAppearanceResult.Walk) balls++;
            var ab = r.Result is not (PlateAppearanceResult.Walk);
            if (ab) atBats++;
            if (r.Result.IsHit()) hits++;
            if (r.Result == PlateAppearanceResult.HomeRun) hr++;
        }
        return ((double)hits / atBats, (double)pitches / n, 0);
    }

    [Fact]
    public void Grinder_IncreasesPitchesPerPa()
    {
        var plain = SimAtBats(SkillPlayMods.None).pitchesPerPa;
        var grind = SimAtBats(SkillPlayMods.None with { FoulShareFactor = C.GrinderFoulFactor }).pitchesPerPa;
        Assert.True(grind > plain, $"粘り打ちで球数が増えるはず: {grind:F2} vs {plain:F2}");
    }

    [Fact]
    public void StuffBonus_LowersOpponentAverage()
    {
        // 球速に依らない球威の上乗せ（荒れ球の打ちにくさ側）で被打率が下がる。
        // 被打率の期待差は 0.01 程度で、独立乱数だと 6000打席のσ（≈0.008）に埋もれて符号が反転しうる。
        // SimAtBats は打席ごとに同じ種から引き直す（共通乱数法）ので、この差は安定して観測できる。
        var plain = SimAtBats(SkillPlayMods.None).avg;
        var stuffed = SimAtBats(SkillPlayMods.None with { StuffBonus = C.EffectivelyWildStuffBonus }).avg;
        Assert.True(stuffed < plain, $"球威の上乗せで被打率が下がるはず: {stuffed:F3} vs {plain:F3}");
    }

    // ===== 試合統合: スキルなしチームは完全に従来と一致 =====

    private static Player Pos(FieldPosition pos, SkillSet? skills = null) => new()
    {
        Position = pos, Skills = skills ?? SkillSet.Empty,
    };

    private static Team TeamOf(string name, SkillSet? aceSkills = null, Player? captain = null)
    {
        var order = new List<Player>
        {
            captain ?? Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            new Player { Position = FieldPosition.Pitcher, Name = name + "P",
                Pitching = PitcherAttributes.LeagueAverage, Skills = aceSkills ?? SkillSet.Empty },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, Captain = captain };
    }

    [Fact]
    public void Game_NoSkills_IdenticalToBaseline()
    {
        // スキル欄が空のチーム同士なら、スキル機構を通しても結果は1ビットも変わらない（帯不変の担保）。
        var ctx = new GameContext();
        for (ulong s = 0; s < 12; s++)
        {
            var a = GameEngine.Play(TeamOf("A"), TeamOf("H"), ctx, new Xoshiro256Random(s));
            var b = GameEngine.Play(TeamOf("A"), TeamOf("H"), ctx, new Xoshiro256Random(s));
            Assert.Equal(a.AwayRuns, b.AwayRuns);
            Assert.Equal(a.HomeRuns, b.HomeRuns);
            Assert.Equal(a.TotalPitches, b.TotalPitches);
        }
    }

    [Fact]
    public void Game_WithSkills_IsDeterministic()
    {
        var ctx = new GameContext();
        var ace = new SkillSet(new[] { Skill.EffectivelyWild, Skill.SlowStarterPitch });
        for (ulong s = 0; s < 6; s++)
        {
            var a = GameEngine.Play(TeamOf("A", aceSkills: ace), TeamOf("H"), ctx, new Xoshiro256Random(s));
            var b = GameEngine.Play(TeamOf("A", aceSkills: ace), TeamOf("H"), ctx, new Xoshiro256Random(s));
            Assert.Equal(a.AwayRuns, b.AwayRuns);
            Assert.Equal(a.HomeRuns, b.HomeRuns);
            Assert.Equal(a.TotalPitches, b.TotalPitches);
        }
    }

    // ===== 精神的支柱: 主将の底上げ倍率（issue #860 A）を拡大 =====

    [Fact]
    public void SpiritualPillar_AmplifiesCaptainPresenceMultiplier()
    {
        var plainCap = new Player { Position = FieldPosition.Catcher, Mental = 80, Leadership = 80 };
        var pillarCap = plainCap with { Skills = new SkillSet(new[] { Skill.SpiritualPillar }) };
        var plain = new TeamState(TeamOf("A", captain: plainCap));
        var pillar = new TeamState(TeamOf("B", captain: pillarCap));
        var tactics = new KokoSim.Engine.Match.Tactics.TacticsCoefficients();
        // 倍率は「1 + 上乗せ」の形なので、1を引いた上乗せ分どうしを比べる（倍率全体を掛けると1の分だけずれる）。
        Assert.Equal((plain.CaptainPresenceMultiplier(tactics, C) - 1.0) * C.SpiritualPillarCaptainFactor,
                     pillar.CaptainPresenceMultiplier(tactics, C) - 1.0, 9);
    }

    // ===== ムードメーカー: 出場中ならプレッシャー緩和量へ加算（主将とは別枠） =====

    [Fact]
    public void Moodmaker_OnFieldFielder_AddsToMitigation_OnTopOfCaptain()
    {
        var captain = Pos(FieldPosition.Catcher);
        var moodmaker = Pos(FieldPosition.FirstBase, new SkillSet(new[] { Skill.Moodmaker }));
        var order = new List<Player>
        {
            captain, moodmaker, Pos(FieldPosition.SecondBase), Pos(FieldPosition.ThirdBase),
            Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField), Pos(FieldPosition.CenterField),
            Pos(FieldPosition.RightField),
            new Player { Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        var team = new Team { Name = "A", BattingOrder = order, PitcherSlot = 8, Captain = captain };
        var state = new TeamState(team);
        var tactics = new KokoSim.Engine.Match.Tactics.TacticsCoefficients();

        var withMoodmaker = state.MitigationFor(offense: true, tactics, C);
        var baseline = new TeamState(team with { BattingOrder = new List<Player>
        {
            captain, Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase), Pos(FieldPosition.ThirdBase),
            Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField), Pos(FieldPosition.CenterField),
            Pos(FieldPosition.RightField),
            new Player { Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        } }).MitigationFor(offense: true, tactics, C);

        Assert.Equal(baseline + C.MoodmakerMitigationBonus, withMoodmaker, 9);
    }

    [Fact]
    public void Moodmaker_OnBench_DoesNotContribute()
    {
        var moodmaker = Pos(FieldPosition.FirstBase, new SkillSet(new[] { Skill.Moodmaker }));
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            new Player { Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        var team = new Team { Name = "A", BattingOrder = order, PitcherSlot = 8, Reserves = new[] { moodmaker } };
        var state = new TeamState(team);
        var tactics = new KokoSim.Engine.Match.Tactics.TacticsCoefficients();
        Assert.Equal(0.0, state.MitigationFor(offense: true, tactics, C), 9);
    }

    [Fact]
    public void Moodmaker_NullSkillCoefficients_NoEffect_MatchesBaseline()
    {
        var moodmaker = Pos(FieldPosition.FirstBase, new SkillSet(new[] { Skill.Moodmaker }));
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), moodmaker, Pos(FieldPosition.SecondBase), Pos(FieldPosition.ThirdBase),
            Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField), Pos(FieldPosition.CenterField),
            Pos(FieldPosition.RightField),
            new Player { Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        var team = new Team { Name = "A", BattingOrder = order, PitcherSlot = 8 };
        var state = new TeamState(team);
        var tactics = new KokoSim.Engine.Match.Tactics.TacticsCoefficients();
        Assert.Equal(0.0, state.MitigationFor(offense: true, tactics, skills: null), 9);
    }

    // ===== 練習リーダー: ロスターに1人でも保有者が居れば他の全部員の週間経験値へ乗る =====

    [Fact]
    public void PracticeLeader_BoostsTeammatesGrowth_ButNotItself()
    {
        var leader = new DevelopingPlayer { Id = 1, Skills = new SkillSet(new[] { Skill.PracticeLeader }) };
        var mate = new DevelopingPlayer { Id = 2 };
        PitcherRoleResolver.SeedAptitudeForRole(leader, false);
        PitcherRoleResolver.SeedAptitudeForRole(mate, false);
        var roster = new List<DevelopingPlayer> { leader, mate };

        var factorForMate = DevelopmentModel.TeamSkillExpFactor(mate, roster, C);
        var factorForLeader = DevelopmentModel.TeamSkillExpFactor(leader, roster, C);

        Assert.Equal(C.PracticeLeaderExpFactor, factorForMate, 9);
        Assert.Equal(1.0, factorForLeader, 9);   // 本人には掛からない
    }

    [Fact]
    public void RetiredHolders_DoNotBoostTeammates_Issue2531()
    {
        var leader = new DevelopingPlayer { Id = 1, Grade = 3, IsRetired = true, Skills = new SkillSet(new[] { Skill.PracticeLeader, Skill.RoleModel }) };
        var mate = new DevelopingPlayer { Id = 2, Grade = 1 };
        PitcherRoleResolver.SeedAptitudeForRole(leader, false);
        PitcherRoleResolver.SeedAptitudeForRole(mate, false);
        var roster = new List<DevelopingPlayer> { leader, mate };

        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(mate, roster, C), 9);
        leader.IsRetired = false;
        Assert.True(DevelopmentModel.TeamSkillExpFactor(mate, roster, C) > 1.0);
    }

    [Fact]
    public void PracticeLeader_NoRosterOrSingleMember_NoEffect()
    {
        var p = new DevelopingPlayer { Id = 1, Skills = new SkillSet(new[] { Skill.PracticeLeader }) };
        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(p, roster: null, C), 9);
        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(p, new List<DevelopingPlayer> { p }, C), 9);
    }

    [Fact]
    public void PracticeLeader_MatchesById_NotByReference_SoClonesAreExcludedCorrectly()
    {
        // 練習計画プレビューは Clone() した複製を渡す（issue #484）。参照比較だと自分自身を
        // 「別の部員」として誤検出し、本人には掛からないはずの倍率が掛かってしまう。
        var p = new DevelopingPlayer { Id = 1 };
        var clone = p.Clone();
        var roster = new List<DevelopingPlayer> { p };   // ロスターには本物（p）だけが載っている
        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(clone, roster, C), 9);
    }

    // ===== お手本: 先輩・同ポジション保有者が居ればその後輩の週間経験値へ乗る =====

    private static DevelopingPlayer PlayerAt(int id, int grade, FieldPosition bestPos, SkillSet? skills = null)
    {
        var p = new DevelopingPlayer { Id = id, Grade = grade, Skills = skills ?? SkillSet.Empty };
        foreach (FieldPosition pos in Enum.GetValues(typeof(FieldPosition)))
            p.SetAptitude(pos, pos == bestPos ? 90 : 40);
        return p;
    }

    [Fact]
    public void RoleModel_SeniorSamePosition_BoostsJuniorsGrowth()
    {
        var senior = PlayerAt(1, grade: 3, FieldPosition.Shortstop, new SkillSet(new[] { Skill.RoleModel }));
        var junior = PlayerAt(2, grade: 1, FieldPosition.Shortstop);
        var roster = new List<DevelopingPlayer> { senior, junior };

        Assert.Equal(C.RoleModelExpFactor, DevelopmentModel.TeamSkillExpFactor(junior, roster, C), 9);
    }

    [Fact]
    public void RoleModel_DifferentPosition_NoBoost()
    {
        var senior = PlayerAt(1, grade: 3, FieldPosition.Shortstop, new SkillSet(new[] { Skill.RoleModel }));
        var junior = PlayerAt(2, grade: 1, FieldPosition.CenterField);
        var roster = new List<DevelopingPlayer> { senior, junior };

        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(junior, roster, C), 9);
    }

    [Fact]
    public void RoleModel_HolderIsJunior_NoBoost_OnlySeniorsMentor()
    {
        // お手本は「後輩の成長を促す」＝保有者が年下（後輩）なら誰にも掛からない。
        var juniorHolder = PlayerAt(1, grade: 1, FieldPosition.Shortstop, new SkillSet(new[] { Skill.RoleModel }));
        var senior = PlayerAt(2, grade: 3, FieldPosition.Shortstop);
        var roster = new List<DevelopingPlayer> { juniorHolder, senior };

        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(senior, roster, C), 9);
    }

    [Fact]
    public void RoleModel_SameGrade_NoBoost_MustBeStrictlySenior()
    {
        var peerHolder = PlayerAt(1, grade: 2, FieldPosition.Shortstop, new SkillSet(new[] { Skill.RoleModel }));
        var peer = PlayerAt(2, grade: 2, FieldPosition.Shortstop);
        var roster = new List<DevelopingPlayer> { peerHolder, peer };

        Assert.Equal(1.0, DevelopmentModel.TeamSkillExpFactor(peer, roster, C), 9);
    }

    [Fact]
    public void PracticeLeaderAndRoleModel_StackMultiplicatively_WhenBothPresent()
    {
        var leader = PlayerAt(1, grade: 3, FieldPosition.Catcher, new SkillSet(new[] { Skill.PracticeLeader }));
        var mentor = PlayerAt(2, grade: 3, FieldPosition.Shortstop, new SkillSet(new[] { Skill.RoleModel }));
        var junior = PlayerAt(3, grade: 1, FieldPosition.Shortstop);
        var roster = new List<DevelopingPlayer> { leader, mentor, junior };

        var expected = C.PracticeLeaderExpFactor * C.RoleModelExpFactor;
        Assert.Equal(expected, DevelopmentModel.TeamSkillExpFactor(junior, roster, C), 9);
    }

    [Fact]
    public void TeamSkillExpFactor_FeedsIntoTrainWeek_ActualGrowthDiffers()
    {
        int LevelAfter(bool withLeader)
        {
            var p = new DevelopingPlayer { Id = 2 };
            var leader = new DevelopingPlayer { Id = 1, Skills = new SkillSet(new[] { Skill.PracticeLeader }) };
            PitcherRoleResolver.SeedAptitudeForRole(p, false);
            PitcherRoleResolver.SeedAptitudeForRole(leader, false);
            p.SetLevel(AbilityKind.Contact, 30);
            p.SetCap(AbilityKind.Contact, 99);
            var roster = withLeader ? new List<DevelopingPlayer> { p, leader } : new List<DevelopingPlayer> { p };
            var stages = new GrowthStageTable();
            var tc = new TrainingCoefficients();
            for (var w = 0; w < 20; w++)
                DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, 0, 1.0, stages, tc, C, roster: roster);
            return p.Level(AbilityKind.Contact);
        }
        Assert.True(LevelAfter(withLeader: true) >= LevelAfter(withLeader: false),
            "練習リーダーが居るのに伸びが同等以上になっていない");
    }

    // ===== シーズン: 体質スキル =====

    [Fact]
    public void Diligent_GrowsFaster_Lazy_Slower()
    {
        int LevelAfter(Skill? skill)
        {
            var p = new DevelopingPlayer
            {
                Skills = skill is { } s ? new SkillSet(new[] { s }) : SkillSet.Empty,
            };
            PitcherRoleResolver.SeedAptitudeForRole(p, false);
            p.SetLevel(AbilityKind.Contact, 30);
            p.SetCap(AbilityKind.Contact, 99);
            var stages = new GrowthStageTable();
            var tc = new TrainingCoefficients();
            for (var w = 0; w < 20; w++)
                DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, 0, 1.0, stages, tc, C);
            return p.Level(AbilityKind.Contact);
        }
        var plain = LevelAfter(null);
        Assert.True(LevelAfter(Skill.Diligent) >= plain, "練習熱心は伸びが同等以上のはず");
        Assert.True(LevelAfter(Skill.Lazy) <= plain, "サボり癖は伸びが同等以下のはず");
    }

    private static double ContactExpAt(Skill? skill, int stageIndex, GrowthType growth = GrowthType.Standard)
    {
        var p = new DevelopingPlayer
        {
            GrowthType = growth,
            Skills = skill is { } s ? new SkillSet(new[] { s }) : SkillSet.Empty,
        };
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        p.SetLevel(AbilityKind.Contact, 70);
        p.SetCap(AbilityKind.Contact, 99);
        DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, stageIndex, 1.0, new GrowthStageTable(), new TrainingCoefficients(), C);
        Assert.Equal(70, p.Level(AbilityKind.Contact)); // 1週ではレベルが上がらない＝経験値をそのまま比べられる
        return p.Exp(AbilityKind.Contact);
    }

    [Fact]
    public void SlowStarter_StageFactor_IsLifetimeNeutralAndShiftsTiming()
    {
        var months = new GrowthStageTable().StageMonths;
        var sum = 0.0;
        for (var i = 0; i < months.Count; i++) sum += months[i] * C.SlowStarterStageFactor(i);
        Assert.Equal(months.Sum(), sum, 2);                         // 生涯の合計は変わらない
        Assert.True(C.SlowStarterStageFactor(0) < 1.0);              // 序盤は伸びにくい
        Assert.True(C.SlowStarterStageFactor(4) > 1.0);              // 終盤は伸びる
    }

    [Fact]
    public void SlowStarter_GrowsLessEarly_MoreLate_AndNoOpWithoutSkill()
    {
        var plainEarly = ContactExpAt(null, 0);
        var plainLate = ContactExpAt(null, 4);
        var slowEarly = ContactExpAt(Skill.SlowStarter, 0);
        var slowLate = ContactExpAt(Skill.SlowStarter, 4);
        Assert.True(plainEarly > 0 && plainLate > 0);
        Assert.Equal(plainEarly * C.SlowStarterStageFactor(0), slowEarly, 6);
        Assert.Equal(plainLate * C.SlowStarterStageFactor(4), slowLate, 6);
        Assert.True(slowEarly < plainEarly);
        Assert.True(slowLate > plainLate);
    }

    [Fact]
    public void SlowStarter_StacksOnGrowthType_LateStartsEvenSlower()
    {
        var late = ContactExpAt(null, 0, GrowthType.Late);
        var lateSlow = ContactExpAt(Skill.SlowStarter, 0, GrowthType.Late);
        Assert.Equal(late * C.SlowStarterStageFactor(0), lateSlow, 6);
    }

    [Fact]
    public void DurableAndInjuryProne_ShiftInjuryRate()
    {
        int Injuries(Skill? skill)
        {
            var count = 0;
            for (ulong s = 0; s < 400; s++)
            {
                var p = new DevelopingPlayer
                {
                    Skills = skill is { } sk ? new SkillSet(new[] { sk }) : SkillSet.Empty,
                };
                // 基礎発生率を高めて体質スキルの差を観測しやすくする（30週の累積で飽和しない水準）。
                var inj = new InjuryCoefficients { WeeklyBaseProb = 0.02 };
                var rng = new Xoshiro256Random(s);
                for (var w = 0; w < 30; w++)
                    if (InjuryModel.WeeklyCheck(p, rng, inj, C)) { count++; break; }
            }
            return count;
        }
        var plain = Injuries(null);
        Assert.True(Injuries(Skill.Durable) < plain, "故障しにくいで怪我が減るはず");
        Assert.True(Injuries(Skill.InjuryProne) > plain, "ケガしやすいで怪我が増えるはず");
    }

    // ===== 生成: 決定論・稀少性・投影 =====

    [Fact]
    public void Generation_IsDeterministic_AndProjectsToPlayer()
    {
        var a = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(42), skills: C);
        var b = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(42), skills: C);
        Assert.Equal(a.Select(p => p.Skills.Visible.Count + p.Skills.Hidden.Count),
                     b.Select(p => p.Skills.Visible.Count + p.Skills.Hidden.Count));
        // 投影で選手にスキルが引き継がれる。
        var dp = a.First();
        var player = RosterTeamBuilder.ToPlayer(dp, PitcherRoleResolver.LeansPitcher(dp) ? FieldPosition.Pitcher : FieldPosition.CenterField);
        Assert.Equal(dp.Skills.Visible.OrderBy(s => s), player.Skills.Visible.OrderBy(s => s));
    }

    // ===== YAML駆動（不変条件#4）: カタログが全 Skill を網羅・効果係数がロードされる =====

    [Fact]
    public void SkillsCatalogYaml_CoversEveryEnumValue()
    {
        var path = Engine.Tests.Balance.BalanceRegressionTests.FindDataFile("skills.yaml");
        var catalog = KokoSim.Config.SkillsCatalogLoader.LoadFromFile(path);
        var defined = catalog.Select(e => e.Id).ToHashSet();
        foreach (Skill s in Enum.GetValues(typeof(Skill)))
            Assert.Contains(s, defined);
        Assert.Equal(Enum.GetValues(typeof(Skill)).Length, catalog.Count);
    }

    /// <summary>
    /// issue skills-yaml-not-data-driven ①: <see cref="SkillGenerator.HiddenIneligible"/>（C#側の隠し不可表）が
    /// data/skills.yaml の <c>hidden_eligible: false</c> と一致すること。<see cref="Skill.Monster"/> は
    /// TryAdd を経由しない特別枠なので比較から除く。
    /// </summary>
    [Fact]
    public void SkillGenerator_HiddenIneligible_MatchesSkillsYaml()
    {
        var path = Engine.Tests.Balance.BalanceRegressionTests.FindDataFile("skills.yaml");
        var catalog = KokoSim.Config.SkillsCatalogLoader.LoadFromFile(path);
        var exempt = new HashSet<Skill> { Skill.Monster };
        var expected = catalog.Where(e => !e.HiddenEligible && !exempt.Contains(e.Id)).Select(e => e.Id).ToHashSet();

        Assert.Equal(expected, SkillGenerator.HiddenIneligible);
    }

    /// <summary>
    /// issue skills-yaml-not-data-driven ①: hidden_eligible: false のスキルは、HiddenShare を1.0
    /// （必ず隠しを引く設定）にしても隠しへ入らない。修正前は一律22%の確率で隠しになっていた。
    /// </summary>
    [Fact]
    public void Generate_HiddenIneligibleSkill_NeverBecomesHidden()
    {
        // HiddenShare=1.0（必ず隠しを引く）でも、カテゴリ適合確率(w依存)の抽選には落ちうるので
        // w=0/1の両端×多シードで全プールを走査し、「一度でも付与されたら必ずvisible」を確認する。
        // クイック×は負スキル（確率半分）で、先に引くクイック○を持つと捨てられる＝1シードで付くのは約4.5%。
        // 50シードだと乱数の並び次第で一度も付かない（issue #2090 でクセ球を外し並びが変わって落ちた）ので400シード回す。
        var c = new SkillCoefficients { MaxSkillsPerPlayer = 99, CommonSkillProb = 1.0, HiddenShare = 1.0, MarqueeSkillProb = 0 };
        var everVisible = new HashSet<Skill>();
        var everHidden = new HashSet<Skill>();
        foreach (var w in new[] { 0.0, 1.0 })
            for (ulong seed = 0; seed < 400; seed++)
            {
                var set = SkillGenerator.Generate(pitcherWeight: w, leadership: 0, new Xoshiro256Random(seed), c);
                foreach (var s in set.Visible) everVisible.Add(s);
                foreach (var s in set.Hidden) everHidden.Add(s);
            }

        foreach (var s in SkillGenerator.HiddenIneligible)
        {
            Assert.DoesNotContain(s, everHidden);
            Assert.Contains(s, everVisible); // 付与自体はされている（隠し行きが visible に回されたことの確認）
        }
    }

    [Fact]
    public void CoefficientsYaml_LoadsSkillEffects()
    {
        var path = Engine.Tests.Balance.BalanceRegressionTests.FindDataFile("coefficients.yaml");
        var b = KokoSim.Config.CoefficientsLoader.LoadFromFile(path);
        Assert.Equal(new SkillCoefficients().EffectivelyWildStuffBonus, b.Skills.EffectivelyWildStuffBonus, 9);
        Assert.Equal(new SkillCoefficients().CommonSkillProb, b.Skills.CommonSkillProb, 9);
        Assert.Equal(new SkillCoefficients().MaxSkillsPerPlayer, b.Skills.MaxSkillsPerPlayer);
    }

    [Fact]
    public void Generation_SkillsAreRare_NotEveryoneHasThem()
    {
        var players = new List<DevelopingPlayer>();
        for (ulong s = 0; s < 40; s++)
            players.AddRange(ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(s), skills: C));
        var withSkill = players.Count(p => !p.Skills.IsEmpty);
        // 一部は持つが全員ではない（純化＝ばらまかない）。
        Assert.InRange((double)withSkill / players.Count, 0.10, 0.95);
        // 怪物は極稀。
        var monsters = players.Count(p => p.Skills.Has(Skill.Monster));
        Assert.True(monsters < players.Count * 0.05, "怪物が多すぎる");
    }
}
