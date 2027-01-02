using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Core;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// イベント表（data/events.yaml）のパーサと文言バリエーション（issue #609）。
/// Unity は YamlDotNet を持たず<b>この純パーサだけ</b>で正典を読むので、形が壊れると
/// 実ゲームのイベントが丸ごと消える（例外もテスト失敗も出ずに「何も起きない週送り」に戻る）。
/// </summary>
public sealed class EventTableTests
{
    private const string Sample = @"
events:
  - id: fixed_one
    kind: Fixed
    calendar_week: 18
    text: ""夏合宿。""
    variants:
      - lines:
          - who: coach
            say: ""切り上げますか。""
          - who: manager
            say: ""あと五本。""
      - lines:
          - who: narration
            say: ""日が落ちてもノックの音だけが響いていた。""
  - id: random_one
    kind: Random
    weight: 2.5
    cooldown_weeks: 6
    sets_annual_flag: once_a_year
    text: ""故障した。""
    variants:
      - lines:
          - who: player
            name: ""{player}""
            say: ""監督、すみません。#1 じゃなくてもいいです。""
";

    [Fact]
    public void Parse_ReadsEventsAndVariantsAndLines()
    {
        var events = EventTableParser.Parse(Sample);

        Assert.Equal(2, events.Count);

        var fixedOne = events[0];
        Assert.Equal("fixed_one", fixedOne.Id);
        Assert.Equal(EventKind.Fixed, fixedOne.Kind);
        Assert.Equal(18, fixedOne.CalendarWeek);
        Assert.Equal("夏合宿。", fixedOne.Text);
        // ★ 2通り目が1通り目の続きとして吸われないこと（インデントで所属を決める理由）。
        Assert.Equal(2, fixedOne.Variants.Count);
        Assert.Equal(2, fixedOne.Variants[0].Lines.Count);
        Assert.Single(fixedOne.Variants[1].Lines);
        Assert.Equal("coach", fixedOne.Variants[0].Lines[0].Who);
        Assert.Equal("あと五本。", fixedOne.Variants[0].Lines[1].Say);

        var randomOne = events[1];
        Assert.Equal(EventKind.Random, randomOne.Kind);
        Assert.Equal(2.5, randomOne.Weight, 6);
        Assert.Equal(6, randomOne.CooldownWeeks);
        Assert.Equal("once_a_year", randomOne.SetsAnnualFlag);
        Assert.Equal("{player}", randomOne.Variants[0].Lines[0].Name);
        // 引用符の中の # は行末コメントとして落とさない。
        Assert.Equal("監督、すみません。#1 じゃなくてもいいです。", randomOne.Variants[0].Lines[0].Say);
    }

    /// <summary>
    /// <c>kind:</c> の全種別が読めること。未知の語は <see cref="FormatException"/> で落ちる（Random へは落とさない）ので、
    /// 種別を足して <c>ParseKind</c> を直し忘れても黙って Random へ化けはしない。ただし<b>既知の語を別の種別へ
    /// 読み違える</b>と、週次抽選のプールに入り重み合計が変わって発火の乱数列までずれる（issue #610 で実際に踏んだ）。
    /// </summary>
    [Theory]
    [InlineData("Fixed", EventKind.Fixed)]
    [InlineData("Random", EventKind.Random)]
    [InlineData("Choice", EventKind.Choice)]
    [InlineData("System", EventKind.System)]
    public void Parse_ReadsEveryKind(string word, EventKind expected)
    {
        var events = EventTableParser.Parse($"events:\n  - id: x\n    kind: {word}\n    text: \"t\"\n");
        Assert.Equal(expected, events[0].Kind);
    }

    [Fact]
    public void Parse_OldTableWithoutVariants_StillLoads()
    {
        var events = EventTableParser.Parse("events:\n  - id: legacy\n    kind: Random\n    text: \"雨。\"\n");
        Assert.Single(events);
        Assert.Empty(events[0].Variants);
        // バリエーションが無ければ text の1行を地の文として見せる（後方互換）。
        var script = EventScheduler.PickScript(events[0], 1, new Xoshiro256Random(1));
        Assert.Single(script.Lines);
        Assert.Equal("雨。", script.Lines[0].Say);
        Assert.True(EventRoles.IsNarration(script.Lines[0].Who));
    }

    // ===== 正典（data/events.yaml）そのものの検査 =====

    internal static IReadOnlyList<GameEvent> RepositoryEvents()
        => EventTableParser.Parse(File.ReadAllText(TestData.Find("events.yaml")));

    [Fact]
    public void RepositoryTable_ParsesAndEveryEventHasText()
    {
        var events = RepositoryEvents();
        Assert.NotEmpty(events);
        Assert.All(events, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Id));
            Assert.False(string.IsNullOrWhiteSpace(e.Text), $"{e.Id} に通知フィード用の text がない");
        });
        // ID の重複はクールダウンが片方にしか効かない形で壊れるので弾く。
        Assert.Equal(events.Count, events.Select(e => e.Id).Distinct().Count());
    }

    /// <summary>
    /// 学年名（一/二/三年生・1〜3年生）を話者名や文に使ってよいイベントの許可リスト（issue #2599）。
    /// 創部1年目は部員が1年生だけ＝居ない学年の部員を話させたり名指ししたりしてはいけない。
    /// 許可は、その学年が必ず居る年にしか出ないもの（引退・卒業）と、学年が主題のもの（揉め事・新チームの説明・赴任）だけ。
    /// </summary>
    private static readonly string[] GradeNameAllowedIds =
    {
        "summer_retirement_prefecture", "summer_retirement_koshien", "summer_retirement_koshien_champion",
        "graduation", "grade_friction", "tutorial_summer_retirement",
        "arrival_new_school", "arrival_transfer",
        // 1年生は創部1年目でも必ず居る・ドラフト会議は3年生の指名者が居る年だけ
        "principal_talk", "hidden_growth_launch_up", "draft_scene_mixed",
    };

    /// <summary>出だしの会話（Variants）と、選択肢を選んだ後の会話（Outcomes）をまとめて返す。</summary>
    private static IEnumerable<EventScript> AllScripts(GameEvent e) =>
        e.Variants.Concat(e.Outcomes.Select(o => o.Script));

    [Fact]
    public void RepositoryTable_GradeNamesOnlyInAllowedEvents()
    {
        var gradeName = new System.Text.RegularExpressions.Regex("[一二三123１２３]年生");
        var offenders = new List<string>();
        foreach (var e in RepositoryEvents())
        {
            if (GradeNameAllowedIds.Contains(e.Id) || e.Id.StartsWith("summer_retirement_", StringComparison.Ordinal)
                || e.RequiresGraduatingClass) continue;
            foreach (var v in AllScripts(e))
                foreach (var l in v.Lines)
                    if (gradeName.IsMatch(l.Name ?? "") || gradeName.IsMatch(l.Say ?? ""))
                        offenders.Add($"{e.Id}: [{l.Name}] {l.Say}");
        }
        Assert.True(offenders.Count == 0, "居ない学年を名指しする恐れ:\n" + string.Join("\n", offenders));
    }

    /// <summary>
    /// 「去年」を使ってよいイベントの許可リスト（issue #3061）。創部1年目は部員が全員1年生＝去年は無い。
    /// 許可は、2年目以降にしか出ない（進級・転任・前年の結果・監督やスカウトの話）ものだけ。
    /// </summary>
    private static readonly string[] LastYearAllowedIds =
    {
        "mgr_koshien_experience", "skill_overcome_grade", "scout_choose_field", "arrival_transfer",
        "senbatsu_berth_donation",
    };

    [Fact]
    public void RepositoryTable_LastYearOnlyInAllowedEvents()
    {
        var offenders = new List<string>();
        foreach (var e in RepositoryEvents())
        {
            if (LastYearAllowedIds.Contains(e.Id)) continue;
            foreach (var v in e.Variants)
                foreach (var l in v.Lines)
                    if ((l.Name ?? "").Contains("去年") || (l.Say ?? "").Contains("去年"))
                        offenders.Add($"{e.Id}: {l.Say}");
        }
        Assert.True(offenders.Count == 0, "創部1年目でおかしくなる「去年」:\n" + string.Join("\n", offenders));
    }

    // ===== 主役が主将のとき、主将が主役を他人のように話す会話を選ばない（issue #3061） =====

    private static IEnumerable<GameEvent> CaptainTalkEvents()
        => RepositoryEvents().Where(e => e.Variants.Any(v => v.CaptainTalksAboutSubject));

    [Fact]
    public void PickScript_SubjectIsCaptain_NeverPicksCaptainTalkingAboutSubject()
    {
        var events = CaptainTalkEvents().ToList();
        Assert.NotEmpty(events);
        foreach (var e in events)
            for (var week = 1; week <= 200; week++)
                Assert.False(
                    EventScheduler.PickScript(e, week, 7, new Xoshiro256Random(1), subjectIsCaptain: true).CaptainTalksAboutSubject,
                    $"{e.Id} 週{week}: 主将が主役を他人のように話している");
    }

    [Fact]
    public void PickScript_SubjectIsNotCaptain_PicksExactlyAsBefore()
    {
        foreach (var e in CaptainTalkEvents())
            for (var week = 1; week <= 50; week++)
            {
                var before = EventScheduler.PickScript(e, week, 7, new Xoshiro256Random(1));
                var after = EventScheduler.PickScript(e, week, 7, new Xoshiro256Random(1), subjectIsCaptain: false);
                Assert.Same(before, after);
            }
    }

    [Fact]
    public void RepositoryTable_EveryCaptainTalkEventHasAConversationWithoutIt()
    {
        var bad = CaptainTalkEvents().Where(e => e.Variants.All(v => v.CaptainTalksAboutSubject)).Select(e => e.Id).ToList();
        Assert.True(bad.Count == 0, "主将が出ない会話が1通りも無いイベント: " + string.Join(", ", bad));
    }

    /// <summary>
    /// issue #3088（元 #2666）: 実戦で特殊能力を身につけた会話（skill_match_acquired）は投手にも通る文であること。
    /// 打者だけの言葉（打席）が入ると、好投で習得した投手に「最後の打席から」と出る。会話の数は変えない（抽選は不変）。
    /// </summary>
    [Fact]
    public void RepositoryTable_SkillMatchAcquired_DoesNotTalkAboutBatting()
    {
        var e = RepositoryEvents().Single(x => x.Id == "skill_match_acquired");
        Assert.NotEmpty(e.Variants);
        foreach (var v in e.Variants)
            foreach (var line in v.Lines)
                Assert.DoesNotContain("打席", line.Say);
    }

    /// <summary>
    /// 既存イベントが消えていないこと。文言を書き足すつもりでファイルを書き直したときに
    /// 行ごと落ちるのが一番起きやすく（実際に issue #609 の作業中、選択肢イベント2件を落とした）、
    /// <b>抽選プールが変わるので発火の乱数列まで動く</b>＝黙って「いつ何が起きるか」がずれる。
    /// 追加は自由（部分集合で判定）。
    /// </summary>
    [Fact]
    public void RepositoryTable_KeepsEveryRegisteredEvent()
    {
        var required = new[]
        {
            "entrance_ceremony", "summer_camp", "culture_festival", "winter_camp", "graduation",
            // "injury"（週次の故障の会話）は issue #695 で削除＝効果が無く、誰も故障していないのに語っていた。
            "rain_week", "media_coverage", "ob_donation",
            // 新入部員のお披露目の前の監督のひとこと。消えるとお披露目ごと出なくなる。
            "freshman_showcase",
            // "ace_hidden_injury"（エースの違和感）は issue #1477 で削除＝選択肢も効果も無いまま出ていた。
            "skipping_practice",
            // システムイベント（issue #610〜）。IDは呼び出し側にベタ書きされているので、
            // 消えると「その出来事だけ黙って会話が出ない」形で壊れる。
            "injury_occurred", "injury_returned",
            "growth_awakening_batting", "growth_awakening_pitching", "growth_awakening_defense",
            "growth_awakening_running", "growth_grand_awakening", "growth_surge", "growth_new_pitch",
            "growth_pitch_refined", "growth_big_stage_batting", "growth_big_stage_pitching",
            "growth_practice_grasp_batting", "growth_practice_grasp_pitching",   // 練習試合で掴む（issue #2354）
            "growth_breakthrough", "growth_slump",
            "growth_plateau", "growth_yips", "growth_yips_overcome",
            "mgr_koshien_experience", "mgr_rival_lesson", "mgr_big_loss_batting", "mgr_big_loss_pitching", "mgr_big_loss_defense",
            "mgr_pro_ob", "mgr_mentor",
            "insight_growth_type",
            // 投手の素質の見出し（issue #1523）。IDは PitcherTalentText（Unity）にベタ書き。
            "pitcher_talent_hint", "pitcher_talent_discovered",
            // 見えない能力の伸びの言葉（issue #2068）。IDは HiddenGrowthWordText（Unity）が種類から組み立てる。
            "hidden_growth_discipline_up", "hidden_growth_launch_up", "hidden_growth_launch_down", "hidden_growth_stuff_up",
            "hidden_growth_baserunning_up",   // 走塁（issue #3669）
            // 成績から見える特徴の会話（trait_talk_*・issue #3672）は TraitTalkTests が話題ごとに固定する
            // 特殊能力の変化（issue #1471）。IDは SkillChangeText（Unity）にベタ書き。
            "skill_insight_revealed", "skill_awakening", "skill_match_acquired",
            "skill_overcome_match", "skill_overcome_grade",
            // スカウトの節目（issue #1035）。IDは ScoutMilestones の定数で引く。
            ScoutMilestones.ChooseFieldEventId, ScoutMilestones.ListArrivedEventId, ScoutMilestones.DeadlineEventId,
            // スカウトの一年の入口（issue #1064）。契約→分野の会話。IDは ScoutPitch の定数で引く。
            ScoutPitch.OfferEventId, ScoutPitch.DeclinedEventId, ScoutPitch.FirstOfferEventId, ScoutPitch.FirstDeclinedEventId,
            ScoutPitch.FieldAskEventId, ScoutPitch.FieldDoneEventId,
            // 入部の条件（約束・設計書04 §2.4）。IDは ScoutPromises が条件の種類から引く。
            ScoutPromises.AskEventId(ScoutPromiseKind.Regular), ScoutPromises.AskEventId(ScoutPromiseKind.PlayAsFreshman),
            ScoutPromises.AskEventId(ScoutPromiseKind.Cleanup), ScoutPromises.AskEventId(ScoutPromiseKind.TopOfOrder),
            ScoutPromises.AskEventId(ScoutPromiseKind.RestFirstSummer), ScoutPromises.AskEventId(ScoutPromiseKind.NoPinchHitter),
            ScoutPromises.AskEventId(ScoutPromiseKind.NoBunt), ScoutPromises.AskEventId(ScoutPromiseKind.NoConsecutiveDays),
            ScoutPromises.AskEventId(ScoutPromiseKind.StartingPitcher), ScoutPromises.AskEventId(ScoutPromiseKind.SingleDigitNumber),
            ScoutPromises.AskEventId(ScoutPromiseKind.Captain), ScoutPromises.AskEventId(ScoutPromiseKind.Dorm),
            ScoutPromises.AcceptedEventId, ScoutPromises.DeclinedEventId,
            // 年契約の更新（issue #1034）。IDは ContractRenewal の定数で引く。
            KokoSim.Engine.Career.ContractRenewal.EventId,
            "draft_candidate", "draft_scout_visit",
            // ドラフトの場面（issue #1731）。IDは DraftScene の定数で引く（指名の確定で1場面だけ積む）。
            DraftScene.NoCandidatesEventId, DraftScene.AllNominatedEventId, DraftScene.AllMissedEventId, DraftScene.MixedEventId,
            "koshien_berth_donation", "koshien_draw",
            // 秋季地区予選リーグ戦の通過（issue #1133）。
            "district_league_qualified", "district_qualified",
            // 秋の県大会から地区大会・神宮大会へ進むときの会話（issue #1846）。IDは RegionalQualifyScene の定数で引く。
            RegionalQualifyScene.RegionalEventId, RegionalQualifyScene.PlayoffEventId, RegionalQualifyScene.JinguEventId,
            // 公式戦の試合後の会話（issue #1633）。
            PostgameTalk.WinEventId, PostgameTalk.WinBigEventId, PostgameTalk.LossEventId, PostgameTalk.MvpEventId,
            // 夏の敗退直後の3年引退（issue #954）。IDは SummerRetirement の定数で引く。
            SummerRetirement.PrefectureLossEventId, SummerRetirement.KoshienLossEventId,
            SummerRetirement.KoshienChampionEventId,
            // マネージャーの引き継ぎ（issue #1430）。IDは TeamManagerLifecycle の定数で引く。
            KokoSim.Engine.Career.TeamManagerLifecycle.EventId,
            "senbatsu_berth_donation", "senbatsu_draw", "senbatsu_not_selected", "senbatsu_not_entered",
            // 春季大会の参加確認（issue #1813）。
            "spring_entry",
            // 転任の判定の後の校長との会話（issue #3630）。IDは TransferTalk の定数で引く。
            KokoSim.Engine.Career.TransferTalk.InvitedByKoshien, KokoSim.Engine.Career.TransferTalk.InvitedByFame,
            KokoSim.Engine.Career.TransferTalk.Forced, KokoSim.Engine.Career.TransferTalk.Offer,
            // 21世紀枠で選ばれた年の専用の場面（issue #1866）。IDは SenbatsuAnnounceScene の定数で引く。
            SenbatsuAnnounceScene.CenturySelectedEventId,
            "booster_club_fund", "gear_broken", "local_company_support",
            "outside_coach_visit", "self_practice_awakened", "exam_week_slump",
            "region_snow_indoor", "region_local_festival", "region_urban_ground_share",
        };
        var ids = RepositoryEvents().Select(e => e.Id).ToHashSet();
        foreach (var id in required) Assert.True(ids.Contains(id), $"イベント {id} が events.yaml から消えている");
    }

    /// <summary>勝ちの会話の振り分け（issue #1688）。格下に順当勝ち＝あっさり。格上以上・決勝・甲子園＝大喜び。</summary>
    [Theory]
    [InlineData(60, 50, false, TournamentKind.Summer, PostgameTalk.WinEventId)]       // 格下・県大会の途中 → あっさり
    [InlineData(60, 59, false, TournamentKind.Autumn, PostgameTalk.WinEventId)]       // 1点でも下なら格下
    [InlineData(60, 60, false, TournamentKind.Summer, PostgameTalk.WinBigEventId)]    // 同点（自校以上）→ 大喜び
    [InlineData(60, 75, false, TournamentKind.Summer, PostgameTalk.WinBigEventId)]    // 格上に勝った
    [InlineData(60, 30, true, TournamentKind.Summer, PostgameTalk.WinBigEventId)]     // 格下相手でも決勝に勝てば大喜び
    [InlineData(60, 30, false, TournamentKind.SummerKoshien, PostgameTalk.WinBigEventId)]    // 格下相手でも甲子園
    [InlineData(60, 30, false, TournamentKind.SenbatsuKoshien, PostgameTalk.WinBigEventId)]  // センバツも甲子園
    [InlineData(60, 30, false, TournamentKind.Regional, PostgameTalk.WinEventId)]     // 地区大会は甲子園ではない
    public void PostgameWin_PicksBigOnlyForUpsetFinalOrKoshien(
        int own, int opponent, bool wonFinal, TournamentKind kind, string expected)
        => Assert.Equal(expected, PostgameTalk.WinEventFor(own, opponent, wonFinal, kind));

    /// <summary>
    /// 勝ちの会話の中身（issue #1688）。大喜びはマネージャーだけが話す（主将・部員のせりふを入れない）。
    /// あっさりは短く（各会話1〜2行）、マネージャーのひとことで終える。
    /// </summary>
    [Fact]
    public void PostgameWin_BigIsManagerOnly_PlainIsShort()
    {
        var events = RepositoryEvents().ToDictionary(e => e.Id);
        foreach (var v in events[PostgameTalk.WinBigEventId].Variants)
            Assert.All(v.Lines, l => Assert.Equal(EventRoles.TeamManager, l.Who));
        foreach (var v in events[PostgameTalk.WinEventId].Variants)
        {
            Assert.InRange(v.Lines.Count, 1, 2);
            Assert.All(v.Lines, l => Assert.Equal(EventRoles.TeamManager, l.Who));
        }
        // 格下に順当勝ちのあっさり側に、大喜びの文が混ざらない（issue の症状そのもの）。
        var plain = string.Concat(events[PostgameTalk.WinEventId].Variants.SelectMany(v => v.Lines).Select(l => l.Say));
        Assert.DoesNotContain("実感", plain);
        Assert.DoesNotContain("跳ね", plain);
    }

    /// <summary>
    /// 卒業式（3月）は「送り出す」場面だけ（issue #954）。土の持ち帰り・背番号の返上は夏の敗退直後の
    /// 引退の場面（summer_retirement_*）のもの＝背番号は夏に返上済みなので、3月に返しに来ると矛盾する。
    /// </summary>
    [Fact]
    public void Graduation_HasNoRetirementScene_AndRetirementScenesCarryIt()
    {
        var events = RepositoryEvents().ToDictionary(e => e.Id);
        var graduation = string.Concat(events["graduation"].Variants.SelectMany(v => v.Lines).Select(l => l.Say));
        Assert.DoesNotContain("土", graduation);
        Assert.DoesNotContain("背番号", graduation);

        foreach (var id in new[] { SummerRetirement.PrefectureLossEventId, SummerRetirement.KoshienLossEventId,
                     SummerRetirement.KoshienChampionEventId })
        {
            var e = events[id];
            Assert.Equal(EventKind.System, e.Kind);
            var all = string.Concat(e.Variants.SelectMany(v => v.Lines).Select(l => l.Say));
            Assert.Contains("背番号", all);
            // 土の持ち帰りは甲子園の場面だけ（県予選の土の会話は 2026-11-15 監督判断で削除）
            if (id != SummerRetirement.PrefectureLossEventId) Assert.Contains("土", all);
        }

        // 優勝の年に敗戦の台詞を出さない。
        var champion = string.Concat(events[SummerRetirement.KoshienChampionEventId].Variants
            .SelectMany(v => v.Lines).Select(l => l.Say));
        Assert.DoesNotContain("負けた試合", champion);
        Assert.DoesNotContain("敗退", champion);
    }

    /// <summary>センバツ選外のイベント（issue #1136）は、どの会話を引いても何の選外かが分かる＝冒頭2行以内に「センバツ」が入る。</summary>
    [Fact]
    public void SenbatsuNotSelected_EveryVariantNamesTheSenbatsuEarly()
    {
        var e = RepositoryEvents().Single(x => x.Id == "senbatsu_not_selected");
        // 大会名は差し込み語で書く（issue #1319）＝表を替えても「センバツ」相当の語が冒頭に来ることを見る。
        Assert.Contains("{senbatsu}", e.Text);
        foreach (var v in e.Variants)
        {
            var head = string.Concat(v.Lines.Take(2).Select(l => l.Say));
            Assert.Contains("{senbatsu}", head);
        }
    }

    /// <summary>地区大会に出ていない年の選考発表（issue #1732）は、マネージャーのひとことだけの短い場面。監督には喋らせない。</summary>
    [Fact]
    public void SenbatsuNotEntered_IsShortAndTheManagerOnlyTalks()
    {
        var e = RepositoryEvents().Single(x => x.Id == SenbatsuAnnounceScene.NotEnteredEventId);
        Assert.Contains("{senbatsu}", e.Text);
        Assert.NotEmpty(e.Variants);
        foreach (var v in e.Variants)
        {
            Assert.InRange(v.Lines.Count, 1, 2);
            Assert.Contains("{senbatsu}", string.Concat(v.Lines.Select(l => l.Say)));
            Assert.DoesNotContain(v.Lines, l => l.Who == "manager" || l.Who == "player");
            Assert.Contains(v.Lines, l => l.Who == "team_manager");
        }
    }

    [Fact]
    public void RepositoryTable_WeeklyEventsHaveSeveralVariants()
    {
        // 毎年・何度も出るイベントは同じ文が続くと一気に飽きるので、複数通り持たせる。
        // 週次抽選に乗らないもの（weight 0＝別経路で出す）は対象外。System は出番が多いので対象。
        foreach (var e in RepositoryEvents())
        {
            if (e.Kind != EventKind.Fixed && e.Kind != EventKind.System && e.Weight <= 0) continue;
            // チュートリアルの説明（issue #1496）は1つの進行で一度しか出ない＝飽きようがないので1通りでよい。
            if (KokoSim.Engine.Career.Tutorial.IsTutorialEvent(e.Id)) continue;
            Assert.True(e.Variants.Count >= 2, $"{e.Id} の会話が {e.Variants.Count} 通りしかない");
            Assert.All(e.Variants, v => Assert.NotEmpty(v.Lines));
        }
    }

    /// <summary>
    /// システムイベント（issue #610〜）は週次抽選に載らないこと。載ると「誰も故障していないのに
    /// 故障の会話だけ出る」＝主役の居ない会話になる（{player} が無関係の部員に化ける）。
    /// </summary>
    [Fact]
    public void SystemEvents_AreNotDrawnByTheWeeklyLottery()
    {
        var system = RepositoryEvents().Where(e => e.Kind == EventKind.System).ToList();
        Assert.NotEmpty(system);

        var scheduler = new EventScheduler(system, new EventCoefficients { WeeklyFireProbability = 1.0 });
        var rng = new Xoshiro256Random(9);
        for (var w = 0; w < 50; w++) Assert.Empty(scheduler.Week(w, rng));
    }

    /// <summary>months を付けたイベントは、その暦月の外では抽選に載らず、中では載る（issue #2483）。</summary>
    [Fact]
    public void Months_RestrictLotteryToTheGivenCalendarMonths()
    {
        var events = EventTableParser.Parse("events:\n  - id: snowy\n    kind: Random\n    months: [12, 1, 2, 3]\n    text: \"雪。\"\n");
        Assert.Equal(new[] { 12, 1, 2, 3 }, events[0].Months);
        var cal = new SeasonCalendar();
        for (var w = 0; w < 50; w++)
        {
            var scheduler = new EventScheduler(events, new EventCoefficients { WeeklyFireProbability = 1.0 });
            var fired = scheduler.Week(w, new Xoshiro256Random(1));
            var inSeason = events[0].Months!.Contains(cal.DateOf(w).Month);
            Assert.Equal(inSeason, fired.Count > 0);
        }
    }

    [Fact]
    public void Months_AbsentMeansYearRound_AndBadMonthThrows()
    {
        Assert.Null(EventTableParser.Parse("events:\n  - id: x\n    kind: Random\n    text: \"t\"\n")[0].Months);
        Assert.Throws<FormatException>(() => EventTableParser.Parse("events:\n  - id: x\n    kind: Random\n    months: [13]\n    text: \"t\"\n"));
    }

    /// <summary>実データ: 雪は12〜3月、テスト週間は5・7・10・12・2月、夏祭りは7・8月の週にしか出ない（issue #2483）。</summary>
    [Theory]
    [InlineData("region_snow_indoor", new[] { 12, 1, 2, 3 }, true)]
    [InlineData("exam_week_slump", new[] { 5, 7, 10, 12, 2 }, false)]
    [InlineData("region_local_festival", new[] { 7, 8 }, true)]
    public void RepositoryEvents_FireOnlyInTheirMonths(string id, int[] months, bool matchRegion)
    {
        var ev = RepositoryEvents().Where(e => e.Id == id).ToList();
        Assert.Single(ev);
        Assert.Equal(months, ev[0].Months);
        var cal = new SeasonCalendar();
        var fired = 0;
        for (var seed = 1; seed <= 20; seed++)
        {
            var scheduler = new EventScheduler(ev, new EventCoefficients { WeeklyFireProbability = 1.0 });
            if (matchRegion) scheduler.Region = ev[0].RequiresRegion;
            var rng = new Xoshiro256Random((ulong)seed);
            for (var w = 0; w < 100; w++)
                foreach (var f in scheduler.Week(w % 50, rng))
                {
                    Assert.Contains(cal.DateOf(w % 50).Month, months);
                    fired++;
                }
        }
        Assert.True(fired >= 1, $"{id} が一度も出ない（条件が単独で満たせなくなっていないか）");
    }

    /// <summary>
    /// ドラフトの場面は指名の確定で1場面だけ積む（issue #1731）。暦で出る固定イベントの会議（旧 draft_meeting）や、
    /// 1人ずつの指名・祝い金の場面（旧 draft_nominated / draft_missed / draft_ob_greeting）は残さない
    /// ＝残ると、同じ年にドラフトの会話が2回以上出る。
    /// </summary>
    [Fact]
    public void DraftScenes_AreSystemEvents_AndOldPerPickScenesAreGone()
    {
        var events = RepositoryEvents();
        foreach (var id in DraftScene.AllEventIds)
            Assert.Equal(EventKind.System, events.First(x => x.Id == id).Kind);

        foreach (var gone in new[] { "draft_meeting", "draft_nominated", "draft_missed", "draft_ob_greeting" })
            Assert.DoesNotContain(events, x => x.Id == gone);
    }

    /// <summary>
    /// 固定イベントは同じ週に2本出ない（issue #1276）。<c>EventScheduler.Week</c> は該当する Fixed を全部出すので、
    /// 週が重なると別々の場面の会話が同じ週に並ぶ（文化祭とドラフト会議が第28週で重なっていた）。
    /// </summary>
    [Fact]
    public void FixedEvents_DoNotShareACalendarWeek()
    {
        // 1年目だけ／1年目以外の会話（春季大会の見送りと出場確認）は同じ年に両方は出ない＝年の側ごとに重なりを見る。
        var fixedEvents = RepositoryEvents().Where(e => e.Kind == EventKind.Fixed).ToList();
        var clashes = new[] { true, false }.SelectMany(firstYear => fixedEvents
                .Where(e => firstYear ? !e.RequiresNotFirstYear : !e.RequiresFirstYear)
                .GroupBy(e => e.CalendarWeek).Where(g => g.Count() > 1)
                .Select(g => $"{(firstYear ? "1年目" : "2年目以降")} 第{g.Key}週: {string.Join(", ", g.Select(e => e.Id))}"))
            .ToList();
        Assert.Empty(clashes);
    }

    /// <summary>
    /// 固定イベントは、System の会話が出る週とも重ならない（issue #2976）。講習会がセンバツの選考発表（第42週）、
    /// 校長の話がスカウトの念押し（第44週）と同じ週に出ていた。比べるのは選考発表・スカウトの候補到着／念押し・
    /// 年契約の更新・ドラフトの週。
    /// </summary>
    [Fact]
    public void FixedEvents_DoNotShareAWeekWithSystemConversations()
    {
        var cal = new SeasonCalendar();
        var systemWeeks = new (int Week, string Name)[]
        {
            (cal.SenbatsuAnnounceWeek, "センバツ選考発表"),
            (cal.RecruitListWeek, "スカウト候補の到着"),
            (ScoutMilestones.DeadlineWeek(cal), "スカウトの念押し"),
            (ContractRenewal.RenewalWeek(cal), "年契約の更新"),
            (cal.DraftWeek, "ドラフト"),
        };
        var clashes = RepositoryEvents().Where(e => e.Kind == EventKind.Fixed && e.CalendarWeek is int)
            .SelectMany(e => systemWeeks.Where(s => s.Week == e.CalendarWeek!.Value)
                .Select(s => $"{e.Id}: 第{e.CalendarWeek}週＝{s.Name}と重なる")).ToList();
        Assert.Empty(clashes);
    }

    /// <summary>スカウトの節目の会話（issue #1035）は週次抽選に載らない System で、スカウトが話す。出すのは判定（ScoutMilestones）。</summary>
    [Fact]
    public void ScoutMilestoneEvents_AreSystemKind_WithScoutVoice()
    {
        var events = RepositoryEvents();
        foreach (var m in new[] { ScoutMilestone.ChooseField, ScoutMilestone.ListArrived, ScoutMilestone.DeadlineReminder })
        {
            var e = events.Single(x => x.Id == ScoutMilestones.EventId(m));
            Assert.Equal(EventKind.System, e.Kind);
            Assert.All(e.Variants, v => Assert.Contains(v.Lines, l => l.Who == EventRoles.Scout));
        }
    }

    /// <summary>
    /// スカウトの一年の入口の会話（issue #1064）は週次抽選に載らない System で、スカウトが話す。
    /// 選ぶのは監督だが台詞は持たない（選択肢は ScoutPitch が持ち、ここは会話だけ）。
    /// </summary>
    [Fact]
    public void ScoutPitchEvents_AreSystemKind_ScoutSpeaks_ManagerSilent()
    {
        var events = RepositoryEvents();
        foreach (var id in new[]
                 {
                     ScoutMilestones.ChooseFieldEventId, ScoutPitch.OfferEventId, ScoutPitch.DeclinedEventId,
                     ScoutPitch.FirstOfferEventId, ScoutPitch.FirstDeclinedEventId, ScoutPitch.FieldAskEventId, ScoutPitch.FieldDoneEventId,
                 })
        {
            var e = events.Single(x => x.Id == id);
            Assert.Equal(EventKind.System, e.Kind);
            Assert.False(e.HasChoices);
            Assert.All(e.Variants, v =>
            {
                Assert.Contains(v.Lines, l => l.Who == EventRoles.Scout);
                Assert.DoesNotContain(v.Lines, l => l.Who == EventRoles.Manager);
            });
        }
    }

    /// <summary>年契約の更新の会話（issue #1034）は週次抽選に載らない System。出すのは判定（ContractRenewal）。</summary>
    [Fact]
    public void ContractRenewalEvent_IsSystemKind_AndFiresFromEngineJudgementOnly()
    {
        var e = RepositoryEvents().Single(x => x.Id == KokoSim.Engine.Career.ContractRenewal.EventId);
        Assert.Equal(EventKind.System, e.Kind);
        Assert.False(e.HasChoices);   // 段の選択は専用の画面（会話の後）で行う
    }

    /// <summary>更新の対象はスカウト網を除く（#1064）ので、会話にスカウトは出さない（issue #2978）。会話は3通りのまま。</summary>
    [Fact]
    public void ContractRenewalEvent_HasNoScout_AndKeepsThreeVariants()
    {
        var e = RepositoryEvents().Single(x => x.Id == KokoSim.Engine.Career.ContractRenewal.EventId);
        Assert.Equal(3, e.Variants.Count);
        foreach (var v in e.Variants)
            Assert.DoesNotContain(v.Lines, l => l.Who == EventRoles.Scout);
    }

    /// <summary>
    /// 主役つき提示は<b>同じ週でも人が違えば別の会話</b>になること（issue #610）。
    /// 同じ週に2人が同時に故障したとき、一字一句同じ会話が2回続くと「バグに見える」。
    /// </summary>
    [Fact]
    public void PickScript_WithSalt_DiffersPerSubject_AndIsStablePerSubject()
    {
        var e = RepositoryEvents().First(x => x.Id == "injury_occurred");
        var rng = new Xoshiro256Random(31);

        // 同じ人・同じ週なら常に同じ会話。
        Assert.Same(EventScheduler.PickScript(e, 10, 7, rng), EventScheduler.PickScript(e, 10, 7, rng));

        // 人が違えば少なくとも1回は別の会話になる。
        var seen = new HashSet<EventScript>();
        for (var id = 1; id <= 30; id++) seen.Add(EventScheduler.PickScript(e, 10, id, rng));
        Assert.True(seen.Count >= 2, "同じ週だと誰が故障しても同じ会話になる");
    }

    /// <summary>
    /// 故障はマネージャーの一言で言い切る（issue #695・2026-10-28 監督決定）。小芝居を挟まず、
    /// その1行に誰が・何で・何週離脱かが全部入る＝結果行に頼らない。
    /// </summary>
    [Fact]
    public void InjuryOccurred_IsOneTeamManagerLine_NamingWhoWhatAndWeeks()
    {
        var e = RepositoryEvents().First(x => x.Id == "injury_occurred");
        Assert.True(e.Variants.Count >= 2, "主役で会話を分けるので2通り以上要る");
        foreach (var v in e.Variants)
        {
            var line = Assert.Single(v.Lines);
            Assert.Equal(EventRoles.TeamManager, line.Who);
            var keys = EventTextFormat.KeysIn(line.Say);
            Assert.Contains("player", keys);
            Assert.Contains("injury", keys);
            Assert.Contains("weeks", keys);
        }

        var said = EventTextFormat.Apply(e.Variants[0].Lines[0].Say, new Dictionary<string, string>
        {
            ["player"] = "山田", ["injury"] = "足首の捻挫", ["weeks"] = "3",
        });
        Assert.DoesNotContain("{", said);
        Assert.Contains("足首の捻挫", said);
        Assert.Contains("全治3週間", said);
    }

    /// <summary>
    /// 週次の抽選表に「故障した」と語るだけの会話を置かない（issue #695）。効果の無いランダム抽選なので、
    /// 選ばれた部員は実際には故障しておらず、語られた選手が普通に練習している状態になっていた。
    /// 故障は InjuryModel が起こし、主役つきの injury_occurred が語る。
    /// </summary>
    [Fact]
    public void RepositoryTable_HasNoWeeklyDrawnInjuryTalk()
    {
        foreach (var e in RepositoryEvents().Where(x => x.Kind == EventKind.Random))
        {
            Assert.NotEqual("injury", e.Id);
            Assert.DoesNotContain("故障", e.Text);
        }
    }

    /// <summary>イベントの差し込み語を全部集める（会話の台詞・話者名のほか、通知フィードの文 Text／TextWithoutOb も。issue #3090）。</summary>
    private static IEnumerable<string> PlaceholderKeysOf(GameEvent e)
        => e.Variants.SelectMany(v => v.Lines)
            .SelectMany(line => EventTextFormat.KeysIn(line.Say).Concat(EventTextFormat.KeysIn(line.Name)))
            .Concat(EventTextFormat.KeysIn(e.Text))
            .Concat(e.TextWithoutOb is { } t ? EventTextFormat.KeysIn(t) : Enumerable.Empty<string>());

    [Fact]
    public void RepositoryTable_UsesOnlyKnownPlaceholders()
    {
        // 差し込み語の書き間違いは「{plyaer}」のまま画面に出る。データ側で先に止める。
        foreach (var e in RepositoryEvents())
        foreach (var key in PlaceholderKeysOf(e))
            Assert.True(EventTextFormat.KnownKeys.Contains(key), $"{e.Id}: 未知の差し込み語 {{{key}}}");
    }

    /// <summary>data/events.yaml の冒頭の表「語→それだけが渡すイベント」。ほかのイベントで使うと画面に {語} のまま出る。</summary>
    private static readonly Dictionary<string, string[]> RestrictedKeys = new()
    {
        ["injury"] = new[] { "injury_occurred" },
        ["weeks"] = new[] { "injury_occurred" },
        ["mentor_years"] = new[] { "mgr_mentor" },
        ["mvp_deed"] = new[] { "postgame_mvp" },
        ["region"] = new[] { "regional_qualified", "regional_playoff", "jingu_qualified" },
        ["season"] = new[] { "district_league_qualified", "district_qualified" },
        ["camp_cost"] = new[] { "summer_camp", "winter_camp" },
        ["camp_weeks"] = new[] { "summer_camp", "winter_camp" },
        ["camp_mult"] = new[] { "summer_camp", "winter_camp" },
        ["area"] = new[] { "coaching_seminar" },
        ["lesson"] = new[] { "mgr_big_loss_batting", "mgr_big_loss_pitching", "mgr_big_loss_defense", "coaching_seminar" },
        ["loss_game"] = new[] { "mgr_big_loss_batting", "mgr_big_loss_pitching", "mgr_big_loss_defense" },
        ["loss_fact1"] = new[] { "mgr_big_loss_batting", "mgr_big_loss_pitching", "mgr_big_loss_defense" },
        ["loss_fact2"] = new[] { "mgr_big_loss_batting", "mgr_big_loss_pitching", "mgr_big_loss_defense" },
        ["loss_voice"] = new[] { "mgr_big_loss_batting", "mgr_big_loss_pitching", "mgr_big_loss_defense" },
        ["rival"] = new[] { "mgr_rival_lesson", "coaching_seminar" },
        ["seminar_cost"] = new[] { "coaching_seminar" },
        ["seminar_boost"] = new[] { "coaching_seminar" },
    };

    [Fact]
    public void RepositoryTable_RestrictedPlaceholders_AreUsedOnlyByTheirEvents()
    {
        var used = 0;
        foreach (var e in RepositoryEvents())
        foreach (var key in PlaceholderKeysOf(e).Distinct())
        {
            if (RestrictedKeys.TryGetValue(key, out var owners))
            {
                used++;
                Assert.True(owners.Contains(e.Id), $"{e.Id}: {{{key}}} は {string.Join("/", owners)} だけが渡す語");
            }
            else if (key is "drafted" or "missed")
            {
                used++;
                Assert.StartsWith("draft_scene_", e.Id);
            }
        }
        Assert.True(used >= 5, $"制限つきの差し込み語の使用が {used} 件しか見つからない（表と data の対応が崩れていないか）");
    }

    /// <summary>
    /// 結果行（<see cref="EventRoles.Result"/>）は地の文と同じく話者を持たない。yaml には書かず提示層が
    /// 足す行なので、既定名が空で「声の無い行」に分類されることだけ固定する（立ち絵スロットが空で出ない）。
    /// </summary>
    [Fact]
    public void ResultRole_IsVoicelessAndUnnamed()
    {
        Assert.Equal("", EventRoles.DefaultName(EventRoles.Result));
        Assert.True(EventRoles.IsResult(EventRoles.Result));
        Assert.False(EventRoles.IsNarration(EventRoles.Result));
        Assert.True(EventRoles.IsVoiceless(EventRoles.Result));
        Assert.True(EventRoles.IsVoiceless(EventRoles.Narration));
        Assert.False(EventRoles.IsVoiceless(EventRoles.Manager));
    }

    [Fact]
    public void RepositoryTable_UsesOnlyKnownRoles()
    {
        var known = new HashSet<string>
        {
            EventRoles.Manager, EventRoles.Player, EventRoles.TeamManager, EventRoles.TeamManagerOutgoing,
            EventRoles.Scout, EventRoles.Captain, EventRoles.Narration, EventRoles.Principal,
        };
        foreach (var e in RepositoryEvents())
        foreach (var v in e.Variants)
        foreach (var line in v.Lines)
            Assert.True(known.Contains(line.Who), $"{e.Id}: 未知の役割 {line.Who}（立ち絵が出ない）");
    }

    /// <summary>
    /// OB・地域の人は立ち絵を作らず、マネージャーが監督に伝える形で書く（issue #1425）。
    /// 表に who: ob / who: local が戻らないよう固定する（EventRoles の定数自体は未知の役割を落とさないため残す）。
    /// </summary>
    [Fact]
    public void RepositoryTable_NoObOrLocalSpeakers()
    {
        foreach (var e in RepositoryEvents())
        foreach (var v in AllScripts(e))
        foreach (var line in v.Lines)
            Assert.False(line.Who == EventRoles.Ob || line.Who == EventRoles.Local,
                $"{e.Id}: who: {line.Who} は使わない（マネージャーが伝える形に書く）「{line.Say}」");
    }

    /// <summary>
    /// 監督に語らせすぎない（監督指示 2026-08-19・issue event-dialogue-manager-too-cool）。
    /// 旧版は 109 通り中 104 通りが監督の決め台詞で締まり、（……）の独白 26 本で自分の哲学を語る
    /// 「ナルシスト監督」だった。プレイヤー＝監督なので、ゲームが勝手に自分の口から臭い台詞を出す形になる。
    /// 文体の良し悪しは検査できないが、<b>構造</b>（締める・独白・連発・溜め）は検査できるので固定する。
    /// AI で会話を量産すると同じ癖が再発するための歯止め。
    /// </summary>
    [Fact]
    public void RepositoryTable_ManagerDoesNotPreach()
    {
        var variants = 0;
        var managerCloses = 0;
        foreach (var e in RepositoryEvents())
        foreach (var v in e.Variants)
        {
            variants++;
            var managerLines = v.Lines.Count(l => l.Who == EventRoles.Manager);
            Assert.True(managerLines <= 1, $"{e.Id}: 1つの会話に監督の発話が {managerLines} 本（1本まで）");

            var ellipses = v.Lines.Sum(l => Occurrences(l.Say, "……"));
            Assert.True(ellipses <= 1, $"{e.Id}: 「……」が1会話に {ellipses} 回（溜めは1回まで）");

            foreach (var l in v.Lines.Where(l => l.Who == EventRoles.Manager))
            {
                Assert.False(l.Say.StartsWith("（"), $"{e.Id}: 監督の独白「{l.Say}」（プレイヤーの内面を勝手に決めない）");
                Assert.True(l.Say.Length <= 24, $"{e.Id}: 監督の台詞が長い（{l.Say.Length}字）「{l.Say}」");
            }
            if (v.Lines[^1].Who == EventRoles.Manager) managerCloses++;
        }
        Assert.True(variants > 0);
        Assert.True(managerCloses * 3 <= variants,
            $"監督の行で締まる会話が {managerCloses}/{variants}（1/3 まで。締めは地の文・部員・マネージャーへ）");
    }

    private static int Occurrences(string s, string needle)
    {
        var n = 0;
        for (var i = s.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = s.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    // ===== 効果（issue #613） =====

    [Fact]
    public void Parse_ReadsEffects()
    {
        var events = EventTableParser.Parse(
            "events:\n  - id: donation\n    kind: Random\n    text: \"寄付。\"\n"
            + "    effects:\n      funds: 30\n");

        Assert.Equal(30.0, events[0].Effect.Funds, 6);
        Assert.False(events[0].Effect.IsEmpty);
    }

    [Fact]
    public void Parse_WithoutEffects_HasNoEffect()
    {
        var events = EventTableParser.Parse("events:\n  - id: talk\n    kind: Random\n    text: \"雑談。\"\n");
        Assert.True(events[0].Effect.IsEmpty);
    }

    /// <summary>
    /// 効果が<b>次のイベントへ漏れない</b>こと。1件ぶんの素を使い回すパーサなので、
    /// 取り出しのたびに戻し忘れると、寄付イベントの次のイベントまで部費が増える。
    /// </summary>
    [Fact]
    public void Parse_EffectsDoNotLeakIntoTheNextEvent()
    {
        var events = EventTableParser.Parse(
            "events:\n  - id: a\n    text: \"寄付。\"\n    effects:\n      funds: 30\n"
            + "  - id: b\n    text: \"雑談。\"\n");

        Assert.Equal(30.0, events[0].Effect.Funds, 6);
        Assert.True(events[1].Effect.IsEmpty, "前のイベントの効果が次へ漏れている");
    }

    /// <summary>
    /// 資金イベントの向き（設計書04 §1.4）。財布は部費1つ（issue #1082）。寄付は部費に入り、道具の破損は部費から出る。
    /// </summary>
    [Fact]
    public void RepositoryTable_FundEvents_MoveFundsInTheRightDirection()
    {
        var byId = RepositoryEvents().ToDictionary(e => e.Id);

        Assert.True(byId["booster_club_fund"].Effect.Funds > 0, "後援会の寄付が部費へ入っていない");
        Assert.True(byId["gear_broken"].Effect.Funds < 0, "道具の破損が部費から出ていない");

        Assert.True(byId["ob_donation"].Effect.Funds > 0);
        Assert.True(byId["local_company_support"].Effect.Funds > 0);
    }

    /// <summary>
    /// 期間つきの練習効率補正（issue #615）が読めること。<b>倍率と週数の両方</b>が要る
    /// （片方だけだと「効くけど終わらない」「終わるけど効かない」になる）。
    /// </summary>
    [Fact]
    public void Parse_ReadsTrainingBoost()
    {
        var events = EventTableParser.Parse(
            "events:\n  - id: camp\n    text: \"合宿。\"\n"
            + "    effects:\n      training_mult: 1.15\n      training_weeks: 3\n      training_target: player\n");

        Assert.Equal(1.15, events[0].Effect.TrainingMult, 6);
        Assert.Equal(3, events[0].Effect.TrainingWeeks);
        Assert.True(events[0].Effect.TrainingTargetIsPlayer);
        Assert.True(events[0].Effect.HasTrainingBoost);
    }

    [Fact]
    public void TrainingBoost_NeedsBothMultiplierAndWeeks()
    {
        var onlyMult = EventTableParser.Parse(
            "events:\n  - id: a\n    text: \"t\"\n    effects:\n      training_mult: 1.2\n")[0];
        var onlyWeeks = EventTableParser.Parse(
            "events:\n  - id: b\n    text: \"t\"\n    effects:\n      training_weeks: 4\n")[0];

        Assert.False(onlyMult.Effect.HasTrainingBoost);
        Assert.False(onlyWeeks.Effect.HasTrainingBoost);
        Assert.True(onlyMult.Effect.IsEmpty);
        Assert.True(onlyWeeks.Effect.IsEmpty);
    }

    /// <summary>既定は部全体（<c>training_target</c> 省略）。個人向けを既定にすると全体強化が効かない。</summary>
    [Fact]
    public void RepositoryTable_TrainingEvents_HaveSaneTargets()
    {
        var byId = RepositoryEvents().ToDictionary(e => e.Id);
        Assert.False(byId["outside_coach_visit"].Effect.TrainingTargetIsPlayer, "外部コーチは部全体のはず");
        Assert.True(byId["self_practice_awakened"].Effect.TrainingTargetIsPlayer, "自主練は本人だけのはず");
        // テスト週間は選択肢の結果に効果がある（issue #1270）。どちらを選んでも効率は下がる。
        Assert.All(byId["exam_week_slump"].Outcomes, o => Assert.True(o.EffectOrNone.TrainingMult < 1.0, "テスト週間は効率が下がるはず"));
    }

    // ===== 雨天と室内練習場（issue #1480） =====

    [Fact]
    public void Parse_ReadsEffectNegatedByFacility()
    {
        var e = EventTableParser.Parse(
            "events:\n  - id: rain\n    text: \"雨。\"\n    effect_negated_by_facility: indoor\n"
            + "    effects:\n      training_mult: 0.85\n      training_weeks: 1\n"
            + "  - id: plain\n    text: \"晴。\"\n");

        Assert.Equal("indoor", e[0].EffectNegatedByFacility);
        Assert.Null(e[1].EffectNegatedByFacility);
    }

    [Fact]
    public void EffectGiven_IsNegatedOnlyByTheNamedFacility()
    {
        var rain = RepositoryEvents().Single(e => e.Id == "rain_week");

        Assert.Equal("indoor", rain.EffectNegatedByFacility);
        Assert.True(rain.Effect.HasTrainingBoost);
        Assert.True(rain.Effect.TrainingMult < 1.0, "雨の週は練習効率が下がるはず");
        Assert.False(rain.Effect.TrainingTargetIsPlayer, "雨は部全体");

        Assert.Same(rain.Effect, rain.EffectGiven(_ => 0));
        Assert.Same(rain.Effect, rain.EffectGiven(id => id == "indoor" ? 0 : 3));
        Assert.Same(EventEffect.None, rain.EffectGiven(id => id == "indoor" ? 1 : 0));
        Assert.Same(EventEffect.None, rain.EffectGiven(id => id == "indoor" ? 3 : 0));
    }

    [Fact]
    public void EffectGiven_WithoutNegation_IgnoresFacilities()
    {
        var snow = RepositoryEvents().Single(e => e.Id == "region_snow_indoor");
        Assert.Null(snow.EffectNegatedByFacility);
        Assert.Same(snow.Effect, snow.EffectGiven(_ => 3));
    }

    // ===== 地域イベント（issue #616） =====

    /// <summary>
    /// 地方指定つきイベントは<b>その地方でだけ</b>出ること。地方を設定していないスケジューラ
    /// （ヘッドレスシム）では一切出ない＝その土地でしか起きない話が全国に混ざらない。
    /// </summary>
    [Fact]
    public void RegionalEvents_FireOnlyInTheirRegion()
    {
        var snow = RepositoryEvents().Where(e => e.Id == "region_snow_indoor").ToList();
        Assert.Single(snow);
        Assert.Equal(KokoSim.Engine.Nation.JapanRegion.HokkaidoTohoku, snow[0].RequiresRegion);

        var coeff = new EventCoefficients { WeeklyFireProbability = 1.0 };

        // 地方を設定していない＝出ない。
        var noRegion = new EventScheduler(snow, coeff);
        var rng = new Xoshiro256Random(5);
        for (var w = 0; w < 60; w++) Assert.Empty(noRegion.Week(w, rng));

        // 別の地方＝出ない。
        var kanto = new EventScheduler(snow, coeff) { Region = KokoSim.Engine.Nation.JapanRegion.Kanto };
        for (var w = 0; w < 60; w++) Assert.Empty(kanto.Week(w, rng));

        // その地方＝出る。
        var tohoku = new EventScheduler(snow, coeff) { Region = KokoSim.Engine.Nation.JapanRegion.HokkaidoTohoku };
        var fired = 0;
        for (var w = 0; w < 60; w++) fired += tohoku.Week(w, rng).Count;
        Assert.True(fired > 0, "その地方でも発火しない");
    }

    /// <summary>
    /// 未知の地方名は<b>例外</b>にすること。既定値へ落とすと、綴りを間違えた雪国イベントが
    /// 全国どこでも出る（絵では気づけない）。
    /// </summary>
    [Fact]
    public void Parse_UnknownRegion_Throws()
    {
        Assert.Throws<FormatException>(() => EventTableParser.Parse(
            "events:\n  - id: x\n    text: \"t\"\n    requires_region: Hokkaido\n"));
    }

    // ===== 卒業式は卒業する3年生が居る年だけ（issue #1609） =====

    private const string GraduationSample = @"
events:
  - id: graduation
    kind: Fixed
    calendar_week: 49
    requires_graduating_class: true
    text: ""卒業式。""
  - id: chat
    kind: Random
    text: ""雑談。""
  - id: chat2
    kind: Random
    text: ""雑談2。""
";

    [Fact]
    public void Parse_RequiresGraduatingClass_ReadsFlagAndDefaultsToFalse()
    {
        var events = EventTableParser.Parse(GraduationSample).ToDictionary(e => e.Id);
        Assert.True(events["graduation"].RequiresGraduatingClass);
        Assert.False(events["chat"].RequiresGraduatingClass);
    }

    [Fact]
    public void RepositoryTable_GraduationRequiresGraduatingClass()
    {
        var graduation = RepositoryEvents().Single(e => e.Id == "graduation");
        Assert.True(graduation.RequiresGraduatingClass);
    }

    [Fact]
    public void Graduation_FiresOnlyWhenThereIsAGraduatingClass()
    {
        var events = EventTableParser.Parse(GraduationSample);
        var coeff = new EventCoefficients { WeeklyFireProbability = 1.0 };

        bool GraduationFires(bool? hasThirdYear)
        {
            var s = new EventScheduler(events, coeff);
            if (hasThirdYear is { } h) s.GraduatingClassFilter = () => h;
            return s.Week(49, new Xoshiro256Random(7)).Any(f => f.Event.Id == "graduation");
        }

        Assert.False(GraduationFires(false));   // 1年生だけ・1〜2年生だけの名簿
        Assert.True(GraduationFires(true));     // 3年生（夏に引退した者を含む）が居る
        Assert.True(GraduationFires(null));     // 名簿を渡さないヘッドレスシムは従来どおり毎年出る
    }

    [Fact]
    public void Graduation_SkippedYear_DoesNotShiftTheRandomDraws()
    {
        var events = EventTableParser.Parse(GraduationSample);
        var coeff = new EventCoefficients { WeeklyFireProbability = 1.0 };

        // 卒業式の有無だけが違う2本の進行。同じシードで以後ずっと同じランダムイベント列になること。
        List<string> Run(bool hasThirdYear)
        {
            var s = new EventScheduler(events, coeff) { GraduatingClassFilter = () => hasThirdYear };
            var rng = new Xoshiro256Random(11);
            var ids = new List<string>();
            for (var w = 40; w < 50 + 30; w++)
                ids.AddRange(s.Week(w % 50, rng).Where(f => f.Event.Id != "graduation").Select(f => f.Event.Id));
            return ids;
        }

        Assert.Equal(Run(true), Run(false));
    }

    // ===== 創部した年（新規ゲームの1年目）は春季大会に出ない＝出場確認の代わりに見送りの知らせ =====

    private const string FirstYearSample = @"
events:
  - id: spring_entry
    kind: Fixed
    calendar_week: 1
    requires_not_first_year: true
    text: ""出場確認。""
  - id: spring_first_year_skip
    kind: Fixed
    calendar_week: 1
    requires_first_year: true
    text: ""見送り。""
";

    [Fact]
    public void FirstYearFlags_AreParsed()
    {
        var events = EventTableParser.Parse(FirstYearSample);
        Assert.True(events.Single(e => e.Id == "spring_entry").RequiresNotFirstYear);
        Assert.False(events.Single(e => e.Id == "spring_entry").RequiresFirstYear);
        Assert.True(events.Single(e => e.Id == "spring_first_year_skip").RequiresFirstYear);
        Assert.False(events.Single(e => e.Id == "spring_first_year_skip").RequiresNotFirstYear);
    }

    [Theory]
    [InlineData(true, "spring_first_year_skip")]   // 1年目：見送りの知らせだけ
    [InlineData(false, "spring_entry")]            // 2年目以降：出場確認だけ
    [InlineData(null, "spring_entry")]             // 判定を渡さないヘッドレスシムは従来どおり出場確認
    public void SpringWeek_FirstYearShowsTheSkipInsteadOfTheEntryQuestion(bool? firstYear, string expected)
    {
        var events = EventTableParser.Parse(FirstYearSample);
        var s = new EventScheduler(events, new EventCoefficients { WeeklyFireProbability = 0.0 });
        if (firstYear is { } f) s.FirstYearFilter = () => f;
        var fired = s.Week(1, new Xoshiro256Random(3)).Select(x => x.Event.Id).ToList();
        Assert.Equal(new[] { expected }, fired);
    }

    [Fact]
    public void RealTable_SpringEntryIsNotAskedInTheFirstYear()
    {
        var events = EventTableParser.Parse(File.ReadAllText(TestData.Find("events.yaml")));
        var entry = events.Single(e => e.Id == "spring_entry");
        var skip = events.Single(e => e.Id == "spring_first_year_skip");
        Assert.True(entry.RequiresNotFirstYear);
        Assert.True(skip.RequiresFirstYear);
        Assert.Equal(entry.CalendarWeek, skip.CalendarWeek);
        Assert.False(skip.HasChoices);
    }

    // ===== OB の居ない新設校ではOBが出てくる話を出さない（issue #1615） =====

    private const string ObSample = @"
events:
  - id: ob_gift
    kind: Random
    requires_ob: true
    text: ""OB会から寄付。""
  - id: other_a
    kind: Random
    text: ""雑談A。""
  - id: other_b
    kind: Random
    text: ""雑談B。""
  - id: berth
    kind: System
    text: ""OB会と卒業生から激励金が届いた。""
    text_no_ob: ""保護者会から激励金が届いた。""
    variants:
      - requires_ob: true
        lines:
          - who: team_manager
            say: ""OBの方が封筒を。""
      - lines:
          - who: team_manager
            say: ""保護者会の皆さんが封筒を。""
      - requires_ob: true
        lines:
          - who: team_manager
            say: ""卒業生の名簿が。""
";

    [Fact]
    public void Parse_RequiresOb_ReadsEventAndVariantFlags()
    {
        var events = EventTableParser.Parse(ObSample).ToDictionary(e => e.Id);
        Assert.True(events["ob_gift"].RequiresOb);
        Assert.False(events["other_a"].RequiresOb);

        var berth = events["berth"];
        Assert.False(berth.RequiresOb);                                            // イベント自体は新設校でも出る
        Assert.Equal(new[] { true, false, true }, berth.Variants.Select(v => v.RequiresOb));
        Assert.Equal("保護者会から激励金が届いた。", berth.TextFor(hasOb: false));
        Assert.Equal("OB会と卒業生から激励金が届いた。", berth.TextFor(hasOb: true));
        Assert.Equal("雑談A。", events["other_a"].TextFor(hasOb: false));         // text_no_ob が無ければ同じ文
    }

    [Fact]
    public void ObEvent_FiresOnlyWhenThereIsAnOb()
    {
        var events = EventTableParser.Parse(ObSample);
        var coeff = new EventCoefficients { WeeklyFireProbability = 1.0, MaxRandomPerWeek = 1 };

        bool ObFires(bool? hasOb)
        {
            var s = new EventScheduler(events, coeff);
            if (hasOb is { } h) s.ObFilter = () => h;
            for (var seed = 1; seed <= 60; seed++)
                if (s.Week(5, new Xoshiro256Random((ulong)seed)).Any(f => f.Event.Id == "ob_gift")) return true;
            return false;
        }

        Assert.False(ObFires(false));   // OB が居ない新設校
        Assert.True(ObFires(true));     // 卒業生が出た後・転任先の学校
        Assert.True(ObFires(null));     // 名簿を渡さないヘッドレスシムは従来どおり
    }

    [Fact]
    public void PickScript_WithoutOb_NeverPicksObVariants()
    {
        var berth = EventTableParser.Parse(ObSample).Single(e => e.Id == "berth");

        for (var week = 1; week <= 40; week++)
        {
            var noOb = EventScheduler.PickScript(berth, week, 0, new Xoshiro256Random(3), hasOb: false);
            Assert.False(noOb.RequiresOb);
        }
    }

    [Fact]
    public void ObEvent_SkippedForNewSchool_NeverFires_WhileOtherEventsStillFire()
    {
        // OB が居ない新設校では OB 会の寄付だけが抽選から外れ、ほかのイベントは引き続き発火する。
        // （重みの合計が変わるので、後の抽選結果が従来と同じ列になることまでは言わない）
        var events = EventTableParser.Parse(ObSample);
        var coeff = new EventCoefficients { WeeklyFireProbability = 1.0 };
        var s = new EventScheduler(events, coeff) { ObFilter = () => false };
        var rng = new Xoshiro256Random(21);
        var ids = new List<string>();
        for (var w = 0; w < 30; w++) ids.AddRange(s.Week(w % 50, rng).Select(f => f.Event.Id));
        Assert.DoesNotContain("ob_gift", ids);
        Assert.NotEmpty(ids);
    }

    [Fact]
    public void RepositoryTable_ObMentioningEvents_AreMarked_AndEveryObVariantHasAnObFreeAlternative()
    {
        var byId = RepositoryEvents().ToDictionary(e => e.Id);

        // 新設校で出してはいけない話（OB会の寄付）は、イベントごと抽選から外す。
        Assert.True(byId["ob_donation"].RequiresOb);

        // イベントは残し、OB に触れる会話だけを外すもの。OB に触れない会話が必ず1つ以上残る。
        foreach (var id in new[]
                 {
                     "booster_club_fund", "local_company_support", "outside_coach_visit",
                     "koshien_berth_donation", "senbatsu_berth_donation",
                 })
        {
            var e = byId[id];
            Assert.False(e.RequiresOb, id);
            Assert.Contains(e.Variants, v => v.RequiresOb);
            Assert.Contains(e.Variants, v => !v.RequiresOb);
        }

        // 激励金はフィードの1行が OB を名指しするので、OB が居ない版の文に替える。
        Assert.DoesNotContain("OB", byId["koshien_berth_donation"].TextFor(hasOb: false));
        Assert.DoesNotContain("OB", byId["senbatsu_berth_donation"].TextFor(hasOb: false));

        // OB なしの学校で選ばれうる会話に「OB」「卒業生」が混ざらない（印の付け忘れを見張る）。
        foreach (var e in byId.Values.Where(e => !e.RequiresOb))
            foreach (var v in e.Variants.Where(v => !v.RequiresOb))
                foreach (var line in v.Lines)
                    Assert.False(
                        (line.Say.Contains("OB") || line.Say.Contains("卒業生")) && !IsObExempt(e.Id),
                        $"{e.Id}: OB・卒業生を含む会話に requires_ob が付いていない: {line.Say}");
    }

    // 自校の教え子や外部の人の「OB」を言う話（印を付けない）。いまは無し＝増やすときは理由を添えてここへ。
    private static bool IsObExempt(string eventId) => false;

    // ===== 転任判定の前の校長の会話（issue #1606） =====

    private const string PrincipalSample = @"
events:
  - id: principal_talk
    kind: Fixed
    calendar_week: 43
    requires_transfer_draw: true
    text: ""校長に呼ばれた。""
    variants:
      - transfer_hint: high
        lines:
          - who: principal
            say: ""高い段。""
      - transfer_hint: mid
        lines:
          - who: principal
            say: ""中ほどの段。""
      - transfer_hint: low
        lines:
          - who: principal
            say: ""低い段。""
  - id: chat
    kind: Random
    text: ""雑談。""
";

    [Fact]
    public void Parse_TransferHint_ReadsEventFlagAndVariantTiers()
    {
        var events = EventTableParser.Parse(PrincipalSample).ToDictionary(e => e.Id);
        Assert.True(events["principal_talk"].RequiresTransferDraw);
        Assert.False(events["chat"].RequiresTransferDraw);
        Assert.Equal(
            new TransferHintTier?[] { TransferHintTier.High, TransferHintTier.Mid, TransferHintTier.Low },
            events["principal_talk"].Variants.Select(v => v.TransferHint).ToArray());
    }

    [Fact]
    public void Parse_TransferHint_UnknownTierThrows()
    {
        Assert.Throws<FormatException>(() => EventTableParser.Parse(
            "events:\n  - id: x\n    kind: Fixed\n    text: \"t\"\n    variants:\n      - transfer_hint: top\n        lines:\n          - who: narration\n            say: \"a\"\n"));
    }

    [Fact]
    public void PrincipalTalk_FiresOnlyInTheDrawYear_AndPicksTheMatchingTier()
    {
        var events = EventTableParser.Parse(PrincipalSample);
        var coeff = new EventCoefficients { WeeklyFireProbability = 0.0 };

        string? Talk(TransferHintTier? tier, bool wired = true)
        {
            var s = new EventScheduler(events, coeff);
            if (wired) s.TransferHintFilter = () => tier;
            return s.Week(43, new Xoshiro256Random(7)).SingleOrDefault(f => f.Event.Id == "principal_talk")?.Script.Lines[0].Say;
        }

        Assert.Equal("高い段。", Talk(TransferHintTier.High));
        Assert.Equal("中ほどの段。", Talk(TransferHintTier.Mid));
        Assert.Equal("低い段。", Talk(TransferHintTier.Low));
        Assert.Null(Talk(null));                  // 抽選の無い年・フリー監督
        Assert.Null(Talk(null, wired: false));    // 監督を持たないヘッドレスシム
    }

    [Fact]
    public void PrincipalTalk_SkippedYear_DoesNotShiftTheRandomDraws()
    {
        var events = EventTableParser.Parse(PrincipalSample);
        var coeff = new EventCoefficients { WeeklyFireProbability = 1.0 };

        List<string> Run(TransferHintTier? tier)
        {
            var s = new EventScheduler(events, coeff) { TransferHintFilter = () => tier };
            var rng = new Xoshiro256Random(11);
            var ids = new List<string>();
            for (var w = 30; w < 50 + 30; w++)
                ids.AddRange(s.Week(w % 50, rng).Where(f => f.Event.Id != "principal_talk").Select(f => f.Event.Id));
            return ids;
        }

        Assert.Equal(Run(TransferHintTier.Mid), Run(null));
    }

    [Fact]
    public void RepositoryTable_PrincipalTalk_IsWiredAndTieredWithoutNumbers()
    {
        var talk = RepositoryEvents().Single(e => e.Id == "principal_talk");
        Assert.Equal(EventKind.Fixed, talk.Kind);
        Assert.True(talk.RequiresTransferDraw);
        Assert.True(talk.CalendarWeek < new SeasonCalendar().ProspectConfirmWeek);   // 判定（総括）より前

        foreach (var tier in new[] { TransferHintTier.High, TransferHintTier.Mid, TransferHintTier.Low })
            Assert.True(talk.Variants.Count(v => v.TransferHint == tier) >= 2, $"{tier} の会話が2通り以上要る");
        Assert.All(talk.Variants, v => Assert.NotNull(v.TransferHint));

        // 数字・確率・「信頼度」は出さない／結果行は付けない（効果なし）。
        Assert.True(talk.Effect.IsEmpty);
        var all = talk.Text + string.Concat(talk.Variants.SelectMany(v => v.Lines).Select(l => l.Say));
        Assert.DoesNotContain("信頼", all);
        Assert.DoesNotContain("%", all);
        Assert.DoesNotContain("％", all);
        Assert.DoesNotMatch("[0-9０-９]", all);
        // 高い段でも確約にしない（異動はありうる）。
        foreach (var v in talk.Variants.Where(v => v.TransferHint == TransferHintTier.High))
            Assert.DoesNotContain("必ず", string.Concat(v.Lines.Select(l => l.Say)));
    }

    // ===== 場面（ノベル画面の背景・issue #1516） =====

    [Fact]
    public void Parse_SceneOmitted_DefaultsToGround()
    {
        var e = EventTableParser.Parse("events:\n  - id: x\n    text: \"t\"\n").Single();
        Assert.Equal(EventScene.Ground, e.Scene);
    }

    [Theory]
    [InlineData("ground", EventScene.Ground)]
    [InlineData("bench", EventScene.Bench)]
    [InlineData("school", EventScene.School)]
    [InlineData("clubroom", EventScene.Clubroom)]
    [InlineData("office", EventScene.Office)]
    [InlineData("camp", EventScene.Camp)]
    [InlineData("hall", EventScene.Hall)]
    [InlineData("night", EventScene.Night)]
    public void Parse_Scene_ReadsEveryPlace(string word, EventScene expected)
    {
        var e = EventTableParser.Parse($"events:\n  - id: x\n    scene: {word}\n    text: \"t\"\n").Single();
        Assert.Equal(expected, e.Scene);
    }

    /// <summary>
    /// 場面は次のイベントへ持ち越さない（1件目だけに書いたら2件目は既定のグラウンド）。
    /// </summary>
    [Fact]
    public void Parse_Scene_DoesNotLeakToNextEvent()
    {
        var events = EventTableParser.Parse(
            "events:\n  - id: a\n    scene: camp\n    text: \"t\"\n  - id: b\n    text: \"t\"\n");
        Assert.Equal(EventScene.Camp, events[0].Scene);
        Assert.Equal(EventScene.Ground, events[1].Scene);
    }

    /// <summary>
    /// 未知の場所は<b>例外</b>にすること。既定へ落とすと、綴りを間違えたイベントが黙ってグラウンドの背景で出る。
    /// </summary>
    [Fact]
    public void Parse_UnknownScene_Throws()
    {
        Assert.Throws<FormatException>(() => EventTableParser.Parse(
            "events:\n  - id: x\n    scene: gym\n    text: \"t\"\n"));
    }

    /// <summary>
    /// 正典は全イベントに場面を<b>明示</b>する（省略＝グラウンドに頼らない）。新しいイベントを足すときに
    /// 背景を考え忘れないための見張り。
    /// </summary>
    [Fact]
    public void RepositoryTable_EveryEventDeclaresScene()
    {
        var yaml = File.ReadAllText(TestData.Find("events.yaml"));
        var events = EventTableParser.Parse(yaml);
        var declared = yaml.Replace("\r\n", "\n").Split('\n').Count(l => l.StartsWith("    scene: "));
        Assert.Equal(events.Count, declared);
    }

    // ===== バリエーション抽選 =====

    [Fact]
    public void PickScript_IsStableForTheSameWeek_AndVariesAcrossWeeks()
    {
        var e = RepositoryEvents().First(x => x.Variants.Count >= 3);
        var rng = new Xoshiro256Random(20260813);

        // 同じ週なら何度引いても同じ会話（開き直しても文が変わらない）。
        var a = EventScheduler.PickScript(e, 12, rng);
        var b = EventScheduler.PickScript(e, 12, rng);
        Assert.Same(a, b);

        // 週をまたげば少なくとも1回は別の会話になる（固定化していない）。
        var seen = new HashSet<EventScript>();
        for (var w = 1; w <= 40; w++) seen.Add(EventScheduler.PickScript(e, w, rng));
        Assert.True(seen.Count >= 2, "週が変わっても同じ会話しか出ない");
    }

    [Fact]
    public void PickScript_DoesNotAdvanceTheParentStream()
    {
        // ★ 恒等の担保: バリエーションは Fork で引くので、通数を増やしても
        //    「いつ何が起きるか」（発火抽選の乱数列）は1語もずれない。
        var e = RepositoryEvents().First(x => x.Variants.Count >= 2);
        var a = new Xoshiro256Random(77);
        var b = new Xoshiro256Random(77);

        EventScheduler.PickScript(e, 5, a);
        for (var i = 0; i < 8; i++) Assert.Equal(b.NextDouble(), a.NextDouble(), 12);
    }

    // ===== 性格の匂わせ（issue #1599・オーナー決定2026-11-25の見せ方(b)） =====

    private const string PersonalityHintSample = @"
events:
  - id: clash
    kind: Choice
    text: ""もめた。""
    choices:
      - stance: scold
        label: ""叱る""
      - stance: listen
        label: ""聞く""
      - stance: captain
        label: ""任せる""
    variants:
      - hint: scold
        lines:
          - who: narration
            say: ""叱れば効きそう。""
      - hint: listen
        lines:
          - who: narration
            say: ""話を聞けば効きそう。""
      - hint: captain
        lines:
          - who: narration
            say: ""主将に任せれば効きそう。""
      - lines:
          - who: narration
            say: ""匂わせ無し。""
";

    [Fact]
    public void Parse_Hint_ReadsVariantPersonalityHint()
    {
        var e = EventTableParser.Parse(PersonalityHintSample).Single();
        Assert.Equal(
            new EventStance?[] { EventStance.Scold, EventStance.Listen, EventStance.Captain, null },
            e.Variants.Select(v => v.PersonalityHint).ToArray());
    }

    [Fact]
    public void Parse_Hint_UnknownStanceThrows()
    {
        Assert.Throws<FormatException>(() => EventTableParser.Parse(
            "events:\n  - id: x\n    kind: Choice\n    text: \"t\"\n    variants:\n      - hint: yell\n        lines:\n          - who: narration\n            say: \"a\"\n"));
    }

    [Fact]
    public void PickScript_PersonalityHint_PicksOnlyTheMatchingOrUntaggedVariant()
    {
        var e = EventTableParser.Parse(PersonalityHintSample).Single();
        var rng = new Xoshiro256Random(3);
        foreach (var week in new[] { 1, 2, 3, 4, 5 })
        {
            var script = EventScheduler.PickScript(e, week, 0, rng, hasOb: true, transferHint: null,
                personalityHint: EventStance.Listen);
            Assert.True(script.PersonalityHint is null or EventStance.Listen,
                $"listen を匂わせたのに {script.Lines[0].Say} が選ばれた");
        }
    }

    [Fact]
    public void RepositoryTable_BranchedEvents_HaveAHintedVariantForEachStance()
    {
        foreach (var id in new[] { "skipping_practice", "grade_friction", "selfish_clash" })
        {
            var e = RepositoryEvents().Single(x => x.Id == id);
            foreach (var stance in new[] { EventStance.Scold, EventStance.Listen, EventStance.Captain })
                Assert.True(e.Variants.Any(v => v.PersonalityHint == stance),
                    $"{id}: {stance} を匂わせる会話が無い");
        }
    }

}
