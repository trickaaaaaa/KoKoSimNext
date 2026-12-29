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
            Assert.True(name.Length >= 4, $"{t}: 言葉になっていない（{name}）");
            Assert.DoesNotContain(t.ToString(), name);
            Assert.Contains(name, HiddenParameters.PotentialSentence(t));
            Assert.EndsWith("かもしれない。", HiddenParameters.PotentialSentence(t));
        }
        // 控えの段（F・G）だけは同じ言葉。ほかはすべて違う言葉
        Assert.Equal(All.Length - 1, All.Select(HiddenParameters.PotentialName).Distinct().Count());
        Assert.StartsWith("うまく育っても", HiddenParameters.PotentialSentence(Tier.F));
        Assert.StartsWith("うまく育てば", HiddenParameters.PotentialSentence(Tier.E));
        Assert.Contains("にはなれる", HiddenParameters.PotentialSentence(Tier.E));
        Assert.StartsWith("うまく育てば", HiddenParameters.PotentialSentence(Tier.S));
    }

    /// <summary>「県を代表する選手」と出たら、本当に県の選抜チームに入るくらいである（他校の3年生を同じ物差しで並べて数える）。</summary>
    [Fact]
    public void Words_MatchWhereSuchPlayersRankAmongOtherSchools()
    {
        var nation = NationGenerator.Generate(new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(2026));
        var deps = new AiRosterDeps();
        // 県を3つおきに選び、その県の全校の3年生（全能力の平均）を数える
        var prefs = nation.Schools.GroupBy(s => s.PrefectureId).OrderBy(g => g.Key).Where((_, i) => i % 3 == 0).ToList();
        var seniors = prefs.SelectMany(g => g)
            .SelectMany(s => TransferRosterConversion.ToManagerRoster(AiRosterFactory.Bootstrap(s, 3, deps), 1, 7).Players)
            .Where(p => p.Grade == 3)
            .Select(p => Tiers.FromStrength(AbilityKinds.All.Average(k => (double)p.Level(k)))).ToList();
        double PerPrefecture(Tier t) => seniors.Count(x => x >= t) / (double)prefs.Count;
        double Share(Tier t) => seniors.Count(x => x >= t) / (double)seniors.Count;

        Assert.InRange(PerPrefecture(Tier.S), 0, 0.5);    // 世代を代表: 全国で20人前後まで
        Assert.InRange(PerPrefecture(Tier.A), 1, 7);      // 全国を代表: 1県に数人
        Assert.InRange(PerPrefecture(Tier.B), 9, 25);     // 県を代表: 県の選抜チームに入るくらい
        Assert.InRange(Share(Tier.C), 0.03, 0.12);        // 県で名の知れた: 上位1割くらいまで
        Assert.InRange(Share(Tier.D), 0.15, 0.33);        // 地元で評判: 上位3割くらいまで
        Assert.InRange(Share(Tier.E), 0.45, 0.65);        // 平均的: ちょうど真ん中をまたぐ＝下は控え
    }
}
