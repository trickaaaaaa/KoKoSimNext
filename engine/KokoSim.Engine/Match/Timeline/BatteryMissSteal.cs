using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 暴投・捕逸と重なった盗塁（issue #2421）。<see cref="TimelineBuilder.BuildBatteryMiss"/> が、盗塁と後逸を
/// 時間の戻らない1本の再生に組むための入力。秒は投球の始動が 0。
/// </summary>
/// <param name="Target">盗塁で狙った塁。</param>
/// <param name="RunnerSeconds">走者がその塁に着く秒（盗塁の判定が使った値）。</param>
/// <param name="PitchArriveSeconds">球が捕手に届く秒＝後逸が始まる時刻。</param>
/// <param name="ThirdRunnerBroke">重盗で三塁走者も同時に走っていたか。</param>
/// <param name="TrailingRunnerSeconds">一・二塁の重盗で、後ろの走者（一塁走者）が二塁に着く秒（issue #2429。いなければ null）。</param>
public readonly record struct BatteryMissSteal(
    StealTarget Target, double RunnerSeconds, double PitchArriveSeconds, bool ThirdRunnerBroke,
    double? TrailingRunnerSeconds = null);
