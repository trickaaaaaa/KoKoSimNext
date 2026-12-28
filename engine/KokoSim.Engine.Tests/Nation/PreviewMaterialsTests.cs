using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 大会展望の紹介文の材料（issue #2099）。①見えない能力を読まない（選球眼の漏れ）②増えた特徴で選んだ選手は
/// その特徴でチーム1番 ③成績を材料にした文は成績を使う大会でだけ出る ④増えた材料が実際に選ばれ、特定の特徴に偏らない。
/// </summary>
public sealed class PreviewMaterialsTests
{
    private static readonly PreviewPhrases Phrases = PreviewPhrasesParser.Parse(
        File.ReadAllText(TestData.Find("preview-phrases.yaml")))
        .WithSkillNames(SkillCatalogParser.Parse(
                File.ReadAllText(TestData.Find("skills.yaml")))
            .ToDictionary(e => e.Id, e => e.Name));

    private static readonly PreviewStage[] AllStages = System.Enum.GetValues<PreviewStage>();

    /// <summary>強さ20〜95の学校（校風6種が混ざる）。</summary>
    private static List<School> Schools(int count)
        => Enumerable.Range(0, count).Select(i => new School
        {
            Id = 3000 + i, Name = $"材料{i + 1}高校", PrefectureId = 0,
            Strength = 95 - i * 75.0 / System.Math.Max(1, count - 1),
            Style = (SchoolStyle)(i * 5 % 6),
        }).ToList();

    private static Team MapPlayers(Team t, System.Func<Player, Player> f) => t with
    {
        BattingOrder = t.BattingOrder.Select(f).ToList(),
        Reserves = t.Reserves.Select(f).ToList(),
        StartingPitcher = t.StartingPitcher is { } sp ? f(sp) : null,
    };

    private static List<Player> Members(Team t)
        => t.BattingOrder.Concat(t.Reserves)
            .Concat(t.StartingPitcher is { } sp ? new[] { sp } : System.Array.Empty<Player>()).Distinct().ToList();

    /// <summary>選手に背番号を成績の帰属キーとして振る（StrengthTeamFactory の使い捨て生成は SourceId を持たない）。</summary>
    private static Team WithIds(Team t) => MapPlayers(t, p => p with { SourceId = p.UniformNumber });

    /// <summary>1試合ぶんの打撃成績を帳簿に積む。</summary>
    private static void Bat(StatBook book, int id, int ab = 4, int hits = 1, int hr = 0, int bb = 0, int sb = 0)
        => book.FoldGame(new GameResult
        {
            AwayName = "a", HomeName = "h", AwayRuns = 0, HomeRuns = 0, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
            HomeBatting = new[]
            {
                new BattingLine(1, FieldPosition.CenterField, "x", ab + bb, ab, hits, 0, 0, hr, 0, bb, 0,
                    SourceId: id, StolenBases: sb),
            },
        }, managerIsAway: false);

    /// <summary>
    /// 能力の台帳で見えない能力（<see cref="AbilityVisibility.Hidden"/>）として載る能力を、全員そろって両端の値にしても
    /// 寸評・注目選手・紹介文が1文字も変わらない＝紹介文の材料に見えない能力を使っていない。隠しスキル・怪物の印も同じ。
    /// （#2099 以前は選球眼（Discipline）で注目選手の特徴「選球眼」を選んでいた＝ここが赤だった）
    /// </summary>
    [Fact]
    public void HiddenAbilities_DoNotChangeAnyText()
    {
        var hidden = AbilityCatalog.All.Where(a => a.Visibility == AbilityVisibility.Hidden).ToList();
        Assert.Contains(hidden, a => a.Id == "discipline");
        var field = Schools(24);
        foreach (var stage in new[] { PreviewStage.SummerPrefecture, PreviewStage.SummerKoshien })
        foreach (var school in field)
        {
            var baseTeam = WithIds(StrengthTeamFactory.ForSchool(school, 2));
            var book = new StatBook();
            foreach (var p in Members(baseTeam)) Bat(book, p.SourceId!.Value, hits: p.UniformNumber % 3, bb: p.UniformNumber % 4);
            string Text(Team team)
            {
                var r = TournamentPreviewBuilder.Rate(school);
                var pick = PreviewWriter.ChooseNotable(team, r.Pitching > r.Batting,
                    PreviewWriter.UsesStats(stage) ? p => book.Get(p.SourceId!.Value) : null);
                return pick.Player.UniformNumber + "|" + pick.Trait + "|"
                    + PreviewWriter.PlayerBlurb(pick, 5, stage, 2, Phrases, PreviewWriter.PlayerNote(pick, 5, stage, 2, Phrases)) + "|"
                    + PreviewWriter.SchoolNote(school, r, team, pick, PreviewWriter.UsesStats(stage) ? book : null, stage, 5, 2, Phrases);
            }
            var expected = Text(baseTeam);
            foreach (var a in hidden)
            foreach (var v in new[] { a.ExtremeLow, a.ExtremeHigh, a.Low, a.High })
                Assert.True(expected == Text(MapPlayers(baseTeam, p => a.Apply(p, v))),
                    $"{school.Name}（{stage}）: 見えない能力 {a.Id}={v} で文が変わった");
            // 性格の統率傾向（台帳の外）・隠しスキル・怪物の印も読まない
            var other = MapPlayers(baseTeam, p => p with
            {
                Leadership = 99, Phenom = PhenomType.AllRound,
                Skills = new SkillSet(p.Skills.Visible, new[] { Skill.ClutchHitter, Skill.Moodmaker, Skill.Monster }),
            });
            Assert.Equal(expected, Text(other));
        }
    }

    /// <summary>能力で選ぶ特徴は、台帳で「見える」能力だけ。捕手のリード（書くと捕手だと言ってしまう）も使わない。</summary>
    [Fact]
    public void AbilityTraits_AreShownAbilities_WithoutCatcherLead()
    {
        foreach (var t in PreviewWriter.AbilityTraits)
        {
            var a = AbilityCatalog.Get(t.AbilityId);
            Assert.Equal(AbilityVisibility.Shown, a.Visibility);
            Assert.NotEqual("catcher_lead", a.Id);
        }
    }

    /// <summary>
    /// 能力で選んだ特徴は、その能力でチーム1番の選手（同点なら背番号の若い選手）。実際の学校（強弱・校風）で確かめ、
    /// 増えた特徴はどれも1回以上選ばれる（選ばれなければ性質の確認が空振りになるので、その特徴だけ抜きん出た選手を置く）。
    /// </summary>
    [Fact]
    public void AbilityPick_IsTheTeamsBestInThatAbility()
    {
        var seen = new HashSet<string>();
        void Check(Team team, string label)
        {
            var pick = PreviewWriter.ChooseNotable(team, pitcherLed: false);
            if (pick.Ace) return;
            var t = PreviewWriter.AbilityTraits.Single(x => x.Trait == pick.Trait);
            var best = Members(team).Max(t.Value);
            Assert.True(t.Value(pick.Player) == best, $"{label}: {pick.Trait} で選んだ選手がチーム1番でない（{t.Value(pick.Player)} < {best}）");
            seen.Add(pick.Trait);
        }
        foreach (var s in Schools(120)) Check(StrengthTeamFactory.ForSchool(s, 3), s.Name);

        // その特徴だけ抜きん出た選手を1人置くと、その選手がその特徴で選ばれる
        var weak = Schools(40).Last();
        foreach (var t in PreviewWriter.AbilityTraits)
        {
            var team = StrengthTeamFactory.ForSchool(weak, 3);
            var star = team.BattingOrder[3];
            var boosted = MapPlayers(team, p => p == star ? AbilityCatalog.Get(t.AbilityId).Apply(p, AbilityCatalog.ExtremeHighLevel) : p);
            var pick = PreviewWriter.ChooseNotable(boosted, pitcherLed: false);
            Assert.Equal(t.Trait, pick.Trait);
            Assert.Equal(star.UniformNumber, pick.Player.UniformNumber);
            Check(boosted, weak.Name + "+" + t.Trait);
        }
        Assert.Superset(PreviewWriter.AbilityTraits.Select(t => t.Trait).ToHashSet(), seen);
    }

    /// <summary>
    /// エースの水準は、型の上乗せを受けた割合ぶんだけ差し引いた地力になる（自校の投手は投手らしさの割合だけ上乗せを受けている・issue #2535）。
    /// 全量を引くと、割合の低い自校のエースほど実際より低く出る。
    /// </summary>
    [Theory]
    [InlineData(PitcherArchetype.Finesse, "ace.finesse")]
    [InlineData(PitcherArchetype.Pinpoint, "ace.pinpoint")]
    [InlineData(PitcherArchetype.BreakingBallArtist, "ace.artist")]
    public void AcePick_SubtractsOnlyTheShareOfTheArchetypeOffsetItReceived(PitcherArchetype type, string trait)
    {
        const double Ground = 50;
        var (_, dc, _, dr) = PitcherArchetypes.Offsets(type, new PitcherArchetypeCoefficients());
        var team = StrengthTeamFactory.ForSchool(Schools(40).Last(), 3);
        var ace = team.UsesDh ? team.StartingPitcher! : team.BattingOrder[team.PitcherSlot];
        foreach (var weight in new[] { 0.3, 0.7, 1.0 })
        {
            var built = MapPlayers(team, p => p != ace ? p : p with
            {
                Pitching = p.Pitching with
                {
                    Archetype = type, ArchetypeWeight = weight,
                    Control = (int)System.Math.Round(Ground + dc * weight), PitchRank = (int)System.Math.Round(Ground + dr * weight),
                },
            });
            var pick = PreviewWriter.ChooseNotable(built, pitcherLed: true);
            Assert.Equal(trait, pick.Trait);
            Assert.InRange(pick.Level, Ground - 0.51, Ground + 0.51);   // 能力は整数＝丸めの分だけ
        }
    }

    /// <summary>成績で選んだ特徴は、その成績でチーム1番の選手（打率は規定打数に届いた選手の中で）。数字は実際の成績。</summary>
    [Fact]
    public void StatPick_IsTheTeamsLeaderInThatStat()
    {
        var school = Schools(40).Last();   // 弱い学校＝能力の特徴の点が低く、成績の特徴が勝ちやすい
        var team = WithIds(StrengthTeamFactory.ForSchool(school, 3));
        var ids = Members(team).Select(p => p.SourceId!.Value).ToList();
        foreach (var t in PreviewWriter.StatTraits)
        {
            var book = new StatBook();
            foreach (var id in ids) for (var g = 0; g < 5; g++) Bat(book, id, hits: 1);   // 全員 打率.250・5試合
            var leader = ids[4];
            var second = ids[6];
            for (var g = 0; g < 5; g++)
            {
                switch (t.Trait)
                {
                    case "hr": Bat(book, leader, hits: 1, hr: 1); if (g < 2) Bat(book, second, hits: 1, hr: 1); break;
                    case "avg": Bat(book, leader, ab: 4, hits: 4); Bat(book, second, ab: 4, hits: 3); break;
                    case "sb": Bat(book, leader, sb: 2); Bat(book, second, sb: 1); break;
                    case "eye": Bat(book, leader, bb: 3); Bat(book, second, bb: 2); break;
                }
            }
            var pick = PreviewWriter.ChooseNotable(team, pitcherLed: false, p => book.Get(p.SourceId!.Value));
            Assert.Equal(t.Trait, pick.Trait);
            Assert.Equal(leader, pick.Player.SourceId);
            var lead = t.Value(book.Get(leader)!.Batting)!.Value;
            Assert.All(ids, id =>
            {
                var v = t.Value(book.Get(id)!.Batting);
                Assert.True(v is null || v <= lead, $"{t.Trait}: {id} が {v} で選んだ選手（{lead}）より上");
            });
            Assert.Equal(t.Text(book.Get(leader)!.Batting), pick.Stat);
            var text = PreviewWriter.PlayerBlurb(pick, 3, PreviewStage.SummerKoshien, 2, Phrases);
            Assert.Contains("県予選では", text);
            Assert.Contains(pick.Stat!, text);
        }
    }

    /// <summary>
    /// 成績を材料にした文（成績で選ぶ特徴・予選のチーム成績・エースの防御率と奪三振・登板の分け方）は、
    /// 成績を使う大会（甲子園・秋の地区大会・神宮・センバツ）でだけ出る。県大会では帳簿を渡しても出ない。
    /// </summary>
    [Fact]
    public void StatMaterials_AppearOnlyInStagesWithStats()
    {
        var field = Schools(12);
        // 全校の全員が5試合で大当たり（成績の材料が必ず当てはまる）
        StatBook Hot(Team t)
        {
            var book = new StatBook();
            foreach (var p in Members(t))
                for (var g = 0; g < 5; g++) Bat(book, p.SourceId!.Value, ab: 4, hits: 3, hr: 1, bb: 2, sb: 2);
            return book;
        }
        var teams = field.ToDictionary(s => s.Id, s => WithIds(StrengthTeamFactory.ForSchool(s, 2)));
        var books = teams.ToDictionary(kv => kv.Key, kv => Hot(kv.Value));
        var statWords = new System.Text.RegularExpressions.Regex(@"県予選では|秋の大会では|この秋は|\d+(本塁打|本の|盗塁|個の|四球|試合)|打率\.|防御率");
        foreach (var stage in AllStages)
        {
            var p = TournamentPreviewBuilder.Build("t", field, berths: 1, "次", yearIndex: 2,
                teamProvider: (s, _) => teams[s.Id], statsForSchool: id => books[id], stage: stage, phrases: Phrases);
            var details = field.Select(s => TournamentPreviewBuilder.BuildRosterFor(s, field, 1, 2,
                (x, _) => teams[x.Id], stage, Phrases, statsForSchool: id => books[id]).TeamBlurb).ToList();
            var texts = p.Contenders.Select(c => c.Blurb).Concat(p.NotablePlayers.Select(n => n.Blurb)).Concat(details).ToList();
            if (PreviewWriter.UsesStats(stage))
                Assert.Contains(texts, t => t.Contains(PreviewWriter.PeriodPhrase(stage)));
            else
                foreach (var t in texts)
                    Assert.False(statWords.IsMatch(t), $"{stage}: 成績の無い大会で「{statWords.Match(t).Value}」: {t}");
        }
    }

    /// <summary>展望の一覧と1校詳細は、成績を材料にする大会でも同じ寸評・同じ紹介文（同じ帳簿を渡す）。</summary>
    [Fact]
    public void ListAndDetail_AgreeWithStats()
    {
        var field = Schools(16);
        var teams = field.ToDictionary(s => s.Id, s => WithIds(StrengthTeamFactory.ForSchool(s, 2)));
        var books = teams.ToDictionary(kv => kv.Key, kv =>
        {
            var book = new StatBook();
            foreach (var p in Members(kv.Value))
                for (var g = 0; g < 4; g++) Bat(book, p.SourceId!.Value, hits: (p.UniformNumber + g) % 4, hr: p.UniformNumber % 5 == 0 ? 1 : 0,
                    bb: p.UniformNumber % 3, sb: p.UniformNumber % 4 == 0 ? 1 : 0);
            return book;
        });
        var p = TournamentPreviewBuilder.Build("甲子園", field, 1, "", 2, (s, _) => teams[s.Id], id => books[id],
            PreviewStage.SummerKoshien, Phrases);
        foreach (var c in p.Contenders)
        {
            var school = field.First(s => s.Name == c.Name);
            var detail = TournamentPreviewBuilder.BuildRosterFor(school, field, 1, 2, (s, _) => teams[s.Id],
                PreviewStage.SummerKoshien, Phrases, statsForSchool: id => books[id]);
            Assert.StartsWith(c.Blurb, detail.TeamBlurb);
            Assert.EndsWith(p.NotablePlayers.First(n => n.SchoolName == c.Name).Blurb, detail.TeamBlurb);
        }
    }

    /// <summary>
    /// 見える特殊能力は見どころとして名前で書く。打者の紹介に投手の特殊能力（クイック○など）は書かない
    /// ＝投手もできると言ってしまう。名前を持たない語彙（Fallback）なら書かない。
    /// </summary>
    [Fact]
    public void VisibleSkill_IsWrittenInBaseballWords_NotByName()
    {
        var batter = new Player { Name = "打者", Skills = new SkillSet(new[] { Skill.QuickDelivery, Skill.ClutchHitter }) };
        var note = PreviewWriter.PlayerNote(new PreviewWriter.Pick(batter, "power", 80, 80, false), 1, PreviewStage.SummerPrefecture, 1, Phrases);
        Assert.Contains(note, Phrases.Pool("player.skill.ClutchHitter"));
        Assert.DoesNotContain("チャンス○", note);
        Assert.DoesNotContain("特殊能力", note);
        Assert.DoesNotContain("クイック", note);

        var onlyPitching = batter with { Skills = new SkillSet(new[] { Skill.QuickDelivery }) };
        Assert.Equal("", PreviewWriter.PlayerNote(new PreviewWriter.Pick(onlyPitching, "power", 80, 80, false), 1, PreviewStage.SummerPrefecture, 1, Phrases));
        Assert.Equal("", PreviewWriter.PlayerNote(new PreviewWriter.Pick(batter, "power", 80, 80, false), 1, PreviewStage.SummerPrefecture, 1, PreviewPhrases.Fallback));

        var ace = new Player { Name = "エース", Skills = new SkillSet(new[] { Skill.QuickDelivery }) };
        var any = Enumerable.Range(1, 40).Select(seed =>
            PreviewWriter.PlayerNote(new PreviewWriter.Pick(ace, "ace.finesse", 70, 70, true), seed, PreviewStage.SummerPrefecture, 1, Phrases)).ToList();
        Assert.Contains(any, n => Phrases.Pool("player.skill.QuickDelivery").Contains(n));
        Assert.DoesNotContain(any, n => n.Contains("クイック○") || n.Contains("特殊能力"));
    }

    /// <summary>エースの名前は名字で書く。同じ名字の選手がベンチにいればフルネーム（#3427）。</summary>
    [Fact]
    public void AceName_UsesSurname_AndFullNameWhenTheBenchSharesIt()
    {
        var ace = new Player { Name = "佐藤　太郎" };
        var other = new Player { Name = "鈴木　一郎" };
        var sameSurname = new Player { Name = "佐藤　次郎" };
        Assert.Equal("佐藤", PreviewWriter.AceName(ace, new[] { ace, other }));
        Assert.Equal("佐藤太郎", PreviewWriter.AceName(ace, new[] { ace, sameSurname }));
    }

    [Fact]
    public void AceName_UsesFullName_WhenTheBenchHasAPlayerWithTheSameFullName()
    {
        var ace = new Player { Name = "佐藤　太郎" };
        var twin = new Player { Name = "佐藤　太郎" };
        Assert.Equal("佐藤太郎", PreviewWriter.AceName(ace, new[] { ace, twin }));
    }

    /// <summary>線に届かない成績では書かない／強い言い方は強い線から（#3427）。</summary>
    [Fact]
    public void StatNotes_StrongWording_OnlyAtTheStrongLine()
    {
        Assert.Null(PreviewWriter.AverageKey(0.274));
        Assert.Equal("school.note.stat.avg", PreviewWriter.AverageKey(0.349));
        Assert.Equal("school.note.stat.avg.strong", PreviewWriter.AverageKey(0.350));
        Assert.Null(PreviewWriter.HomeRunKey(4, 5));
        Assert.Equal("school.note.stat.hr", PreviewWriter.HomeRunKey(5, 5));
        Assert.Equal("school.note.stat.hr", PreviewWriter.HomeRunKey(7, 5));
        Assert.Equal("school.note.stat.hr.strong", PreviewWriter.HomeRunKey(8, 5));
        Assert.Null(PreviewWriter.StealKey(14, 5));
        Assert.Equal("school.note.stat.sb", PreviewWriter.StealKey(15, 5));
        Assert.Equal("school.note.stat.sb", PreviewWriter.StealKey(19, 5));
        Assert.Equal("school.note.stat.sb.strong", PreviewWriter.StealKey(20, 5));
        Assert.Null(PreviewWriter.RunsAllowedKey(8, 5));
        Assert.Equal("school.note.stat.runs", PreviewWriter.RunsAllowedKey(7, 5));
        Assert.Equal("school.note.stat.runs", PreviewWriter.RunsAllowedKey(6, 5));
        Assert.Equal("school.note.stat.runs.strong", PreviewWriter.RunsAllowedKey(5, 5));
    }

    /// <summary>YAML の文は、どれも文として終わっている（途中で切れた文を出さない・#3427）。</summary>
    [Fact]
    public void Yaml_EveryPhraseEndsAsASentence()
    {
        var text = File.ReadAllLines(TestData.Find("preview-phrases.yaml"))
            .Select(l => l.Trim()).Where(l => l.StartsWith("- \"")).ToList();
        Assert.True(text.Count > 100);
        foreach (var l in text)
        {
            var body = l.Substring(3, l.Length - 4);
Assert.True(body.EndsWith("。"), l);
        }
    }

    /// <summary>センバツの成績の頭は、地区大会に出ていない学校（21世紀枠）にも嘘にならない（#3427）。</summary>
    [Fact]
    public void SenbatsuPeriodPhrase_DoesNotNameTheRegionalTournament()
    {
        Assert.DoesNotContain("地区大会", PreviewWriter.PeriodPhrase(PreviewStage.SenbatsuKoshien));
    }

    /// <summary>甲子園出場歴は、その大会のぶんだけ書く（#3427）。</summary>
    [Fact]
    public void KoshienHistory_IsWrittenForThatTournamentOnly()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2020);
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2023);
        book.RecordKoshienAppearance(1, KoshienKind.Spring, 2024);
        book.RecordKoshienAppearance(2, KoshienKind.Summer, 2024);
        var r1 = book.For(1);
        var r2 = book.For(2);

        var spring = KoshienHistoryWriter.Text(r1, PreviewStage.SenbatsuKoshien, "甲子園");
        Assert.Contains("初出場", spring);
        Assert.DoesNotContain("夏", spring);

        var summer = KoshienHistoryWriter.Text(r1, PreviewStage.SummerKoshien, "甲子園");
        Assert.Contains("3年ぶり2回目の出場", summer);
        Assert.DoesNotContain("春", summer);
        Assert.Contains("初出場", KoshienHistoryWriter.Text(r2, PreviewStage.SummerKoshien, "甲子園"));
        Assert.Equal("", KoshienHistoryWriter.Text(r2, PreviewStage.SenbatsuKoshien, "甲子園"));

        var prefecture = KoshienHistoryWriter.Text(r1, PreviewStage.SummerPrefecture, "甲子園");
        Assert.Contains("夏2回", prefecture);
        Assert.DoesNotContain("春", prefecture);

        var autumn = KoshienHistoryWriter.Text(r1, PreviewStage.Autumn, "甲子園");
        Assert.Contains("夏2回", autumn);
        Assert.Contains("春1回", autumn);
    }

    /// <summary>最高成績は春夏別に持つ。夏の優勝経験を春の文に書かない（#3427）。</summary>
    [Fact]
    public void KoshienHistory_BestResultIsPerSeason()
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(1, KoshienKind.Summer, 2020);
        book.RecordKoshienAppearance(1, KoshienKind.Spring, 2024);
        book.UpdateBestResult(1, BestResult.Champion, KoshienKind.Summer);
        var r = book.For(1);
        Assert.Contains("優勝経験", KoshienHistoryWriter.Text(r, PreviewStage.SummerKoshien, "甲子園"));
        Assert.DoesNotContain("優勝経験", KoshienHistoryWriter.Text(r, PreviewStage.SenbatsuKoshien, "甲子園"));
    }

    /// <summary>YAML のどの文にも「特殊能力」と、ゲームの内側の言葉を書かない（#3427）。</summary>
    [Fact]
    public void Yaml_HasNoSkillWord_NorInsiderTerms()
    {
        foreach (var k in Phrases.Keys)
        foreach (var line in Phrases.Pool(k))
            foreach (var w in new[] { "特殊能力", "戦力評価", "戦力値", "番手の評価", "堂々の1番手", "格付け", "無印", "部門", "自動生成" })
                Assert.False(line.Contains(w), $"{k}:「{line}」に {w}");
    }

    /// <summary>
    /// 出場校全体で、増えた材料（能力の特徴・学校の材料の一文）が実際に選ばれ、特定のものに偏らない（issue #2099 完了条件）。
    /// 全国生成の約670校を、実ゲームと同じ永続ロスター（NationRosters.TeamFor）で組んで数える。
    /// </summary>
    [Fact]
    public void Materials_AreActuallyUsed_AndSpreadOut()
    {
        var nation = NationGenerator.Generate(
            new SchoolNameVocab(), new NationCoefficients(), new KokoSim.Engine.Core.Xoshiro256Random(2026));
        var schools = nation.Schools.Where((_, i) => i % 6 == 0).ToList();
        var keyPhrases = new PreviewPhrases(Phrases.Keys.Where(k => k.Contains(".note."))
            .ToDictionary(k => k, k => (IReadOnlyList<string>)new[] { "<" + k + ">" }));
        // 学校ごとに独立（永続ロスターは学校ごとに作る）＝並列で組んで、結果は校の並び順のまま数える
        var picked = new (string Trait, string Note)[schools.Count];
        System.Threading.Tasks.Parallel.For(0, schools.Count, i =>
        {
            var s = schools[i];
            var team = new KokoSim.Engine.Nation.Roster.NationRosters(new KokoSim.Engine.Nation.Roster.AiRosterDeps()).TeamFor(s, 2);
            var r = TournamentPreviewBuilder.Rate(s);
            var pick = PreviewWriter.ChooseNotable(team, r.Pitching > r.Batting);
            picked[i] = (pick.Ace ? "ace" : pick.Trait,
                PreviewWriter.SchoolNote(s, r, team, pick, null, PreviewStage.SummerPrefecture, s.Id % 97 + 1, 2, keyPhrases));
        });
        var traits = picked.GroupBy(x => x.Trait).ToDictionary(g => g.Key, g => g.Count());
        var notes = picked.GroupBy(x => x.Note).ToDictionary(g => g.Key, g => g.Count());
        var n = schools.Count;
        // エース（投手力で採る学校＝約半数）は #2099 以前からの選び方。打者の特徴はどれも2割5分を超えない
        foreach (var (t, c) in traits.Where(kv => kv.Key != "ace"))
            Assert.True(c <= 0.25 * n, $"特徴 {t} が {100.0 * c / n:0}% に偏った");
        // 新しく足した能力の特徴のうち、走力と同じ値になりやすい盗塁・走塁を除いて、どれも選ばれる
        foreach (var t in new[] { "accuracy", "catch", "bunt", "mental" })
            Assert.True(traits.GetValueOrDefault(t) > 0, $"特徴 {t} が一度も選ばれない: " + string.Join(", ", traits.Select(kv => kv.Key + ":" + kv.Value)));
        // 学校の材料（成績の無い大会で使えるもの）はどれも選ばれ、どれも4割を超えない
        foreach (var k in new[] { "veteran", "young", "staff.deep", "staff.ace", "run", "defense" })
            Assert.True(notes.GetValueOrDefault("<school.note." + k + ">") > 0, $"材料 {k} が一度も選ばれない");
        Assert.True(notes.Any(kv => kv.Key.StartsWith("<school.note.ace.kmh.")), "エースの最速が一度も選ばれない");
        foreach (var (k, c) in notes.Where(kv => kv.Key != ""))
            Assert.True(c <= 0.4 * n, $"材料 {k} が {100.0 * c / n:0}% に偏った");
    }
}
