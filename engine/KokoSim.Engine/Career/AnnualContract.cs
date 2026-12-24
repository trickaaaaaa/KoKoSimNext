using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Career;

/// <summary>
/// 年契約1段の内容（設計書04 §1.4a）。
///
/// <para><b>施設・練習道具との決定的な違いは「累積しない」こと。</b>
/// 施設（<see cref="Season.FacilityUpgrade"/>）は段を買い足すたびに効果が積み上がる買い切りだが、
/// 年契約は「いま何段で契約しているか」だけが効く継続契約で、Lv2 の年額と効果は Lv1 を<b>置き換える</b>。
/// 段は上げればすぐ効くが、<b>下げる（解約する）のは年度末</b>＝<see cref="ContractSet.ScheduleLevel"/> で予約し、
/// 年度末の総括（年額の引き落とし）の後に <see cref="ContractSet.ApplyScheduled"/> で初めて下がる。
/// いつでも解約の操作はできるが、その年の年額は必ず引かれる（年額を払わずに1年分の効果を得る穴を塞ぐ・issue #1298）。</para>
/// </summary>
public sealed record ContractTier
{
    /// <summary>年額[万円]。年度末の総括（第46週・<see cref="CareerEngine.ApplyResults"/>）で部費から引かれる。</summary>
    public double AnnualCost { get; init; }

    /// <summary>新入生の才能中心値への加算（スカウト網）。名声由来の上振れに上乗せする。</summary>
    public double ScoutTalentAdd { get; init; }

    /// <summary>
    /// 入部予定者の事前開示精度 0〜1（スカウト網の効果2・設計書04 §2.1・issue #587）。
    /// 3月に確定した予定者を4月の入部前にどこまで見通せるか＝推定能力の誤差の小ささと
    /// 隠しパラメータが判明する確率。0＝ほぼ何も分からない、1＝ほぼ実値。
    /// </summary>
    public double ProspectDisclosure { get; init; }

    /// <summary>打撃系の指導力への加算（専門コーチ）。監督自身の指導力は変えず、実効値だけ底上げする。</summary>
    public double CoachingBattingAdd { get; init; }

    /// <summary>投手系の指導力への加算（専門コーチ）。</summary>
    public double CoachingPitchingAdd { get; init; }

    /// <summary>守備・走塁系の指導力への加算（専門コーチ）。</summary>
    public double CoachingDefenseAdd { get; init; }

    /// <summary>県外の学校とも練習試合を組めるようにする（遠征）。</summary>
    public bool OutOfPrefectureOpponents { get; init; }

    /// <summary>
    /// スカウト候補の枠数（設計書04 §2・issue #867）。未契約0／Lv1=2／Lv2=3／Lv3=4。
    /// 契約段は候補の枠数と「どこまで見えるか」（寸評だけ／4分野ランク／個別能力のランク）を兼ねる
    /// （<see cref="Season.ScoutModel.BuildCandidates"/> が段の値をそのまま見立ての段として使う）。
    /// </summary>
    public int ScoutSlots { get; init; }
}

/// <summary>年契約1系統の定義。<c>Tiers[0]</c> は「未契約」＝年額0・効果なし。</summary>
public sealed record ContractDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";

    /// <summary>段の一覧（[0]=未契約）。</summary>
    public IReadOnlyList<ContractTier> Tiers { get; init; } = new[] { new ContractTier() };

    /// <summary>契約できる最大段（Tiers.Count-1）。</summary>
    public int MaxLevel => Math.Max(0, Tiers.Count - 1);
}

/// <summary>
/// 契約中の全系統をまとめた実効値。年額は合計、能力への加算は軸ごとに合計、
/// 遠征のような可否フラグは論理和で畳む。
/// </summary>
public sealed record ContractEffects
{
    /// <summary>契約中の年額合計[万円/年]。</summary>
    public double AnnualCost { get; init; }

    public double ScoutTalentAdd { get; init; }
    public double CoachingBattingAdd { get; init; }
    public double CoachingPitchingAdd { get; init; }
    public double CoachingDefenseAdd { get; init; }
    public bool OutOfPrefectureOpponents { get; init; }

    /// <summary>
    /// 入部予定者の事前開示精度 0〜1（issue #587）。他の軸が加算で畳まれるのに対し、これだけは
    /// <b>最大値</b>で畳む。「見えている度合い」は重ねても倍にならず、いちばん通った網の分だけ見える。
    /// </summary>
    public double ProspectDisclosure { get; init; }

    /// <summary>スカウト候補の枠数（設計書04 §2・issue #867）。0＝候補が1人も居ない。</summary>
    public int ScoutSlots { get; init; }

    /// <summary>何も契約していない状態（年額0・効果なし）。</summary>
    public static ContractEffects None { get; } = new();
}

/// <summary>年度末に払えず切られた（段を下げられた）年契約1件（issue #2482）。ToLevel=0 なら解約。</summary>
public sealed record ContractCut(string Id, string Name, int FromLevel, int ToLevel);

/// <summary>
/// 年契約のカタログ（設計書04 §1.4a・data/coefficients.yaml <c>contracts:</c> 駆動）。
/// 費用・効果はここだけが持ち、UI は表示と入力の中継しかしない。
/// </summary>
public sealed record ContractCatalog
{
    public IReadOnlyList<ContractDef> Contracts { get; init; } = Array.Empty<ContractDef>();

    public ContractDef? Find(string id)
    {
        foreach (var d in Contracts)
            if (d.Id == id) return d;
        return null;
    }

    /// <summary>
    /// 年額の合計が <paramref name="budget"/> に収まるよう、払えない契約を切る（段を下げる・issue #2482）。
    /// カタログの並び順に見て、先の契約ほど優先して残す。払えない契約は、予算に収まる最も高い段まで下げる（無ければ0＝解約）。
    /// 年度末に下げる予約が既にあれば、その予約は残す。何も切らなければ空。
    /// </summary>
    public IReadOnlyList<ContractCut> FitToBudget(ContractSet set, double budget)
    {
        var cuts = new List<ContractCut>();
        var remaining = Math.Max(0, budget);
        foreach (var d in Contracts)
        {
            var lv = Math.Clamp(set.LevelOf(d.Id), 0, d.MaxLevel);
            if (lv <= 0) continue;
            var to = lv;
            while (to > 0 && d.Tiers[to].AnnualCost > remaining) to--;
            if (to < lv)
            {
                var scheduled = set.ScheduledLevelOf(d.Id);
                set.SetLevel(d.Id, to);
                if (scheduled.HasValue) set.ScheduleLevel(d.Id, scheduled.Value);
                cuts.Add(new ContractCut(d.Id, d.Name, lv, to));
            }
            remaining -= d.Tiers[to].AnnualCost;
        }
        return cuts;
    }

    /// <summary>契約状態から実効値を畳む。段は 0..MaxLevel にクランプするので未知の段でも壊れない。</summary>
    public ContractEffects Aggregate(ContractSet set)
    {
        double cost = 0, scout = 0, bat = 0, pit = 0, def = 0, disclosure = 0;
        var away = false;
        var scoutSlots = 0;
        foreach (var d in Contracts)
        {
            var lv = Math.Clamp(set.LevelOf(d.Id), 0, d.MaxLevel);
            if (lv <= 0) continue;
            // 累積しない＝いまの段だけを見る（施設の Aggregate が 1..lv を合算するのとは別物）。
            var t = d.Tiers[lv];
            cost += t.AnnualCost;
            scout += t.ScoutTalentAdd;
            bat += t.CoachingBattingAdd;
            pit += t.CoachingPitchingAdd;
            def += t.CoachingDefenseAdd;
            away |= t.OutOfPrefectureOpponents;
            disclosure = Math.Max(disclosure, t.ProspectDisclosure);   // 開示は重ねない＝最大値
            scoutSlots += t.ScoutSlots;
        }
        return new ContractEffects
        {
            AnnualCost = cost,
            ScoutTalentAdd = scout,
            CoachingBattingAdd = bat,
            CoachingPitchingAdd = pit,
            CoachingDefenseAdd = def,
            OutOfPrefectureOpponents = away,
            ProspectDisclosure = disclosure,
            ScoutSlots = scoutSlots,
        };
    }

    /// <summary>
    /// C#既定（data/coefficients.yaml <c>contracts:</c> と一致させること・不変条件#4）。
    ///
    /// <para>スカウト網 Lv1（100万/年）は従来の <see cref="CareerCoefficients.ScoutCost"/> と同額で、
    /// 質への加算は0＝<b>買うのは「見立て」だけ</b>（issue #587 の事前開示）。質が動くのは Lv2 以上で、
    /// 実測では最良軸がC以上の逸材の出現率が 2.78%（未契約）→ 3.99%（Lv2）→ 5.74%（Lv3）と<b>倍化する</b>
    /// （平均が2〜3上がるより、当たりの頻度が変わる効き方）。新規ゲームは<b>未契約</b>から始まる
    /// （<see cref="ContractSet.Initial"/>）。</para>
    ///
    /// <para>年額は 2026-11-23 オーナー決定（issue #1299 案B＝旧額の約3倍）。全部を最上段で契約すると
    /// 420+60+160×3＝960万/年。合宿を引いた「自由に使える額」は新任約300・中堅約620・強豪約940万/年なので、
    /// 強豪の定常でも全部は抱えられない（甲子園に出た年だけ届く）＝「どれを取るか」の選択になる。
    /// 施設（買い切り）とも同じ部費を取り合う。</para>
    /// </summary>
    public static ContractCatalog Default { get; } = new()
    {
        Contracts = new[]
        {
            // スカウト網: 新入生の質。Lv1 は従来のスカウト費と同額・同効果（＝据え置き）。
            new ContractDef
            {
                Id = "scouting",
                Name = "スカウト網",
                Tiers = new[]
                {
                    new ContractTier(),
                    // 効果1＝新入生の質（ScoutTalentAdd）／効果2＝入部前にどこまで見えるか（ProspectDisclosure）／
                    // 効果3＝スカウト候補の枠数・見立ての段（ScoutSlots, issue #867）。
                    // Lv1 は従来のスカウト費と同額で質も据え置き。上げると質より先に「見通し」が良くなる。
                    new ContractTier { AnnualCost = 100, ScoutTalentAdd = 0, ProspectDisclosure = 0.15, ScoutSlots = 2 },   // 県内を回る
                    new ContractTier { AnnualCost = 250, ScoutTalentAdd = 3, ProspectDisclosure = 0.45, ScoutSlots = 3 },   // 近隣県まで足を伸ばす
                    new ContractTier { AnnualCost = 420, ScoutTalentAdd = 6, ProspectDisclosure = 0.75, ScoutSlots = 4 },  // 全国に網を張る
                },
            },
            // 遠征: 県外の学校と練習試合が組める（相手の幅＝実戦成長の相手ティアの幅）。
            new ContractDef
            {
                Id = "expedition",
                Name = "遠征",
                Tiers = new[]
                {
                    new ContractTier(),
                    new ContractTier { AnnualCost = 60, OutOfPrefectureOpponents = true },
                },
            },
            // 専門コーチ: 分野別指導力の実効値を底上げする。監督自身の指導力は変えないので、
            // 解約すればその年から元に戻る（雇っている間だけ効く）。
            // issue #865: +10→+20→+50（効き目を引き上げる。現行は +50）。CoachingSlope(0.005)自体は
            // 監督本人の指導力全般に効く係数なので変えていない＝コーチ契約だけを強める。
            new ContractDef
            {
                Id = "coach_batting",
                Name = "打撃コーチ",
                Tiers = new[] { new ContractTier(), new ContractTier { AnnualCost = 160, CoachingBattingAdd = 50 } },
            },
            new ContractDef
            {
                Id = "coach_pitching",
                Name = "投手コーチ",
                Tiers = new[] { new ContractTier(), new ContractTier { AnnualCost = 160, CoachingPitchingAdd = 50 } },
            },
            new ContractDef
            {
                Id = "coach_defense",
                Name = "守備走塁コーチ",
                Tiers = new[] { new ContractTier(), new ContractTier { AnnualCost = 160, CoachingDefenseAdd = 50 } },
            },
        },
    };
}

/// <summary>
/// 契約状態（契約ID→現在の段）。カタログ（費用・効果）は静的設定なので保存対象はこの辞書だけ。
/// </summary>
public sealed class ContractSet
{
    private readonly Dictionary<string, int> _levels = new();
    private readonly Dictionary<string, int> _scheduled = new();
    private readonly HashSet<string> _everContracted = new();

    public int LevelOf(string id) => _levels.TryGetValue(id, out var v) ? v : 0;

    /// <summary>段を直接据える。そのIDに予約があれば捨てる（決め直した＝予約より新しい意思）。段≧1にしたら「契約したことがある」を立てる。</summary>
    public void SetLevel(string id, int level)
    {
        _levels[id] = Math.Max(0, level);
        _scheduled.Remove(id);
        if (level > 0) _everContracted.Add(id);
    }

    /// <summary>
    /// いまの学校で、この契約を一度でも結んだことがあるか（段が0に戻っていても「ある」）。
    /// 段≧1なら必ず「ある」＝旧セーブ（この印を持たない）は段から読める（issue #1594）。
    /// </summary>
    public bool HasEverContracted(string id) => _everContracted.Contains(id) || LevelOf(id) > 0;

    /// <summary>「契約したことがある」の印だけを保存用に返す（段>0の分は段から導けるので省く）。</summary>
    public IReadOnlyCollection<string> EverContractedMarks => _everContracted;

    /// <summary>保存からの復元用: 「契約したことがある」の印を据える。</summary>
    public void MarkEverContracted(string id) => _everContracted.Add(id);

    /// <summary>転任で学校が変わるとき、この契約を「契約したことがない」状態へ戻す（段0・予約なし・印なし）。</summary>
    public void ResetForNewSchool(string id)
    {
        _levels.Remove(id);
        _scheduled.Remove(id);
        _everContracted.Remove(id);
    }

    public IReadOnlyDictionary<string, int> Levels => _levels;

    /// <summary>年度末に下がる予約（契約ID→年度末の総括の後の段）。予約が無いIDは載らない。</summary>
    public IReadOnlyDictionary<string, int> Scheduled => _scheduled;

    /// <summary>年度末に下がる段。予約が無ければ null（＝いまの段のまま）。</summary>
    public int? ScheduledLevelOf(string id) => _scheduled.TryGetValue(id, out var v) ? v : null;

    /// <summary>
    /// 年度末の総括の後にこの段へ下げる予約をする。いまの段以上なら下げではないので予約を捨てる
    /// （取り消しも兼ねる）。いまの段・効果は年度末まで変わらず、年額はいまの段で引かれる。
    /// </summary>
    public void ScheduleLevel(string id, int level)
    {
        var target = Math.Max(0, level);
        if (target >= LevelOf(id)) _scheduled.Remove(id);
        else _scheduled[id] = target;
    }

    /// <summary>解約の予約（年度末に0へ）。</summary>
    public void ScheduleCancel(string id) => ScheduleLevel(id, 0);

    /// <summary>予約を取り消す（契約を続ける）。</summary>
    public void ClearSchedule(string id) => _scheduled.Remove(id);

    /// <summary>年度末の総括（年額の引き落とし）の後に呼ぶ。予約した段へ下げ、予約を空にする。</summary>
    public void ApplyScheduled()
    {
        foreach (var kv in _scheduled) _levels[kv.Key] = Math.Max(0, kv.Value);
        _scheduled.Clear();
    }

    /// <summary>
    /// 新規ゲームの既定＝<b>何も契約していない</b>（監督決定 2026-08-11）。
    ///
    /// <para>スカウトは「金を払っている間だけ効く継続契約」で、払わなければ何も見えないし質も素のまま
    /// ＝<b>新入生は毎年8〜13人が勝手に入ってくる（受動枠）が、それが誰なのかは分からない</b>という
    /// 立ち上がりになる。以前は Lv1 を既定にして「年契約を導入しても収支が変わらない」ことを優先していたが、
    /// 監督が一度も選んでいない100万/年（Lv1 の年額）が既定で引かれ続けるのは筋が悪い。</para>
    /// </summary>
    public static ContractSet Initial() => new ContractSet();

    /// <summary>
    /// 年契約が無かった版（セーブ v1/v2）を読むときの既定。当時は
    /// <see cref="CareerCoefficients.ScoutCost"/>（＝スカウト網 Lv1 と同額）が固定で引かれていたので、
    /// 同額・同効果のスカウト網 Lv1 で読む＝<b>その進行の収支を後から変えない</b>。
    /// </summary>
    public static ContractSet LegacyScoutingLevel1()
    {
        var s = new ContractSet();
        s.SetLevel("scouting", 1);
        return s;
    }
}
