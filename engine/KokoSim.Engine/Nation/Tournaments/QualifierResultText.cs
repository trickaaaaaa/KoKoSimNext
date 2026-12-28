namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>1つの勝ち抜き大会で、その学校が何番目だったか（<paramref name="Place"/> は1から・<paramref name="Entrants"/> は出場校数）。</summary>
public sealed record SchoolPlacing(int SchoolId, int Place, int Entrants)
{
    /// <summary>順位付きの出場校（先頭が優勝校）から1校を探す。居なければ null。</summary>
    public static SchoolPlacing? Of(IReadOnlyList<int>? placementIds, int schoolId)
    {
        if (placementIds is null) return null;
        for (var i = 0; i < placementIds.Count; i++)
            if (placementIds[i] == schoolId) return new SchoolPlacing(schoolId, i + 1, placementIds.Count);
        return null;
    }
}

/// <summary>
/// 大会展望で、出場校が直前の大会でどこまで進んだかを大会名つきで書く（「九州大会優勝」「近畿大会ベスト8」・issue #3428）。
/// 夏の甲子園は全校が県大会の優勝校なので書かない。
/// </summary>
public static class QualifierResultText
{
    /// <summary>
    /// センバツ。ふつうは秋の地区大会（「九州大会優勝」）、東京・北海道は地区大会を兼ねる県大会（「東京都大会準優勝」）、
    /// 21世紀枠は秋の県大会（「福岡県大会ベスト8」）。控えが無い学校（古いセーブなど）は空。
    /// </summary>
    public static string Senbatsu(int prefectureId, bool century, SchoolPlacing? placing)
        => placing is null ? ""
            : century && !IsWholeRegion(prefectureId) ? PrefectureNames.JapaneseOf(prefectureId) + "大会" + Reached(placing)
            : Regional(prefectureId, placing);

    /// <summary>地区大会の結果（「九州大会優勝」）。</summary>
    public static string Regional(int prefectureId, SchoolPlacing? placing)
        => placing is null ? "" : PrefectureNames.RegionDisplayName(PrefectureNames.RegionOf(prefectureId)) + "大会" + Reached(placing);

    /// <summary>明治神宮大会。出るのは各地区の優勝校だけ。</summary>
    public static string Jingu(int prefectureId) => Regional(prefectureId, new SchoolPlacing(0, 1, 2));

    /// <summary>秋の地区大会に出る学校の、県大会の結果（「福岡大会準優勝」）。</summary>
    public static string Prefecture(int prefectureId, SchoolPlacing? placing)
        => placing is null ? "" : PrefectureNames.ShortOf(prefectureId) + "大会" + Reached(placing);

    /// <summary>
    /// どこまで進んだか。準優勝・ベスト4・ベスト8は <see cref="SchoolRecordBook.ReachedBy"/> と同じ区切り、それより前は「2回戦敗退」。
    /// 3位決定戦の勝ち負けは分けない（どちらもベスト4）。
    /// </summary>
    public static string Reached(SchoolPlacing p)
    {
        if (p.Place <= 1) return "優勝";
        var lostAt = RoundsRemaining(p.Place);
        return SchoolRecordBook.ReachedBy(lostAt) switch
        {
            BestResult.RunnerUp => "準優勝",
            BestResult.RoundOf4 => "ベスト4",
            BestResult.RoundOf8 => "ベスト8",
            _ => System.Math.Max(1, RoundsRemaining(p.Entrants) - lostAt + 1) + "回戦敗退",
        };
    }

    // 何番目の学校が、残り何ラウンドのカードで負けたか（2番目＝決勝＝1、3〜4番目＝準決勝＝2、5〜8番目＝3 …）。
    // 出場校数を入れれば、その大会のラウンド数になる。
    private static int RoundsRemaining(int place)
    {
        var rounds = 0;
        for (var size = 1; size < place; size *= 2) rounds++;
        return rounds;
    }

    private static bool IsWholeRegion(int prefectureId) => PrefectureNames.RegionOf(prefectureId) is "tokyo" or "hokkaido";
}
