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
/// 鍛える球種 <c>bbFocus</c> と球種ごとの鍛えた分 <c>focusGain</c>・<c>focusExp</c> は往復で残り、
/// キーの無い旧セーブは「未指定・蓄積なし」＝全球種に均等（今の動き）で読む。
/// </summary>
public sealed class BreakingBallFocusSaveTests
{
    private static List<DevelopingPlayer> Roster()
    {
        var roster = ProspectGenerator.Intake(2, new RosterCoefficients(), new Xoshiro256Random(41)).ToList();
        roster[0].LearnedPitches.Clear();
        roster[0].LearnedPitches.Add(new LearnedPitch(PitchType.Slider, 3, 7) { FocusGain = 4, FocusExp = 123.25 });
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
        Assert.Equal(4, s.Roster[0].LearnedPitches[0].FocusGain);
        Assert.Equal(123.25, s.Roster[0].LearnedPitches[0].FocusExp);
        Assert.Equal(roster[0].PitchRankShown, s.Roster[0].PitchRankShown);
        Assert.Null(s.Roster[1].BreakingBallFocus);
    }

    [Fact]
    public void LegacySave_WithoutKeys_ReadsAsNoFocusAndNoExp()
    {
        var json = SaveCodec.Serialize(new SaveState { MasterSeed = 7, Roster = Roster() });
        Assert.Contains("\"bbFocus\":", json);
        Assert.Contains("\"focusGain\":", json);
        Assert.Contains("\"focusExp\":", json);
        json = Regex.Replace(json, "\"bbFocus\":(null|\"[A-Za-z]+\"),", "");
        json = Regex.Replace(json, ",\"focusGain\":[^,}\\]]+", "");
        json = Regex.Replace(json, ",\"focusExp\":[^,}\\]]+", "");
        Assert.DoesNotContain("\"bbFocus\"", json);
        Assert.DoesNotContain("\"focusGain\"", json);
        Assert.DoesNotContain("\"focusExp\"", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.All(s.Roster, p => Assert.Null(p.BreakingBallFocus));
        Assert.All(s.Roster.SelectMany(p => p.LearnedPitches), lp => Assert.Equal(0, lp.FocusGain));
        Assert.All(s.Roster.SelectMany(p => p.LearnedPitches), lp => Assert.Equal(0.0, lp.FocusExp));
        // 鍛えた分が無い＝表示の球種ランクは共有の PitchRank のまま。
        Assert.All(s.Roster, p => Assert.Equal(p.Level(AbilityKind.PitchRank), p.PitchRankShown));
        // オフセットそのもの（球種ごとのキレ）は旧セーブのまま。
        Assert.Equal(7, s.Roster[0].LearnedPitches[0].SharpnessOffset);
        Assert.Equal(-4, s.Roster[0].LearnedPitches[1].SharpnessOffset);
    }
}
