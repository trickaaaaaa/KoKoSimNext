using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// issue #3064 項目1（規則 9.12(d)(4)）: 落球でも拾い直して一塁走者を二塁で封殺できたら、失策でなく野選。
/// 試合の経路で、失策0・追加アウト1・自責点の数え直しが1アウトだけ進むことを確かめる。
/// </summary>
public sealed class DroppedFlyForceOutRecordTests
{
    /// <summary>無死一塁の自然な試合から、フライを落としたが一塁走者を二塁で封殺した打席を探す（ErrorKind=Catch・打者は一塁に残る）。</summary>
    private static (MatchProgression Prog, PlayLogEntry Pa)? FindForcedDrop(ulong seed)
    {
        var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed,
            new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnFirst = true });
        prog.Advance();
        var pa = prog.BuildResult().Log[0];
        // 打者は野選で一塁に残り、一塁走者は二塁で封殺された（走者は二塁にいない）形
        if (pa.Result == PlateAppearanceResult.InPlayOut && pa.OutsThisPa == 1 && pa.BaseFirstAfter && !pa.BaseSecondAfter && pa.BattedIsFly && pa.ErrorKind == KokoSim.Engine.Match.Fielding.FieldingErrorKind.Catch)
        {
            return (prog, pa);
        }
        return null;
    }

    [Fact]
    public void DroppedFly_ForcedAtSecond_IsFieldersChoiceWithNoError()
    {
        var found = 0;
        for (ulong seed = 1; seed <= 6000; seed++)
        {
            if (FindForcedDrop(seed) is not { } f) continue;
            found++;
            var r = f.Prog.BuildResult();
            Assert.Equal(0, r.HomeErrors);                                   // チームの失策なし
            Assert.All(r.HomeFielding, x => Assert.Equal(0, x.Errors));       // 個人の失策なし
            var batter = r.AwayBatting.Single(b => b.Order == 1);
            Assert.Equal(1, batter.AtBats);                                   // 野選の凡打＝打数1・安打0
            Assert.Equal(0, batter.Hits);
            var pitcher = r.HomePitching.Single();
            Assert.Equal(0, pitcher.Runs);
        }
        Assert.True(found >= 1, "落球の二塁封殺が起きない（走査範囲を見直す）");
    }

    [Fact]
    public void DroppedFly_ForcedAtSecond_AdvancesTheEarnedRunLedgerByOneOut()
    {
        // 封殺（1アウト）の後、打者を含めてアウトを足して攻撃を続けると、その後の本塁打は自責点になる＝
        // 台帳が失策出塁の打者を「失策が無ければアウト」にして2アウト進めていたら自責点が外れる。
        var found = 0;
        for (ulong seed = 1; seed <= 6000; seed++)
        {
            if (FindForcedDrop(seed) is not { } f) continue;
            found++;
            var prog = f.Prog;
            // 1アウトのうえ一塁走者あり。次の打者を三振→本塁打（2点）。台帳が2アウト進めていると本塁打の2点は自責点でなくなる
            prog.ForceNext(ForcedOutcome.Strikeout); prog.Advance();
            prog.ForceNext(ForcedOutcome.HomeRun); prog.Advance();
            var lines = prog.BuildResult().HomePitching;
            Assert.True(lines.Sum(x => x.Runs) >= 2);
            Assert.Equal(lines.Sum(x => x.Runs), lines.Sum(x => x.EarnedRuns));
        }
        Assert.True(found >= 1);
    }
}
