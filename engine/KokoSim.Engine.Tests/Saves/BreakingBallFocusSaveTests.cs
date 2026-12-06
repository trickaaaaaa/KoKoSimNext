using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// 変化球練習の鍛える球種（設計書03 §3.1・issue #2067）のセーブ。版数は上げない（キーの有無で読む）。
/// 鍛える球種 <c>bbFocus</c> と球種ごとのキレのexp <c>sharpExp</c> は往復で残り、
/// キーの無い旧セーブは「未指定・蓄積なし」＝全球種に均等（今の動き）で読む。
/// </summary>
public sealed class BreakingBallFocusSaveTests
{
    private static List<DevelopingPlayer> Roster()
    {
        var roster = ProspectGenerator.Intake(2, new RosterCoefficients(), new Xoshiro256Random(41)).ToList();
        roster[0].LearnedPitches.Clear();
        roster[0].LearnedPitches.Add(new LearnedPitch(PitchType.Slider, 3, 7) { SharpnessExp = 123.25 });
        roster[0].LearnedPitches.Add(new LearnedPitch(PitchType.Curve, -2, -4));
        roster[0].BreakingBallFocus = PitchType.Slider;
        return roster;
    }

    [Fact]
    public void RoundTrip_KeepsFocusAndPitchExp()
    {
        var roster = Roster();
        var json = SaveCodec.Serialize(new SaveState { MasterSeed = 7, Roster = roster });
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);

        Assert.Equal(PitchType.Slider, s.Roster[0].BreakingBallFocus);
        Assert.Equal(roster[0].LearnedPitches, s.Roster[0].LearnedPitches);
        Assert.Equal(123.25, s.Roster[0].LearnedPitches[0].SharpnessExp);
        Assert.Null(s.Roster[1].BreakingBallFocus);
    }

    [Fact]
    public void LegacySave_WithoutKeys_ReadsAsNoFocusAndNoExp()
    {
        var json = SaveCodec.Serialize(new SaveState { MasterSeed = 7, Roster = Roster() });
        Assert.Contains("\"bbFocus\":", json);
        Assert.Contains("\"sharpExp\":", json);
        json = Regex.Replace(json, "\"bbFocus\":(null|\"[A-Za-z]+\"),", "");
        json = Regex.Replace(json, ",\"sharpExp\":[^,}\\]]+", "");
        Assert.DoesNotContain("\"bbFocus\"", json);
        Assert.DoesNotContain("\"sharpExp\"", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.All(s.Roster, p => Assert.Null(p.BreakingBallFocus));
        Assert.All(s.Roster.SelectMany(p => p.LearnedPitches), lp => Assert.Equal(0.0, lp.SharpnessExp));
        // オフセットそのもの（球種ごとのキレ）は旧セーブのまま。
        Assert.Equal(7, s.Roster[0].LearnedPitches[0].SharpnessOffset);
        Assert.Equal(-4, s.Roster[0].LearnedPitches[1].SharpnessOffset);
    }
}
