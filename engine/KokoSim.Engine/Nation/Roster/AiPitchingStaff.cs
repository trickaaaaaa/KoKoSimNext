using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Tactics;

namespace KokoSim.Engine.Nation.Roster;

/// <summary>相手校の投手陣の型（issue #3562・オーナー決定 2026-12-31）。学校ごとに1つで、ゲームの中では変わらない。</summary>
public enum PitchingStaffType
{
    /// <summary>層が厚い（強い学校）。伸びの配り方を変えない。</summary>
    Deep,
    /// <summary>エースが1人だけ頭ひとつ抜けている、ふつうの学校。</summary>
    Standard,
    /// <summary>圧倒的なエースのワンマンチーム。控えには任せられない。</summary>
    OneMan,
    /// <summary>力の並んだ2人がいて、3人目からが落ちる。</summary>
    TwinAces,
}

/// <summary>
/// 相手校の投手陣の型（issue #3562）。以前は学年ごとに「エース格」を1人作り、進級の伸びも同じ学年なら同じ量だったので、
/// 中くらいの学校でもエースと2番手の力がほぼ同じ（差の中央 約2Lv）で、先発をKOすると出てきたばかりの控えのほうが打ちにくかった。
///
/// <para>作り方: 年間の成長（<see cref="AiRosterCycle"/> の逆算配分）のうち<b>投手能力の伸びだけ</b>を配り直す。
/// 翌夏のチームでエースになる投手の伸びを増やし、ほかの全員の伸びを同じ量だけ減らして、型の差（<see cref="Gap"/>）へ近づける。
/// 伸びは 0 より減らさない＝いまの能力は下げない。チームの総合は逆算配分がこれまでどおり学校の強さへ合わせる。</para>
///
/// <para>差がもう付いていれば何もしない＝年に何度当てても重ならない（4月の補正で二重に乗らない）。乱数は型と差を決める
/// 専用ストリームだけ＝選手の生成の乱数列を動かさない（不変条件#2）。</para>
/// </summary>
public static class AiPitchingStaff
{
    private const ulong TypeSalt = 0x57AF_F000UL;

    /// <summary>学校の投手陣の型。校風が「豪腕依存」なら強さによらずワンマン、ほかは強い学校が厚い型・それ以外は抽選。</summary>
    public static PitchingStaffType TypeFor(School school, AiRosterDeps deps)
    {
        if (school.Style == SchoolStyle.AceDependent) return PitchingStaffType.OneMan;
        var c = deps.Persistent;
        if (school.Strength >= c.StaffDeepFromStrength) return PitchingStaffType.Deep;
        var roll = Rolls(school, deps).Type;
        if (roll < c.StaffOneManShare) return PitchingStaffType.OneMan;
        return roll < c.StaffOneManShare + c.StaffTwinAcesShare ? PitchingStaffType.TwinAces : PitchingStaffType.Standard;
    }

    /// <summary>型が目指す差[Lv]（投手4能力の平均）。ワンマン・ふつうは1番手と2番手、2枚看板は2番手と3番手の差。</summary>
    public static double Gap(PitchingStaffType type, School school, AiRosterDeps deps)
    {
        var c = deps.Persistent;
        var u = Rolls(school, deps).Gap;
        return type switch
        {
            PitchingStaffType.OneMan => c.StaffOneManGapMin + (c.StaffOneManGapMax - c.StaffOneManGapMin) * u,
            PitchingStaffType.Standard => c.StaffStandardGapMin + (c.StaffStandardGapMax - c.StaffStandardGapMin) * u,
            PitchingStaffType.TwinAces => c.StaffTwinAcesGap,
            _ => 0.0,
        };
    }

    private static (double Type, double Gap) Rolls(School school, AiRosterDeps deps)
    {
        var rng = new Xoshiro256Random(TypeSalt ^ (ulong)(long)school.Id * 0x9E37_79B9UL ^ deps.SeedMix);
        return (rng.NextDouble(), rng.NextDouble());
    }

    /// <summary>
    /// 投手能力の伸びの配り直し。<paramref name="staff"/> の各選手について、もとの伸び（整数Lv）への増減[Lv]を返す（増減が無い選手は載せない）。
    /// </summary>
    /// <param name="staff">翌夏のチームの全員。<c>Score</c>＝伸ばす前の投手の力（4能力の平均Lv）、<c>Growth</c>＝もとの伸び（伸ばせない選手は0）。</param>
    /// <param name="type">投手陣の型。</param>
    /// <param name="gap">目指す差[Lv]。</param>
    /// <param name="aceGrowthFactor">エースに足せる伸びの上限（もとの伸びの何倍まで）。</param>
    /// <param name="aceShare">足りない差のうち、エースを伸ばして作る割合（残りはほかの投手の伸びを減らす）。片方で作り切れない分はもう片方で作る。</param>
    /// <param name="twinAcesWithin">2枚看板の2人の差をこの幅[Lv]に収める（2人目の伸びを増やす）。</param>
    internal static IReadOnlyDictionary<AiPlayer, int> Redistribute(
        IReadOnlyList<(AiPlayer Player, double Score, int Growth)> staff, PitchingStaffType type, double gap, double aceGrowthFactor,
        double aceShare = 1.0, double twinAcesWithin = 0.0)
    {
        var result = new Dictionary<AiPlayer, int>();
        var aces = type switch { PitchingStaffType.Deep => 0, PitchingStaffType.TwinAces => 2, _ => 1 };
        if (aces == 0 || staff.Count <= aces) return result;

        var ranked = staff.OrderByDescending(s => s.Score + s.Growth).ThenBy(s => s.Player.Id).ToList();
        var lastAce = ranked[aces - 1];
        var next = ranked[aces];
        var room = (int)Math.Round(lastAce.Growth * aceGrowthFactor);

        // 2枚看板: 先に2人目を1人目へ近づける。
        var closer = 0;
        if (aces == 2)
        {
            var apart = (int)Math.Round(ranked[0].Score + ranked[0].Growth - lastAce.Score - lastAce.Growth - twinAcesWithin);
            closer = Math.Clamp(apart, 0, room);
            if (closer > 0) result[lastAce.Player] = closer;
        }

        var missing = (int)Math.Round(gap - (lastAce.Score + lastAce.Growth + closer - next.Score - next.Growth));
        if (missing <= 0) return result;

        // エースを伸ばす分と、ほかの全員の伸びを同じだけ減らす分に分ける（同じだけ＝控えどうしの順番は変えない）。
        var less = Math.Min(missing - (int)Math.Round(missing * aceShare), next.Growth);
        var extra = Math.Min(missing - less, room - closer);
        less = missing - extra;
        for (var i = 0; i < aces; i++)
            if (extra > 0 && ranked[i].Growth > 0) result[ranked[i].Player] = extra + result.GetValueOrDefault(ranked[i].Player);
        if (less > 0)
            for (var i = aces; i < ranked.Count; i++)
                if (ranked[i].Growth > 0) result[ranked[i].Player] = -Math.Min(less, ranked[i].Growth);
        return result;
    }
}
