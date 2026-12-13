using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Nation;

/// <summary>
/// 現代ルールのトグル群（設計書05 §1.3 / CHANGELOG 31）。DH・タイブレーク・球数制限。
/// 各ルールに「導入年」を持たせ、過去年代から始めるプレイでは導入年以降に自動適用。
/// 常に年代どおり＝プレイヤーが手動でOFFにする設定は作らない（2026-11-23 決定・#1477）。
/// </summary>
public sealed record ModernRules
{
    /// <summary>導入年（この年以降、既定でON）。実史準拠の既定値。</summary>
    public int DhIntroYear { get; init; } = 2026;         // 2026春（センバツ・都道府県の春季大会）から（issue #2330）
    public int TieBreakIntroYear { get; init; } = 2018;   // タイブレーク導入
    public int PitchLimitIntroYear { get; init; } = 2020; // 1週間500球

    /// <summary>指定年で有効か（導入年以降＝自動ON）。</summary>
    public bool DhEnabled(int year) => year >= DhIntroYear;
    public bool TieBreakEnabled(int year) => year >= TieBreakIntroYear;
    public bool PitchLimitEnabled(int year) => year >= PitchLimitIntroYear;

    /// <summary>1投手1週間の球数上限（設計書05 §1.3。PitchLimit無効時は上限なし=int.MaxValue）。</summary>
    public int WeeklyPitchLimit { get; init; } = 500;
    public int EffectiveWeeklyPitchLimit(int year)
        => PitchLimitEnabled(year) ? WeeklyPitchLimit : int.MaxValue;

    /// <summary>
    /// 「1週間」の実体＝持ち越し球数を数える日数（設計書05 §1.3。実ルールどおり当日を含む7日間）。
    /// <b>上限値と同じ場所に置く</b>＝窓だけ／上限だけを変えると意味が壊れるため
    /// （<see cref="Tournaments.PriorWeekPitchLookup"/> はこの値だけを見る）。
    /// </summary>
    public int WeeklyPitchWindowDays { get; init; } = 7;

    /// <summary>
    /// 暦年に応じたタイブレーク・球数制限を <see cref="GameContext"/> へ反映する（設計書05 §1.3, issue #252）。
    /// TieBreakEnabled/WeeklyPitchLimit だけを上書きし、他フィールド（MercyRuleEnabled 等）は呼び出し側のまま。
    /// </summary>
    public GameContext ApplyTo(GameContext ctx, int year) => ctx with
    {
        TieBreakEnabled = TieBreakEnabled(year),
        WeeklyPitchLimit = EffectiveWeeklyPitchLimit(year),
    };
}
