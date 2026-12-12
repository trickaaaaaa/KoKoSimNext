namespace KokoSim.Engine.Season;

/// <summary>
/// 始めるときの強さ（体験版だけ選べる・issue #2288）。どの段でも学校は新設校＝1年生10人だけで始まり、
/// 変わるのは部員の才能中心と開始名声だけ（部費・信頼度は新任水準のまま）。
/// </summary>
public enum StartStrength
{
    /// <summary>弱小＝今までどおりの新設校スタート（製品版はいつもこれ）。</summary>
    Weak = 0,
    /// <summary>中堅＝選手層を除いた5指標の総合で D 相当。</summary>
    Middle = 1,
    /// <summary>強豪＝選手層を除いた5指標の総合で B 寄りの C 相当。</summary>
    Strong = 2,
}

/// <summary>
/// 始めるときの強さの係数（data/coefficients.yaml の <c>start_strength:</c>・issue #2288）。
///
/// <para>才能中心は「選手層を除いた5指標の総合」（<see cref="Nation.TeamStrengthProfile.OverallWithoutDepth"/>）で
/// 校正する。部員が1年生10人だけだと控えが居ない＝選手層が0近くに張り付くので、6指標の総合で合わせると
/// レギュラーを1段上まで強くすることになる（2026-12-12 オーナー決定）。画面の総合ランクは選手層込みのまま＝
/// 開始時は選んだ段より1段ほど低く出て、2年目に新入生が入ると選手層が埋まって上がる。</para>
///
/// <para>開始名声は選んだ強さの相応（中堅＝D 帯・強豪＝C 帯の上側）。翌年度からの新入生の質
/// （<see cref="RosterCoefficients.TalentCenterFromFame"/>）はこの名声で決まる。</para>
/// </summary>
public sealed record StartStrengthCoefficients
{
    /// <summary>中堅の部員の才能中心（200シードで5指標の総合 平均54・96% が D）。</summary>
    public double MiddleTalentCenter { get; init; } = 64.0;

    /// <summary>強豪の部員の才能中心（200シードで5指標の総合 平均66・95% が C）。名声で届く上限（78）より上。</summary>
    public double StrongTalentCenter { get; init; } = 80.0;

    /// <summary>中堅の開始名声（D 帯の中ほど）。</summary>
    public double MiddleFame { get; init; } = 55.0;

    /// <summary>強豪の開始名声（C 帯の上側）。</summary>
    public double StrongFame { get; init; } = 67.0;
}

/// <summary>始めるときの強さから、部員の才能中心と開始名声を引く（issue #2288）。</summary>
public static class StartStrengths
{
    /// <summary>
    /// 新設校の部員を作るときの才能中心。弱小は null＝上書きしない（今までどおり <see cref="RosterCoefficients.TalentCenterDefault"/>）。
    /// </summary>
    public static double? TalentCenter(StartStrength strength, StartStrengthCoefficients c) => strength switch
    {
        StartStrength.Middle => c.MiddleTalentCenter,
        StartStrength.Strong => c.StrongTalentCenter,
        _ => null,
    };

    /// <summary>開始名声。弱小は null＝上書きしない（今までどおり新任水準の0）。</summary>
    public static double? Fame(StartStrength strength, StartStrengthCoefficients c) => strength switch
    {
        StartStrength.Middle => c.MiddleFame,
        StartStrength.Strong => c.StrongFame,
        _ => null,
    };
}
