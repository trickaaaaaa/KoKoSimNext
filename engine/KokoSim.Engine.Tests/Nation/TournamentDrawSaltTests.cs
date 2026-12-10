using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 抽選の塩（issue #2251）。大会前のセーブからやり直すと組み合わせが変わるよう、Shell がロードのたびに変わる値を
/// 抽選の列にだけ混ぜる。塩 0 は塩を入れる前と同じ表・同じ塩なら同じ表・塩は試合の列を変えない、を固定する。
/// </summary>
public sealed class TournamentDrawSaltTests
{
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();

    private static List<School> Field(int count)
    {
        var list = new List<School>(count);
        for (var i = 0; i < count; i++)
            list.Add(new School { Id = i == 0 ? -1 : 100 + i, Name = $"校{i}", PrefectureId = 0, Strength = 40 + (i * 7) % 30 });
        return list;
    }

    private static TournamentRunner NewRunner(List<School> field, ulong drawSalt, ulong seed = 42)
        => new(field, field[0], Coeff, new Xoshiro256Random(seed), Schedule, "テスト大会", drawSalt: drawSalt);

    /// <summary>抽選直後の表（1回戦の並び）。</summary>
    private static List<int?> InitialBracket(TournamentRunner r) => r.CaptureState().RoundEntrants[0]!;

    [Fact]
    public void ZeroSalt_IsSameBracketAsBeforeSaltExisted()
    {
        var field = Field(32);
        var withoutParam = new TournamentRunner(field, field[0], Coeff, new Xoshiro256Random(42), Schedule, "テスト大会");
        var expected = TournamentDraw.Arrange(field, new Xoshiro256Random(42).Fork(TournamentDraw.DrawStreamId))
            .Select(s => s?.Id).ToList();

        Assert.Equal(expected, InitialBracket(withoutParam));
        Assert.Equal(expected, InitialBracket(NewRunner(field, drawSalt: 0UL)));
    }

    [Fact]
    public void SameSalt_GivesSameBracket()
    {
        var field = Field(32);
        Assert.Equal(InitialBracket(NewRunner(field, 0xABCDEFUL)), InitialBracket(NewRunner(field, 0xABCDEFUL)));
    }

    [Fact]
    public void DifferentSalts_GiveDifferentBrackets()
    {
        var field = Field(32);
        var baseline = InitialBracket(NewRunner(field, 0UL));
        var brackets = new List<List<int?>> { baseline };
        foreach (var salt in new ulong[] { 1, 2, 3, 0x9E3779B97F4A7C15UL, ulong.MaxValue })
        {
            var b = InitialBracket(NewRunner(field, salt));
            // 32校で抽選されるのは28校＝同じ表になる確率は無視できる
            Assert.DoesNotContain(brackets, x => x.SequenceEqual(b));
            brackets.Add(b);
        }
    }

    [Fact]
    public void Salt_ChangesOnlyTheDraw_NotTheSeeds()
    {
        // シード校（上位）はブラケット対角の決まった位置に置かれる＝塩で動くのは抽選で配る残りの校だけ
        var field = Field(32);
        var seeds = TournamentDraw.SeedCountFor(field.Count);
        var top = SeedRanking.Order(field, null).Take(seeds).Select(s => (int?)s.Id).ToHashSet();
        var a = InitialBracket(NewRunner(field, 0UL));
        var b = InitialBracket(NewRunner(field, 12345UL));
        for (var slot = 0; slot < a.Count; slot++)
            if (top.Contains(a[slot])) Assert.Equal(a[slot], b[slot]);
    }

    [Fact]
    public void Salt_DoesNotChangeMatchStream_WhenTheBracketComesOutTheSame()
    {
        // 4校＝シード2校＋抽選2校で表は2通りしかない。塩 0 と同じ表を引いた塩を探し、試合の展開まで一致することを見る
        // （塩は抽選の列にだけ混ぜる＝試合の列は同じ。オーナー決定 2026-12-10「変わるのは組み合わせだけ」）。
        var field = Field(4);
        var baseRunner = NewRunner(field, 0UL);
        var baseBracket = InitialBracket(baseRunner);

        ulong? sameSalt = null;
        for (ulong salt = 1; salt < 64 && sameSalt is null; salt++)
            if (InitialBracket(NewRunner(field, salt)).SequenceEqual(baseBracket)) sameSalt = salt;
        Assert.NotNull(sameSalt);

        var salted = NewRunner(field, sameSalt!.Value);
        PlayToEnd(baseRunner);
        PlayToEnd(salted);
        Assert.Equal(Scores(baseRunner), Scores(salted));
    }

    [Fact]
    public void SaltedBracket_SurvivesSaveRoundTrip()
    {
        // 大会の途中のセーブは抽選済みの表を持つ＝ロード後に塩が変わっても（ロードのたびに新しい塩を引く）表は変わらない
        var field = Field(32);
        var r = NewRunner(field, 0x5A17UL);
        r.PlayNextPlayerMatch();
        var saved = r.CaptureState();
        var restored = TournamentRunner.FromSaved(saved, field, field[0], Coeff, Schedule);

        Assert.Equal(saved.RoundEntrants[0], restored.CaptureState().RoundEntrants[0]);
        Assert.Equal(saved.Current, restored.CaptureState().Current);
    }

    private static void PlayToEnd(TournamentRunner r)
    {
        while (!r.Finished) r.PlayNextPlayerMatch();
        r.DrainBracketResolution();
    }

    private static List<string> Scores(TournamentRunner r)
        => r.CaptureState().Cards
            .Select(c => $"{c.Round}/{c.Slot}:{c.TopWon}:{c.WinnerScore}-{c.LoserScore}")
            .ToList();
}
