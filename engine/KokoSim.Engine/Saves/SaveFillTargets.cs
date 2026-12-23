using System.Collections.Generic;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 読み込み時に、旧セーブの育成選手へ足りない値を埋めるときの「誰に・どの乱数の鍵で」（issue #2492）。
/// 隠し能力（<see cref="HiddenTraitSaveFill"/>）・投げ方の癖（<see cref="DeliveryQuirkSaveMigration"/>）・
/// 投手センス（<see cref="PitcherSenseSaveMigration"/>）が同じ回り方をするので、ここに1つだけ置く。
///
/// <para>鍵は選手ごとに重ならないこと。選手ID を使えるのは部員だけ＝入部予定者とスカウト候補は、入部して初めて
/// 採番されるので ID が全員 0（同じ鍵だと、その学年の全員がまったく同じ値になる）。入部予定者は並びの番号、
/// 候補は <see cref="ScoutCandidate.Index"/> を使う。どちらもセーブに載る＝同じセーブは何度読んでも同じ値（不変条件#2）。</para>
/// </summary>
internal static class SaveFillTargets
{
    private const ulong Roster = 0UL, Incoming = 1UL, Scouting = 2UL;   // 番号が重なりうるので区分を混ぜる

    public static IEnumerable<(DevelopingPlayer Player, ulong Key)> OwnPlayers(SaveState s)
    {
        foreach (var p in s.Roster) yield return (p, Key(Roster, p.Id));
        if (s.Incoming is { } inc)
            for (var i = 0; i < inc.Players.Count; i++) yield return (inc.Players[i], Key(Incoming, i));
        if (s.Scouting is { } sc)
            foreach (var c in sc.Candidates) yield return (c.Player, Key(Scouting, c.Index));
    }

    private static ulong Key(ulong group, int number) => (group << 40) ^ (uint)number;
}
