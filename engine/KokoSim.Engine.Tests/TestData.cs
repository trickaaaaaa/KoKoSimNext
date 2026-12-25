using System;
using System.IO;

namespace KokoSim.Engine.Tests;

/// <summary>
/// テストから <c>data/</c> のファイルを読むための共有の探し方（issue #3022）。親フォルダをたどって探す処理は
/// ここ1か所だけに置く。見つからなければ何が無いのかを例外で言う（理由の分からない null 参照で落とさない）。
/// </summary>
internal static class TestData
{
    /// <summary><c>data/</c> と <c>engine/</c> を持つリポジトリのルート。</summary>
    public static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "data")) && Directory.Exists(Path.Combine(dir.FullName, "engine")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("リポジトリのルート（data/ と engine/ を持つフォルダ）が見つかりません。");
        }
    }

    /// <summary><c>data/</c> の下のファイル（またはフォルダ）の絶対パス。<paramref name="name"/> は <c>data/</c> からの相対。</summary>
    public static string Find(string name)
    {
        var path = Path.Combine(RepoRoot, "data", name);
        if (File.Exists(path) || Directory.Exists(path)) return path;
        throw new FileNotFoundException($"data/{name} が見つかりません（探した場所: {path}）。");
    }
}
