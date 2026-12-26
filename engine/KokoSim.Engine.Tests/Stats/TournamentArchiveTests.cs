using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Stats;

/// <summary>大会別アーカイブ（issue #77）: 学年バケツ振り分け・秋合算・当時の背番号スナップショットの検証。</summary>
public sealed class TournamentArchiveTests
{
    /// <summary>自校=後攻。指定 sourceId の打者が hits 本安打・home 生還した1試合。</summary>
    private static GameResult ManagerHomeGame(int sourceId, int hits, int runs) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 0, HomeRuns = runs,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
        HomeBatting = new[]
        {
            new BattingLine(1, FieldPosition.CenterField, "自1", hits + 1, hits + 1, hits, 0, 0, 0, 0, 0, 0,
                SourceId: sourceId, Runs: runs),
        },
    };

    /// <summary>自校=後攻。指定 sourceId の投手が outs アウト・strikeOuts 三振・earnedRuns 自責点の1試合（打者は別ID）。</summary>
    private static GameResult ManagerHomePitchingGame(int pitcherId, int outs, int strikeOuts, int earnedRuns) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = earnedRuns, HomeRuns = 0,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
        HomePitching = new[]
        {
            new PitchingLine("自投", outs, 0, 0, earnedRuns, strikeOuts, 0, 0,
                SourceId: pitcherId, EarnedRuns: earnedRuns),
        },
    };

    /// <summary>自校=後攻。ids の打者それぞれが hits 本安打した1試合（学年が混ざった大会の材料）。</summary>
    private static GameResult ManagerHomeGameMany(params (int Id, int Hits)[] batters)
    {
        var lines = new List<BattingLine>();
        var order = 1;
        foreach (var (id, hits) in batters)
            lines.Add(new BattingLine(order++, FieldPosition.CenterField, "自" + id, hits + 1, hits + 1, hits,
                0, 0, 0, 0, 0, 0, SourceId: id));
        return new GameResult
        {
            AwayName = "相手", HomeName = "自校", AwayRuns = 0, HomeRuns = 0,
            InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
            HomeBatting = lines,
        };
    }

    private static IReadOnlyDictionary<int, (int Grade, int UniformNumber)> Info(int id, int grade, int number)
        => new Dictionary<int, (int, int)> { [id] = (grade, number) };

    [Fact]
    public void Archive_RoutesPlayerToOwnGradeBucket_WithUniformSnapshot()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 2, runs: 1), managerIsAway: false);

        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(id: 1, grade: 2, number: 7));

        var g2 = store.Archive.Get(new TournamentArchiveKey(2, TournamentSlot.SummerPref), 1);
        Assert.NotNull(g2);
        Assert.Equal(2, g2!.Batting.Hits);
        Assert.Equal(1, g2.Batting.Runs);
        Assert.Equal(7, g2.UniformNumber);
        // 別学年の枠には入らない。
        Assert.Null(store.Archive.Get(new TournamentArchiveKey(1, TournamentSlot.SummerPref), 1));
    }

    [Fact]
    public void Archive_Autumn_MergesAcrossSubTournaments()
    {
        // 秋は県/地区/神宮を「n年秋」1枠に合算する（issue #77 決定）。
        var store = new PlayerStatStore();

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 2, runs: 1), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, grade: 1, number: 12));

        store.StartTournament(); // 次の秋の大会（地区）で今大会スコープはクリア
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 3, runs: 2), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, grade: 1, number: 12));

        var autumn = store.Archive.Get(new TournamentArchiveKey(1, TournamentSlot.Autumn), 1);
        Assert.NotNull(autumn);
        Assert.Equal(5, autumn!.Batting.Hits);  // 2 + 3 合算
        Assert.Equal(3, autumn.Batting.Runs);    // 1 + 2 合算
        Assert.Equal(2, autumn.Batting.Games);
    }

    // 項目1: 投手成績の振り分け（落ちると選手詳細の大会別の投手成績が消える）
    [Fact]
    public void Archive_RoutesPitchingToOwnGradeBucket()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomePitchingGame(pitcherId: 9, outs: 21, strikeOuts: 8, earnedRuns: 2), managerIsAway: false);

        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(9, grade: 3, number: 1), year: 4);

        var a = store.Archive.Get(new TournamentArchiveKey(3, TournamentSlot.SummerPref), 9);
        Assert.NotNull(a);
        Assert.Equal(21, a!.Pitching.Outs);
        Assert.Equal(8, a.Pitching.StrikeOuts);
        Assert.Equal(2, a.Pitching.EarnedRuns);
        Assert.Equal(1, a.Pitching.Games);
    }

    // 項目1: 秋の合算（県・地区・神宮の Outs/StrikeOuts が足される）
    [Fact]
    public void Archive_Autumn_MergesPitchingAcrossSubTournaments()
    {
        var store = new PlayerStatStore();
        var outs = new[] { 27, 18, 9 };
        var ks = new[] { 10, 5, 3 };
        for (var i = 0; i < 3; i++)
        {
            store.StartTournament();
            store.FoldGame(ManagerHomePitchingGame(9, outs[i], ks[i], earnedRuns: i), managerIsAway: false);
            store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(9, grade: 2, number: 1));
        }

        var a = store.Archive.Get(new TournamentArchiveKey(2, TournamentSlot.Autumn), 9);
        Assert.Equal(54, a!.Pitching.Outs);
        Assert.Equal(18, a.Pitching.StrikeOuts);
        Assert.Equal(3, a.Pitching.EarnedRuns);
        Assert.Equal(3, a.Pitching.Games);
    }

    // 項目2: 1〜3年が混ざった大会で、各自が自分の学年の枠だけに入る
    [Fact]
    public void Archive_MixedGrades_EachPlayerGoesOnlyToOwnGradeBucket()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGameMany((1, 1), (2, 2), (3, 3)), managerIsAway: false);
        var info = new Dictionary<int, (int Grade, int UniformNumber)>
        {
            [1] = (1, 18), [2] = (2, 9), [3] = (3, 4),
        };

        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, info);

        foreach (var (id, grade, hits, number) in new[] { (1, 1, 1, 18), (2, 2, 2, 9), (3, 3, 3, 4) })
        {
            var own = store.Archive.Get(new TournamentArchiveKey(grade, TournamentSlot.SummerPref), id);
            Assert.NotNull(own);
            Assert.Equal(hits, own!.Batting.Hits);
            Assert.Equal(number, own.UniformNumber);
            for (var g = 1; g <= 3; g++)
                if (g != grade)
                    Assert.Null(store.Archive.Get(new TournamentArchiveKey(g, TournamentSlot.SummerPref), id));
        }
    }

    // 項目3: 背番号の規則（同じ枠へ足すときは新しい番号・0は既存を消さない）
    [Fact]
    public void Archive_SameSlot_NewerUniformNumberOverwrites()
    {
        var store = new PlayerStatStore();
        foreach (var number in new[] { 12, 5 })
        {
            store.StartTournament();
            store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
            store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, grade: 1, number: number));
        }

        Assert.Equal(5, store.Archive.Get(new TournamentArchiveKey(1, TournamentSlot.Autumn), 1)!.UniformNumber);
    }

    [Fact]
    public void Archive_SameSlot_ZeroUniformNumberKeepsTheExistingOne()
    {
        var store = new PlayerStatStore();
        foreach (var number in new[] { 12, 0 })
        {
            store.StartTournament();
            store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
            store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, grade: 1, number: number));
        }

        var a = store.Archive.Get(new TournamentArchiveKey(1, TournamentSlot.Autumn), 1)!;
        Assert.Equal(12, a.UniformNumber);
        Assert.Equal(2, a.Batting.Hits); // 成績は合算されている
    }

    [Fact]
    public void Archive_Year_ZeroKeepsTheExistingYear()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, 1, 7), year: 3);
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, 1, 7)); // year 未指定

        Assert.Equal(3, store.Archive.Get(new TournamentArchiveKey(1, TournamentSlot.Autumn), 1)!.Year);
    }

    // 項目3: 最後の背番号を遡るとき、番号0の新しい枠は飛ばして古い枠の番号を返す
    [Fact]
    public void LastUniformNumber_SkipsNewerSlotWithZeroNumber()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, grade: 2, number: 14));
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.Autumn, Info(1, grade: 2, number: 0));   // 同学年の新しい枠
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, grade: 3, number: 0)); // 上の学年も0

        Assert.Equal(14, store.Archive.LastUniformNumber(1));
    }

    [Fact]
    public void Archive_KeepsSeparateSlotsAcrossGrades()
    {
        var store = new PlayerStatStore();

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, grade: 1, number: 7));

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(1, hits: 4, runs: 3), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, grade: 2, number: 1)); // 背番号が変わった

        var y1 = store.Archive.Get(new TournamentArchiveKey(1, TournamentSlot.SummerPref), 1);
        var y2 = store.Archive.Get(new TournamentArchiveKey(2, TournamentSlot.SummerPref), 1);
        Assert.Equal(1, y1!.Batting.Hits);
        Assert.Equal(7, y1.UniformNumber);  // 1年夏の当時の背番号
        Assert.Equal(4, y2!.Batting.Hits);
        Assert.Equal(1, y2.UniformNumber);  // 2年夏の当時の背番号
    }

    // ===== 最後に付けていた背番号（issue #586） =====

    /// <summary>
    /// 夏の引退で背番号を返上した3年でも、アーカイブから「当時の背番号」が引ける。
    /// これが無いと10月のドラフト指名で教え子名鑑の背番号が必ず 0 になる（issue #531 との噛み合わせ）。
    /// </summary>
    [Fact]
    public void LastUniformNumber_SurvivesRetirement()
    {
        var store = new PlayerStatStore();
        var player = new KokoSim.Engine.Season.DevelopingPlayer { Id = 1, Grade = 3, UniformNumber = 7 };

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 2, runs: 1), managerIsAway: false);
        // 実ゲームの順序（大会終了で確定 → 引退）。選手本体の番号をそのまま渡す。
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(player.Id, player.Grade, player.UniformNumber));

        // 夏の新チーム発足＝3年は引退し、背番号は返上される（RosterLifecycle・issue #531）。
        KokoSim.Engine.Season.RosterLifecycle.BeginNewTeam(new[] { player });
        Assert.Equal(0, player.UniformNumber);

        Assert.Equal(7, store.Archive.LastUniformNumber(1));
    }

    /// <summary>学年の高い順に探す（3年夏の番号が2年夏の番号に優先する）。</summary>
    [Fact]
    public void LastUniformNumber_PrefersTheLatestGrade()
    {
        var store = new PlayerStatStore();

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, grade: 2, number: 14));

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 3, runs: 1), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, grade: 3, number: 1));

        Assert.Equal(1, store.Archive.LastUniformNumber(1));
    }

    /// <summary>同学年では暦の新しい大会の番号が優先（夏県→夏甲子園→秋→センバツ。センバツは3月で4月の進級より前＝進級前の学年のまま記録される）。</summary>
    [Fact]
    public void LastUniformNumber_WithinGrade_PrefersTheLatestInCalendarOrder()
    {
        var order = new[]
        {
            (TournamentSlot.SummerPref, 11), (TournamentSlot.SummerKoshien, 12),
            (TournamentSlot.Autumn, 13), (TournamentSlot.Senbatsu, 14),
        };
        // 古い方から1枠ずつ足していき、足すたびにいちばん新しい枠の番号が返ること。
        var store = new PlayerStatStore();
        foreach (var (slot, number) in order)
        {
            store.StartTournament();
            store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 1, runs: 0), managerIsAway: false);
            store.ArchiveCurrentTournament(slot, Info(1, grade: 2, number: number));
            Assert.Equal(number, store.Archive.LastUniformNumber(1));
        }
    }

    /// <summary>一度も大会に出ていない選手は0（＝背番号なし）。落ちない。</summary>
    [Fact]
    public void LastUniformNumber_UnknownPlayer_IsZero()
        => Assert.Equal(0, new PlayerStatStore().Archive.LastUniformNumber(999));

    // issue #1112: 転任の退任スナップショット（PlayerStatStore.CloseForTransfer）が使う複写。
    [Fact]
    public void ReplaceWith_CopiesSlotsByValue_SoClearingTheSourceDoesNotAffectTheCopy()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 2, runs: 1), managerIsAway: false);
        store.FoldGame(ManagerHomePitchingGame(pitcherId: 9, outs: 21, strikeOuts: 8, earnedRuns: 2), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref,
            new Dictionary<int, (int, int)> { [1] = (1, 7), [9] = (1, 1) }, year: 5);

        var copy = new TournamentArchive();
        copy.ReplaceWith(store.Archive);
        store.Archive.Clear();

        Assert.Empty(store.Archive.Keys);
        var key = new TournamentArchiveKey(1, TournamentSlot.SummerPref);
        var a = copy.Get(key, 1);
        Assert.NotNull(a);
        Assert.Equal(2, a!.Batting.Hits);
        Assert.Equal(7, a.UniformNumber);
        Assert.Equal(5, a.Year);
        var p = copy.Get(key, 9);
        Assert.NotNull(p);
        Assert.Equal(21, p!.Pitching.Outs);
        Assert.Equal(8, p.Pitching.StrikeOuts);
        Assert.Equal(2, p.Pitching.EarnedRuns);
        Assert.Equal(1, p.UniformNumber);
    }

    // 浅いコピー（中身の共有）だと、複写元へ後から合算した分が複写側にも出てしまう。
    [Fact]
    public void ReplaceWith_IsADeepCopy_LaterMergesIntoTheSourceDoNotLeakIn()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, 1, 7), year: 5);

        var copy = new TournamentArchive();
        copy.ReplaceWith(store.Archive);

        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 1, runs: 0), managerIsAway: false);
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref, Info(1, 1, 3), year: 6);

        var key = new TournamentArchiveKey(1, TournamentSlot.SummerPref);
        Assert.Equal(2, store.Archive.Get(key, 1)!.Batting.Hits);
        var a = copy.Get(key, 1)!;
        Assert.Equal(1, a.Batting.Hits);
        Assert.Equal(7, a.UniformNumber);
        Assert.Equal(5, a.Year);
    }

    [Fact]
    public void Archive_SkipsPlayersWithUnknownGrade()
    {
        var store = new PlayerStatStore();
        store.StartTournament();
        store.FoldGame(ManagerHomeGame(sourceId: 1, hits: 2, runs: 1), managerIsAway: false);

        // 学年情報が無い選手はスキップ（枠が作られない）。
        store.ArchiveCurrentTournament(TournamentSlot.SummerPref,
            new Dictionary<int, (int, int)>());

        Assert.Empty(store.Archive.Keys);
    }
}
