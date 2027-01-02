namespace KokoSim.Engine.Match.Fielding;

/// <summary>内野手が横っ飛び（グラブの側）で捕ったか、捕った後どう投げるか（2027-01-02 オーナー決定）。</summary>
public enum InfieldDive
{
    /// <summary>横っ飛びではない。</summary>
    None,
    /// <summary>ひざ立ちのまま投げる: 一塁が近い（二塁手）か、肩がまれに強い選手。起き上がる時間は掛からない。</summary>
    Kneel,
    /// <summary>起き上がってから投げる: 遠い一塁へは、ひざ立ちではノーバウンドで届かない。起き上がる時間が掛かる。</summary>
    GetUp,
}
