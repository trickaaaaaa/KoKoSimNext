using System;
using System.Collections.Generic;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 練習メニューの分野（設計書03 §3.1 / 04 §1.4 備品）。練習道具はこの分野単位で効く。
/// 施設の効率係数（<see cref="TrainingCoefficients.FacilityCoef"/>）が全メニュー一律なのに対し、
/// 道具は「振っているメニューの分野」にだけ効く＝練習計画と噛み合う支出先になる。
/// </summary>
public enum TrainingField
{
    /// <summary>打撃（ミート打撃・長打打撃・選球練習・筋力トレ）。</summary>
    Batting,
    /// <summary>守備（内野・外野・捕手の守備練習・遠投送球。位置別のメニューは #1636 で廃止）。</summary>
    Defense,
    /// <summary>走塁（走塁練習・ランニング・バント練習）。</summary>
    BaseRunning,
    /// <summary>投手（投げ込み・変化球練習・球速強化）。</summary>
    Pitching,
}

/// <summary>練習メニュー → 分野の対応。分野判定はこのクラスにしか置かない（写像の単一ソース）。</summary>
public static class TrainingFields
{
    /// <summary>
    /// その週にこの選手が練習できるか（引退・学年別カレンダー・怪我。設計書03 §3.5・issue #2530）。
    /// 成長イベントの分野判定と、練習の適用（<c>DevelopmentModel</c> の怪我見送り）が同じ前提になるよう、ここに1つだけ置く。
    /// </summary>
    public static bool CanTrainThisWeek(DevelopingPlayer p, SeasonCalendar calendar, int week)
        => !p.IsRetired && calendar.CanTrain(p.Grade, week) && p.Injury == InjurySeverity.None;

    /// <summary>
    /// 練習を回す<b>前</b>に、その週に練習できる選手を控える（issue #2530）。1週の流れは「練習→怪我の発生・回復→成長イベント」なので、
    /// 成長イベントの時点で <see cref="CanTrainThisWeek"/> を読むと、発症した週は外れ・回復した週は入る（1週ずれる）。
    /// 成長イベントの分野判定はこの控えを使う。
    /// </summary>
    public static HashSet<DevelopingPlayer> SnapshotTrainable(
        IEnumerable<DevelopingPlayer> roster, SeasonCalendar calendar, int week)
    {
        var set = new HashSet<DevelopingPlayer>();
        foreach (var p in roster) if (CanTrainThisWeek(p, calendar, week)) set.Add(p);
        return set;
    }

    /// <summary>
    /// メニューの分野。休養は分野を持たないので <c>null</c>。
    /// メニューを追加したらここにも足すこと（<c>TrainingEquipmentTests</c> が取りこぼしを検出する）。
    /// </summary>
    public static TrainingField? OfOrNull(TrainingMenu menu) => menu switch
    {
        TrainingMenu.Batting => TrainingField.Batting,
        TrainingMenu.PowerHitting => TrainingField.Batting,
        TrainingMenu.PlateDiscipline => TrainingField.Batting,
        // 筋力トレは主効果がパワー＝打撃の道具（ティー・マシン）と同じ棚に置く。
        TrainingMenu.Strength => TrainingField.Batting,
        // 弾道専用メニュー（issue #1166）も打撃の道具棚。
        TrainingMenu.FlyBallHitting => TrainingField.Batting,
        TrainingMenu.GroundBallHitting => TrainingField.Batting,
        // 素振り・シート打撃（issue #2067）も打撃の道具棚。
        TrainingMenu.SwingPractice => TrainingField.Batting,
        TrainingMenu.ScrimmageBatting => TrainingField.Batting,

        TrainingMenu.InfieldDefense => TrainingField.Defense,
        TrainingMenu.OutfieldDefense => TrainingField.Defense,
        TrainingMenu.CatcherDefense => TrainingField.Defense,
        TrainingMenu.Throwing => TrainingField.Defense,

        TrainingMenu.BaseRunning => TrainingField.BaseRunning,
        TrainingMenu.Running => TrainingField.BaseRunning,
        // バントは小技＝走塁の棚（主効果はバント、副効果でミートも少し伸びる）。
        TrainingMenu.Bunt => TrainingField.BaseRunning,

        TrainingMenu.Pitching => TrainingField.Pitching,
        TrainingMenu.BreakingBall => TrainingField.Pitching,
        TrainingMenu.VelocityTraining => TrainingField.Pitching,

        TrainingMenu.Rest => null,
        _ => null,
    };

    /// <summary>成長イベントの分野 → 練習の分野（打撃⇔Batting／投球⇔Pitching／守備⇔Defense／走塁⇔BaseRunning）。</summary>
    public static TrainingField Of(GrowthDomain domain) => domain switch
    {
        GrowthDomain.Batting => TrainingField.Batting,
        GrowthDomain.Pitching => TrainingField.Pitching,
        GrowthDomain.Defense => TrainingField.Defense,
        GrowthDomain.Running => TrainingField.BaseRunning,
        _ => throw new ArgumentOutOfRangeException(nameof(domain), domain, null),
    };

    /// <summary>実効配分で1分以上の練習時間が入っている分野の集合（休養は分野なし）。</summary>
    public static IReadOnlyCollection<TrainingField> Trained(IReadOnlyList<MenuAllocation> allocations)
    {
        var set = new HashSet<TrainingField>();
        foreach (var a in allocations)
            if (a.Minutes >= 1 && OfOrNull(a.Menu) is { } f) set.Add(f);
        return set;
    }

    /// <summary>メニューの分野。休養を渡すと例外（呼び出し側で休養を除いてから使う）。</summary>
    public static TrainingField Of(TrainingMenu menu) =>
        OfOrNull(menu) ?? throw new ArgumentOutOfRangeException(
            nameof(menu), menu, "分野を持たないメニュー（休養）");
}

/// <summary>
/// 練習道具による分野別の成長倍率（設計書04 §1.4 備品）。1.0＝未所持。
/// 効き方は「配分した分を倍率ぶん増やしたのと同じ」＝<see cref="DevelopmentModel"/> の
/// 配分スケールと同じ位置に掛かる。全分野1.0（<see cref="None"/>／null）で従来と1ビット一致する（不変条件#2）。
/// </summary>
public sealed record EquipmentBonus
{
    public double Batting { get; init; } = 1.0;
    public double Defense { get; init; } = 1.0;
    public double BaseRunning { get; init; } = 1.0;
    public double Pitching { get; init; } = 1.0;

    /// <summary>道具なし（全分野1.0）。</summary>
    public static EquipmentBonus None { get; } = new();

    /// <summary>分野の倍率。</summary>
    public double For(TrainingField f) => f switch
    {
        TrainingField.Batting => Batting,
        TrainingField.Defense => Defense,
        TrainingField.BaseRunning => BaseRunning,
        TrainingField.Pitching => Pitching,
        _ => 1.0,
    };
}
