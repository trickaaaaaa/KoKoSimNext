using System;
using System.Collections.Generic;
using System.Threading;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 自校の山に関係しない裏カードを、次のラウンド以降の分まで先に解いてメモ化 resolver を温める先読み（issue #2240）。
/// 自校が負けた後の「他校の試合結果を集計しています」で解く試合を、自校の試合の前後（対戦カードの画面・結果の画面）へ
/// 前倒しする。敗退後に残るのは、各ラウンドで自校の山から勝ち上がった校が出るカードだけになる。
///
/// <para><b>結果が変わらない理由</b>: 裏カード1試合の結果は (先攻, 後攻, Fork した乱数, 試合日, 温存の塩, 台帳のうち
/// 両校の登板) で決まる。乱数・試合日・塩は樹形図の位置だけで決まり、自校の結果に左右されない。台帳から読むのは
/// 両校のキーの「試合日より前」の登板だけで、それは両校がそれまでに戦った試合（＝カードの下にぶら下がる山）だけで決まる。
/// そこで<b>自校が居る山を丸ごと除き</b>、台帳は<b>先読み専用の写し</b>（作った時点の台帳＋先読みで解いた試合）を使う。
/// 本物の台帳はメインスレッドが書き換えるので読まない。呼び方（Fork の鍵・試合日・塩・引き分け再試合の繰り返し）は
/// <see cref="TournamentRunner"/> の本解決と同じにする（メモの鍵は条件の違いに気づかない）。</para>
///
/// <para><b>作るのはメインスレッド</b>（<see cref="TournamentRunner.CreateLookahead"/>。樹形図・台帳の写し・乱数の Fork を
/// その場で取る）。<b>回すのは背景スレッド</b>でよい（<see cref="StepRound"/>）。ランナーの状態には一切触れない＝
/// メインスレッドがその間に大会を進めても、本解決と先読みが同じカードに来たらメモ（Lazy）が1回だけ解く。
/// 再生データは積まない（<see cref="MemoizingBackgroundResolver.Warm"/>）＝ランナーがカードを記録したときに積む。</para>
///
/// <para>3位決定戦は解かない（自校が残っている間は、片方の準決勝が必ず自校の山）。自校が準決勝で負けて3位決定戦を
/// 待っている間は、決勝が自校の山の外になるので決勝を解く。</para>
/// </summary>
public sealed class BracketLookahead
{
    internal enum CardKind
    {
        /// <summary>自校の山（勝者が自校の結果で決まる）。解かない。</summary>
        Blocked,
        /// <summary>両側とも空き（不戦勝の穴どうし）。</summary>
        Empty,
        /// <summary>上側だけ学校が入る（不戦勝＝上側が勝ち上がる）。</summary>
        PassTop,
        /// <summary>下側だけ学校が入る（不戦勝＝下側が勝ち上がる）。</summary>
        PassBottom,
        /// <summary>両側に学校が入る裏カード＝解く。</summary>
        Game,
    }

    /// <summary>1カードの計画。<see cref="Rngs"/> は引き分け再試合の回ごとの Fork 済み乱数（本解決と同じ鍵）。</summary>
    internal sealed record CardPlan(CardKind Kind, int MatchDay = 0, IRandomSource[]? Rngs = null);

    /// <summary>1ラウンドの計画（カードの添字＝樹形図のスロット）。</summary>
    internal sealed record RoundPlan(int RoundsRemaining, CardPlan[] Cards, bool MercyRule);

    private readonly MemoizingBackgroundResolver _resolver;
    private readonly int _managerId;
    private readonly TournamentPitchLedger _ledger;
    private readonly ulong _aceRestSalt;
    private readonly IReadOnlyList<RoundPlan> _rounds;
    private School?[] _cur;
    private int _round;
    private int _resolved;
    // カードごとに解き終えたか（途中でやめたラウンドをやり直しても二重に数えない）。
    private readonly int[][] _cardDone;

    internal BracketLookahead(
        MemoizingBackgroundResolver resolver, School?[] current, int managerId, TournamentPitchLedger ledgerCopy,
        ulong aceRestSalt, IReadOnlyList<RoundPlan> rounds)
    {
        _resolver = resolver;
        _cur = current;
        _managerId = managerId;
        _ledger = ledgerCopy;
        _aceRestSalt = aceRestSalt;
        _rounds = rounds;
        _cardDone = new int[rounds.Count][];
        for (var i = 0; i < rounds.Count; i++) _cardDone[i] = new int[rounds[i].Cards.Length];
        foreach (var r in rounds)
            foreach (var c in r.Cards)
                if (c.Kind == CardKind.Game) PlannedCards++;
    }

    /// <summary>先読みで解く予定の裏カードの数（作った時点の現ラウンドから、自校の山の外のすべて）。</summary>
    public int PlannedCards { get; }

    /// <summary>解き終えた（キャッシュに入った）カードの数。背景スレッドから増える。</summary>
    public int ResolvedCards => Volatile.Read(ref _resolved);

    /// <summary>計画したラウンドを全部解き終えたか。</summary>
    public bool Completed => _round >= _rounds.Count;

    /// <summary>
    /// 1ラウンドぶん解く（ラウンドの中は <paramref name="maxParallelism"/> 本で並列。ラウンドどうしは前の勝者を待つので順に）。
    /// まだ続きがあれば true。<paramref name="mayContinue"/> はカードを1つ解く前に呼ぶ（背景スレッドから・待たずにすぐ返すこと）。
    /// false を返すとそのラウンドを途中でやめる＝記録は捨ててラウンドを進めない（解き終えたカードはキャッシュに残る）。
    /// もう一度呼べば同じラウンドからやり直す（解き終えたカードはキャッシュに当たる）。呼ばなければそこで終わり。
    /// どの並列度・どの刻みで回しても、温める結果は本解決と同じ。同じ先読みを2本のスレッドから同時に回さないこと。
    /// </summary>
    public bool StepRound(int maxParallelism = 1, Func<bool>? mayContinue = null)
    {
        if (Completed) return false;
        var plan = _rounds[_round];
        var done = _cardDone[_round];
        var cur = _cur;

        var games = new List<int>();
        for (var i = 0; i < plan.Cards.Length; i++)
            if (plan.Cards[i].Kind == CardKind.Game) games.Add(i);

        var winners = new School?[plan.Cards.Length];
        var played = new List<GameResult>?[plan.Cards.Length];
        var stop = 0;
        PrefetchRunner.Run(games, i =>
        {
            if (Volatile.Read(ref stop) != 0) return;
            if (mayContinue is not null && !mayContinue()) { Interlocked.Exchange(ref stop, 1); return; }
            var card = plan.Cards[i];
            var a = cur[2 * i]!;
            var b = cur[2 * i + 1]!;
            var games1 = new List<GameResult>(1);
            TournamentPitchLedger? replayLedger = null;
            // 本解決（TournamentRunner.ResolveBackgroundCardCore）と同じ決着・同じ Fork・同じ試合の条件。台帳だけ写し。
            var (_, awayWon, _) = TournamentRunner.DecideByReplay(a, b, attempt =>
            {
                // 引き分け再試合は初戦の翌日の扱いで台帳を引く（TournamentMatchContext.LedgerDay）＝本解決は初戦の球数を積んでから
                // 再試合を解く。共有の写し（_ledger）はラウンドの間は読むだけなので、このカード専用の写しに前の試合を積んで渡す
                // （issue #3255 で裏カードが引き分けたとき、先読みだけ再試合の投手の疲れが軽く、結果が食い違った）。
                var ledger = _ledger;
                if (attempt > 0)
                {
                    if (replayLedger is null)
                    {
                        replayLedger = new TournamentPitchLedger();
                        replayLedger.RestoreState(_ledger.CaptureState());
                    }
                    replayLedger.RecordGame(games1[attempt - 1], a.Id, b.Id, card.MatchDay, _managerId);
                    ledger = replayLedger;
                }
                var context = new TournamentMatchContext(
                    plan.RoundsRemaining, card.MatchDay, ledger, attempt, _aceRestSalt, MercyRule: plan.MercyRule);
                var g = _resolver.Warm(a, b, card.Rngs![attempt], context);
                games1.Add(g);
                return g;
            });
            winners[i] = awayWon ? a : b;
            played[i] = games1;
            if (Interlocked.Exchange(ref done[i], 1) == 0) Interlocked.Increment(ref _resolved);
        }, maxParallelism);

        if (stop != 0) return true;   // 途中でやめた＝このラウンドは進めない（やり直せる）

        // ラウンドを解き終えてから写しの台帳へ積む（並列に解いている間は誰も書かない＝読みだけ）。カードの順に積む。
        // 同じラウンドの試合どうしは別の学校で、読むのは「試合日より前」なので、積む順は結果に効かない。
        var next = new School?[plan.Cards.Length];
        for (var i = 0; i < plan.Cards.Length; i++)
        {
            var card = plan.Cards[i];
            switch (card.Kind)
            {
                case CardKind.Game:
                    foreach (var g in played[i]!)
                        _ledger.RecordGame(g, cur[2 * i]!.Id, cur[2 * i + 1]!.Id, card.MatchDay, _managerId);
                    next[i] = winners[i];
                    break;
                case CardKind.PassTop:
                    next[i] = cur[2 * i];
                    break;
                case CardKind.PassBottom:
                    next[i] = cur[2 * i + 1];
                    break;
            }
        }
        _cur = next;
        _round++;
        return _round < _rounds.Count;
    }

    /// <summary>最後まで解く（テスト・CLI 向け）。</summary>
    public void RunToEnd(int maxParallelism = 1)
    {
        while (StepRound(maxParallelism)) { }
    }
}
