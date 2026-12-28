using System.IO;
using System.Text.RegularExpressions;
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
/// 大会展望の文の並び方（issue #3427）: 同じ画面に並ぶ4人の文が重ならない・同じことを2回言わない・事実を優先する・
/// 秋の成績をその学校が出た大会の名前で書く・開幕前に「未出場」と書かない。
/// </summary>
public sealed class PreviewTextRulesTests
{
    private static readonly PreviewPhrases Phrases = PreviewPhrasesParser.Parse(
        File.ReadAllText(TestData.Find("preview-phrases.yaml")));

    /// <summary>どの部品から来たか分かるように、文を「&lt;置き場#番号&gt;」に置き換えた語彙（本数は本物と同じ）。</summary>
    private static readonly PreviewPhrases Marked = new(Phrases.Keys.ToDictionary(k => k,
        k => (IReadOnlyList<string>)Phrases.Pool(k).Select((_, i) => $"<{k}#{i}>").ToList()));

    private static List<string> Parts(string text) => Regex.Matches(text, "<([^>]+)>").Select(m => m.Groups[1].Value).ToList();

    private static List<School> Field(int count, int pref = 0, int salt = 0)
        => Enumerable.Range(0, count).Select(i => new School
        {
            Id = 5000 + salt * 1000 + i, Name = $"並び{i + 1}高校", PrefectureId = pref < 0 ? i % 47 : pref,
            Strength = 95 - i * 70.0 / System.Math.Max(1, count - 1) + salt % 5,
            Style = (SchoolStyle)((i * 5 + salt) % 6),
        }).ToList();

    private static System.Func<School, int, Team> Rosters()
    {
        var rosters = new KokoSim.Engine.Nation.Roster.NationRosters(new KokoSim.Engine.Nation.Roster.AiRosterDeps());
        return (s, year) => rosters.TeamFor(s, year);
    }

    private static Team WithIds(Team t)
    {
        static Player Id(Player p) => p with { SourceId = p.UniformNumber };
        return t with
        {
            BattingOrder = t.BattingOrder.Select(Id).ToList(), Reserves = t.Reserves.Select(Id).ToList(),
            StartingPitcher = t.StartingPitcher is { } sp ? Id(sp) : null,
        };
    }

    private static void Bat(StatBook book, int id, int ab = 4, int hits = 1, int hr = 0, int sb = 0)
        => book.FoldGame(new GameResult
        {
            AwayName = "a", HomeName = "h", AwayRuns = 0, HomeRuns = 0, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
            HomeBatting = new[] { new BattingLine(1, FieldPosition.CenterField, "x", ab, ab, hits, 0, 0, hr, 0, 0, 0, SourceId: id, StolenBases: sb) },
        }, managerIsAway: false);

    // ===== 番号の写し方 =====

    [Theory]
    [InlineData(4, 8, 10)] [InlineData(8, 6, 5)] [InlineData(4, 8, 8)] [InlineData(5, 7, 9)] [InlineData(6, 6, 6)]
    public void Spread_IsOneToOne_AndTheFirstFourShareNoPart(int a, int b, int c)
    {
        var all = Enumerable.Range(0, a * b * c).Select(k => PreviewWriter.Spread(k, a, b, c)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        var four = all.Take(4).ToList();
        Assert.Equal(4, four.Select(x => x.A).Distinct().Count());
        Assert.Equal(4, four.Select(x => x.B).Distinct().Count());
        Assert.Equal(4, four.Select(x => x.C).Distinct().Count());
    }

    /// <summary>
    /// 展望に並ぶ ◎○▲ の4校・注目選手4人は、どの部品も重ならない（以前は、注目選手4人の結びが重なった大会が30回中28回あった）。
    /// </summary>
    [Theory]
    [InlineData(PreviewStage.SummerPrefecture)]
    [InlineData(PreviewStage.SummerKoshien)]
    [InlineData(PreviewStage.Regional)]
    [InlineData(PreviewStage.SenbatsuKoshien)]
    public void TheFourOnTheSameScreen_ShareNoPhrase(PreviewStage stage)
    {
        var seen = 0;
        for (var salt = 0; salt < 3; salt++)
        for (var year = 1; year <= 10; year++)
        {
            var field = Field(49, pref: -1, salt);
            var p = TournamentPreviewBuilder.Build("t", field, berths: 1, "次", yearIndex: year, stage: stage, phrases: Marked);
            foreach (var texts in new[] { p.NotablePlayers.Select(n => n.Blurb), p.Contenders.Select(c => c.Blurb) })
            {
                var parts = texts.SelectMany(Parts).ToList();
                var dup = parts.GroupBy(x => x).FirstOrDefault(g => g.Count() > 1);
                Assert.True(dup is null, $"{stage} {year}年目: {dup?.Key} が {dup?.Count()} 回出た");
                seen += parts.Count;
            }
            Assert.Equal(4, p.NotablePlayers.Count);
        }
        Assert.True(seen > 500);
    }

    /// <summary>同じ年でも、大会が違えば本命の書き出し・注目選手の結びがいつも同じにはならない（夏の県大会→甲子園）。</summary>
    [Fact]
    public void DifferentTournamentsInTheSameYear_DoNotShareTheirWording()
    {
        var field = Field(49, pref: -1);
        var same = 0;
        for (var year = 1; year <= 20; year++)
        {
            string First(PreviewStage stage) => Parts(TournamentPreviewBuilder.Build("t", field, 1, "次", year, stage: stage, phrases: Marked).Contenders[0].Blurb)[0];
            if (First(PreviewStage.SummerPrefecture) == First(PreviewStage.SummerKoshien)) same++;
        }
        Assert.True(same <= 8, $"20年のうち {same} 年で、本命の書き出しが同じ");
    }

    // ===== 同じことを2回言わない =====

    /// <summary>見出しの看板の語を、描写で繰り返さない（「四球を出さないエース。四球で崩れず…」）。</summary>
    [Fact]
    public void HeadAndBody_DoNotRepeatTheSameWord()
    {
        var words = new[]
        {
            new[] { "直球", "真っすぐ", "速球", "球の速さ", "球速", "本格派" }, new[] { "四球" }, new[] { "制球", "コントロール", "コース", "四隅" },
            new[] { "変化球", "決め球" }, new[] { "緩急", "遅い球", "タイミング" }, new[] { "大崩れ", "安定" },
            new[] { "長打", "遠く", "本塁打", "アーチ" }, new[] { "安打", "ミート", "打率" }, new[] { "足", "脚", "俊足", "快足" },
            new[] { "肩" }, new[] { "走塁" }, new[] { "正確" }, new[] { "守備" }, new[] { "捕球" }, new[] { "バント" }, new[] { "盗塁" },
            new[] { "落ち着", "動じ", "肝" },
        };
        foreach (var bodyKey in Phrases.Keys.Where(k => k.StartsWith("player.body.")))
        {
            var trait = bodyKey.Substring("player.body.".Length);
            var heads = Phrases.Keys.Where(k => k == "player.head." + trait || k.StartsWith("player.head." + trait + ".") && k.Count(c => c == '.') == trait.Count(c => c == '.') + 3)
                .SelectMany(k => Phrases.Pool(k)).ToList();
            Assert.NotEmpty(heads);
            foreach (var group in words.Where(g => heads.Any(h => g.Any(h.Contains))))
            foreach (var line in Phrases.Pool(bodyKey))
                Assert.False(group.Any(line.Contains) && heads.Any(h => group.Any(h.Contains) && group.Any(line.Contains)),
                    $"{bodyKey}:「{line}」が見出しと同じ語（{string.Join("・", group)}）");
        }
    }

    /// <summary>特徴と校風が同じことを言う組は、締めを標準の言い方に替える。</summary>
    [Fact]
    public void Close_IsNotTheSameThingAsTheBody()
    {
        for (var salt = 0; salt < 6; salt++)
        {
            var field = Field(200, salt: salt);
            foreach (var text in TournamentPreviewBuilder.SchoolBlurbsFor(field, 1, PreviewStage.SummerPrefecture, 2, Marked).Values)
            {
                var p = string.Join(" ", Parts(text));
                Assert.False(p.Contains("body.spike.def") && p.Contains("close.defense"), p);
                Assert.False(p.Contains("body.hole.bat") && p.Contains("close.power"), p);
                Assert.False(p.Contains("body.spike.pitch") && p.Contains("close.ace"), p);
            }
        }
    }

    /// <summary>事実の一文がある学校は締めを、選手は描写を省く（短い文をつながりなく並べない）。</summary>
    [Fact]
    public void FactsReplaceTheGenericSentence()
    {
        var (schoolNotes, playerNotes) = (0, 0);
        var field = Field(200);
        var rosters = Rosters();   // 実際のゲームと同じ名簿（特殊能力・完投型のエースが居る）
        foreach (var s in field)
        {
            var parts = Parts(TournamentPreviewBuilder.BuildRosterFor(s, field, 1, 2, rosters, PreviewStage.SummerPrefecture, Marked).TeamBlurb);
            var hasNote = parts.Any(p => p.StartsWith("school.note."));
            Assert.NotEqual(hasNote, parts.Any(p => p.StartsWith("school.close.")));
            var hasPlayerNote = parts.Any(p => p.StartsWith("player.note.") || p.StartsWith("player.skill."));
            Assert.NotEqual(hasPlayerNote, parts.Any(p => p.StartsWith("player.body.")));
            Assert.Equal(7, parts.Count);   // 書き出し・特徴・材料か締め・導入・見出し・材料か描写・結び
            if (hasNote) schoolNotes++;
            if (hasPlayerNote) playerNotes++;
        }
        Assert.True(schoolNotes > 50 && playerNotes >= 3, $"材料のある学校 {schoolNotes}・選手 {playerNotes}");
    }

    /// <summary>
    /// 並ぶ4校の材料の一文は、話の種類（学年・投手・打撃と足・守り）が分かれ、同じ数字の話は2校に出ない（以前は「エースが
    /// 一人で投げ抜いた」が3校、「チーム打率」が2校並んだ）。1校の詳細も一覧と同じ文になる。
    /// 成績は実際に試合をさせて作る（学校ごとに当てはまる材料が違う）。
    /// </summary>
    [Fact]
    public void TheFourSchools_TalkAboutDifferentThings()
    {
        var (same3, tournaments, written) = (0, 0, 0);
        for (var salt = 0; salt < 4; salt++)
        {
            var field = Field(49, pref: -1, salt);
            var teams = field.ToDictionary(s => s.Id, s => WithIds(StrengthTeamFactory.ForSchool(s, 2)));
            StatBook Played(School s)
            {
                var book = new StatBook();
                for (var g = 0; g < 5; g++)
                    book.FoldGame(GameEngine.Play(teams[s.Id], teams[field[20 + g * 4].Id], new GameContext { MercyRuleEnabled = true },
                        new KokoSim.Engine.Core.Xoshiro256Random((ulong)(s.Id * 10 + g))), managerIsAway: true);
                return book;
            }
            var books = new Dictionary<int, StatBook>();
            for (var year = 1; year <= 6; year++, tournaments++)
            {
                StatBook Book(int id) => books.TryGetValue(id, out var b) ? b : books[id] = Played(field.First(s => s.Id == id));
                var p = TournamentPreviewBuilder.Build("甲子園", field, 1, "", year, (s, _) => teams[s.Id], Book, PreviewStage.SummerKoshien, Marked);
                var keys = p.Contenders.Select(c => Parts(c.Blurb).FirstOrDefault(x => x.StartsWith("school.note."))).Where(x => x is not null)
                    .Select(x => x!.Substring(0, x.IndexOf('#'))).ToList();
                var topics = keys.Select(PreviewWriter.NoteTopic).ToList();
                Assert.True(topics.Count == topics.Distinct().Count(), $"{year}年目: 同じ話が2校に出た: {string.Join("、", topics)}");
                written += keys.Count;
                if (keys.Count > 0 && keys.Select(PreviewWriter.NoteKind).GroupBy(x => x).Max(g => g.Count()) >= 3) same3++;

                foreach (var c in p.Contenders)
                    Assert.StartsWith(c.Blurb, TournamentPreviewBuilder.BuildRosterFor(field.First(s => s.Id == c.SchoolId), field, 1, year,
                        (s, _) => teams[s.Id], PreviewStage.SummerKoshien, Marked, statsForSchool: Book).TeamBlurb);
            }
        }
        Assert.True(written >= tournaments * 3, $"材料の一文が {tournaments} 大会で {written} 校にしか出ていない");
        Assert.True(same3 * 5 <= tournaments, $"{tournaments} 大会のうち {same3} 大会で、4校中3校以上が同じ種類の話");
    }

    /// <summary>並ぶ4人のうち、完投の話・変化球の数の話は1人ずつまで（強い学校のエースはほとんどが当てはまる）。</summary>
    [Fact]
    public void TheFourPlayers_DoNotAllTalkAboutStamina()
    {
        var seen = 0;
        for (var salt = 0; salt < 6; salt++)
        for (var year = 1; year <= 10; year++)
        {
            var p = TournamentPreviewBuilder.Build("夏", Field(200, salt: salt), 1, "甲子園", year, stage: PreviewStage.SummerPrefecture, phrases: Marked);
            var parts = p.NotablePlayers.SelectMany(n => Parts(n.Blurb)).ToList();
            foreach (var kind in new[] { "player.note.ace.stamina", "player.note.ace.repertoire" })
            {
                var n = parts.Count(x => x.StartsWith(kind));
                Assert.True(n <= 1, $"{kind} が {n} 人");
                seen += n;
            }
        }
        Assert.True(seen >= 5, $"60大会で {seen} 回しか出ていない");
    }

    // ===== 6角形と食い違わない（#3428） =====

    /// <summary>
    /// 「看板」は6角形で一番高い軸（4点差まで）、「課題」は一番低い軸だけ。差が6点以内なら、そろっていると書く。
    /// 3軸とも80点以上の学校には「課題」を書かない（打撃90の学校に「得点力に課題」と書いていた）。
    /// 実際の学校の値で確かめる（以前は学校の強さと校風からの見積もりで書いていて、打撃が一番高いのに「課題は打線」が出た）。
    /// </summary>
    [Fact]
    public void Profile_NeverContradictsTheHexagon()
    {
        var seen = new Dictionary<string, int>();
        var rosters = Rosters();
        for (var strength = 25; strength <= 95; strength += 5)
        for (var i = 0; i < 24; i++)
        {
            var school = new School { Id = 7000 + strength * 100 + i, Name = "形", PrefectureId = i % 47, Strength = strength, Style = (SchoolStyle)(i % 6) };
            var r = TeamRating.From(ScoutedTeamProfile.Compute(rosters(school, 2), new TeamStrengthCoefficients()));
            var axes = new Dictionary<string, int> { ["bat"] = r.Batting, ["pitch"] = r.Pitching, ["def"] = r.Defense };
            // 前の学校と重ならないように別の形へ回されたときも、食い違わない
            var profile = PreviewWriter.Profile(r, i % 2 == 0 ? null : new HashSet<string> { PreviewWriter.Profile(r) });
            seen[profile] = seen.GetValueOrDefault(profile) + 1;
            var (high, low) = (axes.Values.Max(), axes.Values.Min());
            if (profile == "balanced") { Assert.True(high - low <= 6 || low >= 80, $"{r}: 差があるのに「そろっている」"); continue; }
            var parts = profile.Split('.');
            if (parts[0] == "spike") Assert.True(axes[parts[1]] >= high - 4 && axes[parts[1]] > low, $"{r}: {profile}");
            else Assert.True(axes[parts[1]] == low && low < 80, $"{r}: {profile}");
        }
        Assert.True(seen.Count >= 5, "形が偏っている: " + string.Join("、", seen));
    }

    /// <summary>強い学校ほど打撃は投手より低く出る。値の高低だけで決めると上位校がほぼ全部「課題は打線」になるので、偏らないことを見張る。</summary>
    [Fact]
    public void StrongSchools_AreNotAllDescribedTheSameWay()
    {
        var rosters = Rosters();
        var profiles = Enumerable.Range(0, 120).Select(i => new School { Id = 9000 + i, Name = "強豪", PrefectureId = i % 47, Strength = 84 + i % 12, Style = (SchoolStyle)(i % 6) })
            .Select(s => TeamRating.From(ScoutedTeamProfile.Compute(rosters(s, 2), new TeamStrengthCoefficients()))).ToList();
        var most = profiles.GroupBy(r => PreviewWriter.Profile(r)).Max(g => g.Count());
        Assert.True(most <= profiles.Count * 0.6, "同じ形に偏っている: " + string.Join("、", profiles.GroupBy(r => PreviewWriter.Profile(r)).Select(g => g.Key + " " + g.Count())));
        var aces = profiles.Count(PreviewWriter.PitcherLed);
        Assert.InRange(aces, profiles.Count * 0.2, profiles.Count * 0.8);
    }

    /// <summary>並ぶ4校が、そろって同じ「看板」「課題」にならない（多くて2校。強い学校はどこも投手の軸が高い）。</summary>
    [Fact]
    public void TheFourSchools_DoNotShareTheSameStrength()
    {
        var rosters = Rosters();
        for (var salt = 0; salt < 12; salt++)
        {
            var field = Field(49, pref: -1, salt);
            var p = TournamentPreviewBuilder.Build("甲子園", field, 1, "", 2, rosters, stage: PreviewStage.SummerKoshien, phrases: Marked);
            var bodies = p.Contenders.Select(c => Parts(c.Blurb).Single(x => x.StartsWith("school.body.")).Split('#')[0]).ToList();
            Assert.True(bodies.GroupBy(b => b).All(g => g.Count() <= 2), string.Join("、", bodies));
            foreach (var c in p.Contenders)   // 1校の詳細も同じ文
                Assert.StartsWith(c.Blurb, TournamentPreviewBuilder.BuildRosterFor(field.First(s => s.Id == c.SchoolId), field, 1, 2, rosters, PreviewStage.SummerKoshien, Marked).TeamBlurb);
        }
    }

    /// <summary>展望の戦力（6角形）は、練習試合の相手画面と同じ計算（<see cref="ScoutedTeamProfile.Compute"/>）。一覧と1校詳細でも同じ。</summary>
    [Fact]
    public void Hexagon_IsTheSameMeasureAsThePracticeOpponent()
    {
        var field = Field(49, pref: -1);
        var c = new TeamStrengthCoefficients();
        var p = TournamentPreviewBuilder.Build("t", field, 1, "", 2, stage: PreviewStage.SummerKoshien, phrases: Phrases);
        Assert.Equal(4, p.Contenders.Count);
        foreach (var contender in p.Contenders)
        {
            var school = field.First(s => s.Id == contender.SchoolId);
            var expected = ScoutedTeamProfile.Compute(StrengthTeamFactory.ForSchool(school, 2), c);
            Assert.Equal(expected, contender.Strength);
            var detail = TournamentPreviewBuilder.BuildRosterFor(school, field, 1, 2, stage: PreviewStage.SummerKoshien, phrases: Phrases);
            Assert.Equal(expected, detail.Strength);
            Assert.StartsWith(contender.Blurb, detail.TeamBlurb);
        }
    }

    // ===== 舞台に合った言い方 =====

    /// <summary>県を勝ち抜いた・選ばれた学校が集まる大会では、下位の書き出しを県大会と分ける。</summary>
    [Fact]
    public void LowerSchools_OutsideThePrefecture_HaveTheirOwnOpenings()
    {
        var field = Field(49, pref: -1);
        foreach (var stage in new[] { PreviewStage.SummerKoshien, PreviewStage.SenbatsuKoshien, PreviewStage.Regional, PreviewStage.Jingu })
        {
            var parts = TournamentPreviewBuilder.SchoolBlurbsFor(field, 1, stage, 2, Marked).Values.SelectMany(Parts).ToList();
            Assert.Contains(parts, p => p.StartsWith("school.open.wide.bottom"));
            Assert.DoesNotContain(parts, p => p.StartsWith("school.open.lower") || p.StartsWith("school.open.bottom"));
        }
        Assert.DoesNotContain(TournamentPreviewBuilder.SchoolBlurbsFor(field, 1, PreviewStage.SummerPrefecture, 2, Marked).Values,
            t => t.Contains("school.open.wide."));
    }

    /// <summary>エースの最速は、球質タイプに合った言い回しで書く（変化球で打ち取る投手に「速球が武器」と書かない）。</summary>
    [Fact]
    public void AceKmh_FollowsThePitchersType()
    {
        foreach (var type in System.Enum.GetValues<PitcherArchetype>())
        {
            var key = PreviewWriter.AceKmhKey(type);
            Assert.Contains(key, Phrases.Keys);
            if (type is not (PitcherArchetype.Power or PitcherArchetype.Flamethrower))
                Assert.All(Phrases.Pool(key), l => Assert.DoesNotContain("速球", l));
        }
    }

    // ===== 秋の成績の大会名・開幕前 =====

    [Theory]
    [InlineData("福岡県", false, "秋の九州大会", "九州大会")]
    [InlineData("福岡県", true, "秋の県大会", "県大会")]
    [InlineData("大阪府", true, "秋の府大会", "府大会")]
    [InlineData("大阪府", false, "秋の近畿大会", "近畿大会")]
    [InlineData("東京都", false, "秋の東京都大会", "東京都大会")]
    [InlineData("東京都", true, "秋の東京都大会", "東京都大会")]
    [InlineData("北海道", false, "秋の北海道大会", "北海道大会")]
    public void SenbatsuPeriod_IsTheTournamentTheSchoolActuallyPlayed(string pref, bool century, string name, string shortName)
    {
        var id = PrefectureNames.Japanese.ToList().IndexOf(pref);
        Assert.Equal(name, SenbatsuQualifierName.For(id, century));
        Assert.Equal(shortName, SenbatsuQualifierName.Short(name));
    }

    /// <summary>センバツの紹介文と成績行は、その学校の大会名で書く。21世紀枠の学校に「地区大会」「九州大会」と書かない。</summary>
    [Fact]
    public void Senbatsu_TextAndStatLine_UseTheSchoolsOwnTournament()
    {
        var kyushu = PrefectureNames.Japanese.ToList().IndexOf("福岡県");
        var field = Field(32, pref: kyushu);
        var century = field[1].Id;
        var teams = field.ToDictionary(s => s.Id, s => WithIds(StrengthTeamFactory.ForSchool(s, 2)));
        StatBook Hot(Team t)
        {
            var book = new StatBook();
            foreach (var p in t.BattingOrder.Concat(t.Reserves)) for (var g = 0; g < 5; g++) Bat(book, p.SourceId!.Value, hits: 2, hr: 1, sb: 1);
            return book;
        }
        var books = teams.ToDictionary(kv => kv.Key, kv => Hot(kv.Value));
        string Period(int id) => SenbatsuQualifierName.For(kyushu, id == century);
        var preview = TournamentPreviewBuilder.Build("センバツ", field, 1, "", 2, (s, _) => teams[s.Id], id => books[id],
            PreviewStage.SenbatsuKoshien, Phrases, statPeriodLabel: "地区大会", periodForSchool: Period);
        Assert.Contains(preview.NotablePlayers, n => n.SchoolId != century && n.StatLine.Contains("九州大会"));
        foreach (var s in field)
        {
            var text = TournamentPreviewBuilder.BuildRosterFor(s, field, 1, 2, (x, _) => teams[x.Id], PreviewStage.SenbatsuKoshien, Phrases,
                statsForSchool: id => books[id], periodForSchool: Period).TeamBlurb;
            Assert.DoesNotContain("地区大会", text);
            Assert.DoesNotContain(s.Id == century ? "九州大会" : "県大会", text);
        }
        Assert.All(preview.NotablePlayers, n => Assert.DoesNotContain("地区大会", n.StatLine));
        Assert.All(preview.NotablePlayers.Where(n => n.SchoolId == century), n => Assert.DoesNotContain("九州大会", n.StatLine));
    }

    /// <summary>開幕前は「今大会 未出場」と書かない。チームが試合をした後に出ていない選手には書く。</summary>
    [Fact]
    public void BeforeTheFirstGame_NoOneIsMarkedAsNotPlayed()
    {
        var field = Field(16);
        var teams = field.ToDictionary(s => s.Id, s => WithIds(StrengthTeamFactory.ForSchool(s, 2)));
        TournamentPreview Of(System.Func<int, StatBook?> books, PreviewStage stage = PreviewStage.SummerPrefecture)
            => TournamentPreviewBuilder.Build("夏", field, 1, "甲子園", 2, (s, _) => teams[s.Id], books, stage, Phrases);
        // 甲子園・センバツは、予選の成績を計算し終わる前に開くと帳簿がまだ空＝このときも書かない
        foreach (var stage in new[] { PreviewStage.SummerPrefecture, PreviewStage.SummerKoshien, PreviewStage.SenbatsuKoshien, PreviewStage.Regional })
        foreach (var books in new System.Func<int, StatBook?>[] { _ => null, _ => new StatBook() })
            Assert.All(Of(books, stage).NotablePlayers, n => Assert.False(n.StatLine.Contains("未出場") || n.StatLine.Contains("未登板"), $"{stage}: {n.StatLine}"));

        var someone = new StatBook();
        Bat(someone, 9999);   // チームの誰かが出た＝試合は始まっている
        Assert.All(Of(_ => someone).NotablePlayers, n => Assert.True(n.StatLine.Contains("未出場") || n.StatLine.Contains("未登板"), n.StatLine));
    }
}
