using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 決定論ゲート（設計者Claude指示）。試合の流れが1ビットも変わらないことを保証する。
/// 代表カード7枚（avg/tactics/modern/pitch-tactics/messenger/dh-weather/varied）×50シードの GameResult ダイジェスト
/// （試合の流れと主な成績。<b>入っていない集計</b>は <see cref="GameResultDigest"/> の説明を見ること）を凍結ベースライン
/// determinism-baseline.txt と照合する。
/// 1シードでも不一致なら no-go（どのカード/シードが割れたかを列挙して失敗）。
/// ゲート通過後も回帰テストとして恒久保持する。
/// </summary>
public sealed class EngineDeterminismGateTests
{
    [Fact]
    public void GameResults_MatchFrozenBaseline()
    {
        var baseline = DeterminismBaseline.Load();
        var mismatches = new List<string>();
        var missing = new List<string>();
        var chec0 = 0;

        // 試合は並列に作る（共有キャッシュ。結果は同じ）。照合は決まった順に直列で行う。
        var keys = DeterminismCards.CardNames
            .SelectMany(card => DeterminismCards.Seeds().Select(seed => (card, seed))).ToList();
        System.Threading.Tasks.Parallel.ForEach(keys, k => DeterminismCards.RunShared(k.card, k.seed));

        foreach (var (card, seed) in keys)
        {
            var key = $"{card} {seed}";
            if (!baseline.TryGetValue(key, out var expected)) { missing.Add(key); continue; }

            var actual = GameResultDigest.Sha256Of(DeterminismCards.RunShared(card, seed));
            chec0++;
            if (actual != expected) mismatches.Add($"{key}: expected {expected} got {actual}");
        }

        Assert.True(missing.Count == 0, "ベースライン欠落: " + string.Join(", ", missing));
        Assert.True(mismatches.Count == 0,
            $"決定論ゲート不一致（{mismatches.Count}件・no-go）:\n" + string.Join("\n", mismatches));
        // 件数はカード×シードから決まる（regen-determinism-baseline.sh の行数検査と同じ根拠。issue #1232）
        var expectedCount = DeterminismCards.CardNames.Length * System.Linq.Enumerable.Count(DeterminismCards.Seeds());
        Assert.True(chec0 == expectedCount, $"検証件数が合わない（{chec0}／期待 {expectedCount}）");
        // 余分な行（消えたカード・範囲外のシード）も検出する
        Assert.True(baseline.Count == expectedCount,
            $"ベースラインに余分な行がある（{baseline.Count}行／期待 {expectedCount}行）");
    }
}
