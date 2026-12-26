using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Stats;

/// <summary>
/// 個人投手の累積成績（複数試合の集計）。1試合ぶんの <see cref="PitchingLine"/> を畳み込む。
/// 勝敗投手は概念ごと撤去（高校野球では主役でない・監督判断2026-08-27。旧 DecisionOfRecord）。
/// 防御率は自責点ベース（issue #69。失策/失策連鎖で出塁・延命した走者の得点を除外する簡易規則。
/// 詳細規則は docs/design/OPEN-QUESTIONS.md 未決E決定事項を参照）。失点ベースは <see cref="Ra"/> に残す。
/// 純データ・決定論。
/// </summary>
public sealed class PitchingStatLine
{
    public int Games { get; private set; }
    public int GamesStarted { get; private set; }
    public int Outs { get; private set; }
    public int BattersFaced { get; private set; }
    public int Hits { get; private set; }
    public int Runs { get; private set; }
    /// <summary>自責点（issue #69）。Runs（失点）の内、失策/失策連鎖に起因しない得点。</summary>
    public int EarnedRuns { get; private set; }
    public int StrikeOuts { get; private set; }
    public int Walks { get; private set; }
    public int HitBatters { get; private set; }
    public int Pitches { get; private set; }
    /// <summary>被本塁打（issue #77）。</summary>
    public int HomeRunsAllowed { get; private set; }

    /// <summary>球速の記録（設計書06 §3.2b）: 球速を測れた球数。平均球速の分母。</summary>
    public int VelocitySamples { get; private set; }
    /// <summary>投げた球の球速の合計[km/h]。</summary>
    public double VelocitySumKmh { get; private set; }
    /// <summary>キャリアハイ: 最速[km/h]（球が無ければ0）。</summary>
    public double MaxVelocityKmh { get; private set; }
    /// <summary>キャリアハイ: 1試合の最多奪三振。</summary>
    public int MaxStrikeOutsInGame { get; private set; }
    /// <summary>キャリアハイ: 1試合の最長投球回（アウト数）。</summary>
    public int MaxOutsInGame { get; private set; }

    /// <summary>平均球速[km/h]（記録0なら0）。</summary>
    public double AverageVelocityKmh => VelocitySamples > 0 ? VelocitySumKmh / VelocitySamples : 0.0;

    /// <summary>最長投球回のテキスト（例: 9回1/3 → "9 1/3"）。</summary>
    public string MaxInningsText => InningsFormat.Text(MaxOutsInGame);

    private readonly Dictionary<PitchType, PitchTypeAccum> _byPitch = new();

    /// <summary>球種ごとの被打成績（issue #180）。打席確定球がインプレー/被安打の打席のみ集計対象。</summary>
    public IReadOnlyDictionary<PitchType, PitchTypeBattingLine> BattingAgainstByPitch
        => ToBattingLines(_byPitch);

    /// <summary>投球回テキスト（例: 7回1/3 → "7 1/3"）。</summary>
    public string InningsText => InningsFormat.Text(Outs);

    /// <summary>
    /// 防御率＝自責点×27/アウト数（9回換算の自責点, issue #69）。アウト0で自責点があれば無限大
    /// （0.00 と出さない・issue #1209）、アウト0で自責点も無ければ0。表示は <see cref="EraText"/>。
    /// </summary>
    public double Era => Outs > 0 ? EarnedRuns * 27.0 / Outs : (EarnedRuns > 0 ? double.PositiveInfinity : 0.0);

    /// <summary>防御率の表示文字列（"2.14"。アウト0は防御率が定まらないので "-"）。</summary>
    public string EraText => Outs > 0 ? Era.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-";

    /// <summary>失点率（RA）＝失点×27/アウト数（自責点を区別しない参考値, アウト0なら0）。</summary>
    public double Ra => Outs > 0 ? Runs * 27.0 / Outs : 0.0;

    /// <summary>WHIP＝(被安打+与四球)/投球回（アウト0なら0）。</summary>
    public double Whip => Outs > 0 ? (Hits + Walks) * 3.0 / Outs : 0.0;

    /// <summary>奪三振率（9回換算, アウト0なら0）。</summary>
    public double KPer9 => Outs > 0 ? StrikeOuts * 27.0 / Outs : 0.0;

    /// <summary>奪三振率の表示文字列（"9.00"。アウト0は "-"・防御率・WHIP と同じ）。</summary>
    public string KPer9Text => Outs > 0 ? KPer9.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-";

    /// <summary>
    /// 複数投手の累積成績を1本に合算する（チーム成績用・issue #2506）。防御率・WHIP は合算後の
    /// <see cref="Era"/>／<see cref="Whip"/> から出す＝式を画面側に持たない（防御率は自責点ベース）。
    /// </summary>
    public static PitchingStatLine Combine(IEnumerable<PitchingStatLine> lines)
    {
        var total = new PitchingStatLine();
        foreach (var l in lines) total.Merge(l);
        return total;
    }

    /// <summary>WHIP の表示文字列（"1.20"。アウト0は "-"）。</summary>
    public string WhipText => Outs > 0 ? Whip.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-";

    /// <summary>1試合ぶんを畳み込む（started＝先発）。</summary>
    public void Add(PitchingLine l, bool started)
    {
        Games++;
        if (started) GamesStarted++;
        Outs += l.Outs;
        BattersFaced += l.BattersFaced;
        Hits += l.Hits;
        Runs += l.Runs;
        EarnedRuns += l.EarnedRuns;
        StrikeOuts += l.StrikeOuts;
        Walks += l.Walks;
        HitBatters += l.HitBatters;
        Pitches += l.Pitches;
        HomeRunsAllowed += l.HomeRunsAllowed;
        VelocitySamples += l.VelocitySamples;
        VelocitySumKmh += l.VelocitySumKmh;
        MaxVelocityKmh = System.Math.Max(MaxVelocityKmh, l.MaxVelocityKmh);
        MaxStrikeOutsInGame = System.Math.Max(MaxStrikeOutsInGame, l.StrikeOuts);
        MaxOutsInGame = System.Math.Max(MaxOutsInGame, l.Outs);
        if (l.BattingAgainstByPitch is { } byPitch)
            foreach (var (type, line) in byPitch)
                AddPitchType(type, line.AtBats, line.Hits, line.HomeRuns);
    }

    /// <summary>別の累積投手成績を合算する（大会別アーカイブの秋合算＝県/地区/神宮, issue #77）。</summary>
    public void Merge(PitchingStatLine o)
    {
        Games += o.Games;
        GamesStarted += o.GamesStarted;
        Outs += o.Outs;
        BattersFaced += o.BattersFaced;
        Hits += o.Hits;
        Runs += o.Runs;
        EarnedRuns += o.EarnedRuns;
        StrikeOuts += o.StrikeOuts;
        Walks += o.Walks;
        HitBatters += o.HitBatters;
        Pitches += o.Pitches;
        HomeRunsAllowed += o.HomeRunsAllowed;
        VelocitySamples += o.VelocitySamples;
        VelocitySumKmh += o.VelocitySumKmh;
        MaxVelocityKmh = System.Math.Max(MaxVelocityKmh, o.MaxVelocityKmh);
        MaxStrikeOutsInGame = System.Math.Max(MaxStrikeOutsInGame, o.MaxStrikeOutsInGame);
        MaxOutsInGame = System.Math.Max(MaxOutsInGame, o.MaxOutsInGame);
        foreach (var (type, line) in o.BattingAgainstByPitch)
            AddPitchType(type, line.AtBats, line.Hits, line.HomeRuns);
    }

    private void AddPitchType(PitchType type, int atBats, int hits, int homeRuns)
    {
        if (!_byPitch.TryGetValue(type, out var a)) { a = new PitchTypeAccum(); _byPitch[type] = a; }
        a.AtBats += atBats;
        a.Hits += hits;
        a.HomeRuns += homeRuns;
    }

    /// <summary>
    /// セーブ復元専用（issue #507・<see cref="Saves.StatsSaves"/> だけが使う）。生カウンタを直接据える。
    /// 球種別内訳は <see cref="RestorePitchType"/> を続けて呼ぶ（引数順は書き出しと一致させる）。
    /// </summary>
    internal void Restore(int games, int gamesStarted, int outs, int battersFaced,
        int hits, int runs, int earnedRuns, int strikeOuts, int walks, int hitBatters, int pitches,
        int homeRunsAllowed)
    {
        Games = games;
        GamesStarted = gamesStarted;
        Outs = outs;
        BattersFaced = battersFaced;
        Hits = hits;
        Runs = runs;
        EarnedRuns = earnedRuns;
        StrikeOuts = strikeOuts;
        Walks = walks;
        HitBatters = hitBatters;
        Pitches = pitches;
        HomeRunsAllowed = homeRunsAllowed;
    }

    /// <summary>セーブ復元専用: 球速の記録とキャリアハイ（設計書06 §3.2b）。<see cref="Restore"/> の後に呼ぶ。</summary>
    internal void RestorePhysical(int velocitySamples, double velocitySumKmh, double maxVelocityKmh,
        int maxStrikeOutsInGame, int maxOutsInGame)
    {
        VelocitySamples = velocitySamples;
        VelocitySumKmh = velocitySumKmh;
        MaxVelocityKmh = maxVelocityKmh;
        MaxStrikeOutsInGame = maxStrikeOutsInGame;
        MaxOutsInGame = maxOutsInGame;
    }

    /// <summary>セーブ復元専用: 球種別の被打内訳を1件据える（<see cref="AddPitchType"/> への内部委譲）。</summary>
    internal void RestorePitchType(PitchType type, int atBats, int hits, int homeRuns)
        => AddPitchType(type, atBats, hits, homeRuns);

    private static IReadOnlyDictionary<PitchType, PitchTypeBattingLine> ToBattingLines(Dictionary<PitchType, PitchTypeAccum> src)
    {
        var result = new Dictionary<PitchType, PitchTypeBattingLine>(src.Count);
        foreach (var (type, a) in src)
            result[type] = new PitchTypeBattingLine(a.AtBats, a.Hits, a.HomeRuns);
        return result;
    }

    private sealed class PitchTypeAccum { public int AtBats, Hits, HomeRuns; }
}
