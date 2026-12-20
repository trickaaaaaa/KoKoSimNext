using System.Collections.Generic;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 打席の途中で投手か打者が替わったこと（設計書24 §9・issue #1908）。<see cref="PitchNumber"/> は替わった選手の
/// 最初の球（この打席の何球目か・1始まり）。それより前の球は <see cref="Out"/> が投げた／打った。
/// <see cref="OutHand"/> は退いた選手の投げ手（投手）／打席（打者・両打ちは Switch のまま）。観測専用。
/// </summary>
public sealed record MidPlateAppearanceChange(
    int PitchNumber, bool IsPitcher, SubstitutionPlayer Out, SubstitutionPlayer In, Handedness OutHand);

/// <summary>
/// 未決着で終わった打席（3アウト目の盗塁死・スクイズの挟殺・打席途中のサヨナラ）で投げた球（設計書24 §9・issue #1908）。
/// 打席ログ（<see cref="GameResult.Log"/>）には載らない球＝両方を足すと投手の球数になる。1球も投げていなければ作らない。
/// 塁・アウト・得点は最後に投げた球の直前の値。<see cref="LogIndex"/> はこの後に決着する打席の Log 上の添字。観測専用。
/// </summary>
public sealed record UnresolvedPlateAppearance(
    int Inning, bool IsTop, int LogIndex,
    string BatterName, int? BatterSourceId, Handedness BatterBats, int BatterOrder, int BatterNumber,
    string PitcherName, int? PitcherSourceId, Handedness PitcherThrows, int PitcherNumber,
    int OutsBefore, bool BaseFirstBefore, bool BaseSecondBefore, bool BaseThirdBefore,
    int OffenseRunsBefore, int DefenseRunsBefore,
    IReadOnlyList<PitchRecord> PitchLog, IReadOnlyList<MidPlateAppearanceChange> Changes);

/// <summary>
/// 盗塁の企図1回（設計書24 §9・issue #1908）。個人成績の盗塁・盗塁死と1対1（ファウル・打球などで取り消された企図と、
/// 盗塁に数えない走者＝エンドランの憤死・重盗で本塁へ走った三塁走者・先頭の走者が刺された重盗の後ろの走者は載らない）。
/// 一・二塁の重盗が成功した球は2件（先頭の走者・後ろの走者の順。issue #2429）。
/// <see cref="LogIndex"/>／<see cref="PitchNumber"/> は、その球の打席の Log 上の添字と何球目か（1始まり）。観測専用。
/// </summary>
public sealed record StealAttemptEvent(
    int Inning, bool IsTop, int LogIndex, int PitchNumber, StealTarget Target, bool Success, bool Pitchout,
    SubstitutionPlayer Runner, SubstitutionPlayer Pitcher, SubstitutionPlayer Catcher);

/// <summary>打席の外の走塁アウトの種類（盗塁死は <see cref="StealAttemptEvent"/> に載る）。</summary>
public enum RunnerOutKind
{
    /// <summary>エンドランの空振りで刺された。</summary>
    HitAndRun,
    /// <summary>スクイズを外されて挟殺された。</summary>
    SqueezeRundown,
}

/// <summary>
/// 盗塁死を除く、打席の外の走塁アウト1つ（設計書24 §9・issue #1909）。打席ログのアウト＋盗塁死＋これで投手のアウト数になる。
/// <see cref="PitchNumber"/> はその打席の何球目か。観測専用。
/// </summary>
public sealed record RunnerOutEvent(
    int Inning, bool IsTop, int LogIndex, int PitchNumber, RunnerOutKind Kind,
    SubstitutionPlayer Runner, SubstitutionPlayer Pitcher);
