namespace KokoSim.Engine.Season;

/// <summary>
/// 始めるときの強さ（体験版だけ選べる・issue #2288）。どの段でも学校は新設校＝1年生10人だけで始まり、
/// 変わるのは部員の才能中心と開始名声だけ（部費・信頼度は新任水準のまま）。
/// </summary>
public enum StartStrength
{
    /// <summary>弱小＝今までどおりの新設校スタート（製品版はいつもこれ）。</summary>
    Weak = 0,
    /// <summary>中堅＝県大会でベスト16が目標（才能中心は県の大きさで決まる・issue #2298）。</summary>
    Middle = 1,
    /// <summary>強豪＝県大会でベスト8〜4が普通・優勝は1割前後（才能中心は県の大きさで決まる・issue #2298）。</summary>
    Strong = 2,
}

/// <summary>
/// 始めるときの強さの係数（data/coefficients.yaml の <c>start_strength:</c>・issue #2288／#2298）。
///
/// <para>才能中心は、1年目の春季県大会で狙いどおり勝ち上がるように、<b>県の大きさ（大会の出場校数）の3段</b>で
/// 決める（issue #2298・2026-12-12 オーナー決定）。同じ強さでも、学校の少ない県（6回戦）と多い県（8回戦）では
/// 8強・優勝に要る勝ち数が違い、一律の値だと小さい県で強すぎ・大きい県で弱すぎになるため。
/// 狙い：強豪＝県大会でベスト8〜4が普通・優勝は1割前後／中堅＝ベスト16が目標。大きい県の強豪は1年生10人では
/// 狙いに届かない（才能中心92で8強2割ほど）ことを受け入れ、92を上限にする。</para>
///
/// <para>開始名声は選んだ強さの相応（中堅＝D 帯・強豪＝C 帯の上側）。翌年度からの新入生の質
/// （<see cref="RosterCoefficients.TalentCenterFromFame"/>）はこの名声で決まる。</para>
/// </summary>
public sealed record StartStrengthCoefficients
{
    /// <summary>「学校の少ない県」の上限（大会の出場校数・自校を含む）。これ以下が小さい県。</summary>
    public int SmallPrefectureMaxSchools { get; init; } = 60;

    /// <summary>「学校の多い県」の下限（大会の出場校数・自校を含む）。これ以上が大きい県。</summary>
    public int LargePrefectureMinSchools { get; init; } = 120;

    /// <summary>中堅の才能中心：小さい県（春の県大会 8強 約4割）。</summary>
    public double MiddleTalentCenterSmall { get; init; } = 72.0;

    /// <summary>中堅の才能中心：中くらいの県。</summary>
    public double MiddleTalentCenterMedium { get; init; } = 80.0;

    /// <summary>中堅の才能中心：大きい県。</summary>
    public double MiddleTalentCenterLarge { get; init; } = 86.0;

    /// <summary>強豪の才能中心：小さい県（8強 約5割・優勝 約1割）。</summary>
    public double StrongTalentCenterSmall { get; init; } = 80.0;

    /// <summary>強豪の才能中心：中くらいの県（8強 約4割・優勝 約1割）。</summary>
    public double StrongTalentCenterMedium { get; init; } = 86.0;

    /// <summary>強豪の才能中心：大きい県（上限。8強 約2割・優勝 約6%＝狙いに届かないのを受け入れる）。</summary>
    public double StrongTalentCenterLarge { get; init; } = 92.0;

    /// <summary>中堅の開始名声（D 帯の中ほど）。</summary>
    public double MiddleFame { get; init; } = 55.0;

    /// <summary>強豪の開始名声（C 帯の上側）。</summary>
    public double StrongFame { get; init; } = 67.0;
}

/// <summary>県の大きさ（大会の出場校数）の3段（issue #2298）。</summary>
public enum PrefectureSize { Small, Medium, Large }

/// <summary>始めるときの強さから、部員の才能中心と開始名声を引く（issue #2288／#2298）。</summary>
public static class StartStrengths
{
    /// <summary>県の大きさの段。<paramref name="schoolCount"/> は県大会の出場校数（自校を含む）。</summary>
    public static PrefectureSize SizeOf(int schoolCount, StartStrengthCoefficients c)
        => schoolCount <= c.SmallPrefectureMaxSchools ? PrefectureSize.Small
            : schoolCount >= c.LargePrefectureMinSchools ? PrefectureSize.Large
            : PrefectureSize.Medium;

    /// <summary>
    /// 新設校の部員を作るときの才能中心。弱小は null＝上書きしない（今までどおり <see cref="RosterCoefficients.TalentCenterDefault"/>）。
    /// 中堅・強豪は県の大きさで変わる（<paramref name="schoolCount"/>＝県大会の出場校数・自校を含む）。
    /// </summary>
    public static double? TalentCenter(StartStrength strength, StartStrengthCoefficients c, int schoolCount)
    {
        var size = SizeOf(schoolCount, c);
        return strength switch
        {
            StartStrength.Middle => size switch
            {
                PrefectureSize.Small => c.MiddleTalentCenterSmall,
                PrefectureSize.Large => c.MiddleTalentCenterLarge,
                _ => c.MiddleTalentCenterMedium,
            },
            StartStrength.Strong => size switch
            {
                PrefectureSize.Small => c.StrongTalentCenterSmall,
                PrefectureSize.Large => c.StrongTalentCenterLarge,
                _ => c.StrongTalentCenterMedium,
            },
            _ => null,
        };
    }

    /// <summary>開始名声。弱小は null＝上書きしない（今までどおり新任水準の0）。</summary>
    public static double? Fame(StartStrength strength, StartStrengthCoefficients c) => strength switch
    {
        StartStrength.Middle => c.MiddleFame,
        StartStrength.Strong => c.StrongFame,
        _ => null,
    };
}
