using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 大会展望の文を部品から組む（issue #784）。語彙は <see cref="PreviewPhrases"/>（data/preview-phrases.yaml）、
/// ここは「どの置き場から何番目を採るか」の規則だけを持つ。
///
/// <para><b>被らせない仕組み</b>: 文は3つの部品（置き場A×B×C）の組み合わせ。同じ置き場の組を使う学校・選手に、
/// 大会の中で<b>別々の通し番号 k</b> を振り、k を組み合わせ番号へ写す。写像は (k×P＋塩) mod M
/// （M＝3つの本数の積、P は M と互いに素）なので、k が M 未満なら別々の k は必ず別々の組み合わせになる。
/// 置き場の組が違う2校は、どれかの部品が別の置き場から来るので文が一致しない。
/// 材料の一文（<c>school.note.*</c>・<c>player.note.*</c>・issue #2099）は3部品の間に挟むだけ＝被らない保証は3部品が持つ。</para>
///
/// <para><b>材料は画面で見えるものだけ</b>（issue #2099）: 見える能力（台帳の <see cref="AbilityVisibility.Shown"/>）・
/// 見える特殊能力・最速（km/h）・持ち球の数・学年・実際の成績。見えない能力（選球眼・弾道・性格・隠しスキル・
/// 才能上限・成長タイプ・怪物）は読まない。守備位置・投手適性・捕手のリード・打者の型も書かない。</para>
///
/// <para><b>決定論</b>: 乱数は使わない。塩は置き場の組と年度から FNV-1a で作る（<c>string.GetHashCode</c> は
/// 実行ごとに変わるので使わない）。同じ出場校・同じ年なら同じ文。年度が変われば同じ学校でも文が変わる。</para>
/// </summary>
internal static class PreviewWriter
{
    // M（多くても数千）と互いに素な大きな素数。
    private const ulong Stride = 1_000_003UL;

    // ===== 成績を材料にする舞台 =====

    /// <summary>
    /// 成績を材料にする舞台か（issue #2099）。県予選のあとの甲子園・秋の地区大会と神宮（この秋）・センバツ（秋の地区大会）。
    /// 県大会・秋の県大会・地区予選は開幕前に成績が無い（あっても大会の途中で文が変わる）ので使わない。
    /// </summary>
    internal static bool UsesStats(PreviewStage stage)
        => stage is PreviewStage.SummerKoshien or PreviewStage.Regional or PreviewStage.RegionalPlayoff or PreviewStage.Jingu or PreviewStage.SenbatsuKoshien;

    /// <summary>成績の文の頭（「県予選では3本塁打」の「県予選では」）。</summary>
    internal static string PeriodPhrase(PreviewStage stage) => stage switch
    {
        PreviewStage.SummerKoshien => "県予選では",
        // 地区大会に出ていない学校（21世紀枠）・県大会が地区大会を兼ねる東京・北海道もあるので、大会の呼び名は書かない（#3427）
        PreviewStage.SenbatsuKoshien => "秋の大会では",
        _ => "この秋は",
    };

    // ===== 学校の寸評 =====

    /// <summary>
    /// 出場校全体の寸評（書き出し＋特徴＋［材料］＋締め）。通し番号は「置き場の組」ごとに戦力順で振る
    /// ＝1校だけ欲しいとき（<see cref="TournamentPreviewBuilder.BuildRosterFor"/>）も全体を数えれば同じ文になる。
    /// 3部品の材料は格付け・順位・3軸・校風だけ（全出場校ぶん軽く出せる）。チームを組んだ学校だけ
    /// <paramref name="noteFor"/> が材料の一文（<see cref="SchoolNote"/>）を返し、特徴と締めの間に挟む。
    /// </summary>
    public static Dictionary<int, string> SchoolBlurbs(
        IReadOnlyList<School> ranked, IReadOnlyDictionary<int, TeamRating> ratings,
        IReadOnlyDictionary<int, ContenderMark> marks, PreviewStage stage, int yearIndex, PreviewPhrases phrases,
        System.Func<School, string?>? noteFor = null)
    {
        var result = new Dictionary<int, string>(ranked.Count);
        var counters = new Dictionary<string, int>();
        for (var i = 0; i < ranked.Count; i++)
        {
            var s = ranked[i];
            var r = ratings[s.Id];
            var band = Band(marks[s.Id], i + 1, ranked.Count);
            var league = stage.IsLeague() && band is "fav" or "cont" or "dark";
            var strength = band is "fav" or "cont" or "dark" or "upper" ? ".strong" : ".weak";
            var openKey = league ? "school.open.league." + band : "school.open." + band;
            var profile = Profile(r);
            // 「凹凸が無い」は強い学校なら穴が無い、弱い学校ならどれもまだ武器でない＝意味が逆なので強弱で分ける
            var bodyKey = "school.body." + profile + (profile == "balanced" ? strength : "");
            var closeKey = "school.close." + StyleKey(s.Style) + strength;

            var group = openKey + "|" + bodyKey + "|" + closeKey;
            var k = Next(counters, group);
            // ◎○▲ は展望の上段に数校だけ並ぶ＝同じ印どうしは書き出しから変える（対抗2校が同じ一文で始まらない）。
            // 書き出しが違えば文全体も違うので、被らない保証はそのまま。
            string[] parts;
            if (band is "fav" or "cont" or "dark")
            {
                var bc = ComposeParts(phrases, k, Salt(group, yearIndex), bodyKey, closeKey);
                parts = new[] { Pick1(phrases.Pool(openKey), Next(counters, openKey), Salt(openKey, yearIndex)), bc[0], bc[1] };
            }
            else
                parts = ComposeParts(phrases, k, Salt(group, yearIndex), openKey, bodyKey, closeKey);
            var note = noteFor?.Invoke(s) ?? "";
            var text = parts[0] + parts[1] + note + parts[2];
            result[s.Id] = Fill(text, ("{field}", ranked.Count.ToString()), ("{seed}", (i + 1).ToString()),
                ("{strong}", AxisName(r, strongest: true)), ("{weak}", AxisName(r, strongest: false)));
        }
        return result;
    }

    /// <summary>
    /// 書き出しの置き場。◎○▲はそのまま、無印は出場校の中の順位で4段に分ける
    /// （上位25%＝upper／55%まで＝middle／80%まで＝lower／それ以下＝bottom）。
    /// </summary>
    internal static string Band(ContenderMark mark, int seed, int fieldSize)
    {
        switch (mark)
        {
            case ContenderMark.Favorite: return "fav";
            case ContenderMark.Contender: return "cont";
            case ContenderMark.DarkHorse: return "dark";
        }
        var p = fieldSize <= 1 ? 0.0 : (seed - 1) / (double)(fieldSize - 1);
        return p < 0.25 ? "upper" : p < 0.55 ? "middle" : p < 0.80 ? "lower" : "bottom";
    }

    /// <summary>
    /// 3軸の形。差が4以内なら balanced、最上位の抜け方が最下位の落ち方以上なら spike（突出）、
    /// そうでなければ hole（弱点）。その学校の中での比較だけで決める。
    /// </summary>
    internal static string Profile(TeamRating r)
    {
        var axes = new[] { ("bat", r.Batting), ("pitch", r.Pitching), ("def", r.Defense) }
            .OrderByDescending(a => a.Item2).ToArray();
        var (top, mid, low) = (axes[0], axes[1], axes[2]);
        if (top.Item2 - low.Item2 <= 4) return "balanced";
        return top.Item2 - mid.Item2 >= mid.Item2 - low.Item2 ? "spike." + top.Item1 : "hole." + low.Item1;
    }

    internal static string StyleKey(SchoolStyle s) => s switch
    {
        SchoolStyle.SmallBall => "smallball",
        SchoolStyle.PowerHitting => "power",
        SchoolStyle.DefensiveMinded => "defense",
        SchoolStyle.TotalBaseball => "total",
        SchoolStyle.AceDependent => "ace",
        _ => "standard",
    };

    private static string AxisName(TeamRating r, bool strongest)
    {
        var pairs = new (string Name, int V)[] { ("打線", r.Batting), ("投手陣", r.Pitching), ("守備", r.Defense) };
        return (strongest ? pairs.OrderByDescending(p => p.V) : pairs.OrderBy(p => p.V)).First().Name;
    }

    // ===== 学校の寸評：材料の一文（issue #2099） =====

    // 学年構成: 9人のうち最上級生が（人数−1）人以上＝最上級生主体／最上級生でない選手が5人以上＝下級生主体。
    private const int YoungStarters = 5;
    // 投手の頭数（能力）: エースと2番手の投手総合の差。小さい＝継投で回せる／大きい＝エース頼み。
    private const double StaffDeepGap = 1.5, StaffAceGap = 12;
    // 足・守り: 打順の9人（DH 無しなら投手も入る）の走力・走塁（守備・捕球・送球精度）の平均が、見える野手能力の平均をこれだけ上回る。
    private const double RunTeamMargin = 2.0, DefenseTeamMargin = 1.8;
    // エースの最速（km/h は画面に出ている）。140キロから書く（全国の学校のエースの上位1割ほど）。
    private const double AceKmhNote = 140;
    // 成績（実測 2026-12-06: 上位80校で5試合）: 1校の本塁打・チーム打率・盗塁・1試合あたり失点、エースの投球回の割合・
    // 9アウト以上投げた投手の数・防御率・奪三振。どれも上位2〜3割の学校が当たる線。
    // 書く線と強い言い方の線は分ける（#3427）。出場校の中の順位ではなく、数字そのものの下限で決める
    // （センバツ出場校の中央が打率.257・失点2.7/試合＝普通以下の数字を褒めない）。本塁打・盗塁・失点は1試合あたり。
    private const int RelayPitchers = 3, AceStrikeOutsNote = 40;
    private const double TeamAverageNote = 0.300, TeamAverageStrong = 0.350;
    private const double HomeRunsPerGameNote = 1.0, HomeRunsPerGameStrong = 1.5;
    private const double StealsPerGameNote = 3.0, StealsPerGameStrong = 4.0;
    private const double RunsAllowedNote = 1.5, RunsAllowedStrong = 1.0;
    private const double AceOutsShare = 0.9, AceEraNote = 1.5;
    private const int AceEraMinOuts = 45, TeamAverageMinAtBats = 60;

    /// <summary>
    /// 学校の寸評に挟む材料の一文（issue #2099）。学年構成・投手の頭数・エースの最速と成績・足や守りの厚み・
    /// 予選のチーム成績から、その学校に当てはまるものを集め、通し番号と年度で1つ選ぶ（同じ材料に偏らない）。
    /// 3軸の形と食い違う材料（「課題は打線」の学校の本塁打数など）と、注目選手・校風の締めと重なる材料は使わない。
    /// 当てはまる材料が無ければ空文字。
    /// </summary>
    public static string SchoolNote(
        School school, TeamRating rating, Match.Game.Team team, Pick pick, StatBook? book,
        PreviewStage stage, int seed, int yearIndex, PreviewPhrases phrases)
    {
        var profile = Profile(rating);
        var members = Members(team);
        var starters = team.BattingOrder;
        var cands = new List<(string Key, (string, string)[] Fill)>();
        var none = System.Array.Empty<(string, string)>();

        // 学年構成（最上級生＝その大会で一番上の学年。秋は2年生）
        var top = members.Max(p => p.Grade);
        if (starters.Count(p => p.Grade == top) >= starters.Count - 1) cands.Add(("school.note.veteran", none));
        else if (starters.Count(p => p.Grade < top) >= YoungStarters) cands.Add(("school.note.young", none));

        var ace = Ace(team);
        var aceName = ("{ace}", AceName(ace, members));
        var stats = UsesStats(stage) ? book : null;
        var period = ("{period}", PeriodPhrase(stage));

        // 投手の頭数。成績がある大会は実際の登板（投球回）、無い大会は投手として置かれた選手の能力で見る。
        if (stats is not null)
        {
            var pitched = stats.Players.Values.Where(p => p.Pitching.Outs > 0).ToList();
            var outs = pitched.Sum(p => p.Pitching.Outs);
            var aceOuts = ace.SourceId is int aid ? stats.Get(aid)?.Pitching.Outs ?? 0 : 0;
            if (outs > 0 && aceOuts >= AceOutsShare * outs && school.Style != SchoolStyle.AceDependent)
                cands.Add(("school.note.staff.stat.ace", new[] { period, aceName }));
            else if (pitched.Count(p => p.Pitching.Outs >= 9) >= RelayPitchers)
                cands.Add(("school.note.staff.stat.relay", new[] { period }));
        }
        else
        {
            var staff = members.Where(p => p.Position == Match.Field.FieldPosition.Pitcher)
                .Select(PitcherStrength).OrderByDescending(v => v).ToList();
            if (staff.Count >= 2 && staff[0] - staff[1] <= StaffDeepGap) cands.Add(("school.note.staff.deep", none));
            else if (staff.Count >= 2 && staff[0] - staff[1] >= StaffAceGap && school.Style != SchoolStyle.AceDependent)
                cands.Add(("school.note.staff.ace", none));
        }

        // エース（注目選手がエースなら、選手の紹介と成績行が書くので学校の側では書かない）
        if (!pick.Ace)
        {
            var kmh = (int)System.Math.Round(ace.Pitching.MaxVelocityKmh);
            if (kmh >= AceKmhNote)
                cands.Add(("school.note.ace.kmh", new[] { ("{kmh}", kmh.ToString()), aceName }));
            if (stats is not null && profile != "hole.pitch" && ace.SourceId is int id && stats.Get(id)?.Pitching is { } ap)
            {
                if (ap.Outs >= AceEraMinOuts && ap.Era <= AceEraNote)
                    cands.Add(("school.note.ace.era", new[] { period, aceName, ("{era}", ap.EraText) }));
                else if (ap.StrikeOuts >= AceStrikeOutsNote)
                    cands.Add(("school.note.ace.k", new[] { period, aceName, ("{k}", ap.StrikeOuts.ToString()) }));
            }
        }

        // 足・守り（3軸より細かい形）。校風の締め・3軸の特徴と同じことを言う学校では書かない。
        double Avg(Player p, params System.Func<Player, int>[] fs) => fs.Average(f => f(p));
        // 盗塁は見えない能力（#2052）なので読まない（見えない能力で文を変えない・#2099）。
        var all = starters.Average(p => Avg(p, x => x.Contact, x => x.Power, x => x.Speed, x => x.Baserunning,
            x => x.Fielding, x => x.Catching, x => x.ThrowAccuracy, x => x.ArmStrength, x => x.Bunt));
        var run = starters.Average(p => Avg(p, x => x.Speed, x => x.Baserunning));
        var def = starters.Average(p => Avg(p, x => x.Fielding, x => x.Catching, x => x.ThrowAccuracy));
        if (run - all >= RunTeamMargin && school.Style != SchoolStyle.SmallBall) cands.Add(("school.note.run", none));
        if (def - all >= DefenseTeamMargin && school.Style != SchoolStyle.DefensiveMinded
            && profile is not ("spike.def" or "hole.def"))
            cands.Add(("school.note.defense", none));

        // 予選のチーム成績
        if (stats is not null && stats.Players.Count > 0)
        {
            var ps = stats.Players.Values.ToList();
            var games = ps.Max(p => System.Math.Max(p.Batting.Games, p.Pitching.Games));
            var g = ("{games}", games.ToString());
            var hr = ps.Sum(p => p.Batting.HomeRuns);
            var ab = ps.Sum(p => p.Batting.AtBats);
            var avg = ab > 0 ? ps.Sum(p => p.Batting.Hits) / (double)ab : 0;
            var sb = ps.Sum(p => p.Batting.StolenBases);
            var runs = ps.Sum(p => p.Pitching.Runs);
            if (games > 0)
            {
                if (HomeRunKey(hr, games) is { } hrKey && profile != "hole.bat")
                    cands.Add((hrKey,
                        new[] { period, g, ("{hr}", hr.ToString()) }));
                if (ab >= TeamAverageMinAtBats && AverageKey(avg) is { } avgKey && profile != "hole.bat")
                    cands.Add((avgKey,
                        new[] { period, ("{avg}", AvgText(avg)) }));
                // 機動力・守り勝つの校風は締めが同じことを言う＝盗塁数・失点は書かない
                if (StealKey(sb, games) is { } sbKey && school.Style != SchoolStyle.SmallBall)
                    cands.Add((sbKey,
                        new[] { period, g, ("{sb}", sb.ToString()) }));
                if (RunsAllowedKey(runs, games) is { } runsKey && profile is not ("hole.pitch" or "hole.def")
                    && school.Style != SchoolStyle.DefensiveMinded)
                    cands.Add((runsKey,
                        new[] { period, g, ("{runs}", runs.ToString()) }));
            }
        }

        if (cands.Count == 0) return "";
        var (key, fill) = cands[(int)(Salt("school.note|" + seed, yearIndex) % (ulong)cands.Count)];
        return Fill(Pick1(phrases.Pool(key), seed - 1, Salt(key, yearIndex)), fill);
    }

    // 成績の置き場の名前。線に届かなければ null、強い言い方の線に届けば ".strong"（#3427）。
    internal static string? HomeRunKey(int hr, int games)
        => hr < HomeRunsPerGameNote * games ? null : hr >= HomeRunsPerGameStrong * games ? "school.note.stat.hr.strong" : "school.note.stat.hr";
    internal static string? AverageKey(double avg)
        => avg < TeamAverageNote ? null : avg >= TeamAverageStrong ? "school.note.stat.avg.strong" : "school.note.stat.avg";
    internal static string? StealKey(int sb, int games)
        => sb < StealsPerGameNote * games ? null : sb >= StealsPerGameStrong * games ? "school.note.stat.sb.strong" : "school.note.stat.sb";
    internal static string? RunsAllowedKey(int runs, int games)
        => runs > RunsAllowedNote * games ? null : runs <= RunsAllowedStrong * games ? "school.note.stat.runs.strong" : "school.note.stat.runs";

    /// <summary>
    /// エースの呼び名（名字）。同じ名字の選手がベンチにもいればフルネーム（氏名の空白は詰める）。#3427
    /// </summary>
    internal static string AceName(Player ace, IReadOnlyList<Player> members)
    {
        var surname = Season.PlayerNameGenerator.Surname(ace.Name);
        var clash = members.Any(m => !ReferenceEquals(m, ace)
            && Season.PlayerNameGenerator.Surname(m.Name) == surname);
        return clash ? ace.Name.Replace("　", "").Replace(" ", "") : surname;
    }

    /// <summary>
    /// 投手総合＝画面の投手総合と同じ物差し（<see cref="TeamStrengthProfile.PitcherComposite"/>＝球質タイプの上乗せを差し引いた地力・
    /// 重みは <see cref="TeamStrengthCoefficients"/>）。型の違いだけで「エース頼み」と書かないための入口（issue #3000）。
    /// </summary>
    internal static double PitcherStrength(Player p)
        => TeamStrengthProfile.PitcherComposite(ScoutedTeamProfile.ToDeveloping(p), StrengthCoefficients);

    private static readonly TeamStrengthCoefficients StrengthCoefficients = new();

    // ===== 注目選手 =====

    /// <summary>
    /// 注目選手の特徴（紹介文の置き場の名前）と、その値。<paramref name="Stat"/> は成績で選んだ特徴の数字
    /// （「4」本塁打・打率「.412」）＝紹介文の {stat}。能力で選んだ特徴は null。
    /// </summary>
    internal readonly record struct Pick(Player Player, string Trait, double Score, double Level, bool Ace, string? Stat = null);

    /// <summary>
    /// 能力で選ぶ特徴（見える能力だけ・issue #2099）。<paramref name="AbilityId"/> は能力の台帳の Id
    /// ＝テストが <see cref="AbilityVisibility.Shown"/> であることを確かめる。<paramref name="Offset"/> は軸ごとの目盛りのずれ
    /// （同じ学校の最高値でもミートは長打より15ほど高く出る＝実測 2026-11-08。新しい6つは 2026-12-06 に全国1000校で実測）。
    /// 水準の判定は差し引いた値で行い、「県内屈指」と書く基準を軸ごとに揃える。
    /// 同じ値なら表の上にある特徴が勝つ（生成で走力と同じ値になる走塁は、走力を上回った選手だけが選ばれる）。
    /// </summary>
    internal sealed record AbilityTrait(string Trait, string AbilityId, System.Func<Player, int> Value, double Offset);

    internal static readonly IReadOnlyList<AbilityTrait> AbilityTraits = new AbilityTrait[]
    {
        new("power", "power", p => p.Power, 0),
        new("contact", "contact", p => p.Contact, 15),
        new("speed", "speed", p => p.Speed, 4),
        new("running", "baserunning", p => p.Baserunning, 4),
        new("arm", "arm", p => p.ArmStrength, 12),
        new("accuracy", "throw_accuracy", p => p.ThrowAccuracy, 2),
        new("glove", "fielding", p => p.Fielding, 9),
        new("catch", "catching", p => p.Catching, 9),
        new("bunt", "bunt", p => p.Bunt, -6),
        new("mental", "mental", p => p.Mental, 28),
    };

    /// <summary>
    /// 成績で選ぶ特徴（成績を材料にする舞台だけ・issue #2099）。チーム1番の値が <paramref name="Threshold"/> 以上のときだけ
    /// 候補になり、点は <paramref name="Base"/>＋<paramref name="Slope"/>×（値−線）＝値が大きいほど高い（その特徴でチーム1番の選手が選ばれる）。
    /// 線は実測（2026-12-06: 上位80校で5試合）でチーム1番の上位1〜2割が当たるところ。打率は規定（15打数）に届いた選手だけ。
    /// </summary>
    internal sealed record StatTrait(string Trait, System.Func<BattingStatLine, double?> Value, double Threshold,
        double Base, double Slope, System.Func<BattingStatLine, string> Text);

    internal const int AverageMinAtBats = 15;

    internal static readonly IReadOnlyList<StatTrait> StatTraits = new StatTrait[]
    {
        new("hr", b => b.HomeRuns, 2, 104, 6, b => b.HomeRuns.ToString()),
        new("avg", b => b.AtBats >= AverageMinAtBats ? b.Average : null, 0.450, 102, 100, b => AvgText(b.Average)),
        new("sb", b => b.StolenBases, 3, 100, 3, b => b.StolenBases.ToString()),
        // 選球眼は見えない能力（設計書24 §13）＝能力では選ばず、実際に選んだ四球の数で選ぶ（issue #2099）
        new("eye", b => b.Walks, 4, 98, 2, b => b.Walks.ToString()),
    };

    /// <summary>成績で選ぶ特徴か（見出しに水準が無い・{stat} を埋める）。</summary>
    internal static bool IsStatTrait(string trait) => StatTraits.Any(t => t.Trait == trait);

    /// <summary>
    /// その学校で一番光っている選手を選ぶ。投手力で採る学校（3軸の投手が打力を上回る）はエース（先発）。
    /// それ以外は打者の見える能力（<see cref="AbilityTraits"/>）・成績（<see cref="StatTraits"/>・成績のある舞台だけ）と
    /// エースの投球から、「水準（軸のずれを差し引いた値）＋チーム内での抜け具合×0.5」が最も高い1人・1特徴を採る。
    /// 同じ特徴の中では値が高い選手ほど点が高い＝採った選手はその特徴でチーム1番（「チーム随一」が嘘にならない）。
    /// 守備位置・投手適性は見ない（投手としての紹介はエースだけ）。見えない能力も見ない。
    /// </summary>
    /// <param name="statsOf">選手→成績（成績を材料にする舞台だけ渡す。null＝成績では選ばない）。</param>
    public static Pick ChooseNotable(Match.Game.Team team, bool pitcherLed, System.Func<Player, PlayerStats?>? statsOf = null)
    {
        var acePick = AcePick(Ace(team));
        if (pitcherLed) return acePick;

        var members = Members(team);
        var ordered = members.OrderBy(m => m.UniformNumber).ToList();   // 同点は背番号の若い選手（決定論）
        var best = acePick;
        foreach (var t in AbilityTraits)
        {
            var mean = members.Average(t.Value);
            foreach (var p in ordered)
            {
                var v = t.Value(p);
                var level = v - t.Offset;
                var score = level + 0.5 * (v - mean);
                if (score > best.Score) best = new Pick(p, t.Trait, score, level, Ace: false);
            }
        }
        if (statsOf is null) return best;
        foreach (var t in StatTraits)
        foreach (var p in ordered)
        {
            if (statsOf(p)?.Batting is not { } b || t.Value(b) is not { } v || v < t.Threshold) continue;
            var score = t.Base + t.Slope * (v - t.Threshold);
            if (score > best.Score) best = new Pick(p, t.Trait, score, score, Ace: false, Stat: t.Text(b));
        }
        return best;
    }

    /// <summary>ベンチ入りの全員（打順・控え・DH制の先発投手）。</summary>
    private static List<Player> Members(Match.Game.Team team)
        => team.BattingOrder.Concat(team.Reserves)
            .Concat(team.StartingPitcher is { } sp ? new[] { sp } : System.Array.Empty<Player>())
            .Distinct().ToList();

    private static Player Ace(Match.Game.Team team)
        => team.UsesDh ? team.StartingPitcher! : team.BattingOrder[team.PitcherSlot];

    /// <summary>
    /// エースの特徴は球質タイプで決め、水準はその型の看板の値（本格派＝球速、技巧派＝制球…）で測る。
    /// 看板の値からは<b>その型の上乗せを差し引く</b>（issue #908）: 上乗せは球速 +10 に対し制球 +3・+2 と軸ごとに
    /// 大きさが違い、素の値で打者と比べると本格派のエースばかり勝っていた（実測: 注目選手に選ばれたエースの91%が本格派）。
    /// 差し引いた値＝その投手の地力の軸で、打者の特徴の水準（軸ごとのずれを差し引いた値）と同じ物差しになる。
    /// </summary>
    private static Pick AcePick(Player ace, PitcherArchetypeCoefficients? archetypes = null)
    {
        var ac = archetypes ?? DefaultArchetypes;
        var a = ace.Pitching;
        var vel = PitcherAttributes.LevelFromVelocityKmh(a.MaxVelocityKmh);
        var type = a.Archetype ?? PitcherArchetypes.Infer(vel, a.Control, a.PitchRank);
        // 推定した型（生成時の型を持たない投手）は上乗せを受けていないので差し引かない。
        var (dv, dc, _, dr) = a.Archetype is { } born ? PitcherArchetypes.Offsets(born, ac) : (0.0, 0.0, 0.0, 0.0);
        // 上乗せは割合ぶんだけ受けている（自校の投手は投手らしさ・相手校は1。issue #2535）
        var w = a.ArchetypeWeight;
        (dv, dc, dr) = (dv * w, dc * w, dr * w);
        var (trait, level) = type switch
        {
            PitcherArchetype.Power => ("ace.power", vel - dv),
            PitcherArchetype.Finesse => ("ace.finesse", a.Control - dc),
            PitcherArchetype.SoftToss => ("ace.soft", (a.Control - dc + a.PitchRank - dr) / 2.0),
            PitcherArchetype.Flamethrower => ("ace.flamethrower", vel - dv),
            PitcherArchetype.Pinpoint => ("ace.pinpoint", a.Control - dc),
            PitcherArchetype.BreakingBallArtist => ("ace.artist", a.PitchRank - dr),
            _ => ("ace.balanced", (vel - dv + a.Control - dc + a.PitchRank - dr) / 3.0),
        };
        return new Pick(ace, trait, level, level, Ace: true);
    }

    private static readonly PitcherArchetypeCoefficients DefaultArchetypes = new();

    private static PitcherArchetype ArchetypeOf(Player p)
    {
        var a = p.Pitching;
        return a.Archetype ?? PitcherArchetypes.Infer(PitcherAttributes.LevelFromVelocityKmh(a.MaxVelocityKmh), a.Control, a.PitchRank);
    }

    /// <summary>
    /// 水準。star は「{area}屈指」と書いてよい選手。基準は舞台が広いほど上げる
    /// （県80／地区84／全国88。強さ75前後の学校の看板が県で star になる＝実測 2026-11-08）。
    /// </summary>
    internal static string LevelOf(double level, PreviewStage stage)
    {
        var star = Area(stage) switch { "全国" => 88, "地区" => 84, _ => 80 };
        return level >= star ? "star" : level >= 62 ? "solid" : "modest";
    }

    /// <summary>「{area}屈指」の {area}。県の大会は県内、秋・春の地区大会は地区、甲子園・神宮は全国。</summary>
    internal static string Area(PreviewStage stage) => stage switch
    {
        PreviewStage.Regional or PreviewStage.RegionalPlayoff or PreviewStage.SpringRegional => "地区",
        PreviewStage.SummerKoshien or PreviewStage.SenbatsuKoshien or PreviewStage.Jingu => "全国",
        _ => "県内",
    };

    /// <summary>
    /// 注目選手の紹介文（見出し＋描写＋［材料］＋結び）。通し番号は出場校の中の戦力順（seed−1）＝チームを組まずに
    /// 全校ぶんを数える必要が無い。置き場の組が同じなら、組み合わせ数（いまは320）までの大会で被らない。
    /// 成績で選んだ特徴の見出しは水準で分けない（数字がそのまま水準を語る）。
    /// </summary>
    public static string PlayerBlurb(Pick pick, int seed, PreviewStage stage, int yearIndex, PreviewPhrases phrases,
        string note = "")
    {
        var headKey = IsStatTrait(pick.Trait)
            ? "player.head." + pick.Trait
            : "player.head." + pick.Trait + "." + LevelOf(pick.Level, stage);
        var bodyKey = "player.body." + pick.Trait;
        var tailKey = TailKey(pick.Player.Grade, stage);
        var group = headKey + "|" + bodyKey + "|" + tailKey;
        var parts = ComposeParts(phrases, seed - 1, Salt(group, yearIndex), headKey, bodyKey, tailKey);
        return Fill(parts[0] + parts[1] + note + parts[2],
            ("{area}", Area(stage)), ("{period}", PeriodPhrase(stage)), ("{stat}", pick.Stat ?? ""));
    }

    // 選手の材料: 完投型と書くスタミナ（表示Lv。全国のエースの上位2割ほど）。
    private const int StaminaNoteLevel = 65;

    /// <summary>
    /// 見どころとして書く特殊能力（見えるものだけ・良いものだけ）。打者の紹介には打撃・チーム・体質の、エースの紹介には
    /// 投手・チーム・体質のものを書く（打者の紹介に投手の特殊能力を書くと、投手もできると言ってしまう）。
    /// 怪物・スロースターター（成長の型を語る）は書かない。
    /// </summary>
    internal static readonly IReadOnlyList<Skill> BatterNoteSkills = new[]
    {
        Skill.ClutchHitter, Skill.OppositeFieldHitter, Skill.Grinder,
        Skill.TeamBatting, Skill.SlowStarterBat,
        Skill.Moodmaker, Skill.SpiritualPillar, Skill.PracticeLeader, Skill.RoleModel, Skill.Diligent, Skill.Durable,
    };

    internal static readonly IReadOnlyList<Skill> AceNoteSkills = new[]
    {
        Skill.ClutchPitcher, Skill.QuickDelivery, Skill.SlowStarterPitch,
        Skill.Moodmaker, Skill.SpiritualPillar, Skill.PracticeLeader, Skill.RoleModel, Skill.Diligent, Skill.Durable,
    };

    /// <summary>
    /// 注目選手の紹介に挟む材料の一文（issue #2099）。見える特殊能力、エースならスタミナ（完投型）と持ち球の数
    /// （直球だけ／変化球3種類以上）から、当てはまるものを通し番号と年度で1つ選ぶ。当てはまらなければ空文字。
    /// 最速・防御率・奪三振は注目選手の成績行（<see cref="NotablePlayer.StatLine"/>）が書くのでここでは書かない。
    /// </summary>
    public static string PlayerNote(Pick pick, int seed, int yearIndex, PreviewPhrases phrases)
    {
        var p = pick.Player;
        var cands = new List<(string Key, (string, string)[] Fill)>();
        var allowed = pick.Ace ? AceNoteSkills : BatterNoteSkills;
        foreach (var sk in allowed)
        {
            // 「特殊能力」の語も能力名も書かず、能力ごとの野球の言葉の一文を置く（#3427）。文が無ければ書かない
            var skillKey = "player.skill." + sk;
            if (!p.Skills.Visible.Contains(sk) || phrases.Pool(skillKey)[0].Length == 0) continue;
            cands.Add((skillKey, System.Array.Empty<(string, string)>()));
            break;   // 1人に1つ（並びの先頭＝決定論）
        }
        if (pick.Ace)
        {
            var a = p.Pitching;
            if (PitcherAttributes.LevelFromStaminaPitches(a.StaminaPitches) >= StaminaNoteLevel)
                cands.Add(("player.note.ace.stamina", System.Array.Empty<(string, string)>()));
            var breaking = a.EffectiveRepertoire.Count(s => s.Type != PitchType.Fastball);
            // 直球だけ、は速球で押す型だけ（変化球・緩急・制球を看板にする型の紹介と食い違う）
            var fastballType = pick.Trait is "ace.power" or "ace.flamethrower" or "ace.balanced";
            if (breaking == 0 && fastballType) cands.Add(("player.note.ace.fastball", System.Array.Empty<(string, string)>()));
            else if (breaking >= 3) cands.Add(("player.note.ace.repertoire", new[] { ("{pitches}", breaking.ToString()) }));
        }
        if (cands.Count == 0) return "";
        var (key, fill) = cands[(int)(Salt("player.note|" + seed, yearIndex) % (ulong)cands.Count)];
        return Fill(Pick1(phrases.Pool(key), seed - 1, Salt(key, yearIndex)), fill);
    }

    /// <summary>
    /// 結びの置き場。学年のほかに時期で分けるものが2つある。
    /// 3年生が引退したあと（秋・秋の地区大会・神宮・センバツ）の2年生は最上級生なので、夏用の g2（「上級生を押しのけて」など）
    /// ではなく <c>player.tail.senior2</c>（issue #1687）。春の3年生は夏の大会が残っているので、g3（「最後の大会」「集大成」）
    /// ではなく <c>player.tail.g3spring</c>（issue #2600）。
    /// </summary>
    internal static string TailKey(int grade, PreviewStage stage)
    {
        var g = System.Math.Clamp(grade, 1, 3);
        var summer = stage is PreviewStage.SummerPrefecture or PreviewStage.SummerKoshien;
        if (g == 3 && stage.IsSpring()) return "player.tail.g3spring";
        if (g == 2 && !summer && !stage.IsSpring()) return "player.tail.senior2";
        return "player.tail.g" + g;
    }

    /// <summary>1校詳細の寸評に挟む導入（「注目は2年の山田。」）。氏名の全角空白は詰める。</summary>
    public static string Intro(Pick pick, int seed, int yearIndex, PreviewPhrases phrases)
    {
        var text = Pick1(phrases.Pool("player.intro"), seed - 1, Salt("player.intro", yearIndex));
        return Fill(text, ("{grade}", pick.Player.Grade.ToString()),
            ("{name}", pick.Player.Name.Replace("　", "").Replace(" ", "")));
    }

    /// <summary>打率の書き方（.412）。</summary>
    internal static string AvgText(double avg)
        => avg.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture).TrimStart('0');

    // ===== 組み立ての共通部 =====

    private static int Next(Dictionary<string, int> counters, string key)
    {
        counters.TryGetValue(key, out var k);
        counters[key] = k + 1;
        return k;
    }

    private static string Pick1(IReadOnlyList<string> pool, int k, ulong salt)
        => pool[(int)(((ulong)k * Stride + salt) % (ulong)pool.Count)];

    /// <summary>2部品版（◎○▲の特徴＋締め）。</summary>
    private static string[] ComposeParts(PreviewPhrases phrases, int k, ulong salt, string keyA, string keyB)
    {
        var a = phrases.Pool(keyA);
        var b = phrases.Pool(keyB);
        var idx = ((ulong)k * Stride + salt) % ((ulong)a.Count * (ulong)b.Count);
        return new[] { a[(int)(idx % (ulong)a.Count)], b[(int)(idx / (ulong)a.Count)] };
    }

    private static string[] ComposeParts(PreviewPhrases phrases, int k, ulong salt, string keyA, string keyB, string keyC)
    {
        var a = phrases.Pool(keyA);
        var b = phrases.Pool(keyB);
        var c = phrases.Pool(keyC);
        var m = (ulong)a.Count * (ulong)b.Count * (ulong)c.Count;
        var idx = ((ulong)k * Stride + salt) % m;
        var ia = (int)(idx % (ulong)a.Count);
        var rest = idx / (ulong)a.Count;
        var ib = (int)(rest % (ulong)b.Count);
        var ic = (int)(rest / (ulong)b.Count);
        return new[] { a[ia], b[ib], c[ic] };
    }

    /// <summary>置き場の組×年度の塩（FNV-1a 64bit）。</summary>
    private static ulong Salt(string group, int yearIndex)
    {
        var h = 14695981039346656037UL;
        foreach (var ch in group) { h ^= ch; h *= 1099511628211UL; }
        h ^= (ulong)(uint)yearIndex;
        h *= 1099511628211UL;
        return h % 1_000_000_007UL;
    }

    private static string Fill(string text, params (string Key, string Value)[] pairs)
    {
        foreach (var (key, value) in pairs) text = text.Replace(key, value);
        return text;
    }
}
