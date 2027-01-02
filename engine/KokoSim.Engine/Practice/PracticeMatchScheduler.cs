using System;
using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;

namespace KokoSim.Engine.Practice;

/// <summary>申込が通らなかった理由。<see cref="PracticeMatchRejection.None"/> は成立を表す。</summary>
public enum PracticeMatchRejection
{
    None,
    /// <summary>今週の練習試合は上限まで消化済み（<see cref="PracticeMatchCoefficients.MatchesPerWeek"/>）。</summary>
    WeekFull,
    /// <summary>資金不足（費用に足りない）。</summary>
    InsufficientFunds,
    /// <summary>相手校に断られた（名声/ティア差）。</summary>
    Declined,
}

/// <summary>
/// 練習試合1件の結果。<paramref name="Detail"/> は成立時のみ非 null。
/// </summary>
public sealed record PracticeMatchOutcome(
    bool Played, PracticeMatchRejection Rejection, double AcceptChance, PlayerMatchDetail? Detail);

/// <summary>
/// 申込の可否＋受諾判定だけの結果（<see cref="PracticeMatchScheduler.TryAccept"/>, issue #269）。
/// <paramref name="Accepted"/> が真なら「この申込は成立する」＝スタメン設定へ進んでよい。副作用は無い。
/// </summary>
public sealed record PracticeMatchAcceptance(
    bool Accepted, PracticeMatchRejection Rejection, double AcceptChance);

/// <summary>
/// ライブ観戦で始めた練習試合1件（issue #269）。<paramref name="Live"/> は成立時のみ非 null。
/// </summary>
public sealed record PracticeMatchLiveOutcome(
    bool Started, PracticeMatchRejection Rejection, double AcceptChance, PlayerMatchLive? Live);

/// <summary>
/// 練習試合の実行経路（設計書03 §週ターン③ 週末アクション）。
/// 週1回制約・資金・受諾判定をエンジン側で表現し（UIガードに頼らない）、成立時だけ
/// <see cref="IPlayerMatchResolver"/> で詳細シムを回す。成績の畳み込みと実戦成長の適用は
/// 呼び出し側（Shell）が <see cref="PracticeMatchOutcome.Detail"/> を使って行う。
/// 乱数はシード付き <see cref="IRandomSource"/> のみ（不変条件#2）。
/// </summary>
public sealed class PracticeMatchScheduler
{
    private readonly PracticeMatchCoefficients _c;

    public PracticeMatchScheduler(PracticeMatchCoefficients coefficients) => _c = coefficients;

    /// <summary>最後に練習試合を消化した週（絶対週番号。未消化は null）。</summary>
    public int? LastPlayedWeek { get; private set; }

    private int _playedInLastWeek;

    /// <summary>その週に消化した練習試合の数。</summary>
    public int PlayedIn(int week) => LastPlayedWeek == week ? _playedInLastWeek : 0;

    /// <summary>その週にまだ行える練習試合の数。</summary>
    public int RemainingIn(int week) => Math.Max(0, _c.MatchesPerWeek - PlayedIn(week));

    private void CountPlayed(int week)
    {
        _playedInLastWeek = PlayedIn(week) + 1;
        LastPlayedWeek = week;
    }

    /// <summary>
    /// セーブから戻す（週の試合数の判定が保存→読込で消えないように。未消化は null）。
    /// <paramref name="playedInWeek"/>＝その週に消化した数（週に1回だった頃のセーブは1）。
    /// </summary>
    public void Restore(int? lastPlayedWeek, int playedInWeek = 1)
    {
        LastPlayedWeek = lastPlayedWeek;
        _playedInLastWeek = lastPlayedWeek is null ? 0 : Math.Max(1, playedInWeek);
        _refused.Clear();
    }

    private readonly HashSet<int> _refused = new();
    private int _refusedWeek;

    /// <summary>
    /// 今週この学校に断られたことを控える。同じ週・同じ相手の受諾判定は何度引いても同じ結果になるので、
    /// 画面はその週のあいだ申し込めなくする（2026-12-30 オーナー決定）。セーブには載せない
    /// ＝読み直した後にもう一度申し込んでも、また断られて同じ状態へ戻る。
    /// </summary>
    public void MarkRefused(int opponentId, int week)
    {
        if (_refusedWeek != week) _refused.Clear();
        _refusedWeek = week;
        _refused.Add(opponentId);
    }

    /// <summary>今週この学校に断られているか（<see cref="MarkRefused"/>）。</summary>
    public bool WasRefused(int opponentId, int week) => _refusedWeek == week && _refused.Contains(opponentId);

    /// <summary>費用[万円]。</summary>
    public double Cost => _c.Cost;

    /// <summary>
    /// 申込可否の事前判定（相手校に依存しない条件だけ）。UI のボタン活性はこれを引く。
    /// <paramref name="week"/> は年を跨いでも単調増加する絶対週番号を渡すこと。
    /// </summary>
    public PracticeMatchRejection CanRequest(Manager manager, int week)
    {
        if (RemainingIn(week) == 0) return PracticeMatchRejection.WeekFull;
        if (manager.Funds < _c.Cost) return PracticeMatchRejection.InsufficientFunds;
        return PracticeMatchRejection.None;
    }

    /// <summary>
    /// 受諾確率（表示用）。格の差は、渡された <paramref name="managerTier"/>／<paramref name="opponentTier"/>（画面に出しているランク）で決める。
    /// 省略したら学校に付いた <see cref="School.Tier"/>（#3094: 画面のランクと食い違うので UI は必ず渡す）。
    /// </summary>
    public double AcceptChance(Manager manager, School managerSchool, School opponent,
        Tier? managerTier = null, Tier? opponentTier = null)
        => PracticeMatchModel.AcceptChance(managerTier ?? managerSchool.Tier, opponentTier ?? opponent.Tier, manager.Fame, _c);

    /// <summary>
    /// 練習試合を申し込む。断られた場合は費用も週枠も消費しない。成立した場合のみ
    /// 資金を <see cref="PracticeMatchCoefficients.Cost"/> だけ減らし、今週の枠を消費する。
    /// </summary>
    public PracticeMatchOutcome Request(
        Manager manager, School managerSchool, School opponent, int week,
        IPlayerMatchResolver resolver, IRandomSource rng, Tier? managerTier = null, Tier? opponentTier = null)
    {
        var rejection = Judge(manager, managerSchool, opponent, week, rng, out var chance, managerTier, opponentTier);
        if (rejection != PracticeMatchRejection.None)
            return new PracticeMatchOutcome(false, rejection, chance, null);

        // 練習試合は大会ラウンドの概念がない＝コールドゲームは常にOFF（設計書05 §1.3, Q18は大会限定）。
        var detail = resolver.Resolve(managerSchool, opponent, rng.Fork(StreamIdOf(PlayedIn(week))), mercyRuleEnabled: false);
        manager.Funds -= _c.Cost;
        CountPlayed(week);
        return new PracticeMatchOutcome(true, PracticeMatchRejection.None, chance, detail);
    }

    /// <summary>
    /// 申込の可否＋受諾判定の唯一の入口（<see cref="Request"/>／<see cref="TryAccept"/>／<see cref="BeginRequest"/> 共通）。
    /// 可否で弾くときは乱数を引かず、通ったときだけ受諾判定で <b>1回</b> 引く（<see cref="MatchRngAfterAcceptance"/> もこの約束の一部）。
    /// </summary>
    private PracticeMatchRejection Judge(
        Manager manager, School managerSchool, School opponent, int week, IRandomSource rng, out double chance,
        Tier? managerTier = null, Tier? opponentTier = null)
    {
        var blocked = CanRequest(manager, week);
        chance = AcceptChance(manager, managerSchool, opponent, managerTier, opponentTier);
        if (blocked != PracticeMatchRejection.None) return blocked;
        return PracticeMatchModel.Accepts(chance, rng) ? PracticeMatchRejection.None : PracticeMatchRejection.Declined;
    }

    /// <summary>受諾判定の後に試合へ渡す rng の Fork 番号（<see cref="Request"/>／<see cref="BeginRequest"/> 共通）。</summary>
    private const ulong MatchStreamId = 0x9159_2AC5UL;

    /// <summary>
    /// その週の何試合目か（0始まり）で Fork 番号を分ける（issue #3662）。種は相手校と週だけで決まるので、分けないと
    /// 同じ週に同じ学校と2回戦ったときに同じ試合になる。1試合目は今までと同じ番号。
    /// 受諾判定は番号を分けない＝「同じ週・同じ相手の返事は何度申し込んでも同じ」を2試合目でも守る。
    /// </summary>
    private static ulong StreamIdOf(int gameInWeek) => MatchStreamId + (ulong)gameInWeek * 0x9E37_79B9_7F4A_7C15UL;

    /// <summary>
    /// 受諾された練習試合で <see cref="IPlayerMatchResolver"/> に渡される試合 rng を、試合を始めずに作る
    /// （試合開始前の画面の天気・気温の先読み用）。<see cref="BeginRequest"/> と同じく受諾判定で1回引いてから Fork する
    /// ＝<b>同じ種で作り直した</b> <paramref name="rng"/> を渡せば、実際の試合に渡る rng と同じ列になる。
    /// <paramref name="rng"/> は消費する（呼び出し側は使い捨ての複製を渡す）。
    /// <paramref name="gameInWeek"/>＝その週の何試合目か（始める前の <see cref="PlayedIn"/>）。
    /// </summary>
    public static IRandomSource MatchRngAfterAcceptance(IRandomSource rng, int gameInWeek)
    {
        PracticeMatchModel.Accepts(1.0, rng); // 受諾判定の「1回引く」＝Judge と同じ約束（結果は捨てる）
        return rng.Fork(StreamIdOf(gameInWeek));
    }

    /// <summary>
    /// 申込の可否＋受諾判定だけを行う（issue #269）。<b>副作用なし</b>＝費用も週枠も動かさず試合も作らない。
    /// 乱数の消費は <see cref="Request"/>／<see cref="BeginRequest"/> と同じ「受諾判定で1回」なので、
    /// 同じ種から作った <paramref name="rng"/> を渡せば必ず同じ受諾結果になる。
    /// UI はこれで「申し込む」を判定し、成立したときだけスタメン設定画面へ進む。
    /// </summary>
    public PracticeMatchAcceptance TryAccept(
        Manager manager, School managerSchool, School opponent, int week, IRandomSource rng,
        Tier? managerTier = null, Tier? opponentTier = null)
    {
        var rejection = Judge(manager, managerSchool, opponent, week, rng, out var chance, managerTier, opponentTier);
        return new PracticeMatchAcceptance(rejection == PracticeMatchRejection.None, rejection, chance);
    }

    /// <summary>
    /// 練習試合をライブ観戦で始める（issue #269）。<see cref="Request"/> の一括消化版と<b>乱数の消費順が同一</b>
    /// （受諾判定で1回 → 試合は <c>rng.Fork(0x9159_2AC5UL)</c>）なので、返した進行体を最後まで進めた
    /// ボックススコアは同じシードの <see cref="Request"/> の結果と一致する＝観戦しても一括消化しても同じ試合になる。
    /// 費用と今週の枠は<b>ここで確定</b>する（申込成立＝費用発生。途中で閉じても消費済み扱い）。
    /// 断られた場合・週枠消化済み・資金不足では何も消費しない。
    /// 練習試合は大会ラウンドの概念がない＝コールドゲームは常にOFF（設計書05 §1.3）。
    /// <para>
    /// スタメン設定を挟むフローでは <see cref="TryAccept"/> で成立を確かめてから、
    /// <b>同じ種で作り直した</b> <paramref name="rng"/> を渡して呼ぶこと（受諾判定を同じ順で再消費して Fork を揃える）。
    /// </para>
    /// </summary>
    public PracticeMatchLiveOutcome BeginRequest(
        Manager manager, School managerSchool, School opponent, int week,
        IPlayerMatchResolver resolver, IRandomSource rng, Tier? managerTier = null, Tier? opponentTier = null)
    {
        var rejection = Judge(manager, managerSchool, opponent, week, rng, out var chance, managerTier, opponentTier);
        if (rejection != PracticeMatchRejection.None)
            return new PracticeMatchLiveOutcome(false, rejection, chance, null);

        var live = resolver.BeginLive(managerSchool, opponent, rng.Fork(StreamIdOf(PlayedIn(week))), mercyRuleEnabled: false);
        manager.Funds -= _c.Cost;
        CountPlayed(week);
        return new PracticeMatchLiveOutcome(true, PracticeMatchRejection.None, chance, live);
    }
}
