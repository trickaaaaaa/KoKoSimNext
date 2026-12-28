using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Match.Tactics;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// GameResult のダイジェスト（決定論ゲート用）。試合の流れ（スコア・イニング別得点・全打席のログ・1球ごとの球種/球速/コース）と
/// 主な成績（打者: 打席・安打・二三塁打・本塁打・打点・四球・三振／投手: アウト・対戦打者・被安打・失点・奪三振・四球・球数／
/// 守備・走塁のカウンタの一部）を正規化した文字列へ落とし、SHA256 で固定する。流れが1ビットでも動けば検出する。
/// <b>入っていないもの</b>: 暴投の数・コールド・先の走者だけの封殺・個人の得点/盗塁/死球/犠打/犠飛・自責点・被本塁打・
/// 打席ごとの塁とアウト・一・二塁の重盗の数。これらは流れが同じまま<b>数え方だけ</b>を変えても指紋が動かない
/// ＝そうした変更は tools/needs-heavy.sh が「不要」と答えるので、毎日の全 Heavy で初めて見つかることがある（issue #3090）。
/// （設計者Claude指示: 打席単位ステップ化の決定論ゲート。1シードでも不一致なら no-go）
/// </summary>
public static class GameResultDigest
{
    public static string Sha256Of(GameResult r)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(Canonical(r)));
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public static string Canonical(GameResult r)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(string.Create(c, $"{r.AwayName}|{r.HomeName}|A{r.AwayRuns}|H{r.HomeRuns}|IP{r.InningsPlayed}|TP{r.TotalPitches}|PC{r.PitcherChanges}"));
        sb.AppendLine(string.Create(c, $"sub{r.AwaySubstitutions}/{r.HomeSubstitutions} hpo{r.HomePlayOuts} tpo{r.ThirdPlayOuts} dp{r.DoublePlayCount} fc{r.FieldersChoiceCount} d3{r.DroppedThirdStrikeCount} eea{r.ErrorExtraAdvanceCount} iw{r.IntentionalWalkCount} ds3{r.DoubleStealThirdBreakCount}"));
        sb.AppendLine(string.Create(c, $"lineA:{string.Join(",", r.AwayLineScore)} lineH:{string.Join(",", r.HomeLineScore)} hits{r.AwayHits}/{r.HomeHits} err{r.AwayErrors}/{r.HomeErrors}"));
        sb.AppendLine(string.Create(c, $"tacA:{TallyText(r.AwayTactics)} tacH:{TallyText(r.HomeTactics)}"));

        foreach (var e in r.Log)
        {
            sb.AppendLine(string.Create(c, $"L {e.Inning}{(e.IsTop ? 'T' : 'B')} {e.BatterName} {e.Result} r{e.RunsScored}"));
            // PitchLog（設計書15 §3.2）: 1球ごとの実データをdigest対象に含める。Trajectoryは観測コスト切替
            // （CaptureTimeline ON/OFF）でハッシュが動かないよう対象外（弾道は観測専用で判定に無関係）。
            if (e.PitchLog is { } log)
                foreach (var p in log)
                    sb.AppendLine(string.Create(c,
                        $"P {p.Kind}{p.BallsAfter}-{p.StrikesAfter} {p.PitchType} v{p.VelocityKmh:F2} x{p.LocationX:F3} y{p.LocationY:F3}"));
        }

        AppendBatting(sb, c, "AB", r.AwayBatting);
        AppendBatting(sb, c, "HB", r.HomeBatting);
        AppendPitching(sb, c, "AP", r.AwayPitching);
        AppendPitching(sb, c, "HP", r.HomePitching);
        return sb.ToString();
    }

    // 集計の項目は record の文字列のまま入れている＝項目を足すと全試合の指紋が変わり、結果が変わった試合が見分けられなくなる。
    // 後から足した項目（一・二塁の重盗・issue #2430。盗塁の数に表れる）は入れない。
    private static string TallyText(TacticsTally t)
    {
        var text = t.ToString();
        var added = text.IndexOf($", {nameof(TacticsTally.DoubleStealAttempts)} = ", System.StringComparison.Ordinal);
        return added < 0 ? text : text[..added] + " }";
    }

    private static void AppendBatting(StringBuilder sb, CultureInfo c, string tag, IReadOnlyList<BattingLine> lines)
    {
        foreach (var b in lines)
            sb.AppendLine(string.Create(c, $"{tag} {b.Order} {b.Position} {b.Name} pa{b.PlateAppearances} ab{b.AtBats} h{b.Hits} 2b{b.Doubles} 3b{b.Triples} hr{b.HomeRuns} rbi{b.Rbi} bb{b.Walks} so{b.StrikeOuts} id{b.SourceId}"));
    }

    private static void AppendPitching(StringBuilder sb, CultureInfo c, string tag, IReadOnlyList<PitchingLine> lines)
    {
        foreach (var p in lines)
            sb.AppendLine(string.Create(c, $"{tag} {p.Name} o{p.Outs} bf{p.BattersFaced} h{p.Hits} r{p.Runs} so{p.StrikeOuts} bb{p.Walks} np{p.Pitches} id{p.SourceId}"));
    }
}

/// <summary>
/// 決定論ゲートの代表対戦カード（avg/tactics/modern/pitch-tactics/messenger/dh-weather/varied の7枚）＋シード列。全カード×全シードの
/// GameResult ダイジェストが一致することを保証する（統計テストが触る主要コードパスを網羅）。
/// </summary>
public static class DeterminismCards
{
    /// <summary>最低50シード。</summary>
    public static IEnumerable<ulong> Seeds()
    {
        for (ulong s = 1; s <= 50; s++) yield return s;
    }

    /// <summary>代表カード名。</summary>
    public static readonly string[] CardNames = { "avg", "tactics", "modern", "pitch-tactics", "messenger", "dh-weather", "varied" };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, ulong), System.Lazy<GameResult>> SharedRuns = new();

    /// <summary>
    /// <see cref="Run"/> の結果をカード×シードごとに1回だけ作って複数のテストで使い回す（読むだけ用）。
    /// 返す GameResult は共有なので、書き換えるテストはここを使わず <see cref="Run"/> を呼ぶこと。
    /// </summary>
    public static GameResult RunShared(string card, ulong seed)
        => SharedRuns.GetOrAdd((card, seed), k => new System.Lazy<GameResult>(() => Run(k.Item1, k.Item2))).Value;

    /// <param name="mod">試合条件（<see cref="GameContext"/>）を加工する口（既定は何もしない）。観測を入れても結果が変わらないことを全カードで確かめるため（issue #3070）。</param>
    public static GameResult Run(string card, ulong seed, System.Func<GameContext, GameContext>? mod = null)
    {
        mod ??= c => c;
        var rng = new Xoshiro256Random(seed);
        switch (card)
        {
            case "avg":
                return GameEngine.Play(Team("A"), Team("H"), mod(new GameContext()), rng);
            case "tactics":
                return GameEngine.Play(
                    Team("A") with { Tactics = new StandardTacticsBrain() },
                    Team("H") with { Tactics = new StandardTacticsBrain() },
                    mod(new GameContext()), rng);
            case "modern":
                return GameEngine.Play(Team("A"), Team("H"),
                    mod(new GameContext { TieBreakEnabled = true, TieBreakStartInning = 10, MercyRuleEnabled = true }), rng);
            case "pitch-tactics":
                // 設計書15 Phase C-2: 1球采配（IPitchTacticsBrain）専用の決定論回帰アンカー。
                // ティア/采配能力を高めに設定し、AI三層を通しても1球采配が確実に発動する構成にする。
                var profile = new AiProfile(TacticalSense: 85, TierRank: 6, SchoolStyle.Standard);
                return GameEngine.Play(
                    Team("A") with { Tactics = new AiTacticsBrain(profile) },
                    Team("H") with { Tactics = new AiTacticsBrain(profile) },
                    mod(new GameContext()), rng);
            case "messenger":
                return RunMessenger(seed, mod(new GameContext()));
            case "dh-weather":
                // issue #1232: 他のカードは天候なし・既定球場・DHなし・球数制限なしで、これらの経路だけを変える
                // 変更が指紋をすり抜けていた（tools/needs-heavy.sh は「Match/ だけで指紋が不変なら Heavy 不要」と判定する）。
                // DH・天候（真夏の分布）・左右非対称の球場・低い球数上限・タイブレークを1枚にまとめて見張る。
                return RunDhWeather(seed, mod(DhWeatherContext));
            case "varied":
                // issue #2711: 他のカードの選手はほぼ全員が効きの不動点（平均）にいるので、能力の取り違えや
                // 係数の掛け違いが結果に出ない。能力・特殊能力・校風を全部ばらばらにした1枚で見張る。
                return RunVaried(seed, ctx: mod);
            default:
                throw new System.ArgumentOutOfRangeException(nameof(card), card, "unknown card");
        }
    }

    /// <summary>
    /// 伝令役の人選（issue #716/#721）の決定論アンカー。控えの学年・統率傾向・性格をばらけさせ、受け手（投手・打者）にも
    /// 学年を付ける＝誰を走らせるかで落ち着き倍率が変わる試合にする。采配能力85の AI 同士＝伝令を使い、最適な控えを選ぶ。
    /// 他のカードの控えは全員中立（学年0・統率50・性格なし）で、伝令役の係数が常に1.0＝このカードだけが人選を見張る。
    /// ctx を差し替えられるのは「係数を中立にすると digest が変わる」ことを確かめるため。
    /// </summary>
    public static GameResult RunMessenger(ulong seed, GameContext ctx)
    {
        var profile = new AiProfile(TacticalSense: 85, TierRank: 6, SchoolStyle.Standard);
        return GameEngine.Play(
            MessengerTeam("A") with { Tactics = new AiTacticsBrain(profile) },
            MessengerTeam("H") with { Tactics = new AiTacticsBrain(profile) },
            ctx, new Xoshiro256Random(seed));
    }

    private static Team MessengerTeam(string name)
    {
        var t = Team(name);
        var grades = new[] { 3, 2, 1, 3, 2, 1, 3, 2, 2 };
        var order = new List<Player>();
        for (var i = 0; i < t.BattingOrder.Count; i++)
            order.Add(t.BattingOrder[i] with { Grade = grades[i], Mental = 40 - D });
        var reserves = new List<Player>
        {
            (t.Reserves[0] with { Grade = 1, Leadership = 30 }).WithAxes(Personality.Introvert),
            (t.Reserves[1] with { Grade = 2, Leadership = 55 }).WithAxes(Personality.MoodMaker),
            (t.Reserves[2] with { Grade = 3, Leadership = 80 }).WithAxes(Personality.HotBlood),
            (t.Reserves[3] with { Grade = 2, Leadership = 45 }).WithAxes(Personality.LoneWolf),
        };
        return t with { BattingOrder = order, Reserves = reserves };
    }

    // 能力は表示Lv（issue #1080: 今の物差しの値 −Δ）。指紋は物差しを下げる前と同じ試合＝今の物差しで50の選手。
    private const int D = AbilityScale.Delta;

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 50 - D, Power = 50 - D, LaunchTendency = 50, Discipline = 50 - D,
        Speed = 50 - D, ArmStrength = 50 - D, Fielding = 50 - D, Catching = 50 - D,
    };

    /// <summary>"dh-weather" カードの試合条件。球数上限 100 は単一試合でも先発が到達する値＝継投の強制経路を毎試合通す。</summary>
    public static readonly GameContext DhWeatherContext = new()
    {
        Weather = new WeatherCoefficients { Enabled = true },
        Field = new FieldGeometry { LeftFenceM = 91.0, RightFenceM = 100.0, CenterFenceM = 122.0, FenceHeightM = 2.5 },
        WeeklyPitchLimit = 100,
        TieBreakEnabled = true, TieBreakStartInning = 10,
    };

    /// <summary>"dh-weather" カード。ctx を差し替えられるのは、各条件が digest に効いていることを確かめるため。</summary>
    public static GameResult RunDhWeather(ulong seed, GameContext ctx, bool useDh = true)
    {
        Team Make(string n) => (useDh ? DhTeam(n) : Team(n)) with { Tactics = new StandardTacticsBrain() };
        return GameEngine.Play(Make("A"), Make("H"), ctx, new Xoshiro256Random(seed));
    }

    /// <summary>
    /// <see cref="Team"/> の DH 制版（"dh-weather" カード用）。9番の投手を打順から外して先発投手に回し、
    /// 代わりに打撃寄りの DH を9番に入れる。
    /// </summary>
    private static Team DhTeam(string name)
    {
        var t = Team(name);
        var order = new List<Player>(t.BattingOrder);
        var pitcher = order[8];
        order[8] = Pos(FieldPosition.FirstBase) with { Name = name + "DH", Contact = 60 - D, Power = 65 - D };
        return t with { BattingOrder = order, DhSlot = 8, StartingPitcher = pitcher };
    }

    /// <summary>
    /// "varied" カード（issue #2711）。両校の全員（打順・控え・投手）の能力を、選手ごと・能力ごとに違う値にし、特殊能力・
    /// 利き腕・投法・持ち球・校風もばらけさせる。値の載せ方は能力の台帳（<see cref="AbilityCatalog"/>）から引く＝
    /// <b>台帳に能力を足すと、このカードの指紋だけが変わる</b>（ほかの6カードが不変なら、作り直してよい）。
    /// </summary>
    /// <param name="edit">選手を1人ずつ書き換える口。能力を1つずつ動かして digest が変わることを確かめるため。</param>
    /// <param name="awayStyle">校風。両校で別のものにする。</param>
    /// <param name="homeStyle">校風。</param>
    /// <param name="ctx">試合条件を加工する口（既定は何もしない）。</param>
    public static GameResult RunVaried(ulong seed, System.Func<Player, int, Player>? edit = null,
        SchoolStyle awayStyle = SchoolStyle.SmallBall, SchoolStyle homeStyle = SchoolStyle.AceDependent,
        System.Func<GameContext, GameContext>? ctx = null)
        => GameEngine.Play(
            VariedTeam("A", 0, edit) with { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 80, TierRank: 6, awayStyle)) },
            VariedTeam("H", VariedTeamSize, edit) with { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 65, TierRank: 5, homeStyle)) },
            ctx is null ? new GameContext() : ctx(new GameContext()), new Xoshiro256Random(seed));

    /// <summary>1校の人数（打順9＋控え4）。</summary>
    public const int VariedTeamSize = 13;

    /// <summary>
    /// 選手 <paramref name="player"/>（両校の通し番号）の能力 <paramref name="ability"/>（台帳の並び）が、低い側0〜高い側1のどこか。
    /// 101（素数）で割るので、同じ選手の中で能力の値が揃わず、同じ能力でも選手ごとに違う。
    /// </summary>
    public static double VariedShare(int player, int ability) => (player * 37 + ability * 53 + 11) % 101 / 100.0;

    /// <summary>台帳の能力 <paramref name="ability"/> を、低い側0〜高い側1の位置 <paramref name="share"/> に置く。</summary>
    public static Player WithAbility(Player p, int ability, double share)
    {
        var d = AbilityCatalog.All[ability];
        return d.Apply(p, d.Low + (d.High - d.Low) * share);
    }

    // 試合で効く特殊能力を、投手用と野手用に分けて配る（反対どうしは Acquire が同じ選手に持たせない）。
    private static readonly Skill[] PitcherSkills =
    {
        Skill.SlowStarterPitch, Skill.SecondTimeThrough, Skill.EffectivelyWild, Skill.ClutchPitcher, Skill.ChokePitcher,
        Skill.QuickDelivery, Skill.SlowDelivery, Skill.Fireman, Skill.ShakyStart,
    };
    private static readonly Skill[] FielderSkills =
    {
        Skill.SlowStarterBat, Skill.Streaky, Skill.Grinder, Skill.ClutchHitter, Skill.ChokeHitter, Skill.OppositeFieldHitter,
        Skill.TeamBatting, Skill.Moodmaker, Skill.SpiritualPillar, Skill.Monster,
    };

    private static Team VariedTeam(string name, int first, System.Func<Player, int, Player>? edit)
    {
        var t = Team(name);
        var pitchers = 0;
        var fielders = 0;
        Player Vary(Player p, int i)
        {
            var isPitcher = p.Position == FieldPosition.Pitcher;
            var arm = i % 3;
            p = p with
            {
                Name = name + i, SourceId = i + 1, Grade = 1 + i % 3,
                Throws = p.Position is FieldPosition.FirstBase or FieldPosition.CenterField or FieldPosition.Pitcher && i % 2 == 0
                    ? Handedness.Left : Handedness.Right,
                Bats = i % 3 == 1 ? Handedness.Left : Handedness.Right,
                LeftExperiencePa = i * 9.0,
                Leadership = 20 + i * 5 % 61,
                PositionAptitudes = Enumerable.Range(0, System.Enum.GetValues(typeof(FieldPosition)).Length)
                    .Select(pos => pos == (int)p.Position ? 80 : 15 + (i * 7 + pos * 13) % 50).ToArray(),
                Pitching = p.Pitching with
                {
                    Style = arm switch { 0 => ThrowingStyle.Overhand, 1 => ThrowingStyle.Sidearm, _ => ThrowingStyle.Underhand },
                    Repertoire = VariedRepertoire(i),
                },
            };
            for (var k = 0; k < AbilityCatalog.All.Count; k++) p = WithAbility(p, k, VariedShare(i, k));
            // 球種ごとの制球の行は、掃引のために最後の変化球をその球種へ替える（HiddenTraitCatalog.Throwing）。台帳の順に掛けると
            // 最後の行の球種（スイーパー）に全員が揃ってしまうので、球種の並びだけ選手ごとの持ち球へ戻す（球の強さ・キレは掛けたまま・issue #3256）。
            if (p.Pitching is { } pa && pa.EffectiveRepertoire.Count == 3)
            {
                var types = VariedRepertoire(i);
                p = p with { Pitching = pa with { Repertoire = pa.EffectiveRepertoire.Select((s, j) => s with { Type = types[j].Type }).ToArray() } };
            }
            var pool = isPitcher ? PitcherSkills : FielderSkills;
            var n = isPitcher ? pitchers++ : fielders++;
            for (var s = n; s < pool.Length; s += isPitcher ? 3 : 5) p = p with { Skills = p.Skills.Acquire(pool[s]) };
            return edit is null ? p : edit(p, i);
        }
        var order = t.BattingOrder.Select((p, i) => Vary(p, first + i)).ToList();
        var reserves = t.Reserves.Select((p, i) => Vary(p, first + 9 + i)).ToList();
        return t with { BattingOrder = order, Reserves = reserves };
    }

    // 直球＋変化球2つ。変化球は選手ごとに違う組み合わせにする
    private static PitchSlot[] VariedRepertoire(int i)
    {
        PitchType[] breaking =
        {
            PitchType.Slider, PitchType.Curve, PitchType.Fork, PitchType.Changeup, PitchType.Shuuto, PitchType.Sinker,
            PitchType.Cutter, PitchType.TwoSeam, PitchType.SlowCurve, PitchType.Sweeper,
        };
        return new[] { PitchType.Fastball, breaking[i % breaking.Length], breaking[(i + 3) % breaking.Length] }
            .Select(type => new PitchSlot { Type = type, Power = AbilityScale.AverageDisplay, Sharpness = AbilityScale.AverageDisplay })
            .ToArray();
    }

    /// <summary>決定論ゲートの標準チーム（設計書17 F2 のシナリオテストからも同じ構成を使う）。</summary>
    public static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = KokoSim.Engine.Match.Game.TeamReserves.Merge(new[]
            {
                Pos(FieldPosition.Pitcher) with { Name = name + "R1", Pitching = PitcherAttributes.LeagueAverage },
                Pos(FieldPosition.Pitcher) with { Name = name + "R2", Pitching = PitcherAttributes.LeagueAverage },
            }, new[]
            {
                Pos(FieldPosition.FirstBase) with { Name = name + "PH", Contact = 55 - D },
                Pos(FieldPosition.SecondBase) with { Name = name + "PR", Speed = 70 - D },
            }),
        };
    }
}
