using System;
using System.Collections.Concurrent;
using System.Threading;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Replay;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 裏試合フルシム結果をカード単位でメモ化するラッパ（#試合開始前ロード短縮・自県プレフェッチ用）。
/// 同一カード（先攻ID×後攻ID×ラウンド残数）は一度だけ内部 resolver で解き、以降はキャッシュを返す。
/// これにより「暇な時間に背景スレッドで先に解いて温めておき、試合開始時の <see cref="TournamentRunner"/> は
/// キャッシュ命中で即座に進む」プレフェッチが成立する（背景1球フルシムの約25秒/試合フリーズを暇時間へ移す）。
///
/// <para><b>決定論・整合性</b>: カードの結果は (先攻, 後攻, forked-rng, 台帳内容) だけで決まり、
/// forked-rng は base rng の純導出（<see cref="IRandomSource.Fork"/> は状態を進めない）。プレフェッチと本解決は
/// 同一 fork キー・同一台帳状態（そのラウンドの試合日以前の登板のみ）で呼ばれるため、どちらが先に計算しても
/// 同一結果になる。<see cref="Lazy{T}"/> で「一度だけ計算・一度だけ発行」を保証し、内部 resolver の副作用
/// （全国成績への畳み込み）も1カード1回に保つ。</para>
///
/// <para><b>温める（<see cref="Warm"/>）と記録する（<see cref="Resolve"/>）を分ける</b>（issue #2240）。
/// 先読みは <see cref="Warm"/> で計算だけし、ランナーがカードを記録するときの <see cref="Resolve"/> で初めて
/// 注目試合の再生データを受け口へ積む（内部 resolver が <see cref="IReplayDeferringResolver"/> のとき）。
/// 先のラウンドを先読みしても、まだ行われていない試合の再生データが台帳に現れない。</para>
///
/// <para><b>スレッド安全</b>: <see cref="ConcurrentDictionary{TKey,TValue}"/>＋<see cref="Lazy{T}"/>
/// （ExecutionAndPublication）で複数スレッドからの同時 Resolve を安全にデデュープする。呼び出し側
/// （Shell）はプレフェッチ完了を join してから本解決へ入る運用のため、実際に同時計算が起きるのは
/// 稀（プレイヤーが待たずに試合へ突入した場合のフォールバック）だが、その場合も結果は一意。</para>
/// </summary>
public sealed class MemoizingBackgroundResolver : IBackgroundMatchResolver
{
    private readonly IBackgroundMatchResolver _inner;
    private readonly ConcurrentDictionary<(int Away, int Home, int RoundsRemaining, int TieReplay, bool MercyRule), Lazy<Entry>> _cache = new();
    private int _computed;

    /// <summary>1カードの計算結果と、まだ積んでいない再生データ（積んだら <see cref="Published"/> が1）。</summary>
    private sealed class Entry
    {
        public readonly GameResult Result;
        public readonly MatchReplayRecord? Replay;
        public int Published;

        public Entry(GameResult result, MatchReplayRecord? replay)
        {
            Result = result;
            Replay = replay;
        }
    }

    public MemoizingBackgroundResolver(IBackgroundMatchResolver inner)
        => _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    /// <summary>内部 resolver で実際に解いた（キャッシュに当たらなかった）カードの累計。計測用（issue #2240）。</summary>
    public int ComputedCount => Volatile.Read(ref _computed);

    /// <summary>
    /// ランナーがカードを記録するときの解決。キャッシュに無ければ解き、まだ積んでいない再生データがあればここで積む
    /// （1カード1回）。
    /// </summary>
    public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
    {
        var entry = EntryFor(away, home, rng, context);
        if (entry.Replay is { } replay && _inner is IReplayDeferringResolver deferring
            && Interlocked.Exchange(ref entry.Published, 1) == 0)
            deferring.PublishReplay(replay);
        return entry.Result;
    }

    /// <summary>
    /// 先読み用の解決（issue #2240）。<see cref="Resolve"/> と同じ結果を返してキャッシュを温めるが、再生データは積まない
    /// （積むのはランナーが記録したときの <see cref="Resolve"/>）。
    /// </summary>
    public GameResult Warm(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
        => EntryFor(away, home, rng, context).Result;

    /// <summary>先読みの入口。メモ化 resolver なら <see cref="Warm"/>（再生データを積まない）、それ以外は普通に解く。</summary>
    internal static GameResult WarmOrResolve(
        IBackgroundMatchResolver resolver, School away, School home, IRandomSource rng, TournamentMatchContext? context)
        => resolver is MemoizingBackgroundResolver memo
            ? memo.Warm(away, home, rng, context)
            : resolver.Resolve(away, home, rng, context);

    private Entry EntryFor(School away, School home, IRandomSource rng, TournamentMatchContext? context)
    {
        // カードはトーナメント内で一意（同一2校はシングルエリミで最大1回対戦）。ラウンド残数も鍵に含めて明示。
        // 引き分け再試合（issue #253）は同一カードを別 rng で複数回解くため、再試合回（TieReplay）も鍵に含める
        // ＝これがないと初戦の引き分けがキャッシュから返り続け、再試合が永久に決着しない。TieReplay=0 は従来の鍵と等価。
        // コールドの有無も鍵に含める（issue #3433）＝先読みと本解決で食い違ったら、9回まで戦った結果を拾わずに解き直す。
        // ⚠ 鍵は試合の条件（試合日・台帳）を含まない＝条件が違っても黙って同じ結果を返す。先読みは必ず本解決と同じ条件で呼ぶ。
        var key = (away.Id, home.Id, context?.RoundsRemaining ?? 0, context?.TieReplay ?? 0, context?.MercyRule ?? false);
        var lazy = _cache.GetOrAdd(key, _ => new Lazy<Entry>(() =>
        {
            Interlocked.Increment(ref _computed);
            if (_inner is IReplayDeferringResolver deferring)
            {
                var result = deferring.ResolveDeferringReplay(away, home, rng, context, out var replay);
                return new Entry(result, replay);
            }
            return new Entry(_inner.Resolve(away, home, rng, context), null);
        }, LazyThreadSafetyMode.ExecutionAndPublication));
        return lazy.Value;
    }

    /// <summary>
    /// 温めた結果を全部捨てる（issue #2239）。先読みした後に全国のロスターが書き換わる節目（年度替わり・
    /// AI校の代替わり・節目成長）が来ると、温めた結果は古いロスターで解いたものになり、先読みしなかった場合
    /// （本解決の時点のロスターで解く）とずれる。捨てれば本解決がその時点のロスターで解き直す＝結果は先読み無しと一致する。
    ///
    /// <para>呼び出し規約: 背景の先読みが止まっている（Join 済み）ときに、ラウンドとラウンドの合間で呼ぶ。
    /// ランナーが記録済みのカードはもう引かれないので、捨てても結果は変わらない。まだ積んでいない再生データも一緒に
    /// 捨てる＝本解決が解き直したときに積む。</para>
    /// </summary>
    public void Clear() => _cache.Clear();
}
