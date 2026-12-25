namespace KokoSim.Balance;

/// <summary>出力先のフォルダが無ければ作ってから書く（issue #1232・#2997: out/ の無い clone 直後に落ちていた）。写しを持たず全部ここを通す。</summary>
public static class OutputFile
{
    public static void EnsureDirectory(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    public static void WriteAllText(string path, string text) { EnsureDirectory(path); File.WriteAllText(path, text); }

    public static void WriteAllLines(string path, IEnumerable<string> lines) { EnsureDirectory(path); File.WriteAllLines(path, lines); }

    public static void AppendAllText(string path, string text) { EnsureDirectory(path); File.AppendAllText(path, text); }
}
