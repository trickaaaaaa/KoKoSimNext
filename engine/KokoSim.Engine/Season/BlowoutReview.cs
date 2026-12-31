using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 大差で負けた試合の振り返り（「大敗からの学び」の中身・設計書04 §1.1b・issue #3571）。
///
/// <para><b>言うのは試合の記録で確かめられることだけ</b>（オーナー決定 2026-12-31「ちゃんと結果・事実に基づいていること」）。
/// 数を数えて（<see cref="Analyze"/>）、いちばん悪かった分野を決め、その数から文を作る。当てはまらない文は作らず null を返す
/// ＝会話のその行が消える。乱数は引かない。</para>
/// </summary>
public sealed record BlowoutReview
{
    public int OwnRuns { get; init; }
    public int OpponentRuns { get; init; }
    public int Innings { get; init; }
    public bool MercyEnded { get; init; }

    // ── 投手 ──
    public int HitsAllowed { get; init; }
    public int WalksAllowed { get; init; }          // 四球＋死球
    public int HomeRunsAllowed { get; init; }
    public int EarnedRuns { get; init; }
    /// <summary>いちばん点を取られた回（1始まり）と、その回の失点・打席の数・先頭打者の結果。</summary>
    public int WorstInning { get; init; }
    public int WorstInningRuns { get; init; }
    public int WorstInningBatters { get; init; }
    public PlateAppearanceResult? WorstInningLeadoff { get; init; }
    /// <summary>その回に、自分のチームが守備のタイムを取った数。</summary>
    public int WorstInningTimeouts { get; init; }
    /// <summary>点を取られた回の数。</summary>
    public int ScoredOnInnings { get; init; }

    // ── 打撃 ──
    public int Hits { get; init; }
    public int StrikeOuts { get; init; }
    public int CalledStrikeOuts { get; init; }
    /// <summary>まっすぐを空振りした三振の数。</summary>
    public int FastballSwingingStrikeOuts { get; init; }
    public int OwnInnings { get; init; }
    /// <summary>先頭打者が塁に出た回の数。</summary>
    public int LeadoffOnBaseInnings { get; init; }
    /// <summary>走者が二塁より先へ進んだ回の数。</summary>
    public int ScoringPositionInnings { get; init; }
    /// <summary>得点圏での打数と安打。</summary>
    public int ScoringPositionAtBats { get; init; }
    public int ScoringPositionHits { get; init; }

    // ── 守備・走塁 ──
    public int Errors { get; init; }
    /// <summary>打球の処理での失策の内訳。走塁中の悪送球などは入らないので、合計が <see cref="Errors"/> と合うときだけ文にする。</summary>
    public int ThrowErrors { get; init; }
    public int CatchErrors { get; init; }
    public int StolenBasesAllowed { get; init; }

    /// <summary>投手の責任ではない失点。</summary>
    public int UnearnedRuns => Math.Max(0, OpponentRuns - EarnedRuns);

    /// <summary>
    /// いちばん悪かった分野。1試合の平均的な点数（自分の得点・投手の責任の失点とも約5点、責任でない失点は約0.5点）から、
    /// どこがどれだけ離れているかで決める。同じなら投手 → 打撃 → 守備走塁。
    /// </summary>
    public CoachingArea Area
    {
        get
        {
            var pitching = EarnedRuns - UsualRuns;
            var batting = UsualRuns - OwnRuns;
            var defense = UnearnedRuns - UsualUnearnedRuns + 0.25 * StolenBasesAllowed;
            if (defense > pitching && defense > batting) return CoachingArea.Defense;
            return batting > pitching ? CoachingArea.Batting : CoachingArea.Pitching;
        }
    }

    private const double UsualRuns = 5.0, UsualUnearnedRuns = 0.5;

    /// <summary>打者が一巡した（9人以上に回った）。</summary>
    private const int BattedAround = 9;

    /// <summary>「大量点の回」と言う失点の下限。</summary>
    private const int BigInningRuns = 3;

    /// <summary>試合の記録を数える。<paramref name="managerIsAway"/>＝自校が先攻。</summary>
    public static BlowoutReview Analyze(GameResult r, bool managerIsAway)
    {
        bool Opponent(PlayLogEntry e) => e.IsTop != managerIsAway;   // 相手の攻撃（先攻が表）
        var allowed = managerIsAway ? r.HomeLineScore : r.AwayLineScore;
        var worst = -1;
        for (var i = 0; i < allowed.Count; i++) if (worst < 0 || allowed[i] > allowed[worst]) worst = i;
        var worstLog = r.Log.Where(e => Opponent(e) && e.Inning == worst + 1).ToList();
        var pitching = managerIsAway ? r.AwayPitching : r.HomePitching;
        var foes = managerIsAway ? r.HomeBatting : r.AwayBatting;
        var own = r.Log.Where(e => !Opponent(e)).ToList();
        var innings = own.GroupBy(e => e.Inning).ToList();
        var strikeOuts = own.Where(e => e.Result == PlateAppearanceResult.Strikeout).ToList();
        static PitchRecord? Last(PlayLogEntry e) => e.PitchLog is { Count: > 0 } p ? p[^1] : null;
        var risp = own.Where(e => (e.BaseSecondBefore || e.BaseThirdBefore) && IsAtBat(e)).ToList();
        var kinds = r.Log.Where(e => Opponent(e) && e.ErrorKind is not null).ToList();

        return new BlowoutReview
        {
            OwnRuns = managerIsAway ? r.AwayRuns : r.HomeRuns,
            OpponentRuns = managerIsAway ? r.HomeRuns : r.AwayRuns,
            Innings = r.InningsPlayed,
            MercyEnded = r.MercyEnded,
            HitsAllowed = pitching.Sum(p => p.Hits),
            WalksAllowed = pitching.Sum(p => p.Walks + p.HitBatters),
            HomeRunsAllowed = foes.Sum(b => b.HomeRuns),
            EarnedRuns = pitching.Sum(p => p.EarnedRuns),
            WorstInning = worst + 1,
            WorstInningRuns = worst < 0 ? 0 : allowed[worst],
            WorstInningBatters = worstLog.Count,
            WorstInningLeadoff = worstLog.Count > 0 ? worstLog[0].Result : null,
            WorstInningTimeouts = r.TimeoutLog.Count(t => !t.IsOffense && t.TeamIsAway == managerIsAway && t.Inning == worst + 1),
            ScoredOnInnings = allowed.Count(x => x > 0),
            Hits = managerIsAway ? r.AwayHits : r.HomeHits,
            StrikeOuts = strikeOuts.Count,
            CalledStrikeOuts = strikeOuts.Count(e => Last(e)?.Kind == PitchKind.CalledStrike),
            FastballSwingingStrikeOuts = strikeOuts.Count(e => Last(e) is { Kind: PitchKind.SwingingStrike, PitchType: PitchType.Fastball }),
            OwnInnings = innings.Count,
            LeadoffOnBaseInnings = innings.Count(g => OnBase(g.First())),
            ScoringPositionInnings = innings.Count(g => g.Any(e => e.BaseSecondBefore || e.BaseThirdBefore || e.BaseSecondAfter || e.BaseThirdAfter || e.RunsScored > 0)),
            ScoringPositionAtBats = risp.Count,
            ScoringPositionHits = risp.Count(e => e.Result.IsHit()),
            Errors = managerIsAway ? r.AwayErrors : r.HomeErrors,
            ThrowErrors = kinds.Count(e => e.ErrorKind == FieldingErrorKind.Throw),
            CatchErrors = kinds.Count(e => e.ErrorKind != FieldingErrorKind.Throw),
            StolenBasesAllowed = foes.Sum(b => b.StolenBases),
        };
    }

    private static bool OnBase(PlayLogEntry e)
        => e.BaseFirstAfter || e.BaseSecondAfter || e.BaseThirdAfter || e.Result == PlateAppearanceResult.HomeRun || e.RunsScored > 0;

    private static bool IsAtBat(PlayLogEntry e)
        => e.Result is not (PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch) && !e.IsSacFly && !e.IsSacBunt;

    // ───────── 文（会話の差し込み語。当てはまらなければ null＝その行を出さない） ─────────

    /// <summary>点数の言い方（「2−11」「0−10の5回コールド」）。</summary>
    public string ScoreText() => OwnRuns + "−" + OpponentRuns + (MercyEnded ? "の" + Innings + "回コールド" : "");

    /// <summary>1つめの報告: その分野の数。いつでも言える。</summary>
    public string Fact1() => Area switch
    {
        CoachingArea.Pitching => "打たれたヒットが" + HitsAllowed + "本" + (WalksAllowed > 0 ? "、四死球が" + Tsu(WalksAllowed) : "") + "です。"
            + (HomeRunsAllowed >= 2 ? "ホームランは" + HomeRunsAllowed + "本打たれました。" : ""),
        CoachingArea.Batting => (Hits == 0 ? "ヒットは1本も出ませんでした。三振は" : "ヒットは" + Hits + "本、三振は") + StrikeOuts + "個です。"
            + (CalledStrikeOuts >= 3 ? "そのうち" + Tsu(CalledStrikeOuts) + "は見逃しでした。" : ""),
        _ => (Errors > 0 ? "失策が" + Tsu(Errors) + "出ました。" : "") + OpponentRuns + "失点のうち、"
            + (EarnedRuns == 0 ? "投手の責任は1点もありません。" : EarnedRuns * 2 <= OpponentRuns ? "投手の責任は" + EarnedRuns + "点だけです。"
                : UnearnedRuns + "点は守りのミスから取られています。"),
    };

    /// <summary>「9つ」「10個」（10からは「つ」と言わない）。</summary>
    private static string Tsu(int n) => n < 10 ? n + "つ" : n + "個";

    /// <summary>2つめの報告: どこで崩れたか。言えることが無ければ null。</summary>
    public string? Fact2() => Area switch
    {
        CoachingArea.Pitching => PitchingFact2(),
        CoachingArea.Batting => BattingFact2(),
        _ => DefenseFact2(),
    };

    private string? PitchingFact2()
    {
        if (WorstInningRuns < BigInningRuns)
            return "大量点の回はありません。" + Innings + "回のうち、" + ScoredOnInnings + "回で点を取られています。";
        var start = WorstInningLeadoff switch
        {
            PlateAppearanceResult.Walk => "先頭を歩かせたところから始まって",
            PlateAppearanceResult.HitByPitch => "先頭への死球から始まって",
            PlateAppearanceResult.ReachedOnError => "先頭が失策で出たところから始まって",
            { } h when h.IsHit() => "先頭に打たれたところから始まって",
            _ => null,
        };
        var around = WorstInningBatters >= BattedAround;
        return "いちばん取られたのは" + WorstInning + "回の" + WorstInningRuns + "点です。"
            + (start != null && around ? start + "、打者が一巡しました。" : start != null ? start + "います。" : around ? "打者が一巡しました。" : "");
    }

    private string? BattingFact2()
    {
        if (OwnInnings >= 5 && LeadoffOnBaseInnings == 0) return "先頭打者が塁に出た回は、一度もありません。";
        if (ScoringPositionInnings == 0) return "ランナーが二塁まで進んだ回は、一度もありません。";
        if (ScoringPositionAtBats >= 3 && ScoringPositionHits == 0) return "得点圏では" + ScoringPositionAtBats + "打数ノーヒットでした。";
        if (ScoringPositionAtBats >= 5 && ScoringPositionHits * 5 <= ScoringPositionAtBats)
            return "得点圏では" + ScoringPositionAtBats + "打数" + ScoringPositionHits + "安打でした。";
        return ScoringPositionInnings <= 2 ? "ランナーが二塁まで進んだのは、" + ScoringPositionInnings + "イニングだけです。" : null;
    }

    private string? DefenseFact2()
    {
        if (StolenBasesAllowed >= 2) return "盗塁も" + Tsu(StolenBasesAllowed) + "決められています。";
        if (Errors < 2 || ThrowErrors + CatchErrors != Errors) return null;   // 内訳が全部は分からない
        if (CatchErrors == 0) return "失策は全部、送球です。";
        return ThrowErrors == 0 ? "失策は全部、捕るときに出ています。" : "失策は、送球が" + Tsu(ThrowErrors) + "、捕るときが" + Tsu(CatchErrors) + "です。";
    }

    /// <summary>選手の一言。裏付けのあることだけ。無ければ null。</summary>
    public string? Voice()
    {
        switch (Area)
        {
            case CoachingArea.Pitching:
                if (WorstInningRuns < BigInningRuns) return null;
                return WorstInningTimeouts == 0
                    ? WorstInning + "回は、タイムを取らないままでした。"
                    : WorstInning + "回は、タイムで集まったんですけど、止められませんでした。";
            case CoachingArea.Batting:
                if (FastballSwingingStrikeOuts >= 3) return "まっすぐを空振りして、" + FastballSwingingStrikeOuts + "人が三振しました。";
                if (CalledStrikeOuts >= 3) return "見逃しの三振は、手が出ませんでした。";
                return StrikeOuts <= 4 && Hits > 0 ? "三振は少なかったんです。でも、打ってもアウトばかりでした。" : null;
            default:
                if (Errors < 2) return null;
                return ThrowErrors >= 2 && ThrowErrors >= CatchErrors ? "投げた球が、それました。" : "捕れる打球でした。すみません。";
        }
    }
}
