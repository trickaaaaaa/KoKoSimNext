namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 展望の行に添える甲子園出場歴の文（issue #84・#3427）。<b>その大会のぶんだけ</b>書く:
/// センバツは春だけ、夏の甲子園・夏の県大会は夏だけ。それ以外（秋の県大会・地区大会など）は夏・春の両方。
/// 「3年ぶり4回目」は出場を記録した時点で焼いた文言（<see cref="SchoolRecord.SummerAppearanceLabel"/> など。
/// 左の名簿と同じもの）をそのまま使い、数え直さない。
/// </summary>
public static class KoshienHistoryWriter
{
    public static string Text(SchoolRecord r, PreviewStage stage, string koshienName)
    {
        if (r.TotalAppearances == 0) return "";
        switch (stage)
        {
            case PreviewStage.SenbatsuKoshien:
                return Single(r.SpringAppearanceLabel, r.SpringBestResult, koshienName);
            case PreviewStage.SummerKoshien:
                return Single(r.SummerAppearanceLabel, r.SummerBestResult, koshienName);
            case PreviewStage.SummerPrefecture:
                // 県大会の前は「直近の出場」の文言が今回の出場を指さない＝回数だけを夏のぶん書く
                return r.SummerAppearances == 0
                    ? ""
                    : koshienName + " " + BestText(r.SummerBestResult) + "夏" + r.SummerAppearances + "回。";
        }
        var parts = new List<string>();
        if (r.SummerAppearances > 0) parts.Add("夏" + r.SummerAppearances + "回");
        if (r.SpringAppearances > 0) parts.Add("春" + r.SpringAppearances + "回");
        return koshienName + " " + BestText(r.BestResult) + string.Join("・", parts) + "。";
    }

    private static string Single(string label, BestResult best, string koshienName)
    {
        if (string.IsNullOrEmpty(label)) return "";
        // 「初出場」はそのまま、「3年ぶり4回目」「2年連続5回目」は「の出場」を足す
        var tail = label == "初出場" ? label : label + "の出場";
        return koshienName + " " + BestText(best) + tail + "。";
    }

    private static string BestText(BestResult b) => b switch
    {
        BestResult.Champion => "優勝経験／",
        BestResult.RunnerUp => "準優勝経験／",
        _ => "",
    };
}
