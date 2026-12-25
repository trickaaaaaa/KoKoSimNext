using KokoSim.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 外野失策シェアの分母（ログから数えた失策）がボックススコアの失策と一致する（issue #2602）。
/// 走塁中の悪送球（PlayLogEntry.ThrowErrors）を数え落とすと、外野失策シェアの帯が #2327 の失策を見張れない。
/// </summary>
public sealed class LoggedErrorsAgreeTests
{
    [Theory]
    [InlineData(42UL)]
    [InlineData(2024UL)]
    public void LoggedErrors_EqualBoxScoreErrors(ulong seed)
    {
        var s = GameSimulation.Run(150, seed, BalanceRegressionTests.FindDataFile("coefficients.yaml"));
        Assert.True(s.ThrowErrorsByPos.Sum() > 0, "走塁中の悪送球が1件も起きない＝検査にならない");
        Assert.Equal(s.TotalErrors, s.TotalLoggedErrors);
    }
}
