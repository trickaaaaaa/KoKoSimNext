using System.Linq;
using System.Threading;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Replay;

/// <summary>
/// 試合エンジンの版（issue #1580）。保存した試合は「同じ入力を同じエンジンで解き直す」ので、係数や解決式が
/// 変わった版では同じ試合にならない。版を手で数える（変えるたびに +1 を忘れる）のでなく、<b>固定の試合を1つ
/// 解いた結果の指紋</b>を版とする＝係数・物理・采配のどこが変わっても、その試合の経過が動けば版が変わる。
///
/// <para>指紋に入れるのは<b>試合の経過と結果を表す項目の列挙だけ</b>（issue #1907）: 打席と塁・アウトの動き、
/// 1球の判定・カウント・球種・球速・着弾位置、打球の初速・角度・方向・種別、得点・安打・失策、成績の行の回数。
/// 記録や表示のために写しただけの項目（狙い・サイン・弾道・タイムライン・打球データの合計など）は入れない＝
/// 足しても値が変わっても、保存済みの再生データは生き残る。解決式が作る新しい値を入れるのは、
/// その値が動いたら同じ試合でなくなるときだけ（入れた時点で版が変わり、既存の再生データは再生できなくなる）。
/// 打球の値と塁の動きを残すのは、係数の小さな変更がこの1試合の得点や安打に出なくても見逃さないため。</para>
///
/// <para>固定の試合は両校とも敵AIの采配つき・天候モデルありの既定設定（実ゲームの基準＝C# 既定）で、約10ms。
/// 初回に1度だけ計算して覚える（プロセスをまたいで同じ値）。</para>
/// </summary>
public static class MatchReplayVersion
{
    /// <summary>
    /// 保存の形（<see cref="MatchReplayRecord"/> のフィールド構成）の版。形を変えたら +1。
    /// 固定の試合は型なしの AI 同士・週の球数上限なしなので、<b>プレイヤーの指示の効き方・ほかの校風の采配・固定の試合で
    /// 使わない設定だけを変えたとき</b>は指紋に出ない＝そのときも +1 する。
    /// 2: 守備の構えの札が疲労・本塁の判定・盗塁・相手AIの読みへ届くようにした（issue #2461 #2462 #2465）。
    /// 3: 守る位置が変わった自校の選手の守備力を、就いた位置の適性で作り直すようにした（issue #2463 #2474）。
    /// 4: 代打で退いた自校の投手が、守備に就く前の継投の指示で試合へ戻らないようにした（issue #2477）。
    /// 4: 週の球数上限に達した投手を継投で選ばない・選べないようにした（固定の試合は上限なし＝指紋に出ない。issue #2476）。
    /// 4: 校風「全員野球」の代打・代走・継投を型なしより多くした（固定の試合は両校とも型なし＝指紋に出ない。issue #2478）。
    /// 5: 打席の途中で継投したとき、交代までの球数・疲労を前の投手へ付けるようにした（采配AI同士は打席途中で替えない＝固定の試合の指紋は不変。issue #2957）。
    /// 5: 3-6 のタッチ併殺が選ばれるようにし、タッチ失敗のあとの本塁への2本目を止めた（起きる試合が少なく、固定の試合に出るとは限らない。issue #2618）。
    /// 6: 試合中の怪我・足つりが能力の低下と強制交代になるようにした（起きる試合が少なく指紋に出ないことがある・issue #3305）。
    /// 7: 自分で盗塁の指示を出した球は、2ストライクになるまで打者が見送るようにした（采配AIの盗塁は変えない＝指紋に出ない。issue #3523）。
    /// 8: 外野手が安打を弾いても、だれも余分に進まなければ失策にしないようにした（起きる試合が少なく指紋に出ないことがある・issue #3527）。
    /// 9: 内野が普通の守備位置のとき、ゴロで三塁走者が本塁へ走り出すまでの遅れを1.55→0.90秒にした（issue #3520）。
    /// 10: 采配AIが、1アウト三塁で相手の内野が前進のとき、半分の割合でゴロゴーを出すようにした（issue #3521）。
    /// 11: 本塁への送球の横のずれを距離で伸ばし、タッチの秒を捕った位置で決めるようにした（issue #3550）。
    /// 12: 2アウト・フルカウントで、詰まっている走者が投球と同時に走るようにした（issue #3567）。
    /// 13: 盗塁を刺す捕手の送球の横のずれを距離で伸ばし、タッチの秒を捕った位置で決めるようにした（issue #3617）。
    /// 14: 一塁走者がスタートした球で二遊間の1人が二塁カバーへ動き、二盗の受け手も打者の左右で決まるようにした（issue #3628）。
    /// </summary>
    public const int Schema = 14;

    private static readonly Lazy<string> Probe = new(Compute, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>いまのエンジンの版（保存の形の版＋固定の試合の指紋）。</summary>
    public static string Current => Probe.Value;

    /// <summary>この記録は今のエンジンで解き直して同じ試合になるか。</summary>
    public static bool Matches(MatchReplayRecord record) => record.EngineVersion == Current;

    internal static string Compute() => Of(PlayProbe(ProbeContext()));

    /// <summary>試合結果1つから版の文字列を作る（指紋に入れる項目は下の列挙だけ）。</summary>
    internal static string Of(GameResult r)
        => Schema + "-" + CoefficientFingerprint.OfValue(ResultItems(r), hexLength: 12);

    /// <summary>固定の試合の設定（係数は C# 既定）。</summary>
    internal static GameContext ProbeContext() => new() { Weather = new WeatherCoefficients(), TieBreakEnabled = true };

    /// <summary>
    /// 固定の試合を解く。種・両校の強さ・采配AI・設定のどれを変えても版が変わる＝
    /// 保存済みの再生データがすべて再生できなくなるので、動かさない。
    /// </summary>
    internal static GameResult PlayProbe(GameContext ctx)
    {
        var rng = new Xoshiro256Random(0x1580_0001UL);
        var traits = Array.Empty<ManagerTrait>();
        var away = Nation.StrengthTeamFactory.Create(58.0, "版A", rng.Fork(1))
            with { Tactics = EnemyAiFactory.BrainFor(new AiProfile(55, 3, SchoolStyle.Standard), traits) };
        var home = Nation.StrengthTeamFactory.Create(66.0, "版B", rng.Fork(2))
            with { Tactics = EnemyAiFactory.BrainFor(new AiProfile(70, 5, SchoolStyle.Standard), traits) };
        return GameEngine.Play(away, home, ctx, rng.Fork(3));
    }

    // ── 指紋に入れる項目 ──
    // レコードをそのまま渡さない（CoefficientFingerprint は全公開プロパティを歩くので、項目を足すだけで版が変わる）。
    // 必ず値を1つずつ並べる。並び順も指紋の一部。

    private static object[] ResultItems(GameResult r) => new object[]
    {
        r.AwayRuns, r.HomeRuns, r.InningsPlayed, r.TotalPitches, r.PitcherChanges, r.AwayLineScore, r.HomeLineScore,
        r.AwayHits, r.HomeHits, r.AwayErrors, r.HomeErrors, r.DoublePlayCount, r.FieldersChoiceCount, r.WildPitchCount,
        r.Log.Select(PlayItems), r.AwayBatting.Select(BattingItems), r.HomeBatting.Select(BattingItems),
        r.AwayPitching.Select(PitchingItems), r.HomePitching.Select(PitchingItems),
    };

    private static object?[] PlayItems(PlayLogEntry e) => new object?[]
    {
        e.Inning, e.IsTop, e.BatterName, e.Result, e.RunsScored, e.Pitches, e.OutsBefore, e.OutsThisPa,
        e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore, e.BaseFirstAfter, e.BaseSecondAfter, e.BaseThirdAfter,
        e.BatterOrder, e.PitcherName, e.FieldedBy, e.BattedClass, e.PitchLog?.Select(PitchItems),
    };

    private static object?[] PitchItems(PitchRecord p) => new object?[]
    {
        p.Kind, p.BallsAfter, p.StrikesAfter, p.PitchType, p.VelocityKmh, p.LocationX, p.LocationY,
        p.BattedBall?.ExitVelocityMps, p.BattedBall?.LaunchAngleDeg, p.BattedBall?.BearingDeg,
    };

    private static object?[] BattingItems(BattingLine b) => new object?[]
    {
        b.Order, b.Position, b.Name, b.PlateAppearances, b.AtBats, b.Hits, b.Doubles, b.Triples, b.HomeRuns, b.Rbi,
        b.Walks, b.StrikeOuts, b.SourceId, b.HitByPitches, b.StolenBases, b.CaughtStealing, b.Runs,
        b.SacrificeFlies, b.SacrificeHits,
    };

    private static object?[] PitchingItems(PitchingLine p) => new object?[]
    {
        p.Name, p.Outs, p.BattersFaced, p.Hits, p.Runs, p.StrikeOuts, p.Walks, p.Pitches, p.SourceId, p.HitBatters,
        p.HomeRunsAllowed,
    };
}
