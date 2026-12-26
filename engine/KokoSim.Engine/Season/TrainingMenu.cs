using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Season;

/// <summary>練習メニュー（設計書03 §3.1）。</summary>
public enum TrainingMenu
{
    Batting,        // ミート打撃: 主効果=ミート、副効果=選球眼
    PowerHitting,   // 長打打撃: 主効果=パワー、副効果=弾道
    PlateDiscipline,// 選球練習: 主効果=選球眼、副効果=ミート
    Strength,     // 筋力トレ: 主効果=パワー、副効果=肩（筋肉バカ育成向け）
    BaseRunning,  // 走塁練習
    // 守備練習（守備地力: 主効果=守備、副効果=捕球）は内野／外野／捕手の3つ（issue #1636・2026-11-28 オーナー決定）。
    // どれも守備・捕球の伸びは同じで、違うのは伸びる適性の位置だけ（グループの位置。重く伸ばす位置は DefenseGroups が決める）。
    // 旧「守備」「位置別守備（投〜右）」「内野/外野の汎用守備」は廃止＝古いセーブは読み込み時に置き換える（TrainingMenuMigration）。
    InfieldDefense,  // 内野守備練習: 投・一・二・三・遊
    OutfieldDefense, // 外野守備練習: 左・中・右
    CatcherDefense,  // 捕手守備練習: 捕
    Throwing,     // 遠投・送球
    Pitching,     // 投げ込み
    BreakingBall, // 変化球練習
    Running,      // ランニング
    VelocityTraining, // 球速強化（下半身・全力投球）: 主効果=球速のみ、副効果なし（コントロールは上げない）
    Bunt,         // バント練習: 主効果=バント、副効果=ミート（バットコントロール）
    // 弾道専用メニュー（設計書03 §3.1・issue #1166）: 弾道(LaunchTendency)を両方向に少し動かす。
    // Rest の前に足す（列挙は名前で保存するため、Rest より後ろに足すとセーブへの影響は無いが
    // 並び自体は見た目の都合でここに置く＝保存は壊れない）。
    FlyBallHitting,    // フライ打撃（仮称: 上げる打撃）: 主効果=弾道（フライ方向）、副効果=パワー
    GroundBallHitting, // ゴロ打撃（仮称: 転がす打撃）: 主効果=弾道（ゴロ方向）、副効果=ミート
    // 練習メニュー改訂（設計書03 §3.1・issue #2067・2026-12-05 オーナー決定）。弾道専用メニューと同じ理由で
    // Rest の前に足す（列挙は名前で保存するため、Rest より後ろに足すとセーブへの影響は無いが見た目の都合でここに置く）。
    SwingPractice,     // 素振り: 主効果=スイングスピード（隠し能力・#2044・HiddenTraitCatalog.SwingSpeed の Growth が配線）、副効果=ミート
    ScrimmageBatting,  // シート打撃: 実戦形式。積極性・緩急への強さ・変化球対応に少し経験が入る
                        // （HiddenTraitCatalog の Experience・#2046〜#2048）。控えの実戦経験の手段。
    Rest,         // 休養
}

/// <summary>弾道(LaunchTendency)専用メニューの成長方向（設計書03 §3.1・issue #1166）。他の能力は常に Up。</summary>
public enum GrowthDirection
{
    Up,
    Down,
}

/// <summary>
/// 練習メニューの効果（設計書03 §3.1）。能力値（Main/Subs）と守備位置適性（AptitudeGroup）の両レイヤーを持つ。
/// AptitudeGroup は守備練習だけが持つ: そのグループの位置の適性が伸びる（重く伸ばす位置と他の位置の重みは
/// <see cref="TrainingCoefficients.GroupDefenseFocusAptitudeWeight"/>／<see cref="TrainingCoefficients.GroupDefenseOtherAptitudeWeight"/>）。
/// MainDirection は Main が弾道のときだけ意味を持つ（他の能力は常に Up）。
/// </summary>
public readonly record struct MenuEffect(
    AbilityKind? Main,
    AbilityKind[] Subs,
    DefenseGroup? AptitudeGroup,
    GrowthDirection MainDirection = GrowthDirection.Up);

public static class TrainingMenus
{
    private static readonly AbilityKind[] None = System.Array.Empty<AbilityKind>();
    private static readonly DefenseGroup? NoPos = null;

    private static MenuEffect GroupDefense(DefenseGroup g) =>
        new(AbilityKind.Fielding, new[] { AbilityKind.Catching }, g);

    /// <summary>メニュー→効果。副効果は sub_factor 倍（`TrainingCoefficients.SubFactorFor` に個別指定があればそれ）で入る。休養は効果なし。設計書03 §3.1。</summary>
    public static MenuEffect Effects(TrainingMenu menu) => menu switch
    {
        TrainingMenu.Batting => new(AbilityKind.Contact, new[] { AbilityKind.Discipline }, NoPos),
        TrainingMenu.PowerHitting => new(AbilityKind.Power, new[] { AbilityKind.LaunchTendency }, NoPos),
        TrainingMenu.PlateDiscipline => new(AbilityKind.Discipline, new[] { AbilityKind.Contact }, NoPos),
        TrainingMenu.Strength => new(AbilityKind.Power, new[] { AbilityKind.ArmStrength }, NoPos),
        // 副効果は盗塁（スタートの速さ・技術。走力とは別・issue #1168）。
        TrainingMenu.BaseRunning => new(AbilityKind.Speed, new[] { AbilityKind.Steal }, NoPos),
        // 守備練習（issue #1636）: 守備・捕球はどれも同じ。適性はそのグループの位置が伸びる。
        TrainingMenu.InfieldDefense => GroupDefense(DefenseGroup.Infield),
        TrainingMenu.OutfieldDefense => GroupDefense(DefenseGroup.Outfield),
        TrainingMenu.CatcherDefense => GroupDefense(DefenseGroup.Catcher),
        // 副効果は守備と送球（送球の正確さを練習で伸ばす入口・issue #1167）。
        TrainingMenu.Throwing => new(AbilityKind.ArmStrength, new[] { AbilityKind.Fielding, AbilityKind.ThrowAccuracy }, NoPos),
        TrainingMenu.Pitching => new(AbilityKind.Control, new[] { AbilityKind.Stamina }, NoPos),
        TrainingMenu.BreakingBall => new(AbilityKind.PitchRank, None, NoPos),
        TrainingMenu.Running => new(AbilityKind.Stamina, new[] { AbilityKind.Speed }, NoPos),
        // 球速主体。副効果は球威・スタミナ・パワーを少し（sub_factor倍）。コントロールは上げない。
        // Issue #274: 球威(Stuff)を球速練習の主な副効果として追加（球速が上がれば質も伴う）。
        TrainingMenu.VelocityTraining => new(AbilityKind.Velocity, new[] { AbilityKind.Stuff, AbilityKind.Stamina, AbilityKind.Power }, NoPos),
        // バット操作技術。副効果はミートを少し。
        TrainingMenu.Bunt => new(AbilityKind.Bunt, new[] { AbilityKind.Contact }, NoPos),
        // 弾道専用メニュー（issue #1166）: 主効果は弾道（方向つき）、副効果はそれぞれ打撃系を少し。
        TrainingMenu.FlyBallHitting => new(AbilityKind.LaunchTendency, new[] { AbilityKind.Power },
            NoPos, GrowthDirection.Up),
        TrainingMenu.GroundBallHitting => new(AbilityKind.LaunchTendency, new[] { AbilityKind.Contact },
            NoPos, GrowthDirection.Down),
        // 素振り（新設・issue #2067）: 主効果は隠し能力スイングスピード（HiddenTraitCatalog.SwingSpeed の Growth）で伸びる。
        // AbilityKind の能力ではないので、この表では null。副効果のミートも少し伸びる（パワーは伸ばさない＝パワーとスイングスピードを混同させない）。
        TrainingMenu.SwingPractice => new(null, new[] { AbilityKind.Contact }, NoPos),
        // シート打撃（新設・issue #2067）: 実戦形式で伸ばす能力（緩急への強さ/変化球対応/積極性）は
        // 隠し能力（HiddenTraitCatalog の Experience）へ実戦経験として入る。主効果・副効果の能力は無い。
        TrainingMenu.ScrimmageBatting => new(null, None, NoPos),
        _ => new(null, None, NoPos), // Rest
    };
}
