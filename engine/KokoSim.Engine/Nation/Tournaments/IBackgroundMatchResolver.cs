using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Replay;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 裏試合（自校が関与しない全試合）を1球単位フルエンジンで解決する継ぎ目（設計書05 §1.4 / #43）。
/// 集計モデル（<see cref="Nation.AggregateMatch"/>）を廃し、全4000校の試合を同一エンジンで解いて
/// ボックススコアを全国通算成績へ積む。TournamentRunner に注入する（null なら従来の集計モデル）。
/// 渡される rng は本流から Fork 済みの隔離ストリーム＝本流の消費に影響しない（背景試合の決定論を保つ）。
/// </summary>
public interface IBackgroundMatchResolver
{
    /// <summary>
    /// away（先攻）と home（後攻）の1試合をフルシムで解決し、結果を返す（成績畳み込みは実装側）。
    /// <paramref name="context"/> は大会進行コンテキスト（エース温存判断, issue #42。既定 null＝常時エース先発）。
    /// </summary>
    GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null);
}

/// <summary>
/// 注目試合の再生データ（issue #1580）を積むのを、試合を<b>計算した時</b>でなく<b>ランナーが記録した時</b>へ遅らせられる
/// resolver（issue #2240）。<see cref="MemoizingBackgroundResolver"/> が先読み（まだ行われていない先のラウンドのカード）で
/// 計算した試合の再生データを、そのカードを大会が実際に消化するまで台帳へ出さないために使う＝先の試合の結果が早く見えない。
/// 結果・乱数には触れない（決定論不変）。
/// </summary>
public interface IReplayDeferringResolver
{
    /// <summary>
    /// <see cref="IBackgroundMatchResolver.Resolve"/> と同じ試合を解く。再生データを残す試合なら積まずに
    /// <paramref name="replay"/> へ返す（残さない試合は null）。積むのは呼び元が <see cref="PublishReplay"/> で。
    /// </summary>
    GameResult ResolveDeferringReplay(
        School away, School home, IRandomSource rng, TournamentMatchContext? context, out MatchReplayRecord? replay);

    /// <summary><see cref="ResolveDeferringReplay"/> が返した再生データを受け口へ積む。背景スレッドから呼ばれうる。</summary>
    void PublishReplay(MatchReplayRecord replay);
}
