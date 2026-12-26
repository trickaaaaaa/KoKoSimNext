using System.Globalization;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>
/// 能力感度の掃引（issue #840）。**能力を1つだけ振って試合の結果が動くか**を、帯（balance-targets.yaml）とは別の目で見る。
///
/// <para>統計帯は「平均的なチーム同士の平均値」しか測らないので、「設計では効くはずの能力が結果を動かしていない／
/// 逆向きに効いている」は帯が全部緑のまま残る（#835 変化球が効かない／#837 遅い投手ほど打たれない／#838 盗塁AIが損をする）。</para>
///
/// <para>測り方: 全能力50の均一チーム同士（投手はストレート＋変化球2つ・ランク50）。能力を1つだけ 20 / 80 に振り、
/// **片方のチームだけ**変える。変えたチームの得点＝攻撃側の効果、相手の得点＝守備側の効果。
/// 両軍同時に振ると走力・調子・精神力のように攻守両方に効く能力が打ち消し合って測れない。
/// 後攻の9回裏は勝っていると省略されるので、変えたチームの先攻・後攻は試合ごとに入れ替える（偶数番=先攻）。</para>
///
/// <para>決定論: 乱数ストリームは逐次 Fork で事前確定、チームは乱数を使わず試合ローカルな状態は <see cref="GameEngine.Play"/> が作り、
/// 集計は整数加算のみ＝実行順序・スレッド数に依らず同シード同結果。</para>
/// </summary>
public static class AbilitySweep
{
    /// <summary>低い側・高い側の水準（今の物差しの Lv）。基準は全員 50。値は能力の台帳（<see cref="AbilityCatalog"/>）と共通。</summary>
    public const int LowLevel = AbilityCatalog.LowLevel;
    public const int HighLevel = AbilityCatalog.HighLevel;
    public const int BaseLevel = AbilityCatalog.BaseLevel;

    /// <summary>最速の梯子（km/h）。基準の Lv50 は 132km/h。</summary>
    public static readonly double[] VelocityLadderKmh = { 100, 110, 120, 130, 140, 150 };

    /// <summary>
    /// 1能力の掃引条件。値の単位は能力によって Lv か km/h。<paramref name="Prelude"/> は 20 / 80 を振る前に
    /// 範囲内の選手へ先に当てる下ごしらえ（全員50の世界では起きない状況を作る。例: 盗塁は走力80の走者でないと走る場面が来ない）。
    /// <paramref name="TeamPrelude"/> は選手を書き換えたあとのチームに当てる下ごしらえ（選手では作れない状況。例: 主将を置く）。
    /// </summary>
    public sealed record Condition(
        string Id, string Label, AbilityScope Scope, double Low, double High, string Unit,
        Func<Player, double, Player> Apply, Func<Player, Player>? Prelude = null,
        Func<Player, Player>? OpponentPrelude = null, Func<Team, Team>? TeamPrelude = null);

    // ── 集計 ──

    /// <summary>1チーム分の打撃側集計＋守備側の失策・継投（整数のみ＝並列マージ順に依らず決定論）。</summary>
    public sealed class Totals
    {
        public long Runs, Hits, PlateAppearances, AtBats, Strikeouts, Walks, HomeRuns;
        public long Errors, StealAttempts, StealSuccesses, SacrificeBunts, PitcherChanges;

        public void Merge(Totals o)
        {
            Runs += o.Runs; Hits += o.Hits; PlateAppearances += o.PlateAppearances; AtBats += o.AtBats;
            Strikeouts += o.Strikeouts; Walks += o.Walks; HomeRuns += o.HomeRuns;
            Errors += o.Errors; StealAttempts += o.StealAttempts; StealSuccesses += o.StealSuccesses;
            SacrificeBunts += o.SacrificeBunts; PitcherChanges += o.PitcherChanges;
        }
    }

    /// <summary>1条件の実測。<see cref="Focus"/>＝能力を変えたチーム、<see cref="Opponent"/>＝全員50のチーム。</summary>
    public sealed record Cell(string Id, string Label, double Value, int Games,
        Totals Focus, Totals Opponent, long DoublePlays, long WildPitches,
        AbilityMetricMatrix.MetricSet? Metrics = null, long CappedGames = 0)
    {
        private double Per(long v) => Games > 0 ? (double)v / Games : 0;
        private static double Rate(long n, long d) => d > 0 ? (double)n / d : 0;

        /// <summary>自軍得点/試合（攻撃側の効果）。</summary>
        public double RunsFor => Per(Focus.Runs);
        /// <summary>相手得点/試合（守備側の効果）。</summary>
        public double RunsAgainst => Per(Opponent.Runs);
        public double HitsFor => Per(Focus.Hits);
        public double HitsAgainst => Per(Opponent.Hits);
        /// <summary>自軍打者の三振率／自軍投手が取った三振率（相手打者の三振率）。</summary>
        public double BatterStrikeoutRate => Rate(Focus.Strikeouts, Focus.PlateAppearances);
        public double PitcherStrikeoutRate => Rate(Opponent.Strikeouts, Opponent.PlateAppearances);
        public double BatterWalkRate => Rate(Focus.Walks, Focus.PlateAppearances);
        public double PitcherWalkRate => Rate(Opponent.Walks, Opponent.PlateAppearances);
        public double BatterHomeRunRate => Rate(Focus.HomeRuns, Focus.PlateAppearances);
        /// <summary>自軍の打率／相手の打率（安打÷打数）。</summary>
        public double BatterAverage => Rate(Focus.Hits, Focus.AtBats);
        public double OpponentAverage => Rate(Opponent.Hits, Opponent.AtBats);
        public double PitcherHomeRunRate => Rate(Opponent.HomeRuns, Opponent.PlateAppearances);
        public double ErrorsFor => Per(Focus.Errors);
        public double StealAttemptsFor => Per(Focus.StealAttempts);
        public double StealAttemptsAgainst => Per(Opponent.StealAttempts);
        public double StealSuccessRateFor => Rate(Focus.StealSuccesses, Focus.StealAttempts);
        public double StealSuccessRateAgainst => Rate(Opponent.StealSuccesses, Opponent.StealAttempts);
        public double SacrificeBuntsFor => Per(Focus.SacrificeBunts);
        public double DoublePlaysPerGame => Per(DoublePlays);
        public double WildPitchesPerGame => Per(WildPitches);
        public double PitcherChangesFor => Per(Focus.PitcherChanges);
    }

    /// <summary>掃引の全結果。</summary>
    public sealed record Result(
        int Games, ulong Seed, Cell Baseline,
        IReadOnlyList<(Condition Condition, Cell Low, Cell High)> Abilities,
        IReadOnlyList<Cell> VelocityLadder,
        IReadOnlyList<Cell> Repertoire,
        IReadOnlyList<(Condition Condition, IReadOnlyList<Cell> Ladder)>? MetricLadders = null)
    {
        /// <summary>段ごとのセル（<c>--metrics</c> のときだけ。無ければ空）。</summary>
        public IReadOnlyList<(Condition Condition, IReadOnlyList<Cell> Ladder)> Ladders
            => MetricLadders ?? Array.Empty<(Condition, IReadOnlyList<Cell>)>();
    }

    // ── 条件の定義 ──

    /// <summary>
    /// 掃引の値（20/50/80）は今の物差しの Lv（issue #1080）。選手には表示Lv（−Δ）で載せ、試合の入口が +Δ して戻す＝
    /// 能力感度の測り方は物差しを下げる前と同じ。弾道・性格・km/h は物差しの外なのでそのまま。
    /// </summary>
    private static int Disp(double v) => AbilityCatalog.Disp(v);

    private static Condition C(string id, string label, AbilityScope scope, Func<Player, double, Player> apply,
        double low = LowLevel, double high = HighLevel, string unit = AbilityCatalog.LvUnit, Func<Player, Player>? prelude = null,
        Func<Player, Player>? opponentPrelude = null)
        => new(id, label, scope, low, high, unit, apply, prelude, opponentPrelude);

    /// <summary>能力の台帳の1行を掃引の条件にする（Id・範囲・水準・当て方はそのまま）。</summary>
    public static Condition FromAbility(AbilityDefinition a)
        => new(a.Id, a.Label, a.Scope, a.Low, a.High, a.Unit, a.Apply);

    /// <summary>特殊能力の有無を振る条件の単位（低=なし／高=あり。issue #907）。</summary>
    public const string SkillUnit = "skill";

    /// <summary>
    /// 特殊能力の有無（issue #907）。低い側＝持たない／高い側＝持つ。<paramref name="prelude"/> は能力の下ごしらえ
    /// （例: チャンス○×は精神力の低い打線でないと差が出ない）。
    /// </summary>
    private static Condition S(string id, string label, AbilityScope scope, Skill skill, Func<Player, Player>? prelude = null,
        Func<Team, Team>? teamPrelude = null)
        => new(id, label, scope, 0, 1, SkillUnit,
            (p, v) => v > 0 ? p with { Skills = new SkillSet(p.Skills.Visible.Append(skill), p.Skills.Hidden) } : p,
            prelude, TeamPrelude: teamPrelude);

    /// <summary>左右対応（#2050）を相手が全員左投手（右打者の反対側）の試合で振る場面。</summary>
    private static Condition SameSideOpposite()
    {
        var a = HiddenTraitCatalog.ToAbility(HiddenTraitCatalog.BatterSameSidePitcher);
        return C(a.Id + "_vs_opposite", "打者:左右対応（相手が全員左投手＝反対側）", a.Scope, a.Apply, a.Low, a.High, a.Unit,
            opponentPrelude: p => p.Position == FieldPosition.Pitcher ? p with { Throws = Handedness.Left } : p);
    }

    /// <summary>
    /// 左右の得意・苦手（投手・#2073）を相手の打者が全員左打ち（右投手の反対側）の試合で振る場面。
    /// 投手も打席に立つので、相手は投手を含めて全員を左打ちにする（1人でも右打ちが残ると同じ側の打席が混ざる）。
    /// </summary>
    private static Condition PitcherPlatoonOpposite()
    {
        var a = HiddenTraitCatalog.ToAbility(HiddenTraitCatalog.PitcherPlatoon);
        return C(a.Id + "_vs_opposite", "投手:左右の得意・苦手（相手が全員左打ち＝反対側）", a.Scope, a.Apply, a.Low, a.High, a.Unit,
            opponentPrelude: p => p with { Bats = Handedness.Left });
    }

    /// <summary>
    /// 場面（設計書25 §2.1）: 台帳の能力を「全員50の世界では起きない状況」や「一部の選手だけ」に当てる条件。
    /// 能力そのものは台帳にあるので、ここは当て方と下ごしらえだけを持つ。
    /// </summary>
    public static readonly IReadOnlyList<Condition> Scenes = new[]
    {
        C("steal_fast", "盗塁（走力80の走者）", AbilityScope.AllPlayers, (p, v) => p with { Steal = Disp(v) },
            prelude: p => p with { Speed = HighLevel - AbilityScale.Delta }),
        // バッテリーの相性の出発点（設計書23 §2.2・issue #933）: 捕手の統率と投手の素直さを同時に振る＝S0 だけが動く
        // （均一チームは学年0＝積み重ね B は0）。
        C("battery_affinity", "バッテリー:相性（捕手の統率×投手の素直さ）", AbilityScope.Battery, (p, v) =>
            p.Position == FieldPosition.Catcher ? p with { Leadership = (int)v } : p with { Receptiveness = (int)v }),
        // 投手センス（issue #1472）の球種の選び方は、ストレートと変化球の強さに差があるときだけ強い側へ寄せる
        // （均一チームは差が0＝台帳の pitcher_sense は試合が1ビットも変わらない）。ストレート70・変化球30の投手で測る。
        C("pitcher_sense_lopsided", "投手:投手センス（ストレート70・変化球30の投手）", AbilityScope.Pitchers,
            (p, v) => p with { PitcherSense = Disp(v) },
            prelude: p => AbilityCatalog.WithPitching(p, a => a with
            {
                Repertoire = AbilityCatalog.MapRepertoire(a, s => s.Type == PitchType.Fastball
                    ? s with { Power = Disp(70) }
                    : s with { Sharpness = Disp(30) }),
            })),
        // 走塁（進塁の判断）は、走力50の均一チームでは差が得点に出ない（台帳の baserunning は動かない）。走力80の走者で測る。
        C("baserunning_fast", "走塁（走力80の走者）", AbilityScope.AllPlayers, (p, v) => p with { Baserunning = Disp(v) },
            prelude: p => p with { Speed = HighLevel - AbilityScale.Delta }),
        // 投手センスの盗塁の読み（#1989）: 均一チームは誰も盗塁しない。相手に走力80・盗塁80の走者を置いて測る。
        C("pitcher_sense_vs_runners", "投手:投手センス（相手が走力80・盗塁80）", AbilityScope.Pitchers,
            (p, v) => p with { PitcherSense = Disp(v) },
            opponentPrelude: p => p with { Speed = HighLevel - AbilityScale.Delta, Steal = HighLevel - AbilityScale.Delta }),
        // 左右対応（#2050）の「反対側の投手では動かない」の見張り: 相手の投手を全員左投げにする（均一チームの打者は右打ち＝常に反対側）。
        // 台帳の行（同じ側の投手＝均一チームの右投手で測る）と同じ当て方・同じ ±2σ。効きが反対側に漏れなければ低い側と高い側は1ビットも同じ。
        SameSideOpposite(),
        // 左右の得意・苦手（投手・#2073）の「反対側の打者では動かない」の見張り: 相手の打者を全員左打ちにする（均一チームの投手は右投げ＝常に反対側）。
        // 台帳の行（同じ側の打者＝均一チームの右打者で測る）と同じ当て方・同じ 20／80。効きが反対側に漏れなければ低い側と高い側は1ビットも同じ。
        PitcherPlatoonOpposite(),
        C("catcher_arm", "捕手:肩", AbilityScope.Catcher, (p, v) => p with { ArmStrength = Disp(v) }),
        C("catcher_catching", "捕手:捕球", AbilityScope.Catcher, (p, v) => p with { Catching = Disp(v) }),
        C("pitcher_fielding", "投手:守備", AbilityScope.Pitchers, (p, v) => p with { Fielding = Disp(v) }),
    };

    /// <summary>
    /// 特殊能力の有無（issue #907）。精神力の下ごしらえは、チャンス/ピンチ○×が精神力50では低下が小さく差が見えにくいため。
    /// 掃引しない特殊能力は、理由つきでテスト（AbilityCatalogCoverageTests）の除外リストに載せる。
    /// </summary>
    public static readonly IReadOnlyList<(Skill Skill, Condition Condition)> Skills = new[]
    {
        (Skill.ClutchHitter, S("skill_clutch_hitter", "特:チャンス○（精神力20）", AbilityScope.AllPlayers, Skill.ClutchHitter, p => p with { Mental = LowLevel - AbilityScale.Delta })),
        (Skill.ChokeHitter, S("skill_choke_hitter", "特:チャンス×", AbilityScope.AllPlayers, Skill.ChokeHitter)),
        (Skill.OppositeFieldHitter, S("skill_opposite_field_hitter", "特:流し打ち", AbilityScope.AllPlayers, Skill.OppositeFieldHitter)),
        (Skill.TeamBatting, S("skill_team_batting", "特:つなぎの打撃", AbilityScope.AllPlayers, Skill.TeamBatting)),
        (Skill.ClutchPitcher, S("skill_clutch_pitcher", "特:ピンチ○（精神力20）", AbilityScope.Pitchers, Skill.ClutchPitcher, p => p with { Mental = LowLevel - AbilityScale.Delta })),
        (Skill.ChokePitcher, S("skill_choke_pitcher", "特:ピンチ×", AbilityScope.Pitchers, Skill.ChokePitcher)),
        (Skill.QuickDelivery, S("skill_quick_delivery", "特:クイック○", AbilityScope.Pitchers, Skill.QuickDelivery)),
        (Skill.SlowDelivery, S("skill_slow_delivery", "特:クイック×", AbilityScope.Pitchers, Skill.SlowDelivery)),
        (Skill.Fireman, S("skill_fireman", "特:火消し", AbilityScope.Pitchers, Skill.Fireman)),
        (Skill.ShakyStart, S("skill_shaky_start", "特:立ち上がり難", AbilityScope.Pitchers, Skill.ShakyStart)),
        // 試合内で積み上がる・傾向を変えるもの（均一チームでも効く）。
        (Skill.SlowStarterBat, S("skill_slow_starter_bat", "特:目慣れ", AbilityScope.AllPlayers, Skill.SlowStarterBat)),
        (Skill.Streaky, S("skill_streaky", "特:ムラっけ（平均は動かない両刃）", AbilityScope.AllPlayers, Skill.Streaky)),
        (Skill.Grinder, S("skill_grinder", "特:粘り打ち", AbilityScope.AllPlayers, Skill.Grinder)),
        (Skill.SlowStarterPitch, S("skill_slow_starter_pitch", "特:尻上がり", AbilityScope.Pitchers, Skill.SlowStarterPitch)),
        (Skill.SecondTimeThrough, S("skill_second_time_through", "特:打者一巡", AbilityScope.Pitchers, Skill.SecondTimeThrough)),
        (Skill.EffectivelyWild, S("skill_effectively_wild", "特:荒れ球", AbilityScope.Pitchers, Skill.EffectivelyWild)),
        (Skill.Monster, S("skill_monster", "特:怪物", AbilityScope.AllPlayers, Skill.Monster)),
        // 士気の底上げは負側（精神力50未満）だけに効く（PressureModel.Multiplier）＝精神力20の下ごしらえ。出場中の誰か1人でよい。
        (Skill.Moodmaker, S("skill_moodmaker", "特:ムードメーカー（精神力20）", AbilityScope.AllPlayers, Skill.Moodmaker,
            p => p with { Mental = LowLevel - AbilityScale.Delta })),
        // 精神的支柱は主将が持ったときだけ効く（CaptainPresenceMultiplier）。均一チームには主将がいない＝捕手を統率80の主将に据える
        // （なし側も同じ主将を置く＝差は支柱の有無だけ）。
        (Skill.SpiritualPillar, S("skill_spiritual_pillar", "特:精神的支柱（捕手が統率80の主将）", AbilityScope.Catcher, Skill.SpiritualPillar,
            p => p with { Leadership = HighLevel },
            teamPrelude: t => t with { Captain = t.BattingOrder.First(p => p.Position == FieldPosition.Catcher) })),
    };

    /// <summary>
    /// 掃引する条件の全部（Id は balance-targets.yaml の ability_sensitivity.abilities の鍵と一致）＝
    /// 能力の台帳（<see cref="AbilityCatalog.All"/>）＋場面＋特殊能力。能力は台帳に1行足せばここに自動で並ぶ。
    /// </summary>
    public static readonly IReadOnlyList<Condition> Conditions =
        AbilityCatalog.All.Select(FromAbility).Concat(Scenes).Concat(Skills.Select(s => s.Condition)).ToArray();

    // ── チーム ──

    private static readonly FieldPosition[] FieldSlots =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
        FieldPosition.CenterField, FieldPosition.RightField,
    };

    private static Player UniformPitcher(string name, int breakingBalls) => new()
    {
        Name = name,
        Position = FieldPosition.Pitcher,
        Pitching = new PitcherAttributes
        {
            MaxVelocityKmh = PitcherAttributes.VelocityKmhFromPhysicalLevel(BaseLevel),
            Control = BaseLevel - AbilityScale.Delta,
            StaminaPitches = PitcherAttributes.StaminaPitchesFromPhysicalLevel(BaseLevel),
            PitchRank = BaseLevel - AbilityScale.Delta,
            Repertoire = Repertoire(breakingBalls),
        },
    };

    private static PitchSlot[] Repertoire(int breakingBalls)
    {
        var all = new[]
        {
            PitchSlot.FastballOf(BaseLevel - AbilityScale.Delta),
            new PitchSlot { Type = PitchType.Slider, Power = BaseLevel - AbilityScale.Delta, Sharpness = BaseLevel - AbilityScale.Delta },
            new PitchSlot { Type = PitchType.Fork, Power = BaseLevel - AbilityScale.Delta, Sharpness = BaseLevel - AbilityScale.Delta },
        };
        return all.Take(1 + breakingBalls).ToArray();
    }

    /// <summary>全能力50の均一チーム（先発＋控え投手2人＝合成チームと同じ人数）。乱数を使わない。</summary>
    public static Team UniformTeam(string name, int breakingBalls = 2)
    {
        var order = new List<Player>(9);
        foreach (var pos in FieldSlots) order.Add(new Player { Name = pos.ToString(), Position = pos });
        order.Add(UniformPitcher(name + "先発", breakingBalls));
        var bullpen = new List<Player>
        {
            UniformPitcher(name + "中継ぎ", breakingBalls),
            UniformPitcher(name + "抑え", breakingBalls),
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, Reserves = bullpen };
    }

    private static bool InScope(AbilityScope scope, Player p) => scope switch
    {
        AbilityScope.AllPlayers => true,
        AbilityScope.Catcher => p.Position == FieldPosition.Catcher,
        AbilityScope.Pitchers => p.Position == FieldPosition.Pitcher,
        AbilityScope.Battery => p.Position is FieldPosition.Pitcher or FieldPosition.Catcher,
        _ => false,
    };

    /// <summary>範囲内の選手だけに <paramref name="apply"/> を適用したチームを返す（打順・控えの両方）。</summary>
    public static Team Mutate(Team t, AbilityScope scope, Func<Player, Player> apply)
    {
        Player Map(Player p) => InScope(scope, p) ? apply(p) : p;
        return t with
        {
            BattingOrder = t.BattingOrder.Select(Map).ToArray(),
            Reserves = t.Reserves.Select(Map).ToArray(),
        };
    }

    // ── 計測 ──

    /// <summary>
    /// 変えたチーム（<paramref name="focus"/>）と全員50のチーム（<paramref name="opponent"/>）を
    /// <paramref name="games"/> 試合戦わせる。先攻・後攻は試合ごとに入れ替える。
    /// </summary>
    public static Cell Measure(string id, string label, double value, Team focus, Team opponent,
        int games, ulong seed, string? coefficientsPath = null, bool metrics = false, IReadOnlySet<string>? stdErrIds = null,
        IReadOnlyCollection<string>? splitKeys = null)
        => MeasureWithPrefix(id, label, value, focus, opponent, games, 0, seed, coefficientsPath, metrics, stdErrIds, splitKeys).Full;

    /// <summary>
    /// <see cref="Measure"/> と同じ試合を回し、全試合の集計に加えて<b>先頭 <paramref name="prefixGames"/> 試合だけの集計</b>も返す
    /// （0 なら null）。試合 i の乱数は <c>Fork(i)</c>・合計は整数の和・指標は試合の順に集める＝先頭の集計は
    /// <c>Measure(games: prefixGames)</c> とビット単位で同じ（issue #2174・能力感度 1000試合と段の逆転 500試合の共有）。
    /// </summary>
    public static (Cell Full, Cell? Prefix) MeasureWithPrefix(string id, string label, double value, Team focus, Team opponent,
        int games, int prefixGames, ulong seed, string? coefficientsPath = null, bool metrics = false, IReadOnlySet<string>? stdErrIds = null,
        IReadOnlyCollection<string>? splitKeys = null)
    {
        if (prefixGames < 0 || prefixGames > games) throw new ArgumentOutOfRangeException(nameof(prefixGames));
        var ctx = GameSimulation.BuildContext(coefficientsPath) with { Weather = null };
        var brain = new StandardTacticsBrain(ctx.Tactics, ctx.Baserunning);
        // 指標を出すときは、変えたチームの全員に同じ ID を振ってチームを1人として数える（試合は変わらない）。
        var f = (metrics ? AbilityMetricMatrix.WithTeamId(focus) : focus) with { Tactics = brain };
        var logs = metrics ? new GameEventLog[games] : null;
        var o = opponent with { Tactics = brain };
        // 投げ方の行（E3・E6〜E8 の元・issue #2078 でリリースの高さの副指標 E7 を見るために足した）。実ゲームと同じ PitcherReleaseLines の1人の行。
        // チーム全員が同じ ID なので、チームの行（ベンチ入りの先頭）では野手の値になる＝投手（先発＝DH制の先発投手か打順の投手）の行を1つだけ載せる。
        var startingPitcher = metrics ? f.StartingPitcher ?? f.BenchEntry.FirstOrDefault(p => p.Position == FieldPosition.Pitcher) : null;
        IReadOnlyList<PitcherReleaseLine>? ReleasesOf(bool away)
            => startingPitcher is { } sp
                ? new[] { PitcherReleaseLines.Of(sp, away, AbilityMetricMatrix.TeamPlayerId, ctx.Pitching, ctx.Mound) }
                : Array.Empty<PitcherReleaseLine>();
        // 記録の見出しに、変えたチームの回転数の行（E2・E11・F5・F15 の分母）を載せる。実ゲームの記録（AnalyticsEventStore.Record）と
        // 同じ PitchSpinLines。相手（ID 無し）は行を持たない。先攻・後攻で向きが変わるので2通り作っておく。
        // 投げ方の行と同じく投手の行だけ（issue #2250: チームの行＝ベンチ入りの先頭の野手の回転数が載り、最速・球威を変えても E2 が動かなかった）。
        IReadOnlyList<PitchSpinLine>? SpinsOf(bool away)
            => startingPitcher is { } sp
                ? PitchSpinLines.Of(sp, away, AbilityMetricMatrix.TeamPlayerId, ctx.Pitching, ctx.Batting.AbilityEffect)
                : metrics ? Array.Empty<PitchSpinLine>() : null;
        var spinsAway = SpinsOf(true);
        var spinsHome = SpinsOf(false);
        var releasesAway = ReleasesOf(true);
        var releasesHome = ReleasesOf(false);

        var root = new Xoshiro256Random(seed);
        var forks = new IRandomSource[games];
        for (var i = 0; i < games; i++) forks[i] = root.Fork((ulong)i);

        var focusTotal = new Totals();
        var oppTotal = new Totals();
        long dp = 0, wp = 0, capped = 0;
        // 先頭の集計（prefixGames>0 のときだけ）。試合ごとの値を添字で持ち、終わってから先頭だけ足す（整数の和＝順序に依らない）。
        var perGame = prefixGames > 0 ? new (Totals F, Totals O, long Dp, long Wp, long Cap)[prefixGames] : null;
        Parallel.For(0, games,
            () => (F: new Totals(), O: new Totals(), Dp: 0L, Wp: 0L, Cap: 0L),
            (i, _, local) =>
            {
                var focusAway = AbilityMetricMatrix.FocusIsAway(i);
                var r = focusAway
                    ? GameEngine.Play(f, o, ctx, forks[i])
                    : GameEngine.Play(o, f, ctx, forks[i]);
                AddSide(local.F, r, away: focusAway);
                AddSide(local.O, r, away: !focusAway);
                if (logs is not null)
                    logs[i] = GameEventFactory.From(r, AbilityMetricMatrix.HeaderFor(i, focusAway) with
                    {
                        Spins = focusAway ? spinsAway! : spinsHome!,
                        Releases = focusAway ? releasesAway! : releasesHome!,
                    });
                // 延長上限まで行って決着しない試合（引き分け）＝極端な値で試合が終わらなくなっていないかの目安
                var capped1 = r.AwayRuns == r.HomeRuns
                              && Math.Max(r.AwayLineScore.Count, r.HomeLineScore.Count) >= ctx.MaxInnings ? 1L : 0L;
                if (perGame is not null && i < prefixGames)
                {
                    var gf = new Totals();
                    var go = new Totals();
                    AddSide(gf, r, away: focusAway);
                    AddSide(go, r, away: !focusAway);
                    perGame[i] = (gf, go, r.DoublePlayCount, r.WildPitchCount, capped1);
                }
                return (local.F, local.O, local.Dp + r.DoublePlayCount, local.Wp + r.WildPitchCount, local.Cap + capped1);
            },
            local =>
            {
                lock (focusTotal)
                {
                    focusTotal.Merge(local.F);
                    oppTotal.Merge(local.O);
                    dp += local.Dp;
                    wp += local.Wp;
                    capped += local.Cap;
                }
            });

        var set = logs is null ? null : AbilityMetricMatrix.Collect(logs, ctx.StrikeZone, stdErrIds, splitKeys);
        var full = new Cell(id, label, value, games, focusTotal, oppTotal, dp, wp, set, capped);
        if (perGame is null) return (full, null);

        var pf = new Totals();
        var po = new Totals();
        long pdp = 0, pwp = 0, pcap = 0;
        foreach (var g in perGame)
        {
            pf.Merge(g.F);
            po.Merge(g.O);
            pdp += g.Dp;
            pwp += g.Wp;
            pcap += g.Cap;
        }
        var pset = logs is null ? null : AbilityMetricMatrix.Collect(logs.Take(prefixGames).ToArray(), ctx.StrikeZone, stdErrIds, splitKeys);
        return (full, new Cell(id, label, value, prefixGames, pf, po, pdp, pwp, pset, pcap));
    }

    private static void AddSide(Totals t, GameResult r, bool away)
    {
        t.Runs += away ? r.AwayRuns : r.HomeRuns;
        t.Hits += away ? r.AwayHits : r.HomeHits;
        t.Errors += away ? r.AwayErrors : r.HomeErrors;
        foreach (var b in away ? r.AwayBatting : r.HomeBatting)
        {
            t.PlateAppearances += b.PlateAppearances;
            t.AtBats += b.AtBats;
            t.Strikeouts += b.StrikeOuts;
            t.Walks += b.Walks;
            t.HomeRuns += b.HomeRuns;
        }
        var tally = away ? r.AwayTactics : r.HomeTactics;
        t.StealAttempts += tally.StealAttempts;
        t.StealSuccesses += tally.StealSuccesses;
        t.SacrificeBunts += tally.SacrificeBunts;
        foreach (var e in r.PitchingChangeLog)
        {
            if (e.DefenseIsAway == away) t.PitcherChanges++;
        }
    }

    /// <summary>
    /// 全条件を測る。条件ごとのシードは同じ値を使う（共通乱数＝基準との差から試合ごとの運を一部取り除く）。
    /// <paramref name="only"/> を渡すとその Id の能力だけ測る（回帰テストは期待のある能力だけで足りる）。
    /// 最速の梯子は能力表の 110 / 150km/h と同じ条件を再利用する。
    /// <paramref name="stdErrIds"/> を渡すと指標の揺れはその Id の指標だけ見積もる（Heavy は <see cref="ExpectedMetricIds"/>。null＝全指標）。
    /// <paramref name="includeSeries"/> を false にすると最速の梯子と球種構成（能力に属さない系列）を測らず空で返す
    /// （CI で能力を分けて回すとき、系列を持つシャード以外で測り直さないため。能力の測定結果は変わらない・issue #2165）。
    /// </summary>
    public static Result Run(int games, ulong seed, string? coefficientsPath = null, IReadOnlySet<string>? only = null,
        bool metrics = false, int steps = LadderSteps, IReadOnlySet<string>? stdErrIds = null, IReadOnlyCollection<string>? splitKeys = null,
        bool includeSeries = true)
    {
        // 打ち間違いの Id は黙って空の表になる（issue #1232）ので、知らない Id があれば止める
        if (only is not null)
        {
            var unknown = only.Where(id => Conditions.All(c => c.Id != id)).ToList();
            if (unknown.Count > 0)
                throw new UsageException(
                    $"--only に知らない能力 Id: {string.Join(", ", unknown)}（使える Id: {string.Join(", ", Conditions.Select(c => c.Id))}）");
        }
        var opp = UniformTeam("相手校");
        var baseline = Measure("baseline", "基準（全員50）", BaseLevel, UniformTeam("自校"), opp, games, seed, coefficientsPath, metrics, stdErrIds, splitKeys);

        var abilities = new List<(Condition, Cell, Cell)>(Conditions.Count);
        var ladders = metrics ? new List<(Condition, IReadOnlyList<Cell>)>(Conditions.Count) : null;
        foreach (var c in Conditions)
        {
            if (only is not null && !only.Contains(c.Id)) continue;
            var opponent = c.OpponentPrelude is { } op ? Mutate(opp, AbilityScope.AllPlayers, op) : opp;
            Cell At(double v)
            {
                var team = Mutate(UniformTeam("自校"), c.Scope, p => c.Apply(c.Prelude?.Invoke(p) ?? p, v));
                return Measure(c.Id, c.Label, v, c.TeamPrelude?.Invoke(team) ?? team, opponent, games, seed, coefficientsPath, metrics, stdErrIds, splitKeys);
            }
            if (ladders is null)
            {
                abilities.Add((c, At(c.Low), At(c.High)));
                continue;
            }
            // 段は全部「書き換えたチーム」で測る（50 も基準を使い回さない＝設計書25 §3 の注意）。
            var cells = Levels(c, steps).Select(At).ToList();
            abilities.Add((c, cells[0], cells[^1]));
            ladders.Add((c, cells));
        }

        if (!includeSeries)
            return new Result(games, seed, baseline, abilities, Array.Empty<Cell>(), Array.Empty<Cell>(), ladders);

        var (ladder, repertoire) = Series(games, seed, coefficientsPath, baseline, abilities, ladders, opp);
        return new Result(games, seed, baseline, abilities, ladder, repertoire, ladders);
    }

    /// <summary>最速の梯子と球種構成（能力に属さない系列）。測った能力の段を使い回す。</summary>
    private static (List<Cell> Ladder, List<Cell> Repertoire) Series(int games, ulong seed, string? coefficientsPath, Cell baseline,
        List<(Condition, Cell, Cell)> abilities, List<(Condition, IReadOnlyList<Cell>)>? ladders, Team opp)
    {
        var velocity = Conditions.First(c => c.Id == "pitcher_velocity");
        var known = abilities.FirstOrDefault(a => a.Item1.Id == velocity.Id);
        var ladder = new List<Cell>(VelocityLadderKmh.Length);
        foreach (var kmh in VelocityLadderKmh)
        {
            var reused = ladders?.FirstOrDefault(x => x.Item1.Id == velocity.Id).Item2?.FirstOrDefault(cell => cell.Value == kmh && cell.Games == games);
            // 使い回すのは試合数が同じセルだけ（能力ごとの試合数 #2216 で少ないセルを使うと、梯子の6点で試合数がそろわない・#3092）
            if (known.Item1 is not null && kmh == velocity.Low && known.Item2.Games == games) ladder.Add(known.Item2);
            else if (known.Item1 is not null && kmh == velocity.High && known.Item3.Games == games) ladder.Add(known.Item3);
            else if (reused is not null) ladder.Add(reused with { Id = "velocity_ladder", Label = "最速" });
            else
            {
                ladder.Add(Measure("velocity_ladder", "最速", kmh,
                    Mutate(UniformTeam("自校"), velocity.Scope, p => velocity.Apply(p, kmh)), opp, games, seed, coefficientsPath));
            }
        }

        var repertoire = new List<Cell>(3);
        for (var breaking = 0; breaking <= 2; breaking++)
        {
            if (breaking == 2)
            {
                repertoire.Add(baseline with { Id = "repertoire", Label = "変化球の本数", Value = 2 });
                continue;
            }
            repertoire.Add(Measure("repertoire", "変化球の本数", breaking,
                UniformTeam("自校", breaking), opp, games, seed, coefficientsPath));
        }
        return (ladder, repertoire);
    }

    /// <summary>
    /// 能力感度（両端だけ・<paramref name="games"/> 試合）と段の逆転（<paramref name="steps"/> 段・<paramref name="ladderGames"/> 試合）を
    /// 1回の掃引で作る（issue #2174）。段の両端は能力感度の両端の試合の先頭 <paramref name="ladderGames"/> 試合を使い回す
    /// （<see cref="MeasureWithPrefix"/>＝別々に回したときとビット単位で同じ）。段の途中だけを <paramref name="ladderGames"/> 試合で測る。
    /// 返す2つは、<see cref="Run"/>（steps: 2・<paramref name="games"/>）と <see cref="Run"/>（steps・<paramref name="ladderGames"/>・系列なし）と同じ値。
    /// <paramref name="ladderOnly"/> は <paramref name="only"/> に含まれること。
    /// <paramref name="gamesByAbility"/> は能力ごとの試合数（yaml の <c>games:</c>・issue #2216。無い能力は <paramref name="games"/>）。
    /// 少ない試合数は多い試合数の先頭と同じ試合（試合ごとに乱数を分けている）。段の逆転のある能力は <paramref name="ladderGames"/> 以上であること。
    /// 基準・最速の梯子・球種構成は <paramref name="games"/> のまま。
    /// </summary>
    public static (Result Sensitivity, Result Ladder) RunShared(int games, int ladderGames, ulong seed,
        IReadOnlySet<string> only, IReadOnlySet<string> ladderOnly, int steps = LadderSteps,
        IReadOnlySet<string>? stdErrIds = null, IReadOnlyCollection<string>? splitKeys = null, bool includeSeries = true,
        IReadOnlyDictionary<string, int>? gamesByAbility = null)
    {
        int GamesOf(string id) => gamesByAbility is not null && gamesByAbility.TryGetValue(id, out var g) ? g : games;
        var tooFew = ladderOnly.Where(id => GamesOf(id) < ladderGames).ToList();
        if (tooFew.Count > 0)
            throw new UsageException($"段の逆転のある能力は {ladderGames} 試合以上（先頭を使い回す）: " + string.Join(", ", tooFew));
        if (ladderOnly.Any(id => !only.Contains(id)))
            throw new UsageException("段の逆転の能力は能力感度の能力に含まれること: " + string.Join(", ", ladderOnly.Where(id => !only.Contains(id))));
        var unknown = only.Where(id => Conditions.All(c => c.Id != id)).ToList();
        if (unknown.Count > 0) throw new UsageException($"知らない能力 Id: {string.Join(", ", unknown)}");

        var opp = UniformTeam("相手校");
        var (baseline, ladderBaseline) = MeasureWithPrefix("baseline", "基準（全員50）", BaseLevel, UniformTeam("自校"), opp,
            games, ladderGames, seed, null, metrics: true, stdErrIds, splitKeys);

        var abilities = new List<(Condition, Cell, Cell)>();
        var twoStep = new List<(Condition, IReadOnlyList<Cell>)>();
        var ladderAbilities = new List<(Condition, Cell, Cell)>();
        var ladders = new List<(Condition, IReadOnlyList<Cell>)>();
        foreach (var c in Conditions)
        {
            if (!only.Contains(c.Id)) continue;
            var opponent = c.OpponentPrelude is { } op ? Mutate(opp, AbilityScope.AllPlayers, op) : opp;
            Team TeamAt(double v)
            {
                var team = Mutate(UniformTeam("自校"), c.Scope, p => c.Apply(c.Prelude?.Invoke(p) ?? p, v));
                return c.TeamPrelude?.Invoke(team) ?? team;
            }
            var inLadder = ladderOnly.Contains(c.Id);
            var ends = Levels(c, 2);
            var n = GamesOf(c.Id);
            var (low, lowPrefix) = MeasureWithPrefix(c.Id, c.Label, ends[0], TeamAt(ends[0]), opponent, n, inLadder ? ladderGames : 0, seed, null, true, stdErrIds, splitKeys);
            var (high, highPrefix) = MeasureWithPrefix(c.Id, c.Label, ends[^1], TeamAt(ends[^1]), opponent, n, inLadder ? ladderGames : 0, seed, null, true, stdErrIds, splitKeys);
            abilities.Add((c, low, high));
            twoStep.Add((c, new[] { low, high }));
            if (!inLadder) continue;

            var levels = Levels(c, steps);
            var cells = new List<Cell>(levels.Count);
            for (var k = 0; k < levels.Count; k++)
            {
                if (k == 0 && levels[k] == ends[0]) cells.Add(lowPrefix!);
                else if (k == levels.Count - 1 && levels[k] == ends[^1]) cells.Add(highPrefix!);
                else cells.Add(Measure(c.Id, c.Label, levels[k], TeamAt(levels[k]), opponent, ladderGames, seed, null, true, stdErrIds, splitKeys));
            }
            ladderAbilities.Add((c, cells[0], cells[^1]));
            ladders.Add((c, cells));
        }

        var ladderResult = new Result(ladderGames, seed, ladderBaseline!, ladderAbilities, Array.Empty<Cell>(), Array.Empty<Cell>(), ladders);
        if (!includeSeries)
            return (new Result(games, seed, baseline, abilities, Array.Empty<Cell>(), Array.Empty<Cell>(), twoStep), ladderResult);
        var (velocityLadder, repertoire) = Series(games, seed, null, baseline, abilities, twoStep, opp);
        return (new Result(games, seed, baseline, abilities, velocityLadder, repertoire, twoStep), ladderResult);
    }

    /// <summary>段の数（<c>--metrics</c>）。特殊能力の有無は2段。</summary>
    public const int LadderSteps = 5;

    /// <summary>
    /// 条件の段（低い側から高い側まで等間隔。5段なら Lv は 20/35/50/65/80、最速は 110〜150km/h の10km/h 刻み）。
    /// 特殊能力の有無は常に2段。<paramref name="steps"/>＝2 なら両端だけ（Heavy の向きの判定）。
    /// </summary>
    public static IReadOnlyList<double> Levels(Condition c, int steps = LadderSteps)
    {
        if (steps < 2) throw new ArgumentOutOfRangeException(nameof(steps), "段は2つ以上");
        return c.Unit == SkillUnit
            ? new[] { c.Low, c.High }
            : Enumerable.Range(0, steps).Select(i => c.Low + (c.High - c.Low) * i / (steps - 1)).ToArray();
    }

    // ── 判定 ──

    /// <summary>
    /// 1つの期待に対する判定。<paramref name="Invariant"/>（不変の期待・issue #2119）のときは <c>Effect</c>＝20→80 の差（符号つき）、
    /// <c>MinRuns</c>＝差の絶対値の上限（<see cref="MetricExpectation.MaxAbs"/>）で、|Effect| ≤ 上限なら合格。
    /// </summary>
    public sealed record Verdict(string Ability, string Side, double Effect, double MinRuns, bool Pass, int? KnownIssue, bool Invariant = false)
    {
        /// <summary>不合格の説明（Heavy の失敗メッセージ・レポート用）。</summary>
        public string Describe() => Invariant
            ? $"{Ability}/{Side}: 変わらないはずが 20→80 で {Effect:+0.000;-0.000;0.000}（上限 ±{MinRuns:0.000}）"
            : $"{Ability}/{Side}: 期待する向きに {Effect:+0.000;-0.000}（最低 {MinRuns:0.000}）";
    }

    /// <summary>
    /// 期待（balance-targets.yaml）に照らして判定する。<c>Effect</c> は「期待する向きに動いた量」＝
    /// 攻撃は (80の自軍得点−20の自軍得点)、守備は (20の相手得点−80の相手得点) を向きで符号合わせしたもの。
    /// 不変の指標（<c>expect: invariant</c>）は 20→80 の差そのもので、絶対値が <c>max_abs</c> を超えたら不合格（issue #2119）。
    /// </summary>
    public static IReadOnlyList<Verdict> Evaluate(Result result, AbilitySensitivityTargets targets)
    {
        var verdicts = new List<Verdict>();
        foreach (var (cond, low, high) in result.Abilities)
        {
            if (!targets.Abilities.TryGetValue(cond.Id, out var exp)) continue;
            if (exp.Offense is { } off)
            {
                verdicts.Add(Judge(targets, cond.Id, "offense", off, high.RunsFor - low.RunsFor));
            }
            if (exp.Defense is { } def)
            {
                verdicts.Add(Judge(targets, cond.Id, "defense", def, high.RunsAgainst - low.RunsAgainst));
            }
            foreach (var (metricId, m) in exp.Metrics)
            {
                if (low.Metrics is null || high.Metrics is null) continue;   // 指標を集めていない掃引（--metrics なし）
                var lv = MetricOf(low, metricId);
                var hv = MetricOf(high, metricId);
                // 値が出ない＝標本が足りない／その場面が起きない。期待を書いた以上は不合格（効果 NaN）にして気づかせる。
                var raw = lv is { } a && hv is { } b ? b - a : double.NaN;
                var side = MetricSide(metricId);
                var known = targets.KnownDefects.FirstOrDefault(d => d.Ability == cond.Id && d.Side == side);
                if (m.IsInvariant)
                {
                    verdicts.Add(new Verdict(cond.Id, side, raw, m.MaxAbs, !double.IsNaN(raw) && Math.Abs(raw) <= m.MaxAbs, known?.Issue, Invariant: true));
                    continue;
                }
                var effect = m.Expect == SensitivityDirection.Up ? raw : -raw;
                verdicts.Add(new Verdict(cond.Id, side, effect, m.Min, !double.IsNaN(effect) && effect >= m.Min, known?.Issue));
            }
        }
        return verdicts;
    }

    /// <summary>yaml の <c>games:</c> を書いた能力の試合数（issue #2216）。書いていない能力は載らない＝検査の既定。</summary>
    public static IReadOnlyDictionary<string, int> GamesByAbility(AbilitySensitivityTargets targets)
        => targets.Abilities.Where(a => a.Value.Games is not null).ToDictionary(a => a.Key, a => a.Value.Games!.Value);

    /// <summary>期待（balance-targets.yaml の <c>metrics:</c>）を書いた指標の Id（全能力の和集合）。Heavy が揺れを見積もる指標。</summary>
    public static IReadOnlySet<string> ExpectedMetricIds(AbilitySensitivityTargets targets)
        => targets.Abilities.Values.SelectMany(a => a.Metrics.Keys).ToHashSet(StringComparer.Ordinal);

    /// <summary>yaml の期待にある「指標×切り口」のキー（例 PC7@G16）。掃引はこれだけ切り口で絞った指標を足して出す。</summary>
    public static IReadOnlySet<string> SplitMetricKeys(AbilitySensitivityTargets? targets)
        => targets is null ? new HashSet<string>()
            : ExpectedMetricIds(targets).Where(Engine.Analytics.Metrics.MetricKeys.HasSplit).ToHashSet(StringComparer.Ordinal);

    /// <summary>指標の判定の Side（known_defects の side と同じ書き方）。</summary>
    public static string MetricSide(string metricId) => "metric:" + metricId;

    /// <summary>段の逆転の Side（known_defects の side と同じ書き方）。</summary>
    public static string LadderSide(string metricId) => "ladder:" + metricId;

    /// <summary>セルの指標の値（正常でなければ null）。</summary>
    public static double? MetricOf(Cell cell, string metricId)
        => cell.Metrics is { } m && m.Values.TryGetValue(metricId, out var v) && v.State == Engine.Analytics.Metrics.MetricState.Normal
            ? v.Value : null;

    /// <summary>
    /// 効いていない能力（設計書25 §2.4）: 台帳の能力で、20→80 で得点も指標もどれも揺れの3倍を超えて動かないもの。
    /// 期待の有無と関係なく掛ける。<c>inert_exempt</c>（均一チームでは効く状況が無い）に載せた能力は外す。指標を集めた掃引でだけ使う。
    /// </summary>
    public static IReadOnlyList<(string Ability, int? KnownIssue)> InertAbilities(Result r, AbilitySensitivityTargets targets)
    {
        var catalog = AbilityCatalog.All.Select(a => a.Id).ToHashSet();
        var list = new List<(string, int?)>();
        foreach (var (cond, low, high) in r.Abilities)
        {
            if (!catalog.Contains(cond.Id) || targets.InertExempt.ContainsKey(cond.Id)) continue;
            if (low.Metrics is null || high.Metrics is null) continue;
            if (!AbilityMetricMatrix.LooksInert(low, high)) continue;
            var known = targets.KnownDefects.FirstOrDefault(d => d.Ability == cond.Id && d.Side == "inert");
            list.Add((cond.Id, known?.Issue));
        }
        return list;
    }

    /// <summary>段の逆転の1件。</summary>
    public sealed record LadderReversal(string Ability, string MetricId, double From, double To, double Step, double Noise, int? KnownIssue);

    /// <summary>
    /// 段の逆転（設計書25 §2.4）: 期待を書いた指標が、隣り合う段で期待と逆向きに揺れの3倍（<see cref="AbilityMetricMatrix.MovedZ"/>）を超えて動いたところ。
    /// 揺れは両方の段の標準誤差を合わせたもの。どちらかの段に揺れが無い（値が出た組が足りない）指標は比べない（<see cref="AbilityMetricMatrix.Moves"/> と同じ）。
    /// <c>--metrics</c> の段（<see cref="Result.Ladders"/>）でだけ使う。不変の期待（向きが無い）は比べない（差は <see cref="Evaluate"/> が両端で見る）。
    /// 2σ だと、期待のある指標33個×隣り合う段4つ＝132回の比較で、σが10組の見積もり（t分布・自由度9）なぶん偶然の超えが
    /// 1回あたり約3.8%＝1回の実行で5件ほど出る。3σ（約0.7%）まで上げ、「動いた」の基準（無効化・表）とそろえた。
    /// </summary>
    public static IReadOnlyList<LadderReversal> LadderReversals(Result r, AbilitySensitivityTargets targets, double noiseZ = AbilityMetricMatrix.MovedZ)
    {
        var list = new List<LadderReversal>();
        foreach (var (cond, ladder) in r.Ladders)
        {
            if (ladder.Count < 3 || !targets.Abilities.TryGetValue(cond.Id, out var exp)) continue;
            foreach (var (metricId, m) in exp.Metrics)
            {
                if (m.IsInvariant) continue;
                var known = targets.KnownDefects.FirstOrDefault(d => d.Ability == cond.Id && d.Side == LadderSide(metricId));
                for (var i = 1; i < ladder.Count; i++)
                {
                    if (MetricOf(ladder[i - 1], metricId) is not { } a || MetricOf(ladder[i], metricId) is not { } b) continue;
                    if (StdErrOf(ladder[i - 1], metricId) is not { } se0 || StdErrOf(ladder[i], metricId) is not { } se1) continue;
                    var step = b - a;
                    var against = m.Expect == SensitivityDirection.Up ? -step : step;
                    var se = Math.Sqrt(Sq(se0) + Sq(se1));
                    if (against > noiseZ * se)
                        list.Add(new LadderReversal(cond.Id, metricId, ladder[i - 1].Value, ladder[i].Value, step, se, known?.Issue));
                }
            }
        }
        return list;
    }

    /// <summary>
    /// known_defects の書き間違い（空＝問題なし）。side は <c>offense</c>／<c>defense</c>／<c>inert</c>／<c>metric:指標Id</c>／<c>ladder:指標Id</c> のどれかで、
    /// その能力の期待（offense・defense・指標）が実在すること。組み合わせ（<c>pair</c>・鍵は <c>a+b</c>＝pairs に実在）と
    /// 極端な値（<c>extreme_low</c>／<c>extreme_high</c>・台帳の Id か <c>all</c>）も同じく実在を見る。どれとも一致しない行は外し忘れとして永久に検出されないので、日常ループで弾く。
    /// 梯子（<c>velocity_ladder</c>・<c>repertoire</c>）は能力の鍵だけで引くので side は見ない。
    /// </summary>
    public static IReadOnlyList<string> KnownDefectProblems(AbilitySensitivityTargets t)
    {
        var problems = new List<string>();
        var catalog = AbilityCatalog.All.Select(a => a.Id).ToHashSet();
        foreach (var d in t.KnownDefects)
        {
            var label = $"{d.Ability}/{d.Side}（#{d.Issue}）";
            if (d.Ability is "velocity_ladder" or "repertoire") continue;
            t.Abilities.TryGetValue(d.Ability, out var exp);
            switch (d.Side)
            {
                case "offense" when exp?.Offense is null:
                case "defense" when exp?.Defense is null:
                    problems.Add($"{label}: {d.Side} の期待が無い");
                    break;
                case "inert":
                    if (!catalog.Contains(d.Ability)) problems.Add($"{label}: 台帳に無い能力");
                    break;
                case AbilityPairSweep.KnownSide:
                    if (t.Pairs.All(p => p.Key != d.Ability)) problems.Add($"{label}: pairs に無い組（鍵は a+b）");
                    break;
                case AbilityExtremes.LowSide or AbilityExtremes.HighSide:
                    if (!catalog.Contains(d.Ability) && d.Ability != AbilityExtremes.AllId) problems.Add($"{label}: 台帳に無い能力（全部同時は {AbilityExtremes.AllId}）");
                    break;
                case "offense" or "defense":
                    break;
                default:
                    var isMetric = d.Side.StartsWith("metric:", StringComparison.Ordinal);
                    var isLadder = d.Side.StartsWith("ladder:", StringComparison.Ordinal);
                    if (!isMetric && !isLadder)
                        problems.Add($"{label}: side は offense／defense／inert／metric:指標Id／ladder:指標Id／pair／extreme_low／extreme_high のどれか");
                    else if (exp is null || !exp.Metrics.ContainsKey(d.Side[(d.Side.IndexOf(':') + 1)..]))
                        problems.Add($"{label}: その能力の指標の期待に無い指標Id");
                    break;
            }
        }
        return problems;
    }

    public static double? StdErrOf(Cell c, string metricId)
        => c.Metrics is { } m && m.StdErr.TryGetValue(metricId, out var se) ? se : null;
    private static double Sq(double x) => x * x;

    private static Verdict Judge(AbilitySensitivityTargets t, string ability, string side,
        SideExpectation exp, double rawDelta)
    {
        var effect = exp.Expect == SensitivityDirection.Up ? rawDelta : -rawDelta;
        var known = t.KnownDefects.FirstOrDefault(d => d.Ability == ability && d.Side == side);
        return new Verdict(ability, side, effect, exp.MinRuns, effect >= exp.MinRuns, known?.Issue);
    }

    /// <summary>
    /// 最速の梯子の失敗理由（空＝合格）。①1段上げて相手得点が雑音幅を超えて増える段（逆転）②最速の両端で
    /// 相手得点が <see cref="AbilitySensitivityTargets.VelocityLadderMinDrop"/> だけ下がらない。
    /// </summary>
    public static IReadOnlyList<string> VelocityLadderFailures(IReadOnlyList<Cell> ladder, AbilitySensitivityTargets t)
    {
        var bad = new List<string>();
        for (var i = 1; i < ladder.Count; i++)
        {
            var rise = ladder[i].RunsAgainst - ladder[i - 1].RunsAgainst;
            if (rise > t.NoiseRuns)
            {
                bad.Add($"{ladder[i - 1].Value:F0}→{ladder[i].Value:F0}km/h で相手得点 +{rise:F2}");
            }
        }
        var drop = ladder[0].RunsAgainst - ladder[^1].RunsAgainst;
        if (drop < t.VelocityLadderMinDrop)
        {
            bad.Add($"{ladder[0].Value:F0}→{ladder[^1].Value:F0}km/h で相手得点が {drop:F2} しか下がらない（最低 {t.VelocityLadderMinDrop:F2}）");
        }
        return bad;
    }

    /// <summary>球種構成の失敗理由（空＝合格）。変化球なし→2本で相手得点が <see cref="AbilitySensitivityTargets.RepertoireMinDrop"/> 以上下がること。</summary>
    public static IReadOnlyList<string> RepertoireFailures(IReadOnlyList<Cell> repertoire, AbilitySensitivityTargets t)
    {
        var drop = repertoire[0].RunsAgainst - repertoire[^1].RunsAgainst;
        return drop >= t.RepertoireMinDrop
            ? Array.Empty<string>()
            : new[] { $"ストレートのみ→変化球2本で相手得点が {drop:F2} しか下がらない（最低 {t.RepertoireMinDrop:F2}）" };
    }

    // ── レポート ──

    public static string Report(Result r, AbilitySensitivityTargets? targets = null)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# 能力感度の掃引（issue #840）");
        sb.AppendLine();
        sb.AppendLine(c, $"- シード: {r.Seed} / 1条件あたり {r.Games} 試合 / 得点の誤差はおよそ ±{3.2 / Math.Sqrt(r.Games):F2}（1σ）");
        if (targets is null) sb.AppendLine("- **期待との照合なし**（balance-targets.yaml を読んでいない。「NG が無い」ではなく照合そのものが省かれている）");
        sb.AppendLine("- 全能力50の均一チーム同士（投手はストレート＋変化球2つ・ランク50）。采配Brainあり。能力を1つだけ変え、**片方のチームだけ**に当てる");
        sb.AppendLine("- 自軍得点＝攻撃側の効果 / 相手得点＝守備側の効果。変えたチームの先攻・後攻は試合ごとに入れ替え（後攻の9回裏省略を避ける）");
        sb.AppendLine("- 併殺・暴投は両軍計（どちらの側のものか記録に無い）");
        sb.AppendLine();

        sb.AppendLine("## 能力 20 / 80（片側だけ変更）");
        sb.AppendLine();
        AppendHeader(sb);
        AppendRow(sb, r.Baseline, "基準（全員50）");
        foreach (var (cond, low, high) in r.Abilities)
        {
            AppendRow(sb, low, $"{cond.Label} {ValueLabel(cond, cond.Low)}");
            AppendRow(sb, high, $"{cond.Label} {ValueLabel(cond, cond.High)}");
        }
        sb.AppendLine();

        sb.AppendLine("## 20 → 80 の差（自軍得点・相手得点）");
        sb.AppendLine();
        sb.AppendLine("| 能力 | 自軍得点Δ | 相手得点Δ |");
        sb.AppendLine("|---|---|---|");
        foreach (var (cond, low, high) in r.Abilities)
        {
            sb.AppendLine(c, $"| {cond.Label} | {high.RunsFor - low.RunsFor:+0.00;-0.00;0.00} | {high.RunsAgainst - low.RunsAgainst:+0.00;-0.00;0.00} |");
        }
        sb.AppendLine();

        sb.AppendLine("## 最速の梯子（投手だけ）");
        sb.AppendLine();
        AppendHeader(sb);
        foreach (var cell in r.VelocityLadder) AppendRow(sb, cell, $"最速 {cell.Value:F0}km/h");
        sb.AppendLine();

        sb.AppendLine("## 球種構成（投手だけ）");
        sb.AppendLine();
        AppendHeader(sb);
        foreach (var cell in r.Repertoire)
        {
            AppendRow(sb, cell, cell.Value == 0 ? "ストレートのみ" : $"ストレート＋変化球{cell.Value:F0}");
        }
        sb.AppendLine();

        if (targets is not null)
        {
            sb.AppendLine("## 期待（data/balance-targets.yaml ability_sensitivity）との照合");
            sb.AppendLine();
            sb.AppendLine("| 能力 | 側 | 期待する向きに動いた量（不変は 20→80 の差） | 最小の効き（不変は差の上限 ±） | 判定 |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var v in Evaluate(r, targets))
            {
                var mark = v.Pass
                    ? (v.KnownIssue is { } fixedIssue ? $"OK（既知 #{fixedIssue} は直った？除外から外す）" : "OK")
                    : v.KnownIssue is { } n ? $"NG（既知 #{n}）" : "**NG（新しい穴）**";
                var side = v.Side switch
                {
                    "offense" => "攻撃",
                    "defense" => "守備",
                    _ when v.Side.StartsWith("metric:", StringComparison.Ordinal) => "指標 " + MetricName(v.Side["metric:".Length..]),
                    _ => v.Side,
                };
                var isMetric = v.Side.StartsWith("metric:", StringComparison.Ordinal);
                var effect = double.IsNaN(v.Effect) ? "値なし" : v.Effect.ToString(isMetric ? "+0.000;-0.000;0.000" : "+0.00;-0.00;0.00", c);
                var limit = (v.Invariant ? "不変 ±" : "") + v.MinRuns.ToString(isMetric ? "0.000" : "0.00", c);
                sb.AppendLine(c, $"| {v.Ability} | {side} | {effect} | {limit} | {mark} |");
            }
            sb.AppendLine();
            AppendSeriesVerdict(sb, "最速の梯子", VelocityLadderFailures(r.VelocityLadder, targets), "velocity_ladder", targets);
            AppendSeriesVerdict(sb, "球種構成", RepertoireFailures(r.Repertoire, targets), "repertoire", targets);
            if (r.Abilities.Any(a => a.Low.Metrics is not null))
            {
                var inert = InertAbilities(r, targets);
                sb.AppendLine(inert.Count == 0
                    ? "- 効いていない能力（inert_exempt 以外）: なし"
                    : "- 効いていない能力（inert_exempt 以外）: " + string.Join("、", inert.Select(x => x.KnownIssue is { } n ? $"{x.Ability}（既知 #{n}）" : $"**{x.Ability}**")));
            }
            if (r.Ladders.Any(l => l.Ladder.Count >= 3))
            {
                var rev = LadderReversals(r, targets);
                sb.AppendLine(rev.Count == 0
                    ? "- 段の逆転: なし"
                    : "- 段の逆転: " + string.Join("、", rev.Select(x =>
                        $"{(x.KnownIssue is null ? "**" : "")}{x.Ability} {MetricName(x.MetricId)} {Fmt(x.From)}→{Fmt(x.To)} で {x.Step.ToString("+0.000;-0.000", c)}（揺れ {x.Noise.ToString("0.000", c)}）{(x.KnownIssue is { } n ? $"（既知 #{n}）" : "**")}")));
            }
        }
        return sb.ToString();
    }

    private static void AppendSeriesVerdict(StringBuilder sb, string title, IReadOnlyList<string> failures,
        string key, AbilitySensitivityTargets t)
    {
        if (failures.Count == 0) { sb.AppendLine($"- {title}: OK"); return; }
        var known = t.KnownDefects.FirstOrDefault(d => d.Ability == key);
        var tag = known is null ? "**NG（新しい穴）**" : $"NG（既知 #{known.Issue}）";
        sb.AppendLine($"- {title}: {tag} {string.Join(" / ", failures)}");
    }

    private static string MetricName(string id)
        => Engine.Analytics.Metrics.MetricCatalog.Default.Definitions.Any(d => d.Id == Engine.Analytics.Metrics.MetricKeys.MetricIdOf(id))
            ? Engine.Analytics.Metrics.MetricKeys.NameOf(Engine.Analytics.Metrics.MetricCatalog.Default, id) : id;

    private static string UnitSuffix(Condition cond) => cond.Unit == "Lv" ? "" : cond.Unit;

    private static string ValueLabel(Condition cond, double v)
        => cond.Unit == SkillUnit ? (v > 0 ? "あり" : "なし") : $"{Fmt(v)}{UnitSuffix(cond)}";

    private static string Fmt(double v) => v.ToString("0", CultureInfo.InvariantCulture);

    private static void AppendHeader(StringBuilder sb)
    {
        sb.AppendLine("| 条件 | 自軍得点 | 相手得点 | 自軍安打 | 相手安打 | 打者K% | 投手K% | 打者BB% | 投手BB% | 打者HR% | 被HR% | 失策 | 盗塁企図 自/相 | 盗塁成功率 自/相 | 犠打 | 併殺 | 暴投 | 継投 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
    }

    private static void AppendRow(StringBuilder sb, Cell x, string label)
    {
        var c = CultureInfo.InvariantCulture;
        sb.AppendLine(c,
            $"| {label} | {x.RunsFor:F2} | {x.RunsAgainst:F2} | {x.HitsFor:F2} | {x.HitsAgainst:F2}"
            + $" | {x.BatterStrikeoutRate:P1} | {x.PitcherStrikeoutRate:P1} | {x.BatterWalkRate:P1} | {x.PitcherWalkRate:P1}"
            + $" | {x.BatterHomeRunRate:P2} | {x.PitcherHomeRunRate:P2} | {x.ErrorsFor:F2}"
            + $" | {x.StealAttemptsFor:F2}/{x.StealAttemptsAgainst:F2} | {x.StealSuccessRateFor:P0}/{x.StealSuccessRateAgainst:P0}"
            + $" | {x.SacrificeBuntsFor:F2} | {x.DoublePlaysPerGame:F2} | {x.WildPitchesPerGame:F2} | {x.PitcherChangesFor:F2} |");
    }
}
