using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// 項目を足したときの写し忘れの見張り（issue #2610）。<see cref="DevelopingPlayer"/>・<see cref="Manager"/>・
/// <see cref="SaveState"/> の書き込める公開プロパティを型から引き、<b>全部を既定と違う値にしてから</b>セーブの往復・複製をして
/// 中身を比べる。足した項目は、保存する（複製する）か、下の除外の表に理由を書くまで赤になる。
/// </summary>
public sealed class SaveFieldGuardTests
{
    /// <summary>型ごとの「既定と違う値」。単純な型は <see cref="ObjectProbe.Different"/> が作る。</summary>
    private static readonly Dictionary<Type, object> Values = new()
    {
        [typeof(HiddenTraits)] = HiddenTraitCatalog.All.Aggregate(HiddenTraits.Empty, (h, d) => h.With(d.Id, d.Neutral + 0.5)),
        [typeof(SkillSet)] = new SkillSet(new[] { Skill.Grinder }, new[] { Skill.Monster }),
        [typeof(PersonalityReading)] = new PersonalityReading(0b0111, 0b0010),
        [typeof(ManagerContract)] = new ManagerContract { YearsDone = 2, HitMask = 0b10, Target = ContractTarget.Best8, AnnualFunds = 640, SummerCounted = true, LastYearKoshien = true },
        [typeof(SchoolStyleOffset)] = new SchoolStyleOffset(Contact: 1.5, PitchRank: -2.0),
        [typeof(TrainingPlan)] = new TrainingPlan
        {
            Preset = TrainingPreset.Custom,
            Allocations = new[] { new MenuAllocation(TrainingMenu.Batting, 120), new MenuAllocation(TrainingMenu.VelocityTraining, 60) },
        },
    };

    // ===== 部員 =====

    /// <summary>部員のうち、セーブに載せないと決めた項目。</summary>
    private static readonly Dictionary<string, string> PlayerNotSaved = new()
    {
        ["StyleOffset"] = "生成のときだけ使う校風の偏り（能力に反映済み・保存しない）",
    };

    /// <summary>全部の項目が既定と違う部員。1つでも既定のままなら、写し忘れに気づけないので例外にする。</summary>
    private static DevelopingPlayer FullPlayer()
    {
        var p = new DevelopingPlayer();
        foreach (var prop in ObjectProbe.Writable(typeof(DevelopingPlayer)))
        {
            var before = prop.GetValue(p);
            prop.SetValue(p, ObjectProbe.Different(prop.PropertyType, before, Values));
            Assert.False(Equals(before, prop.GetValue(p)), $"{prop.Name} を既定と違う値にできていない");
        }
        for (var i = 0; i < AbilityKinds.All.Length; i++)
        {
            var k = AbilityKinds.All[i];
            p.SetLevel(k, 31 + i);
            p.SetCap(k, 61 + i);
            p.AddExp(k, 1.25 + i);
            p.SetAbilityGrowthAptitude(k, 0.8 + i / 100.0);
        }
        foreach (FieldPosition pos in Enum.GetValues(typeof(FieldPosition)))
        {
            p.SetAptitude(pos, 21 + (int)pos);
            p.SetAptitudeCap(pos, 71 + (int)pos);
            p.AddAptitudeExp(pos, 0.5 + (int)pos);
        }
        p.LearnedPitches.Add(new LearnedPitch(PitchType.Slider, 3, 5) { FocusGain = 2, FocusExp = 1.75 });
        p.History.Add(new AbilitySample(2, 14, AbilityKinds.All.Select((_, i) => 40 + i).ToArray()));
        p.HiddenWordMarks[AbilityKinds.All[1]] = new HiddenWordMark(44, 57);
        return p;
    }

    /// <summary>書き込めない一覧・配列（公開の口が get だけのもの）も空のままになっていない。</summary>
    [Fact]
    public void FullPlayer_LeavesNothingAtItsDefault()
    {
        var full = ObjectProbe.Dump(FullPlayer());
        var fresh = ObjectProbe.Dump(new DevelopingPlayer());
        var same = typeof(DevelopingPlayer).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Select(f => f.Name.StartsWith("<", StringComparison.Ordinal) ? f.Name[1..f.Name.IndexOf('>')] : f.Name)
            .Where(name => Lines(full, name).SequenceEqual(Lines(fresh, name))).ToList();
        Assert.True(same.Count == 0, "既定のままの項目: " + string.Join(", ", same));

        static List<string> Lines(SortedDictionary<string, string> dump, string field)
            => dump.Where(x => x.Key == "." + field || x.Key.StartsWith("." + field + ".", StringComparison.Ordinal)
                || x.Key.StartsWith("." + field + "[", StringComparison.Ordinal)).Select(x => x.Key + "=" + x.Value).ToList();
    }

    [Fact]
    public void DevelopingPlayer_SaveRoundTrip_KeepsEveryField()
    {
        var p = FullPlayer();
        var back = DevelopingPlayerSaves.FromJson(DevelopingPlayerSaves.ToJson(p));

        var diff = ObjectProbe.Diff(p, back, k => PlayerNotSaved.Keys.Any(n => k == "." + n || k.StartsWith("." + n + ".", StringComparison.Ordinal)));
        Assert.True(diff.Count == 0, "セーブの往復で変わった項目（保存するか、除外の表に理由を書く）:\n" + string.Join("\n", diff));
        // 除外の表の名前が古くなっていない・もう保存しているのに載せたままになっていない
        foreach (var name in PlayerNotSaved.Keys)
            Assert.Contains(ObjectProbe.Diff(p, back), d => d.StartsWith("." + name, StringComparison.Ordinal));
    }

    [Fact]
    public void DevelopingPlayer_Clone_CopiesEveryField_AndSharesNoMutableList()
    {
        var p = FullPlayer();
        var c = p.Clone();

        var diff = ObjectProbe.Diff(p, c);
        Assert.True(diff.Count == 0, "複製で落ちた項目:\n" + string.Join("\n", diff));
        Assert.NotSame(p.LearnedPitches, c.LearnedPitches);
        Assert.NotSame(p.History, c.History);
        Assert.NotSame(p.HiddenWordMarks, c.HiddenWordMarks);
        c.SetLevel(AbilityKind.Contact, 99);
        Assert.NotEqual(99, p.Level(AbilityKind.Contact));
    }

    // ===== 監督 =====

    [Fact]
    public void Manager_SaveRoundTrip_KeepsEveryField()
    {
        var m = new Manager();
        foreach (var prop in ObjectProbe.Writable(typeof(Manager)))
        {
            // 学年は1〜3しか無い（読み込みで範囲に収める）
            var value = prop.Name == nameof(Manager.TeamManagerGrade) ? 3
                : ObjectProbe.Different(prop.PropertyType, prop.GetValue(m), Values);
            prop.SetValue(m, value);
        }
        var diff = ObjectProbe.Diff(m, CareerSaves.ManagerFromJson(CareerSaves.ManagerToJson(m)));
        Assert.True(diff.Count == 0, "セーブの往復で変わった項目:\n" + string.Join("\n", diff));
    }

    // ===== セーブ全体 =====

    /// <summary>
    /// 素材（<see cref="SaveTestFixtures.BuildRichState"/>）に無い項目の「既定と違う値」。単純な型は自動で作るので、
    /// ここに要るのは型だけでは作れないもの。
    /// </summary>
    private static readonly Dictionary<string, Func<object>> StateValues = new()
    {
        [nameof(SaveState.Tournament)] = SaveTestFixtures.BuildTournamentState,
        [nameof(SaveState.Koshien)] = SaveTestFixtures.BuildTournamentState,
        [nameof(SaveState.Senbatsu)] = SaveTestFixtures.BuildTournamentState,
        [nameof(SaveState.Summary)] = () => new SaveSummary("夏の大会前", 43, 2, 7, 1, 3) { Color = "#A52B2F" },
        [nameof(SaveState.Graduates)] = () =>
        {
            var roll = new GraduateRoll();
            roll.Add(new GraduateEntry(41, "中田　大祐", 1, 3));
            roll.Add(new GraduateEntry(52, "岩崎　幹太", 2, 4));
            return roll;
        },
        [nameof(SaveState.ManagerYear)] = () => new ManagerYearLog
        {
            Start = new[] { 31.25, 40.5, 28.75, 35.0, 22.5, 18.125 },
            Marks =
            {
                new ManagerYearMark(ManagerGrowthEventType.LessonFromBigLoss, new ManagerSkillChange(0, 3, 0, 0, 0)),
                new ManagerYearMark(ManagerGrowthEventType.ProObVisit, new ManagerSkillChange(0, 0, 0, 0.75, 1.5)),
            },
            PendingBigLoss = new BigLossStory
            {
                Area = CoachingArea.Defense, Game = "選手権神奈川大会3回戦、湘南学院高校に2−11", Fact1 = "失策が4つ。", Fact2 = "盗塁を3つ許しました。", Voice = "すみません。",
            },
        },
        [nameof(SaveState.NationOverlay)] = () =>
        {
            var overlay = new NationOverlay { ManagedSchoolId = 340, ManagerGeneratedName = "海浜工業" };
            overlay.Added.Add(new AddedSchool(4001, "旧任校", 13, 2, 58.25, 31.5));
            overlay.Renames[120] = "改名";
            return overlay;
        },
        [nameof(SaveState.NationSchools)] = () => new List<SchoolEvolutionState> { new(100, 61.25, 22.5), new(200, 48.75, 9.0) },
        [nameof(SaveState.SchoolColorOverrides)] = () => new Dictionary<int, TeamColors>
        {
            [200] = SaveTestFixtures.BuildRichState().TeamColorOverride!,
        },
        [nameof(SaveState.MatchRecords)] = () =>
        {
            var book = new MatchRecordBook();
            book.Add(new MatchRecord
            {
                SchoolId = 200, Year = 2, Kind = TournamentKind.Autumn, Month = 9, Day = 21, RoundName = "準決勝", OpponentId = 300,
                OwnName = "自校", OpponentName = "相手校", ManagerIsAway = true, OwnRuns = 7, OpponentRuns = 3, MercyEnded = true,
            });
            return book;
        },
        [nameof(SaveState.Analytics)] = () => AnalyticsSavesTests.Store(1),
        [nameof(SaveState.TraitTalks)] = () => new List<TraitTalkRecord> { new(3, TraitTalkTopic.HardButLow, 2, 61) },
        [nameof(SaveState.Tutorial)] = () => TutorialProgress.Restore(new[] { TutorialScene.FirstTournament }, dismissed: true),
        [nameof(SaveState.LastAutumnMatches)] = () => new List<BracketMatch>
        {
            new("決勝", 0, "北嶺", "校3", -1, 503, 5, 4, ManagerInvolved: true),
            new("準決勝", 1, "校3", "校7", 503, 507, 11, 1, ManagerInvolved: false, MercyEnded: true),
        },
        [nameof(SaveState.SenbatsuPlacings)] = () => new List<SchoolPlacing> { new(120, 2, 16) },
        [nameof(SaveState.LastRegionalMatches)] = () => new List<BracketMatch> { new("1回戦", 3, "校1", "校2", 501, 502, 2, 0, false) },
        [nameof(SaveState.BatteryInnings)] = () => new List<BatteryInningsEntry> { new(9, 2, 34.5), new(12, 2, 3.25) },
        [nameof(SaveState.ManagerPostings)] = () => new List<ManagerPosting>
        {
            new() { SchoolName = "旧任校", StartYearIndex = 1, EndYearIndex = 3, Wins = 40, Losses = 21, SummerAppearances = 2, SpringAppearances = 1 },
        },
        [nameof(SaveState.TrainingTemplates)] = () => new List<TrainingTemplate>
        {
            new("テンプレ1", (TrainingPlan)Values[typeof(TrainingPlan)]),
            new("テンプレ3", new TrainingPlan { Preset = TrainingPreset.DefenseFocus }),
        },
        [nameof(SaveState.MatchReplays)] = () =>
        {
            var book = new MatchReplayBook();
            var rng = new Xoshiro256Random(2610);
            book.Add(new MatchReplayRecord
            {
                Id = "y2-own-1", Year = 2, Reasons = NotableReason.OwnSchool, AwaySchoolId = -1, HomeSchoolId = 77,
                Away = new ReplayTeamSpec(StrengthTeamFactory.Create(58, "A", rng), null, null, null),
                Home = new ReplayTeamSpec(StrengthTeamFactory.Create(62, "B", rng), null, null, null),
            });
            return book;
        },
    };

    /// <summary>往復の見張りから外す項目。</summary>
    private static readonly Dictionary<string, string> StateNotCompared = new()
    {
        [nameof(SaveState.Version)] = "版は書き出すときに今の版になる（SaveCodecTests が見る）",
    };

    /// <summary>入れ子の中で、保存しないと決めた項目（場所の正規表現 → 理由）。</summary>
    private static readonly Dictionary<string, string> StateNotSaved = new()
    {
        [@"^NationRosters\[\d+\]\._players\[\d+\]\.Snapshot\.Position:"] = "全国の選手の守備位置は、AiTeamBuilder が選ぶたびに置き直す（先発・マウンド組は配置、控え野手は適性から。issue #1992・#2959）",
        [@"^NationRosters\[\d+\]\._players\[\d+\]\.Snapshot\.StyleOffset\."] = "校風の偏りは能力に反映済み。残してあるのはデバッグとテストのため",
    };

    [Fact]
    public void SaveState_RoundTrip_KeepsEveryProperty()
    {
        var state = SaveTestFixtures.BuildRichState();
        var fresh = new SaveState();
        var props = ObjectProbe.Writable(typeof(SaveState)).Where(p => !StateNotCompared.ContainsKey(p.Name)).ToList();
        var untouched = new List<string>();
        foreach (var p in props)
        {
            if (ObjectProbe.Diff(p.GetValue(fresh), p.GetValue(state)).Count > 0) continue;   // 素材がもう違う値にしている
            if (StateValues.TryGetValue(p.Name, out var make)) p.SetValue(state, make());
            else
            {
                try { p.SetValue(state, ObjectProbe.Different(p.PropertyType, p.GetValue(state), Values)); }
                catch (InvalidOperationException) { untouched.Add($"{p.Name}（{p.PropertyType.Name}）"); continue; }
            }
            Assert.True(ObjectProbe.Diff(p.GetValue(fresh), p.GetValue(state)).Count > 0, p.Name + " を既定と違う値にできていない");
        }
        Assert.True(untouched.Count == 0, "既定のままの項目（素材か StateValues に値を足す）: " + string.Join(", ", untouched));

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var back, out var err), err);

        var all = props.SelectMany(p => ObjectProbe.Diff(p.GetValue(state), p.GetValue(back)).Select(d => p.Name + d)).ToList();
        var lost = all.Where(d => !StateNotSaved.Keys.Any(k => System.Text.RegularExpressions.Regex.IsMatch(d, k))).ToList();
        // もう違いが出ない除外は消す（保存するようになったのに載せたままだと、また落としても気づけない）
        Assert.All(StateNotSaved.Keys, k => Assert.Contains(all, d => System.Text.RegularExpressions.Regex.IsMatch(d, k)));
        // 同じ項目が選手や学校の人数ぶん並ぶので、添字を外して1種類ずつ出す
        var kinds = lost.GroupBy(d => System.Text.RegularExpressions.Regex.Replace(d.Split(": ")[0], @"\[[^\]]*\]", "[]"))
            .Select(g => $"{g.Key}（{g.Count()}件）例 {g.First()}").ToList();
        Assert.True(lost.Count == 0, "セーブの往復で変わった項目:\n" + string.Join("\n", kinds));
    }
}
