using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

// 試合中の怪我・足つりの状態（設計書03 §3.5・設計書09 §6・issue #3305）。
public sealed partial class TeamState
{
    /// <summary>1人ぶんの体の状態。能力の写しは毎回「元気なときの選手」から作り直す（重ねて丸めない）。</summary>
    private sealed class Ailment
    {
        public required Player Healthy;
        public double InjuryFactor = 1.0;
        public double CrampFactor = 1.0;
        public int Cramps;
        /// <summary>続けられない（強制交代の対象）。</summary>
        public bool MustLeave;
        /// <summary>出せる控えがいなくて、痛みを押して残っている。</summary>
        public bool PlaysThrough;
        public MatchAilmentKind Reason;
        public InjuryDraw? Draw;
        /// <summary>怪我の記録（<see cref="GameProgress.Injuries"/>）の添字。足つりは −1。</summary>
        public int InjuryIndex = -1;
        /// <summary>その打席の打者だったか（塁にいれば「打者走者」）。</summary>
        public bool WasBatter;
    }

    private readonly Dictionary<Player, Ailment> _ailments = new();

    // 試合に入った回（足つりの「出場イニング」用）。スタメンは載らない＝1回から。
    private readonly Dictionary<Player, int> _enteredInning = new();
    private int _clockInning = 1;

    /// <summary>いまの回を知らせる（途中出場の選手の出場イニングを数えるため。往復の規則の <see cref="NoteInning"/> とは別）。</summary>
    internal void NoteClock(int inning) => _clockInning = inning;

    /// <summary>控えから出す（名簿から外し、入った回を控える）。控えにいなければ false。</summary>
    private bool LeaveBench(Player sub)
    {
        if (!_reserves.Remove(sub)) return false;
        _enteredInning[KeyOf(sub)] = _clockInning;
        return true;
    }

    /// <summary>この選手が何イニング目の出場か（スタメンなら今の回）。</summary>
    internal int InningsPlayed(Player p, int inning)
        => Math.Max(1, inning - (_enteredInning.TryGetValue(KeyOf(p), out var from) ? from : 1) + 1);

    /// <summary>いま試合に出ているか（打順にいるか、マウンドにいる）。</summary>
    internal bool IsPlayingNow(Player p)
        => IndexOf(p) >= 0 || (IsSamePerson(p, CurrentPitcher) && !IsRetired(CurrentPitcher));

    /// <summary>打順スロット（0始まり。打順外なら −1）。守備位置や能力を書き換えた実体でも本人の枠を返す。</summary>
    internal int SlotOf(Player p) => IndexOf(p);

    /// <summary>この試合で足がつった回数。</summary>
    public int CrampCountOf(Player p) => _ailments.TryGetValue(KeyOf(p), out var a) ? a.Cramps : 0;

    /// <summary>この試合の怪我・足つりで、続けられない状態か（痛みを押して残っている選手は含まない）。</summary>
    public bool MustLeave(Player p) => _ailments.TryGetValue(KeyOf(p), out var a) && a.MustLeave && !a.PlaysThrough;

    /// <summary>
    /// いま出ている選手のうち、続けられないので代えなければならない選手（打順の順→投手。いなければ null）。
    /// 状態から毎回導出する＝交代すれば自然に外れる（リセットの処理を持たない）。
    /// </summary>
    public Player? NextToLeave()
    {
        if (_ailments.Count == 0) return null;
        foreach (var p in _lineup) if (MustLeave(p)) return p;
        return MustLeave(CurrentPitcher) && !IsRetired(CurrentPitcher) ? CurrentPitcher : null;
    }

    internal (MatchAilmentKind Reason, InjuryDraw? Draw, int InjuryIndex, bool WasBatter, int Cramps) AilmentOf(Player p)
        => _ailments.TryGetValue(KeyOf(p), out var a) ? (a.Reason, a.Draw, a.InjuryIndex, a.WasBatter, a.Cramps) : default;

    /// <summary>軽い怪我: 試合に残り、全能力が下がる。戻り値＝能力を落とした後の実体。</summary>
    internal Player Hobble(Player p, double factor)
    {
        var a = AilmentFor(p);
        a.InjuryFactor = Math.Min(a.InjuryFactor, factor);
        return Rebuild(p, a);
    }

    /// <summary>足がつった: 走力と球速が下がる。戻り値＝落とした後の実体と、この試合で何回目か。</summary>
    internal (Player Player, int Count) AddCramp(Player p, double factor)
    {
        var a = AilmentFor(p);
        a.Cramps++;
        a.CrampFactor *= factor;
        return (Rebuild(p, a), a.Cramps);
    }

    /// <summary>続けられない印を付ける（能力はまだ動かさない。残ることになったら <see cref="PlayThrough"/>）。</summary>
    internal void MarkMustLeave(Player p, MatchAilmentKind reason, InjuryDraw? draw, int injuryIndex, bool wasBatter)
    {
        var a = AilmentFor(p);
        a.MustLeave = true;
        a.Reason = reason;
        a.Draw = draw;
        a.InjuryIndex = injuryIndex;
        a.WasBatter = wasBatter;
    }

    /// <summary>出せる控えがいないので、痛みを押して残る。怪我なら <paramref name="injuryFactor"/> で全能力が大きく下がる。</summary>
    internal Player PlayThrough(Player p, double injuryFactor)
    {
        var a = AilmentFor(p);
        a.PlaysThrough = true;
        if (a.Reason == MatchAilmentKind.Injury) a.InjuryFactor = Math.Min(a.InjuryFactor, injuryFactor);
        return Rebuild(p, a);
    }

    private Ailment AilmentFor(Player p)
    {
        var key = KeyOf(p);
        if (!_ailments.TryGetValue(key, out var a)) _ailments[key] = a = new Ailment { Healthy = p };
        return a;
    }

    /// <summary>打順とマウンドの実体を、能力を落とした写しへ差し替える（本人の帰属キーは変わらない）。戻り値＝新しい実体。</summary>
    private Player Rebuild(Player p, Ailment a)
    {
        var key = KeyOf(p);
        Player Of(Player current)
        {
            var h = a.Healthy.Position == current.Position ? a.Healthy : a.Healthy.AtPosition(current.Position);
            return Rekey(current, MatchFitness.Cramp(MatchFitness.Weaken(h, a.InjuryFactor, _abilityDelta), a.CrampFactor, _abilityDelta));
        }
        var mound = CurrentPitcher;
        Player? made = null;
        for (var i = 0; i < _lineup.Length; i++)
        {
            if (!KeyOf(_lineup[i]).Equals(key)) continue;
            var next = Of(_lineup[i]);
            if (ReferenceEquals(_lineup[i], mound)) CurrentPitcher = next;   // 非DHの投手は打順の実体と同じもの
            _lineup[i] = next;
            made = next;
        }
        if (KeyOf(mound).Equals(key) && ReferenceEquals(CurrentPitcher, mound))
        {
            CurrentPitcher = Of(mound);
            made ??= CurrentPitcher;
        }
        return made ?? p;
    }

    /// <summary>
    /// 続けられない選手を控え <paramref name="sub"/> に代える（強制交代の単一の実行口）。塁にいれば代走、マウンドにいれば継投、
    /// それ以外は打順の枠ごと入れ替える（守備位置を引き継ぐ。DH は DH のまま）。投手兼DHは2つの役を持つので、片方ずつ
    /// 2回に分けて呼ぶ（1回目の後も <see cref="NextToLeave"/> が同じ選手を返す）。塁の参照の差し替えは呼び出し側。
    /// </summary>
    /// <param name="inserted">実際に入った実体。</param>
    /// <param name="relieved">継投として入ったか（継投の記録を積むため）。</param>
    internal bool ReplaceForced(Player outgoing, Player sub, bool onBase, out Player? inserted, out bool relieved)
    {
        inserted = null;
        relieved = false;
        var slot = IndexOf(outgoing);
        if (!onBase && IsSamePerson(outgoing, CurrentPitcher) && !IsRetired(CurrentPitcher))
        {
            if (!ChangePitcherTo(sub)) return false;
            inserted = CurrentPitcher;
            return relieved = true;
        }
        if (slot < 0) return false;
        var kind = onBase ? BoxEntry.PinchRun : IsSwappableDefenseSlot(slot) ? BoxEntry.DefensiveSub : BoxEntry.PinchHit;
        if (!SubstituteAtSlot(slot, sub, kind)) return false;
        inserted = _lineup[slot];
        return true;
    }
}
