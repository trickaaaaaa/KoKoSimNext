using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 読み直すたびに今週の調子の波だけを引き直す（issue #1855・設計書02 §3.3）。
/// 前週までの波と、波のあとの上下（試合の結果・イベント）は保ち、記録の無い部員（古いセーブ・波の前の加入）は触らない。
/// </summary>
public sealed class WeeklyConditionRerollTests
{
    private static readonly FormCoefficients F = new();

    private static DevelopingPlayer Weekly(int id, double before, double sinceWave = 0.0)
    {
        var p = new DevelopingPlayer { Id = id, Name = $"選手{id}", ConditionValue = before };
        // 週送りと同じ手順: 波を足して記録し、そのあとに試合の結果などで上下する。
        p.ConditionValue = FormModel.NextWeeklyCondition(before, new Xoshiro256Random((ulong)id), F);
        WeeklyConditionReroll.Record(p, before);
        p.ConditionValue = MathUtil.Clamp(p.ConditionValue + sinceWave, -1.0, 1.0);
        return p;
    }

    private static List<DevelopingPlayer> Roster(double sinceWave = 0.0)
    {
        var list = new List<DevelopingPlayer>();
        for (var i = 1; i <= 18; i++) list.Add(Weekly(i, (i % 7 - 3) * 0.1, sinceWave));
        return list;
    }

    private static double[] Values(List<DevelopingPlayer> roster)
        => roster.ConvertAll(p => p.ConditionValue).ToArray();

    [Fact]
    public void DifferentSalt_ChangesTheWeeklyCondition_SameSaltDoesNot()
    {
        var a = Roster();
        var b = Roster();
        var c = Roster();
        WeeklyConditionReroll.Reroll(a, new Xoshiro256Random(0x1111UL), F);
        WeeklyConditionReroll.Reroll(b, new Xoshiro256Random(0x1111UL), F);
        WeeklyConditionReroll.Reroll(c, new Xoshiro256Random(0x2222UL), F);
        Assert.Equal(Values(a), Values(b));
        Assert.NotEqual(Values(a), Values(c));
        Assert.NotEqual(Values(Roster()), Values(a));
    }

    [Fact]
    public void Reroll_KeepsWhatHappenedAfterTheWave()
    {
        // 今週すでに試合をして +0.1 上がっていた選手は、引き直したあとも「新しい波＋0.1」（上限の外は丸める）。
        var roster = new List<DevelopingPlayer> { Weekly(5, 0.2, sinceWave: 0.1) };
        var p = roster[0];
        var oldWave = p.ConditionAfterWave;
        WeeklyConditionReroll.Reroll(roster, new Xoshiro256Random(77UL), F);
        Assert.NotEqual(oldWave, p.ConditionAfterWave);
        Assert.Equal(MathUtil.Clamp(p.ConditionAfterWave + 0.1, -1.0, 1.0), p.ConditionValue, 9);
    }

    [Fact]
    public void Reroll_IsAnewDrawFromTheSameBeforeValue_NotAccumulating()
    {
        // 何度読み直しても、元は常に「前週の値」＝波は1回分だけ。ばらつきは1回分の σ（0.28）に収まる。
        var p = Weekly(9, 0.4);
        for (ulong salt = 1; salt <= 200; salt++)
        {
            WeeklyConditionReroll.Reroll(new[] { p }, new Xoshiro256Random(salt), F);
            Assert.Equal(0.4, p.ConditionBeforeWave);
            Assert.InRange(p.ConditionValue, -1.0, 1.0);
        }
        Assert.InRange(p.ConditionAfterWave, 0.4 * F.WeeklyPersistence - 6 * F.WeeklySigma, 0.4 * F.WeeklyPersistence + 6 * F.WeeklySigma);
    }

    [Fact]
    public void Reroll_SkipsPlayersWithoutARecord()
    {
        var p = new DevelopingPlayer { Id = 3, Name = "新入生", ConditionValue = 0.33 };
        WeeklyConditionReroll.Reroll(new[] { p }, new Xoshiro256Random(1UL), F);
        Assert.Equal(0.33, p.ConditionValue);
    }

    [Fact]
    public void Reroll_OfOnePlayer_DoesNotDependOnTheRestOfTheRoster()
    {
        var full = Roster();
        var alone = new List<DevelopingPlayer> { Weekly(7, (7 % 7 - 3) * 0.1) };
        WeeklyConditionReroll.Reroll(full, new Xoshiro256Random(5UL), F);
        WeeklyConditionReroll.Reroll(alone, new Xoshiro256Random(5UL), F);
        Assert.Equal(full[6].ConditionValue, alone[0].ConditionValue, 12);
    }

    [Fact]
    public void WaveRecord_Roundtrips_AndOldSavesReadAsNoRecord()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Roster[0].ConditionBeforeWave = 0.25;
        state.Roster[0].ConditionAfterWave = 0.31;
        state.Roster[1].ConditionBeforeWave = null;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(0.25, s.Roster[0].ConditionBeforeWave);
        Assert.Equal(0.31, s.Roster[0].ConditionAfterWave, 9);
        Assert.Null(s.Roster[1].ConditionBeforeWave);

        // キーが無い古いセーブ＝記録なし＝引き直さない。
        var stripped = System.Text.RegularExpressions.Regex.Replace(json, "\"condPrev\":[^,}]+,\"condWave\":[^,}]+,", "");
        Assert.DoesNotContain("condPrev", stripped);
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out err), err);
        Assert.All(old.Roster, p => Assert.Null(p.ConditionBeforeWave));
    }

    /// <summary>
    /// 塩の記録は往復する。「ロードしても同じ」を選べた頃のセーブ（rerollOnLoad のキーを持つ）もそのまま読める＝
    /// その設定は無視し、ほかのセーブと同じく読み直すたびに変わる（入／切の廃止・issue #2586）。
    /// </summary>
    [Fact]
    public void LoadSalt_Roundtrips_AndSavesWithTheOldSettingStillLoad()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LoadSalt = 0xFEEDFACECAFEBEEFUL;
        var json = SaveCodec.Serialize(state);
        Assert.DoesNotContain("rerollOnLoad", json);
        Assert.True(SaveCodec.TryDeserialize(json, out var back, out var err), err);
        Assert.Equal(0xFEEDFACECAFEBEEFUL, back.LoadSalt);

        var old = json.Replace("\"loadSalt\":", "\"rerollOnLoad\":false,\"loadSalt\":");
        Assert.Contains("rerollOnLoad", old);
        Assert.True(SaveCodec.TryDeserialize(old, out var loaded, out err), err);
        Assert.Equal(0xFEEDFACECAFEBEEFUL, loaded.LoadSalt);
    }
}
