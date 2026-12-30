using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>今日のMVPに選ばれた1人と、その活躍の中身（設計書02 §5.3c・issue #1745）。</summary>
public sealed record MatchMvpPick(
    int PlayerId, string Name, double Score, double BattingScore, double PitchingScore,
    BattingLine? Batting, PitchingLine? Pitching, bool CompleteGame, bool Shutout,
    bool BattingActive, bool PitchingActive)
{
    /// <summary>打席の場面でいちばん大きいもの（活躍の一文に入れる・issue #2353）。無ければ null。</summary>
    public MatchMvpScene? BattingScene { get; init; }
    /// <summary>救援の締め（最終回のリードを守り切った救援投手・issue #2353）。無ければ null。</summary>
    public MatchMvpScene? PitchingScene { get; init; }
}

/// <summary>試合を決めた場面の種類（issue #2353）。並びは活躍の一文に選ぶ優先の逆順（大きいほど優先）。</summary>
public enum MatchMvpSceneKind { Tying, Comeback, Opening, WinningHit, ComebackWinningHit, WalkOff, Closer }

/// <summary>場面1つ。<paramref name="Inning"/> は回、<paramref name="Bottom"/> は裏か。</summary>
public sealed record MatchMvpScene(MatchMvpSceneKind Kind, int Inning, bool Bottom);

/// <summary>ご褒美が実際に動かしたもの。打撃（ミート/パワー）・投球（制球/キレ/スタミナ）・調子。</summary>
public sealed record MatchMvpReward(bool Batting, bool Pitching, bool Condition);

public sealed record MatchMvpResult(MatchMvpPick Pick, MatchMvpReward Reward);

/// <summary>
/// 今日のMVP（設計書02 §5.3c・issue #1745）。公式戦に勝った試合の自校の出場選手から、いちばん活躍した1人を選び、
/// 活躍した分野の経験値（成功体験ボーナスの <see cref="TrainingCoefficients.MvpRewardMult"/> 倍・同じ経路・同じ大会の格の倍率）と
/// 調子一段アップを与える。選び方は点数式（<see cref="Score"/>）で、同点は打点→投球回→打順→選手Idの順。
/// 乱数も時刻も使わない＝同じ試合なら同じMVP（不変条件#2）。試合結果（判定）には触れない。
/// </summary>
public static class MatchMvp
{
    /// <summary>その試合の最初の得点で追いつかれずに勝った決勝打を「先制打」と言うのは、この回まで（7回以降は「決勝打」・issue #2366）。</summary>
    public const int OpeningMaxInning = 6;

    /// <summary>MVPを選ぶだけ（成長は動かさない）。自校が勝っていない・点数が正の選手がいない・ロスターに載る選手がいないなら null。</summary>
    public static MatchMvpPick? Choose(
        GameResult detail, bool managerIsAway, IReadOnlyList<DevelopingPlayer> roster, TrainingCoefficients c)
    {
        var managerWon = managerIsAway ? !detail.HomeWon && !detail.Tied : detail.HomeWon;
        if (!managerWon) return null;

        var batting = managerIsAway ? detail.AwayBatting : detail.HomeBatting;
        var pitching = managerIsAway ? detail.AwayPitching : detail.HomePitching;
        var opponentRuns = managerIsAway ? detail.HomeRuns : detail.AwayRuns;

        var byId = new Dictionary<int, DevelopingPlayer>(roster.Count);
        foreach (var dp in roster) byId[dp.Id] = dp;

        var cands = new Dictionary<int, Candidate>();
        foreach (var line in batting)
        {
            if (line.SourceId is not { } id || !byId.ContainsKey(id)) continue;
            var cand = cands.TryGetValue(id, out var x) ? x : cands[id] = new Candidate(id);
            cand.Batting = line;
            cand.BattingScore = BattingScore(line, c);
            cand.Order = line.Order;
        }
        var scenes = Scenes(detail, managerIsAway, c);
        foreach (var (id, bonus, scene) in scenes.Batting)
        {
            if (!cands.TryGetValue(id, out var cand) || cand.Batting == null) continue;
            cand.BattingScore += bonus;
            if (cand.BattingScene == null || scene.Kind > cand.BattingScene.Kind) cand.BattingScene = scene;
        }
        var completeGame = pitching.Count == 1;
        foreach (var line in pitching)
        {
            if (line.SourceId is not { } id || !byId.ContainsKey(id)) continue;
            var cand = cands.TryGetValue(id, out var x) ? x : cands[id] = new Candidate(id);
            var isComplete = completeGame && line.Outs > 0;
            cand.Pitching = line;
            cand.CompleteGame = isComplete;
            cand.Shutout = isComplete && opponentRuns == 0;
            cand.PitchingScore = PitchingScore(line, cand.CompleteGame, cand.Shutout, c);
            if (scenes.Closer is { } closer && closer.Id == id)
            {
                cand.PitchingScore += c.MvpCloser;
                cand.PitchingScene = closer.Scene;
            }
        }

        Candidate? best = null;
        foreach (var cand in cands.Values)
        {
            if (cand.Score <= 0.0) continue;
            if (best == null || Better(cand, best)) best = cand;
        }
        if (best == null) return null;

        // 活躍した分野: 点数が大きい方は必ず。もう一方は点数が正で、成功体験ボーナスの「好打／好投」の目安も満たすときだけ
        // （完投した投手が1安打しただけで、打撃の経験値まで入らないように）。
        var batDominant = best.BattingScore >= best.PitchingScore;
        var batActive = best.Batting != null && best.BattingScore > 0.0
            && (batDominant || MatchGrowthModel.IsGoodBatting(best.Batting, c));
        var pitActive = best.Pitching != null && best.PitchingScore > 0.0
            && (!batDominant || MatchGrowthModel.IsGoodPitching(best.Pitching, c));

        return new MatchMvpPick(
            best.Id, byId[best.Id].Name, best.Score, best.BattingScore, best.PitchingScore,
            best.Batting, best.Pitching, best.CompleteGame, best.Shutout, batActive, pitActive)
        {
            BattingScene = best.BattingScene,
            PitchingScene = best.PitchingScene,
        };
    }

    /// <summary>
    /// 試合を決めた場面（issue #2353・設計書02 §5.3c）。打席の記録（<see cref="GameResult.Log"/>）の打席前の得点と
    /// その打席の得点から、自校の打席ごとに点差の変わり方を見る。打者の場面はその打席に打点があるときだけ
    /// （失策・暴投だけで入った点では付けない）。救援の締めは、最後のアウトを取った先発以外の投手が、
    /// 最後の守りに上がった時点で <see cref="TrainingCoefficients.MvpCloserMaxLead"/> 点以内のリードだったとき。
    /// 記録が無い試合（集計だけの試合）は場面なし＝今までどおりの点数。
    /// </summary>
    internal static (List<(int Id, double Bonus, MatchMvpScene Scene)> Batting, (int Id, MatchMvpScene Scene)? Closer)
        Scenes(GameResult detail, bool managerIsAway, TrainingCoefficients c)
    {
        var batting = new List<(int, double, MatchMvpScene)>();
        var log = detail.Log;
        if (log.Count == 0) return (batting, null);
        var ownBatsTop = managerIsAway;

        // 決勝打: 自校が最後にリードを奪った打席（実際の得点で見る）。相手が追いつく（同点以上）と取り消す。
        int winIdx = -1;
        for (var i = 0; i < log.Count; i++)
        {
            var e = log[i];
            var own = e.IsTop == ownBatsTop;
            var ownBefore = own ? e.OffenseRunsBefore : e.DefenseRunsBefore;
            var oppBefore = own ? e.DefenseRunsBefore : e.OffenseRunsBefore;
            var ownAfter = own ? ownBefore + e.RunsScored : ownBefore;
            var oppAfter = own ? oppBefore : oppBefore + e.RunsScored;
            if (own && ownBefore <= oppBefore && ownAfter > oppAfter) winIdx = i;
            else if (!own && oppAfter >= ownAfter) winIdx = -1;
        }
        var last = log.Count - 1;
        for (var i = 0; i < log.Count; i++)
        {
            var e = log[i];
            if (e.IsTop != ownBatsTop || e.Rbi <= 0 || e.BatterSourceId is not { } id) continue;
            var before = e.OffenseRunsBefore - e.DefenseRunsBefore;
            var after = before + e.Rbi;
            var bonus = 0.0;
            MatchMvpSceneKind? kind = null;
            var bottom = !e.IsTop;
            if (i == winIdx && after > 0)
            {
                bonus += c.MvpWinningHit;
                kind = MatchMvpSceneKind.WinningHit;
                // 先制打: その試合の最初の得点で、追いつかれずに勝った（6回まで。7回以降は決勝打のまま）。
                if (e.OffenseRunsBefore == 0 && e.DefenseRunsBefore == 0 && e.Inning <= OpeningMaxInning)
                    kind = MatchMvpSceneKind.Opening;
                if (before < 0) { bonus += c.MvpComeback; kind = MatchMvpSceneKind.ComebackWinningHit; }
                // サヨナラ: 後攻の自校が、その打席で勝ち越して試合が終わった（最後の打席）。
                if (bottom && i == last) { bonus += c.MvpWalkOff; kind = MatchMvpSceneKind.WalkOff; }
            }
            else if (before < 0 && after > 0) { bonus += c.MvpComeback; kind = MatchMvpSceneKind.Comeback; }
            else if (before < 0 && after == 0) { bonus += c.MvpTying; kind = MatchMvpSceneKind.Tying; }
            if (kind is { } k && bonus > 0.0) batting.Add((id, bonus, new MatchMvpScene(k, e.Inning, bottom)));
        }

        // 救援の締め: 相手の最後の打席を抑えた投手（先発以外）。その投手が最後の守りで最初に投げた打席の前のリードがあり、
        // 相手の最後の打席の後も自校がリードしていること（追いつかれた救援は締めにしない）。
        (int, MatchMvpScene)? closer = null;
        int firstOpp = -1, lastOpp = -1;
        for (var i = 0; i < log.Count; i++)
            if (log[i].IsTop != ownBatsTop) { if (firstOpp < 0) firstOpp = i; lastOpp = i; }
        if (lastOpp >= 0 && log[lastOpp].PitcherSourceId is { } closerId
            && log[firstOpp].PitcherSourceId != closerId
            && log[lastOpp].DefenseRunsBefore > log[lastOpp].OffenseRunsBefore + log[lastOpp].RunsScored)
        {
            var inning = log[lastOpp].Inning;
            for (var i = 0; i <= lastOpp; i++)
            {
                var e = log[i];
                if (e.IsTop == ownBatsTop || e.Inning != inning || e.PitcherSourceId != closerId) continue;
                var lead = e.DefenseRunsBefore - e.OffenseRunsBefore;
                if (lead >= 1 && lead <= c.MvpCloserMaxLead)
                    closer = (closerId, new MatchMvpScene(MatchMvpSceneKind.Closer, inning, !e.IsTop));
                break;
            }
        }
        return (batting, closer);
    }

    /// <summary>
    /// MVPを選び、ご褒美を与える。自校が公式戦に勝った試合だけ呼ぶこと（練習試合・負けは呼び出し側が除く。
    /// 負けならここでも null）。<paramref name="kind"/> は大会の格（成功体験ボーナスと同じ倍率）。
    /// </summary>
    public static MatchMvpResult? Apply(
        GameResult detail, bool managerIsAway, IReadOnlyList<DevelopingPlayer> roster, TournamentKind kind,
        int week, SeasonCalendar calendar, GrowthStageTable stages, TrainingCoefficients c)
    {
        var pick = Choose(detail, managerIsAway, roster, c);
        if (pick == null) return null;

        DevelopingPlayer? dp = null;
        foreach (var p in roster) if (p.Id == pick.PlayerId) { dp = p; break; }
        if (dp == null) return null;

        var stageMult = c.MatchSuccessStageMult(kind);
        var grewBat = pick.BattingActive
            && Grow(dp, BatAbilities, c.MatchSuccessBatExp, stageMult, stages, calendar, week, c);
        var grewPitch = pick.PitchingActive
            && Grow(dp, PitchAbilities, c.MatchSuccessPitchExp, stageMult, stages, calendar, week, c);

        var before = FormModel.Quantize(dp.ConditionValue);
        dp.ConditionValue = FormModel.RaiseOneTier(dp.ConditionValue);
        var raised = FormModel.Quantize(dp.ConditionValue) != before;

        return new MatchMvpResult(pick, new MatchMvpReward(grewBat, grewPitch, raised));
    }

    private static readonly AbilityKind[] BatAbilities = { AbilityKind.Contact, AbilityKind.Power };
    private static readonly AbilityKind[] PitchAbilities = { AbilityKind.Control, AbilityKind.PitchRank, AbilityKind.Stamina };

    /// <summary>各能力へ（能力の分野の成長タイプの係数で）経験値を足し、どれか1つでも経験値かLvが動いたら true（上限で止まっていれば false）。</summary>
    private static bool Grow(DevelopingPlayer dp, AbilityKind[] kinds, double baseExp, double stageMult,
        GrowthStageTable stages, SeasonCalendar calendar, int week, TrainingCoefficients c)
    {
        var moved = false;
        foreach (var k in kinds)
        {
            var lv = dp.Level(k);
            var e = dp.Exp(k);
            var scale = MatchGrowthModel.SuccessScale(dp, k, stages, calendar, week, stageMult);
            DevelopmentModel.ApplyExp(dp, k, baseExp * scale * c.MvpRewardMult, c);
            if (dp.Level(k) != lv || dp.Exp(k) != e) moved = true;
        }
        return moved;
    }

    /// <summary>打者の点数。安打・長打・本塁打・打点・得点・盗塁。</summary>
    public static double BattingScore(BattingLine l, TrainingCoefficients c)
        => l.Hits * c.MvpHit
           + (l.Doubles + l.Triples + l.HomeRuns) * c.MvpExtraBaseHit
           + l.HomeRuns * c.MvpHomeRun
           + l.Rbi * c.MvpRbi
           + l.Runs * c.MvpRun
           + l.StolenBases * c.MvpStolenBase;

    /// <summary>投手の点数。投球回（1/3回は1/3）・奪三振・失点・完投・完封。</summary>
    public static double PitchingScore(PitchingLine l, bool completeGame, bool shutout, TrainingCoefficients c)
        => l.Outs / 3.0 * c.MvpInning
           + l.StrikeOuts * c.MvpStrikeOut
           - l.Runs * c.MvpRunAllowed
           + (completeGame ? c.MvpCompleteGame : 0.0)
           + (shutout ? c.MvpShutout : 0.0);

    private sealed class Candidate
    {
        public Candidate(int id) { Id = id; }
        public int Id { get; }
        public BattingLine? Batting;
        public PitchingLine? Pitching;
        public double BattingScore, PitchingScore;
        public bool CompleteGame, Shutout;
        public MatchMvpScene? BattingScene, PitchingScene;
        public int Order = int.MaxValue;   // 投手専任（DHなしの先発の投手以外の打線に載らない）は最後

        /// <summary>浮動小数点の端数で同点が割れないよう丸める。</summary>
        public double Score => Math.Round(BattingScore + PitchingScore, 6);
        public int Rbi => Batting?.Rbi ?? 0;
        public int Outs => Pitching?.Outs ?? 0;
    }

    /// <summary>同点の決め方: 点数 → 打点 → 投球回（アウト数）→ 打順の若い方 → 選手Id。</summary>
    private static bool Better(Candidate a, Candidate b)
    {
        if (a.Score != b.Score) return a.Score > b.Score;
        if (a.Rbi != b.Rbi) return a.Rbi > b.Rbi;
        if (a.Outs != b.Outs) return a.Outs > b.Outs;
        if (a.Order != b.Order) return a.Order < b.Order;
        return a.Id < b.Id;
    }

    /// <summary>活躍の一文（例「4打数3安打、1本塁打、2打点」「9回1失点、10奪三振の完投」）。打者・投手・両方で言い回しを分ける。</summary>
    public static string Describe(MatchMvpPick pick)
    {
        var bat = pick.BattingActive && pick.Batting != null ? SceneText(pick.BattingScene) + DescribeBatting(pick.Batting) : null;
        var pit = pick.PitchingActive && pick.Pitching != null ? SceneText(pick.PitchingScene) + DescribePitching(pick.Pitching, pick) : null;
        if (bat != null && pit != null) return pit + "。打っても" + bat;
        return pit ?? bat ?? "";
    }

    /// <summary>場面の言葉（「9回裏にサヨナラ打、」「7回に逆転打、」「9回のリードを守り切り、」）。無ければ空。</summary>
    private static string SceneText(MatchMvpScene? s)
    {
        if (s == null) return "";
        var at = s.Inning + "回" + (s.Kind == MatchMvpSceneKind.WalkOff ? "裏" : "");
        return s.Kind switch
        {
            MatchMvpSceneKind.WalkOff => at + "にサヨナラ打、",
            MatchMvpSceneKind.ComebackWinningHit => at + "に逆転の決勝打、",
            MatchMvpSceneKind.Opening => at + "に先制打、",
            MatchMvpSceneKind.WinningHit => at + "に決勝打、",
            MatchMvpSceneKind.Comeback => at + "に逆転打、",
            MatchMvpSceneKind.Tying => at + "に同点打、",
            MatchMvpSceneKind.Closer => at + "のリードを守り切り、",
            _ => "",
        };
    }

    private static string DescribeBatting(BattingLine l)
    {
        var s = l.AtBats > 0 ? l.AtBats + "打数" + l.Hits + "安打" : l.PlateAppearances + "打席";
        if (l.HomeRuns > 0) s += "、" + l.HomeRuns + "本塁打";
        if (l.Rbi > 0) s += "、" + l.Rbi + "打点";
        if (l.Runs > 0) s += "、" + l.Runs + "得点";
        if (l.StolenBases > 0) s += "、" + l.StolenBases + "盗塁";
        return s;
    }

    private static string DescribePitching(PitchingLine l, MatchMvpPick pick)
    {
        var whole = l.Outs / 3;
        var frac = l.Outs % 3;
        var inning = frac == 0 ? whole + "回" : whole == 0 ? frac + "/3回" : whole + "回" + frac + "/3";
        var runs = l.Runs == 0 ? "無失点" : l.Runs + "失点";
        var strikeOuts = l.StrikeOuts > 0 ? "、" + l.StrikeOuts + "奪三振" : "";
        if (pick.Shutout) return inning + "を" + runs + strikeOuts + "の完封";
        if (pick.CompleteGame) return inning + runs + strikeOuts + "の完投";
        return inning + "を投げて" + runs + strikeOuts;
    }

    /// <summary>ご褒美の中身の一文（「！」「。」なし）。実際に動いたものだけ書く。何も動かなければ null。</summary>
    public static string? RewardText(MatchMvpReward r)
    {
        var parts = new List<string>();
        if (r.Batting) parts.Add("ミート・パワーに経験値");
        if (r.Pitching) parts.Add("制球・キレ・スタミナに経験値");
        if (r.Condition) parts.Add("調子が上がった");
        return parts.Count == 0 ? null : string.Join("、", parts);
    }

    /// <summary>
    /// MVPの会話の最後に出すご褒美の行。選手の名前から始める（名前が無いと、部員全員の能力が上がったように読める・issue #3522）。
    /// 何も動かなければ null。
    /// </summary>
    public static string? ResultLine(MatchMvpResult mvp)
        => RewardText(mvp.Reward) is { } reward ? mvp.Pick.Name + " の" + reward + "！" : null;

    /// <summary>通知の1行（ご褒美の中身つき）。</summary>
    public static string FeedLine(MatchMvpResult mvp)
        => mvp.Pick.Name + " が今日のMVP" + (RewardText(mvp.Reward) is { } reward ? "（" + reward + "）" : "");
}
