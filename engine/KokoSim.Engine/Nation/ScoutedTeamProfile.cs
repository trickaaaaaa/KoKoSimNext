using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation;

/// <summary>
/// 実体化済みの相手校（<see cref="Team"/>。実ゲームは永続ロスター <c>NationRosters.TeamFor</c>・既定は <see cref="StrengthTeamFactory.ForSchool"/> が返す）から
/// 6指標の <see cref="TeamStrength"/> を求める。自校と同じ <see cref="TeamStrengthProfile"/> を通すため、
/// レーダーの軸の意味とスケールが自校と完全に一致する（練習試合の相手選択で並べて比較できる）。
/// 乱数を使わない純関数（不変条件#2）。
/// </summary>
public static class ScoutedTeamProfile
{
    /// <summary>実体化済みチームの6指標。</summary>
    public static TeamStrength Compute(Team team, TeamStrengthCoefficients c)
        => TeamStrengthProfile.Compute(ToRoster(team), c);

    /// <summary>
    /// 相手校のランク（総合の等級）。**画面に出す相手校のランクはここだけから引く**（issue #737）。
    /// 学校に付いた抽象的な強さ（<see cref="School.Tier"/>）は実際に出場するチームと別に動くので、
    /// 次戦の相手を見せる画面（ホーム・試合前画面）はどちらもこの値にそろえる。
    /// 表示専用＝画面に出す点数（四捨五入）と同じランクにそろえる（<see cref="Tiers.FromDisplayed"/>）。
    /// </summary>
    public static Tier OverallTier(Team team, TeamStrengthCoefficients c)
        => Tiers.FromDisplayed(Compute(team, c).Overall);

    /// <summary>
    /// 試合層の <see cref="Player"/> を集計用の <see cref="DevelopingPlayer"/> へ写す（表示能力の逆投影）。
    /// 球速・スタミナは物理量で保持されているので <see cref="PitcherAttributes"/> の逆変換で Level に戻す。
    /// </summary>
    public static IReadOnlyList<DevelopingPlayer> ToRoster(Team team)
    {
        var roster = new List<DevelopingPlayer>(team.BattingOrder.Count + team.Reserves.Count);
        foreach (var p in team.BattingOrder) roster.Add(ToDeveloping(p));
        foreach (var p in team.Reserves) roster.Add(ToDeveloping(p));
        // 投手兼DH（大谷ルール）の先発投手は打順に入っているので二重に数えない（issue #2361）。
        if (team.StartingPitcher is { } sp && !team.BattingOrder.Contains(sp)) roster.Add(ToDeveloping(sp));
        return roster;
    }

    /// <summary>
    /// internal: <see cref="Roster.AiRosterFactory"/> が生成直後の <c>AiPlayer</c>（<see cref="Player"/> を持つ）を
    /// 能力ベースの <see cref="Season.PitcherRoleResolver.LeansPitcher(Season.DevelopingPlayer, Season.RosterCoefficients)"/>
    /// に通すのにも使う（issue #1792・怪物パッケージの対象選び）。
    /// </summary>
    internal static DevelopingPlayer ToDeveloping(Player p)
    {
        var dp = new DevelopingPlayer
        {
            Name = p.Name,
            Grade = p.Grade,
            Mental = p.Mental,
            PitcherSense = p.PitcherSense,
            Leadership = p.Leadership,
            Archetype = p.Pitching.Archetype,
            ArchetypeWeight = p.Pitching.ArchetypeWeight,
            StyleOffset = p.StyleOffset,
        };
        // 投影済み Player は守備位置適性を失っているので、逆投影では既知の配置（投手として置かれているか）から
        // 導出がその役割を返すよう適性を置き直す（#377: 役割を選手に持たせない）。
        // 材料は #381 で「投手能力の有無」から「配置」へ移した。生成経路では両者は常に同値だが、
        // 全選手が投手能力を持つようになった以上、能力の有無は役割を語らない（#366）。
        PitcherRoleResolver.SeedAptitudeForRole(dp, p.Position == Match.Field.FieldPosition.Pitcher);
        dp.SetLevel(AbilityKind.Contact, p.Contact);
        dp.SetLevel(AbilityKind.Power, p.Power);
        dp.SetLevel(AbilityKind.LaunchTendency, p.LaunchTendency);
        dp.SetLevel(AbilityKind.Discipline, p.Discipline);
        dp.SetLevel(AbilityKind.Speed, p.Speed);
        dp.SetLevel(AbilityKind.ArmStrength, p.ArmStrength);
        dp.SetLevel(AbilityKind.ThrowAccuracy, p.ThrowAccuracy);
        dp.SetLevel(AbilityKind.Fielding, p.Fielding);
        dp.SetLevel(AbilityKind.Catching, p.Catching);
        dp.SetLevel(AbilityKind.Bunt, p.Bunt);
        dp.SetLevel(AbilityKind.Steal, p.Steal);
        dp.SetLevel(AbilityKind.Baserunning, p.Baserunning);

        // 投手レベルは全選手ぶん戻す（#381）。6指標の投手力・選手層は上で置いた適性で投手を選び分けるので、
        // 投手として置かれていない選手の投手レベルが入っても <see cref="TeamStrengthProfile"/> の出力は動かない
        // （野手側の AverageLevel は打撃系の中核能力しか見ない）。
        var a = p.Pitching;
        dp.SetLevel(AbilityKind.Velocity, PitcherAttributes.LevelFromVelocityKmh(a.MaxVelocityKmh));
        dp.SetLevel(AbilityKind.Control, a.Control);
        dp.SetLevel(AbilityKind.Stamina, PitcherAttributes.LevelFromStaminaPitches(a.StaminaPitches));
        dp.SetLevel(AbilityKind.PitchRank, a.PitchRank);
        return dp;
    }
}
