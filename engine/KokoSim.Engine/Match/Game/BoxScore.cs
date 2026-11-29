using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>ボックススコア上の出場の仕方（表示専用）。</summary>
public enum BoxEntry { Starter, PinchHit, PinchRun, DefensiveSub }

/// <summary>
/// 個人打撃成績（1試合）。プレー記録から集計。HitByPitches/StolenBases/CaughtStealing/SacrificeHits は
/// SourceId より後（互換のため末尾追加）。Position は表示専用＝DHスロットは <see cref="FieldPosition.DesignatedHitter"/>（issue #70）。
/// SacrificeHits＝犠打（issue sacrifice-bunt-counted-as-at-bat）。犠飛と違い出塁率の分母にも入らない。
/// </summary>
public sealed record BattingLine(
    int Order, FieldPosition Position, string Name,
    int PlateAppearances, int AtBats, int Hits, int Doubles, int Triples, int HomeRuns,
    int Rbi, int Walks, int StrikeOuts, int? SourceId = null, int HitByPitches = 0,
    int StolenBases = 0, int CaughtStealing = 0, int Runs = 0, int SacrificeFlies = 0,
    int SacrificeHits = 0)
{
    /// <summary>出場の仕方（スタメン／代打／代走／守備交代）。表示専用。</summary>
    public BoxEntry Entry { get; init; } = BoxEntry.Starter;
    /// <summary>途中出場のとき、代わって退いた選手名（スタメンは null）。</summary>
    public string? EnteredFor { get; init; }
    /// <summary>
    /// 試合で実際に就いた守備位置の並び（順番どおり・直前と同じ位置は足さない）。選手本来の適性ではない。
    /// スタメンは開始時の位置から始まる（DHは <see cref="FieldPosition.DesignatedHitter"/>。DH解除で守備に就けば位置が続く）。
    /// 代打・代走は空から始まり、守備に就いた位置が続く（「打」「走」は <see cref="Entry"/> が表す）。
    /// 守備交代で入った選手は就いた位置から始まる。空＝守備に就かなかった。観測専用。
    /// </summary>
    public IReadOnlyList<FieldPosition> Positions { get; init; } = System.Array.Empty<FieldPosition>();

    /// <summary>
    /// このうち対左投手の打席数（設計書02 §2.3「左のプレミア」・issue #1072）。試合後、自校の部員の
    /// <see cref="KokoSim.Engine.Season.DevelopingPlayer.LeftExperiencePa"/> を重み付きで伸ばす材料になる
    /// （<see cref="KokoSim.Engine.Season.LeftExperienceGrowthModel"/>）。既定0（旧セーブ相当・互換のため末尾追加）。
    /// </summary>
    public int PlateAppearancesVsLeft { get; init; }

    /// <summary>打球データ（設計書06 §3.2b）: 物理を生んだインプレー打球の数。初速・角度の平均の分母。観測専用。</summary>
    public int BattedBalls { get; init; }
    /// <summary>インプレー打球の初速の合計[km/h]（平均＝合計÷<see cref="BattedBalls"/>）。</summary>
    public double ExitVelocitySumKmh { get; init; }
    /// <summary>インプレー打球の打球角度の合計[°]。</summary>
    public double LaunchAngleSumDeg { get; init; }
    /// <summary>この試合の最高初速[km/h]（打球が無ければ0）。</summary>
    public double MaxExitVelocityKmh { get; init; }
    /// <summary>この試合で打った本塁打の最長飛距離[m]（本塁打が無ければ0）。</summary>
    public double LongestHomeRunM { get; init; }

    /// <summary>打率（打数0なら0）。</summary>
    public double Average => AtBats > 0 ? (double)Hits / AtBats : 0.0;
}

/// <summary>
/// 個人投手成績（1試合）。SourceId＝育成選手ID（相手校の生成投手は null）。HitBatters＝与死球。
/// UniformNumber は SourceId/HitBatters より後（互換のため末尾追加）。相手校投手は SourceId が
/// 常に null のため、大会を跨いだ同一投手の同定（#41 TournamentPitchLedger）に背番号を使う。
/// EarnedRuns＝自責点（issue #69。簡易規則、詳細は PitchingStatLine 参照）。互換のため末尾追加。
/// </summary>
public sealed record PitchingLine(
    string Name, int Outs, int BattersFaced, int Hits, int Runs, int StrikeOuts, int Walks, int Pitches,
    int? SourceId = null, int HitBatters = 0, int UniformNumber = 0, int HomeRunsAllowed = 0,
    IReadOnlyDictionary<PitchType, PitchTypeBattingLine>? BattingAgainstByPitch = null, int EarnedRuns = 0)
{
    /// <summary>投球回（アウト数/3）。例: 7回1/3 → "7 1/3"。</summary>
    public string InningsText => global::KokoSim.Engine.Stats.InningsFormat.Text(Outs);

    /// <summary>球速の記録（設計書06 §3.2b）: 投げた球のうち球速を測れた数。平均球速の分母。観測専用。</summary>
    public int VelocitySamples { get; init; }
    /// <summary>投げた球の球速の合計[km/h]（平均＝合計÷<see cref="VelocitySamples"/>）。</summary>
    public double VelocitySumKmh { get; init; }
    /// <summary>この試合の最速[km/h]（球が無ければ0）。</summary>
    public double MaxVelocityKmh { get; init; }
}

/// <summary>個人守備成績（1試合）。現状は失策数のみ（issue #91）。SourceId＝育成選手ID（相手校の生成選手は null）。</summary>
public sealed record FieldingLine(int? SourceId, FieldPosition Position, string Name, int Errors);

/// <summary>
/// 球種ごとの被打成績（issue #180）。打席確定球（インプレー/被安打を生んだ球）の球種で集計する
/// ＝三振・四球・死球は対象外（被打数は「対戦打数相当」であり公式打数とは一致しない）。
/// </summary>
public sealed record PitchTypeBattingLine(int AtBats, int Hits, int HomeRuns)
{
    /// <summary>被打率（対象打数0なら0）。</summary>
    public double Average => AtBats > 0 ? (double)Hits / AtBats : 0.0;
}

/// <summary>バッテリー（投手ID×捕手ID）が一緒に取った守備アウト数（設計書23 §2.3・issue #933）。</summary>
public sealed record BatteryOutsLine(int PitcherId, int CatcherId, int Outs);

/// <summary>
/// 選手（ID）がその守備位置に就いている間に取った守備アウト数（issue #1636）。自校の「試合で守った位置の適性が育つ」
/// （<see cref="Season.MatchGrowthModel.ApplyFieldingAptitude"/>）の材料。観測データ＝決定論digestには含めない。
/// </summary>
public sealed record FieldingOutsLine(int PlayerId, FieldPosition Position, int Outs);
