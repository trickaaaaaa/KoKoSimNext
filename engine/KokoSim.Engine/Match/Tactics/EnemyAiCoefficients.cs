namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 敵AIの三層（能力値ミス率・ティア引き出し・校風重み）の係数（設計書11, YAML駆動）。
/// 別途の難易度補正は持たない（§6: 対戦相手のティア分布で難易度が自然に決まる）。
/// </summary>
public sealed record EnemyAiCoefficients
{
    // ブラウザ版（IL2CPP→Emscripten）は、record が自動で作る GetHashCode（全プロパティを1つの式でつなぐ）の
    // 括弧の入れ子が256段を超えるとコンパイルできない（プロパティ約85個が上限）。自分で書いて自動生成を止める。
    // 等しい値は同じ型＝同じハッシュになるので Equals との約束は守れる（係数を辞書のキーには使っていない）。
    // LargeRecordHashCodeTests が見張る。
    public override int GetHashCode() => GetType().GetHashCode();

    // === ① 能力値層: 正着を選ぶ確率（設計書11 §1） ===
    /// <summary>最適解選択率 = Base + 采配能力 × PerSense（floor〜cap にクランプ）。采配能力は1〜100なので実際の値域は
    /// 0.554〜0.95＝既定の floor/cap は届かない（采配能力を範囲外へ広げたときの安全弁）。</summary>
    public double OptimalBase { get; init; } = 0.55;
    public double OptimalPerSense { get; init; } = 0.004;
    public double OptimalFloor { get; init; } = 0.50;
    public double OptimalCap { get; init; } = 0.98;
    /// <summary>正着を外したとき、無謀な盗塁に走る確率（残りは「見送って強攻」＝機会損失）。</summary>
    public double RecklessOnMissProb { get; init; } = 0.18;

    // === ② ティア層: 戦術の引き出し（設計書11 §2, 0=G〜7=S） ===
    public int SafetyBuntMinTier { get; init; } = 2;   // E: 状況に応じたセーフティ（AI はセーフティバントを出さない決定＝issue #1473 のため今は効かない）
    public int StealMinTier { get; init; } = 2;        // E: 状況に応じた盗塁
    public int GambleStartMinTier { get; init; } = 4;  // C: ギャンブル始動（好ジャンプ・意表）は上級の判断（G3b）
    // issue #67: 三盗は二盗より難度が高い判断のため、上位ティアのみに引き出しを絞る（単独の本盗は採用しない・#788）。
    public int StealThirdMinTier { get; init; } = 4;   // C: 状況を見極めた三盗
    public int SqueezeMinTier { get; init; } = 5;      // B: 上級
    public int HitAndRunMinTier { get; init; } = 5;    // B: 上級
    public int DepthMinTier { get; init; } = 2;        // E: 守備位置調整
    public int BuntShiftMinTier { get; init; } = 0;    // G: バントシフトは全ティア（issue #2388。敷かないと一塁手・三塁手がバントに届かない）
    public int AdvancedPolicyMinTier { get; init; } = 2; // E: カウント別配球（低め徹底/制球重視）
    public int InsidePolicyMinTier { get; init; } = 5; // B: 内角・釣り球
    public int GearMinTier { get; init; } = 4;         // C: ギアの先読み運用
    public int TimeoutMinTier { get; init; } = 2;      // E: 伝令の運用
    // 選手交代（設計書09 §6, C-2）: ベンチ運用の巧拙もティアで出る。
    public int PinchHitMinTier { get; init; } = 0;     // G: 代打は初級校も持つ基本の引き出し（設計書11 §2・#1046）
    public int PinchRunMinTier { get; init; } = 2;     // E: 代走の使いどころ（#1046 で C→E へ緩和＝G/F だけ据え置き）
    public int DefensiveSubMinTier { get; init; } = 3; // D: 守備固め
    // 1球采配（設計書15 §2.3, Phase C）: カウントを読んだ球単位の判断は上級の引き出し。
    public int PitchTacticsMinTier { get; init; } = 2; // E: カウント別の基本判断（追い込まれ矯正/3-0待て等）

    // === ③ 校風層: 采配傾向の重み（設計書11 §3） ===
    // 機動力野球
    // issue #2158（2026-12-07）: 互角の相手にフル采配の機動力校が1試合あたり約1点損をし、勝率が0.40前後まで
    // 落ちていた（NationTests.AggregateModel_StaysCalibrated_WhenStrongerSideUsesFullTactics の (55,55)/(57,49) が
    // 下限ぎりぎり〜割れ）。内訳の掃引（強さ55vs55・TacticalSense80・600試合×seed1-3の平均、Nation/Issue2158DiagnosticsTEMP
    // 相当）で切ったところ、損の主因は盗塁（二盗。三盗はTierRank3では引き出しにも乗らず無関係・スクイズ/エンドラン/
    // ギャンブル始動もTierRank3では引き出し未満で無関係＝下のMinTier参照）: 盗塁の損益分岐
    // （StealMinSuccessFor）を緩める側（旧0.08）は「損をする盗塁を選ばない」という不変条件を校風ぶんだけ
    // 破る設計だったため、頻度（旧1.7）と合わさって負のEVの盗塁企図を積み重ねていた。緩めを0に戻し（損益分岐を
    // 割らない）、頻度も1.4へ落として負けを数%（設計書11 §5 の想定）まで戻した。送りバントも早め発動
    // （旧SacBuntFromInning-2）＋頻度1.4が二番目の損要因だったため、早めは-1・頻度は1.2へ落とした
    // （完全に Standard と同じにはしない＝校風の色は残す）。
    public double SmallBallStealFactor { get; init; } = 1.4;
    public double SmallBallBuntFactor { get; init; } = 1.2;
    public int SmallBallBuntInningEarlier { get; init; } = 1;   // 送りバント開始回を早める
    public double SmallBallHitAndRunFactor { get; init; } = 1.8;
    /// <summary>
    /// 盗塁の損益分岐（<see cref="TacticsCoefficients.StealMinSuccessFor"/>）を校風で緩めない（0＝緩めなし）。
    /// 旧0.08は「多少無理でも走る」という意図的な負のEV許容だったが、issue #2158 の実測で損の主因と判明＝
    /// 「損をする盗塁を選ばない」不変条件（<see cref="StandardTacticsBrain.AttemptSteal"/>）を校風層だけ破っていた。
    /// 機動力の色は頻度（<see cref="SmallBallStealFactor"/>）側だけで出す。
    /// </summary>
    public double SmallBallStealMinSuccessRelax { get; init; } = 0.0;
    public double SmallBallGambleStartFactor { get; init; } = 1.8;     // 機動力校はギャンブル始動を多用（G3b）
    // 強打・待球
    public double PowerBuntFactor { get; init; } = 0.30;
    public double PowerTakeFactor { get; init; } = 1.5;
    public double PowerSqueezeFactor { get; init; } = 0.40;
    // 守り勝つ野球
    public double DefensiveBuntFactor { get; init; } = 1.4;
    public int DefensiveCoastLeadEarlier { get; init; } = 1;   // 早めに流す（温存）
    public int DefensiveSubInningEarlier { get; init; } = 1;   // 守備固めを早める（守り勝つ）
    // 機動力野球: 代走を早めに使う
    public int SmallBallPinchRunInningEarlier { get; init; } = 1;
    // 全員野球（issue #2478・設計書11 §3）: 代打・代走・継投を小刻みに動かす（型なしの約1.5倍が目標・オーナー決定 2026-12-23）。
    // 回を早めるのが主（どのティアでも機会がほぼ同じ割合で増える）。上限・上積みを大きく緩めると、強豪だけ2〜3倍に増える。
    public int TotalBaseballPinchHitInningEarlier { get; init; } = 2;
    public int TotalBaseballPinchHitCeilingRelax { get; init; } = 1;
    public int TotalBaseballPinchHitImprovementRelax { get; init; } = 1;
    public int TotalBaseballPinchRunInningEarlier { get; init; } = 1;
    public int TotalBaseballPinchRunSpeedCeilingRelax { get; init; } = 1;
    // 豪腕依存: マウンドへ行かず任せがち（守備伝令を絞る）
    public double AceDependentDefenseTimeoutKeepProb { get; init; } = 0.45;

    // === ④ 監督傾向層: 采配の癖の重み（issue #55, 校風と別軸で0〜2個重なる） ===
    // 1) バント多用
    public double BuntHeavyBuntFactor { get; init; } = 1.5;
    public int BuntHeavyBuntInningEarlier { get; init; } = 2;
    // 2) 盗塁・エンドラン好き
    public double RunAndGunStealFactor { get; init; } = 1.6;
    public double RunAndGunHitAndRunFactor { get; init; } = 1.8;
    // 盗塁の損益分岐を緩めない（0＝緩めなし。issue #2987・オーナー決定 2026-12-25）。校風 SmallBall の
    // SmallBallStealMinSuccessRelax（#2158）と揃える＝損になる盗塁を許さず、癖は頻度（上の1.6倍・エンドラン1.8倍）だけで出す。
    // 旧0.06は「強肩捕手×全員50で企図0件」（#838）を根拠に残していたが、盗塁が起きていない測定で損をしない裏付けにならなかった。
    public double RunAndGunStealMinSuccessRelax { get; init; } = 0.0;
    // 3) エース酷使: 継投しきい値（RelievePitchMargin）を引き上げ＝より引っ張る（諸刃＝疲労で被打率上昇）。
    //    旧 AceOveruseHardCapAdd はハードキャップ撤廃（issue #356）に伴い撤去。
    public double AceOveruseRelieveMarginFactor { get; init; } = 1.6;
    // 4) 継投早め: しきい値を大きく下げ＋守備固めを早める
    public double QuickHookRelieveMarginFactor { get; init; } = 0.45;
    public int QuickHookDefensiveSubInningEarlier { get; init; } = 1;
    // 5) 代打積極: 発動を早め・候補条件を緩める
    public int AggressivePinchHitInningEarlier { get; init; } = 2;
    public int AggressivePinchHitCeilingRelax { get; init; } = 6;   // 代打対象の打者ミート上限を上げる
    public int AggressivePinchHitImprovementRelax { get; init; } = 4; // 控えに求める上積みを下げる
    // 6) 抜擢型: 調子重み（BattingScore に step あたりこれだけ上乗せして起用判断）＋起用の最低調子段階
    public double PromoterConditionWeight { get; init; } = 9.0;
    public int PromoterMinConditionStep { get; init; } = 1;   // Good(+1)以上の控えのみ抜擢対象
    // 7) スクイズ好き
    public double SqueezeLoverSqueezeFactor { get; init; } = 2.0;
    // 8) 強気ギア: 飛ばすギアを早め・長め、流すのは遅らせる
    public int AggressiveGearPushInningsMore { get; init; } = 1;
    public int AggressiveGearPushDiffMore { get; init; } = 1;
    public int AggressiveGearCoastLeadLater { get; init; } = 2;
    // 9) 慎重: 一塁空きの強打者に敬遠を選びやすい（基準 IntentionalWalkProb との Math.Max なので基準より上にする）
    public double CautiousIntentionalWalkProb { get; init; } = 0.7;
    public int CautiousIntentionalWalkMinPowerRelax { get; init; } = 4; // 敬遠対象のパワー下限を下げる

    // === ⑤ エース温存層: 先発選択（issue #42, 設計書11 §2/§3） ===
    /// <summary>ローテ運用（先発差し替え）自体の最低ティア（0=G〜7=S）。未満は常時エース先発。</summary>
    public int AceRestMinTier { get; init; } = 3;   // D: ローテ運用の基本判断
    /// <summary>温存確率スコアの基準値（他項の加点前）。</summary>
    public double AceRestBase { get; init; } = 0.05;
    /// <summary>相手とのティア差（自校が格上なほど加点）1段あたりの重み。</summary>
    public double AceRestTierGapWeight { get; init; } = 0.05;
    /// <summary>この試合の後に残るラウンド数（決勝なら0＝加点なし）1ラウンドあたりの重み。</summary>
    public double AceRestRoundsRemainingWeight { get; init; } = 0.05;
    /// <summary>エースの直近消耗負荷（0〜1に正規化）の重み。</summary>
    public double AceRestFatigueWeight { get; init; } = 0.35;
    /// <summary>消耗負荷を見る直近日数の窓（#41 TournamentPitchLedger.PitchesWithin）。</summary>
    public int AceRestFatigueWindowDays { get; init; } = 7;
    /// <summary>消耗負荷=1.0とみなす基準球数。</summary>
    public double AceRestFatigueReferencePitches { get; init; } = 100.0;
    public double AceRestFloor { get; init; } = 0.0;
    public double AceRestCap { get; init; } = 0.85;
    /// <summary>豪腕依存: 打線は水物＝エースにほぼ常に頼る（温存スコアを大きく減衰）。</summary>
    public double AceRestAceDependentFactor { get; init; } = 0.2;
    /// <summary>守り勝つ野球: 先の相手を見据えた継投・ローテ管理に積極的。</summary>
    public double AceRestDefensiveMindedFactor { get; init; } = 1.6;
    /// <summary>全員野球: 選手層を使い回す方針の一環でローテにも積極的。</summary>
    public double AceRestTotalBaseballFactor { get; init; } = 1.4;

    // === ⑥ 高度な継投層（issue #209 で配線 → issue #1046 で実戦投入） ===
    // 疲労/球数上限を超えた「高度な継投トリガー」（崩れ・僅差終盤・動揺）の②ティア引き出し。
    // #209 では既定99＝無効で配線した（2段運用の①）。#1046 で設計値（崩れ=0 G-F基本・僅差終盤=2 E・動揺=2 E）へ
    // 下げて実戦投入した＝相手校が疲労以外の理由でも継投するようになる（現実の高校野球並みの積極さ）。
    // 通るのは AiTacticsBrain（相手校・委任采配・裏試合フルシム）だけで、StandardTacticsBrain 駆動の
    // games_10k/games_10k_tactics 帯・決定論baseline の「素の采配」経路は高度トリガーを一切持たない＝不変。
    // BrainFor を使う帯（ホームラン帯）と AI games の決定論baseline は動くので再測/再生成する。
    /// <summary>崩れ（イニング内の大量失点）による火消し継投の最低ティア（0=G-F も持つ基本の引き出し）。</summary>
    public int BlowupReliefMinTier { get; init; } = 0;
    /// <summary>僅差終盤（点差×イニング）の早め継投の最低ティア（2=E・状況判断の引き出し）。</summary>
    public int CloseLateReliefMinTier { get; init; } = 2;
    /// <summary>動揺（連続出塁）による投手切替の最低ティア（2=E・状況判断の引き出し）。</summary>
    public int RattledReliefMinTier { get; init; } = 2;
    /// <summary>
    /// 動揺（連続出塁）による投手切替をする最初の回（issue #2306・2026-12-12 オーナー決定 案A）。これより前の回は、動揺しても
    /// 先発を引っ張る（高校野球の監督の普通の振る舞い）。<b>先発だけ</b>に掛かる＝救援投手は3回まででも動揺で替える（issue #2370）。以前は歯止めが無く、先発の約14%が3回までに動揺で替わっていた
    /// （球数の中央値24・その回の失点 平均1.2）。崩れ・週の球数の上限・疲れによる交代は対象外＝何回でも替える。
    /// </summary>
    public int RattledReliefFromInning { get; init; } = 4;
    /// <summary>崩れ判定: 当該半イニングの失点がこの数以上で火消し継投の候補。</summary>
    public int BlowupRunsInInning { get; init; } = 5;
    /// <summary>僅差終盤とみなす回（この回以降）。</summary>
    public int CloseLateFromInning { get; init; } = 7;
    /// <summary>僅差とみなす得失点差の絶対値の上限（守備側視点）。</summary>
    public int CloseLateMaxScoreDiff { get; init; } = 2;
    /// <summary>僅差終盤の早め継投: 疲労margin をこの倍率まで前倒しして早発火（&lt;1.0=早め）。</summary>
    public double CloseLateReliefMarginFactor { get; init; } = 0.6;
    /// <summary>③校風・豪腕依存: 高度継投の実効ティアをこの段だけ下げる（引っ張る＝関門を通りにくく）。</summary>
    public int AceDependentReliefTierPenalty { get; init; } = 2;
    /// <summary>③校風・守り勝つ: 高度継投の実効ティアをこの段だけ上げる（厚め・早め）。</summary>
    public int DefensiveMindedReliefTierBonus { get; init; } = 1;
    /// <summary>③校風・全員野球: 疲労の基本トリガー（目安＋余裕の球数）よりこの球数だけ早く、次の投手へつなぐ（小刻みな継投・issue #2478）。0＝型なしと同じ。</summary>
    public double TotalBaseballReliefPitchesEarlier { get; init; } = 55.0;
    /// <summary>③校風・全員野球: 早めの継投を始める回（この回以降）。序盤から替えると、球数がかさむ下位の学校だけ目安（1試合2回）を超える。</summary>
    public int TotalBaseballReliefFromInning { get; init; } = 6;

    // === ⑥b 相手校の代打・代走 baseline（issue #1046） ===
    // StandardTacticsBrain 素の交代条件は「現実の高校野球より控えめ」で、強豪校だと候補が一人も出ない
    // （ミート上限46を全員超える）。相手校（AiTacticsBrain）だけ、全校一律で条件を現実並みに引き上げる
    // baseline（AiTacticsBrain.ApplyAiBaseline）。校風・監督傾向が先に掛かり、この baseline が最後に重なる（AiTacticsBrain.ApplyAiBaseline）。既定の
    // StandardTacticsBrain・games_10k(_tactics) 帯は素のままで不変＝この baseline を通らない。
    /// <summary>代打を考え始める回を前倒し（7→6）。</summary>
    public int AiPinchHitInningEarlier { get; init; } = 1;
    /// <summary>代打候補にする打者ミート上限を引き上げ（46→74＝強豪の不調打者も候補に）。</summary>
    public int AiPinchHitCeilingRelax { get; init; } = 28;
    /// <summary>控えに求める上積みを下げる（12→8）。</summary>
    public int AiPinchHitImprovementRelax { get; init; } = 4;
    /// <summary>代打評価にパワーを混ぜる重み（打力の総合, 設計書11 §4）。</summary>
    public double AiPinchHitPowerWeight { get; init; } = 0.6;
    /// <summary>代打評価の左右の相性ボーナス（設計書11 §4）。</summary>
    public double AiPinchHitPlatoonBonus { get; init; } = 6.0;
    /// <summary>得点圏（場面）でミート上限をさらに緩める幅（設計書11 §4）。</summary>
    public int AiPinchHitRispCeilingBonus { get; init; } = 8;
    /// <summary>代走を考え始める回を前倒し（8→7）。</summary>
    public int AiPinchRunInningEarlier { get; init; } = 1;
    /// <summary>代走候補にする走者の走力上限を引き上げ（44→52）。</summary>
    public int AiPinchRunSpeedCeilingRelax { get; init; } = 8;
    /// <summary>代走に求める走力の上積みを下げる（22→12）。</summary>
    public int AiPinchRunImprovementRelax { get; init; } = 10;

    // === ⑧ 上級差の層（issue #1295, 設計書11 §2・§4） ===
    /// <summary>
    /// 相手校一律の内角攻め（釣り球）の確率。有利カウントで強打者でも満塁でもないとき、この確率で
    /// <see cref="PitchPolicy.InsideAttack"/> へ切り替える。使えるのは <see cref="InsidePolicyMinTier"/> 以上だけ
    /// ＝下位ティアには引き出しが無く、素の判断から落ちる。
    /// </summary>
    public double AiInsideAttackProb { get; init; } = 0.30;
    /// <summary>伝令の温存: このティア以上は、残り回数が <see cref="TimeoutReserveKeep"/> 以下のあいだ終盤まで使わない。</summary>
    public int TimeoutReserveMinTier { get; init; } = 4;   // C: 残回数管理
    /// <summary>温存する伝令の回数（残りがこの回数以下なら終盤まで取っておく）。</summary>
    public int TimeoutReserveKeep { get; init; } = 1;
    /// <summary>温存を解く回（この回以降は残りを使い切ってよい）。</summary>
    public int TimeoutReserveFromInning { get; init; } = 7;

    // --- 作戦の察知（設計書11 §1・§2「名門はウエスト・ピッチアウトを高精度で察知」・issue #1490） ---
    /// <summary>
    /// 守備側AIがこちらの作戦（スクイズ・盗塁）を読む力の倍率 = 1 + (采配能力 − 50) × <see cref="ReadSensePerPoint"/>
    /// + (ティア − <see cref="ReadTierNeutral"/>) × <see cref="ReadTierStep"/>（<see cref="ReadMultMin"/>〜<see cref="ReadMultMax"/>）。
    /// スクイズのウエスト確率とピッチアウト確率の両方に掛かる（既存の上限クランプは掛けたあとも守る）。
    /// 采配AIを持たない守備（標準采配）は常に×1.0＝従来と同一。
    /// </summary>
    public double ReadSensePerPoint { get; init; } = 0.01;
    public double ReadTierStep { get; init; } = 0.06;
    /// <summary>倍率が1.0になるティア（3=D。相手校の中位）。</summary>
    public int ReadTierNeutral { get; init; } = 3;
    public double ReadMultMin { get; init; } = 0.4;
    public double ReadMultMax { get; init; } = 1.8;

    // === ⑦ 守備位置操作層（issue #255, 設計書09 §2.3/§6.2・設計書11） ===
    // AIが「守備位置の入替（無料）」と「コンバート継投」を打てるようにする層。#209 と同じ2段運用で
    // 入れ（①既定オフで配線 → ②有効化して帯を実測 → 採否）、実測の結果このティアで採用した
    // （オーナー決定 2026-07-26）。この層を通るのは AiTacticsBrain（相手校・委任采配）だけで、
    // StandardTacticsBrain は恒等のまま＝games_10k/tactics 帯・決定論baseline は動かない。

    // --- A-2: 僅差終盤の守備位置最適化（オーナー決定 2026-07-26） ---
    /// <summary>守備位置の入替の最低ティア（3=D。守備固め <see cref="DefensiveSubMinTier"/> と同じ引き出し帯）。</summary>
    public int DefenseSwapMinTier { get; init; } = 3;
    /// <summary>入替を検討する回（この回以降）。A-2＝終盤限定。</summary>
    public int DefenseSwapFromInning { get; init; } = 7;
    /// <summary>僅差とみなす得失点差の絶対値の上限（守備側視点）。A-2＝接戦限定。</summary>
    public int DefenseSwapMaxScoreDiff { get; init; } = 2;
    /// <summary>入替に必要な守備スコアの最小改善量。小さな改善で毎回動かさないための下限。</summary>
    public double DefenseSwapMinGain { get; init; } = 4.0;
    /// <summary>③校風・守り勝つ: 入替の実効ティアをこの段だけ上げる（守備の組み替えに積極的）。</summary>
    public int DefensiveMindedSwapTierBonus { get; init; } = 1;
    /// <summary>③校風・豪腕依存: 入替の実効ティアをこの段だけ下げる（投手任せで守備を動かさない）。</summary>
    public int AceDependentSwapTierPenalty { get; init; } = 1;

    // 守備位置ごとの重み（issue #1709: 試合前のスタメン配置と試合中の入替が同じ評価＝DefensePlacement で使う。
    // 評価 = 重み × 実効守備力 ＋ 肩 × 位置別の肩の重み）。捕手は配置だけで使い、入替・コンバート継投の対象外。投手・DHは対象外。
    public double DefenseWeightCatcher { get; init; } = 1.00;
    public double DefenseWeightShortstop { get; init; } = 1.00;
    public double DefenseWeightCenterField { get; init; } = 0.90;
    public double DefenseWeightSecondBase { get; init; } = 0.80;
    public double DefenseWeightThirdBase { get; init; } = 0.70;
    public double DefenseWeightRightField { get; init; } = 0.55;
    public double DefenseWeightLeftField { get; init; } = 0.45;
    public double DefenseWeightFirstBase { get; init; } = 0.30;

    // --- DH解除（issue #1492, 設計書09 §6・設計書11） ---
    // DHを守備に就かせる＝守りの上手いDHが重い守備位置の下手な野手に代わり、その野手の打順に投手が入る（DH消滅）。
    // 打線を弱める手なので、守りでリードを守りきる終盤だけ・守備の改善が打力の損失を明確に上回るときだけ打つ。
    /// <summary>DH解除の最低ティア（4=C。野手を1人退場させ投手に打たせる上級の運用）。</summary>
    public int DhReleaseMinTier { get; init; } = 4;
    /// <summary>DH解除を検討する回（この回以降）。</summary>
    public int DhReleaseFromInning { get; init; } = 8;
    /// <summary>DH解除を検討するリード差の上限（守備側視点。リード中のみ＝1〜この値）。</summary>
    public int DhReleaseMaxLead { get; init; } = 2;
    /// <summary>解除に必要な改善量の最小値（守備スコアの改善 − 打力の損失）。</summary>
    public double DhReleaseMinGain { get; init; } = 8.0;
    /// <summary>打力の損失の換算係数（退く野手と代わりに打つ投手の打力差 × これを守備スコアの改善から引く）。</summary>
    public double DhReleaseBatCost { get; init; } = 0.5;

    // --- B-1: 打力温存のコンバート継投（オーナー決定 2026-07-26） ---
    /// <summary>コンバート継投の最低ティア（5=B。交代枠を1つ払う上級の運用）。</summary>
    public int ConvertReliefMinTier { get; init; } = 5;
    /// <summary>現投手の打力 (Contact+Power)/2 がこれ以上のときだけ、通常継投の代わりに守備へ回す。</summary>
    public double ConvertReliefMinBatting { get; init; } = 60.0;
}
