using System.Linq;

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
/// <para>才能中心は、1年目の夏の県大会（ノーシード・春は出ない）で狙いどおり勝ち上がるように、<b>県の大きさ
/// （夏の区画の出場校数）の3段</b>で決める（issue #2298・#2365）。同じ強さでも、学校の少ない県（5〜6回戦）と
/// 多い県（8回戦）では8強・優勝に要る勝ち数が違い、一律の値だと小さい県で強すぎ・大きい県で弱すぎになるため。
/// 北海道・東京は夏が2区画なので、県全体でなく自校の区画の校数で段を引く（東京は東西とも大）。
/// 北海道は実ゲームの区画が北78・南131で校数どおりだと南だけ大になるため、校数でなく区画で南北とも「中」に固定する（issue #2601）。
/// 才能中心は総合力の上限90に張り付く人数が3人までになるよう抑える（それ以上上げても夏の総合は+2ほどしか動かない）。
/// 大きい県の強豪は1年生10人では狙いに届かない（8強3割台・優勝5%前後が天井）ことを受け入れる。</para>
///
/// <para>中堅は 72／80／84 だったのを一律 8 下げた（2026-12-30 オーナー決定）。強豪との差がほとんど無く（始めたときの総合は
/// 中くらいの県で 60 と 62・16強に入る割合は 65% と 69%）、どちらを選んでも同じだったため。下げた後は 46% と 69%。</para>
///
/// <para>開始名声は選んだ強さの相応（中堅＝D 帯・強豪＝C 帯の上側）。翌年度からの新入生の質
/// （<see cref="RosterCoefficients.TalentCenterFromFame"/>）はこの名声で決まるが、名声は1年ぶん減衰してから
/// 新入生が入る（強豪67→0勝で53・3勝で58）ので、2年目の新入生は1年生より20〜30ほど低い才能中心になる
/// （中堅の2年目：44〜60・強豪：53〜65）。係数は動かさない（issue #2365 決定）。</para>
/// </summary>
public sealed record StartStrengthCoefficients
{
    /// <summary>「学校の少ない県」の上限（大会の出場校数・自校を含む）。これ以下が小さい県。</summary>
    public int SmallPrefectureMaxSchools { get; init; } = 60;

    /// <summary>「学校の多い県」の下限（大会の出場校数・自校を含む）。これ以上が大きい県。</summary>
    public int LargePrefectureMinSchools { get; init; } = 120;

    /// <summary>
    /// 北海道（北北海道・南北海道とも）の段を校数に関わらず固定する（0=小・1=中・2=大・負＝固定しない・issue #2601）。
    /// 実ゲームの区画は北78・南131で、校数どおりだと南だけ大になる。オーナー決定（#2365・#2601）は南北とも「中」。
    /// </summary>
    public int HokkaidoRegionSize { get; init; } = 1;

    /// <summary>中堅の才能中心：小さい県（始めたままの1年生10人で県大会 16強 約5割・8強 約2割）。</summary>
    public double MiddleTalentCenterSmall { get; init; } = 64.0;

    /// <summary>中堅の才能中心：中くらいの県（同じ測り方で 16強 約5割・8強 約2割5分）。</summary>
    public double MiddleTalentCenterMedium { get; init; } = 72.0;

    /// <summary>中堅の才能中心：大きい県（同じ測り方で 16強 約2割・8強 約1割）。</summary>
    public double MiddleTalentCenterLarge { get; init; } = 76.0;

    /// <summary>強豪の才能中心：小さい県（夏の8強 約6割・優勝 約1割）。</summary>
    public double StrongTalentCenterSmall { get; init; } = 80.0;

    /// <summary>強豪の才能中心：中くらいの県（夏の8強 約5割・優勝 約1割）。</summary>
    public double StrongTalentCenterMedium { get; init; } = 84.0;

    /// <summary>強豪の才能中心：大きい県（上限。夏の8強 約3割・優勝 約5%＝狙いに届かないのを受け入れる）。</summary>
    public double StrongTalentCenterLarge { get; init; } = 86.0;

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
    /// <summary>県の大きさの段。<paramref name="schoolCount"/> は夏の区画の出場校数（自校を含む。北海道・東京は区画の校数）。</summary>
    public static PrefectureSize SizeOf(int schoolCount, StartStrengthCoefficients c)
        => schoolCount <= c.SmallPrefectureMaxSchools ? PrefectureSize.Small
            : schoolCount >= c.LargePrefectureMinSchools ? PrefectureSize.Large
            : PrefectureSize.Medium;

    /// <summary>
    /// 自校の区画の段。北海道は校数でなく <see cref="StartStrengthCoefficients.HokkaidoRegionSize"/> で固定（南北とも中・issue #2601）、
    /// 他の県は <see cref="SummerFieldSize"/> を <see cref="SizeOf"/> で引く。
    /// </summary>
    public static PrefectureSize SizeFor(Nation.Nation nation, int prefectureId, int? districtId, StartStrengthCoefficients c)
        => prefectureId == Nation.SummerRegions.HokkaidoId && c.HokkaidoRegionSize is >= 0 and <= 2
            ? (PrefectureSize)c.HokkaidoRegionSize
            : SizeOf(SummerFieldSize(nation, prefectureId, districtId), c);

    /// <summary>
    /// 自校が出る夏の大会の出場校数（自校を含む）。北海道・東京は夏が2区画なので県全体でなく自校の区画の校数
    /// （東京は東西とも大。北海道は校数でなく <see cref="StartStrengthCoefficients.HokkaidoRegionSize"/> で南北とも中に固定・issue #2365／#2601）。他の県は県内の全校。
    /// </summary>
    public static int SummerFieldSize(Nation.Nation nation, int prefectureId, int? districtId)
    {
        var region = Nation.SummerRegions.RegionFor(nation.Prefectures, prefectureId, districtId);
        return Nation.SummerRegions.Entrants(nation, region).Count() + 1;
    }

    /// <summary>
    /// 新設校の部員を作るときの才能中心。弱小は null＝上書きしない（今までどおり <see cref="RosterCoefficients.TalentCenterDefault"/>）。
    /// 中堅・強豪は県の大きさで変わる（<paramref name="schoolCount"/>＝夏の区画の出場校数・自校を含む）。
    /// </summary>
    public static double? TalentCenter(StartStrength strength, StartStrengthCoefficients c, int schoolCount)
        => TalentCenter(strength, c, SizeOf(schoolCount, c));

    /// <summary>段（<see cref="PrefectureSize"/>）から才能中心を引く（<see cref="SizeFor"/> の結果を渡す）。</summary>
    public static double? TalentCenter(StartStrength strength, StartStrengthCoefficients c, PrefectureSize size)
    {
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
