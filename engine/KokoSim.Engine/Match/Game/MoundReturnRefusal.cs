namespace KokoSim.Engine.Match.Game;

/// <summary>在フィールドの選手をマウンドへ上げる交代を、同じ回の往復の規則（公認野球規則 5.10）が断る理由（issue #3010）。</summary>
public enum MoundReturnRefusal
{
    /// <summary>断らない。</summary>
    None,
    /// <summary>上げようとした選手が、この回にもうマウンドへ1度戻っている。</summary>
    IncomingAlreadyReturned,
    /// <summary>いまの投手がこの回にマウンドへ1度戻っていて、もう守備へ回れない（5.10(d) 原注・issue #3064）。</summary>
    PitcherCannotTakeField,
}
