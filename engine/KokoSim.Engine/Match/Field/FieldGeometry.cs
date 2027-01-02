using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Field;

/// <summary>
/// 守備位置の役割。<see cref="DesignatedHitter"/> は打撃成績の表示専用（設計書09, issue #70）で、
/// 実際の守備には就かない＝<see cref="Fielder"/> や守備配置・2D俯瞰には現れない。
/// 選手の本来の守備適性計算（<see cref="Season.DevelopingPlayer.Aptitude"/>）には使わない。
/// </summary>
public enum FieldPosition
{
    Pitcher,
    Catcher,
    FirstBase,
    SecondBase,
    ThirdBase,
    Shortstop,
    LeftField,
    CenterField,
    RightField,
    DesignatedHitter,
}

/// <summary>守備位置についての小さな規則（幾何を持たない分類）。</summary>
public static class FieldPositions
{
    /// <summary>
    /// 左投げが就かない守備位置か（issue ai-lefty-not-at-c-2b-3b-ss）。捕手・二塁・三塁・遊撃は
    /// 一塁への送球で体を回さねばならず、現実の野球ではまず存在しない配置＝見ると萎える。
    /// 左投げが就いて良いのは<b>投手・一塁・外野</b>だけ。
    ///
    /// <para>この判定はここにしか置かない。AI校の生成（<c>StrengthTeamFactory</c>）・永続ロスターの
    /// 配置（<c>AiTeamBuilder</c>）・試合中の守備固め（<c>StandardTacticsBrain</c>）の3経路が同じ規則を引く
    /// ＝どれか1つを直し忘れると「生成では出ないのに交代で出る」という形で漏れる。</para>
    ///
    /// <para>⚠ 自校（プレイヤーの部員）には適用しない。ポジションはプレイヤーが決める（issue #93）。</para>
    /// </summary>
    public static bool IsRightThrowOnly(FieldPosition pos) => pos
        is FieldPosition.Catcher or FieldPosition.SecondBase
        or FieldPosition.ThirdBase or FieldPosition.Shortstop;
}

/// <summary>1人の野手（守備位置＋能力）。</summary>
public sealed record Fielder(FieldPosition Position, Vector3D Location, FielderAttributes Attributes)
{
    /// <summary>
    /// 打った瞬間に動いている向きと速さ[m/s]（issue #3628）。走者がスタートした球で二塁カバーへ動いている二遊間だけが持つ。
    /// 0＝止まって構えている（それ以外の全員）。逆の向きのゴロへは、この勢いを止めて切り返すぶん遅れる。
    /// </summary>
    public Vector3D Drift { get; init; }
}

/// <summary>
/// 球場・守備配置の幾何（設計書13-stadiums ①物理層）。
/// 座標: 本塁を原点、+Z=センター方向、+X=一塁/右翼側、-X=三塁/左翼側、Y=高さ。
/// 方位角 φ は +Z から測り +X 方向を正（フェアは概ね ±45°）。
/// </summary>
public sealed record FieldGeometry
{
    /// <summary>中堅（センター）フェンスまでの距離 [m]。</summary>
    public double CenterFenceM { get; init; } = 118.0;

    /// <summary>左翼（三塁側=−X）ポールのフェンス距離 [m]。</summary>
    public double LeftFenceM { get; init; } = 95.0;

    /// <summary>右翼（一塁側=+X）ポールのフェンス距離 [m]。左右同値なら対称球場。</summary>
    public double RightFenceM { get; init; } = 95.0;

    /// <summary>両翼の代表値（左右平均）。旧 LineFenceM 互換の読み取り用。</summary>
    public double LineFenceM => (LeftFenceM + RightFenceM) / 2.0;

    public double FenceHeightM { get; init; } = 4.0;

    /// <summary>
    /// 屋内（ドーム）の球場か（issue #1020・<see cref="Stadium.Indoor"/> の写し）。true なら
    /// <see cref="Game.WeatherModel.ApplyForMatch"/> が天候・気温を効かせない（空気密度・投手の消耗は基準のまま、
    /// <see cref="Game.GameContext.ResolvedWeather"/> も null＝天気欄を出さない）。既定 false（屋外）。
    /// </summary>
    public bool Indoor { get; init; }

    /// <summary>
    /// その試合の風速ベクトル[m/s]（地面基準・水平のみ・issue #1614）。試合ごとに
    /// <see cref="Game.WindModel.ApplyForMatch"/> が差し替える。既定ゼロ＝無風＝従来の弾道と1ビットも変わらない。
    /// 打球の飛行（<see cref="Pitching.BallisticIntegrator.IntegrateToGround"/>）にだけ効かせる軸で、
    /// 投球（<see cref="Pitching.BallisticIntegrator.IntegrateToPlate"/>）には意図的に効かせない。
    /// <see cref="Pitching.Aerodynamics"/> には乗せない（<see cref="Pitching.TrajectoryFeatureTable"/> の
    /// キャッシュキーが<see cref="Pitching.Aerodynamics"/>自体のため、試合ごとに変わる風を乗せると投球テーブルが
    /// 毎試合作り直しになる＝性能劣化。気温のときの反省＝節点補間の教訓）。
    /// </summary>
    public Vector3D Wind { get; init; } = Vector3D.Zero;

    /// <summary>
    /// 球場固有の風の癖（issue #1614）: 風向きの平均バイアス[度]（<see cref="FenceDistance"/> と同じ方位角の規約。
    /// 0=中堅方向、+=一塁/右翼側、−=三塁/左翼側）。null＝癖なし＝<see cref="Game.WindModel"/> は向きを一様乱数で引く。
    /// 非nullの球場（例: 甲子園の浜風＝右翼から左翼へ＝-90°）は、この角度を中心に散らして引く。
    /// <see cref="Stadium.WindBearingDeg"/> の写し。
    /// </summary>
    public double? WindBiasBearingDeg { get; init; }

    /// <summary>内野/外野の境界（本塁からの距離）[m]。打球の内外野分類（ゾーン・走塁判断・キャプション）の単一ソース。
    /// 守備解決の閾値 <c>FieldingCoefficients.InfieldDepthM</c>（係数）とは意図的に分離する。</summary>
    public const double OutfieldBoundaryM = 46.0;

    /// <summary>本塁からマウンド（投手板）までの距離[m]（60フィート6インチ）。全球場共通。</summary>
    public const double MoundM = 18.44;

    /// <summary>公認野球規則の塁間[m]（90ft）。全球場共通。</summary>
    public const double StandardBaseDistanceM = 27.43;

    /// <summary>塁間27.43m（90ft）。一塁は45°右。</summary>
    public double BaseDistanceM { get; init; } = StandardBaseDistanceM;

    /// <summary>
    /// 本塁からバックネットまでの距離[m]（issue #830）。ファウルグラウンドの奥行き＝この内側に落ちる飛球は
    /// 捕手（と投手・一三塁手）が捕りにいける。公認野球規則の推奨 60ft(18.29m)。
    /// </summary>
    public double BackstopM { get; init; } = 18.3;

    /// <summary>ファウルラインからスタンド（フェンス）までの幅[m]（issue #830）。一塁・三塁側で共通。</summary>
    public double FoulSideM { get; init; } = 13.0;

    /// <summary>
    /// 地上の点がファウルグラウンド（競技場内のファウル地域＝スタンドより内側）にあるか（issue #830）。
    /// 本塁の後ろはバックネットまでの円、ライン沿いはラインからスタンドまで <see cref="FoulSideM"/> の帯
    /// （ポール＝両翼フェンスの距離まで）。フェア地域の点は false。
    /// </summary>
    public bool InFoulTerritory(Vector3D p)
    {
        var r = Math.Sqrt(p.X * p.X + p.Z * p.Z);
        if (r < 1e-6) return false;
        var bearing = Math.Atan2(p.X, p.Z);
        var abs = Math.Abs(bearing);
        if (abs <= Math.PI / 4) return false;   // フェア
        if (r <= BackstopM) return true;
        if (abs >= Math.PI / 2) return false;  // 本塁より後ろでバックネットの外
        // ライン（±45°）からの垂直距離と、ラインに沿った距離
        var off = abs - Math.PI / 4;
        var perp = r * Math.Sin(off);
        var along = r * Math.Cos(off);
        var lineFence = bearing >= 0 ? RightFenceM : LeftFenceM;
        return perp <= FoulSideM && along <= lineFence;
    }

    /// <summary>
    /// 方位角 φ [rad] のフェンスまでの距離。φ=0 で Center、φ=±45°(=±π/4) で該当ポール。
    /// φ&gt;0（+X=右翼側）は Right、φ&lt;0（−X=左翼側）は Left を用い、cos(2φ) で中堅と補間。
    /// 左右同値のとき従来式 R = Line + (Center−Line)·cos(2φ) と一致する。
    /// </summary>
    public double FenceDistance(double bearingRad)
    {
        var lineFence = bearingRad >= 0 ? RightFenceM : LeftFenceM;
        return lineFence + (CenterFenceM - lineFence) * Math.Cos(2.0 * bearingRad);
    }

    /// <summary>
    /// <see cref="FenceDistance"/> をフェア範囲（±45°＝ポール）へ丸めた版（issue #2575）。風で流れた打球が
    /// ポールの外へ出たとき、柵の式を外挿せずポールの距離で頭打ちにする。
    /// </summary>
    public double FenceDistanceClamped(double bearingRad) =>
        FenceDistance(Math.Clamp(bearingRad, -Math.PI / 4, Math.PI / 4));

    /// <summary>
    /// 方位角 φ [rad] の方向にある、競技場を囲む壁までの距離 [m]。フェア側（|φ|≤45°）は <see cref="FenceDistance"/>、
    /// ファウル側（|φ|&gt;45°）は <see cref="InFoulTerritory"/> と同じ形＝ラインから垂直に <see cref="FoulSideM"/> の壁
    /// （ライン沿いは両翼フェンスの距離で頭打ち）。<see cref="FenceDistance"/> は cos(2φ) の補間なのでフェアの外へ
    /// 延長するとファウル側の壁と無関係な値になる（ライン沿い60m・壁際で判定を引かない等）。
    /// </summary>
    public double WallDistance(double bearingRad)
    {
        var abs = Math.Abs(bearingRad);
        if (abs <= Math.PI / 4) return FenceDistance(bearingRad);
        var off = Math.Min(abs, Math.PI / 2) - Math.PI / 4;
        var lineFence = bearingRad >= 0 ? RightFenceM : LeftFenceM;
        var toSideWall = FoulSideM / Math.Sin(off);
        var toPole = lineFence / Math.Cos(off);
        return Math.Min(toSideWall, toPole);
    }

    public Vector3D FirstBase => new(BaseDistanceM * Math.Sin(Math.PI / 4), 0, BaseDistanceM * Math.Cos(Math.PI / 4));
    public Vector3D SecondBase => new(0, 0, BaseDistanceM * Math.Sqrt(2));
    public Vector3D ThirdBase => new(-BaseDistanceM * Math.Sin(Math.PI / 4), 0, BaseDistanceM * Math.Cos(Math.PI / 4));

    private static readonly (FieldPosition Pos, Vector3D Loc)[] Positions =
    {
        (FieldPosition.Pitcher, new Vector3D(0, 0, MoundM)),
        (FieldPosition.Catcher, new Vector3D(0, 0, -1.0)),
        // 一塁手・三塁手はファウルラインから垂直に 3.95m（約13ft）・線沿いに本塁から 31.0m（ベースの 3.6m 後ろ）
        // ＝線から 7.3°・本塁から 31.2m（issue #1640）。旧値 (±17.0, 24.0) は線から 4.95m・線沿い 29.0m（9.7°・29.4m）で、
        // 線際 0〜5° のゴロが 7% 抜けていた。線へ 1m・深く 2m 寄せると線際の抜けが約3割に減り、深さで横の届く角度が
        // 広がるので三遊間・一二塁間の空きは小さく済む（Balance CLI corner-line-games 12000試合の実測）。
        // この直しで線際が抜けなさすぎた（約19試合に1本）ので、位置はそのままに線の側の守備範囲だけを縮めた（issue #3665）。
        // MLB Statcast の標準守備位置の範囲（三塁手は右打者に線から 3〜15°・本塁から 80〜130ft）に入る。
        (FieldPosition.FirstBase, new Vector3D(19.12, 0, 24.71)),
        // 二塁手・遊撃手は**右打者・走者なし**の位置（2026-12-29 オーナーが図の上で決めた高校野球の位置）。左打者・走者一塁では
        // <see cref="Tactics.BatterSideAlignment"/>・<see cref="Tactics.RunnerAlignment"/> がここから動かす。
        // 旧値は打者の左右によらず (±9.0, 40.0)＝ベースに寄りすぎて、三遊間・一二塁間が広く、二遊間のゴロがほとんど抜けなかった。
        (FieldPosition.SecondBase, new Vector3D(11.6, 0, 39.2)),
        (FieldPosition.Shortstop, new Vector3D(-11.7, 0, 38.7)),
        (FieldPosition.ThirdBase, new Vector3D(-19.12, 0, 24.71)),
        (FieldPosition.LeftField, new Vector3D(-37.6, 0, 70.6)),
        (FieldPosition.CenterField, new Vector3D(0, 0, 82.0)),
        (FieldPosition.RightField, new Vector3D(37.6, 0, 70.6)),
    };

    /// <summary>
    /// 標準守備位置の座標（能力に依らない静的な地理）。**守備解決が距離と時間を出しているのはこの表**なので、
    /// 再生（絵）の出発点もここへ揃える（<see cref="Timeline.PlayTimeline.FielderStarts"/>）。
    /// 表示用の <see cref="FieldDiagramGeometry.MatchFielderPosition"/> はHTMLモックの DEF 配列の写経で、
    /// この表とは最大10m（中堅）ずれている＝混ぜて使わない。
    /// </summary>
    public static (double X, double Z) StandardPosition(FieldPosition p)
    {
        foreach (var (pos, loc) in Positions)
        {
            if (pos == p) return (loc.X, loc.Z);
        }
        return (0.0, 0.0);
    }

    /// <summary>標準守備配置（全員 league-average, もしくは指定能力）。</summary>
    public IReadOnlyList<Fielder> StandardAlignment(FielderAttributes? attributes = null)
    {
        var a = attributes ?? FielderAttributes.LeagueAverage;
        var list = new List<Fielder>(Positions.Length);
        foreach (var (pos, loc) in Positions)
        {
            list.Add(new Fielder(pos, loc, a));
        }
        return list;
    }

    /// <summary>守備位置ごとの能力を指定して配置を作る（各チームの守備陣を反映）。</summary>
    public IReadOnlyList<Fielder> AlignmentFrom(IReadOnlyDictionary<FieldPosition, FielderAttributes> byPosition)
    {
        var list = new List<Fielder>(Positions.Length);
        foreach (var (pos, loc) in Positions)
        {
            var a = byPosition.TryGetValue(pos, out var attr) ? attr : FielderAttributes.LeagueAverage;
            list.Add(new Fielder(pos, loc, a));
        }
        return list;
    }
}
