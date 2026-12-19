using System.Collections.Generic;

namespace KokoSim.Engine.Season;

/// <summary>
/// 練習計画→実効配分の解決（設計書03 §3.1）。プリセットは現在の budget を満たすよう再生成、
/// Custom は保存済み配分を budget にクランプ（超過は比例縮小、不足は idle）。乱数不使用の決定論。
/// </summary>
public static class TrainingPresets
{
    /// <summary>練習時間の最小刻み[分]。配分は必ずこの倍数になる（UIの±ステップと共有）。</summary>
    public const int StepMinutes = 10;

    // プリセットの守備練習の置き場（issue #1636）。解決時に選手のふだんの守備練習（内野／外野／捕手）へ置き換える
    // （<see cref="Resolve(TrainingPlan,int,TrainingMenu)"/> の defenseMenu）。既定は内野。
    private const TrainingMenu GroupDefense = TrainingMenu.InfieldDefense;

    // 各プリセットのメニュー群＋相対重み（休養枠は置かない＝配分合計が budget ちょうどになる・issue #1224）。重みはメニュー配分の厚み（データ駆動化余地あり）。
    private static readonly (TrainingMenu Menu, double Weight)[] PitcherAuto =
    {
        (TrainingMenu.Pitching, 1), (TrainingMenu.BreakingBall, 1), (TrainingMenu.Running, 1),
        (TrainingMenu.VelocityTraining, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] BatterAuto =
    {
        (TrainingMenu.Batting, 1), (TrainingMenu.PowerHitting, 1), (TrainingMenu.PlateDiscipline, 1),
        (TrainingMenu.Strength, 1), (GroupDefense, 1), (TrainingMenu.BaseRunning, 1),
        (TrainingMenu.Throwing, 1), (TrainingMenu.Bunt, 1)
    };

    // バランス型（練習計画を組んでいない選手の既定でもある）。全員共通の配分＝ゲームが判定した
    // 投手らしさ（PitcherRoleResolver.LeansPitcher）で中身を変えない。守備位置・投手適性は
    // プレイヤーが決めるもの（issue #680）なので、投手向けの厚い配分は「投手お任せ」等を選んだ時だけ。
    // 土台（打撃・投げ込み・守備・走塁・筋力・遠投）に、球速練習・変化球練習を少しだけ足す（issue #2085・2026-12-05 オーナー決定 案A）。
    // 重みは週300分（30刻み）のときの刻み数そのもの＝打撃70・投げ込み50・守備40・走塁40・筋力40・遠投30・球速20・変化球10。
    // 足す前（打撃90・投げ込み50・守備40・走塁40・筋力40・遠投40）から、投げ込みは50のまま残し（制球の伸びと技巧派を守る・
    // 2026-12-06 オーナー判断）、打撃と遠投から削った。割合は growth-shape（--mix・--plan）で選んだ（PR #2116 に表）。
    private static readonly (TrainingMenu Menu, double Weight)[] BalancedBaseTable =
    {
        (TrainingMenu.Batting, 7), (TrainingMenu.Pitching, 5), (GroupDefense, 4),
        (TrainingMenu.BaseRunning, 4), (TrainingMenu.Strength, 4), (TrainingMenu.Throwing, 3),
    };

    // 土台に足す投手の練習（issue #2085）。既定のまま3年育てた投手の最速・キレが伸びない（#2065 の実測で +0.1km/h・−0.3）のを直す。
    // 表の先頭に置く＝練習時間が少ないとき（250分など）も端数の刻みを先に取り、0分にならない。
    private static readonly (TrainingMenu Menu, double Weight)[] BalancedPitchingTouch =
    {
        (TrainingMenu.VelocityTraining, 2), (TrainingMenu.BreakingBall, 1),
    };

    private static readonly (TrainingMenu Menu, double Weight)[] Balanced = Concat(BalancedPitchingTouch, BalancedBaseTable);

    private static (TrainingMenu Menu, double Weight)[] Concat(
        (TrainingMenu Menu, double Weight)[] a, (TrainingMenu Menu, double Weight)[] b)
    {
        var r = new (TrainingMenu Menu, double Weight)[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }

    /// <summary>バランス型の土台（球速・変化球を足す前）。育成の形の比較（growth-shape）が、土台＋足す量を変えて試すための口。</summary>
    public static IReadOnlyList<(TrainingMenu Menu, double Weight)> BalancedBase => BalancedBaseTable;

    /// <summary>重みの表（<see cref="GroupDefense"/> は <paramref name="defenseMenu"/> に置き換える）を配分へ解く。比較・試算用。</summary>
    public static IReadOnlyList<MenuAllocation> ResolveTable(IReadOnlyList<(TrainingMenu Menu, double Weight)> table,
        int budgetMinutes, TrainingMenu defenseMenu)
    {
        var copy = new (TrainingMenu Menu, double Weight)[table.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = (table[i].Menu == GroupDefense ? defenseMenu : table[i].Menu, table[i].Weight);
        return budgetMinutes <= 0 ? System.Array.Empty<MenuAllocation>() : DistributeByWeight(copy, budgetMinutes);
    }

    // 練習画面の配分欄に行が無いメニューはプリセットに入れない。入れるとその分が
    // 画面の合計に数えられず「残り 70/300分」と余って見えた（issue #1534）。
    private static readonly (TrainingMenu Menu, double Weight)[] DefenseFocus =
    {
        (GroupDefense, 3), (TrainingMenu.Throwing, 2), (TrainingMenu.Batting, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] AceDevelopment =
    {
        (TrainingMenu.Pitching, 3), (TrainingMenu.VelocityTraining, 2), (TrainingMenu.BreakingBall, 2),
        (TrainingMenu.Running, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] SluggerDevelopment =
    {
        (TrainingMenu.PowerHitting, 3), (TrainingMenu.Batting, 2), (TrainingMenu.Strength, 2),
        (GroupDefense, 1)
    };

    // ── issue #2385（2026-12-19 オーナー決定の配分。重みの合計はどれも10＝週300分なら1あたり30分で割り切れる） ──

    // 守備グループを固定する3つ。選手のふだんのグループへ置き換えない（HasFixedDefense）＝コンバート先として選べる。
    private static readonly (TrainingMenu Menu, double Weight)[] CatcherUtility =
    {
        (TrainingMenu.CatcherDefense, 4), (TrainingMenu.Throwing, 3), (TrainingMenu.Batting, 2), (TrainingMenu.Strength, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] InfieldUtility =
    {
        (TrainingMenu.InfieldDefense, 4), (TrainingMenu.Throwing, 2), (TrainingMenu.Batting, 2),
        (TrainingMenu.BaseRunning, 1), (TrainingMenu.Bunt, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] OutfieldUtility =
    {
        (TrainingMenu.OutfieldDefense, 3), (TrainingMenu.Throwing, 2), (TrainingMenu.BaseRunning, 2),
        (TrainingMenu.Batting, 2), (TrainingMenu.PowerHitting, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] SpeedDevelopment =
    {
        (TrainingMenu.BaseRunning, 4), (TrainingMenu.Batting, 3), (TrainingMenu.Bunt, 2), (GroupDefense, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] FinessePitcher =
    {
        (TrainingMenu.Pitching, 4), (TrainingMenu.BreakingBall, 3), (TrainingMenu.Running, 2),
        (TrainingMenu.VelocityTraining, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] PowerPitcher =
    {
        (TrainingMenu.VelocityTraining, 4), (TrainingMenu.Strength, 3), (TrainingMenu.Running, 2),
        (TrainingMenu.Pitching, 1)
    };

    private static readonly (TrainingMenu Menu, double Weight)[] WorkhorsePitcher =
    {
        (TrainingMenu.Running, 4), (TrainingMenu.Pitching, 3), (TrainingMenu.BreakingBall, 2),
        (TrainingMenu.VelocityTraining, 1)
    };

    /// <summary>
    /// 守備練習のグループを固定するプリセットか（issue #2385）。内野汎用の行は <see cref="GroupDefense"/> と同じ値なので、
    /// 表の中身では「固定」と「ふだんのグループの置き場」を見分けられない＝プリセットの種別で見る。
    /// </summary>
    private static bool HasFixedDefense(TrainingPreset preset) => preset is
        TrainingPreset.CatcherUtility or TrainingPreset.InfieldUtility or TrainingPreset.OutfieldUtility;

    /// <summary>プランを実効配分（分）へ解決する。プリセットの守備練習は内野守備練習（選手が分かるなら下の多重定義を使う）。</summary>
    public static IReadOnlyList<MenuAllocation> Resolve(TrainingPlan plan, int budgetMinutes)
        => Resolve(plan, budgetMinutes, GroupDefense);

    /// <summary>
    /// プランを実効配分（分）へ解決する。プリセットの守備練習は選手のふだんの守備練習
    /// （<see cref="DefenseGroups.HomeMenu"/>＝就いている位置のグループ、控えは一番得意な位置のグループ・issue #1636）。
    /// </summary>
    public static IReadOnlyList<MenuAllocation> Resolve(TrainingPlan plan, int budgetMinutes,
        DevelopingPlayer player, Match.Field.FieldPosition? assignedPosition)
        => Resolve(plan, budgetMinutes, DefenseGroups.HomeMenu(player, assignedPosition));

    /// <summary>
    /// プランを実効配分（分）へ解決する。プリセットの守備練習は <paramref name="defenseMenu"/> にする
    /// （守備グループを固定するプリセット＝捕手汎用・内野汎用・外野汎用は置き換えない・issue #2385）。
    /// </summary>
    public static IReadOnlyList<MenuAllocation> Resolve(TrainingPlan plan, int budgetMinutes, TrainingMenu defenseMenu)
    {
        if (budgetMinutes <= 0) return System.Array.Empty<MenuAllocation>();

        if (plan.Preset == TrainingPreset.Custom)
            return ResolveCustom(plan.Allocations, budgetMinutes);

        var table = TableFor(plan.Preset);
        if (defenseMenu != GroupDefense && !HasFixedDefense(plan.Preset))
        {
            var swapped = new (TrainingMenu Menu, double Weight)[table.Length];
            for (var i = 0; i < table.Length; i++)
                swapped[i] = (table[i].Menu == GroupDefense ? defenseMenu : table[i].Menu, table[i].Weight);
            table = swapped;
        }
        return DistributeByWeight(table, budgetMinutes);
    }

    /// <summary>実効配分のうち休養枠が週の練習時間（<paramref name="budgetMinutes"/>）に占める割合（0〜1）。</summary>
    public static double RestShare(TrainingPlan plan, int budgetMinutes)
    {
        if (budgetMinutes <= 0) return 0.0;
        var rest = 0;
        foreach (var a in Resolve(plan, budgetMinutes))
            if (a.Menu == TrainingMenu.Rest) rest += System.Math.Max(0, a.Minutes);
        return System.Math.Min(1.0, rest / (double)budgetMinutes);
    }

    private static (TrainingMenu Menu, double Weight)[] TableFor(TrainingPreset preset) => preset switch
    {
        TrainingPreset.PitcherAuto => PitcherAuto,
        TrainingPreset.BatterAuto => BatterAuto,
        TrainingPreset.Balanced => Balanced,
        TrainingPreset.DefenseFocus => DefenseFocus,
        TrainingPreset.AceDevelopment => AceDevelopment,
        TrainingPreset.SluggerDevelopment => SluggerDevelopment,
        TrainingPreset.CatcherUtility => CatcherUtility,
        TrainingPreset.InfieldUtility => InfieldUtility,
        TrainingPreset.OutfieldUtility => OutfieldUtility,
        TrainingPreset.SpeedDevelopment => SpeedDevelopment,
        TrainingPreset.FinessePitcher => FinessePitcher,
        TrainingPreset.PowerPitcher => PowerPitcher,
        TrainingPreset.WorkhorsePitcher => WorkhorsePitcher,
        _ => Balanced,
    };

    /// <summary>プリセット（Custom 以外）が主効果・副効果で伸ばす能力。</summary>
    public static IReadOnlyCollection<AbilityKind> AbilitiesGrownBy(TrainingPreset preset) => AbilitiesGrownBy(TableFor(preset));

    /// <summary>
    /// 新入生の入学時の下げ（<see cref="RosterCoefficients.IntakeDrop"/>・issue #865）を掛ける能力＝お任せ（<see cref="TrainingPlan.Default"/>）の
    /// <b>土台</b>で伸びる能力。お任せで伸びない能力は下げない（下げると卒業まで取り戻せない）。
    /// issue #2085 でバランス型に足した球速練習・変化球練習の少量は含めない＝最速・キレ・球威は下げない
    /// （少量の伸びは下げ幅 <see cref="RosterCoefficients.IntakeDrop"/> に届かず、下げると卒業時が今より低くなる）。
    /// </summary>
    public static IReadOnlyCollection<AbilityKind> IntakeDropAbilities() => AbilitiesGrownBy(BalancedBaseTable);

    private static IReadOnlyCollection<AbilityKind> AbilitiesGrownBy((TrainingMenu Menu, double Weight)[] table)
    {
        var set = new HashSet<AbilityKind>();
        foreach (var (menu, _) in table)
        {
            var e = TrainingMenus.Effects(menu);
            if (e.Main is { } m) set.Add(m);
            foreach (var k in e.Subs) set.Add(k);
        }
        return set;
    }

    /// <summary>手動配分を budget にクランプ。超過は比例縮小、不足は idle（そのまま）。</summary>
    private static IReadOnlyList<MenuAllocation> ResolveCustom(
        IReadOnlyList<MenuAllocation> allocations, int budgetMinutes)
    {
        var total = 0;
        foreach (var a in allocations) total += System.Math.Max(0, a.Minutes);
        if (total <= budgetMinutes) return allocations;

        // 超過: 各配分の分を重みとして budget を按分（比例縮小）。
        var weighted = new (TrainingMenu, double)[allocations.Count];
        for (var i = 0; i < allocations.Count; i++)
            weighted[i] = (allocations[i].Menu, System.Math.Max(0, allocations[i].Minutes));
        return DistributeByWeight(weighted, budgetMinutes);
    }

    /// <summary>重みに比例して budget を StepMinutes 刻みで配分（端数刻みは先頭から+1、決定論）。
    /// 配分はすべて StepMinutes の倍数になり、合計 = (budget / StepMinutes) × StepMinutes
    /// （budget が刻みの倍数なら合計=budget を厳密保証。端数未満は idle）。</summary>
    private static IReadOnlyList<MenuAllocation> DistributeByWeight(
        (TrainingMenu Menu, double Weight)[] table, int budgetMinutes)
    {
        var sumW = 0.0;
        foreach (var (_, w) in table) sumW += w;
        if (sumW <= 0) return System.Array.Empty<MenuAllocation>();

        var units = budgetMinutes / StepMinutes;   // 配分する刻み数（例: 300/10=30）
        if (units <= 0) return System.Array.Empty<MenuAllocation>();

        var unit = new int[table.Length];
        var assigned = 0;
        for (var i = 0; i < table.Length; i++)
        {
            unit[i] = (int)(units * table[i].Weight / sumW); // floor
            assigned += unit[i];
        }
        // 端数刻みを先頭から+1して刻み総数を units に一致させる（決定論）。
        var remainder = units - assigned;
        for (var i = 0; i < table.Length && remainder > 0; i++)
        {
            unit[i]++;
            remainder--;
        }

        var result = new List<MenuAllocation>(table.Length);
        for (var i = 0; i < table.Length; i++)
            if (unit[i] > 0) result.Add(new MenuAllocation(table[i].Menu, unit[i] * StepMinutes));
        return result;
    }
}
