namespace KokoSim.Engine.Season;

/// <summary>秋の県大会の結果で、地区大会（または出場校決定戦）へ進むときの場面の型（issue #1846）。</summary>
public enum RegionalQualifyKind
{
    /// <summary>出さない（出場枠外・県大会が地区大会を兼ねる地区）。</summary>
    None,
    /// <summary>県大会の順位が出場枠内で、地区大会へ出る。</summary>
    Direct,
    /// <summary>県大会の順位が出場校決定戦の枠で、これから決定戦を戦う。</summary>
    PlayoffPending,
    /// <summary>出場校決定戦に勝って（または不戦勝で）地区大会へ出る。</summary>
    PlayoffWon,
}

/// <summary>
/// 秋の県大会 → 地区大会、地区大会優勝 → 明治神宮大会へ進むときのマネージャーの会話の振り分けと結果行の文言
/// （設計書05 §1.5b・issue #1846）。保存済みの順位を読むだけで乱数を引かない＝決定論に触れない。
/// </summary>
public static class RegionalQualifyScene
{
    public const string RegionalEventId = "regional_qualified";
    public const string PlayoffEventId = "regional_playoff";
    public const string JinguEventId = "jingu_qualified";

    /// <summary>
    /// 場面の型。<paramref name="myRank"/> は県内順位（0基点・出場なしは-1）、<paramref name="berths"/> は自県の直接枠、
    /// <paramref name="playoffWon"/> は自校の決定戦の勝敗（まだ戦っていない・決定戦ではないなら null）。
    /// </summary>
    public static RegionalQualifyKind KindOf(
        bool singlePrefecture, int myRank, int berths, bool isPlayoffCandidate, bool? playoffWon)
    {
        if (singlePrefecture || myRank < 0) return RegionalQualifyKind.None;
        if (myRank < berths) return RegionalQualifyKind.Direct;
        if (!isPlayoffCandidate) return RegionalQualifyKind.None;
        return playoffWon switch
        {
            null => RegionalQualifyKind.PlayoffPending,
            true => RegionalQualifyKind.PlayoffWon,
            _ => RegionalQualifyKind.None,
        };
    }

    /// <summary>その型で積む場面ID。出さない型は null。</summary>
    public static string? EventIdOf(RegionalQualifyKind kind) => kind switch
    {
        RegionalQualifyKind.Direct or RegionalQualifyKind.PlayoffWon => RegionalEventId,
        RegionalQualifyKind.PlayoffPending => PlayoffEventId,
        _ => null,
    };

    /// <summary>結果行（会話の最終行）。<paramref name="region"/> は地区の表示名（「関東」など）。</summary>
    public static string RegionalResultLine(RegionalQualifyKind kind, string region, int myRank) => kind switch
    {
        RegionalQualifyKind.Direct => "県" + (myRank + 1) + "位で秋季" + region + "大会へ出場！",
        RegionalQualifyKind.PlayoffWon => "出場校決定戦に勝ち、秋季" + region + "大会へ出場！",
        RegionalQualifyKind.PlayoffPending => "県" + (myRank + 1) + "位で秋季" + region + "大会の出場校決定戦へ！",
        _ => "",
    };

    /// <summary>地区大会を勝ち抜いて神宮大会へ進むときの結果行。<paramref name="jinguName"/> は <see cref="DisplayNames.Jingu"/>。</summary>
    public static string JinguResultLine(string region, string jinguName)
        => "秋季" + region + "大会を制し、" + jinguName + "へ出場！";
}
