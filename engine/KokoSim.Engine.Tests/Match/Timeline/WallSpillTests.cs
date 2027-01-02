using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 外野手がフェンス際で落とした球は、フェンスに当たって戻る（issue #3664）。以前はフェンスを突き抜けて最大2m向こうへ転がり、
/// 追いかけた外野手も壁の中へ走っていた（表示側の押し戻しが効き切らず、太ももがフェンスに入って見えた）。
/// </summary>
public sealed class WallSpillTests
{
    private const double Hang = 5.4;
    private static readonly FieldGeometry Field = new();
    private static double FenceM => Field.FenceDistance(0.0);

    private static PlayTimeline Dropped(double beforeFenceM)
    {
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField, landingX: 0, landingZ: FenceM - beforeFenceM, hangTimeSeconds: Hang)
            with { Result = BattedBallResult.Error, ErrorKind = FieldingErrorKind.Catch };
        return TimelineBuilder.BuildBattedBall(play, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
    }

    private static double Room(TimelinePoint p) => Field.FenceDistance(Math.Atan2(p.X, p.Z)) - Math.Sqrt(p.X * p.X + p.Z * p.Z);

    private static BallSegment[] Spill(PlayTimeline tl) => tl.Ball.Where(b => b.Kind == BallSegmentKind.Roll).OrderBy(b => b.T0).ToArray();

    /// <summary>フェンスに届く球は、面の手前10cmで当たって、遅くなって戻る。野手が拾いに行く所には体が収まる。</summary>
    [Theory]
    [InlineData(0.3)]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void DroppedAtTheWall_BallComesBack_AndHePicksItUpInside(double beforeFenceM)
    {
        var tl = Dropped(beforeFenceM); var roll = Spill(tl);
        Assert.Equal(2, roll.Length);
        Assert.Equal(roll[0].T1, tl.SpillWallAt!.Value, 6);   // 表示側への印。無いと、壁に当たった瞬間に「拾った」としゃがむ
        Assert.Equal(0.1, Room(roll[0].To), 3);
        Assert.Equal((roll[0].T1, roll[0].To), (roll[1].T0, roll[1].From));
        Assert.True(Room(roll[1].To) >= 0.6 - 1e-6, $"止まる所が壁に近すぎる {Room(roll[1].To):F2}m");
        double Speed(BallSegment b) => Math.Sqrt(Math.Pow(b.To.X - b.From.X, 2) + Math.Pow(b.To.Z - b.From.Z, 2)) / (b.T1 - b.T0);
        Assert.True(Speed(roll[1]) < Speed(roll[0]), "当たった後のほうが速い");
        Assert.All(tl.Moves.Where(m => m.Role == FieldPosition.CenterField), m => Assert.True(Room(m.To) >= 0.25, $"外野手が壁の中へ走る {Room(m.To):F2}m"));
    }

    /// <summary>届かない球は、今までどおり1本で転がる。壁のすぐ手前で止まる分だけ短くする。止まる時刻は変えない。</summary>
    [Theory]
    [InlineData(3.3, 2.7)]
    [InlineData(10.0, 3.0)]
    public void DroppedAwayFromTheWall_RollsOnce(double beforeFenceM, double rollM)
    {
        var far = Assert.Single(Spill(Dropped(20.0))); var roll = Assert.Single(Spill(Dropped(beforeFenceM)));
        Assert.Equal(rollM, beforeFenceM - Room(roll.To), 3);
        Assert.Null(Dropped(beforeFenceM).SpillWallAt);
        Assert.Equal(far.T1 - far.T0, roll.T1 - roll.T0, 6);
    }

    /// <summary>実際の試合で、外野手も球もフェンスの向こうへ行かない（本塁打は除く。直す前は約120試合に1回）。</summary>
    [Theory]
    [InlineData("standard_01")]
    [InlineData("municipal_small_01")]
    [InlineData("pref_large_01")]
    public void InRealGames_OutfieldersStayInsideTheFence(string id)
    {
        var st = StadiumCatalogParser.Parse(File.ReadAllText(TestData.Find("stadiums.yaml")))!.First(s => s.Id == id); var field = st.ToFieldGeometry();
        var bad = new string?[120]; var plays = new int[bad.Length];
        Parallel.For(0, bad.Length, i =>
        {
            var seed = (ulong)(i + 1); var rng = new Xoshiro256Random(seed);
            var prog = new MatchProgression(StrengthTeamFactory.Create(65.0, "A", rng.Fork(1)), StrengthTeamFactory.Create(65.0, "H", rng.Fork(2)),
                new GameContext { CaptureTimelines = true, CapturePitches = true, Field = field, StadiumName = st.Name, StadiumId = st.Id }, seed);
            while (!prog.IsFinished && prog.Advance() && prog.Current != null)
            {
                if (prog.Current.Play is not { } p || p.Ball.Count == 0 || prog.Current.Result == PlateAppearanceResult.HomeRun) continue;
                plays[i]++;
                foreach (var pos in new[] { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField })
                    for (var t = 0.0; t < p.Dur; t += 1 / 15.0)
                    {
                        var q = PlaybackEvaluator.FielderAt(p, pos, t).Pos; var th = Math.Atan2(q.X, q.Y);
                        if (Math.Abs(th) > Math.PI / 4 || field.FenceDistance(th) - Math.Sqrt(q.X * q.X + q.Y * q.Y) >= 0.25) continue;
                        bad[i] = $"種{seed} {prog.Current.Result} {pos} t={t:F2}"; return;
                    }
            }
        });
        Assert.True(plays.Sum() > 5000, "前提: 打球がある");
        Assert.Empty(bad.Where(b => b != null));
    }
}
