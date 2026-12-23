using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Season;

/// <summary>1メニューへの練習時間配分[分]（設計書03 §3.1）。record struct で要素まで不変。</summary>
public readonly record struct MenuAllocation(TrainingMenu Menu, int Minutes);

/// <summary>お任せプリセット種別（設計書03 §3.1）。Custom=手動配分。</summary>
public enum TrainingPreset
{
    Custom,
    PitcherAuto,        // 投手お任せ
    BatterAuto,         // 野手お任せ
    Balanced,           // バランス型
    DefenseFocus,       // 守備重視型
    AceDevelopment,     // エース育成型
    SluggerDevelopment, // 主砲育成型
    // issue #2385。セーブは名前で書くので並びは自由だが、末尾に足す。
    CatcherUtility,     // 捕手汎用（守備練習は捕手守備に固定）
    InfieldUtility,     // 内野汎用（同・内野守備）
    OutfieldUtility,    // 外野汎用（同・外野守備）
    SpeedDevelopment,   // 俊足・機動力型
    FinessePitcher,     // 技巧派投手型
    PowerPitcher,       // 速球派投手型
    WorkhorsePitcher,   // 先発完投型
}

/// <summary>
/// 選手ごとの練習計画（不変・値型的, 設計書03 §3.1）。複数メニューへ練習時間[分]を配分する。
/// immutable なので「他選手からコピー」は target.Plan = source.Plan の代入だけでコピー元を汚さない。
/// </summary>
public sealed record TrainingPlan
{
    public TrainingPreset Preset { get; init; } = TrainingPreset.Custom;

    /// <summary>手動配分（Preset=Custom のとき採用）。プリセット時は無視され Resolve が再生成する。</summary>
    public IReadOnlyList<MenuAllocation> Allocations { get; init; } = Array.Empty<MenuAllocation>();

    /// <summary>配分分の合計[分]（UIの残り時間表示に使う）。</summary>
    public int TotalMinutes()
    {
        var sum = 0;
        foreach (var a in Allocations) sum += a.Minutes;
        return sum;
    }

    /// <summary>
    /// 練習計画を組んでいない選手（<see cref="DevelopingPlayer.Plan"/>=null）の既定＝全員バランス型（issue #680）。
    /// 以前はゲームが判定した投手らしさで投手お任せ/野手お任せを選んでいたが、守備位置・投手適性は
    /// プレイヤーが決めるものなので判定を使わない。
    /// </summary>
    public static TrainingPlan Default => new() { Preset = TrainingPreset.Balanced };
}

/// <summary>
/// 名前を付けて保存した1週間の練習の配分（週テンプレート・設計書03 §1・issue #222⑤）。どの選手にも当てられる。
/// セーブに載る（issue #2583・オーナー決定 2026-12-23）。
/// </summary>
public sealed record TrainingTemplate(string Name, TrainingPlan Plan);
