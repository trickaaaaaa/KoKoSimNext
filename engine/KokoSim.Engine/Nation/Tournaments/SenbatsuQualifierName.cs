namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// センバツ出場校の秋の成績が、どの大会のものか（issue #3427）。成績そのものは <see cref="QualifierStatsSim.PlanRegionalQualifier"/> が
/// 組む: ふつうは地区大会、東京・北海道は県大会が地区大会を兼ねる、21世紀枠の学校は秋の県大会。
/// 一律に「秋の地区大会」と書くと、出ていない学校にも書いてしまうので、大会の名前で書く。
/// </summary>
public static class SenbatsuQualifierName
{
    /// <summary>「秋の九州大会」「秋の東京都大会」「秋の県大会」（21世紀枠）。県が分からなければ「秋の大会」。</summary>
    public static string For(int prefectureId, bool century)
    {
        var pref = PrefectureNames.JapaneseOf(prefectureId);
        var region = PrefectureNames.RegionOf(prefectureId);
        if (pref.Length == 0) return "秋の大会";
        if (region is "tokyo" or "hokkaido") return "秋の" + pref + "大会";
        if (century) return "秋の" + pref[pref.Length - 1] + "大会";   // 「秋の県大会」「秋の府大会」
        return region switch
        {
            "tohoku" => "秋の東北大会",
            "kanto" => "秋の関東大会",
            "hokushinetsu" => "秋の北信越大会",
            "tokai" => "秋の東海大会",
            "kinki" => "秋の近畿大会",
            "chugoku" => "秋の中国大会",
            "shikoku" => "秋の四国大会",
            "kyushu" => "秋の九州大会",
            _ => "秋の大会",
        };
    }

    /// <summary>成績行の短い呼び名（「秋の九州大会」→「九州大会」。「秋の大会」はそのまま）。</summary>
    public static string Short(string name)
        => name != "秋の大会" && name.StartsWith("秋の", System.StringComparison.Ordinal) ? name.Substring(2) : name;
}
