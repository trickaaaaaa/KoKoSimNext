namespace KokoSim.Engine.Match.AtBat;

/// <summary>1球の種別。中継風カウント表示・実データで共通の分類。</summary>
public enum PitchKind
{
    Ball,
    CalledStrike,
    SwingingStrike,
    Foul,
    InPlay,
    HitByPitch,
}

/// <summary>
/// <see cref="AtBatSession"/> が実際に解いた1球の記録（設計書15 §4）。
/// 解決済みの値の写しのみを持ち、新たな抽選はしない（観測データ＝試合結果に影響しない）。
/// <see cref="Trajectory"/> は観測専用（設計書15 §0.1 Q12-5）で、Phase B〜D は判定に使わない。
/// <see cref="BattedBall"/> も同様に観測専用（Issue #313）。コンタクトが実際に物理層（初速・角度・方向）を
/// 生成した球だけ非null。ファウルのうち <see cref="Batting.BattingCoefficients.FoulShare"/> の確率だけで決まる
/// 「当たったが物理を生成しない」経路（<see cref="Batting.ContactModel.Resolve"/> の <c>(Foul, null)</c>）や
/// バント/スクイズのファウルは、そもそも解決済みの値が存在しないため null のまま（観測データは
/// 「既に解決済みの値の写し」のみ＝ここで新たに生成しない）。
/// <see cref="AimX"/>/<see cref="AimY"/>（Issue #396）は <see cref="Pitching.PitchPlan.AimX"/>/
/// <see cref="Pitching.PitchPlan.AimY"/> の写し（狙い位置。捕手が投球前から知っている値）。
/// <see cref="LocationX"/>/<see cref="LocationY"/>（コントロール散布込みの実着弾位置）とは別物で、
/// 判定・帯には一切関与しない表示専用の付帯情報。
/// <see cref="Sign"/>（issue #490）はこの球に出ていた打者への1球指示（<see cref="Tactics.PitchBattingOverride"/>
/// の写し）。バント/セーフティバント/スクイズの構えを対決ビューに出すための表示専用データで、
/// 判定・帯には一切関与しない（バント/スクイズ判定自体は従来どおり <see cref="AtBatSession"/> 内で完結）。
/// <see cref="Pitchout"/> は盗塁を読んで外した球（<see cref="Kind"/> は常に <see cref="PitchKind.Ball"/>）。
/// <see cref="FoulChase"/>（issue #1074）は捕れなかったファウルフライを一番早く追える野手の写し（表示専用・観戦する
/// 試合だけ。乱数不使用）。守備ビューで「追ったが届かなかった」ファウルを見せるのに使う。
/// </summary>
public readonly record struct PitchRecord(
    PitchKind Kind,
    int BallsAfter,
    int StrikesAfter,
    Players.PitchType PitchType,
    double LocationX,
    double LocationY,
    double VelocityKmh,
    double AimX,
    double AimY,
    Pitching.PitchTrajectory? Trajectory = null,
    Batting.BattedBall? BattedBall = null,
    Tactics.PitchBattingOverride? Sign = null,
    bool Pitchout = false,
    Fielding.FoulChase? FoulChase = null)
{
    // 分析用の写し（設計書24 §9・issue #1908）。判定に使った値そのもの＝計算も抽選も増やさない。

    /// <summary>縦の変化量[m]（無回転の球との差・<see cref="Pitching.PitchTrajectoryFeatures.InducedVerticalBreakM"/>）。</summary>
    public double VerticalBreakM { get; init; }

    /// <summary>横の変化量[m]（無回転の球との差・<see cref="Pitching.PitchTrajectoryFeatures.InducedHorizontalBreakM"/>）。</summary>
    public double HorizontalBreakM { get; init; }

    /// <summary>采配（待て・待球策・1球指示）で見送らせた球か。打者判断より前に決まった球（死球・ピッチアウト・バント）は false。</summary>
    public bool ForcedTake { get; init; }

    /// <summary>采配（エンドラン・1球指示）で振らせた球か。初球から振るスキルは本人の積極性なので含まない。</summary>
    public bool ForcedSwing { get; init; }

    /// <summary>この球を投げる前のストライク数（issue #1967）。<see cref="StrikesAfter"/> は解決後の値のため、
    /// 「2ストライクで来た球」をPitchLogだけから数えるにはこの値が要る（Foulは2ストライクのまま変化しないため
    /// StrikesAfterからは2ストライク前の球か判別できない）。乱数非消費の写し。</summary>
    public int StrikesBefore { get; init; }

    /// <summary>
    /// 際どい球の判定（フレーミング・issue #2072）で使った、ストライクと判定される確率。縁から ±帯の見送りだけ値を持ち、
    /// それ以外（帯の外の見送り・振った球・死球・ピッチアウト・バントの見送り）は null。乱数非消費の写し（判定に使った値そのもの）。
    /// </summary>
    public double? EdgeStrikeProbability { get; init; }

    /// <summary>この球を受けた捕手の選手ID（分析の記録用・issue #2072）。null＝無し（相手校など）。判定には使わない。</summary>
    public int? CatcherSourceId { get; init; }
}
