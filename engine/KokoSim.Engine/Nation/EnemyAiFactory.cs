using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;

namespace KokoSim.Engine.Nation;

/// <summary>
/// 学校属性→敵AIプロファイルの対応（設計書11）。三層＝①采配能力 ②ティア(強さ由来) ③校風。
/// 自校戦と、フルシムで解く裏試合（<c>BackgroundMatchResolver</c>・設計書05 §1.4・11 §5）の両方で使う。
/// 敵AIの係数を変えると、自校戦だけでなく他校の勝敗や個人成績も変わる。
/// 集計モデル（<see cref="AggregateMatch"/>）はフルシムで解かない所の近道で、このブレインは回さない。
/// </summary>
public static class EnemyAiFactory
{
    /// <summary>学校の三層プロファイル。ティアは強さ由来（Tier enum の並び G=0〜S=7）。</summary>
    public static AiProfile ProfileFor(School school)
        => new(school.TacticalSense, (int)school.Tier, school.Style);

    /// <summary>
    /// 学校の敵AI采配（共通の采配システムに三層を被せる）。校風（<see cref="AiTacticsBrain.ApplyStyle"/>）に
    /// 加えて監督傾向（issue #55, <see cref="ManagerTraitEffects.ApplyTactics"/>）を采配係数へ重ねる。
    /// 傾向なし（既定）は恒等＝従来挙動・帯不変。継投系・抜擢型はここ（采配ブレイン）ではなくチーム編成側で効く。
    /// </summary>
    public static AiTacticsBrain BrainFor(
        School school,
        TacticsCoefficients? tactics = null,
        BaserunningCoefficients? baserunning = null,
        EnemyAiCoefficients? aiCoeff = null,
        Players.FormCoefficients? form = null,
        LineupCoefficients? lineup = null,
        Players.SkillCoefficients? skills = null,
        Match.Fielding.FieldingCoefficients? fielding = null,
        Roster.PersistentRosterCoefficients? roster = null)
        => BrainFor(ProfileFor(school), school.ManagerTraits, tactics, baserunning, aiCoeff, form, lineup, skills, fielding, roster);

    /// <summary>
    /// 三層プロファイルと監督傾向から敵AI采配を組む（<see cref="BrainFor(School,TacticsCoefficients?,BaserunningCoefficients?,EnemyAiCoefficients?,Players.FormCoefficients?,LineupCoefficients?,Players.SkillCoefficients?,Match.Fielding.FieldingCoefficients?,Roster.PersistentRosterCoefficients?)"/>
    /// の本体）。学校オブジェクトを持たない呼び出し（保存した試合の再生）が同じブレインを再構成できる入口。
    /// </summary>
    public static AiTacticsBrain BrainFor(
        AiProfile profile,
        IReadOnlyList<ManagerTrait> managerTraits,
        TacticsCoefficients? tactics = null,
        BaserunningCoefficients? baserunning = null,
        EnemyAiCoefficients? aiCoeff = null,
        Players.FormCoefficients? form = null,
        LineupCoefficients? lineup = null,
        Players.SkillCoefficients? skills = null,
        Match.Fielding.FieldingCoefficients? fielding = null,
        Roster.PersistentRosterCoefficients? roster = null)
    {
        var ai = aiCoeff ?? new EnemyAiCoefficients();
        var withTraits = ManagerTraitEffects.ApplyTactics(tactics ?? new TacticsCoefficients(), managerTraits, ai);
        return new AiTacticsBrain(profile, withTraits, baserunning, ai, form, lineup, skills, fielding, roster);
    }

    /// <summary>
    /// 打順の並べ替え（調子・設計書11 §4, issue #48）の乱数の種。学校ID＋年度＋母種（<c>AiRosterDeps.SeedMix</c>）
    /// だけで決まる専用ストリーム＝試合の乱数とは独立で、自校の相手としても裏試合でも同じ判断になる（issue #2988）。
    /// </summary>
    public static IRandomSource BattingOrderRng(int schoolId, int yearIndex, ulong seedMix)
        => Roster.AiRosterFactory.CohortSeed(schoolId, yearIndex, seedMix).Fork(0x0BDE_0000UL);

    /// <summary>
    /// 相手校のチームを仕上げる単一入口（issue #2988）。采配ブレインの打順の並べ替え（調子・校風・采配力）を通し、
    /// 投手枠・DH枠を <see cref="Team.WithBattingOrder"/> で引き直してから、ブレインを差す。自校の相手
    /// （Shell の PlayerMatchResolver）も他校どうしの裏試合（<c>BackgroundMatchResolver</c>）もここを通す＝
    /// 同じ学校・同じ年度なら同じ打順になる（設計書11 §5）。
    /// </summary>
    public static Team PrepareTeam(Team team, AiTacticsBrain brain, int schoolId, int yearIndex, ulong seedMix)
    {
        var reordered = brain.ComposeBattingOrder(team.BattingOrder, BattingOrderRng(schoolId, yearIndex, seedMix));
        return team.WithBattingOrder(reordered) with { Tactics = brain };
    }
}

/// <summary>
/// 裏試合フルシムの敵AI采配供給（<see cref="Tournaments.IEnemyBrainFactory"/> の既定実装）。全校の継投・交代を
/// <see cref="EnemyAiFactory.BrainFor"/> で駆動する（設計書11 / #40）。エンジン内で完結＝Shell はこれを差すだけ。
/// </summary>
public sealed class EnemyAiBrainFactory : Tournaments.IEnemyBrainFactory
{
    public Match.Tactics.ITacticsBrain BrainFor(School school) => EnemyAiFactory.BrainFor(school);

    /// <summary>自校の相手と同じ仕上げ（<see cref="EnemyAiFactory.PrepareTeam"/>）＝打順の並べ替えまで通す（issue #2988）。</summary>
    public Team PrepareTeam(Team team, School school, int yearIndex, ulong seedMix)
        => EnemyAiFactory.PrepareTeam(team, EnemyAiFactory.BrainFor(school), school.Id, yearIndex, seedMix);
}
