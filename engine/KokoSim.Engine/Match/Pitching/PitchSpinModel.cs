using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 表示能力（球威・キレ）→ 回転ベクトル（物理層）の変換（設計書02 §2.1・issue #911）。<b>回転の入口はここだけ</b>
/// （判定用の特徴量 <see cref="TrajectoryFeatureTable"/>・観測用の弾道 <see cref="PitchSimulator"/> の両方がここを通る）。
///
/// <para>回転数は<b>代表の球速</b> v（<see cref="SpinVelocityKmh"/>＝本来の最速−毎球の平均の落ち）に比例する（issue #2250・
/// 2026-12-10 オーナー決定 案A）。1球ごとの実球速ではなく投手ごとの値＝選手分析の回転数（E2）と判定が同じ回転から出る。</para>
///
/// <para>ストレート: 球威(Power) → 回転数 <c>v×SpinRpmPerKmh×(1+(Power−50)×SpinPowerRatioPerLevel)</c>（×ストレートの rpm_scale）、
/// 回転軸はストレートの tilt。上の端は v と回転数の両方をなめらかに頭打ちにする（issue #2263・<see cref="FastballRpm"/>）。</para>
///
/// <para>変化球: <b>キレ＝ストレートからの回転の外れの大きさ</b>（2026-11-14 監督決定）。
/// 球種の基準回転（キレ50の回転＝<c>v×SpinRpmPerKmh×rpm_scale</c>・球種の tilt）と、その投手のストレートの回転との差
/// Δ だけをキレで伸び縮みさせる:
/// <c>ω = ω_ストレート + g(キレ)·(ω_球種基準 − ω_ストレート)</c>、<c>g = max(0, 1 + (キレ−50)×SharpnessDeviationPerLevel)</c>。
/// キレが上がれば必ずストレートとの回転の差が広がる（回転→誘発変化はほぼ線形なので、変化の差も広がる）。
/// 回転数と回転軸はどちらもキレで連続に動く（例: フォークはキレが高いほど回転が少なくなり、カーブはトップスピンが増える）。</para>
///
/// <para>入力の能力は <see cref="AbilityEffectCoefficients.Pitcher"/> で寝かせ済みの値（<see cref="PitcherAttributes.EffectiveRepertoire"/>
/// を通した写し）を渡す。ここで生の Lv を読み直さない（不変条件#1・設計書21）。</para>
/// </summary>
public static class PitchSpinModel
{
    /// <summary>
    /// 回転数を決める代表の球速[km/h]（issue #2250）＝本来の最速（<see cref="PitcherAttributes.BaseMaxVelocityKmh"/>＝疲れ・調子で
    /// 下がる前）−毎球の平均の落ち（<see cref="PitchingCoefficients.VelocityDropMeanKmh"/>）。1球ごとの実球速・ギアは読まない
    /// ＝回転数は投手ごとに決まる。疲れは球威の低下（<c>stuff_drop_*</c>）だけで回転に入る＝最速の低下と二重に下げない。
    /// </summary>
    public static double SpinVelocityKmh(PitchingCoefficients c, PitcherAttributes pitcher)
        => pitcher.BaseMaxVelocityKmh - c.VelocityDropMeanKmh;

    /// <summary>
    /// ストレートの回転数[rpm]（rpm_scale を掛ける前）＝v'×SpinRpmPerKmh×(1+(球威−50)×SpinPowerRatioPerLevel)（issue #2250）を、
    /// さらに回転数の膝（<see cref="PitchingCoefficients.FastballRpmCapKneeRpm"/>）で頭打ちにした値（issue #2263）。
    /// v' は代表の球速を膝（<see cref="PitchingCoefficients.SpinVelocityCapKneeKmh"/>）で頭打ちにした値。どちらも膝より下は恒等。
    /// </summary>
    public static double FastballRpm(PitchingCoefficients c, double spinKmh, int power)
    {
        var v = Saturate(spinKmh, c.SpinVelocityCapKneeKmh, c.SpinVelocityCapWidthKmh);
        var rpm = v * c.SpinRpmPerKmh * (1.0 + (power - 50) * c.SpinPowerRatioPerLevel);
        return Saturate(rpm, c.FastballRpmCapKneeRpm, c.FastballRpmCapWidthRpm);
    }

    /// <summary>
    /// なめらかな頭打ち（issue #2263）: <paramref name="x"/> ≤ 膝は恒等、超えた分は <c>knee + w·(1−exp(−(x−knee)/w))</c>
    /// （膝で傾き1＝つなぎ目に折れが無い・上限 knee+w）。膝0以下＝無効（恒等）、幅0以下＝膝で切る。
    /// </summary>
    public static double Saturate(double x, double knee, double width)
    {
        if (knee <= 0.0 || x <= knee) return x;
        if (width <= 0.0) return knee;
        return knee + width * (1.0 - System.Math.Exp(-(x - knee) / width));
    }

    /// <summary>ストレートの回転ベクトル[rad/s]（代表の球速 <paramref name="spinKmh"/>・球威 <paramref name="power"/> から）。
    /// <paramref name="delivery"/> の投法が Sidearm なら回転軸を <see cref="TiltForStyle"/> で寄せ、回転軸の癖を足す（既定＝上手投げ・癖0は恒等）。</summary>
    public static Vector3D FastballSpin(PitchingCoefficients c, double spinKmh, int power, PitchDelivery delivery = default)
    {
        var axis = c.AxisFor(PitchType.Fastball);
        var rpm = FastballRpm(c, spinKmh, power) * axis.RpmScale;
        return PitchSpec.SpinFromRpmAndTilt(rpm, TiltForStyle(axis.TiltDeg, delivery, c));
    }

    /// <summary>球種の基準回転（キレ50）[rad/s]＝代表の球速×SpinRpmPerKmh×rpm_scale・球種の回転軸（<paramref name="delivery"/> ぶん寄せ・癖込み）。
    /// 空振りの差の基準（issue #2029）もこれを使う＝回転軸の癖は基準にも入る（癖が差として数えられない）。
    /// 基準回転も代表の球速に比例する（issue #2250）＝遅い投手は変化球の回転も少ない。</summary>
    public static Vector3D NominalSpin(PitchingCoefficients c, double spinKmh, PitchType type, PitchDelivery delivery = default)
    {
        var axis = c.AxisFor(type);
        // 横手のスライダーは曲がる回転を増やす（軸は既に真横近くで寄せが効かない。issue #1974）。
        var styleScale = delivery.Style == ThrowingStyle.Sidearm && type == PitchType.Slider ? c.SidearmSliderRpmScale : 1.0;
        return PitchSpec.SpinFromRpmAndTilt(spinKmh * c.SpinRpmPerKmh * axis.RpmScale * styleScale, TiltForStyle(axis.TiltDeg, delivery, c));
    }

    /// <summary>キレ → ストレートからの外れの倍率 g（キレ50で1・下限0）。</summary>
    public static double DeviationScale(PitchingCoefficients c, int sharpness)
        => System.Math.Max(0.0, 1.0 + (sharpness - 50) * c.SharpnessDeviationPerLevel);

    /// <summary>
    /// 投法ぶんの回転軸シフト（設計書02 §2.2・issue #1974）。横手(Sidearm)は <c>pitch_axis</c> の tilt を
    /// 最寄りの純サイドスピン（±90°）側へ <see cref="PitchingCoefficients.SidearmTiltShiftDeg"/> だけ寄せる
    /// （±90°を跨がないようクランプ＝既に±90°近傍の球は伸びが小さい）。tilt=0（ストレート・フォーク）は
    /// 符号の基準が無いため常に+90°側（投げ腕側）を向く＝実際の横手投手のストレート・フォークが腕側へ
    /// テール（ホップ・落差は減る）する現象と一致する。上手投げ・下手投げ（Underhand・別issue）は常に0＝恒等
    /// （不変条件#1）。
    /// <para>回転軸の癖（<see cref="PitchDelivery.SpinTiltQuirkDeg"/>・issue #1975）は投法の寄せの<b>後</b>に足す
    /// （＋＝投げ腕の側・クランプしない＝癖は ±90° 近傍の球にもそのまま効く）。癖0は足し算をしない＝従来と1ビットも変わらない。</para>
    /// </summary>
    public static double TiltForStyle(double baseTiltDeg, PitchDelivery delivery, PitchingCoefficients c)
    {
        var tilt = StyleTilt(baseTiltDeg, delivery.Style, c);
        var quirk = delivery.SpinTiltQuirkDeg;
        return quirk == 0.0 ? tilt : tilt + quirk;
    }

    private static double StyleTilt(double baseTiltDeg, ThrowingStyle style, PitchingCoefficients c)
    {
        var shift = style == ThrowingStyle.Sidearm ? c.SidearmTiltShiftDeg : 0.0;
        if (shift == 0.0) return baseTiltDeg;
        var target = baseTiltDeg < 0.0 ? -90.0 : 90.0;
        var distance = target - baseTiltDeg;
        var applied = System.Math.Sign(distance) * System.Math.Min(System.Math.Abs(shift), System.Math.Abs(distance));
        return baseTiltDeg + applied;
    }

    /// <summary>
    /// 球種の回転ベクトル[rad/s]。ストレートは球威だけで決まる（<paramref name="sharpness"/> は読まない）。
    /// 変化球は <c>ω_ストレート + g(キレ)·(ω_球種基準 − ω_ストレート)</c>（<paramref name="fastballPower"/> はその投手のストレートの球威）。
    /// <paramref name="spinKmh"/> は代表の球速（<see cref="SpinVelocityKmh"/>）＝ストレート・球種基準の両方の回転数に比例で効く。
    /// <paramref name="delivery"/>（投法・回転軸の癖）は <see cref="TiltForStyle"/> 経由でストレート・球種基準の両方に効く。
    /// </summary>
    public static Vector3D SpinFor(PitchingCoefficients c, double spinKmh, PitchType type, int sharpness, int fastballPower, PitchDelivery delivery = default)
    {
        var fb = FastballSpin(c, spinKmh, fastballPower, delivery);
        if (PitchSlot.IsSpinByPower(type)) return fb;
        var g = DeviationScale(c, sharpness);
        return fb + (NominalSpin(c, spinKmh, type, delivery) - fb) * g;
    }

    /// <summary>
    /// リリース位置[m]（観測専用＝判定には使わない。<see cref="Match.AtBat.AtBatSession.ComputeTrajectory"/> が
    /// CaptureTimeline時のみ読む）。上手（スリークォーターを含む・下手も同じ）は既定の高さで投げ腕側へ
    /// <see cref="PitchingCoefficients.OverhandReleaseLateralM"/>（issue #2127）、横手は低く・さらに投げ腕側へ離れる
    /// （<see cref="PitchingCoefficients.SidearmReleaseHeightM"/>・<see cref="PitchingCoefficients.SidearmReleaseLateralM"/>）。
    /// 横の符号は <see cref="ForThrower"/> と同じ規約（+X＝左投手の腕側・右投手は反転）。
    /// <para>投法の中心に、投手ごとのずれ（issue #1975）を足す: <paramref name="heightOffsetM"/>（＋＝高い）、
    /// <paramref name="sideOffsetM"/>（＋＝投げ腕の側へ広い＝横の符号は投げ手で決まる）。ずれ0は中心そのもの。</para>
    /// </summary>
    public static Vector3D ReleasePositionFor(PitchingCoefficients c, ThrowingStyle style, Handedness throws,
        double heightOffsetM = 0.0, double sideOffsetM = 0.0)
    {
        var def = new PitchSpec().ReleasePosition;
        var armSide = throws == Handedness.Left ? 1.0 : -1.0;
        var sidearm = style == ThrowingStyle.Sidearm;
        var lateral = sidearm ? c.SidearmReleaseLateralM : c.OverhandReleaseLateralM;
        var height = sidearm ? c.SidearmReleaseHeightM : def.Y;
        return new Vector3D(armSide * (lateral + sideOffsetM), height + heightOffsetM, def.Z);
    }

    /// <summary>投手のリリース位置[m]（投法の中心＋高さ・横のずれ）。観測専用。</summary>
    public static Vector3D ReleasePositionFor(PitchingCoefficients c, PitcherAttributes pitcher, Handedness throws)
        => ReleasePositionFor(c, pitcher.Style, throws, pitcher.ReleaseHeightOffsetM, pitcher.ReleaseSideOffsetM);

    /// <summary>
    /// 回転ベクトルを投げ手に合わせる（<b>投げ手の反転はここだけ</b>）。<c>pitch_axis</c> の tilt は
    /// 「+ ＝ 投げ腕の側へ曲がる」で書いた表で、物理層の +x（一塁側）は左投手の腕側にあたる＝左投手はそのまま、
    /// 右投手は横成分（Y）の符号を反転する（右投手のシュート系は三塁側＝右打者の内側へ、スライダー系は一塁側へ）。
    /// 縦成分（バックスピン・トップスピン）は不変。<see cref="Handedness.Switch"/> は投げ手に使わないので右扱い。
    /// </summary>
    public static Vector3D ForThrower(Vector3D spin, Handedness throws)
        => throws == Handedness.Left ? spin : new Vector3D(spin.X, -spin.Y, spin.Z);

    /// <summary>
    /// 変化に使う回転（回転効率・issue #2054）: 回転ベクトルを (1＋<paramref name="efficiencyPct"/>/100) 倍する（向きは変えない）。
    /// <b>記録する回転数（E2・F5・<see cref="SpinFor"/> の値）は掛ける前</b>で、判定の特徴量の表（<see cref="TrajectoryFeatureTable"/>）と
    /// 観測の弾道（<see cref="PitchSimulator"/>）はどちらも掛けた後を引く＝判定と 3D の曲がりが同じ回転から出る。
    /// 効率0（平均の投手）は掛け算をしない＝従来と1ビットも変わらない。
    /// </summary>
    public static Vector3D MovementSpin(Vector3D spin, double efficiencyPct)
        => efficiencyPct == 0.0 ? spin : spin * (1.0 + efficiencyPct / 100.0);

    /// <summary>回転ベクトル → (回転数[rpm], 回転軸[deg])。<see cref="PitchSpec.SpinFromRpmAndTilt"/> の逆
    /// （回転0は軸0）。</summary>
    public static (double Rpm, double TiltDeg) ToRpmAndTilt(Vector3D spin)
    {
        var radPerSec = System.Math.Sqrt(spin.X * spin.X + spin.Y * spin.Y);
        if (radPerSec < 1e-12) return (0.0, 0.0);
        var rpm = radPerSec * 60.0 / (2.0 * System.Math.PI);
        var tilt = System.Math.Atan2(spin.Y, -spin.X) * 180.0 / System.Math.PI;
        return (rpm, tilt);
    }
}
