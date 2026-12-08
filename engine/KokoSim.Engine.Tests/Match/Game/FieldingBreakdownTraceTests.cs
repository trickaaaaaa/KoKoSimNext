using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Debugging;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 守備の内訳（見えない能力・issue #2071）は、打球を処理した野手の Lv と効いた量を打球の球の1球トレースに載せる。
/// 打球でない球には載らない。観測専用（乱数を使わない）。
/// </summary>
public sealed class FieldingBreakdownTraceTests
{
    private static Player Pos(FieldPosition pos) => new Player
    {
        Name = pos.ToString(), Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50, Steal = 50, Lead = 50,
    }.WithHidden(HiddenTraits.Empty
        .With(HiddenTraitCatalog.FieldingFirstStep.Id, 12)
        .With(HiddenTraitCatalog.FieldingRoute.Id, -5)
        .With(HiddenTraitCatalog.FieldingTransfer.Id, -7));

    private static Team Team(string name) => new()
    {
        Name = name,
        BattingOrder = new System.Collections.Generic.List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
        PitcherSlot = 8,
    };

    private static readonly KokoSim.Engine.Match.Fielding.FieldingCoefficients Fc = new();

    [Fact]
    public void InPlayPitches_CarryTheFieldersBreakdown()
    {
        var sink = new RecordingTraceSink();
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CaptureTrace = true, TraceSink = sink }, 20262071);
        for (var i = 0; i < 30 && prog.Advance(); i++) { }

        var fielded = sink.Pitches.Where(t => t.Inputs.TryGet(HiddenTraitCatalog.FieldingFirstStep.Id, out _)).ToList();
        Assert.NotEmpty(fielded);
        foreach (var t in fielded)
        {
            Assert.Equal(PitchKind.InPlay, t.Kind);
            Assert.True(t.Inputs.TryGet("fielding", out var f));
            Assert.True(t.Inputs.TryGet(HiddenTraitCatalog.FieldingFirstStep.Id, out var fs));
            Assert.True(t.Inputs.TryGet(HiddenTraitCatalog.FieldingRoute.Id, out var r));
            Assert.True(t.Inputs.TryGet(HiddenTraitCatalog.FieldingTransfer.Id, out var tr));
            Assert.Equal((f + 12, f - 5, f - 7), (fs, r, tr));
            // 効いた量は、見える守備だけの選手（差0）より一歩目は速く・走路は短く・握り替えは遅い（効きの入口を通した値）。
            var plain = new Player { Position = FieldPosition.Shortstop, Fielding = (int)f }.ToFielder(Fc.AbilityEffect);
            Assert.True(t.Mids.TryGet("fielder_reaction_s", out var reaction));
            Assert.True(reaction < plain.ReactionDelaySeconds);
            Assert.True(t.Mids.TryGet("fielder_route_factor", out var route));
            Assert.True(route < KokoSim.Engine.Match.Fielding.FieldingResolver.RouteFactor(plain, Fc));
            Assert.True(t.Mids.TryGet("fielder_transfer_factor", out var transfer));
            Assert.True(transfer > plain.TransferFactor(Fc.InfieldTransferFieldingSlope, Fc.InfieldTransferFactorMin));
        }
        Assert.All(sink.Pitches.Where(t => t.Kind != PitchKind.InPlay),
            t => Assert.False(t.Inputs.TryGet(HiddenTraitCatalog.FieldingFirstStep.Id, out _)));
    }
}
