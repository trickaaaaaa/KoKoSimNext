using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Fielding;

/// <summary>
/// エラーになった送球の宛先（issue #3568）。守備は間に合う見込みだけで送球先を選び、選んだ送球がエラーになる。
/// <see cref="FieldingPlay.ErrorThrow"/> が null なら一塁への送球。
/// </summary>
/// <param name="Base">投げた塁（2・3・4＝本塁）。</param>
/// <param name="Receiver">その塁に入って受ける野手。</param>
/// <param name="ArriveSeconds">塁へ届く（はずだった）時刻[s]（接触基準）。</param>
public readonly record struct ErrorThrowTarget(int Base, FieldPosition Receiver, double ArriveSeconds);
