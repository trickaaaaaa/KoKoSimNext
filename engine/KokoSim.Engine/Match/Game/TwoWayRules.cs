namespace KokoSim.Engine.Match.Game;

/// <summary>大谷ルール（投手兼DH・公認野球規則5.11(b)）の試合で、制限が掛かりうる交代（設計書09 §6.2b・issue #2361）。</summary>
public enum TwoWayOp
{
    /// <summary>現投手を守備へ回して控え投手を登板させる（<see cref="TeamState.ConvertPitcherAndRelieve"/>）。</summary>
    ConvertPitcher,
    /// <summary>DH を守備位置に就かせる DH 解除（<see cref="TeamState.ReleaseDh"/> に位置あり）。</summary>
    DhToField,
    /// <summary>DH をそのまま退かせる DH 解除（<see cref="TeamState.ReleaseDh"/> に null）。</summary>
    DhWithdraw,
    /// <summary>DH の登板で今の投手は退場（<see cref="TeamState.PromoteDhToMound"/> に位置なし）。</summary>
    DhToMound,
    /// <summary>DH の登板で今の投手を守備に残す（<see cref="TeamState.PromoteDhToMound"/> に位置あり）。</summary>
    DhToMoundPitcherStays,
    /// <summary>野手の登板（<see cref="TeamState.RelieveWith"/>・投野交代）。</summary>
    PromoteFielder,
    /// <summary>野手の登板で今の投手を空いた守備へ残す（<see cref="TeamState.RelieveWith"/> の starterToField）。</summary>
    PromoteFielderPitcherStays,
}

/// <summary>大谷ルールの試合で交代を受け付けない理由（<see cref="TeamState.TwoWayRefusalFor"/>）。</summary>
public enum TwoWayRefusal
{
    /// <summary>受け付ける。</summary>
    None,
    /// <summary>投手兼DHの投手は守備に回れない。</summary>
    PitcherCannotField,
    /// <summary>投手兼DHが投げている間は DH を解除できない（降りた投手が打順へ戻る）。</summary>
    DhFixedWhilePitching,
    /// <summary>投手兼DHは降板したら再登板できない。</summary>
    CannotPitchAgain,
    /// <summary>DH を退いた投手は、投げている間は打順に戻れない。</summary>
    PitcherCannotBat,
    /// <summary>投手兼DHが投げている間・DH の打順にいる間は、野手を登板させられない。</summary>
    FielderCannotPitch,
}
