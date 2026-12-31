using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation.Roster;

/// <summary>
/// 永続ロスター（<see cref="AiSchoolRoster"/>）から試合可能な <see cref="Team"/> を組む（ベンチ20人選抜）。
/// 守備位置ごとに最良の在校生を先発へ、残りを控えへ。打順編成は既存 <see cref="LineupOrderer.Compose"/>
/// をそのまま通す＝展望（TournamentPreview）と実戦が同じここを通り自動で一致する（不変条件#2・rng不使用の決定論変換）。
/// 各 <see cref="Player.SourceId"/> は生成時の校内選手ID＝全校横断の成績帰属キー。
/// </summary>
public static class AiTeamBuilder
{
    private static readonly FieldPosition[] FieldSlots =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
        FieldPosition.CenterField, FieldPosition.RightField,
    };

    // ベンチ入り20人制（背番号1〜20）: 先発9（野手8＋エース1）＋控え投手3（二番手=10＋散らした2つ）
    // ＋控え野手（残りの番号＝20−先発9−控え投手。控え投手が少ない・守備で先発した日は8人より増える）＝20。採番規則は AiUniformNumbers（StrengthTeamFactory と共通・design-06 §3.3b）。
    private const int ReservePitcherSlots = AiUniformNumbers.ReservePitcherSlots;
    /// <summary>マウンド組の上限＝先発投手＋控え投手枠。これを超える投手寄りの選手は野手候補へ戻す
    /// （issue ai-two-way-hitting-pitchers-start-as-fielders。旧実装は5人目以降をベンチ外へ捨てていた）。</summary>
    private const int MoundGroupCap = 1 + ReservePitcherSlots;

    /// <summary>
    /// ロスターから Team を構成する。<paramref name="modernRules"/>/<paramref name="calendarYear"/> は
    /// DH使用判断用（既定 null＝DH不使用＝従来挙動）。<paramref name="aceRest"/> はエース温存判断（issue #42）
    /// の入力（既定 null＝常時エース先発＝従来挙動）。rng を使わない純関数（決定論）。
    /// </summary>
    public static Team Build(AiSchoolRoster roster, School school, int yearIndex, AiRosterDeps deps,
        ModernRules? modernRules = null, int? calendarYear = null, AceRestContext? aceRest = null)
        => BuildFrom(roster.Players.Where(p => p.Grade is >= 1 and <= 3).ToList(), school, yearIndex, deps,
            modernRules, calendarYear, aceRest);

    /// <summary>
    /// 対左投手経験の近似（個人差＝中学での経験のガウス＋学年×AI校の年間打席数）。AI校の試合投影と、
    /// 転任で自校へ写すとき（<see cref="Career.TransferRosterConversion"/>・issue #2486）の単一ソース。
    /// <paramref name="rng"/> は呼び出し側が Fork 済みの専用ストリーム（1回だけガウスを引く）。
    /// </summary>
    internal static double EstimateLeftExperiencePa(IRandomSource rng, int grade, RosterCoefficients c)
        => System.Math.Max(0.0, rng.NextGaussian(c.LeftExperienceInitialMeanPa, c.LeftExperienceInitialSpreadPa))
           + System.Math.Max(0, grade - 1) * c.LeftExperienceAiPaPerYear;

    /// <summary>
    /// 指定の在校生リストから Team を組む（<see cref="AiRosterCycle"/> の逆算配分が怪物除外の総合力を測るのに使う）。
    /// </summary>
    internal static Team BuildFrom(IReadOnlyList<AiPlayer> active, School school, int yearIndex, AiRosterDeps deps,
        ModernRules? modernRules = null, int? calendarYear = null, AceRestContext? aceRest = null)
    {
        // 誰がマウンドに立ち誰がどこを守るかは、選手が覚えている配置ではなく**毎回の選抜**で決める（issue #384）。
        // ① マウンド組＝投手能力（ReliefScore と同じ合成）の上位。全員が投手能力を持つ（#381）ので
        //    「投手として育った者」が自然に上へ来る。人数は投手適性が野手適性を上回る者の数（豊作/苦作の年が出る）
        //    を先発＋控え投手枠（MoundGroupCap）で頭打ちにし、余りは野手候補へ戻す。
        // ② 守備8枠＝「残りの野手候補＋その日の先発投手を除くマウンド組」から、実効守備力（地力×適性）に
        //    打撃を加味した重みの総和が最大になる割当（ハンガリアン法）。打てる控え投手は守備位置で先発する
        //    （二刀流運用・issue ai-two-way-hitting-pitchers-start-as-fielders）。試合中に登板するときは
        //    在フィールドからの投野交代（TeamState.RelieveWith）で守備穴をベンチが埋める。
        var (pitchers, fielders) = SelectMoundGroup(active, deps.Roster, deps.Persistent);

        // 相手校の当季調子variance（Q21・2026-07-22）。(校ID, 年度, 選手ID) の決定論シードから
        // 自校と同じ定常分布 N(0, σ_stationary²) で抽選し、Player.Condition/ConditionValue へ焼く。
        // 展望（TournamentPreview）と実戦は同じ (校ID, 年度) でここを通るため観測は当季を通して固定＝
        // 「展望で見た調子がそのまま出る」一致契約と決定論（不変条件#2）を保つ。試合ごと（ラウンド単位）に
        // 揺らす per-round variance は展望との一致にラウンド識別子の伝播が要るため将来増分（OPEN-QUESTIONS Q21）。
        var conditionRoot = new Xoshiro256Random(
            0x0C0D_0000UL ^ (ulong)(long)school.Id ^ ((ulong)(long)yearIndex * 0x9E37_79B9UL));

        // 背番号の採番表（AiUniformNumbers）。(校ID, 年度) 固定＝大会を跨いでも同じ番号。
        var numbers = AiUniformNumbers.For(school.Id, yearIndex);

        // 調子は (校ID, 年度, 選手ID) の Fork から引く純関数（Fork は親を進めない）＝何度引いても同じ値。
        double ConditionValueOf(AiPlayer p) => FormModel.SampleInitialCondition(conditionRoot.Fork((ulong)(uint)p.Id), deps.Form);

        // 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072）: AI校は実戦の対左打席を記録しないため、
        // 個人差（中学での経験, 校ID×選手IDの決定論Fork＝調子と同じ流儀）＋学年（経験年数）から近似する
        // （オーナー決定2026-11-17）。何度呼んでも同じ値（Fork は親を進めない・不変条件#2）。
        double LeftExperiencePaOf(AiPlayer p)
            => EstimateLeftExperiencePa(conditionRoot.Fork(0x1E57_0000UL ^ (ulong)(uint)p.Id), p.Grade, deps.Roster);

        Player Snap(AiPlayer p, int number)
        {
            var v = ConditionValueOf(p);
            return p.Snapshot with
            {
                UniformNumber = number,
                Grade = p.Grade,
                ConditionValue = v,
                Condition = FormModel.Quantize(v),
                LeftExperiencePa = LeftExperiencePaOf(p),
                PositionAptitudes = p.Aptitudes,
            };
        }

        // その日の先発投手を先に決める（温存判断 issue #42）。守備8枠の候補は「先発投手を除くマウンド組」を含む
        // ので、誰が投げるかを先に確定させないと候補集合が決まらない。エースは温存日も守備に就かせない
        // （背番号1を保ち、球数台帳キー (校ID, 背番号) の同定を安定させる #41）。
        var trueAce = pitchers.FirstOrDefault();
        var restAce = trueAce is not null && pitchers.Count > 1 && aceRest is not null
            && AceRestSelector.ShouldRestAce(school, aceRest, deps.EnemyAi);
        var starterAi = restAce ? pitchers[1] : trueAce;

        // 大会の登録の背番号（SourceId→番号）。乱数を使わない純関数で大会中は動かない＝球数の台帳のキーにもなる。
        Dictionary<int, int>? registeredNumbers = null;
        Dictionary<int, int> Registered() => registeredNumbers ??=
            StrengthTeamFactory.AllPlayers(BuildFrom(active, school, yearIndex, deps))
                .Where(p => p.SourceId is not null).ToDictionary(p => p.SourceId!.Value, p => p.UniformNumber);

        // 週の球数の上限（設計書05 §1.3）に達した投手は先発させない（オーナー決定 2026-12-24）。先発させると先頭打者に
        // 投げただけで交代になる。温存で外した日は控えの順→エースの順に、投げられる者を探す。全員が上限なら元の人選のまま。
        if (trueAce is not null && aceRest is not null
            && WeeklyPitchLimitGate.SpentNumbers(school.Id, aceRest, modernRules, calendarYear) is { Count: > 0 } spent)
        {
            var preferred = restAce ? pitchers.Skip(1).Append(trueAce) : pitchers;
            starterAi = preferred.FirstOrDefault(p => !(Registered().TryGetValue(p.Id, out var n) && spent.Contains(n))) ?? starterAi;
            restAce = starterAi!.Id != trueAce.Id;
        }

        var order = new List<Player>(9);
        var bench = new List<Player>();
        var usedIds = new HashSet<int>();

        // 守備8枠の候補＝野手候補＋（先発投手・エースを除く）マウンド組。
        var fieldCandidates = new List<AiPlayer>(fielders);
        foreach (var p in pitchers)
        {
            if (starterAi is not null && p.Id == starterAi.Id) continue;
            if (trueAce is not null && p.Id == trueAce.Id) continue;
            fieldCandidates.Add(p);
        }

        // 先発野手8人＝実効守備力＋打撃の総和が最大になる割当（issue #384）。守備位置ごとに独立で最良を採ると
        // 「捕手も遊撃もこなせる1人」を先に取られた枠が総崩れするので、8枠を同時に解く。
        // 自校（RosterTeamBuilder）は同じ問題を 8! 全探索で解いており、本ソルバは同じ最適解を返す。
        //
        // 監督傾向・抜擢型（issue #55 → #1047）: 好調（Good 以上）な選手の重みに調子の段×重みを足す＝控えでも
        // 調子が良ければ先発に入る（押し出された正位置選手は控えへ回り、守備固め・代打の候補になる）。
        // 永続ロスターの選手は当季の調子（Q21）を本当に持っているので、使い捨て生成のように調子を振り直さない。
        // 背番号は選抜後に守備位置から振る規則（AiUniformNumbers）なので、抜擢された選手はその位置の番号を着ける。
        var promoter = Match.Tactics.ManagerTraitEffects.HasPromoter(school.ManagerTraits);
        double PromoterBonus(AiPlayer p)
        {
            if (!promoter) return 0.0;
            var step = FormModel.Step(FormModel.Quantize(ConditionValueOf(p)));
            return step >= deps.EnemyAi.PromoterMinConditionStep ? deps.EnemyAi.PromoterConditionWeight * step : 0.0;
        }
        var assignment = AssignFieldPositions(fieldCandidates,
            new DefensePlacement(deps.EnemyAi, deps.Fielding, deps.Persistent), deps.Roster.Lineup, deps.Persistent,
            PromoterBonus);
        for (var slot = 0; slot < FieldSlots.Length; slot++)
        {
            var idx = assignment[slot];
            if (idx < 0) continue;   // 候補が8人未満（保険。コホート構成上は起きない）
            var best = fieldCandidates[idx];
            usedIds.Add(best.Id);
            order.Add(Snap(best, PositionNumber(FieldSlots[slot])) with { Position = FieldSlots[slot] });
        }

        // 控え野手＝先発に入らなかった野手を能力の合計（FielderScore）の高い順に取る
        // （守備位置は見ない）。背番号は控え投手が実際に使った番号を除いた残りを若い順に詰める
        // （ベンチ入り20人制、StrengthTeamFactory と同じ規則）。採番は控え投手を
        // 確定させた後（下の bullpen）＝欠番を作らないため、ここでは人選だけして Snap は後回しにする。
        // マウンド組は控え投手枠へ回すのでここでは除く。
        var benchFielders = fielders.Where(p => !usedIds.Contains(p.Id))
            .OrderByDescending(FielderScore).ThenBy(p => p.Id).ToList();   // 人数は下の benchNumbers が決める（#2607）

        // エース（最良投手）＝背番号は常に AceUniformNumber（1）。控え投手は上位から順に 10 →散らした2つ。
        // <b>番号は詰める</b>＝二番手が守備で先発した日はその下の投手が10を着ける（20人登録で10番が
        // 欠番になるのは不自然なので、順位に紐付けず「控えに座った順」で配る）。
        //
        // **守備位置は必ずここで投手へ置き直す**（issue #384）。マウンド組は生成時の役割でなく能力で選ぶので、
        // 野手として生成された選手が入り得る。置き直さないと打順に投手が居ないまま同じ守備位置が2人になり、
        // 守備網羅が崩れる（実測: 200校中30校で発生）。配置を決めるのは選抜側の責任（#366 §④）。
        Player SnapToMound(AiPlayer p, int number) => Snap(p, number) with { Position = FieldPosition.Pitcher };

        // 控え投手の番号は上から順に配る（0=エースの1は別枠なので添字1から）。守備で先発した投手は
        // 守備位置番号（2〜9）を着けるのでここを通らず、その番号は下の投手へ繰り上がる。
        var moundIndex = 1;
        int NextMoundNumber() => numbers.Mound[System.Math.Min(moundIndex++, numbers.Mound.Count - 1)];

        var snappedAce = trueAce is not null ? SnapToMound(trueAce, AceRestSelector.AceUniformNumber) : null;
        // 控え投手＝マウンド組のうち、エースでも先発でもなく、守備にも就かなかった者。
        // 温存したエースは「先発しないだけ」＝ブルペンに入り継投で投げてよい（DH に入ってもよい。負けたら温存の意味がない・#1252 項目5）。
        var bullpen = new List<Player>();
        Player? starter = null;
        if (starterAi is not null)
        {
            starter = restAce ? SnapToMound(starterAi, NextMoundNumber()) : snappedAce;
            if (restAce && snappedAce is not null) bullpen.Add(snappedAce);
        }
        foreach (var p in pitchers.Skip(1))
        {
            if (starterAi is not null && p.Id == starterAi.Id) continue;   // 先発は上で処理済み
            if (usedIds.Contains(p.Id)) continue;                          // 守備で先発（二刀流）
            bullpen.Add(SnapToMound(p, NextMoundNumber()));
        }
        if (starter is not null)
            order.Add(starter);

        // 控え野手の採番＝1〜20 のうち先発9人と控え投手が使わなかった番号を若い順に詰める。
        // 控え投手が3人に満たない校では散らした番号が余るので、それも控え野手へ回す（＝欠番は
        // 登録人数が20人に届かないぶんだけ末尾に出る）。生成時に投手寄りだった選手が控え野手に座るときは
        // 守備位置ラベルを最良適性の守備位置へ置き直す（配置は選抜側が決める #366 §④）。
        var takenNumbers = new HashSet<int>(order.Select(p => p.UniformNumber));
        foreach (var p in bullpen) takenNumbers.Add(p.UniformNumber);
        var benchNumbers = new List<int>(AiUniformNumbers.BenchSize);
        for (var n = 1; n <= AiUniformNumbers.BenchSize; n++)
            if (!takenNumbers.Contains(n)) benchNumbers.Add(n);
        for (var i = 0; i < benchFielders.Count && i < benchNumbers.Count; i++)
        {
            // 守備位置は保存しない（#1992）ので、ロード後は値が不定（中堅）になる＝いつも適性から置く（#2959）。
            // 生成時の値も同じ式で決まり、適性は途中で変わらないのでロードの前後で一致する。
            var snapped = Snap(benchFielders[i], benchNumbers[i]) with
            {
                Position = Season.AptitudeRoller.BestFieldPosition(benchFielders[i].Aptitudes),
            };
            bench.Add(snapped);
        }

        // 大会の登録（issue #2455）: 背番号は大会の登録で決まり大会中は動かない。温存日の選抜で番号を
        // 振り直さず、「エースが先発する日」の選抜（＝登録）の番号を選手ごとにそのまま使う。
        // 二刀流の選手が先発するときも登録の番号（2〜9）のまま投げる。登録は同じロスターなら
        // 常に同じ純関数（乱数なし）＝大会中は不変。登録に居ない選手（温存日だけ控えに上がる者）は、
        // 当日出ていない登録者の空き番号を若い順に借りる。
        if (restAce)
        {
            var registered = Registered();
            bool IsRegistered(Player p) => p.SourceId is { } id && registered.ContainsKey(id);
            var today = order.Concat(bullpen).Concat(bench).ToList();
            var used = new HashSet<int>(today.Where(p => IsRegistered(p)).Select(p => registered[p.SourceId!.Value]));
            var free = new Queue<int>(Enumerable.Range(1, AiUniformNumbers.BenchSize).Where(n => !used.Contains(n)));
            Player Reg(Player p)
                => p with { UniformNumber = IsRegistered(p) && registered.TryGetValue(p.SourceId!.Value, out var n) ? n : free.Dequeue() };
            // 登録者を先に確定させてから未登録者へ空き番号を配る（呼び出し順に依らず決定論）。
            var renumbered = today.Where(p => IsRegistered(p)).Concat(today.Where(p => !IsRegistered(p)))
                .ToDictionary(p => p.SourceId, Reg);
            order = order.Select(p => renumbered[p.SourceId]).ToList();
            bullpen = bullpen.Select(p => renumbered[p.SourceId]).ToList();
            bench = bench.Select(p => renumbered[p.SourceId]).ToList();
        }

        var team = new Team
        {
            Name = school.Name,
            BattingOrder = order,
            PitcherSlot = 8,
            Reserves = Match.Game.TeamReserves.Merge(bullpen, bench),
        };
        var composed = LineupOrderer.Compose(team, deps.Roster.Lineup, modernRules, calendarYear, school.Style);
        // 主将（設計書09 §8）: 自校と同じ規則（最上級生の統率力最大）で AI 校にも置く（issue ai-school-mental-fixed-50）。
        // ベンチ入り20人の中から選ぶ（Compose 後の参照＝Team.Captain の在場判定は参照一致）。
        var withCaptain = composed with { Captain = CaptainSelector.SelectFromPlayers(StrengthTeamFactory.AllPlayers(composed)) };
        // 監督傾向・継投系（エース酷使／継投早め, issue #55 → #1047）。使い捨て生成と同じ関数を通す。
        return Match.Tactics.ManagerTraitEffects.Apply(withCaptain, school.ManagerTraits, deps.EnemyAi);
    }

    /// <summary>
    /// マウンド組を選抜する（issue #384）。人数は「投手適性が最良守備適性を上回る者」の数＝
    /// 豊作の年も苦作の年も出る。判定式は自校と共通の <see cref="PitcherRoleResolver.IsNaturalPitcher"/>。
    ///
    /// 下限・上限の2つを選抜側で保証する（旧実装はコホート編成が構造的に担保していた）:
    /// - **下限** <see cref="PersistentRosterCoefficients.PitcherCountFloor"/>: 誰も投手に寄らない年でも
    ///   投手能力の最良者をマウンドへ立てる＝投手0人化を防ぐ
    /// - **上限** 残りが守備8枠を割り当てられる人数を下回らないこと＝守備網羅を防衛する
    ///   （投手寄りばかりの年に守備が組めなくなるのを防ぐ）。さらに <see cref="MoundGroupCap"/>（先発＋控え投手3）
    ///   で頭打ちにし、5人目以降の投手寄りは野手候補へ戻す（ベンチ外へ捨てない。二刀流運用）
    ///
    /// 並びは投手能力の降順＝先頭がエース格。乱数を使わない純関数（決定論）。
    /// </summary>
    private static (List<AiPlayer> Mound, List<AiPlayer> Fielders) SelectMoundGroup(
        IReadOnlyList<AiPlayer> active, RosterCoefficients rc, PersistentRosterCoefficients pc)
    {
        // 投手能力の降順。同点は Id 昇順で決定論に倒す。
        var ranked = active
            .OrderByDescending(p => PitcherScore(p, rc.Archetypes)).ThenBy(p => p.Id)
            .ToList();

        var leaning = ranked.Count(p => PitcherRoleResolver.IsNaturalPitcher(
            p.Aptitude(FieldPosition.Pitcher), Season.AptitudeRoller.BestField(p.Aptitudes), rc));

        var maxMound = System.Math.Min(MoundGroupCap, System.Math.Max(0, active.Count - FieldSlots.Length));
        var count = System.Math.Min(System.Math.Max(leaning, pc.PitcherCountFloor), maxMound);

        var mound = ranked.Take(count).ToList();
        var moundIds = new HashSet<int>(mound.Select(p => p.Id));
        var fielders = active.Where(p => !moundIds.Contains(p.Id)).ToList();
        return (mound, fielders);
    }

    /// <summary>
    /// 守備8枠への割当（issue #384）。重みは<see cref="DefensePlacement.Score"/>（位置の重み×実効守備力＋肩×位置別の肩の重み−左投げ罰。
    /// 試合中の守備位置の入替も同じ評価を通す＝issue #1709）に、<b>打撃総合×係数</b>を足したもの
    /// （issue ai-two-way-hitting-pitchers-start-as-fielders）。打撃は候補ごとの定数なので「どの枠に置くか」は
    /// 守備で、「誰を出すか」は守備＋打撃で決まる＝守備だけで先発を選び打てる選手を座らせる偏りを直す。
    /// 戻り値は枠→候補の添字（候補不足なら −1）。<paramref name="bonus"/> は候補ごとの定数の上乗せ
    /// （監督傾向・抜擢型の調子。枠に依らない＝「誰を出すか」だけに効く。issue #1047）。
    /// </summary>
    private static int[] AssignFieldPositions(
        IReadOnlyList<AiPlayer> fielders, DefensePlacement placement,
        LineupCoefficients lineup, PersistentRosterCoefficients pc, System.Func<AiPlayer, double>? bonus = null)
    {
        var empty = new int[FieldSlots.Length];
        for (var i = 0; i < empty.Length; i++) empty[i] = -1;
        if (fielders.Count < FieldSlots.Length) return empty;   // 保険（SelectMoundGroup の上限が防いでいる）

        var w = new double[FieldSlots.Length, fielders.Count];
        for (var i = 0; i < fielders.Count; i++)
        {
            var batting = LineupOrderer.BattingScore(fielders[i].Snapshot, lineup) * pc.FieldSlotBattingWeight
                          + (bonus?.Invoke(fielders[i]) ?? 0.0);
            for (var slot = 0; slot < FieldSlots.Length; slot++)
                w[slot, i] = placement.Score(fielders[i].Snapshot, fielders[i].Aptitude(FieldSlots[slot]), FieldSlots[slot])
                             + batting;
        }

        return Core.AssignmentSolver.MaxWeight(w);
    }

    /// <summary>
    /// 投手の起用序列スコア＝4能力の合計から<b>型の上乗せの合計を差し引いた</b>地力（issue #908）。
    /// 上乗せは試合の失点が型によらず揃うよう校正してあり合計は揃っていないので、素の合計で並べると
    /// 同じ実力でも本格派（+6）が技巧派（−2）・軟投派（−5）より上に来て、エースが本格派に偏っていた
    /// （実測: 生成 本格25%/技巧22%/軟投8% に対しエース 35%/18%/4.5%）。ランク付け専用（乱数不使用）。
    /// </summary>
    internal static double PitcherScore(AiPlayer p, PitcherArchetypeCoefficients ac) => PitcherScore(p.Snapshot, ac);

    /// <inheritdoc cref="PitcherScore(AiPlayer, PitcherArchetypeCoefficients)"/>
    internal static double PitcherScore(Players.Player p, PitcherArchetypeCoefficients ac)
        => p.Pitching.PhysicalStrengthSum(ac);   // 今の物差しで合成（issue #1080）

    /// <summary>野手の起用序列スコア（打撃＋守備＋走の素点和）。ランク付け専用（帯には効かない）。</summary>
    private static double FielderScore(AiPlayer p)
    {
        var s = p.Snapshot;
        return s.Contact + s.Power + s.Discipline + s.Speed + s.ArmStrength + s.Fielding + s.Catching;
    }

    private static int PositionNumber(FieldPosition pos) => pos switch
    {
        FieldPosition.Pitcher => 1,
        FieldPosition.Catcher => 2,
        FieldPosition.FirstBase => 3,
        FieldPosition.SecondBase => 4,
        FieldPosition.ThirdBase => 5,
        FieldPosition.Shortstop => 6,
        FieldPosition.LeftField => 7,
        FieldPosition.CenterField => 8,
        FieldPosition.RightField => 9,
        _ => 0,
    };
}
