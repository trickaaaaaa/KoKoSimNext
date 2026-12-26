using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Debugging;

/// <summary>破れた不変条件1件。<see cref="Name"/> は不具合のまとめ（重複排除）に使う安定した識別子。</summary>
public sealed record InvariantViolation(string Name, string Detail);

/// <summary>
/// 試合の不変条件の検査（設計書26 §3・issue #2077）。モンキーテストが「壊れた」と判定する条件の単一ソースで、
/// 読むだけ＝状態も乱数も触らない。Unity エディタ版の UI モンキーからも同じ検査を呼べるよう engine に置く。
/// 試合が終わった後の結果を見る <see cref="Check"/> と、進行中の編成を見る <see cref="CheckLineup"/> の2系統。
/// 場面ジャンプ（<see cref="GameResult.ScenarioId"/>）の試合は得点を注入しているので得点の整合は見ない。
/// </summary>
public static class MatchInvariants
{
    private static readonly FieldPosition[] DefenseNine =
    {
        FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
        FieldPosition.RightField,
    };

    /// <summary>終わった試合の結果が内部で食い違っていないか。破れたものを全部返す（空＝健全）。</summary>
    public static IReadOnlyList<InvariantViolation> Check(GameResult r, GameContext ctx)
    {
        var v = new List<InvariantViolation>();
        var injected = r.ScenarioId is not null;

        CheckLog(r, v);
        CheckBoxScore(r, v);
        if (!injected) CheckRuns(r, v);
        CheckOuts(r, v);
        CheckReentry(r, v);

        if (r.InningsPlayed < 1) v.Add(new("innings-played", $"InningsPlayed={r.InningsPlayed}"));
        if (r.InningsPlayed > Math.Max(ctx.MaxInnings, ctx.RegulationInnings))
            v.Add(new("innings-over-max", $"InningsPlayed={r.InningsPlayed} > MaxInnings={ctx.MaxInnings}"));
        if (!injected && r.Tied && r.InningsPlayed < ctx.MaxInnings)
            v.Add(new("tie-before-max", $"{r.AwayRuns}-{r.HomeRuns} の同点で {r.InningsPlayed} 回に終了（上限 {ctx.MaxInnings}）"));
        if (r.AwayRuns < 0 || r.HomeRuns < 0) v.Add(new("negative-runs", $"{r.AwayRuns}-{r.HomeRuns}"));
        return v;
    }

    private static void CheckLog(GameResult r, List<InvariantViolation> v)
    {
        var lastOrder = -1;
        var outsInHalf = 0;
        var halfKey = (Inning: 0, IsTop: true);
        for (var i = 0; i < r.Log.Count; i++)
        {
            var e = r.Log[i];
            if (e.OutsBefore is < 0 or > 2)
                v.Add(new("outs-range", $"打席{i}: 打席前のアウト数={e.OutsBefore}"));
            if (e.OutsThisPa < 0 || e.OutsBefore + e.OutsThisPa > 3)
                v.Add(new("outs-over-three", $"打席{i}: アウト{e.OutsBefore}+{e.OutsThisPa}>3（{e.Inning}回{(e.IsTop ? "表" : "裏")}）"));
            if (e.RunsScored < 0) v.Add(new("negative-runs", $"打席{i}: RunsScored={e.RunsScored}"));

            var order = e.Inning * 2 + (e.IsTop ? 0 : 1);
            if (order < lastOrder) v.Add(new("log-order", $"打席{i}: 回・表裏が戻っている"));
            lastOrder = order;

            if (halfKey != (e.Inning, e.IsTop)) { halfKey = (e.Inning, e.IsTop); outsInHalf = 0; }
            outsInHalf += Math.Max(0, e.OutsThisPa);
            if (outsInHalf > 3) v.Add(new("half-outs-over-three", $"{e.Inning}回{(e.IsTop ? "表" : "裏")}のアウト合計={outsInHalf}"));
        }
    }

    private static void CheckRuns(GameResult r, List<InvariantViolation> v)
    {
        if (r.AwayLineScore.Sum() != r.AwayRuns)
            v.Add(new("lineScore-vs-runs", $"先攻 ラインスコア合計={r.AwayLineScore.Sum()} / 得点={r.AwayRuns}"));
        if (r.HomeLineScore.Sum() != r.HomeRuns)
            v.Add(new("lineScore-vs-runs", $"後攻 ラインスコア合計={r.HomeLineScore.Sum()} / 得点={r.HomeRuns}"));

        // 打席ログの得点: 暴投・重盗など決着球より前に入った点は RunsScored ではなく OffenseRunsBefore（攻撃側の得点の絶対値）へ入る。
        // よって各チームの最後の打席で「その打席の前の得点＋その打席の得点」が最終得点に一致し、打席ごとに得点は戻らない。
        CheckLogScore(r, isTop: true, r.AwayRuns, v);
        CheckLogScore(r, isTop: false, r.HomeRuns, v);

        if (r.AwayBatting.Count > 0 && r.AwayBatting.Sum(b => b.Runs) != r.AwayRuns)
            v.Add(new("boxscore-runs", $"先攻 打者の得点合計={r.AwayBatting.Sum(b => b.Runs)} / 得点={r.AwayRuns}"));
        if (r.HomeBatting.Count > 0 && r.HomeBatting.Sum(b => b.Runs) != r.HomeRuns)
            v.Add(new("boxscore-runs", $"後攻 打者の得点合計={r.HomeBatting.Sum(b => b.Runs)} / 得点={r.HomeRuns}"));

        // 投手の失点は相手の得点と一致する（自責でなく失点）。
        if (r.HomePitching.Count > 0 && r.HomePitching.Sum(p => p.Runs) != r.AwayRuns)
            v.Add(new("pitching-runs", $"後攻投手の失点合計={r.HomePitching.Sum(p => p.Runs)} / 先攻得点={r.AwayRuns}"));
        if (r.AwayPitching.Count > 0 && r.AwayPitching.Sum(p => p.Runs) != r.HomeRuns)
            v.Add(new("pitching-runs", $"先攻投手の失点合計={r.AwayPitching.Sum(p => p.Runs)} / 後攻得点={r.HomeRuns}"));
    }

    private static void CheckLogScore(GameResult r, bool isTop, int finalRuns, List<InvariantViolation> v)
    {
        var side = isTop ? "先攻" : "後攻";
        var entries = r.Log.Where(e => e.IsTop == isTop).ToList();
        if (entries.Count == 0) return;
        for (var i = 1; i < entries.Count; i++)
            if (entries[i].OffenseRunsBefore < entries[i - 1].OffenseRunsBefore + entries[i - 1].RunsScored)
                v.Add(new("log-score-went-back", $"{side}: {entries[i].Inning}回の打席前の得点 {entries[i].OffenseRunsBefore} が直前の打席の後の得点 {entries[i - 1].OffenseRunsBefore + entries[i - 1].RunsScored} より小さい"));
        var last = entries[^1];
        var total = last.OffenseRunsBefore + last.RunsScored;
        // 打席の途中（暴投・重盗など）で入った決勝点は打席が終わらないので、未決着の打席（UnresolvedPlateAppearances）が理由になる。
        var hasUnresolved = r.UnresolvedPlateAppearances.Any(u => u.IsTop == isTop);
        if (total > finalRuns || (total < finalRuns && !hasUnresolved))
            v.Add(new("log-runs-vs-runs", $"{side}: 最後の打席の後の得点 {total} / 最終得点 {finalRuns}（未決着の打席 {(hasUnresolved ? "あり" : "なし")}）"));
    }

    private static void CheckBoxScore(GameResult r, List<InvariantViolation> v)
    {
        foreach (var (side, lines, hits) in new[] { ("先攻", r.AwayBatting, r.AwayHits), ("後攻", r.HomeBatting, r.HomeHits) })
        {
            if (lines.Count == 0) continue;
            if (lines.Sum(b => b.Hits) != hits)
                v.Add(new("boxscore-hits", $"{side} 打者の安打合計={lines.Sum(b => b.Hits)} / 安打={hits}"));
            foreach (var b in lines)
            {
                if (b.Order is < 1 or > 9) v.Add(new("boxscore-order", $"{side} {b.Name}: 打順={b.Order}"));
                if (b.AtBats < 0 || b.Hits < 0 || b.PlateAppearances < 0)
                    v.Add(new("boxscore-negative", $"{side} {b.Name}: 負の打撃成績"));
                if (b.Hits > b.AtBats) v.Add(new("boxscore-hits-over-ab", $"{side} {b.Name}: 安打{b.Hits}>打数{b.AtBats}"));
                if (b.Doubles + b.Triples + b.HomeRuns > b.Hits)
                    v.Add(new("boxscore-extra-base", $"{side} {b.Name}: 長打の内訳が安打を超える"));
                if (b.AtBats > b.PlateAppearances) v.Add(new("boxscore-ab-over-pa", $"{side} {b.Name}: 打数{b.AtBats}>打席{b.PlateAppearances}"));
                if (b.StrikeOuts > b.AtBats) v.Add(new("boxscore-so-over-ab", $"{side} {b.Name}: 三振{b.StrikeOuts}>打数{b.AtBats}"));
            }
        }

        // 投球回の合計と球数の記録: 両チームの投手の球数合計は試合の総投球数と一致する。
        var pitched = r.AwayPitching.Sum(p => p.Pitches) + r.HomePitching.Sum(p => p.Pitches);
        if (r.AwayPitching.Count + r.HomePitching.Count > 0 && pitched != r.TotalPitches)
            v.Add(new("pitch-count", $"投手の球数合計={pitched} / TotalPitches={r.TotalPitches}"));
        foreach (var p in r.AwayPitching.Concat(r.HomePitching))
            if (p.Outs < 0 || p.Pitches < 0 || p.BattersFaced < 0) v.Add(new("pitching-negative", $"{p.Name}: 負の投手成績"));
    }

    private static void CheckOuts(GameResult r, List<InvariantViolation> v)
    {
        // 守る側のアウト合計は「相手が攻撃した半回数×3」を超えない。途中終了（コールド・サヨナラ）でない限り一致する。
        var partialEnd = r.MercyEnded || r.WalkoffWin || r.ScenarioId is not null;
        Side("先攻", r.AwayPitching, r.HomeLineScore.Count);
        Side("後攻", r.HomePitching, r.AwayLineScore.Count);

        void Side(string side, IReadOnlyList<PitchingLine> pitching, int oppHalves)
        {
            if (pitching.Count == 0) return;
            var outs = pitching.Sum(p => p.Outs);
            var cap = 3 * oppHalves;
            if (outs > cap)
                v.Add(new("pitching-outs-over", $"{side}投手のアウト合計={outs} / 相手の攻撃{oppHalves}回（上限{cap}）"));
            if (!partialEnd && outs != cap)
                v.Add(new("pitching-outs-mismatch", $"{side}投手のアウト合計={outs} / 相手の攻撃{oppHalves}回（期待{cap}）"));
        }
    }

    // 退いた選手が同じ試合にもう一度出ていないか（リエントリー禁止・設計書09 §6）。ログ上の同定は (背番号, 名前)。
    // 交代ログと継投ログを起きた順（PitchingChangeEvent.SubstitutionsBefore）に並べて「退いた」「入った」を時系列で見る。
    private static void CheckReentry(GameResult r, List<InvariantViolation> v)
    {
        // 投手兼DH（大谷ルール）の先発投手＝成績表の守備位置が「投・指」で始まる選手（issue #2361）。
        HashSet<string> TwoWayNames(IEnumerable<BattingLine> lines) => lines
            .Where(b => b.Positions.Count >= 2 && b.Positions[0] == FieldPosition.Pitcher && b.Positions[1] == FieldPosition.DesignatedHitter)
            .Select(b => b.Name).ToHashSet();
        var twoWayNames = new[] { TwoWayNames(r.AwayBatting), TwoWayNames(r.HomeBatting) };
        foreach (var teamIsAway in new[] { true, false })
        {
            var side = teamIsAway ? "先攻" : "後攻";
            // Seq＝両ログを通した起きた順。交代ログの i 件目は i*2+1、その直前までに起きた継投は i*2（同じ値の中は積んだ順）。
            var moves = new List<(int Seq, int Order, int Inning, (int, string)? In, (int, string)? Out, string Label)>();
            var order = 0;
            for (var i = 0; i < r.SubstitutionLog.Count; i++)
            {
                var ev = r.SubstitutionLog[i];
                if (ev.TeamIsAway != teamIsAway) continue;
                foreach (var en in ev.Entries)
                {
                    // 守備位置の入替（コンバート）は出入りが無い。
                    if (en.Kind == SubstitutionEntryKind.PositionChange) continue;
                    moves.Add((i * 2 + 1, order++, ev.Inning, (en.In.Number, en.In.Name), en.Out is { } o ? (o.Number, o.Name) : null, en.In.Name));
                }
            }
            foreach (var pc in r.PitchingChangeLog.Where(e => e.DefenseIsAway == teamIsAway))
            {
                // 退場になるのは控えとの交代だけ。投野交代・コンバートで投手が守備へ回る継投は、元の投手が試合に残る。
                // 投手兼DH（大谷ルール）の先発投手が控えと交代で降りても、DH としては打順に残る（退場は両方の役を退いたとき）。
                // DH の選手を登板させる形（DhToMound）も、旧投手が空いた守備位置へ回る（Backfill が本人）なら試合に残る（#3002-4）。
                var oldPitcherStays = pc.Change.Kind == PitchingChangeKind.DhToMound
                                      && pc.Change.BackfillName == pc.Change.OutPitcherName;
                var retires = pc.Change.Kind is PitchingChangeKind.ReserveRelief or PitchingChangeKind.DhToMound
                              && !oldPitcherStays
                              && !twoWayNames[teamIsAway ? 0 : 1].Contains(pc.Change.OutPitcherName);
                var seq = pc.SubstitutionsBefore * 2;
                moves.Add((seq, order++, pc.Inning, (pc.Change.InPitcherNumber, pc.Change.InPitcherName),
                    retires ? (pc.Change.OutPitcherNumber, pc.Change.OutPitcherName) : null, pc.Change.InPitcherName));
                // 空いた守備位置に就いた選手（投野交代・コンバートで守備へ回った旧投手／ベンチからの補充）も試合に入っている。
                // 代打で退いた投手がここで戻ると、マウンドの出入りだけ見ていては気づけない（issue #2477）。
                if (pc.Change.BackfillName is { } backfill)
                    moves.Add((seq, order++, pc.Inning, (pc.Change.BackfillNumber, backfill), null, backfill));
            }

            var left = new HashSet<(int, string)>();
            foreach (var m in moves.OrderBy(x => x.Seq).ThenBy(x => x.Order))
            {
                if (m.In is { } i && left.Contains(i))
                    v.Add(new("reentry", $"{side} {m.Label}(#{i.Item1}) が退いたあとに再出場（{m.Inning}回）"));
                if (m.Out is { } o) left.Add(o);
            }
        }
    }

    /// <summary>
    /// 進行中の守備・打順の編成が崩れていないか。非DHは打順9人が投・捕・一〜右の9守備位置を1人ずつ、
    /// DHは打順の1枠だけが指名打者で残り8人が投手以外の8位置・投手は打順外。同じ選手が2枠に居ないこと。
    /// <paramref name="twoWay"/>＝大谷ルール（投手兼DH・設計書09 §6.2b）の試合では、DH の枠に先発投手その人が
    /// 投手の守備位置のまま入る（降板後・代打後も DH の枠の守備位置は投手のまま）＝その1枠を指名打者の枠として数える。
    /// </summary>
    public static IReadOnlyList<InvariantViolation> CheckLineup(
        string side, IReadOnlyList<Player> lineup, bool usesDh, Player currentPitcher, bool twoWay = false)
    {
        var v = new List<InvariantViolation>();
        if (lineup.Count != 9)
        {
            v.Add(new("lineup-size", $"{side}: 打順が {lineup.Count} 人"));
            return v;
        }

        for (var i = 0; i < lineup.Count; i++)
            for (var j = i + 1; j < lineup.Count; j++)
                if (ReferenceEquals(lineup[i], lineup[j]))
                    v.Add(new("lineup-duplicate", $"{side}: 同じ選手が打順{i + 1}と{j + 1}に居る（{lineup[i].Name}）"));

        var positions = lineup.Select(p => p.Position).ToList();
        if (usesDh)
        {
            bool IsDhEntry(FieldPosition p) => p == FieldPosition.DesignatedHitter || (twoWay && p == FieldPosition.Pitcher);
            var dh = positions.Count(IsDhEntry);
            var fielders = positions.Where(p => !IsDhEntry(p)).Distinct().Count();
            if (dh != 1 || fielders != 8 || (!twoWay && positions.Contains(FieldPosition.Pitcher)))
                v.Add(new("defense-not-nine", $"{side}: DH制の守備位置が不正（{Describe(positions)}）"));
            if (!twoWay && lineup.Any(p => ReferenceEquals(p, currentPitcher)))
                v.Add(new("lineup-duplicate", $"{side}: DH制なのに投手が打順に居る（{currentPitcher.Name}）"));
        }
        else
        {
            foreach (var pos in DefenseNine)
                if (positions.Count(p => p == pos) != 1)
                {
                    v.Add(new("defense-not-nine", $"{side}: 守備位置が9人で揃っていない（{Describe(positions)}）"));
                    break;
                }
        }
        return v;
    }

    private static string Describe(IEnumerable<FieldPosition> positions)
        => string.Join(",", positions.Select(p => p.ToString()));

    /// <summary>
    /// 結果の正規化文字列。同じ試合を別経路（1球ずつ／一括）や別回で解いて「一致するか」を比べるのに使う。
    /// スコア・全打席（打点・失策の種類つき）・全球・ボックススコア（打者の二塁打〜犠打・投手の自責点〜被本塁打・個人の失策）・
    /// 継投ログ・盗塁の企図を含む（issue #3068）。
    /// 含めない: 観測専用のタイムライン、観測の設定（CapturePitches 等）で中身が変わる項目（1球ずつと一括で設定が違う）。
    /// 交代ログ（<see cref="GameResult.SubstitutionLog"/>）は CapturePitches が真の経路でしか積まれない（GameEngine の ObserveSubstitutions）ので入れない
    /// （交代の件数 sub は先頭の行に入っている）。
    /// </summary>
    public static string Canonical(GameResult r)
    {
        var sb = new StringBuilder();
        sb.Append(FormattableString.Invariant($"{r.AwayName}|{r.HomeName}|{r.AwayRuns}-{r.HomeRuns}|IP{r.InningsPlayed}|TP{r.TotalPitches}|PC{r.PitcherChanges}|M{r.MercyEnded}\n"));
        sb.Append(FormattableString.Invariant($"sub{r.AwaySubstitutions}/{r.HomeSubstitutions} dp{r.DoublePlayCount} fc{r.FieldersChoiceCount} d3{r.DroppedThirdStrikeCount} iw{r.IntentionalWalkCount} wp{r.WildPitchCount}\n"));
        sb.Append(FormattableString.Invariant($"A:{string.Join(",", r.AwayLineScore)} H:{string.Join(",", r.HomeLineScore)} hits{r.AwayHits}/{r.HomeHits} err{r.AwayErrors}/{r.HomeErrors}\n"));
        sb.Append(FormattableString.Invariant($"tac {r.AwayTactics} {r.HomeTactics}\n"));
        foreach (var e in r.Log)
        {
            sb.Append(FormattableString.Invariant($"L {e.Inning}{(e.IsTop ? 'T' : 'B')} {e.BatterName} {e.Result} r{e.RunsScored} o{e.OutsBefore}+{e.OutsThisPa} rbi{e.Rbi} e{(e.ErrorKind is { } ek ? ek.ToString() : "-")}\n"));
            if (e.PitchLog is { } pl)
                foreach (var p in pl)
                    sb.Append(FormattableString.Invariant($"P {p.Kind}{p.BallsAfter}-{p.StrikesAfter} {p.PitchType} v{p.VelocityKmh:F2} x{p.LocationX:F3} y{p.LocationY:F3}\n"));
        }
        foreach (var b in r.AwayBatting.Concat(r.HomeBatting))
            sb.Append(FormattableString.Invariant($"B {b.Order} {b.Position} {b.Name} {b.PlateAppearances}/{b.AtBats}/{b.Hits}/{b.HomeRuns}/{b.Rbi}/{b.Walks}/{b.StrikeOuts}/{b.Runs} 2B{b.Doubles} 3B{b.Triples} HBP{b.HitByPitches} SB{b.StolenBases} CS{b.CaughtStealing} SF{b.SacrificeFlies} SH{b.SacrificeHits}\n"));
        foreach (var p in r.AwayPitching.Concat(r.HomePitching))
            sb.Append(FormattableString.Invariant($"T {p.Name} {p.Outs}/{p.BattersFaced}/{p.Hits}/{p.Runs}/{p.StrikeOuts}/{p.Walks}/{p.Pitches} ER{p.EarnedRuns} HBP{p.HitBatters} HR{p.HomeRunsAllowed}\n"));
        foreach (var f in r.AwayFielding.Concat(r.HomeFielding))
            sb.Append(FormattableString.Invariant($"F {f.SourceId} {f.Position} {f.Name} {f.Errors}\n"));
        foreach (var c in r.PitchingChangeLog)
            sb.Append(FormattableString.Invariant($"C {c.Inning}{(c.IsTopHalf ? 'T' : 'B')} {(c.DefenseIsAway ? 'A' : 'H')} {c.Change.Kind} {c.Change.OutPitcherName}->{c.Change.InPitcherName} bf:{c.Change.BackfillPosition}/{c.Change.BackfillName}\n"));
        foreach (var st in r.StealLog)
            sb.Append(FormattableString.Invariant($"X {st.Inning}{(st.IsTop ? 'T' : 'B')} {st.LogIndex}.{st.PitchNumber} {st.Target} {st.Success} {st.Pitchout} {st.Runner.Name}\n"));
        return sb.ToString();
    }
}
