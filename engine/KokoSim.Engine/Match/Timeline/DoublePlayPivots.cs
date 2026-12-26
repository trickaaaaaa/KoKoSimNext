using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 併殺・二塁封殺で二塁に入る野手（ピボット）を、実際に捕った野手から決める単一の関数（issue #2624）。
/// 判定（地肩・送球精度・握り替え・悪送球の失策の付け先）も絵（二塁カバー・送球の受け手）もここを通す
/// ＝絵に居ない野手が判定で投げたことになる、二塁手が自分へ送球する、が起きない。
/// 対応は FormationTable の全ゾーンと同じ: 三塁手・遊撃手が捕ったら二塁手、それ以外（二塁手・一塁手・投手・捕手）が捕ったら遊撃手。
/// </summary>
public static class DoublePlayPivots
{
    /// <summary>捕った野手 → 二塁に入る野手。捕った野手が不明（null）なら遊撃手。</summary>
    public static FieldPosition For(FieldPosition? fielder)
        => fielder is FieldPosition.ThirdBase or FieldPosition.Shortstop ? FieldPosition.SecondBase : FieldPosition.Shortstop;
}
