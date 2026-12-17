using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>塁が動いた出来事の種類（自責点の数え直しが進塁の扱いを決めるのに使う）。</summary>
public enum EarnedRunEvent
{
    /// <summary>打席の外の走塁（盗塁・暴投）と、暴投の振り逃げ。失策でない進塁。</summary>
    Running,
    /// <summary>捕逸（振り逃げを含む）。無かったものとして数え直す。</summary>
    PassedBall,
    /// <summary>安打。</summary>
    Hit,
    /// <summary>外野手がファンブルした安打。安打の塁数ぶんだけ進んだことにする。</summary>
    FumbledHit,
    /// <summary>四球・死球。</summary>
    Walk,
    /// <summary>凡打・三振・バント。</summary>
    Out,
    /// <summary>失策出塁。打者はアウトだったものとし、走者は進まなかったことにする。</summary>
    Error,
}

/// <summary>
/// 半イニングの自責点（公認野球規則 9.16・issue #1934）。失策と捕逸が無かった回を、実際の回と並べて数え直す。
/// 走者ごとに「無かった場合の塁」を、回に「無かった場合のアウト」を持ち、3アウトになる前に本塁へ届いた得点だけを自責点にする
/// （後の安打で届けば、さかのぼって自責点になる）。どこまで進めたか決められないときは投手に有利に（進めなかったことに）する。
/// <para>回の途中から投げた投手は、その前に逃したアウトの恩恵を受けない（9.16(i)）＝投手ごとに数え直しを1つ持ち、
/// 得点はそれを負う投手の数え直しで決める。</para>
/// 乱数を使わない。試合の進行には触れない。
/// </summary>
public sealed class EarnedRunLedger
{
    private sealed class Runner
    {
        public Player Player = null!;
        /// <summary>実際の塁（1〜3）。本塁に還ったら 4、アウトなら 0。</summary>
        public int Real;
        /// <summary>失策・捕逸が無かった場合の塁。0＝もう塁にいない。</summary>
        public int Base;
        /// <summary>自責点にならない走者（タイブレークで置かれた・失策で出た・3アウトのはずの後に出た）。</summary>
        public bool Never;
        /// <summary>失策などで出た＝アウトを先に数えてある走者（実際にアウトになっても重ねて数えない）。</summary>
        public bool OutCounted;
        public Player? Owner;
    }

    private sealed class Track
    {
        public Player Pitcher = null!;
        public int Outs;
        public readonly List<Runner> Runners = new();
    }

    private readonly List<Track> _tracks = new();
    private readonly Func<Player, Player, bool> _same;
    private readonly Action<Player> _earned;

    /// <param name="same">2つの選手が同じ投手か（守備位置の書き換えで実体が変わっても同じとみなす）。</param>
    /// <param name="earned">その投手の自責点が1つ増えた。</param>
    public EarnedRunLedger(Func<Player, Player, bool> same, Action<Player> earned)
    {
        _same = same;
        _earned = earned;
    }

    /// <summary>投手がマウンドに立った（半回の頭と継投。すでに投げている投手なら何もしない）。いる走者は placed なら置かれた走者。</summary>
    public void Enter(Player pitcher, BaseState bases, int outs, bool placed = false)
    {
        if (_tracks.Any(t => _same(t.Pitcher, pitcher))) return;
        var track = new Track { Pitcher = pitcher, Outs = outs };
        foreach (var (p, b) in Occupied(bases))
            track.Runners.Add(new Runner { Player = p, Real = b, Base = b, Never = placed });
        _tracks.Add(track);
    }

    /// <summary>代走。</summary>
    public void Replace(Player from, Player to)
    {
        foreach (var t in _tracks)
            foreach (var r in t.Runners)
                if (r.Real is > 0 and < 4 && r.Player.Equals(from)) r.Player = to;
    }

    /// <summary>
    /// 塁の状態が変わった後に呼ぶ。実際の塁との差から、誰が進み・還り・アウトになったかを読む。
    /// </summary>
    /// <param name="batter">打席が決着したときの打者（打席の外の出来事は null）。</param>
    /// <param name="hitBases">安打の塁数（安打でなければ 0）。</param>
    /// <param name="after">出来事の後の塁。</param>
    /// <param name="scorers">得点として数えた走者（打者を含む）。</param>
    /// <param name="ownerOf">その得点を負う投手。</param>
    /// <param name="battersOuts">打者のアウト（振り逃げ・野選で残ったら 0）。</param>
    /// <param name="withoutErrorBase">悪送球が無かった場合の塁（issue #2360）。ここに載った走者（打者を含む）は、数え直しでこの塁より
    /// 先へ進めない＝悪送球で進んだぶん・還ったぶんは自責点にしない（後の安打で届けば自責点になる）。null＝悪送球なし。</param>
    public void Apply(EarnedRunEvent kind, Player? batter, int hitBases, BaseState after,
        IReadOnlyList<Player> scorers, Func<Player, Player> ownerOf, int battersOuts = 0,
        IReadOnlyDictionary<Player, int>? withoutErrorBase = null)
    {
        var now = Occupied(after).ToList();
        foreach (var t in _tracks) Apply(t, kind, batter, hitBases, now, scorers, ownerOf, battersOuts, withoutErrorBase);
    }

    private void Apply(Track t, EarnedRunEvent kind, Player? batter, int hitBases, List<(Player Player, int Base)> now,
        IReadOnlyList<Player> scorers, Func<Player, Player> ownerOf, int battersOuts,
        IReadOnlyDictionary<Player, int>? withoutErrorBase)
    {
        var outs = 0;
        var retiredUncountedOut = false;   // 先にアウトを数えてある走者が、この出来事で実際にアウトになった
        var moves = new List<(Runner R, int From)>();
        foreach (var r in t.Runners)
        {
            if (r.Real is 0 or 4) { if (r.Base > 0) moves.Add((r, 0)); continue; }
            var from = r.Real;
            var at = now.FindIndex(x => x.Player.Equals(r.Player));
            if (at >= 0) r.Real = now[at].Base;
            else if (scorers.Any(x => x.Equals(r.Player))) { r.Real = 4; r.Owner = ownerOf(r.Player); }
            else
            {
                r.Real = 0;
                r.Base = 0;
                if (r.OutCounted) retiredUncountedOut = true; else outs++;
                continue;
            }
            moves.Add((r, from));
        }

        // 打者
        Runner? reached = null;
        var batterBase = batter is null ? 0 : now.Where(x => x.Player.Equals(batter)).Select(x => x.Base).FirstOrDefault();
        var batterScored = batter is not null && batterBase == 0 && scorers.Any(x => x.Equals(batter));
        if (batterBase > 0 || batterScored)
        {
            reached = new Runner { Player = batter!, Real = batterScored ? 4 : batterBase, Owner = batterScored ? ownerOf(batter!) : null };
            // 失策・捕逸で出た打者と、失策の走者を封殺する間に残った打者は、無かった回ではアウト。
            if (kind is EarnedRunEvent.Error or EarnedRunEvent.PassedBall || (kind == EarnedRunEvent.Out && battersOuts == 0 && retiredUncountedOut))
            {
                reached.Never = reached.OutCounted = true;
                outs++;
            }
            else
            {
                reached.Base = reached.Real;
                if (kind == EarnedRunEvent.FumbledHit) reached.Base = Math.Min(reached.Real, hitBases);
                if (withoutErrorBase is not null && withoutErrorBase.TryGetValue(batter!, out var batterCap))
                    reached.Base = Math.Min(reached.Base, batterCap);
            }
        }
        else outs += battersOuts;

        // 凡打・失策はアウトが先（3アウト目と同時の得点は無い）。安打の走塁死は進塁が先。
        var outsFirst = kind is EarnedRunEvent.Out or EarnedRunEvent.Error or EarnedRunEvent.PassedBall;
        if (outsFirst) CountOuts(t, outs);
        if (t.Outs < 3)
        {
            if (kind is not (EarnedRunEvent.Error or EarnedRunEvent.PassedBall)) Advance(kind, hitBases, moves, withoutErrorBase);
        }
        else if (reached is not null)
        {
            reached.Never = true;
            reached.Base = 0;
        }
        if (reached is not null) t.Runners.Add(reached);
        Settle(t);
        if (!outsFirst) CountOuts(t, outs);
    }

    private static void Advance(EarnedRunEvent kind, int hitBases, List<(Runner R, int From)> moves,
        IReadOnlyDictionary<Player, int>? withoutErrorBase = null)
    {
        // 四死球で押し出される塁（無かった回の塁で数える）。
        var forced = 0;
        while (forced < 3 && moves.Any(m => m.R.Base == forced + 1)) forced++;
        foreach (var (r, from) in moves)
        {
            if (r.Base is 0 or 4) continue;
            var least = kind switch
            {
                EarnedRunEvent.Hit or EarnedRunEvent.FumbledHit => Math.Min(4, r.Base + hitBases),
                EarnedRunEvent.Walk when r.Base <= forced => r.Base + 1,
                _ => r.Base,
            };
            // 実際と同じ塁にいた走者は、失策の絡まない進塁をそのまま認める。
            var same = kind != EarnedRunEvent.FumbledHit && from > 0 && r.Base == from ? r.Real : 0;
            // 失策が無くて、実際より先へ進むことは無い。
            r.Base = Math.Min(r.Real, Math.Max(least, same));
            // 悪送球で進んだ走者は、悪送球が無かった場合の塁より先へ進めない（issue #2360）。
            if (withoutErrorBase is not null && withoutErrorBase.TryGetValue(r.Player, out var cap))
                r.Base = Math.Min(r.Base, Math.Max(cap, 0));
        }
    }

    /// <summary>本塁に届いた走者のうち、実際にも還ったものを自責点にする。</summary>
    private void Settle(Track t)
    {
        foreach (var r in t.Runners)
        {
            if (r.Base < 4) continue;
            r.Base = 0;
            if (!r.Never && r.Owner is { } owner && _same(owner, t.Pitcher)) _earned(owner);
        }
    }

    private static void CountOuts(Track t, int outs)
    {
        t.Outs += outs;
        if (t.Outs < 3) return;
        foreach (var r in t.Runners) { r.Base = 0; r.Never = true; }
    }

    private static IEnumerable<(Player Player, int Base)> Occupied(BaseState b)
    {
        if (b.First is { } r1) yield return (r1, 1);
        if (b.Second is { } r2) yield return (r2, 2);
        if (b.Third is { } r3) yield return (r3, 3);
    }
}
