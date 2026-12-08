namespace KokoSim.Engine.Season;

/// <summary>育成対象の能力種別（表示層, 1〜100）。</summary>
public enum AbilityKind
{
    // 野手
    Contact,
    Power,
    LaunchTendency,
    Discipline,
    Speed,
    ArmStrength,
    Fielding,
    Catching,
    // 投手
    Velocity,
    Control,
    Stamina,
    PitchRank,
    // 走塁系（設計書01 §1.2・設計書02 §4）: スキルから連続パラメータへ移行。末尾に追加し (int) 序列を不変に保つ。
    Bunt,         // バント: 犠打・セーフティの成功率
    Steal,        // 盗塁: スタートの速さ・盗塁成功率（走力とは別の判断・技術）
    Baserunning,  // 走塁判断: 進塁判断・本塁突入/自重の的確さ（実戦でのみ成長, §5.3a）
    ThrowAccuracy,// 送球精度: 肩(ArmStrength)から分離した送球の正確さ（§1.2）
    // 投手・追加育成能力（Issue #274）: 末尾追加で CoreTwelve 列は不変（不変条件#2）。
    Stuff,        // 球威: ストレートのホップ成分（rpm→ホップ量）を担う育成軸。球速練習の主効果。
}

public static class AbilityKinds
{
    public static readonly AbilityKind[] All = (AbilityKind[])Enum.GetValues(typeof(AbilityKind));
    /// <summary>野手の能力（打撃・走力・守備を含む8能力）。投手寄りでない選手の「中核能力」の並び。</summary>
    public static readonly AbilityKind[] Fielder =
    {
        AbilityKind.Contact, AbilityKind.Power, AbilityKind.LaunchTendency, AbilityKind.Discipline,
        AbilityKind.Speed, AbilityKind.ArmStrength, AbilityKind.Fielding, AbilityKind.Catching,
    };
    public static readonly AbilityKind[] Pitching =
    {
        AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank,
        AbilityKind.Stuff,
    };

    /// <summary>走塁系連続パラメータ（設計書02 §4）。バント・盗塁・走塁判断。</summary>
    public static readonly AbilityKind[] Running =
    {
        AbilityKind.Bunt, AbilityKind.Steal, AbilityKind.Baserunning,
    };

    /// <summary>
    /// 旧12能力（野手8＋投手4）。生成器はこれを反復して従来の乱数消費列を保つ。
    /// 走塁系・送球精度は 2A では乱数を引かず派生/既定値で設定する（決定論の後方互換）。
    /// </summary>
    public static readonly AbilityKind[] CoreTwelve =
    {
        AbilityKind.Contact, AbilityKind.Power, AbilityKind.LaunchTendency, AbilityKind.Discipline,
        AbilityKind.Speed, AbilityKind.ArmStrength, AbilityKind.Fielding, AbilityKind.Catching,
        AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank,
    };

    public static bool IsPitching(AbilityKind k) => k is AbilityKind.Velocity or AbilityKind.Control
        or AbilityKind.Stamina or AbilityKind.PitchRank or AbilityKind.Stuff;

    /// <summary>
    /// 画面に値を出さない能力（弾道・選球眼＝成績から読む能力。設計書24 §13・issue #1914。球威は回転数を分析画面で読む・issue #1976。
    /// 盗塁はスタートの速さ＝成績からも3年では読めない前提で隠し、伸びは言葉で返す・issue #2052）。
    /// 値・解決式・総合ランク／スカウト寸評／ドラフト注目度への寄与は変わらない＝表示だけを消す。
    /// 台帳（<see cref="Players.AbilityCatalog"/>）の <c>Hidden</c> と一致する（テストで固定）。
    /// </summary>
    public static bool IsHidden(AbilityKind k)
        => k is AbilityKind.LaunchTendency or AbilityKind.Discipline or AbilityKind.Stuff or AbilityKind.Steal;

    /// <summary>守備系（伸びしろ分野の判定に使用, 設計書01 §1.1）。</summary>
    public static bool IsDefense(AbilityKind k) => k is AbilityKind.Fielding or AbilityKind.Catching
        or AbilityKind.ArmStrength or AbilityKind.ThrowAccuracy;

    /// <summary>
    /// 能力が属する分野（伸びしろ倍率・成長タイプ・分野別指導力の分野判定の単一ソース）。
    /// 打撃＝スイング・選球眼・弾道、走塁＝走力・バント・盗塁・走塁判断（3分野のどれにも属さず
    /// 成長タイプは基本タイプに従う。伸びしろ倍率は打撃、指導力は守備・走塁）。
    /// </summary>
    public static GrowthDomain DomainOf(AbilityKind k) => k switch
    {
        AbilityKind.Velocity or AbilityKind.Control or AbilityKind.Stamina
            or AbilityKind.PitchRank or AbilityKind.Stuff => GrowthDomain.Pitching,
        AbilityKind.Fielding or AbilityKind.Catching or AbilityKind.ArmStrength
            or AbilityKind.ThrowAccuracy => GrowthDomain.Defense,
        AbilityKind.Speed or AbilityKind.Bunt or AbilityKind.Steal
            or AbilityKind.Baserunning => GrowthDomain.Running,
        _ => GrowthDomain.Batting,
    };
}
