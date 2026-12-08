using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 全員50のチーム同士・タイムライン付きの実試合（シード1〜<see cref="MaxGames"/>）を、テスト全体で1回だけ作って共有する
/// （issue #2174 案4）。以前は犠飛・一塁の先着・絵と判定・取り損ねたフライの追い方・フェンスの跳ね返りの各テストが、
/// 同じチーム・同じ設定・同じシードの試合をそれぞれ最初から回し直していた。
///
/// <para>試合はシードごとに独立して作り、使う分（先頭の n 試合）だけ並列に作る。並びはシード順に固定してあるので、
/// テストが見る中身は回し直していた頃と同じ。共有した記録は<b>読むだけ</b>にすること（書き換えると他のテストが汚れる）。</para>
/// </summary>
internal static class AllFiftyTimelineGames
{
    /// <summary>共有する試合数の上限（PictureVsVerdictTests の400）。</summary>
    public const int MaxGames = 400;

    private static readonly Lazy<IReadOnlyList<PlayLogEntry>>[] BySeed =
        Enumerable.Range(1, MaxGames)
            .Select(seed => new Lazy<IReadOnlyList<PlayLogEntry>>(() => Play((ulong)seed)))
            .ToArray();

    /// <summary>シード1〜<paramref name="games"/> の試合の打席の記録（シード順）。まだ作っていない試合は並列に作る。</summary>
    public static IReadOnlyList<PlayLogEntry>[] Games(int games)
    {
        if (games < 1 || games > MaxGames)
            throw new ArgumentOutOfRangeException(nameof(games), $"1〜{MaxGames}（上限を上げるときは MaxGames を）");
        var logs = new IReadOnlyList<PlayLogEntry>[games];
        Parallel.For(0, games, i => logs[i] = BySeed[i].Value);
        return logs;
    }

    /// <summary>シード1〜<paramref name="games"/> の試合の打席の記録をシード順に並べたもの。</summary>
    public static IEnumerable<PlayLogEntry> Plays(int games) => Games(games).SelectMany(l => l);

    private static IReadOnlyList<PlayLogEntry> Play(ulong seed)
        => GameEngine.Play(BuildTeam("A"), BuildTeam("H"),
            new GameContext { CaptureTimelines = true }, new Xoshiro256Random(seed)).Log;

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Team BuildTeam(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = new[]
            {
                Pos(FieldPosition.Pitcher) with { Name = name + "R", Pitching = PitcherAttributes.LeagueAverage },
            },
        };
    }
}
