using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Analytics.Events;

/// <summary>
/// 分析での選手のキー。選手IDは校の中でしか一意でない（<see cref="StatBook"/>）ので、必ず校IDと組で引く。
/// いま率いている学校は <see cref="MatchRecordBook.ManagerKey"/>。
/// </summary>
public readonly record struct PlayerKey(int SchoolId, int PlayerId);

/// <summary>投手×球種の回転数の1行（記録に残し、選手分析の［投球］で読ませる＝設計書24 判断14・issue #1976）。</summary>
public readonly record struct PitchSpinLine(bool IsAway, int PlayerId, PitchType Type, double Rpm);

/// <summary>
/// 投手1人の投げ方の1行（E3・E6〜E8 の元データ。<see cref="PitcherReleaseLines"/> で作る・issue #1975）。投手ごとの定数で、1球ごとには揺らがない。
/// <see cref="FastballClockDeg"/> はストレートの回転の向き（<see cref="Metrics.SpinClock"/> の角度＝投手の後ろから見て 12:00 から時計回り[deg]・
/// −180〜180）、<see cref="ExtensionM"/> は投球板からリリースまで[m]、<see cref="HeightM"/> はリリースの高さ[m]、
/// <see cref="SideM"/> はリリースの横位置[m]（＋＝投げ腕の側・<see cref="Metrics.MetricInputs.ArmSideBreakM"/> と同じ向き）。
/// </summary>
public readonly record struct PitcherReleaseLine(
    bool IsAway, int PlayerId, double FastballClockDeg, double ExtensionM, double HeightM, double SideM);

/// <summary>
/// 試合の見出し（設計書24 §9）。試合の外から焼く値だけを持つ。選手は記録の側に「先攻か＋選手ID」で持ち、
/// 校IDはここから引く＝学校のキーの付け替えは見出しだけで済む。
/// </summary>
public sealed record GameEventHeader
{
    /// <summary>相手校のIDが分からない（<see cref="MatchRecordBook.ManagerKey"/> の −1 と混ざらない値）。</summary>
    public const int UnknownOpponent = int.MinValue;

    /// <summary>この試合を戦った自校のキー（<see cref="MatchRecord.SchoolId"/> と同じ）。</summary>
    public int SchoolId { get; init; } = MatchRecordBook.ManagerKey;
    /// <summary>年度（YearIndex・1始まり）。</summary>
    public int Year { get; init; }
    /// <summary>年内の週（0〜49）。通算の週ではない（練習試合も同じ。G12 の期の振り分けが引く）。</summary>
    public int Week { get; init; }
    /// <summary>試合日の月日。0＝無し（練習試合）。</summary>
    public int Month { get; init; }
    public int Day { get; init; }
    /// <summary>通し番号（試合の順序）。</summary>
    public int Sequence { get; init; }
    /// <summary>大会種別（練習試合は null）。</summary>
    public TournamentKind? Kind { get; init; }
    public string RoundName { get; init; } = "";
    public bool IsOfficial { get; init; }
    public int OpponentId { get; init; } = UnknownOpponent;
    public string OpponentName { get; init; } = "";
    /// <summary>
    /// 相手校の選手IDがいまも相手校の帳簿とつながるか。監督がその学校へ転任すると部員のIDが振り直されるので、
    /// それ以前の対戦の相手側は切る（別人と同じキーになるのを防ぐ・issue #1912）。
    /// </summary>
    public bool OpponentLinked { get; init; } = true;
    /// <summary>相手校のその試合当時のティア。</summary>
    public Tier OpponentTier { get; init; }
    public string? StadiumId { get; init; }
    /// <summary>自校が先攻か。</summary>
    public bool ManagerIsAway { get; init; }
    /// <summary>自校の選手のその試合当時の学年（選手ID→学年）。</summary>
    public IReadOnlyDictionary<int, int> OwnGrades { get; init; } = new Dictionary<int, int>();
    /// <summary>投手×球種の回転数（<see cref="PitchSpinLines"/> で作る）。変換のとき、投げた選手・球種の行だけに絞る。</summary>
    public IReadOnlyList<PitchSpinLine> Spins { get; init; } = Array.Empty<PitchSpinLine>();
    /// <summary>投手ごとの投げ方（<see cref="PitcherReleaseLines"/> で作る）。変換のとき、投げた投手の行だけに絞る。</summary>
    public IReadOnlyList<PitcherReleaseLine> Releases { get; init; } = Array.Empty<PitcherReleaseLine>();

    /// <summary>
    /// この学校の選手として数える試合か。自校側はそのまま、相手側は <see cref="OpponentLinked"/> のときだけ真
    /// （転任で切った試合の相手側を別人の成績に混ぜない・設計書24 §10.3）。
    /// </summary>
    public bool CountsFor(int schoolId) => SchoolId == schoolId || (OpponentId == schoolId && OpponentLinked);

    /// <summary>先攻／後攻と選手IDから選手のキーを作る。IDの無い選手・相手校が分からない試合の相手は null。</summary>
    public PlayerKey? KeyOf(bool isAway, int? playerId)
    {
        if (playerId is not { } id) return null;
        if (isAway == ManagerIsAway) return new PlayerKey(SchoolId, id);
        return OpponentId == UnknownOpponent || !OpponentLinked ? null : new PlayerKey(OpponentId, id);
    }
}

/// <summary>
/// 1球。<see cref="BatterId"/>／<see cref="PitcherId"/> は<b>この球を打った／投げた</b>選手
/// （打席途中の交代より前の球は、替わる前の選手）。<see cref="BatterSide"/> は実際に立った側（Right／Left）。
/// <see cref="CatcherId"/> はこの球を受けた捕手、<see cref="EdgeStrikeProbability"/> は際どい球の判定（縁から ±帯の見送り）で
/// 使ったストライクの確率（それ以外の球は null・H8 の分母の印・issue #2072・セーブ v64。旧セーブの試合は両方 null）。
/// </summary>
public sealed record PitchEvent(
    int? BatterId, int? PitcherId, Handedness BatterSide, Handedness PitcherThrows,
    PitchKind Kind, int BallsAfter, int StrikesAfter, PitchType Type,
    double LocationX, double LocationY, double AimX, double AimY, double VelocityKmh,
    double VerticalBreakM, double HorizontalBreakM,
    PitchBattingOverride? Sign, bool Pitchout, bool ForcedTake, bool ForcedSwing,
    int? CatcherId = null, double? EdgeStrikeProbability = null);

/// <summary>
/// 打席を終わらせた打球（物理層が作ったもの。バント・スクイズと、打席を終わらせないファウルには無い）。
/// Barrel・Hard などの判定は持たない（表示のたびに閾値から出す＝設計書24 §9）。
/// <see cref="AverageMarginSeconds"/>・<see cref="ResponsibleBy"/>・<see cref="ResponsibleId"/> は平均的な野手（守備位置はそのまま・
/// 能力は全部50）で解き直したときの余裕[s]と担当（守備の指標 H1〜H4・設計書24 §3.3・issue #2071。セーブ v62 より前の試合は null）。
/// </summary>
public sealed record BattedBallEvent(
    double ExitVelocityKmh, double LaunchAngleDeg, double BearingDeg, BattedBallClass? Class,
    double? MaxExitVelocityKmh, double? ContactQuality, double PitchX, double PitchY,
    FieldPosition? FieldedBy, int? FielderId,
    double? LandingX, double? LandingZ, double? RangeM, double? HangTimeSeconds, bool FoulFly,
    PlateAppearanceResult Result,
    double? AverageMarginSeconds = null, FieldPosition? ResponsibleBy = null, int? ResponsibleId = null);

/// <summary>打席途中の交代。<see cref="PitchNumber"/> は替わった選手の最初の球（1始まり）。</summary>
public sealed record AtBatChangeEvent(int PitchNumber, bool IsPitcher, int? OutId, int? InId);

/// <summary>
/// 1打席。<see cref="Result"/> が null のものは未決着（3アウト目の走塁死・打席途中のサヨナラ）＝球だけを数え、
/// 打席・対戦打者には数えない。塁・アウト・得点の Before は決着した球（未決着なら最後の球）の直前。
/// 打者・投手・左右は打席を終えた選手のもの（ボックススコアの付き方と同じ）。
/// </summary>
public sealed record PlateAppearanceEvent
{
    public int Inning { get; init; }
    /// <summary>表（先攻の攻撃）か。打者は先攻＝IsTop、投手は先攻＝!IsTop。</summary>
    public bool IsTop { get; init; }
    public int BatterOrder { get; init; }
    public int? BatterId { get; init; }
    public int? PitcherId { get; init; }
    /// <summary>実際に立った打席側（Right／Left）。</summary>
    public Handedness BatterSide { get; init; }
    public Handedness PitcherThrows { get; init; }
    public int OutsBefore { get; init; }
    public bool BaseFirstBefore { get; init; }
    public bool BaseSecondBefore { get; init; }
    public bool BaseThirdBefore { get; init; }
    public bool BaseFirstAfter { get; init; }
    public bool BaseSecondAfter { get; init; }
    public bool BaseThirdAfter { get; init; }
    public int OffenseRunsBefore { get; init; }
    public int DefenseRunsBefore { get; init; }
    public PlateAppearanceResult? Result { get; init; }
    public int RunsScored { get; init; }
    public int Rbi { get; init; }
    /// <summary>この打席で増えたアウト。</summary>
    public int Outs { get; init; }
    public bool SacBunt { get; init; }
    public bool SacFly { get; init; }
    public bool IntentionalWalk { get; init; }
    public IReadOnlyList<AtBatChangeEvent> Changes { get; init; } = Array.Empty<AtBatChangeEvent>();
    public IReadOnlyList<PitchEvent> Pitches { get; init; } = Array.Empty<PitchEvent>();
    public BattedBallEvent? BattedBall { get; init; }

    public bool IsResolved => Result is not null;
    /// <summary>併殺（戦績台帳の <see cref="MatchRecordPa.DoublePlay"/> と同じ数え方）。</summary>
    public bool DoublePlay => Outs >= 2;
    public bool IsAtBat => Result is { } r && r.IsAtBat() && !SacFly && !SacBunt;
}

/// <summary>盗塁の企図。<see cref="PaIndex"/> はその球の打席（<see cref="GameEventLog.PlateAppearances"/> の添字）。</summary>
public sealed record BaseRunningEvent(
    int PaIndex, int PitchNumber, bool IsTop, int? RunnerId, int? PitcherId, int? CatcherId,
    StealTarget Target, bool Success, bool Pitchout);

/// <summary>盗塁死を除く、打席の外の走塁アウト（投手のアウトに数える）。<see cref="PaIndex"/> は1球も投げていなければ −1。</summary>
public sealed record RunnerOutRecord(
    int PaIndex, int PitchNumber, bool IsTop, int? RunnerId, int? PitcherId, RunnerOutKind Kind);

/// <summary>失策1つ。<see cref="Kind"/> が null のものはフライの落球。守ったのは IsTop なら後攻。</summary>
public sealed record FieldingEvent(
    int PaIndex, bool IsTop, int? FielderId, FieldPosition? Position, FieldingErrorKind? Kind);

/// <summary>
/// 1試合の本人の得点・失点・自責点（ボックススコアの写し）。残した走者が還れば前の投手につくなど、打席の得点からは割り振れない。
/// 1つも無い選手の行は持たない。
/// </summary>
public readonly record struct RunsLine(bool IsAway, int PlayerId, int Scored, int Allowed, int EarnedAllowed);

/// <summary>1試合ぶんの記録。打席は起きた順（未決着の打席も間に入る）。</summary>
public sealed record GameEventLog(GameEventHeader Header)
{
    public IReadOnlyList<PlateAppearanceEvent> PlateAppearances { get; init; } = Array.Empty<PlateAppearanceEvent>();
    public IReadOnlyList<BaseRunningEvent> BaseRunning { get; init; } = Array.Empty<BaseRunningEvent>();
    public IReadOnlyList<RunnerOutRecord> RunnerOuts { get; init; } = Array.Empty<RunnerOutRecord>();
    public IReadOnlyList<FieldingEvent> Fielding { get; init; } = Array.Empty<FieldingEvent>();
    public IReadOnlyList<RunsLine> Runs { get; init; } = Array.Empty<RunsLine>();

    /// <summary>記録が無い（デバッグの試合・1球の記録を持たない試合）。</summary>
    public bool IsEmpty => PlateAppearances.Count == 0;

    public PlayerKey? BatterKey(PlateAppearanceEvent pa) => Header.KeyOf(pa.IsTop, pa.BatterId);
    public PlayerKey? PitcherKey(PlateAppearanceEvent pa) => Header.KeyOf(!pa.IsTop, pa.PitcherId);
    public PlayerKey? BatterKey(PlateAppearanceEvent pa, PitchEvent pitch) => Header.KeyOf(pa.IsTop, pitch.BatterId);
    public PlayerKey? PitcherKey(PlateAppearanceEvent pa, PitchEvent pitch) => Header.KeyOf(!pa.IsTop, pitch.PitcherId);
}
