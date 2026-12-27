using System;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;
namespace KokoSim.Engine.Tests.Career;
public sealed class TmpFame3181Probe
{
    private readonly ITestOutputHelper _o; public TmpFame3181Probe(ITestOutputHelper o) { _o = o; }
    [Fact]
    public void Probe()
    {
        var vocab = new SchoolNameVocab(); var nc = new NationCoefficients();
        foreach (var s in new[] { 55.0, 65.0, 75.0, 85.0 })
        foreach (var one in new[] { 3.5, 1.0 })
        {
            var c = new CareerCoefficients { NewSchoolStrengthMean = s, NewSchoolStrengthSd = 0, CoachingToStrength = 0, FameUpsetLossOneTier = one };
            var res = new double[30];
            Parallel.For(0, 30, i =>
            {
                var t = CareerEngine.Run(40, new Manager(), vocab, nc, c, new Xoshiro256Random(100 + i));
                res[i] = t.Years.Skip(20).Average(y => y.Fame);
            });
            _o.WriteLine($"strength={s} one_tier={one} steady_fame={res.Average():F1}");
        }
    }
}
