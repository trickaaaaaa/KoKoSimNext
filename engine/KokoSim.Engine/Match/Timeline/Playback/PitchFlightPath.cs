using KokoSim.Engine.Core;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// 表示用の投球飛翔パス（Issue #332・design-18 §4.5-③）。リリース点から本塁面の実コースへ、
/// 観測データ（飛翔時間・誘発変化量）どおりの曲がりで球を運ぶ純関数。
///
/// なぜ「弦＋逸れ」で組むか（弾道を再積分しないか）:
///  - 端点が**実データで決まっている**。着弾点は判定に使われた実着弾位置（<see cref="AtBat.PitchRecord.LocationX"/>）で、
///    観測用フル弾道（<see cref="Pitching.PitchTrajectory"/>）はコース（AimX/AimY）を入力に取らない
///    ＝まっすぐ投げた球の落ち方しか持たない。よって弾道の位置列をそのまま使うと着弾点が判定と食い違う
///  - 表示側（Unity）で積分をやり直すと物理が二箇所になる（不変条件#1「変換式は一箇所」）。
///    ここは engine 側の純関数1つに閉じ、Unity は毎フレーム呼ぶだけにする
///
/// 逸れの式（符号に注意。2026-07-30 に反転修正）: 上向き正の一定加速度 a のもとで始点・終点を固定すると、
/// 弦からの逸れは <c>−(a/2)·t·(T−t)</c>。**加速度と逆向きに膨らむ**のが要点で、直感に反するが
/// 端点を固定しているためこうなる（上向きの力が強いほど、同じ到達点を通るには初速の上向き成分が
/// 小さくて済む＝軌道は弦に寄る）。
///
/// これを重力（a=−g）とマグヌス（a=+2·IVB/T²。誘発変化量 IVB は終点自由での変位なので
/// <c>(a/2)·T² = IVB</c> から読み替える）に当てると
/// <c>dy(t) = (g/2 − IVB/T²)·t·(T−t)</c>。
///
/// つまり球は**弦より上**を通る（重力で落ちる球は初速を上向きに打ち出すので上に凸）。
/// T=0.45s・IVB=0 で中点は弦より約25cm上、ホップがあるぶん弦に寄って平坦になる＝
/// 「ホップするストレートは落ちない」の正しい表現。
///
/// ⚠ 符号を逆にすると（弦より下へ膨らませると）**あらゆる球が前半で急降下し後半で水平〜上昇する**＝
/// 全球がホップして見える（2026-07-30 実害・監督指摘）。落差の推移で切り分ける:
/// 正しい式は落差が広がっていき（重力で加速）、逆符号だと落差が縮んでいく。
/// </summary>
public static class PitchFlightPath
{
    /// <summary>重力加速度[m/s²]。表示用のため <see cref="Pitching.Aerodynamics"/> の抗力までは追わない。</summary>
    public const double GravityMps2 = 9.8;

    /// <summary>
    /// 飛翔中の球の位置。座標は engine の場と同じ規約＝X=左右（+が一塁側）・Y=高さ・Z=本塁からの距離[m]。
    /// </summary>
    /// <param name="release">リリース点（X=左右, Y=高さ, Z=本塁からの距離）[m]。</param>
    /// <param name="plateX">本塁面での実着弾位置の左右[m]。</param>
    /// <param name="plateY">本塁面での実着弾位置の高さ[m]。</param>
    /// <param name="flightSeconds">飛翔時間[s]（観測弾道の実測値。無い球は呼び元が既定値を渡す）。</param>
    /// <param name="inducedVerticalBreakM">誘発縦変化（ホップ量）[m]。正で落ちにくい。無い球は0。</param>
    /// <param name="inducedHorizontalBreakM">誘発横変化[m]。現モデルは全球種バックスピン固定でほぼ0。</param>
    /// <param name="t">リリースからの経過時間[s]。[0, flightSeconds] を外れた値はクランプする。</param>
    public static Vector3D At(
        Vector3D release,
        double plateX,
        double plateY,
        double flightSeconds,
        double inducedVerticalBreakM,
        double inducedHorizontalBreakM,
        double t)
    {
        if (flightSeconds <= 0) return new Vector3D(plateX, plateY, 0);
        var clamped = t < 0 ? 0 : (t > flightSeconds ? flightSeconds : t);
        var u = clamped / flightSeconds;

        // 弦（リリース点→実着弾点の直線）。端点は常に実データどおりに通る
        var x = release.X + (plateX - release.X) * u;
        var y = release.Y + (plateY - release.Y) * u;
        var z = release.Z * (1.0 - u);

        // 弦からの逸れ。中間だけを膨らませるので端点は動かない。
        // 符号は「加速度と逆向きに膨らむ」＝重力(下向き)なら弦より上、マグヌス(上向き)なら弦へ寄る
        var bow = clamped * (flightSeconds - clamped);
        var t2 = flightSeconds * flightSeconds;
        y += (GravityMps2 / 2.0 - inducedVerticalBreakM / t2) * bow;
        x -= inducedHorizontalBreakM / t2 * bow;

        return new Vector3D(x, y, z);
    }

    /// <summary>
    /// 変化球の曲がりを<b>見た目だけ</b>強める追加の逸れの係数（issue #2449・表示専用）。
    /// 弦からの逸れのうち変化の項は <c>−Δ·u·(1−u)</c>（Δ＝直球との変化の差、u＝t/T）なので、それを
    /// <c>−Δ·scale·(u − u^latePower)</c> に置き換える差分を返す＝呼び元は位置から <c>Δ·係数</c> を引く。
    /// <list type="bullet">
    /// <item>u=0 と u=1 で 0＝リリース点と到達点は物理のまま（コース・判定・捕球点・投球チャートと食い違わない）</item>
    /// <item>scale=1・latePower=2 で常に 0＝物理どおり</item>
    /// <item>latePower を上げるほど曲がりが手元に寄る（途中は直球に近く見え、最後に大きく外れる）</item>
    /// </list>
    /// </summary>
    /// <param name="u">区間の中の位置（0＝リリース、1＝区間の終わり）。範囲外は 0。</param>
    public static double BreakEmphasisFactor(double u, double scale, double latePower)
    {
        if (u <= 0.0 || u >= 1.0) return 0.0;
        return scale * (u - System.Math.Pow(u, latePower)) - (u - u * u);
    }

    /// <summary>
    /// 球速の差を<b>見た目だけ</b>広げた飛翔時間[s]（issue #3431・表示専用）。
    /// <c>T ≤ slowKnee</c> では <c>Tv = T0·(T/T0)^power</c>、それより遅い球は差をこれ以上広げず
    /// <c>Tv = T + (slowKnee^power / T0^(power−1) − slowKnee)</c>（実時間＋定数。境目で値も順番もつながる）。
    /// <c>flightSeconds ≤ 0</c>（弾道なし）は変換しない。
    /// </summary>
    /// <param name="flightSeconds">実際の飛翔時間[s]。</param>
    /// <param name="power">次数（1＝変換なし）。</param>
    /// <param name="referenceSeconds">基準の飛翔時間[s]（130km/h の直球）。この値は変わらない。</param>
    /// <param name="slowKneeSeconds">遅い側の境目[s]。これより長い球は実時間＋定数に切り替える。</param>
    public static double EmphasizedFlightSeconds(
        double flightSeconds, double power, double referenceSeconds, double slowKneeSeconds)
    {
        if (flightSeconds <= 0.0 || referenceSeconds <= 0.0 || power == 1.0) return flightSeconds;
        double Curve(double t) => referenceSeconds * System.Math.Pow(t / referenceSeconds, power);
        if (flightSeconds <= slowKneeSeconds) return Curve(flightSeconds);
        return flightSeconds + (Curve(slowKneeSeconds) - slowKneeSeconds);
    }

    /// <summary>
    /// 飛翔時間を <paramref name="flightSeconds"/> → <paramref name="displaySeconds"/> に置き換えるとき、
    /// 縦の山なりの形（<c>(g/2)·T² − IVB</c>）を保つ誘発縦変化: <c>IVB' = IVB + (g/2)·(Tv² − T²)</c>。
    /// 横変化は時間に依存しない（<see cref="At"/> の逸れは <c>IHB·u(1−u)</c>）のでそのまま渡す。
    /// </summary>
    public static double VerticalBreakForDisplayedFlight(
        double inducedVerticalBreakM, double flightSeconds, double displaySeconds)
        => inducedVerticalBreakM
           + GravityMps2 / 2.0 * (displaySeconds * displaySeconds - flightSeconds * flightSeconds);

    /// <summary>
    /// 判定面（本塁 z=0）より奥へも運ぶ版（Issue #337 系の捕球表現）。捕手のミットは本塁の
    /// 0.5〜0.8m 後ろにあるので、判定面で止めると球はミットの手前で消える。
    ///
    /// 判定面より奥は**判定面での速度でまっすぐ進む**（接線延長）。<see cref="At"/> の式をそのまま
    /// t&gt;T へ伸ばしてはいけない: 逸れの項 <c>t·(T−t)</c> は t&gt;T で符号が反転し、球が急に
    /// 跳ね上がる。延長は 0.6m＝15ms 程度なので、その間の重力ぶんの落ち（0.001m）は無視する。
    /// </summary>
    public static Vector3D AtOrBeyond(
        Vector3D release,
        double plateX,
        double plateY,
        double flightSeconds,
        double inducedVerticalBreakM,
        double inducedHorizontalBreakM,
        double t)
    {
        if (flightSeconds <= 0) return new Vector3D(plateX, plateY, 0);
        if (t <= flightSeconds)
            return At(release, plateX, plateY, flightSeconds, inducedVerticalBreakM, inducedHorizontalBreakM, t);

        var v = VelocityAtPlate(release, plateX, plateY, flightSeconds,
            inducedVerticalBreakM, inducedHorizontalBreakM);
        var over = t - flightSeconds;
        return new Vector3D(plateX + v.X * over, plateY + v.Y * over, v.Z * over);
    }

    /// <summary>
    /// 判定面を通過する瞬間の速度[m/s]（接線延長の向き）。<see cref="At"/> を t で微分した値＝
    /// 弦の傾き ± 逸れの傾き。逸れの微分は <c>T−2t</c> なので、t=T では符号が反転して
    /// 「重力ぶん下向き・ホップぶん上向き」に効く。
    /// </summary>
    public static Vector3D VelocityAtPlate(
        Vector3D release,
        double plateX,
        double plateY,
        double flightSeconds,
        double inducedVerticalBreakM,
        double inducedHorizontalBreakM)
    {
        if (flightSeconds <= 0) return new Vector3D(0, 0, 0);
        var vx = (plateX - release.X) / flightSeconds + inducedHorizontalBreakM / flightSeconds;
        var vy = (plateY - release.Y) / flightSeconds
                 - GravityMps2 / 2.0 * flightSeconds
                 + inducedVerticalBreakM / flightSeconds;
        var vz = -release.Z / flightSeconds;
        return new Vector3D(vx, vy, vz);
    }

    /// <summary>
    /// 本塁からの距離 <paramref name="depthZ"/>[m]（捕手側は負）に球が達する時刻[s]。
    /// z は時刻に対して線形（弦の z 成分・逸れは z を持たない）＝延長区間でも同じ傾きなので
    /// 判定面の前後どちらでも一発で解ける。
    /// </summary>
    public static double SecondsToDepth(Vector3D release, double flightSeconds, double depthZ)
    {
        if (flightSeconds <= 0 || release.Z == 0) return flightSeconds;
        return flightSeconds * (1.0 - depthZ / release.Z);
    }
}
