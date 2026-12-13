using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Nation;

/// <summary>
/// 打順編成＋DH使用判断の係数（issue #54, 設計書11 §4「オーダー編成」）。
/// 自校・AI校で共有する RosterCoefficients に同居させる（<see cref="Season.RosterCoefficients.Lineup"/>）。
/// </summary>
public sealed record LineupCoefficients
{
    // --- 1番: 出塁力＋走力 ---
    public double LeadoffDisciplineWeight { get; init; } = 0.45;
    public double LeadoffContactWeight { get; init; } = 0.30;
    public double LeadoffSpeedWeight { get; init; } = 0.25;

    // --- 2番: 小技・ミート ---
    public double SecondContactWeight { get; init; } = 0.55;
    public double SecondBuntWeight { get; init; } = 0.45;

    // --- 打撃総合（3〜5番の中軸＋6番以降の残り, 最強打者は4番） ---
    public double OverallContactWeight { get; init; } = 0.5;
    public double OverallPowerWeight { get; init; } = 0.5;

    // --- DH使用判断: 投手の打撃総合が野手平均よりこれ以上低ければDHを使う ---
    public double DhPitcherBattingGap { get; init; } = 15.0;

    // --- 投手の打順（issue #360）: 打撃総合が「野手平均＋この差分」以上の打撃型エースだけ
    //     野手と同じ土俵で並べる（未満は9番固定）。既定0.0=野手平均以上でだけ上位打順に入る ---
    public double PitcherBattingOrderGap { get; init; } = 0.0;

    // --- 校風（設計書11 §4 オーダー編成「俊足を上位／強打を中軸」）。型なし・他の校風は恒等 ---
    /// <summary>機動力野球: 1番・2番の選考スコアに走力をこの重みで上乗せする（俊足を上位へ）。</summary>
    public double SmallBallSpeedWeight { get; init; } = 0.30;
    /// <summary>強打・待球: 中軸（3〜5番）の選考はミート／パワーをこの重みで見る（長打力を中軸へ）。</summary>
    public double PowerHittingContactWeight { get; init; } = 0.30;
    public double PowerHittingPowerWeight { get; init; } = 0.70;

    // --- 左右のバランス: 隣り合う打順の打ち手が逆（または両打ち）の候補に、隣1人につきこの点を選考スコアへ足す ---
    public double HandBalanceBonus { get; init; } = 3.0;
}

/// <summary>
/// 敵校の打順編成＋DH使用判断（issue #54, 設計書11 §4）。校ID＋年度で決定論生成済みの
/// <see cref="Team"/>（能力ロール済み）だけを材料にする純関数＝乱数を一切使わない。
/// 大会展望（<see cref="Tournaments.TournamentPreviewBuilder"/>）と実戦（Shell の
/// PlayerMatchResolver.BuildOpponentTeam）が同じ <see cref="StrengthTeamFactory"/> を通ることで
/// 展望と実戦は自動で一致する（不変条件#2）。
/// </summary>
public static class LineupOrderer
{
    /// <summary>打撃総合（ミート＋パワー）。DH判断・中軸〜残りの並べ替えで共通に使う指標。</summary>
    public static double BattingScore(Player p, LineupCoefficients c)
        => p.Contact * c.OverallContactWeight + p.Power * c.OverallPowerWeight;

    /// <summary>
    /// 打者集団を能力で並べる（守備位置は変えない・人数分だけ返す）。
    /// 1番=出塁力＋走力、2番=小技・ミート、中軸（最強打者を4番に置き3番→5番の順で補充）、
    /// 6番以降=残りを打撃総合の高い順（設計書11 §4「オーダー編成」の能力軸）。
    /// <paramref name="style"/>＝校風（機動力野球は1・2番の走力を重く、強打・待球は中軸の長打力を重く見る）。
    /// <paramref name="balanceHands"/>＝true で隣り合う打順の打ち手が同じになりにくいよう選考スコアへ
    /// <see cref="LineupCoefficients.HandBalanceBonus"/> を足す。既定（null/false）は従来どおり能力だけ＝自校の既定オーダーは不変。
    /// </summary>
    public static IReadOnlyList<Player> Arrange(IReadOnlyList<Player> batters, LineupCoefficients? coeff = null,
        Match.Tactics.SchoolStyle? style = null, bool balanceHands = false)
    {
        var c = coeff ?? new LineupCoefficients();
        var n = batters.Count;
        var pool = batters.Select((p, i) => (Player: p, Index: i)).ToList();
        var result = new Player?[n];

        // 左右のバランス: すでに置いた両隣と打ち手が逆（両打ちは常に可）なら1人につきボーナス。
        double HandBonus(int slot, Player p)
        {
            if (!balanceHands) return 0.0;
            var bonus = 0.0;
            if (slot > 0 && result[slot - 1] is { } left && Differs(left, p)) bonus += c.HandBalanceBonus;
            if (slot + 1 < n && result[slot + 1] is { } right && Differs(right, p)) bonus += c.HandBalanceBonus;
            return bonus;
        }

        Player Take(int slot, Func<Player, double> score)
        {
            var best = pool
                .Select(x => (x.Player, x.Index, Score: score(x.Player) + HandBonus(slot, x.Player)))
                .OrderByDescending(x => x.Score).ThenBy(x => x.Index)
                .First();
            pool.RemoveAll(x => x.Index == best.Index);
            return best.Player;
        }

        var speedBonus = style == Match.Tactics.SchoolStyle.SmallBall ? c.SmallBallSpeedWeight : 0.0;
        double OnBase(Player p) => p.Discipline * c.LeadoffDisciplineWeight
            + p.Contact * c.LeadoffContactWeight + p.Speed * (c.LeadoffSpeedWeight + speedBonus);
        double SmallBall(Player p) => p.Contact * c.SecondContactWeight + p.Bunt * c.SecondBuntWeight
            + p.Speed * speedBonus;
        double Overall(Player p) => BattingScore(p, c);
        double Cleanup(Player p) => style == Match.Tactics.SchoolStyle.PowerHitting
            ? p.Contact * c.PowerHittingContactWeight + p.Power * c.PowerHittingPowerWeight
            : Overall(p);

        void Fill(int slot, Func<Player, double> score)
        {
            if (slot < 0 || slot >= n || result[slot] is not null) return;
            result[slot] = Take(slot, score);
        }

        Fill(0, OnBase);
        Fill(1, SmallBall);
        // 中軸: 最強打者を4番（3番目のスロット, index 3）に置き、次点を3番、その次を5番に置く。
        foreach (var slot in new[] { 3, 2, 4 }) Fill(slot, Cleanup);
        // 残り: 打撃総合の高い順に前詰め（6番以降）。
        for (var i = 0; i < n; i++) Fill(i, Overall);

        return result!;
    }

    /// <summary>投手の打撃総合が野手平均より係数以上低ければDHを使う（打撃型エースはDHを使わない）。</summary>
    public static bool ShouldUseDh(Player pitcher, IReadOnlyList<Player> fielders, LineupCoefficients c)
    {
        if (fielders.Count == 0) return false;
        var teamAvg = fielders.Average(p => BattingScore(p, c));
        return teamAvg - BattingScore(pitcher, c) >= c.DhPitcherBattingGap;
    }

    /// <summary>
    /// 投手が野手と同じ土俵で打順に入るか（issue #360）。打撃総合が「野手平均＋
    /// <see cref="LineupCoefficients.PitcherBattingOrderGap"/>」以上の打撃型エースだけが対象で、
    /// それ以外は9番固定。裏試合（<see cref="Compose"/>）と自校戦の調子並べ替え
    /// （<c>StandardTacticsBrain.ComposeBattingOrder</c>）が同じこの規則を通ることで、
    /// 2経路で投手の扱いが食い違わない（issue #360 の本題）。
    /// </summary>
    public static bool BatsWithFielders(Player pitcher, IReadOnlyList<Player> fielders, LineupCoefficients c)
    {
        if (fielders.Count == 0) return false;
        var teamAvg = fielders.Average(p => BattingScore(p, c));
        return BattingScore(pitcher, c) - teamAvg >= c.PitcherBattingOrderGap;
    }

    /// <summary>
    /// 生成済みチーム（8野手＋投手9番, <see cref="StrengthTeamFactory"/> 出力）へ能力ベースの打順編成と
    /// DH使用判断を適用する。渡された rng を一切使わない決定論関数（不変条件#2）。
    /// <paramref name="modernRules"/>/<paramref name="calendarYear"/> が両方揃ったときだけDHを検討する
    /// （既定 null＝DH不使用＝従来挙動と完全一致）。
    /// </summary>
    public static Team Compose(Team team, LineupCoefficients coeff, ModernRules? modernRules, int? calendarYear,
        Match.Tactics.SchoolStyle? style = null)
    {
        var c = coeff;
        var fielders = team.BattingOrder.Take(8).ToList();
        var pitcher = team.BattingOrder[8];

        var dhEra = modernRules is not null && calendarYear is not null && modernRules.DhEnabled(calendarYear.Value);

        // 大谷ルール（公認野球規則5.11(b)・issue #2330 オーナー決定 B）: DH の時代は、打撃型エース（野手平均以上・issue #360）を
        // 投手兼 DH にする＝「エースで4番・投手兼DH」。投手を降りても DH で打ち続けられる（再登板は不可）。
        if (dhEra && BatsWithFielders(pitcher, fielders, c))
        {
            var twoWayOrder = Arrange(team.BattingOrder, c, style, balanceHands: true);
            // 並べ替えで実体が替わることがある＝参照で引けなければ投手の守備位置で引く。先発投手は打順の実体そのもの（同じ選手）。
            var twoWaySlot = IndexOfReference(twoWayOrder, pitcher);
            if (twoWaySlot < 0) twoWaySlot = twoWayOrder.ToList().FindIndex(p => p.Position == Match.Field.FieldPosition.Pitcher);
            if (twoWaySlot >= 0)
                return team with
                {
                    BattingOrder = twoWayOrder,
                    DhSlot = twoWaySlot,
                    StartingPitcher = twoWayOrder[twoWaySlot],
                    PitcherSlot = -1,
                };
        }

        var useDh = dhEra && DhCandidates(team).Count > 0 && ShouldUseDh(pitcher, fielders, c);

        if (!useDh)
        {
            // 打撃型エース（野手平均以上, issue #360）は野手と同じ土俵で役割別に並べる＝「エースで4番」が
            // 成立する。投手枠は並べ替え後の位置から参照で引き直す（Team.WithBattingOrder, issue #352）。
            if (BatsWithFielders(pitcher, fielders, c))
                return team.WithBattingOrder(Arrange(team.BattingOrder, c, style, balanceHands: true));

            var arrangedFielders = Arrange(fielders, c, style, balanceHands: true);
            var order = arrangedFielders.Append(pitcher).ToList();
            return team with { BattingOrder = order };
        }

        // 控えから最強打者を繰り上げ、打順から抜けた投手は StartingPitcher へ（設計書09 §6）。
        var dhBatter = DhCandidates(team).OrderByDescending(p => BattingScore(p, c)).First();
        var hitters = fielders.Append(dhBatter).ToList();
        var arranged = Arrange(hitters, c, style, balanceHands: true);
        var dhSlot = IndexOfReference(arranged, dhBatter);
        var reserves = team.Reserves.Where(p => !ReferenceEquals(p, dhBatter)).ToList();

        return team with
        {
            BattingOrder = arranged,
            DhSlot = dhSlot,
            StartingPitcher = pitcher,
            PitcherSlot = -1,
            Reserves = reserves,
        };
    }

    /// <summary>
    /// DH に繰り上げる候補＝<b>控え全員</b>（投手枠の控えを含む。issue ai-two-way-hitting-pitchers-start-as-fielders）。
    /// #381 の後片付け時は帯を動かさないため旧 Team.Reserves と同じ「投手枠以外」に保っていたが、
    /// DH は守備に就かず打つ＝打てる控え投手のいちばん自然な受け皿なので広げた（帯4本は編成を測らない）。
    /// DH に入った投手が登板するときは野手登板＝DH解除（<see cref="Match.Game.TeamState.PromoteFielderToMoundDh"/>）。
    /// </summary>
    private static IReadOnlyList<Player> DhCandidates(Team team) => team.Reserves;

    private static bool Differs(Player a, Player b)
        => a.Bats == Handedness.Switch || b.Bats == Handedness.Switch || a.Bats != b.Bats;

    private static int IndexOfReference(IReadOnlyList<Player> list, Player target)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], target)) return i;
        }
        return -1;
    }
}
