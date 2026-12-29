using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>才能上限を「どのくらいの選手か」の言葉で見せる（issue #3465）。言葉が本当の強さと合っているかを見張る。</summary>
public class PotentialWordsTests
{
    private static readonly Tier[] All = Enum.GetValues<Tier>();

    [Fact]
    public void EveryRank_HasWordsInsteadOfALetter()
    {
        foreach (var t in All)
        {
            var name = HiddenParameters.PotentialName(t);
            Assert.True(name.Length >= 5, $"{t}: 言葉になっていない（{name}）");
            Assert.DoesNotContain(t.ToString(), name);
            Assert.Contains(name, HiddenParameters.PotentialSentence(t));
            Assert.EndsWith("かもしれない。", HiddenParameters.PotentialSentence(t));
        }
        // 控えの段（F・G）だけは同じ言葉。ほかはすべて違う言葉
        Assert.Equal(All.Length - 1, All.Select(HiddenParameters.PotentialName).Distinct().Count());
        Assert.StartsWith("うまく育っても", HiddenParameters.PotentialSentence(Tier.F));
        Assert.StartsWith("うまく育てば", HiddenParameters.PotentialSentence(Tier.E));
        Assert.StartsWith("うまく育てば", HiddenParameters.PotentialSentence(Tier.S));
    }

    /// <summary>「県の強豪で主力」と出たら、本当に県の強豪の主力くらいの強さである（他校の3年生と同じ物差しで比べる）。</summary>
    [Fact]
    public void Words_MatchHowGoodPlayersAtThoseSchoolsReallyAre()
    {
        var nation = NationGenerator.Generate(new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(2026));
        var byPref = nation.Schools.GroupBy(s => s.PrefectureId)
            .Select(g => g.OrderByDescending(s => s.Strength).ToList()).ToList();
        var deps = new AiRosterDeps();

        // 強い順に並べた 1番手・主力9人・控えの、全能力の平均
        (double Best, double Main, double Bench) Measure(IEnumerable<School> schools)
        {
            var rows = schools.Select(s => TransferRosterConversion.ToManagerRoster(AiRosterFactory.Bootstrap(s, 3, deps), 1, 7).Item1
                .Select(p => AbilityKinds.All.Average(k => (double)p.Level(k))).OrderByDescending(x => x).ToList()).ToList();
            return (rows.Average(r => r[0]), rows.Average(r => r.Take(9).Average()), rows.Average(r => r.Skip(9).Average()));
        }

        var national = Measure(nation.Schools.OrderByDescending(s => s.Strength).Take(20));
        var koshien = Measure(byPref.Select(l => l[0]));
        var strong = Measure(byPref.Select((l, i) => l[1 + i % 7]));
        var middle = Measure(byPref.Select(l => l[l.Count / 2]));

        Assert.Equal(Tier.A, Tiers.FromStrength(national.Main));  // 全国の強豪で主力
        Assert.True(Tiers.FromStrength(national.Best) < Tier.S, "S は、全国上位校の1番手より上＝全国屈指");
        Assert.Equal(Tier.B, Tiers.FromStrength(koshien.Main));   // 甲子園出場校で主力
        Assert.Equal(Tier.C, Tiers.FromStrength(strong.Main));    // 県の強豪で主力
        Assert.True(Tiers.FromStrength(middle.Best) < Tier.D, "D は、中堅校の1番手より上＝中心選手");
        Assert.Equal(Tier.E, Tiers.FromStrength(middle.Main));    // 中堅校でレギュラー
        Assert.True(Tiers.FromStrength(middle.Bench) < Tier.E, "F 以下は、中堅校の控え");
    }
}
