namespace KokoSim.Engine.Players;

/// <summary>
/// 投打の日本語表記（設計書01 §1.1c）。Assets側に散在していた同一ロジックの単一ソース（Issue #140）。
/// </summary>
public static class HandednessLabels
{
    public static string Throws(Handedness throws) => throws == Handedness.Left ? "左投" : "右投";

    public static string Bats(Handedness bats) => bats switch
    {
        Handedness.Left => "左打",
        Handedness.Switch => "両打",
        _ => "右打",
    };

    /// <summary>「右投左打」のような投打まとめ表記。</summary>
    public static string Combined(Handedness throws, Handedness bats) => Throws(throws) + Bats(bats);

    /// <summary>投法の表記（issue #1974・オーナー決定 2026-12-03）。上手投げも「オーバースロー」と出す。</summary>
    public static string Style(ThrowingStyle style) => style switch
    {
        ThrowingStyle.Sidearm => "サイドスロー",
        ThrowingStyle.Underhand => "アンダースロー",
        _ => "オーバースロー",
    };

    /// <summary>「右投左打・サイドスロー」のような投打＋投法の表記（issue #1974）。使うのは選手詳細だけ。ほかの画面は投法なしの <c>Combined(throws, bats)</c>（#2248）。</summary>
    public static string Combined(Handedness throws, Handedness bats, ThrowingStyle style)
        => Combined(throws, bats) + "・" + Style(style);
}
