using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 敵AI・委任采配（設計書11）。<see cref="StandardTacticsBrain"/> の判断に三層を被せる:
/// ③校風で係数を偏らせ、②ティアで使える戦術を絞り、①能力値で正着からブレさせる。
/// 「AIは同じ采配システムの選択肢を選ぶだけ」＝AI専用の裏ルールを作らない（不変条件）。
/// 委任采配は本クラスをプレイヤー自身の采配能力＋Standard校風で使う（§7）。
/// </summary>
public sealed class AiTacticsBrain : ITacticsBrain, IPitchTacticsBrain, IExplainTactics
{
    private readonly StandardTacticsBrain _inner;
    private readonly AiProfile _profile;
    private readonly EnemyAiCoefficients _ai;
    private readonly DefensePlacement _placement;
    private readonly double _optimalProb;

    public AiTacticsBrain(
        AiProfile profile,
        TacticsCoefficients? baseCoeff = null,
        BaserunningCoefficients? baserunning = null,
        EnemyAiCoefficients? aiCoeff = null,
        Players.FormCoefficients? form = null,
        Nation.LineupCoefficients? lineup = null,
        Players.SkillCoefficients? skills = null,
        FieldingCoefficients? fielding = null,
        Nation.Roster.PersistentRosterCoefficients? roster = null)
    {
        _profile = profile;
        _ai = aiCoeff ?? new EnemyAiCoefficients();
        _placement = new DefensePlacement(_ai, fielding, roster);
        // ③ 校風で采配係数を偏らせ、⑥b 相手校一律の交代 baseline を重ねて、共通の基準采配を構成する。
        var styled = ApplyStyle(baseCoeff ?? new TacticsCoefficients(), profile.Style, _ai);
        var withBaseline = ApplyAiBaseline(styled, _ai);
        _inner = new StandardTacticsBrain(withBaseline, baserunning, form, lineup, skills);
        // ① 采配能力→最適解選択率。
        _optimalProb = MathUtil.Clamp(
            _ai.OptimalBase + profile.TacticalSense * _ai.OptimalPerSense, _ai.OptimalFloor, _ai.OptimalCap);
    }

    /// <summary>三層プロファイル（采配能力・ティア・校風）。伝令の効き目が采配能力を読む（issue #714）。</summary>
    public AiProfile Profile => _profile;

    /// <summary>この AI が最適解を選ぶ確率（テスト・寸評用）。</summary>
    public double OptimalProbability => _optimalProb;

    /// <summary>
    /// この AI が守備側のとき、こちらの作戦（スクイズ・盗塁）を読む力の倍率（設計書11 §1・§2・issue #1490）。
    /// 采配能力が高く・ティアが高いほど大きい（名門は高精度で察知、弱い監督は見抜けない）。
    /// </summary>
    public double ReadMultiplier => MathUtil.Clamp(
        1.0 + (_profile.TacticalSense - 50) * _ai.ReadSensePerPoint
            + (_profile.TierRank - _ai.ReadTierNeutral) * _ai.ReadTierStep,
        _ai.ReadMultMin, _ai.ReadMultMax);

    /// <summary>
    /// 観測用の判断内訳を吐くか（設計書17 §5 P4, F3）。観測が有効なときだけ GameEngine が立てる。
    /// 判断そのものには一切影響しない（文字列を1本組むだけ）。
    /// </summary>
    public bool ExplainDecisions { get; set; }

    public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng)
    {
        // ③校風込みの基準采配 → ②ティアで実行可能な範囲へ丸め → ①能力値を外すと強攻に落ちる
        // （盗塁の無謀ブレはPhase D-2dで毎球采配側＝CallPitchActionへ移設済み）。
        var sign = TierGateOffense(_inner.CallOffense(s, rng));
        return MathUtil.Chance(_optimalProb, rng) ? sign : OffensiveSign.Swing;
    }

    /// <summary>ゴロゴーは学校の強さ・校風によらず同じ割合で使う（issue #3521・オーナー決定）。</summary>
    public bool CallContactPlay(in TacticsSituation s, IRandomSource rng) => _inner.CallContactPlay(s, rng);

    public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng)
    {
        var d = TierGateDefense(_inner.CallDefense(s, rng));
        // 能力値ミス: 守備陣形・配球・ギアの設定を最適から外す（素の配置に戻す）。
        if (!MathUtil.Chance(_optimalProb, rng))
        {
            d = DefensiveTactics.Default;
        }
        // 1点で負けが決まる場面の前進守備は、学校の強さ・采配能力によらない（issue #2435）。
        if (s.RunFromThirdEndsGame) d = d with { Infield = DefenseDepth.In };
        return d;
    }

    /// <summary>
    /// 1球采配（設計書15 §2.3, C-2／盗塁は Phase D-2d）。強攻/待て・配球方針・ギアの本体は
    /// ②引き出し（PitchTacticsMinTier）で運用可否、①能力値で好機を逃す（PA頭のCallDefenseと同じ丸め方）。
    /// 盗塁は本体と独立のティア下限（StealMinTier）を持つ別軸（旧 TierGateOffense/Misfire の毎球版）。
    /// </summary>
    public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng)
    {
        var d = _inner.CallPitchAction(s, rng);
        var optimal = MathUtil.Chance(_optimalProb, rng);

        var coreOk = optimal && _profile.TierRank >= _ai.PitchTacticsMinTier;
        var batting = coreOk ? d?.Batting : null;
        var policy = coreOk ? d?.Policy : null;
        // 釣り球・内角攻め（設計書11 §2）は上級の引き出し。下位ティアは素の判断から落とす（PA頭の TierGateDefense と同じ関門）。
        if (policy == PitchPolicy.InsideAttack && _profile.TierRank < _ai.InsidePolicyMinTier) policy = null;
        var gear = coreOk ? d?.Gear : null;

        // 盗塁（設計書12 §5「セオリー vs 意表」）: 正着を外すと（①）、無謀な盗塁に走ることがある
        // （旧 Misfire、ティア不問。二盗のみ＝無謀を働くのは従来からの型で、三盗はセオリー判断時のみ）。
        // 正着どおりなら②ティア（狙う塁ごとに独立の下限。issue #67: 三盗は二盗より高いティアを要求）
        // を満たした時だけ_innerの判断（試みるか＋始動種別＋狙う塁）を使う。ギャンブル始動は別途、
        // さらに上級の判断（GambleStartMinTier）。
        StartType? steal;
        var stealTarget = d?.StealTarget ?? StealTarget.Second;
        if (!optimal)
        {
            steal = s.Base.OnFirst is not null && s.Base.OnSecond is null && s.Base.Outs < 2
                    && MathUtil.Chance(_ai.RecklessOnMissProb, rng)
                ? StartType.Normal
                : null;
            stealTarget = StealTarget.Second;
        }
        else
        {
            var stealTierOk = stealTarget switch
            {
                StealTarget.Third => _profile.TierRank >= _ai.StealThirdMinTier,
                _ => _profile.TierRank >= _ai.StealMinTier,
            };
            steal = stealTierOk ? d?.StealAttempt : null;
        }
        if (steal == StartType.Gamble && _profile.TierRank < _ai.GambleStartMinTier) steal = StartType.Normal;

        // 観測（設計書17 §5 P4）: この AI は「スコア比較」ではなく「①能力値の当たり外れ×②ティア関門」で
        // 手を絞る構造なので、候補スコアを捏造せず<b>関門の通過状況をそのまま</b>出す。
        // 素の判断（_inner）とティア下限を並べれば「なぜその手になったか」が1行で読める。
        var explanation = ExplainDecisions
            ? string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "inner={0}/{1}/{2}/{3},optimal={4}(p={5:F2}),tier={6},minPitch={7},minSteal={8}",
                d?.Batting?.ToString() ?? "-", d?.Policy?.ToString() ?? "-",
                d?.Gear?.ToString() ?? "-", d?.StealAttempt?.ToString() ?? "-",
                optimal ? 1 : 0, _optimalProb, _profile.TierRank, _ai.PitchTacticsMinTier, _ai.StealMinTier)
            : null;

        return batting is null && policy is null && gear is null && steal is null && explanation is null
            ? null
            : new PitchTacticsDirective(batting, policy, gear, steal, stealTarget, explanation);
    }

    public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng)
    {
        if (_profile.TierRank < _ai.TimeoutMinTier) return false;       // ②引き出しになければ使えない
        if (!_inner.CallOffenseTimeout(s, rng)) return false;
        if (ShouldReserveTimeout(s.OffenseTimeoutsLeft, s.Inning)) return false;   // 上級は終盤のために取っておく
        return MathUtil.Chance(_optimalProb, rng);                       // ①使いどころを外すことがある
    }

    public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng)
    {
        if (_profile.TierRank < _ai.TimeoutMinTier) return false;
        if (!_inner.CallDefenseTimeout(s, rng)) return false;
        if (ShouldReserveTimeout(s.DefenseTimeoutsLeft, s.Inning)) return false;
        // ③豪腕依存はマウンドへ行かず任せがち。
        if (_profile.Style == SchoolStyle.AceDependent
            && !MathUtil.Chance(_ai.AceDependentDefenseTimeoutKeepProb, rng))
        {
            return false;
        }
        return MathUtil.Chance(_optimalProb, rng);
    }

    /// <summary>
    /// 伝令の温存（設計書11 §4「残回数管理」・issue #1295）。上級（<see cref="EnemyAiCoefficients.TimeoutReserveMinTier"/> 以上）は
    /// 残りが <see cref="EnemyAiCoefficients.TimeoutReserveKeep"/> 回以下になったら、終盤（<see cref="EnemyAiCoefficients.TimeoutReserveFromInning"/> 回）まで
    /// 使わず取っておく。下位は残りがある限り使う＝序盤に使い切って終盤に残らない。
    /// </summary>
    private bool ShouldReserveTimeout(int timeoutsLeft, int inning)
        => _profile.TierRank >= _ai.TimeoutReserveMinTier
           && timeoutsLeft <= _ai.TimeoutReserveKeep
           && inning < _ai.TimeoutReserveFromInning;

    // --- 選手交代（設計書09 §6, C-2）: ②ティアで運用可否、①能力値で好機を逃す ---

    public Players.Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng)
    {
        if (_profile.TierRank < _ai.PinchHitMinTier) return null;         // ②引き出しになければ運用しない
        var pick = _inner.CallPinchHit(s, rng);
        if (pick is null) return null;
        return MathUtil.Chance(_optimalProb, rng) ? pick : null;          // ①使いどころを外して好機を逃す
    }

    public (Players.Player Runner, Players.Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng)
    {
        if (_profile.TierRank < _ai.PinchRunMinTier) return null;
        var pick = _inner.CallPinchRun(s, rng);
        if (pick is null) return null;
        return MathUtil.Chance(_optimalProb, rng) ? pick : null;
    }

    public (Players.Player Out, Players.Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng)
    {
        if (_profile.TierRank < _ai.DefensiveSubMinTier) return null;
        var pick = _inner.CallDefensiveSub(s, rng);
        if (pick is null) return null;
        return MathUtil.Chance(_optimalProb, rng) ? pick : null;
    }

    /// <summary>
    /// 守備位置の入替＝コンバート（issue #255 A-2, 設計書09 §2.3）。オーナー決定 A-2＝<b>僅差終盤限定</b>で、
    /// リードを守る場面だけ守備を組み替える（無料の手なので毎回やらせると帯が大きく動くため範囲を絞る）。
    /// ③校風で実効ティアを補正し、②ティア関門（既定 <c>DefenseSwapMinTier</c>=3＝D 以上が通る）で
    /// 運用可否を決め、①能力値で好機を掴めるかを引く。関門を通らない限り RNG は一切引かない。
    /// </summary>
    public (int SlotA, int SlotB)? CallDefenseSwap(in DefenseSwapSituation s, IRandomSource rng)
    {
        if (DefenseEffectiveTier() < _ai.DefenseSwapMinTier) return null;   // ② 引き出しになければ運用しない（RNG不使用）

        // A-2: 終盤かつ僅差のときだけ。ここまでも RNG は引かない。
        if (s.Inning < _ai.DefenseSwapFromInning) return null;
        if (System.Math.Abs(s.ScoreDiff) > _ai.DefenseSwapMaxScoreDiff) return null;

        var best = BestSwap(s);
        if (best is null) return null;

        // ① 能力値: 改善に気づけるか。外すとそのまま＝好機を逃す（他の判断と同じ丸め方）。
        return MathUtil.Chance(_optimalProb, rng) ? best : null;
    }

    /// <summary>③校風による守備操作の実効ティア（守り勝つ＝積極的／豪腕依存＝投手任せで動かさない）。入替・DH解除が共有する。</summary>
    private int DefenseEffectiveTier() => _profile.TierRank + _profile.Style switch
    {
        SchoolStyle.DefensiveMinded => _ai.DefensiveMindedSwapTierBonus,
        SchoolStyle.AceDependent => -_ai.AceDependentSwapTierPenalty,
        _ => 0,
    };

    /// <summary>
    /// DH解除（issue #1492, 設計書09 §6・設計書11）。DHを守備に就かせる手＝守りの上手いDHが負担の重い位置の下手な野手に代わり、
    /// その野手の打順スロットへ投手が入る（DH消滅）。打線を弱める手なので<b>リードを守る終盤限定</b>。
    /// ③校風で実効ティアを補正し、②ティア関門（既定 <c>DhReleaseMinTier</c>=4＝C 以上が通る）、①能力値で好機を掴めるかを引く。
    /// 関門を通らない限り RNG は一切引かない。
    /// </summary>
    public Field.FieldPosition? CallReleaseDh(in DhReleaseSituation s, IRandomSource rng)
    {
        if (DefenseEffectiveTier() < _ai.DhReleaseMinTier) return null;   // ② 引き出しになければ運用しない（RNG不使用）
        if (s.Inning < _ai.DhReleaseFromInning) return null;
        if (s.ScoreDiff < 1 || s.ScoreDiff > _ai.DhReleaseMaxLead) return null;   // リードを守る場面のみ

        var best = BestDhRelease(s);
        if (best is null) return null;

        // ① 能力値: 改善に気づけるか。外すとそのまま＝好機を逃す（他の判断と同じ丸め方）。
        return MathUtil.Chance(_optimalProb, rng) ? best : null;
    }

    /// <summary>
    /// DHが就いたときの利得が最大の守備位置を返す（RNG不使用＝決定論）。
    /// 利得 = 負担重み × (DHのその位置での守備 − 退く野手の守備) − DhReleaseBatCost × max(0, 野手の打力 − 投手の打力)。
    /// 捕手は専門職なので動かさない（重み表に載せない）。同値は打順スロットの小さい方（決定論の担保）。
    /// </summary>
    private Field.FieldPosition? BestDhRelease(in DhReleaseSituation s)
    {
        if (s.DhSlot < 0 || s.DhSlot >= s.Lineup.Count) return null;
        var dh = s.Lineup[s.DhSlot];
        var pitcherBat = BattingOf(s.Pitcher);
        Field.FieldPosition? best = null;
        var bestGain = _ai.DhReleaseMinGain;   // これ未満の改善では解除しない（> で比較＝閾値ちょうどは不採用）
        var n = System.Math.Min(s.Lineup.Count, s.Swappable.Count);
        for (var i = 0; i < n; i++)
        {
            if (i == s.DhSlot || !s.Swappable[i]) continue;
            var fielder = s.Lineup[i];
            if (DefenseWeight(fielder.Position) is not { } w) continue;
            // 左投げを捕手・二塁・三塁・遊撃へ入れない規則は守備固めと同じ単一ソース（捕手は重み表に無く対象外）。
            if (dh.Throws == Players.Handedness.Left && Field.FieldPositions.IsRightThrowOnly(fielder.Position)) continue;
            var gain = w * (dh.AtPosition(fielder.Position).Fielding - fielder.Fielding)
                       - _ai.DhReleaseBatCost * System.Math.Max(0.0, BattingOf(fielder) - pitcherBat);
            if (gain > bestGain) { bestGain = gain; best = fielder.Position; }
        }
        return best;
    }

    /// <summary>打力の目安（ミート・パワーの平均を物理層の効きで読む。ConvertTargetFor と同じ物差し）。</summary>
    private double BattingOf(Players.Player p)
        => (_inner.AbilityEffect.Phys(p.Contact) + _inner.AbilityEffect.Phys(p.Power)) / 2.0;

    /// <summary>
    /// 守備の評価（<see cref="DefensePlacement.ScoreAt"/>＝試合前のスタメン配置と同じ1本。issue #1709）の総和を
    /// 最も改善する1組を返す（RNG不使用＝決定論）。入替(a,b)の改善量 =
    /// 新しい配置の評価 − 今の配置の評価（位置の重み×適性込みの守備力＋肩の重み。打撃は枠に依らず相殺する）。
    /// スタメンの時点で同じ評価の最適配置になっているので、顔ぶれが同じなら改善は出ない＝入替が起きるのは
    /// 途中交代で配置が崩れたときだけ。
    /// 捕手は専門職（リード・捕球）なので動かさない＝候補から外す。
    /// 同値は (slotA, slotB) の小さい方を採る（決定論の担保）。
    /// </summary>
    private (int SlotA, int SlotB)? BestSwap(in DefenseSwapSituation s)
    {
        (int A, int B)? best = null;
        var bestGain = _ai.DefenseSwapMinGain;   // これ未満の改善では動かさない（> で比較＝閾値ちょうどは不採用）
        var delta = _inner.AbilityEffect.DeltaInt;
        var n = System.Math.Min(s.Lineup.Count, s.Swappable.Count);
        for (var a = 0; a < n; a++)
        {
            if (!s.Swappable[a] || DefenseWeight(s.Lineup[a].Position) is null) continue;
            for (var b = a + 1; b < n; b++)
            {
                if (!s.Swappable[b] || DefenseWeight(s.Lineup[b].Position) is null) continue;
                var pa = s.Lineup[a]; var pb = s.Lineup[b];
                var gain = _placement.ScoreAt(pa, pb.Position, delta) + _placement.ScoreAt(pb, pa.Position, delta)
                           - _placement.ScoreAt(pa, pa.Position, delta) - _placement.ScoreAt(pb, pb.Position, delta);
                if (gain > bestGain) { bestGain = gain; best = (a, b); }
            }
        }
        return best;
    }

    /// <summary>守備位置の重み。投手・捕手・DHは入替・コンバート継投の対象外なので null。</summary>
    private double? DefenseWeight(Field.FieldPosition pos)
        => pos == Field.FieldPosition.Catcher ? null : _placement.Weight(pos);

    /// <summary>
    /// 継投の判断を見るだけの口（測定・テスト用・issue #2306）。交代を決めたときに理由と局面を渡す。乱数にも状態にも触れない＝
    /// 付けても外しても試合は1ビットも変わらない。既定 null。
    /// </summary>
    public System.Action<PitchingChangeDecision, PitchingChangeSituation>? PitchingChangeObserver { get; set; }

    /// <summary>
    /// 継投（設計書11 §4, issue #209）。基本トリガー（疲労・球数上限）は必ず尊重（Standardと同一・RNG不使用）。
    /// その上に高度トリガー（崩れ・僅差終盤・動揺）を②ティア関門・③校風・①能力値ミスで被せる。
    /// 高度トリガーの各 MinTier の既定は 崩れ=0／僅差終盤=2／動揺=2（issue #1046 で実戦投入済み）＝該当ティアの相手校では
    /// 発火する。StandardTacticsBrain は高度トリガーを持たず基本トリガーの時しか RNG を引かない
    /// （＝games_10k/tactics 帯・決定論baseline は不変）。人選は PickReliever の横断ランキング（控え全員の投手能力を同じ土俵で比べる）。
    /// </summary>
    public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
    {
        var d = DecidePitchingChange(s, rng);
        if (d is { } decided) PitchingChangeObserver?.Invoke(decided, s);
        return d;
    }

    private PitchingChangeDecision? DecidePitchingChange(in PitchingChangeSituation s, IRandomSource rng)
    {
        // 基本トリガー（疲労margin/週間球数）は無条件に尊重（決定論・RNG不使用。ハードキャップは撤廃, issue #356）。
        // 人選だけ横断ランキングに載せ替える（issue #209 Phase B。RNG非依存＝決定論）。
        if (_inner.CallPitchingChange(s, rng) is { } basic)
        {
            var basicReliever = PickReliever(s, _inner.Skills, _inner.AbilityEffect.DeltaInt);
            return basic with { Reliever = basicReliever, ConvertTo = ConvertTargetFor(s, basicReliever) };
        }

        // 交代先がいなければ高度トリガーも意味を持たない（＝RNGを引かず素通り）。
        if (!s.ReliefAvailable) return null;

        // この回にもう替えた投手を、高度トリガー（崩れ・動揺・僅差終盤）でまた替えない。崩れは回の失点を数えるので、
        // 継いだ投手にも付いて回り、打席ごとに投手を替え続けてしまう（issue #1742）。疲労の基本トリガーは上で通してある。
        if (s.PitcherChangedThisInning) return null;

        // ②ティア関門×③校風で高度トリガーの発火条件だけを判定（ここまで RNG は一切引かない）。
        var reason = EvaluateAdvancedRelief(s);
        if (reason is null) return null;

        // ①能力値: 最適な継投の好機を掴む確率（専用Fork由来の rng を消費）。外すと続投＝好機を逃す。
        if (!MathUtil.Chance(_optimalProb, rng)) return null;
        var reliever = PickReliever(s, _inner.Skills, _inner.AbilityEffect.DeltaInt);
        return new PitchingChangeDecision(reason.Value, reliever, ConvertTargetFor(s, reliever));
    }

    /// <summary>
    /// コンバート継投の行き先（issue #255 B-1, 設計書09 §6.2）。継投がすでに決まった上で、
    /// 「元投手の打力が高いので打順に残したい」ときだけ通常継投の代わりに守備へ回す。
    /// 打順に残す判断なので<b>非DHのみ</b>（DH制では元投手はもともと打席に立たない）。
    /// ②ティア関門（既定 <c>ConvertReliefMinTier</c>=5＝B 以上が通る）。RNG不使用＝決定論。
    /// 行き先は<b>負担の最も軽い守備位置</b>（＝押し出す野手の損失が最小）。同重みなら Fielding が低い方、
    /// それも同値なら打順スロットの小さい方を採る。
    /// </summary>
    private Field.FieldPosition? ConvertTargetFor(in PitchingChangeSituation s, Players.Player? reliever)
    {
        if (_profile.TierRank < _ai.ConvertReliefMinTier) return null;
        if (reliever is null) return null;            // 人選が無いと行き先を決められない＝通常継投に落とす
        if (s.UsesDh) return null;                    // 「打順に残す」判断は非DHでのみ意味を持つ
        if (s.CurrentPitcher is not { } pitcher) return null;
        if (s.DefenseLineup is not { } lineup || s.SwappableSlots is not { } swappable) return null;

        // 元投手の打力（ミート・パワーの平均）が閾値未満なら普通に替える＝打線に残す価値がない。
        if ((_inner.AbilityEffect.Phys(pitcher.Contact) + _inner.AbilityEffect.Phys(pitcher.Power)) / 2.0 < _ai.ConvertReliefMinBatting) return null;

        Field.FieldPosition? target = null;
        var bestWeight = double.PositiveInfinity;
        var bestFielding = int.MaxValue;
        var n = System.Math.Min(lineup.Count, swappable.Count);
        for (var i = 0; i < n; i++)
        {
            if (!swappable[i] || DefenseWeight(lineup[i].Position) is not { } w) continue;
            var f = lineup[i].Fielding;
            if (w > bestWeight || (w == bestWeight && f >= bestFielding)) continue;
            bestWeight = w; bestFielding = f; target = lineup[i].Position;
        }
        return target;
    }

    /// <summary>
    /// 横断ランキングによる継投人選（issue #209 Phase B, 設計書11 §4）。控え全員を実能力値
    /// （<see cref="Players.PitcherAttributes.ReliefScore"/>）で比較して最良を返す（RNG不使用＝決定論）。
    ///
    /// 同点のときだけ「投手として置かれている控え」を優先する（オーナー判断 2026-08-02: 現状維持）。
    /// 判定の材料は選手の属性ではなく<b>配置</b>（<see cref="FieldPosition.Pitcher"/>）＝#366 §④ が
    /// 抹殺対象外とした軸で、旧 <c>c.Pitching is not null</c> と生成経路上つねに同値
    /// （<c>StrengthTeamFactory.onMound</c> も <c>RosterTeamBuilder.asPitcher</c> も守備位置と連動していた）。
    /// <see cref="Players.PitcherAttributes.ReliefScore"/> は整数和なので同点は実際に起きる
    /// （実測: 校力35で最大3.63%・校力50以上では0%）。
    /// 候補が無ければ null（engine 既定＝控えの先頭にフォールバック）。
    /// <para>火消し（issue #907・設計書10 §2.2）を持つ候補は比較値に <see cref="Players.SkillCoefficients.FiremanReliefScoreBonus"/>
    /// を足す＝能力が少し劣っても火消しを優先して送る。</para>
    /// </summary>
    internal static Players.Player? PickReliever(in PitchingChangeSituation s, Players.SkillCoefficients skills,
        int abilityDelta = Players.AbilityScale.Delta)
    {
        Players.Player? bestPlaced = null; var bestPlacedScore = double.NegativeInfinity;
        Players.Player? bestOther = null; var bestOtherScore = double.NegativeInfinity;
        foreach (var c in s.ReliefCandidates)
        {
            // 全選手が投手能力を持つ（#381）＝ランク不能で除外される候補はもう無い。
            var score = c.Pitching.ReliefScore(delta: abilityDelta) + Game.SkillModel.ReliefScoreBonus(c.Skills, skills);
            if (c.Position == Field.FieldPosition.Pitcher)
            {
                if (score > bestPlacedScore) { bestPlacedScore = score; bestPlaced = c; }
            }
            else
            {
                if (score > bestOtherScore) { bestOtherScore = score; bestOther = c; }
            }
        }
        if (bestPlaced is null) return bestOther;                        // 投手枠の控えゼロ→守備の誰かが上がる
        if (bestOther is not null && bestOtherScore > bestPlacedScore) return bestOther;  // 上回れば配置外から
        return bestPlaced;
    }

    /// <summary>
    /// 高度な継投トリガーの条件判定（RNG不使用）。③校風で実効ティアを補正し（豪腕依存＝引っ張る／
    /// 守り勝つ＝早め）、②各トリガーの引き出し（MinTier）を満たしたものから理由を返す。既定の MinTier は
    /// 崩れ=0／僅差終盤=2／動揺=2＝どれも満たさなければ null。
    /// </summary>
    private PitchingChangeReason? EvaluateAdvancedRelief(in PitchingChangeSituation s)
    {
        // ③ 校風による実効ティア補正。
        var effTier = _profile.TierRank + _profile.Style switch
        {
            SchoolStyle.AceDependent => -_ai.AceDependentReliefTierPenalty,   // 引っ張る＝関門を通りにくく
            SchoolStyle.DefensiveMinded => _ai.DefensiveMindedReliefTierBonus, // 厚め・早め
            _ => 0,
        };

        // 崩れ（連打・大量失点の火消し）: G-F でも持つ基本的な引き出し（設計書11 §4）。
        if (effTier >= _ai.BlowupReliefMinTier && s.RunsAllowedThisInning >= _ai.BlowupRunsInInning)
        {
            return PitchingChangeReason.Blowup;
        }

        // 動揺（連続出塁で動じた投手を切替。現状は伝令・イニング跨ぎでしか解けない, 設計書09/§4）。
        // 序盤（RattledReliefFromInning より前の回）は先発を動揺しても引っ張る（issue #2306 案A）。歯止めは先発だけ＝救援投手は
        // 3回まででも動揺で替えられる（issue #2370・オーナー決定 2026-12-17）。
        if (effTier >= _ai.RattledReliefMinTier && s.PitcherRattled
            && (!s.PitcherIsStarter || s.Inning >= _ai.RattledReliefFromInning))
        {
            return PitchingChangeReason.Rattled;
        }

        // 僅差終盤（点差×イニング）: 疲労margin を前倒しした早め継投で締める。
        if (effTier >= _ai.CloseLateReliefMinTier
            && s.Inning >= _ai.CloseLateFromInning
            && System.Math.Abs(s.DefenseScoreDiff) <= _ai.CloseLateMaxScoreDiff
            && s.FatiguePitches >= s.StaminaTarget + s.RelieveMargin * _ai.CloseLateReliefMarginFactor)
        {
            return PitchingChangeReason.CloseLate;
        }

        // 全員野球（校風）: 中盤からは、疲労の基本トリガー（目安＋余裕の球数）を待たずに次の投手へつなぐ（issue #2478）。
        // ティアは問わない＝実効ティアを上げるだけでは、もとから関門を全部通る E 以上の学校で何も変わらない。
        if (_profile.Style == SchoolStyle.TotalBaseball && s.Inning >= _ai.TotalBaseballReliefFromInning
            && s.FatiguePitches >= s.StaminaTarget + s.RelieveMargin - _ai.TotalBaseballReliefPitchesEarlier)
        {
            return PitchingChangeReason.Fatigue;
        }

        return null;
    }

    /// <summary>
    /// 打順の並べ替え（設計書11 §4「オーダー編成」, issue #48）。③豪腕依存は「打線は水物」で
    /// 調子によるいじりをしない。①戦術眼が足りないと気づかず見送る（他の判断と同じ丸め方）。
    /// </summary>
    public IReadOnlyList<Players.Player> ComposeBattingOrder(IReadOnlyList<Players.Player> order, IRandomSource rng)
    {
        if (_profile.Style == SchoolStyle.AceDependent) return order;
        if (!MathUtil.Chance(_optimalProb, rng)) return order;
        return _inner.ComposeBattingOrder(order);
    }

    // --- ② ティア・ゲート: 引き出しにない高度な戦術は素の手へ落とす ---

    private OffensiveSign TierGateOffense(OffensiveSign sign)
    {
        var rank = _profile.TierRank;
        return sign switch
        {
            OffensiveSign.SafetyBunt when rank < _ai.SafetyBuntMinTier => OffensiveSign.SacrificeBunt,
            // スクイズは三塁走者ありの局面＝標準の送りバント判定が意図的に除外している局面。バントへ置換せず強攻へ落とす。
            OffensiveSign.Squeeze when rank < _ai.SqueezeMinTier => OffensiveSign.Swing,
            OffensiveSign.HitAndRun when rank < _ai.HitAndRunMinTier => OffensiveSign.Swing,
            _ => sign,
        };
    }

    private DefensiveTactics TierGateDefense(DefensiveTactics d)
    {
        var rank = _profile.TierRank;
        var infield = rank < _ai.DepthMinTier ? DefenseDepth.Normal : d.Infield;
        var outfield = rank < _ai.DepthMinTier ? DefenseDepth.Normal : d.Outfield;
        var shift = d.BuntShift && rank >= _ai.BuntShiftMinTier;
        var gear = rank < _ai.GearMinTier ? PitcherGear.Normal : d.Gear;
        var policy = d.Policy;
        if (policy == PitchPolicy.InsideAttack && rank < _ai.InsidePolicyMinTier) policy = PitchPolicy.Auto;
        else if (policy != PitchPolicy.Auto && rank < _ai.AdvancedPolicyMinTier) policy = PitchPolicy.Auto;
        return d with { Infield = infield, Outfield = outfield, BuntShift = shift, Gear = gear, Policy = policy };
    }

    // --- ③ 校風: 采配係数の重み付け（同じ局面でも手が変わる） ---

    /// <summary>
    /// ⑥b 相手校一律の交代 baseline（issue #1046・設計書11 §4）。StandardTacticsBrain 素の交代条件は
    /// 現実の高校野球より控えめ（強豪校だと代打候補が一人も出ない）なので、相手校だけ条件を現実並みへ
    /// 引き上げる＝代打はミート上限を上げ求める上積みを下げ、打力の総合・左右の相性・場面を評価に入れる。
    /// 代走は回・走力上限・上積みを緩める。校風（<see cref="ApplyStyle"/>）・監督傾向はこの baseline の<b>下</b>に先に掛かる
    /// （実際の順は <c>EnemyAiFactory</c>：監督傾向→校風→baseline。baseline が最後に上書きする）。
    /// StandardTacticsBrain 素（games_10k/tactics 帯）はこの baseline を通らないので不変。
    /// </summary>
    private static TacticsCoefficients ApplyAiBaseline(TacticsCoefficients b, EnemyAiCoefficients ai)
        => b with
        {
            PinchHitFromInning = System.Math.Max(1, b.PinchHitFromInning - ai.AiPinchHitInningEarlier),
            PinchHitContactCeiling = b.PinchHitContactCeiling + ai.AiPinchHitCeilingRelax,
            PinchHitImprovement = System.Math.Max(1, b.PinchHitImprovement - ai.AiPinchHitImprovementRelax),
            PinchHitPowerWeight = ai.AiPinchHitPowerWeight,
            PinchHitPlatoonBonus = ai.AiPinchHitPlatoonBonus,
            PinchHitRispCeilingBonus = ai.AiPinchHitRispCeilingBonus,
            PinchRunFromInning = System.Math.Max(1, b.PinchRunFromInning - ai.AiPinchRunInningEarlier),
            PinchRunSpeedCeiling = b.PinchRunSpeedCeiling + ai.AiPinchRunSpeedCeilingRelax,
            PinchRunImprovement = System.Math.Max(1, b.PinchRunImprovement - ai.AiPinchRunImprovementRelax),
            PitchTacticsInsideAttackProb = ai.AiInsideAttackProb,
        };

    private static TacticsCoefficients ApplyStyle(TacticsCoefficients b, SchoolStyle style, EnemyAiCoefficients ai)
        => style switch
        {
            SchoolStyle.SmallBall => b with
            {
                StealProb = Clamp01(b.StealProb * ai.SmallBallStealFactor),
                StealMinSuccess = MathUtil.Clamp(b.StealMinSuccess - ai.SmallBallStealMinSuccessRelax, 0.4, 0.99),
                // issue #67: 機動力校は三盗も同じ重みで多用する（狙う塁ごとに専用係数は設けない）。
                // 緩めは既定0（issue #2158）。機動力の色は仕掛ける頻度とギャンブル始動の多さで出す。
                // 下限クランプ（0.30）は、係数を戻して緩めを大きくしても「3回に1回も生きない三盗」は選ばない安全網
                // （二盗の下限0.4と同じ役割。三盗は見込みの天井が低いぶん一段下）。
                StealThirdProb = Clamp01(b.StealThirdProb * ai.SmallBallStealFactor),
                StealThirdMinSuccess = MathUtil.Clamp(b.StealThirdMinSuccess - ai.SmallBallStealMinSuccessRelax, 0.30, 0.99),
                // 一・二塁の重盗も三盗と同じ重み・同じ下限（issue #2430）。ティアの下限も狙う塁＝三塁の StealThirdMinTier を使う。
                DoubleStealProb = Clamp01(b.DoubleStealProb * ai.SmallBallStealFactor),
                DoubleStealMinSuccess = MathUtil.Clamp(b.DoubleStealMinSuccess - ai.SmallBallStealMinSuccessRelax, 0.30, 0.99),
                GambleStartProb = Clamp01(b.GambleStartProb * ai.SmallBallGambleStartFactor),
                SacBuntProb = Clamp01(b.SacBuntProb * ai.SmallBallBuntFactor),
                HitAndRunProb = Clamp01(b.HitAndRunProb * ai.SmallBallHitAndRunFactor),
                PinchRunFromInning = System.Math.Max(1, b.PinchRunFromInning - ai.SmallBallPinchRunInningEarlier),
            },
            SchoolStyle.PowerHitting => b with
            {
                SacBuntProb = Clamp01(b.SacBuntProb * ai.PowerBuntFactor),
                TakeProb = Clamp01(b.TakeProb * ai.PowerTakeFactor),
                SqueezeProb = Clamp01(b.SqueezeProb * ai.PowerSqueezeFactor),
            },
            SchoolStyle.DefensiveMinded => b with
            {
                SacBuntProb = Clamp01(b.SacBuntProb * ai.DefensiveBuntFactor),
                GearCoastMinLead = System.Math.Max(1, b.GearCoastMinLead - ai.DefensiveCoastLeadEarlier),
                DefensiveSubFromInning = System.Math.Max(1, b.DefensiveSubFromInning - ai.DefensiveSubInningEarlier),
            },
            // 全員野球: 代打・代走を考え始める回を早め、条件を少しだけ緩める（継投は EvaluateAdvancedRelief 側・issue #2478）。
            SchoolStyle.TotalBaseball => b with
            {
                PinchHitFromInning = System.Math.Max(1, b.PinchHitFromInning - ai.TotalBaseballPinchHitInningEarlier),
                PinchHitContactCeiling = b.PinchHitContactCeiling + ai.TotalBaseballPinchHitCeilingRelax,
                PinchHitImprovement = System.Math.Max(1, b.PinchHitImprovement - ai.TotalBaseballPinchHitImprovementRelax),
                PinchRunFromInning = System.Math.Max(1, b.PinchRunFromInning - ai.TotalBaseballPinchRunInningEarlier),
                PinchRunSpeedCeiling = b.PinchRunSpeedCeiling + ai.TotalBaseballPinchRunSpeedCeilingRelax,
            },
            // 豪腕依存・型なしは采配係数を素のまま使う（差は継投/伝令運用や層で出る）。
            _ => b,
        };

    private static double Clamp01(double v) => MathUtil.Clamp(v, 0.0, 1.0);
}
