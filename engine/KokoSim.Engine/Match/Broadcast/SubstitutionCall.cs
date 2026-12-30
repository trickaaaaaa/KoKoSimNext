using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Match.Broadcast;

/// <summary>交代の場内放送の種類（言葉が違うものだけを分ける）。</summary>
public enum SubstitutionCallKind
{
    /// <summary>投手交代。前の投手が下がるときも、別の守備位置に残るときも同じ言葉。</summary>
    Pitcher,
    /// <summary>投手に出した代打が退いて、新しい投手が入る。</summary>
    PitcherAfterPinchHit,
    /// <summary>投手に出した代走が退いて、新しい投手が入る。</summary>
    PitcherAfterPinchRun,
    /// <summary>代打。</summary>
    PinchHit,
}

/// <summary>
/// 交代の場内放送1つぶん（ウグイス嬢・issue #3513・オーナー決定 2026-12-30）。
/// 「ピッチャー、田中くんにかわりまして、鈴木くん。」「バッター、田中くんにかわりまして、鈴木くん。」
/// 「代打いたしました、田中くんにかわりまして、ピッチャー、鈴木くん。」。
/// 代走・守備交代・DH解除は放送しない（画面の交代テロップだけ）。
/// </summary>
/// <param name="Out">最初に呼ぶ選手（代わられる側）。</param>
/// <param name="In">入る選手。</param>
public sealed record SubstitutionCall(SubstitutionCallKind Kind, SubstitutionPlayer Out, SubstitutionPlayer In)
{
    /// <summary>「代打いたしました、」の部品名。</summary>
    public const string AfterPinchHitClip = "sub_ph";
    /// <summary>「代走いたしました、」の部品名。</summary>
    public const string AfterPinchRunClip = "sub_pr";

    /// <summary>「田中くんにかわりまして、」の部品名（苗字ごとに1本。番号の付け方は <see cref="PaAnnouncement.SurnameClip"/> と同じ）。</summary>
    public static string ReplacedClip(string surname) => "kaw_" + PaAnnouncement.Fnv1a32(surname).ToString("x8");

    /// <summary>鳴らす部品の並び。</summary>
    public IReadOnlyList<string> Clips
    {
        get
        {
            var o = ReplacedClip(PlayerNameGenerator.Surname(Out.Name));
            var i = PaAnnouncement.SurnameClip(PlayerNameGenerator.Surname(In.Name));
            var pitcher = PaAnnouncement.PositionClip(Field.FieldPosition.Pitcher);
            return Kind switch
            {
                SubstitutionCallKind.PinchHit => new[] { PaAnnouncement.BatterClip, o, i },
                SubstitutionCallKind.PitcherAfterPinchHit => new[] { AfterPinchHitClip, o, pitcher, i },
                SubstitutionCallKind.PitcherAfterPinchRun => new[] { AfterPinchRunClip, o, pitcher, i },
                _ => new[] { pitcher, o, i },
            };
        }
    }

    /// <summary>読み上げる文面（確認・ログ用。部品の並びと同じ規則）。</summary>
    public string Text
    {
        get
        {
            var o = PlayerNameGenerator.Surname(Out.Name) + "くんにかわりまして、";
            var i = PlayerNameGenerator.Surname(In.Name) + "くん。";
            return Kind switch
            {
                SubstitutionCallKind.PinchHit => "バッター、" + o + i,
                SubstitutionCallKind.PitcherAfterPinchHit => "代打いたしました、" + o + "ピッチャー、" + i,
                SubstitutionCallKind.PitcherAfterPinchRun => "代走いたしました、" + o + "ピッチャー、" + i,
                _ => "ピッチャー、" + o + i,
            };
        }
    }

    /// <summary>
    /// 交代の記録 <paramref name="log"/> の <paramref name="from"/> 件目から後（＝同じ間合いに積まれた分）で、そのチームが放送する交代。
    /// 同じ間合いに続けて代わったときは、はじめに退いた選手と最後に入った選手で1回だけ言う。
    /// </summary>
    public static IReadOnlyList<SubstitutionCall> Of(IReadOnlyList<SubstitutionEvent> log, int from, bool teamIsAway)
    {
        var calls = new List<SubstitutionCall>();
        if (PitcherCall(log, from, teamIsAway) is { } p) calls.Add(p);

        // 代打は打順ごとに1回（同じ打順の代打の代打は、まとめて1回）。
        var hitters = new List<(int Order, SubstitutionPlayer Out, SubstitutionPlayer In)>();
        for (var i = from; i < log.Count; i++)
        {
            if (log[i].TeamIsAway != teamIsAway) continue;
            foreach (var e in log[i].Entries)
            {
                if (e.Kind != SubstitutionEntryKind.PinchHit || e.Out is not { } gone) continue;
                var at = hitters.FindIndex(h => h.Order == e.Order);
                if (at < 0) hitters.Add((e.Order, gone, e.In)); else hitters[at] = (e.Order, hitters[at].Out, e.In);
            }
        }
        foreach (var h in hitters) calls.Add(new SubstitutionCall(SubstitutionCallKind.PinchHit, h.Out, h.In));
        calls.RemoveAll(c => PlayerNameGenerator.Surname(c.Out.Name).Length == 0 || PlayerNameGenerator.Surname(c.In.Name).Length == 0);
        return calls;
    }

    private static SubstitutionCall? PitcherCall(IReadOnlyList<SubstitutionEvent> log, int from, bool teamIsAway)
    {
        SubstitutionPlayer? before = null, now = null;
        var last = -1;
        for (var i = from; i < log.Count; i++)
        {
            if (log[i].TeamIsAway != teamIsAway || log[i].PitcherIn is not { } next) continue;
            before ??= log[i].PitcherOut;
            now = next;
            last = i;
        }
        if (before is null || now is null || before == now) return null;   // 代わっていない・元の投手へ戻った

        // 投手に出した代打は、次の守りの頭でいったん「今の投手」になる。1人も投げ切らないうちに代わったなら、
        // 本当に投げていた投手までさかのぼる（その代打の選手は投げていない）。
        var pitched = before;
        for (var i = 0; i < from; i++)
            if (log[i].TeamIsAway == teamIsAway && log[i].PitcherIn == before && log[i].PlateAppearance == log[last].PlateAppearance && log[i].PitcherOut is { } earlier)
                pitched = earlier;

        // 投げていた投手に出した代打（代走）を、交代の記録からたどる。代打のあとに代走が出ていれば、最後に出ていた選手。
        SubstitutionPlayer? stand = null;
        var kind = SubstitutionCallKind.Pitcher;
        var left = false;   // その選手が、新しい投手と入れ替わりで退いたか
        for (var i = 0; i <= last; i++)
        {
            if (log[i].TeamIsAway != teamIsAway) continue;
            foreach (var e in log[i].Entries)
            {
                if (e.Out is null) continue;
                if (i >= from && stand is not null && e.Kind == SubstitutionEntryKind.Relief && e.Out == stand) left = true;
                if (e.Out != (stand ?? pitched)) continue;
                if (e.Kind == SubstitutionEntryKind.PinchHit) (stand, kind) = (e.In, SubstitutionCallKind.PitcherAfterPinchHit);
                else if (e.Kind == SubstitutionEntryKind.PinchRun) (stand, kind) = (e.In, SubstitutionCallKind.PitcherAfterPinchRun);
            }
        }
        // 守備に残る・そのまま投手に就くときは、ふつうの投手交代の言葉。
        return left ? new SubstitutionCall(kind, stand!, now) : new SubstitutionCall(SubstitutionCallKind.Pitcher, before, now);
    }
}
