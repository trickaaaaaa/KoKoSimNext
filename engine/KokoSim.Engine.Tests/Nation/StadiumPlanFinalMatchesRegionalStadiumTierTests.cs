using System;
using System.IO;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// pref-formats の <c>stadiums.final</c> は Balance の試合の記録だけが使う。実ゲームの秋の決勝の球場は
/// <see cref="RegionalStadiumTier.FinalStadiumFor"/> が決める＝2か所がずれないように一致を固定する（issue #2992）。
/// </summary>
public sealed class StadiumPlanFinalMatchesRegionalStadiumTierTests
{
    [Theory]
    [InlineData("kanagawa")]
    [InlineData("hyogo")]
    [InlineData("nara")]
    public void PrefFormatFinal_MatchesAutumnFinalStadium(string pref)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "pref-formats"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var fmt = PrefFormatLoader.LoadFromFile(Path.Combine(dir!.FullName, "data", "pref-formats", pref + ".yaml"));

        var expected = RegionalStadiumTier.FinalStadiumFor(PrefectureNames.IdOf(pref), summer: false);
        Assert.Equal(expected.Id, fmt.Stadiums.FinalId);
    }
}
