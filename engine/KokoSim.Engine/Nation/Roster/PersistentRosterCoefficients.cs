namespace KokoSim.Engine.Nation.Roster;

/// <summary>
/// AI校の永続ロスター（設計書 OPEN-QUESTIONS Q19 / #80）の係数。学年人数・新入生の質・年間成長予算・
/// 年3節目の分割比。バランス調整でC#を書き換えないため data/coefficients.yaml に外出しする（不変条件#4）。
/// </summary>
public sealed record PersistentRosterCoefficients
{
    /// <summary>
    /// 1学年（新入生コホート）の人数（issue #384）。旧「野手8人＋投手プール」の固定編成を廃し、
    /// 同じ生成器を通した N 人にした。誰がどこを守るかは <see cref="AiTeamBuilder"/> が毎回選抜する。
    ///
    /// 既定11は旧編成の実測（8人＋創発した投手 約2.9人＝10.9人/学年）に合わせた値。ベンチ入り20人制
    /// （先発9＋控え野手8＋控え投手3）は3学年で 33人 ＞ 20 なので満たせる。3年引退直後（2学年＝22人）でも
    /// 守備8枠を割当てるだけの人数が残る。
    /// </summary>
    public int CohortSize { get; init; } = 11;

    /// <summary>
    /// 投手（マウンド適性の高い者）の下限人数（issue #177 → #384）。適性で誰も投手に寄らないコホートでも
    /// 投手能力の最良者をマウンドへ立てる＝投手0人化を構造的に防ぐ。判定は <see cref="AiTeamBuilder"/> 側。
    /// </summary>
    public int PitcherCountFloor { get; init; } = 1;

    /// <summary>
    /// 守備8枠の割当重みに足す打撃総合（<see cref="LineupOrderer.BattingScore"/>＝ミート・パワーの加重）の係数
    /// （issue ai-two-way-hitting-pitchers-start-as-fielders）。0＝従来どおり守備だけで先発を選ぶ。
    /// 既定2.0＝実効守備力（〜100程度）に対し打撃を2倍の重みで足す（600校の実測: 1.0 では先発野手の平均打撃 41.5・
    /// 控え投手の57%が最も打てない先発より打てるまま、2.0 で 42.0／42%。3.0 は 42.2／36% と頭打ち＝2.0 を採る）。
    /// 打撃は候補ごとの定数なので枠の割り振り（誰がどこを守るか）には効かず、誰を出すかにだけ効く。
    /// </summary>
    public double FieldSlotBattingWeight { get; init; } = 2.0;

    // 守備8枠の割当重みに足す「肩（地肩 Lv）×これ」の位置別係数（issue #767）。実野球の「肩の強い選手が
    // 遊撃・捕手・右翼に入る」を割当に入れる。0＝その位置は肩を見ない（従来どおり）。旧割当は肩を見ず、
    // 先発の肩は遊撃も一塁も同じ分布（p50 48前後）だった。肩は候補ごとの定数なので位置ごとの差だけが「誰がどこを
    // 守るか」に効き、全位置の平均ぶんは打撃と同じく「誰を出すか」に効く。
    public double FieldSlotArmWeightCatcher { get; init; } = 0.6;
    public double FieldSlotArmWeightFirstBase { get; init; } = 0.0;
    public double FieldSlotArmWeightSecondBase { get; init; } = 0.2;
    public double FieldSlotArmWeightThirdBase { get; init; } = 0.4;
    public double FieldSlotArmWeightShortstop { get; init; } = 0.6;
    public double FieldSlotArmWeightLeftField { get; init; } = 0.1;
    public double FieldSlotArmWeightCenterField { get; init; } = 0.3;
    public double FieldSlotArmWeightRightField { get; init; } = 0.5;

    /// <summary>守備位置ごとの肩の重み（<see cref="FieldSlotArmWeightCatcher"/> 等）。投手・DH は 0。</summary>
    public double FieldSlotArmWeight(Match.Field.FieldPosition pos) => pos switch
    {
        Match.Field.FieldPosition.Catcher => FieldSlotArmWeightCatcher,
        Match.Field.FieldPosition.FirstBase => FieldSlotArmWeightFirstBase,
        Match.Field.FieldPosition.SecondBase => FieldSlotArmWeightSecondBase,
        Match.Field.FieldPosition.ThirdBase => FieldSlotArmWeightThirdBase,
        Match.Field.FieldPosition.Shortstop => FieldSlotArmWeightShortstop,
        Match.Field.FieldPosition.LeftField => FieldSlotArmWeightLeftField,
        Match.Field.FieldPosition.CenterField => FieldSlotArmWeightCenterField,
        Match.Field.FieldPosition.RightField => FieldSlotArmWeightRightField,
        _ => 0.0,
    };

    /// <summary>
    /// 新入生（1年）の能力中心 = 学校Strength − これ（未熟スタート・3年間の実戦で開花）。
    /// 自校の <c>ProspectGenerator</c>（mental_mean 46 等）と同じ「新入生は未熟」の思想に合わせる。
    /// </summary>
    public double FreshmanGap { get; init; } = 8.0;

    /// <summary>名声由来の入学時上振れ（有名校は良い新入生が集まる）。中心に (Fame−50)×これ を加える。</summary>
    public double FameRecruitWeight { get; init; } = 0.04;

    /// <summary>
    /// 逆算配分のベースライン年間成長素点（在校生1人が1年で伸びる能力ポイント）。
    /// 残差はターゲット（進化後Strength）合わせで補正する（逆算配分）。
    /// </summary>
    public double AnnualGrowth { get; init; } = 6.0;

    /// <summary>3年（引退間際）の成長係数（引退が近いほど伸び代小）。1・2年は 1.0。
    /// 0.4→0.75（issue ai-roster-power-top-tier-all-sluggers, 2026-08-18）: 逆算配分の伸び g が大きい強豪ほど
    /// 2年が +g・3年が +0.4g で **2年が3年を追い越す**（実測: 全ティアで 58〜82% の校）。</summary>
    public double SeniorGrowthFactor { get; init; } = 0.75;

    /// <summary>逆算残差補正の1適用あたりの上限（一気に寄せず複数節目でならす・暴走防止）。</summary>
    public double MaxResidualPerNode { get; init; } = 4.0;

    /// <summary>年3節目の分割比（夏大会後 / 秋大会後 / 冬明け）。合計 1.0。</summary>
    public double SummerNodeShare { get; init; } = 0.34;
    public double AutumnNodeShare { get; init; } = 0.33;
    public double WinterNodeShare { get; init; } = 0.33;

    // 投手陣の型（AiPitchingStaff・issue #3562・オーナー決定 2026-12-31）。
    /// <summary>この強さ以上の学校は層が厚い型（B以上）。校風「豪腕依存」だけは強さによらずワンマン。</summary>
    public double StaffDeepFromStrength { get; init; } = 70.0;
    /// <summary>C以下の「豪腕依存」でない学校のうち、ワンマンの割合（豪腕依存の約1割と合わせて全体の15%）。</summary>
    public double StaffOneManShare { get; init; } = 0.055;
    /// <summary>C以下の「豪腕依存」でない学校のうち、2枚看板の割合（全体の25%）。残りがふつう。</summary>
    public double StaffTwinAcesShare { get; init; } = 0.28;
    /// <summary>ワンマンの、エースと2番手の差[Lv]の幅。</summary>
    public double StaffOneManGapMin { get; init; } = 15.0;
    public double StaffOneManGapMax { get; init; } = 20.0;
    /// <summary>ふつうの、エースと2番手の差[Lv]の幅（真ん中が1ランク）。</summary>
    public double StaffStandardGapMin { get; init; } = 7.0;
    public double StaffStandardGapMax { get; init; } = 13.0;
    /// <summary>2枚看板の、2番手と3番手の差[Lv]。</summary>
    public double StaffTwinAcesGap { get; init; } = 8.0;
    /// <summary>2枚看板の2人の差をこの幅[Lv]に収める。</summary>
    public double StaffTwinAcesWithin { get; init; } = 3.0;
    /// <summary>足りない差のうち、エースを伸ばして作る割合。残りは控えの伸びを減らして作る。</summary>
    public double StaffAceShare { get; init; } = 0.2;
    /// <summary>同・ワンマン（エースのほうを大きく伸ばす＝圧倒的なエース）。</summary>
    public double StaffOneManAceShare { get; init; } = 0.6;
    /// <summary>エースに足せる年間の伸びの上限（もとの伸びの何倍まで）。</summary>
    public double StaffAceGrowthFactor { get; init; } = 2.0;
    /// <summary>同・ワンマン（次のエースも控えのうちは抑えられているので、エースになった年に大きく伸びる）。</summary>
    public double StaffOneManAceGrowthFactor { get; init; } = 3.0;

    /// <summary>怪物（Phenom）係数。</summary>
    public PhenomCoefficients Phenom { get; init; } = new();
}

/// <summary>
/// 怪物（Phenom, 設計書 OPEN-QUESTIONS Q20 / #82）の係数。出現率・タイプ比・能力帯を外出しする（不変条件#4）。
/// 主軸／支持能力の「どの能力か」の対応は enum 構造なのでコード側（<see cref="PhenomPackages"/>）に置き、
/// 帯・確率・型比だけを係数化する（バランス調整の対象＝これらのみ）。
/// </summary>
public sealed record PhenomCoefficients
{
    /// <summary>
    /// 尖り型が1校の新入生コホートに1人現れる確率（全4000校一様・名声重み無し, Q20 §2）。
    /// 既定 0.00038 ≒ 全国 4000校で期待 1.5人/年（年1〜2人/全国, Q20 §3）。
    /// </summary>
    public double SpikeRatePerSchoolYear { get; init; } = 0.00038;

    /// <summary>総合型が1校の新入生コホートに1人現れる確率。既定 0.00008 ≒ 全国 期待 0.32人/年（数年に1人, Q20 §3）。</summary>
    public double AllRoundRatePerSchoolYear { get; init; } = 0.00008;

    /// <summary>尖り型5種の抽選重み（剛腕/超技巧/スラッガー/韋駄天/鉄砲肩）。合計は任意（正規化する）。</summary>
    public double AceWeight { get; init; } = 1.0;
    public double FinesseWeight { get; init; } = 1.0;
    public double SluggerWeight { get; init; } = 1.0;
    public double SpeedsterWeight { get; init; } = 1.0;
    public double StrongArmWeight { get; init; } = 1.0;

    /// <summary>主軸能力の帯（S帯 90+）。</summary>
    public int MainMin { get; init; } = 90;
    public int MainMax { get; init; } = 99;

    /// <summary>支持能力の底上げ帯（70〜80）。</summary>
    public int SupportMin { get; init; } = 70;
    public int SupportMax { get; init; } = 82;

    /// <summary>総合型の主要能力帯（S級・世代の怪物）。</summary>
    public int AllRoundMin { get; init; } = 82;
    public int AllRoundMax { get; init; } = 95;

    /// <summary>
    /// 自校の新入生（受動枠）に怪物が1人混じる年あたりの確率（issue #1468・2026-11-23 オーナー判断「たまに無条件で」）。
    /// <b>名声と関係ない</b>。型・帯は上の AI校と同じものを使う（<see cref="Season.ProspectPhenom"/>）。
    /// 既定 0.04 ≒ 25年に1人（30年で期待1.2人）。
    /// </summary>
    public double OwnIntakeRatePerYear { get; init; } = 0.04;

    /// <summary>
    /// スカウトの候補（中学生）1人が怪物である確率（issue #1468・「スカウトで見つける」）。名声と関係ない。
    /// 候補リストは枠×3人（Lv1 6人〜Lv3 12人）＝リストに怪物が居る年は Lv1 約3%・Lv3 約6%。勧誘に成功すると入部する。
    /// </summary>
    public double ScoutCandidateRate { get; init; } = 0.005;
}
