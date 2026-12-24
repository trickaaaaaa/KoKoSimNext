using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 地区ブロック分割（設計書05 §1.5 group_split / CHANGELOG 27-28）。
/// 各ブロックへ地理割 or 抽選で振り分け、ブロック内で子ステージ（knockout/round_robin）を実行し、
/// 上位が次ステージへ進む。敗者復活（loser_bracket）は各ブロックで代表決定戦を追加する。決定論。
/// 注: 敗者復活は現在どの県のデータも使っていない（兵庫も #2550 で外した）。純パーサ（実ゲーム経路）は読まないので、
/// 県に足すと2経路がずれる＝足すならパーサ側も揃えること（全県テスト GroupSplit_AdvanceTotal_MatchesParserRule_ForEveryPrefecture が見張る）。
/// </summary>
public static class GroupSplit
{
    /// <summary>ブロック分割を実行し、全ブロックの進出校を返す。districtOf は geographic 割当用。</summary>
    /// <param name="seedRank">
    /// 地区の中をさらにブロックへ分けるリーグ戦（<see cref="ChildStage.IsBlockLeague"/>・issue #772）の
    /// シード分散に使う夏の順位（<see cref="BlockDraw.Split"/>）。null＝全校抽選。
    /// </param>
    public static IReadOnlyList<School> Run(
        IReadOnlyList<School> entrants, StageFormat stage, NationCoefficients coeff, IRandomSource rng,
        System.Func<School, int?>? districtOf = null, TournamentRecorder? recorder = null,
        System.Func<School, int?>? seedRank = null)
    {
        var groupCount = stage.Groups ?? 1;
        var groups = SplitIntoGroups(entrants, groupCount, stage.Grouping, districtOf, rng);
        var advanceOf = stage.AdvanceTotal is { } total
            ? DistrictAdvance.Allocate(total, groups.Select(g => g.Count).ToList())
            : Enumerable.Repeat(stage.AdvancePerGroup ?? 1, groups.Count).ToArray();
        var loserAdvance = stage.LoserBracket is { Enabled: true } lb ? lb.Advance ?? 1 : 0;

        var advancers = new List<School>();
        for (var gi = 0; gi < groups.Count; gi++)
        {
            var group = groups[gi];
            var advancePerGroup = advanceOf[gi];
            if (group.Count == 0 || advancePerGroup <= 0) continue;
            var childType = stage.Child?.Type ?? StageType.Knockout;
            if (stage.Child is { IsBlockLeague: true } child)
            {
                // 地区の中を少数校ブロックに分けて総当たり（神奈川・issue #772）。対話経路（BlockLeagueRunner）と同じ
                // 組み方・同じ順位規則。ブロック抽選は Fork した専用ストリーム（本流の消費順は各ブロックの試合だけ）
                var perBlock = child.Advance ?? advancePerGroup;
                foreach (var block in BlockDraw.Split(group, child.TeamsPerGroup!.Value, seedRank, rng.Fork(BlockDraw.DrawStreamId)))
                {
                    var standings = RoundRobin.Run(block, coeff, rng, recorder);
                    advancers.AddRange(standings.Take(perBlock).Select(s => s.School));
                }
            }
            else if (childType == StageType.RoundRobin)
            {
                var standings = RoundRobin.Run(group, coeff, rng, recorder);
                advancers.AddRange(standings.Take(advancePerGroup).Select(s => s.School));
            }
            else
            {
                var result = Knockout.Run(group, coeff, rng, thirdPlaceMatch: false, recorder);
                advancers.AddRange(result.Top(advancePerGroup));
                // 敗者復活: 進出できなかった中から代表決定戦（設計書05 §1.5。使う県は今は無い・コード内で組んだ形式のテストだけが通す）。
                if (loserAdvance > 0)
                {
                    var revived = result.Placement.Skip(advancePerGroup).ToList();
                    if (revived.Count > 0)
                    {
                        var loserBracket = Knockout.Run(revived, coeff, rng, thirdPlaceMatch: false, recorder);
                        advancers.AddRange(loserBracket.Top(loserAdvance));
                    }
                }
            }
        }
        return advancers;
    }

    private static List<List<School>> SplitIntoGroups(
        IReadOnlyList<School> entrants, int groupCount, GroupingMode grouping,
        System.Func<School, int?>? districtOf, IRandomSource rng)
    {
        var groups = new List<List<School>>(groupCount);
        for (var g = 0; g < groupCount; g++) groups.Add(new List<School>());

        if (grouping == GroupingMode.Geographic && districtOf is not null)
        {
            // 地理固定割: 学校の県内地区でブロックへ。地区未設定・範囲外は Id で均等割へフォールバック。
            for (var i = 0; i < entrants.Count; i++)
            {
                var d = districtOf(entrants[i]);
                var g = d is { } di && di >= 0 && di < groupCount ? di : entrants[i].Id % groupCount;
                groups[g].Add(entrants[i]);
            }
        }
        else
        {
            // 抽選制: 決定論シャッフル後にスネークで均等割（強さ偏りを避ける）。
            var shuffled = Shuffle(entrants, rng);
            for (var i = 0; i < shuffled.Count; i++)
            {
                var cycle = i / groupCount;
                var pos = i % groupCount;
                var g = cycle % 2 == 0 ? pos : groupCount - 1 - pos;
                groups[g].Add(shuffled[i]);
            }
        }
        return groups;
    }

    private static List<School> Shuffle(IReadOnlyList<School> src, IRandomSource rng)
    {
        var list = src.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.NextInt(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}
