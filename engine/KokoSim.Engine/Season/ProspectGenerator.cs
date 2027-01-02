using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>新入生生成の係数（設計書04 §2.1・設計書01 §1.1b-c）。名声→総合力→凸凹配分。</summary>
public sealed record RosterCoefficients
{
    // ブラウザ版（IL2CPP→Emscripten）は、record が自動で作る GetHashCode（全プロパティを1つの式でつなぐ）の
    // 括弧の入れ子が256段を超えるとコンパイルできない（プロパティ約85個が上限）。自分で書いて自動生成を止める。
    // 等しい値は同じ型＝同じハッシュになるので Equals との約束は守れる（係数を辞書のキーには使っていない）。
    // LargeRecordHashCodeTests が見張る。
    public override int GetHashCode() => GetType().GetHashCode();

    /// <summary>
    /// C# 既定値の共有インスタンス。係数を注入できない場所（<see cref="PitcherRoleResolver.LeansPitcher(DevelopingPlayer)"/>
    /// など）から参照する。YAML 側と値が食い違うと導出が二重定義になるので、
    /// data/coefficients.yaml の roster: 節と既定値は必ず揃えること。
    /// </summary>
    public static readonly RosterCoefficients Default = new();

    public double IntakeMean { get; init; } = 10.0;
    public double IntakeSd { get; init; } = 1.5;
    public int IntakeMin { get; init; } = 8;
    public int IntakeMax { get; init; } = 13;
    // --- 投手適性→投手能力の創発（Issue #174: 生成時決め打ち廃止） ---
    /// <summary>
    /// 投手寄せ判定のバイアス（Issue #174）。投手適性に加算してから最良守備位置適性と比較する。
    /// 投手は守備8ポジの最大値（＝より多くの候補の max）と競うため、無バイアスだと創発投手率が
    /// 実プレイに必要な水準より低くなる。この加算で投手供給率を狙い値へ寄せる（帯校正で決める）。
    /// </summary>
    public double PitcherAptitudeBias { get; init; } = 8.0;
    /// <summary>
    /// 投手適性→投手能力の連続化スパン（Issue #174）。ロジスティック squash の幅。
    /// 投手寄せ重み w∈[0,1] は素の適性差（投手適性 − 最良守備適性・バイアス無し）、投手らしさ wRole は
    /// バイアス込みの適性差（投手適性＋bias − 最良守備適性）を、どちらも同じこの幅で squash して作る
    /// （w にバイアスを入れると全野手の打撃が下がり帯が動く）。小さいほど二極化（≒従来のON/OFF）、
    /// 大きいほどなだらか。投手能力の中心（制球/キレ/投手センス）は offCenter↔total を w で補間する。
    /// </summary>
    public double PitcherAptitudeWeightSpan { get; init; } = 6.0;

    /// <summary>
    /// 投手寄りか（<see cref="PitcherRoleResolver.LeansPitcher(DevelopingPlayer, RosterCoefficients)"/>）の
    /// 判定ゲタ（issue #1792）。投手総合（<see cref="Nation.TeamStrengthProfile.PitcherComposite"/>）が
    /// 打撃・守備の総合（<see cref="Nation.TeamStrengthProfile.NonPitcherComposite"/>）をこの値ぶん超えたら投手寄り。
    /// 生成時の能力配分（<see cref="PitcherWeight"/>/<see cref="RoleWeight"/>）は旧来どおり適性ベースのまま変えない
    /// （オーナー決定・分布不変）が、その配分で出来上がった能力を測ってから投手寄りかどうかを判定し直す側がこのゲタを使う。
    /// 入部時点の投手寄り率が旧判定の実測（32.88%）に揃うよう校正する（Balance CLI `pitcher-role-calibration`）。
    /// </summary>
    public double PitcherRoleGeta { get; init; } = 4.75;

    /// <summary>
    /// 投手寄り判定の遊び（ヒステリシス）半幅（issue #1792）。投手総合−打撃守備総合が
    /// [<see cref="PitcherRoleGeta"/>−この値, +この値] の帯に収まっている間は前回の判定
    /// （<see cref="DevelopingPlayer.PitcherRoleLastLeansPitcher"/>）を保つ＝能力が1つ上下しただけで
    /// 判定が入れ替わらない。<b>必ず <see cref="PitcherRoleGeta"/> の絶対値以上に取る</b>（不変条件）:
    /// そうしないと、能力をわざと同一レベルへ揃えた検証用の素体（全能力が同じ値＝差0）で遊びが効かず、
    /// <see cref="PitcherRoleResolver.SeedAptitudeForRole"/> で明示的に指定した役割が反映されない。
    /// </summary>
    public double PitcherRoleHysteresisBand { get; init; } = 10.0;

    /// <summary>
    /// 投手寄り判定の強さ補正の傾き（issue #1792）。<see cref="PitcherRoleGeta"/> は一般校
    /// （<see cref="TalentCenterDefault"/>）で校正した定数ゲタだが、投手総合の一部（球速・スタミナ）は
    /// 身体系ベースライン（<see cref="PhysicalCenterFor"/>・talentCenterへの連動が専門配分と傾きが違う）を
    /// 引くため、ゲタを定数のままにすると弱小校ほど投手寄りに／強豪校ほど野手寄りに判定が寄る
    /// （Issue #174「投手供給率は校の強さに連動しない」に抵触）。選手自身の「投手総合と打撃・守備総合の
    /// 平均」（<see cref="PitcherRoleResolver.LeansPitcher(DevelopingPlayer,RosterCoefficients)"/> が計算する
    /// baseline）が <see cref="PitcherRoleStrengthReference"/> からどれだけずれているかに、この傾きを掛けて
    /// 差へ足し戻す＝校の強さで生じた物差しのズレだけを打ち消す（w による投手寄せそのものは変えない）。
    /// </summary>
    public double PitcherRoleStrengthSlope { get; init; } = 0.09;

    /// <summary>
    /// <see cref="PitcherRoleStrengthSlope"/> の補正が0になる基準点（投手総合と打撃・守備総合の平均の
    /// 単位）。<see cref="TalentCenterDefault"/>（一般校）での実測値に合わせる＝一般校では
    /// <see cref="PitcherRoleGeta"/> の校正（32.88%・Balance CLI `pitcher-role-calibration`）がそのまま効く。
    /// </summary>
    public double PitcherRoleStrengthReference { get; init; } = 20.32;

    /// <summary>
    /// 「捕手として読める」下限適性（#589・設計書04 §2.3）。判定は
    /// <see cref="CatcherRoleResolver.ReadsAsCatcher(int,RosterCoefficients)"/> に集約する。
    ///
    /// 既定50は <see cref="Match.Fielding.FieldingCoefficients.AptitudeNeutral"/>＝適性補正が付かない点
    /// （×1.0）。これ未満は「捕手に置くと不利補正が付く＝不慣れ」なので、そこを境界に採る。
    /// 供給下限の発動率は実測0.122%（40,000コホート）＝ほぼ発動しない最小限の保険
    /// （design-04 §2.3「硬派さを損なわない最小限」）。
    /// </summary>
    public double CatcherAptitudeFloor { get; init; } = 50.0;

    // --- 総合力（名声由来）。既定は一般校相当。名声接続は SeasonEngine 側で talentCenter を渡す ---
    /// <summary>
    /// 総合力の既定中心値（＝専門能力の平均目標, 一般校）。名声が注入されている（<c>GameContext.Fame</c> が
    /// null でない）間は <see cref="TalentCenterFromFame"/> が決める値に置き換わり、この値は使われない。
    /// 使われるのは名声を追跡しない経路（<c>ctx.Fame is null</c>）のときの既定値と、<see cref="IntakeDropFor"/>・
    /// <see cref="PhysicalCenterFor"/> の下端アンカーだけ（issue #1031 で写像を再校正した後もこの2つの役割は不変）。
    /// issue #865 で入学時を下げたのはこの値ではなく <see cref="IntakeDrop"/>（練習で伸びる能力だけを下げる）。
    /// AI校（<see cref="Nation.Roster.AiRosterFactory.RecruitCenter"/>）はこの値を参照しない別経路。
    /// </summary>
    public double TalentCenterDefault { get; init; } = 32.0;

    /// <summary>
    /// 新入生の「練習で伸びる能力」だけを入学時に下げる量（issue #865・監督決定「入学時を下げて3年夏は同じ」）。
    /// 育成式を強めた（<see cref="TrainingCoefficients.BaseMainExp"/>）ぶん、弱く入って大きく育つ形にする。
    /// <para><b>お任せ（<see cref="TrainingPlan.Default"/>）で伸びない能力は下げない</b>（盗塁・送球精度・走塁・
    /// 球速・キレ・球威・バント）。下げても卒業まで取り戻せず、定常のチーム総合だけが落ちる（実測: 無名校 38.0→36.0）。
    /// 判定は <see cref="TrainingPresets.IntakeDropAbilities"/>＝お任せの土台の中身から導く（一覧を別に持たない。
    /// issue #2085 でお任せに足した球速・変化球の少量は伸びが下げ幅に届かないので含めない）。</para>
    /// <para>下げ幅は中心値が高いほど小さい（<see cref="IntakeDropFor"/>。名声で届く上限で0）。高い能力ほど伸びにくい育成式
    /// （必要exp＝100×1.04^Lv）なので、強豪の入学時を一律に下げると3年で取り戻せない（実測: 名声60 63.0→58.5）。</para>
    /// 既定は data/coefficients.yaml roster.intake_drop と一致。
    /// </summary>
    public double IntakeDrop { get; init; } = 12.0;

    /// <summary>
    /// 中心値 <paramref name="talentCenter"/> の新入生が、練習で伸びる能力を入学時にどれだけ下げて入るか。
    /// <see cref="TalentCenterDefault"/> 以下で満額、名声で届く上限（<see cref="FameTalentCenterCap"/>）で0、
    /// その間は線形（issue #865）。issue #1031 で写像の形を変えた後も、この下げ幅の"物差し"（下端
    /// <see cref="TalentCenterDefault"/>・上端 <see cref="FameTalentCenterCap"/>）は変えていない。
    /// </summary>
    public double IntakeDropFor(double talentCenter)
    {
        var span = FameTalentCenterCap - TalentCenterDefault;
        if (span <= 0) return talentCenter <= TalentCenterDefault ? IntakeDrop : 0.0;
        var fade = (FameTalentCenterCap - talentCenter) / span;
        return IntakeDrop * MathUtil.Clamp(fade, 0.0, 1.0);
    }
    public double TalentSd { get; init; } = 8.0;
    public double TalentMin { get; init; } = 10.0;
    public double TalentMax { get; init; } = 90.0;

    /// <summary>
    /// 名声(Fame, 0-100)→talentCenter写像で、恒等（center=fame）からの頭打ちが始まる名声値（issue #1031）。
    /// これ以下は名声そのものが中心値＝「名声のランク≒新入生の中心のランク」が厳密に成り立つ
    /// （2026-08-15案D〜2026-11-15改定前は指数飽和カーブが低〜中名声帯で立ち上がりすぎ、名声D(50〜59)の学校に
    /// AI B校相当の新入生が入っていた＝名声より1〜2段強い新入生が入る不具合。実測は issue #1031 参照）。
    /// </summary>
    public double FameTalentCenterKnee { get; init; } = 65.0;

    /// <summary>
    /// 名声がこの値未満では、新入生の質を <see cref="TalentCenterDefault"/>（名声0）から名声そのもの（この値）へ
    /// 直線でつなぐ（issue #3185）。名声60なら中心60（ここで恒等と一致するので値は飛ばない）。
    /// 下限32のまま平らだった名声0〜32でも、名声を上げれば新入生の質が上がる＝「毎年強くなる実感」の土台。
    /// </summary>
    public double FameTalentCenterRampEnd { get; init; } = 60.0;

    /// <summary>
    /// 頭打ち（<see cref="FameTalentCenterKnee"/> 超）の上振れ幅。頭打ちの上限（cap）は
    /// <see cref="FameTalentCenterCap"/>＝Knee＋これ。2026-11-15（issue #1031）に 50→13 へ再校正
    /// （旧値はDefaultからの全幅だったため、低〜中名声帯の立ち上がりが速すぎた）。
    /// 「名声を極めればB/Aの新入生が入ってよい」というオーナー決定（2026-08-15案D）自体は変えていない＝
    /// 頭打ちの値は Knee=65 のときcap=78（B帯）で、名声100でも75前後（SD8なので上位個体はA）に収まる。
    /// </summary>
    public double FameTalentCenterSpan { get; init; } = 13.0;

    /// <summary>
    /// 名声由来の上振れが頭打ちへ漸近する速さ（指数飽和の時定数, issue #127・#1031で再校正）。
    /// 小さいほど Knee 直後から早く頭打ちに近づき、大きいほど線形に近い緩やかな伸びになる。
    /// </summary>
    public double FameTalentCenterTau { get; init; } = 20.0;

    /// <summary>
    /// 名声が頭打ちへ漸近していった先の上限値（<see cref="IntakeDropFor"/> の「下げ0になる上端」としても使う）。
    /// </summary>
    public double FameTalentCenterCap => FameTalentCenterKnee + FameTalentCenterSpan;

    /// <summary>
    /// 名声(Fame, 0-100)から新入生の総合力中心(talentCenter)を求める（設計書04 §2.1・issue #127・#1031）。
    /// <see cref="FameTalentCenterKnee"/> 以下は恒等（center=fame）＝名声のランクと中心値のランクが一致する。
    /// ただし名声 <see cref="FameTalentCenterRampEnd"/>(60) 未満は <c>Default + 名声×(60−Default)/60</c> の直線（issue #3185）＝
    /// 名声0で中心Default（F相当・#1043の下限）、名声60で中心60。名声0〜32で平らだった区間は無くなった。
    /// 下限が無いと初期名声10の新規ゲームで中心10（総合力抽選の下限に張り付く）の新入生が入り、「Fから抜け出せない」が戻る。
    /// それを超えた分だけ指数飽和カーブで <see cref="FameTalentCenterCap"/> へ頭打ちする＝
    /// 「勝つ→怪物→また勝つ」の暴走防止（2026-08-15案Dのオーナー決定）は上側だけに残す。
    /// 2026-11-15（issue #1031）改定前は <c>TalentCenterDefault + Span×(1−e^(−fame/tau))</c> という
    /// Default基準の形で、低〜中名声帯の立ち上がりが速すぎ名声より1〜2段強い中心値になっていた（Fame=0で
    /// 厳密にDefaultと一致させる旧要件は、実際には名声未注入(null)の別経路でしか使われない一致だったので
    /// 撤回した＝<see cref="TalentCenterDefault"/> は名声未注入時の既定値としてだけ残す）。
    /// </summary>
    public double TalentCenterFromFame(double fame)
    {
        var f = Math.Max(0.0, fame);
        if (f < FameTalentCenterRampEnd && FameTalentCenterRampEnd > 0)
            return TalentCenterDefault + f * (FameTalentCenterRampEnd - TalentCenterDefault) / FameTalentCenterRampEnd;
        if (f <= FameTalentCenterKnee) return Math.Max(TalentCenterDefault, f);
        return FameTalentCenterCap - FameTalentCenterSpan * Math.Exp(-(f - FameTalentCenterKnee) / FameTalentCenterTau);
    }

    // --- ティア→能力の圧縮（issue #578 Step 1・OPEN-QUESTIONS Q24 の確定2） ---

    /// <summary>
    /// 強度→能力中心の圧縮写像のピボット（この強度の学校は圧縮の前後で変わらない）。
    /// <b>ここを平均帯（50）に置くと体験は変わらない</b>: 自校は <see cref="ProspectGenerator"/>（才能中心
    /// <see cref="TalentCenterDefault"/>=32・実力≒35）で生成されて圧縮の対象外なので、ピボット50なら
    /// D(50) の相手は 50 のままで自校との実力差が1ポイントも縮まらない。自校の実力域へ置くのが要件。
    /// </summary>
    public double TierCompressionPivot { get; init; } = 40.0;

    /// <summary>
    /// 強度→能力中心の圧縮率（1.0＝圧縮なし＝従来と1ビット一致）。小さいほどティア間の実力差が縮み、
    /// 格差マッチの得点差が緩む（issue #536 の実測: 実力差10ポイントごとに得点が約0.4倍）。
    /// <b>全国トップ校の絶対能力も同時に下がる</b>ので、値は実測（<c>simulate-tiers</c>）で決める。
    ///
    /// <para>2026-08-19（設計書21・案C）: 0.55 → <b>1.0（圧縮なし）</b>。ティア圧縮はAI校だけを寝かせるため表示ランクと中身が乖離した。
    /// 代わりに表示→物理の効き（<see cref="Players.AbilityEffectCoefficients"/>）を全員対称に寝かせる＝raw が中身。写像の式は
    /// 比較・実験用に残す（slope=1・knee=100 は恒等）。</para>
    /// </summary>
    public double TierCompressionSlope { get; init; } = 1.0;

    /// <summary>
    /// 圧縮を掛ける上限（この強度より上は圧縮せず、100 で元の尺度へ戻るよう傾きを起こす）。
    /// 100＝膝なし＝全帯域を一様に圧縮する。低い値ほど「低ティアだけ寝かせて上位は保つ」非線形になる
    /// （Q24 の確定3「低ティアだけ持ち上げる（非線形）」）。
    /// <para>一様圧縮（膝なし）は上位校の絶対能力まで削る: pivot40/slope0.55 では強度85の学校の能力中心が
    /// 64.75（表示A・中身B−）まで落ち、育て切った自校が全国最強級になる（実測 2026-08-10）。</para>
    /// <para>2026-08-18（issue prefecture-dominance）に 60→100＝膝なしへ。膝60は「上を100で元尺度へ戻す」
    /// 勾配1.225で上位帯の差を raw より拡大し（80→75.5 / 65→57.1）、県1位 vs 2位（差15）が単試合 99% で
    /// 同じ校が毎年優勝する主因だった。一様0.55の実測: 80vs75 63% / 80vs70 75% / 80vs65 86% / 80vs60 92%。
    /// 上位校の絶対能力の代償はオーナー承認済み。</para>
    /// </summary>
    public double TierCompressionKnee { get; init; } = 100.0;

    /// <summary>
    /// 学校の強度（<see cref="Nation.School.Strength"/>）を能力中心へ写す（issue #578）。
    /// **表示ランクは元の強度のまま**（Q24 の確定4＝表示は直さない）で、生成だけがこの写像を通る。
    /// 呼ぶのは「ティアが能力中心に変わる入口」だけ＝<see cref="Nation.StrengthTeamFactory.Create"/> と
    /// <c>AiRosterFactory.RecruitCenter</c> の2箇所。個々の能力ロール（<c>Ability()</c>）側では呼ばない
    /// （そこには打撃中心などの派生値も流れるため、二重に圧縮される）。
    /// </summary>
    public double CompressStrength(double strength)
    {
        var knee = TierCompressionKnee;
        var below = TierCompressionPivot + TierCompressionSlope * (Math.Min(strength, knee) - TierCompressionPivot);
        if (strength <= knee || knee >= 100.0) return below;
        // 膝から上は「100 で元の尺度に戻る」傾きで起こす＝上位校の絶対能力を保ったまま
        // 低ティアだけ寝かせる。代わりに中〜上位の勾配は元より急になる（そこは苦情の対象ではない）。
        return below + (100.0 - below) / (100.0 - knee) * (strength - knee);
    }

    // --- 凸凹配分（設計書04 §2.1: 総ポイントをランダム重みで配分・偏り自体もばらつく） ---
    /// <summary>配分の偏り強度σ。大きいほど内訳が凸凹（金太郎飴回避）。偏り自体もばらつかせる。</summary>
    public double ConcentrationMean { get; init; } = 0.35;
    public double ConcentrationSd { get; init; } = 0.15;
    /// <summary>専門能力の下限フロア（「できない」でなく「相対的に劣る」に収める）。</summary>
    public int SpecialtyFloor { get; init; } = 14;
    /// <summary>専門外能力の中心係数（総合力×これ）＋低フロア。パワプロ型特化を禁止。</summary>
    public double OffSpecialtyFactor { get; init; } = 0.55;
    public int OffSpecialtyFloor { get; init; } = 8;
    /// <summary>
    /// 投打両立素質 z2 と総合力 z の相関（#684）。0 で完全独立。素質の高い選手ほどやや両立しやすい程度に弱く効かせる。
    /// </summary>
    public double DualTalentCorr { get; init; } = 0.3;
    /// <summary>両立素質 z2（標準正規）がこれを超えた分だけ専門外の中心係数が上がる。超えない選手は従来と1ビットも変わらない。</summary>
    public double DualTalentGateZ { get; init; } = 0.5;
    /// <summary>ゲートを超えた z2 1σあたりに専門外の中心係数へ足す量（上限 1.0＝本業と同じ）。</summary>
    public double DualTalentRatioSlope { get; init; } = 0.30;

    // --- 運動能力ベースライン（走力・地肩・スタミナ, 名声独立, 設計書01 §1.1b-2） ---
    public double PhysicalMean { get; init; } = 45.0;
    /// <summary>
    /// 身体系（走力・地肩・スタミナ）中心の名声連動（2026-08-15 案D・設計書01 §1.1b-2 但し書き）。
    /// 身体系中心 = PhysicalMean + (talentCenter − TalentCenterDefault) × これ。0 なら旧来の名声独立。
    /// SD は据え置きなので弱小校の俊足・強肩は残る。0 のままだと名声で入る B/A の新入生が「打撃Aで走力E」になり、
    /// 機動力・肩・球速の天井でチームが C で頭打ちになる。AI校（StrengthTeamFactory）は身体系が強度連動なので、
    /// これで自校だけ天井が低い非対称が消える。既定は data/coefficients.yaml roster.physical_talent_slope と一致。
    /// </summary>
    public double PhysicalTalentSlope { get; init; } = 0.75;

    /// <summary>新入生の総合力中心 <paramref name="talentCenter"/> に対応する身体系中心（<see cref="PhysicalTalentSlope"/>）。</summary>
    public double PhysicalCenterFor(double talentCenter)
        => PhysicalMean + (talentCenter - TalentCenterDefault) * PhysicalTalentSlope;
    public double PhysicalSd { get; init; } = 12.0;

    /// <summary>
    /// スタミナLevel→目安投球数の変換（切片・傾き, 設計書02 §1.1e / issue #408）。既定は
    /// <see cref="Players.PitcherAttributes.StaminaPitchesIntercept"/> / <c>StaminaPitchesPerLevel</c> と
    /// 同一定数を参照する（順変換・逆変換・生成が同じ値で動く一箇所集約）。data/coefficients.yaml の
    /// roster.stamina_pitches_intercept / _per_level と一致（不変条件#4・一致テスト #402）。
    /// </summary>
    public double StaminaPitchesIntercept { get; init; } = Players.PitcherAttributes.StaminaPitchesIntercept;
    public double StaminaPitchesPerLevel { get; init; } = Players.PitcherAttributes.StaminaPitchesPerLevel;

    /// <summary>
    /// 精神力・統率傾向の分布（設計書02 §3 / 09 §8。才能・身体と独立に振る）。
    /// 実戦成長ループ接続（Q8・2026-07-20）に伴い、精神力は「新入生は未熟（中心46）→3年間の実戦で開花」へ
    /// 初期分布を低めに振り直した（設計書02 §5.3a の時間アーク）。
    /// </summary>
    public double MentalMean { get; init; } = 46.0;
    public double MentalSd { get; init; } = 12.0;
    public double LeadershipMean { get; init; } = 50.0;
    public double LeadershipSd { get; init; } = 15.0;

    /// <summary>
    /// 捕手リード（設計書01 §2①）。天性＝野球脳(Mental)相関で素地が決まる。
    /// 実戦成長ループ接続（Q8・2026-07-20）に伴い中心を46へ引き下げ（「未熟→捕手出場で伸びる」の時間アーク）。
    /// </summary>
    public double LeadMean { get; init; } = 46.0;
    public double LeadSd { get; init; } = 8.0;
    public double LeadMentalCorr { get; init; } = 0.30;   // 野球脳との相関（天性の効き）
    /// <summary>リードcapの野球脳相関（Q8(c): 名捕手の天井は野球脳で決まる）。(Mental−50)×これ を cap に加算。</summary>
    public double LeadCapMentalCorr { get; init; } = 0.15;

    // --- AI校の精神力・統率・捕手リード（issue ai-school-mental-fixed-50, 2026-08-18） ---
    // 旧実装は AI校の選手が全員 Mental=Leadership=Lead=50 固定・主将なし（Player の既定値のまま）で、
    // 相手の「精神」ランクが常に D・プレッシャー/動揺/読みが全校同じだった。自校（上の mental_mean 等）と同じ
    // 分布を、学校の強さ・校風・学年で寄せて引く。乱数は専用 Fork（主RNG非消費）＝他の能力ロールは不変。
    /// <summary>AI校の精神力中心 = mental_mean + (School.Strength − 50) × これ。強さは**圧縮前**の学校強度
    /// （ティア圧縮は身体・技術の下位校救済であって精神の物差しではない）。
    /// 0.25 → 0.5（オーナー決定 2026-12-30・issue #3446。どの学校も50前後で差が見えなかった）。チームの6指標「精神」の平均は
    /// 総合ランク G39／F47／E52／D57／C62／B66／A70／S77。総合は学校の強さに合わせて配分し直すので、精神力のぶんだけ打撃・投手・守備が
    /// わずかに動き、強豪がさらに強くはならない。</summary>
    public double AiMentalStrengthSlope { get; init; } = 0.5;
    /// <summary>AI校の精神力の学年アーク（進級ごとに +これ。3年で +8）。自校の実戦成長（新入生46→3年間で開花）の
    /// 平均像に合わせた定数＝相手校も上級生ほど精神が強い。</summary>
    public double AiMentalPerGrade { get; init; } = 4.0;
    /// <summary>校風「守り勝つ」「全員野球」の精神・統率の上乗せ（design-11 三層プロファイルの精神の項）。3 → 6（オーナー決定 2026-12-30・issue #3446。
    /// ほかの校風には付けない）。</summary>
    public double AiStyleMentalBonus { get; init; } = 6.0;

    // --- AI校の打撃プロフィール（issue ai-roster-power-top-tier-all-sluggers, 2026-08-18） ---
    // 旧実装は AI校の選手の全能力を同じ中心 N(center,6) で独立に引き、永続ロスターの成長（逆算配分）も全能力を
    // 一律に足すので、B/A校は先発9人がみな中心≒75〜85 の万能型（全員スラッガー）になっていた。
    // 本塁打率はパワーに対して凸（HR% ∝ exp(0.053P)）なので「平均を保って散らす」だけでは本塁打が増える。
    // パワーを希少側にし（中心 −skew）、同じ量をミートへ回して打撃指標（.35C+.35P）を保つ＝学校の強さの意味は不変。
    /// <summary>AI校の打者のパワー中心を下げ、ミート中心を同じ量だけ上げる幅（打撃指標を保つ振り替え）。</summary>
    public double AiPowerSkew { get; init; } = 8.0;

    /// <summary>
    /// AI校の選手の肩（地肩）の個人差σ（issue #767）。旧実装は全能力と同じ σ6 で、自校の新入生の身体系
    /// （<see cref="PhysicalSd"/>＝12）の半分しかなかった＝1校の先発8人の肩の幅が平均18で、守備位置を肩で
    /// 並べ替えても中位校に強肩の遊撃手が生まれなかった。自校と同じ12に揃える。平均は動かさない（中心は学校の強さ）。
    /// 正規乱数の消費数は σ に依らない＝他の能力の値は1ビットも変わらない。
    /// </summary>
    public double AiArmSd { get; init; } = 12.0;
    /// <summary>AI校の打撃・技術5能力（ミート/パワー/選球眼/守備/捕球）の凸凹配分σ（重み exp(N(0,σ)) を平均1に正規化＝
    /// 総和不変）。自校の <see cref="ConcentrationMean"/>（0.35）より控えめ＝AI は成長で一律に伸びるので生成時の凸凹が
    /// そのまま残る。0 で凸凹なし。</summary>
    public double AiConcentration { get; init; } = 0.15;

    // --- AI校の上位集中＝スター型（issue prefecture-dominance-star, 2026-08-18） ---
    // ティア圧縮（CompressStrength）は「チーム全体の能力差」を縮めて番狂わせを起こすが、一様に掛けると上位校のエースが
    // 平凡になる（一様0.55で A校のエース最速が 138km/h＝DからSまで 136〜140 で横一線）。現実の強豪は
    // 「エース＋主軸数人が突出＋脇は平均」の上位集中なので、圧縮で削った分（raw−圧縮後＝lift）を少数のスターへ戻す。
    // スターは打撃（主軸）か投球（エース）の能力中心だけ lift×share を上乗せし、脇役は圧縮後の中心のまま。
    // 使い捨て生成（StrengthTeamFactory.Create）は脇役を lift×cast_drop だけ下げてチーム総合を圧縮後の尺度に留める。
    // 永続ロスターは逆算配分（AiRosterCycle.Settle）が総合を圧縮後の目標へ寄せるので脇役の補正は自動で決まる。
    /// <summary>スターの上乗せの割合（1.0＝既定量・0＝スター無し）。</summary>
    public double AiStarShare { get; init; } = 1.0;
    /// <summary>
    /// スターの上乗せ量＝(強さ − ピボット40)×これ×share（2026-08-19・設計書21）。圧縮を撤去したので「圧縮で削った分を戻す」
    /// 定義から「強い学校ほどエース・主軸が突出する」定義へ。0.25 で raw 80 の校はエース/主軸 +10（Lv 90＝エース最速 146km/h）、
    /// 脇役は Create で −3（総合据え置き）。永続ロスターは逆算配分が総合を raw に留めるので脇役の補正は自動。
    /// </summary>
    public double AiStarLiftPerPoint { get; init; } = 0.25;
    /// <summary>使い捨て生成（Create）で先発野手8人のうち主軸にする人数。</summary>
    public int AiStarHitters { get; init; } = 3;
    /// <summary>永続ロスターの1学年（コホート）あたりの主軸打者の人数（3学年で Create の人数に揃える）。</summary>
    public int AiStarHittersPerCohort { get; init; } = 1;
    /// <summary>永続ロスターの1学年あたりのエース格（投手適性で最も投手に寄った者から順）。</summary>
    public int AiStarPitchersPerCohort { get; init; } = 1;
    /// <summary>使い捨て生成で脇役の中心を lift×これ だけ下げ、チーム総合（6指標）を圧縮後の尺度に留める。</summary>
    public double AiStarCastDrop { get; init; } = 0.30;

    // --- AI校の球速の天井（issue #908） ---
    // 旧実装は球速Lvを 99 で切り詰めていたため、全国の3年生の 123〜155人が上限 149.6km/h に張り付いていた
    // （上限を伸ばすだけだと 150km/h 超が現実の年10〜15人の約10倍になる）。強豪校は逆算配分（AiRosterCycle.SolveGrowthG）
    // で全能力に最大 +40 を毎年積むので、切り詰めない「素の値」は最大 190 前後まで伸び、上位ほど間隔が開く
    // （実測 seed2026・3年生: 1位 186〜196／12位 158〜162／100位 101〜104／200位 93〜95）。
    // この形は1本のなめらかな曲線では合わせられない（指数型だと150km/h超14人でも1位が152km/hで頭打ち）ので、
    // 膝から上を2本の線分＋100への漸近で寝かせる。膝より下は恒等＝ほとんどの投手の球速は1ビットも変わらない。
    // 目標（現実の実数・issue #908）: 3年生で最速150km/h以上が年10〜15人・1位が154〜158km/h。

    /// <summary>天井の膝（素の値＝球速Lv。これ以下は恒等）。</summary>
    public double AiVelocityCapKnee { get; init; } = 90.0;
    /// <summary>1本目の線分の終点の素の値（全国の3年生でおよそ12位）。</summary>
    public double AiVelocityCapMidRaw { get; init; } = 165.0;
    /// <summary>1本目の線分の終点の球速Lv（92.5≒149.3km/h＝ここから上が150km/h台）。</summary>
    public double AiVelocityCapMidLevel { get; init; } = 92.5;
    /// <summary>2本目の線分の終点の素の値（全国の3年生でおよそ1〜3位）。</summary>
    public double AiVelocityCapTopRaw { get; init; } = 185.0;
    /// <summary>2本目の線分の終点の球速Lv（97≒154.5km/h）。この先は 100（158km/h）へ漸近する。</summary>
    public double AiVelocityCapTopLevel { get; init; } = 97.0;

    /// <summary>
    /// AI校の球速の天井（素の値→球速Lv）。膝以下は恒等、膝から2本の線分、その先は 2本目の傾きのまま 100 へ指数的に漸近する
    /// （どれだけ大きな値も 100 未満＝上限への張り付きが起きない）。単調増加。
    /// </summary>
    public double VelocitySoftCap(double raw)
    {
        double k = AiVelocityCapKnee, rm = AiVelocityCapMidRaw, lm = AiVelocityCapMidLevel,
            rt = AiVelocityCapTopRaw, lt = AiVelocityCapTopLevel;
        if (raw <= k) return raw;
        if (raw <= rm) return k + (raw - k) * (lm - k) / (rm - k);
        var slope = (lt - lm) / (rt - rm);
        if (raw <= rt) return lm + (raw - rm) * slope;
        var span = 100.0 - lt;
        return lt + span * (1.0 - Math.Exp(-(raw - rt) * slope / span));
    }

    /// <summary><see cref="VelocitySoftCap"/> の逆関数（毎年の底上げを天井の手前の「素の値」で足すため）。</summary>
    public double VelocitySoftCapInverse(double level)
    {
        double k = AiVelocityCapKnee, rm = AiVelocityCapMidRaw, lm = AiVelocityCapMidLevel,
            rt = AiVelocityCapTopRaw, lt = AiVelocityCapTopLevel;
        if (level <= k) return level;
        if (level <= lm) return k + (level - k) * (rm - k) / (lm - k);
        var slope = (lt - lm) / (rt - rm);
        if (level <= lt) return rm + (level - lm) / slope;
        var span = 100.0 - lt;
        var frac = Math.Min((level - lt) / span, 1.0 - 1e-9);
        return rt - span * Math.Log(1.0 - frac) / slope;
    }

    /// <summary>スターの上乗せ量＝(強さ − ピボット)×lift_per_point×share。ピボット（40）より弱い学校は 0。</summary>
    public double StarLift(double strength)
        => Math.Max(0.0, strength - TierCompressionPivot) * AiStarLiftPerPoint * AiStarShare;

    // --- AI校の打者能力の天井（issue #1066） ---
    // 旧実装は打者の全能力を 99 で切り詰めるだけだったため、強豪校（毎年最大 +40 の逆算配分）は
    // 在校生の全能力が平行に伸びて 99 に溜まり、型（<see cref="Players.BatterArchetype"/>）の長所まで
    // 潰れていた（issue #908 がストレートの球速で踏んだのと同じ罠）。球速と同じ「膝から2本の線分＋
    // 100への漸近」でなめらかに寝かせる。打者の能力は Level 空間そのもの（km/h 変換不要）なので
    // 球速と違い1本の曲線を全12能力（<see cref="Players.BatterAttribute"/>）で共有できる。
    // 上端は球速（97→100漸近）より低め（91→100漸近）に取り、整数丸めで 99 に達する入力がごく僅かになるようにする
    // （「99に張り付く能力は数%まで」が目標・issue #1066）。

    /// <summary>天井の膝（素の値＝能力Lv。これ以下は恒等）。</summary>
    public double AiBatterCapKnee { get; init; } = 85.0;
    /// <summary>1本目の線分の終点の素の値。</summary>
    public double AiBatterCapMidRaw { get; init; } = 120.0;
    /// <summary>1本目の線分の終点の能力Lv。</summary>
    public double AiBatterCapMidLevel { get; init; } = 92.0;
    /// <summary>2本目の線分の終点の素の値。</summary>
    public double AiBatterCapTopRaw { get; init; } = 165.0;
    /// <summary>2本目の線分の終点の能力Lv。この先は 100 へ指数的に漸近する。</summary>
    public double AiBatterCapTopLevel { get; init; } = 96.0;

    /// <summary>
    /// AI校の打者能力の天井（素の値→能力Lv）。<see cref="VelocitySoftCap"/> と同じ形
    /// （膝以下は恒等、膝から2本の線分、その先は2本目の傾きのまま100へ指数的に漸近）。単調増加。
    /// </summary>
    public double BatterSoftCap(double raw)
    {
        double k = AiBatterCapKnee, rm = AiBatterCapMidRaw, lm = AiBatterCapMidLevel,
            rt = AiBatterCapTopRaw, lt = AiBatterCapTopLevel;
        if (raw <= k) return raw;
        if (raw <= rm) return k + (raw - k) * (lm - k) / (rm - k);
        var slope = (lt - lm) / (rt - rm);
        if (raw <= rt) return lm + (raw - rm) * slope;
        var span = 100.0 - lt;
        return lt + span * (1.0 - Math.Exp(-(raw - rt) * slope / span));
    }

    /// <summary><see cref="BatterSoftCap"/> の逆関数（毎年の底上げを天井の手前の「素の値」で足すため）。</summary>
    public double BatterSoftCapInverse(double level)
    {
        double k = AiBatterCapKnee, rm = AiBatterCapMidRaw, lm = AiBatterCapMidLevel,
            rt = AiBatterCapTopRaw, lt = AiBatterCapTopLevel;
        if (level <= k) return level;
        if (level <= lm) return k + (level - k) * (rm - k) / (lm - k);
        var slope = (lt - lm) / (rt - rm);
        if (level <= lt) return rm + (level - lm) / slope;
        var span = 100.0 - lt;
        var frac = Math.Min((level - lt) / span, 1.0 - 1e-9);
        return rt - span * Math.Log(1.0 - frac) / slope;
    }

    /// <summary>
    /// 打者の型のオフセットを、生成直後の素のロール値 <paramref name="rolled"/> へ1回だけ適用する（issue #1066）。
    /// 以降はこの結果（<see cref="BatterSoftCap"/> 越しの値）がそのまま「これまでの成長を含む基準値」になり、
    /// 毎年の成長（<see cref="GrowBatterAttribute"/>）はオフセットを再適用しない＝型は生成時に1回だけ基準を
    /// ずらし、以後は <see cref="BatterArchetypes.GrowthWeight"/> （長所は多く短所は少なく育つ重み）だけで効く。
    /// </summary>
    public int ApplyBatterOffset(int rolled, double offset)
    {
        var raw = BatterSoftCapInverse(Math.Max(10.0, rolled));
        return (int)MathUtil.Clamp(Math.Round(BatterSoftCap(Math.Max(10.0, raw + offset))), 10, Players.AbilityScale.PhysMax99);
    }

    /// <summary>
    /// <paramref name="displayed"/> を <paramref name="growthDelta"/>×<paramref name="weight"/> だけ伸ばす
    /// （<see cref="BatterSoftCap"/> 越しに底上げ＝99への張り付きを避ける）。<paramref name="weight"/> は
    /// <see cref="BatterArchetypes.GrowthWeight"/>（長所は1より大きく・短所は1より小さい）。
    /// 旧実装（型なし・全能力へ同じ量を足す）は <paramref name="weight"/>=1 に一致（issue #1066 原因1）。
    /// </summary>
    public int GrowBatterAttribute(int displayed, double growthDelta, double weight)
    {
        var raw = BatterSoftCapInverse(Math.Max(10.0, displayed));
        var level = BatterSoftCap(Math.Max(10.0, raw + growthDelta * weight));
        return (int)MathUtil.Clamp(Math.Round(level), 10, Players.AbilityScale.PhysMax99);
    }

    /// <summary>打者の型（出現割合と配分オフセット）。AI校の永続ロスターだけが使う（issue #1066）。</summary>
    public Players.BatterArchetypeCoefficients BatterArchetypes { get; init; } = new();

    /// <summary>
    /// 怪物（Phenom）の係数（issue #1468）。<b>AI校の <see cref="Nation.Roster.PersistentRosterCoefficients.Phenom"/> と同じ値</b>
    /// （YAML の正典は persistent_roster.phenom_*。ローダーが同じ1つを両方へ配る＝Q20 決定6「係数は自校/AI共通の置き場」）。
    /// 自校の新入生とスカウト候補の怪物（<see cref="ProspectPhenom"/>）が型・帯・出現率を読む。
    /// </summary>
    public Nation.Roster.PhenomCoefficients Phenom { get; init; } = new();

    // --- 投打の利き（設計書01 §1.1c・式は HandednessModel） ---
    /// <summary>左投げの素の確率（左利き人口相当）。投手らしさ0の選手＝野手はこの値のまま。</summary>
    public double ThrowLeftProb { get; init; } = 0.10;
    /// <summary>投手らしさ（RoleWeight）1あたりの左投げの上乗せ（左のプレミア・issue #1475）。</summary>
    public double LeftThrowPitcherBonus { get; init; } = 0.12;
    /// <summary>上乗せの学校の強さ依存: 新入生の能力中心1あたり（強豪ほど左腕を集める・issue #1475）。</summary>
    public double LeftThrowStrengthSlope { get; init; } = 0.004;
    /// <summary>上乗せが <see cref="LeftThrowPitcherBonus"/> ちょうどになる新入生の能力中心。</summary>
    public double LeftThrowStrengthPivot { get; init; } = 45.0;
    /// <summary>左投げの確率の上限（プロ級で右7:左3に近づく程度で止める）。</summary>
    public double LeftThrowMax { get; init; } = 0.40;
    public double SwitchProb { get; init; } = 0.03;
    /// <summary>右投げ→左打ちの確率（打者の型の点が0のとき）。</summary>
    public double BatLeftGivenRightThrow { get; init; } = 0.40;
    /// <summary>打者の型の点（俊足・巧打寄りが正）1あたりの右投げ左打ちの上乗せ（issue #1475）。</summary>
    public double BatLeftTypeSlope { get; init; } = 0.01;
    /// <summary>右投げ左打ちの確率の下限・上限。</summary>
    public double BatLeftGivenRightThrowMin { get; init; } = 0.15;
    public double BatLeftGivenRightThrowMax { get; init; } = 0.75;
    public double BatLeftGivenLeftThrow { get; init; } = 0.98;

    // --- 対左投手経験の初期値・AI近似（設計書02 §2.3「左のプレミア」・issue #1072） ---
    /// <summary>入学時の対左投手経験（加重打席数）の個人差: 中心（中学での経験の平均）。</summary>
    public double LeftExperienceInitialMeanPa { get; init; } = 20.0;
    /// <summary>入学時の対左投手経験の個人差: 標準偏差（0未満はクランプ）。</summary>
    public double LeftExperienceInitialSpreadPa { get; init; } = 15.0;
    /// <summary>
    /// AI校の近似（オーナー決定2026-11-17）: AI校は実戦の対左打席を記録しないため、学年（経験年数）に
    /// この値を掛けて加算する（<see cref="Nation.Roster.AiTeamBuilder"/>）。1年の学年差ぶんの加重打席見込み。
    /// </summary>
    public double LeftExperienceAiPaPerYear { get; init; } = 12.0;

    // --- 投手球速（地肩＋投手センス, 設計書01 §1.1b-3 / 02 §1.2）。level層で連動、km/h校正は後続 ---
    public double PitcherSenseBonus { get; init; } = 10.0;      // 投手は投手センスが上振れ
    public double NonPitcherSenseFactor { get; init; } = 0.45;  // 野手の投手センスは低い
    public double VelocityArmWeight { get; init; } = 0.5;       // 球速level = arm×w1 + sense×w2
    public double VelocitySenseWeight { get; init; } = 0.5;
    /// <summary>投手センスの個体差（σ・物理Lv）。自校の生成と AI校の生成（StrengthTeamFactory）で共有する（issue #1472）。</summary>
    public double PitcherSenseSd { get; init; } = 6.0;
    /// <summary>
    /// 選手が持つ投手センス（隠し能力）の中心（物理Lv・issue #1523）。全員に同じ中心で独立に引く＝投手か野手かで分けない。
    /// 投手系の伸びの倍率が1.0になる値（<see cref="TrainingCoefficients.PitcherSenseGrowthNeutral"/>）と揃える。
    /// </summary>
    public double PitcherSenseMean { get; init; } = 30.0;
    /// <summary>選手が持つ投手センスの個体差σ（物理Lv・issue #1523）。球速の土台の個体差（<see cref="PitcherSenseSd"/>）とは別。</summary>
    public double PitcherSenseIndependentSd { get; init; } = 10.0;

    // --- 伸びしろ（分野別・凸凹, 設計書01 §1.1 / 02 §5.1）。成長効率倍率、現在値と独立 ---
    public double GrowthMean { get; init; } = 1.0;
    public double GrowthSd { get; init; } = 0.22;
    public double GrowthMin { get; init; } = 0.5;
    public double GrowthMax { get; init; } = 1.6;
    public double LateGrowthBonus { get; init; } = 0.15;       // 晩成の伸びしろ上方補正

    // --- 才能上限（凸凹配分, 現在値＋gap） ---
    public double CapGapMean { get; init; } = 26.0;
    public double CapGapSd { get; init; } = 10.0;
    /// <summary>
    /// 精神力だけの才能上限の余白の平均（ばらつきは <see cref="CapGapSd"/> を共用）。ほかの能力の <see cref="CapGapMean"/> より10広い
    /// （オーナー決定 2026-12-30・issue #3447）: 1年に50試合出ると半分以上の選手が上限で止まり、鍛えた手応えが出なかった。
    /// </summary>
    public double MentalCapGapMean { get; init; } = 36.0;
    public double LateCapBonus { get; init; } = 6.0;
    /// <summary>
    /// 入学時を下げた能力（<see cref="IntakeDrop"/>）の才能上限だけに足す gap（issue #865）。
    /// 「弱く入って大きく育つ」にしたぶん、上限まで一緒に下がると卒業時に上限へ張り付き、施設・道具・コーチが
    /// 効かなくなる。下げ幅に比例して足す（下げ幅満額でこの値・下げ幅0なら0）。下げていない能力・身体系は対象外。
    /// 定数を足すだけなので乱数消費列は不変（不変条件#2）。
    /// 既定は data/coefficients.yaml roster.skill_cap_gap_bonus と一致。
    /// </summary>
    public double SkillCapGapBonus { get; init; } = 20.0;

    /// <summary>
    /// 成長タイプの分野別化（設計書02 §5.2・issue #866）。生成でまず基本タイプを1つ引き、
    /// 投球・打撃・守備の各分野はこの確率で基本タイプと同じ、残りは基本タイプと異なる方のタイプ
    /// （<see cref="GrowthTypeNames.OtherTypes"/>）を一様に1つ選ぶ（「全分野バラバラ」ばかりにしない＝
    /// 基本タイプとの相関を持たせる）。1.0 なら全分野が常に基本タイプと一致し、旧来（分野化前）と1ビット一致。
    /// 走力・精神力・捕手リード・走塁系など3分野に属さない能力はこの抽選と無関係に常に基本タイプで決まる。
    /// </summary>
    public double GrowthDomainSameProb { get; init; } = 0.6;
    /// <summary>基本の成長タイプの抽選: 一様乱数がこの値未満なら早熟（Early）。</summary>
    public double GrowthTypeEarlyCutoff { get; init; } = 0.30;
    /// <summary>同・この値未満（かつ早熟の境以上）なら標準、以上なら晩成（Late）。</summary>
    public double GrowthTypeStandardCutoff { get; init; } = 0.70;

    // --- 能力ごとの伸びやすさ（得意分野・issue #2066・設計書02 §5.1b） ---
    // 分野の伸びしろ（上記 Growth*）の上に、見える・練習で伸びる能力1つずつへさらに個体差の倍率を乗せる
    // （「球速は伸びやすいが制球は伸びにくい」）。平均はこの値・σで散らし[Min,Max]で打ち切る。
    public double AbilityGrowthAptitudeMean { get; init; } = 1.0;
    public double AbilityGrowthAptitudeSd { get; init; } = 0.08;
    public double AbilityGrowthAptitudeMin { get; init; } = 0.85;
    public double AbilityGrowthAptitudeMax { get; init; } = 1.15;
    /// <summary>
    /// 投手は球質タイプの得意方向（<see cref="PitcherArchetypes.Offsets"/> の符号）、打者はミート/パワー軸へ
    /// この確率で寄せる（6〜7割・オーナー決定2026-12-05）。残りは逆方向＝型と逆の選手も普通にいる。
    /// 相関を持たない能力（符号0）には使わない（常に0.5＝対称ロール）。
    /// </summary>
    public double AbilityGrowthAptitudeLeanProb { get; init; } = 0.65;
    /// <summary>投げ慣れていない選手（AI校の非マウンド選手）の球速Lv推定: 肩の何割が球速Lvへ乗るか（<c>UntrainedPitchingEstimator</c>）。</summary>
    public double UntrainedArmToVelocityFactor { get; init; } = 0.75;
    /// <summary>同・球速Lvの個体差の標準偏差（専用Fork乱数）。</summary>
    public double UntrainedVelocitySd { get; init; } = 6.0;
    /// <summary>同・制球Lvのベース水準（投げ慣れていない前提で低め）。</summary>
    public double UntrainedControlBase { get; init; } = 30.0;
    /// <summary>同・制球Lvの個体差の標準偏差。</summary>
    public double UntrainedControlSd { get; init; } = 8.0;
    /// <summary>同・スタミナLvのベース水準。</summary>
    public double UntrainedStaminaBase { get; init; } = 25.0;
    /// <summary>同・スタミナLvの個体差の標準偏差。</summary>
    public double UntrainedStaminaSd { get; init; } = 6.0;
    /// <summary>同・キレ（PitchRank）のベース水準。</summary>
    public double UntrainedPitchRankBase { get; init; } = 28.0;
    /// <summary>同・キレの個体差の標準偏差。</summary>
    public double UntrainedPitchRankSd { get; init; } = 8.0;

    /// <summary>
    /// 足(Speed) の才能上限gap圧縮係数（Issue #114）。素質固定能力は「伸びる速さ」だけでなく「天井」も近い
    /// ＝両方きつく。gap（mean/sd）にこれを乗じる。既定1.0で従来と一致（能力別 gap 係数の第一号）。
    /// 逸材（IsProdigy）はこの圧縮を免除し規格外の俊足になりうる（<see cref="CapGapFactor"/> で分岐）。
    /// 既定は data/coefficients.yaml roster.speed_cap_gap_factor と一致（issue #402）。
    /// </summary>
    public double SpeedCapGapFactor { get; init; } = 0.4;

    /// <summary>
    /// 逸材（隠しフラグ, Issue #114 / Q20）の生成時出現率。素質固定能力の cap 圧縮・trainability 減衰を免除する。
    /// 既定は data/coefficients.yaml roster.prodigy_prob と一致（issue #402で 0.0→0.02＝実ゲームでも逸材が出現）。
    /// </summary>
    public double ProdigyProb { get; init; } = 0.02;

    /// <summary>能力別の才能上限gap圧縮係数（Issue #114）。素質固定能力（足）のみ&lt;1.0、他は1.0。</summary>
    public double CapGapFactor(AbilityKind k) => k == AbilityKind.Speed ? SpeedCapGapFactor : 1.0;

    // --- 変化球レパートリー（設計書02 §2.2）: 本数は投手適性の連続量(RoleWeight)で決まる ---
    public double PitcherSecondPitchProb { get; init; } = 0.75;
    public double PitcherThirdPitchProb { get; init; } = 0.30;
    public double FielderBreakingProb { get; init; } = 0.35;
    /// <summary>球種ランクのオフセットσ（PitchRankレベル基準の個体差）。</summary>
    public double PitchOffsetSd { get; init; } = 8.0;
    /// <summary>
    /// 新入生の変化球の出やすさ（issue #3256）: スローカーブとスイーパーの抽選の重み。ほかの変化球は1。0.5＝ほかの半分から始める。
    /// </summary>
    public double ProspectSlowCurveWeight { get; init; } = 0.5;
    /// <summary>スイーパーの抽選の重み（<see cref="ProspectSlowCurveWeight"/> と同じ）。</summary>
    public double ProspectSweeperWeight { get; init; } = 0.5;

    /// <summary>新入生の変化球の抽選の重み（スローカーブ・スイーパー以外は1）。相手校の投手の持ち球も同じ重みで引く（issue #3382）。</summary>
    public double ProspectPitchWeight(PitchType t) => t switch
    {
        PitchType.SlowCurve => ProspectSlowCurveWeight,
        PitchType.Sweeper => ProspectSweeperWeight,
        _ => 1.0,
    };

    // --- 守備位置適性の初期分布（設計書01 §1.1 / 03 §3.1）。本職は事前に決めず創発させる ---
    // 各選手の「守備地力(base)」＋系統(投/捕/内/外)ごとの独立な向き不向き＋ポジ個体差。
    // 結果として本職が定まる（全ポジ器用も捕手専門も個性として自然発生）。
    /// <summary>守備地力の全体水準の中心。高い個体ほど全ポジ器用になりうる。</summary>
    public double AptitudeBaseMean { get; init; } = 50.0;
    public double AptitudeBaseSd { get; init; } = 14.0;
    /// <summary>系統（投/捕/内野/外野）ごとの向き不向きσ。独立に振る＝本職を事前に決めない。</summary>
    public double AptitudeGroupAffinitySd { get; init; } = 12.0;
    /// <summary>各ポジ個別の個体差σ。</summary>
    public double AptitudePositionNoiseSd { get; init; } = 6.0;

    /// <summary>球質タイプ（本格派/技巧派/軟投派）の出現割合と配分オフセット。自校・AI校で共有する。</summary>
    public PitcherArchetypeCoefficients Archetypes { get; init; } = new();

    // --- 投法（サイドスロー, 設計書02 §2.2・issue #1974) ---
    // 入部時に決まり固定（在学中は変わらない）。球質タイプと同じ流儀＝専用Forkで抽選し主RNGは消費しない
    // （不変条件#2）。投手らしさ(RoleWeight/pitcherWeight)が低い選手ほど確率を薄める＝明確な野手はほぼ出ない。
    /// <summary>投手らしさ(RoleWeight)=1のときの横手の出現割合。目安1割前後（実装時提案・issue #1974）。</summary>
    public double SidearmShare { get; init; } = 0.10;
    /// <summary>
    /// 横手の最高球速Level（表示Lv・<see cref="PitcherAttributes"/>の物差し）の下げ幅。投手らしさ(wRole/pitcherWeight)で
    /// 薄める＝野手寄りの選手はほぼ下がらない。<see cref="ProspectGenerator.SetWithCap"/> の extraGap と同じ土俵（物理Lv）で
    /// current値を下げるので、才能上限（伸びの上限）も相対的に下がる＝「球速は出ないが伸びの上限も低い」を1本で表す。
    /// </summary>
    public double SidearmVelocityLevelPenalty { get; init; } = 12.0;

    // --- 投げ方の癖（issue #1975・2026-12-05 オーナー決定）: 投法の中心のまわりの個人差。σ＝投法による差の1/6、
    //     差の1/3（≒2σ）で打ち切る＝上手と横手の分布は重ならない。エクステンションだけ大きめ（中心は 16.74m のまま）。
    //     入部時に決まり固定（セーブにも載る）。意味・符号は PitcherAttributes の同名の値。
    /// <summary>リリースの高さのずれのσ[m]。</summary>
    public double QuirkReleaseHeightSigmaM { get; init; } = 0.12;
    /// <summary>リリースの高さのずれの打ち切り[m]（±）。</summary>
    public double QuirkReleaseHeightClipM { get; init; } = 0.23;
    /// <summary>リリースの横位置のずれのσ[m]。</summary>
    public double QuirkReleaseSideSigmaM { get; init; } = 0.11;
    /// <summary>リリースの横位置のずれの打ち切り[m]（±）。</summary>
    public double QuirkReleaseSideClipM { get; init; } = 0.22;
    /// <summary>回転軸の傾きの癖のσ[deg]。</summary>
    public double QuirkSpinTiltSigmaDeg { get; init; } = 4.2;
    /// <summary>回転軸の傾きの癖の打ち切り[deg]（±）。</summary>
    public double QuirkSpinTiltClipDeg { get; init; } = 8.3;
    /// <summary>エクステンションのずれのσ[m]（能力の台帳の pitcher_extension の単位「σ」もこれ）。</summary>
    public double QuirkExtensionSigmaM { get; init; } = 0.15;
    /// <summary>エクステンションのずれの打ち切り[m]（±）。</summary>
    public double QuirkExtensionClipM { get; init; } = 0.30;

    // --- 隠し能力（親 issue #2043・設計書25 §2.7）の生成のばらつき。行は HiddenTraitCatalog。平均の値のまわりの打ち切り正規分布。
    /// <summary>打球方向のくせ（#2045）のσ[deg]（＋＝その打者の引っ張り方向）。能力の台帳の単位「σ」もこれ。</summary>
    public double PullTendencySigmaDeg { get; init; } = 5.0;
    /// <summary>打球方向のくせ（#2045）の打ち切り[deg]（±）。</summary>
    public double PullTendencyClipDeg { get; init; } = 10.0;
    /// <summary>球の重さ（#2055）のσ[%]（＋＝重い＝当てられた打球の初速が (1−値/100) 倍）。能力の台帳の単位「σ」もこれ。</summary>
    public double PitcherHeavyBallSigmaPct { get; init; } = 1.0;
    /// <summary>球の重さ（#2055）の打ち切り[%]（±）。</summary>
    public double PitcherHeavyBallClipPct { get; init; } = 2.0;
    /// <summary>ゴロ・フライを打たせる（#2056）のσ[deg]（＋＝ゴロ）。能力の台帳の単位「σ」もこれ。</summary>
    public double PitcherGroundballSigmaDeg { get; init; } = 1.5;
    /// <summary>ゴロ・フライを打たせる（#2056）の打ち切り[deg]（±）。</summary>
    public double PitcherGroundballClipDeg { get; init; } = 3.0;
    /// <summary>攻め・かわし（issue #2061）の生成のσ[表示Lv]（平均の値＝表示の平均のまわり）。</summary>
    public double PitcherAttackSigmaLv { get; init; } = 13.0;
    /// <summary>攻め・かわしの打ち切り[表示Lv]（±）。外は引き直す。</summary>
    public double PitcherAttackClipLv { get; init; } = 26.0;
    /// <summary>腕の振り（issue #2062）の生成のσ[表示Lv]。読み取りの表（ability-readability）で決めた（設計書25 §4.7）。</summary>
    public double PitcherArmDeceptionSigmaLv { get; init; } = 13.0;
    /// <summary>腕の振り（issue #2062）の打ち切り[表示Lv]（±）。外は引き直す。</summary>
    public double PitcherArmDeceptionClipLv { get; init; } = 26.0;
    /// <summary>変化球対応（issue #2048）の生成のσ[表示Lv]。腕の振りと揃えた（2026-12-09 オーナー決定・設計書25 §4.7）。</summary>
    public double BatterCurveballAdjustmentSigmaLv { get; init; } = 13.0;
    /// <summary>変化球対応（issue #2048）の打ち切り[表示Lv]（±）。外は引き直す。</summary>
    public double BatterCurveballAdjustmentClipLv { get; init; } = 26.0;
    /// <summary>
    /// コースの得意・内外（issue #2049）のσ[品質]（＋＝内角が得意）。試作 0.04 の 3/4（2026-12-09 オーナー決定: 半分の 0.02 では
    /// 読み取りの表で ±10 が 5.8年＝在籍3年で読めなかった）。能力の台帳の単位「σ」もこれ。
    /// </summary>
    public double BatterZoneSideSigma { get; init; } = 0.03;
    /// <summary>コースの得意・内外（issue #2049）の打ち切り[品質]（±・2σ）。外は引き直す。</summary>
    public double BatterZoneSideClip { get; init; } = 0.06;
    /// <summary>コースの得意・高低（issue #2049）のσ[品質]（＋＝高めが得意）。内外と同じ。</summary>
    public double BatterZoneHeightSigma { get; init; } = 0.03;
    /// <summary>コースの得意・高低（issue #2049）の打ち切り[品質]（±・2σ）。</summary>
    public double BatterZoneHeightClip { get; init; } = 0.06;
    /// <summary>縦横の得手（issue #2051）のσ[Lv差]（＋＝縦に強く横に弱い）。能力の台帳の単位「σ」もこれ。2026-12-10 オーナー決定（σ15）。</summary>
    public double BatterVerticalBreakingSigmaLv { get; init; } = 15.0;
    /// <summary>縦横の得手（issue #2051）の打ち切り[Lv差]（±・2σ）。外は引き直す。</summary>
    public double BatterVerticalBreakingClipLv { get; init; } = 30.0;
    /// <summary>
    /// 左右対応（issue #2050）のσ[品質]（＋＝同じ側の投手でも打球が弱くならない）。コースの得意（#2049）の半分（2026-12-10 オーナー決定）。
    /// 能力の台帳の単位「σ」もこれ。
    /// </summary>
    public double BatterSameSidePitcherSigma { get; init; } = 0.015;
    /// <summary>左右対応（issue #2050）の打ち切り[品質]（±・2σ）。外は引き直す。</summary>
    public double BatterSameSidePitcherClip { get; init; } = 0.03;
    /// <summary>
    /// 左右の得意・苦手（投手・issue #2073）の生成のσ[表示Lv]（平均の値＝表示の平均のまわり）。腕の振り（#2062）と揃えた
    /// （2026-12-08 の試作測定・ability-readability の差20が0.9年）。能力の台帳の単位は Lv。
    /// </summary>
    public double PitcherPlatoonSigmaLv { get; init; } = 13.0;
    /// <summary>左右の得意・苦手（投手・issue #2073）の打ち切り[表示Lv]（±・2σ）。外は引き直す。</summary>
    public double PitcherPlatoonClipLv { get; init; } = 26.0;
    /// <summary>
    /// フレーミング（捕手・issue #2072）の生成のσ[logit]（平均0＝今の判定と同じ）。際どい球のストライクの対数オッズに足す。
    /// 2026-12-10 オーナー決定（仮σ0.15・差20を在籍3年前後で読む）。能力の台帳の単位「σ」もこれ。
    /// </summary>
    public double CatcherFramingSigmaLogit { get; init; } = 0.15;
    /// <summary>フレーミング（issue #2072）の打ち切り[logit]（±・2σ）。外は引き直す。</summary>
    public double CatcherFramingClipLogit { get; init; } = 0.30;
    /// <summary>回転効率（issue #2054）のσ[%]（＋＝よく曲がる＝変化に使う回転数が (1＋値/100) 倍）。能力の台帳の単位「σ」もこれ。</summary>
    public double PitcherSpinEfficiencySigmaPct { get; init; } = 3.0;
    /// <summary>回転効率（issue #2054）の打ち切り[%]（±）。</summary>
    public double PitcherSpinEfficiencyClipPct { get; init; } = 6.0;
    /// <summary>
    /// 制球の形（issue #2057）の生成のばらつき＝縦÷横の散らばりの比の1σの倍率（対数正規・ln r ~ N(0, ln この値)）。
    /// 能力の台帳の単位「σ」は ln(この値)。2026-12-06 オーナー承認。
    /// </summary>
    public double PitcherControlShapeSigmaRatio { get; init; } = 1.25;
    /// <summary>制球の形（issue #2057）の打ち切り＝比の上限（下限はその逆数・ln で ±ln この値）。外は引き直す。</summary>
    public double PitcherControlShapeClipRatio { get; init; } = 1.5;
    /// <summary>
    /// 球種ごとの制球（issue #2058・2026-12-07 オーナー決定）の生成のばらつき[表示Lv]。変化球8種それぞれが平均0の差分を持つ
    /// （ストレートは基準0）。能力の台帳の単位「σ」はこの値。
    /// </summary>
    public double PitcherPitchControlSigmaLv { get; init; } = 8.0;
    /// <summary>球種ごとの制球（issue #2058）の打ち切り[表示Lv]（±）。外は引き直す。</summary>
    public double PitcherPitchControlClipLv { get; init; } = 16.0;
    /// <summary>スイングスピード（issue #2044・2026-12-07 オーナー決定）の生成のばらつき[表示Lv]（平均は表示43＝物理50）。練習で上げる能力なので生まれつきの差は小さめ（差は主に素振りで付く）。</summary>
    public double BatterSwingSpeedSigmaLv { get; init; } = 10.0;
    /// <summary>スイングスピード（issue #2044）の打ち切り[表示Lv]（±）。外は引き直す。素振りで伸びる上限はこの上側（training: hidden_swing_speed_max_lv）。</summary>
    public double BatterSwingSpeedClipLv { get; init; } = 20.0;
    /// <summary>積極性（issue #2046・2026-12-07 オーナー決定）の生成のばらつき[表示Lv]（平均は表示43＝物理50）。生まれつき大きめ＝ほぼ性分（実戦での伸びは小さい）。</summary>
    public double BatterAggressivenessSigmaLv { get; init; } = 20.0;
    /// <summary>積極性（issue #2046）の打ち切り[表示Lv]（±）。外は引き直す。</summary>
    public double BatterAggressivenessClipLv { get; init; } = 40.0;
    /// <summary>緩急への強さ（issue #2047・2026-12-07）の生成のばらつき[表示Lv]（平均は表示43＝物理50）。積極性と同じく生まれつき大きめ（実戦での伸びは小さい）。</summary>
    public double BatterSpeedChangeSigmaLv { get; init; } = 20.0;
    /// <summary>緩急への強さ（issue #2047）の打ち切り[表示Lv]（±）。</summary>
    public double BatterSpeedChangeClipLv { get; init; } = 40.0;
    /// <summary>緩急の幅（投手・issue #2063・2026-12-07）の生成のばらつき[表示Lv]（平均は表示43＝物理50）。</summary>
    public double PitcherSpeedSpreadSigmaLv { get; init; } = 13.0;
    /// <summary>緩急の幅（issue #2063）の打ち切り[表示Lv]（±）。練習で伸びる上限はこの上側（training: hidden_speed_spread_max_lv）。</summary>
    public double PitcherSpeedSpreadClipLv { get; init; } = 26.0;
    /// <summary>連投耐性（投手・issue #2060・2026-12-08 オーナー決定）の生成のばらつき[日]（平均0）。休養日数を何日ぶん多く／少なく数えるか。</summary>
    public double PitcherRecoverySigmaDays { get; init; } = 1.5;
    /// <summary>連投耐性（issue #2060）の打ち切り[日]（±）。</summary>
    public double PitcherRecoveryClipDays { get; init; } = 3.0;
    /// <summary>
    /// 守備の内訳3つ（一歩目・打球判断・握り替え・issue #2071・2026-12-08 オーナー決定）の生成のばらつき[表示Lv]。見える守備からの差（Lv差）を
    /// 3つこのσで引き（±打ち切り）、3つの平均を引いてそろえる（見える守備＝内訳の平均・そろえた後は各約 σ×√(2/3)）。生まれつき（伸びない）。
    /// </summary>
    public double FieldingBreakdownSigmaLv { get; init; } = 10.0;
    /// <summary>守備の内訳（issue #2071）の打ち切り[表示Lv]（±・そろえる前の1つずつ）。</summary>
    public double FieldingBreakdownClipLv { get; init; } = 20.0;

    /// <summary>打順編成＋DH使用判断（issue #54, 設計書11 §4）。自校・AI校で共有する。</summary>
    public LineupCoefficients Lineup { get; init; } = new();

    /// <summary>校風の型（能力配分の学校単位の偏り・issue #1691）。AI校の永続ロスターと使い捨て生成の両方が使う。</summary>
    public Players.SchoolStyleCoefficients SchoolStyles { get; init; } = new();
}

/// <summary>
/// 新入生（1年生）を生成する。乱数は注入（決定論）。
/// 2段階生成（設計書01 §1.1b）: ①運動能力ベースライン（名声独立）→ ②総合力を専門能力へ凸凹配分。
/// </summary>
public static class ProspectGenerator
{
    // 専門（打撃・守備技術）: 総合力から凸凹配分。地肩(ArmStrength)・走力(Speed)・スタミナは含めない（身体系＝独立）。
    private static readonly AbilityKind[] BattingSkill =
    {
        AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline,
        AbilityKind.Fielding, AbilityKind.Catching, AbilityKind.ThrowAccuracy,
        AbilityKind.Bunt, AbilityKind.Steal, AbilityKind.Baserunning,
    };
    // お任せ（練習計画を組んでいない選手の既定）の土台で伸びる能力。入学時の下げ（IntakeDrop・issue #865）はこれだけに掛ける
    // （issue #2085 で足した球速・変化球の少量は含めない＝TrainingPresets.IntakeDropAbilities）。
    private static readonly IReadOnlyCollection<AbilityKind> GrownByDefaultPlan = TrainingPresets.IntakeDropAbilities();

    // 投手専門（球速を除く）: コントロール・球種ランク。
    private static readonly AbilityKind[] PitchingSkill =
    {
        AbilityKind.Control, AbilityKind.PitchRank,
    };
    // 運動能力ベースライン（名声独立, 設計書01 §1.1b-2）。
    private static readonly AbilityKind[] Physical =
    {
        AbilityKind.Speed, AbilityKind.ArmStrength, AbilityKind.Stamina,
    };

    /// <param name="fixedCount">
    /// 人数を抽選せず固定する（新設校の初年度＝1年生ちょうどN人・issue #585）。null（既定）なら
    /// 従来どおり <c>IntakeMean/Sd/Min/Max</c> から引く。**指定したときは人数の乱数draw自体を行わない**
    /// ＝以降の乱数列が既定経路とずれるが、これは新設校専用の別経路なので既存の決定論には影響しない。
    /// </param>
    /// <param name="rollPhenom">
    /// 自校の怪物（issue #1468）を混ぜるか。年度替わりの新入生（<see cref="RosterLifecycle"/>）だけが true を渡す。
    /// 新規ゲームの初期部員・スカウトの候補プール（候補側で別に引く）・試合用の素体は false（既定）。
    /// </param>
    public static IReadOnlyList<DevelopingPlayer> Intake(int year, RosterCoefficients c, IRandomSource rng,
        PlayerNameVocab? nameVocab = null, double? talentCenter = null, SkillCoefficients? skills = null,
        PersonalityCoefficients? personalities = null, IEnumerable<string>? existingNames = null,
        FormCoefficients? form = null, int? fixedCount = null, bool rollPhenom = false)
    {
        var vocab = nameVocab ?? new PlayerNameVocab();
        // 同一チーム内で下の名前が被らないよう、既存部員の名前も含めて持ち回る（苗字の重複はOK）。
        var usedGiven = new HashSet<string>();
        if (existingNames != null)
            foreach (var n in existingNames) usedGiven.Add(GivenPart(n));
        var skillCoeff = skills ?? new SkillCoefficients();
        var personalityCoeff = personalities ?? new PersonalityCoefficients();
        var formCoeff = form ?? new FormCoefficients();
        var center = talentCenter ?? c.TalentCenterDefault;
        var count = fixedCount is { } fc
            ? Math.Max(0, fc)
            : (int)MathUtil.Clamp(Math.Round(rng.NextGaussian(c.IntakeMean, c.IntakeSd)), c.IntakeMin, c.IntakeMax);
        var list = new List<DevelopingPlayer>(count);
        for (var i = 0; i < count; i++)
            list.Add(Create(year, i, center, c, rng, vocab, skillCoeff, personalityCoeff, formCoeff, usedGiven));
        EnsurePitcherSupply(list, c);
        EnsureCatcherSupply(list, c);
        // 自校の怪物（issue #1468）: 年度替わりの新入生だけ（rollPhenom）。専用Forkで引く＝ほかの抽選は1ビットも動かない。
        // 投手系の型は投手役に読める選手へ＝供給の下限を済ませた後に選ぶ。
        if (rollPhenom) ProspectPhenom.RollIntake(list, c, rng.Fork(PhenomStreamId(year)));
        // ここまで今の物差し（物理Lv）で作った。表示Lvへ一律 −Δ（issue #1080。能力・才能上限・精神力・リード。
        // 弾道と守備位置適性は物差しの対象外）。
        foreach (var p in list) DevelopingScale.ToDisplay(p);
        return list;
    }

    /// <summary>
    /// 投手供給の下限（#377・issue #1792で物差しを能力ベースへ）。投手として読める選手が1人も居ない
    /// コホートに、最も惜しい1人（投手総合−打撃守備総合が最大＝<see cref="PitcherRoleResolver.RoleDiff"/>）を
    /// 判定だけ投手側へ倒して必ず1人立たせる。AI校側の
    /// <see cref="Nation.Roster.PersistentRosterCoefficients.PitcherCountFloor"/> と同じ役目。
    ///
    /// 供給バイアスを保っても投手適性者0人のコホートは実測2.12%出るので、判定だけでは
    /// 「投手適性者0人の学校が出ない」を満たせない。乱数を使わない決定論操作（不変条件#2）。
    ///
    /// 能力は既に配分済みなので、底上げされた投手は投手能力が低いままになる＝
    /// 「その年は投手が居ない」という苦作がそのまま絵に出る（能力は一切触らず、判定の「前回判定」
    /// <see cref="DevelopingPlayer.PitcherRoleLastLeansPitcher"/> だけを true に固定する）。
    /// </summary>
    private static void EnsurePitcherSupply(List<DevelopingPlayer> cohort, RosterCoefficients c)
    {
        if (cohort.Count == 0) return;
        foreach (var p in cohort)
            if (PitcherRoleResolver.LeansPitcher(p, c)) return;

        // 投手総合−打撃守備総合が最大＝最も惜しい1人。同点は先頭優先で決定論。
        DevelopingPlayer? best = null;
        var bestDiff = double.NegativeInfinity;
        foreach (var p in cohort)
        {
            var diff = PitcherRoleResolver.RoleDiff(p, c);
            if (diff <= bestDiff) continue;
            best = p;
            bestDiff = diff;
        }
        if (best == null) return;

        best.PitcherRoleLastLeansPitcher = true;
    }

    /// <summary>
    /// 捕手供給の下限（#589・設計書04 §2.3「捕手のみ最低保証」）。<see cref="EnsurePitcherSupply"/> と同型で、
    /// 捕手として読める選手（<see cref="CatcherRoleResolver.ReadsAsCatcher(DevelopingPlayer,RosterCoefficients)"/>）が
    /// 1人も居ないコホートに、捕手適性が最も惜しい1人を判定境界ちょうどまで引き上げる。
    ///
    /// 捕手不在は「苦しい年」ではなく守備が組めない詰みなので、投手と同じ扱いで下限を入れる。
    /// 発動率は実測0.122%（40,000コホート・下限50）＝ほぼ発動しない保険であり、
    /// 「硬派さを損なわない最小限」（design-04 §2.3）に収まる。乱数を使わない決定論操作（不変条件#2）。
    ///
    /// 能力（Catching / ThrowAccuracy 等）は底上げしない＝「その年は捕手が居ない」苦しさは絵に残る
    /// （投手版と同じ作法）。
    ///
    /// 候補から**投手役の選手を外す**動作は残している（投手を捕手に回すと直前の <see cref="EnsurePitcherSupply"/> が
    /// 保証した投手供給を減らすため）。なお <see cref="PitcherRoleResolver.LeansPitcher(DevelopingPlayer,RosterCoefficients)"/> は
    /// 守備位置適性を読まない（能力から導出する・issue #1792）ので、捕手適性を上げても投手判定は動かない。
    /// </summary>
    internal static void EnsureCatcherSupply(List<DevelopingPlayer> cohort, RosterCoefficients c)
    {
        if (cohort.Count == 0) return;
        foreach (var p in cohort)
            if (CatcherRoleResolver.ReadsAsCatcher(p, c)) return;

        // 捕手適性が最大＝最も惜しい1人。同点は先頭優先で決定論。
        // 全員が投手役という極小コホートでは候補が空になるので、その場合だけ全員から採る。
        DevelopingPlayer? best = null;
        var bestApt = int.MinValue;
        for (var pass = 0; pass < 2 && best == null; pass++)
        {
            foreach (var p in cohort)
            {
                if (pass == 0 && PitcherRoleResolver.LeansPitcher(p, c)) continue;
                var apt = p.Aptitude(FieldPosition.Catcher);
                if (best != null && apt <= bestApt) continue;
                best = p;
                bestApt = apt;
            }
        }
        if (best == null) return;

        best.SetAptitude(FieldPosition.Catcher, CatcherRoleResolver.MinimumAptitude(c));
    }

    /// <summary>
    /// 入部予定者の下の名前が、在籍部員や（口説き落として差し替えた）別の予定者と被っていたら、被った側の名前だけ引き直す
    /// （issue #3001・#11 と同じ「苗字は被ってよい・下の名前は被らない」）。
    /// <paramref name="players"/> の <paramref name="fixedFrom"/> 以降はスカウトで入る子＝名前を動かさず「使用済み」として数える
    /// （候補の名前は秋から画面に出ている）。それより前の自動の子だけを、先頭から順に確かめて直す。
    /// 引き直しは1人ずつ専用の Fork ストリーム＝能力・ほかの乱数列は動かない。被りが無ければ何も変えない。
    /// <paramref name="reports"/> は同じ並び（null 可）で、直した子の名前も揃える。
    /// </summary>
    public static void AvoidGivenNameClashes(
        IList<DevelopingPlayer> players, IList<ProspectReport>? reports, int fixedFrom,
        IEnumerable<string> existingNames, IRandomSource rng, PlayerNameVocab? nameVocab = null)
    {
        var vocab = nameVocab ?? new PlayerNameVocab();
        var used = new HashSet<string>();
        foreach (var n in existingNames) used.Add(GivenPart(n));
        for (var i = Math.Max(0, fixedFrom); i < players.Count; i++) used.Add(GivenPart(players[i].Name));
        var autoCount = Math.Min(Math.Max(0, fixedFrom), players.Count);
        for (var i = 0; i < autoCount; i++)
        {
            var given = GivenPart(players[i].Name);
            // 残す子の名前も used に入れる＝あとで引き直す子が同じ下の名前を引かない
            if (!used.Contains(given)) { used.Add(given); continue; }
            var name = PlayerNameGenerator.Generate(vocab, rng.Fork(0x4E41_0000UL + (ulong)i), used);
            players[i].Name = name;
            used.Add(GivenPart(name));
            if (reports != null && i < reports.Count) reports[i].Name = name;
        }
    }

    /// <summary>「苗字　名前」から下の名前だけを取り出す（区切りが無ければ全体を名前とみなす）。</summary>
    private static string GivenPart(string fullName)
    {
        if (string.IsNullOrEmpty(fullName)) return "";
        var i = fullName.LastIndexOf('　');
        return i >= 0 ? fullName.Substring(i + 1) : fullName;
    }

    private static DevelopingPlayer Create(int year, int index, double talentCenter,
        RosterCoefficients c, IRandomSource rng, PlayerNameVocab vocab, SkillCoefficients skillCoeff,
        PersonalityCoefficients personalityCoeff, FormCoefficients formCoeff, ISet<string> usedGiven)
    {
        var growth = SampleGrowthType(rng, c);
        // 成長タイプの分野別化（設計書02 §5.2・issue #866）: 独立Forkストリームで抽選し、
        // 既存の能力ロール列を1ビットも乱さない（不変条件#2）。
        var (pitchingGrowthType, battingGrowthType, defenseGrowthType) =
            SampleGrowthDomains(growth, rng.Fork(GrowthDomainStreamId(year, index)), c);

        // --- 投打の利き（条件付き, 設計書01 §1.1c） ---
        // 乱数だけ旧実装と同じ位置・回数で引き、判定は投手らしさ（適性）と打者の型が出てから下す（issue #1475）。
        var hand = HandednessModel.Roll(rng, c);

        // --- 伸びしろ（分野別・凸凹, 現在値と独立） ---
        // 晩成の上乗せ（issue #866）はその分野自身の成長タイプで判定する（基本タイプではない）。
        double GrowthRoll(GrowthType domainType) => MathUtil.Clamp(
            rng.NextGaussian(c.GrowthMean, c.GrowthSd) + (domainType == GrowthType.Late ? c.LateGrowthBonus : 0),
            c.GrowthMin, c.GrowthMax);
        var pitchingGrowth = GrowthRoll(pitchingGrowthType);
        var battingGrowth = GrowthRoll(battingGrowthType);
        var defenseGrowth = GrowthRoll(defenseGrowthType);

        // 精神系（設計書02 §3 / 09 §8）: 独立ストリーム(Fork)で抽選し、既存の能力ロール列を乱さない。
        var mentalRng = rng.Fork(MentalStreamId(year, index));
        // 生成は今の物差し（物理Lv）で作り、Intake の出口で表示Lvへ一律 −Δ（issue #1080）。天井は +Δ（99→99+Δ）。
        var mental = (int)MathUtil.Clamp(Math.Round(mentalRng.NextGaussian(c.MentalMean, c.MentalSd)), 1, Players.AbilityScale.PhysMax99);
        var leadership = (int)MathUtil.Clamp(Math.Round(mentalRng.NextGaussian(c.LeadershipMean, c.LeadershipSd)), 1, 99);
        // 捕手リード（設計書01 §2①）: 野球脳(Mental)相関＋個体差。
        // mentalRng の末尾で引くことで既存の mental/leadership 値と主ロール列を1ビットも変えない。
        var lead = (int)MathUtil.Clamp(
            Math.Round(c.LeadMean + (mental - 50) * c.LeadMentalCorr + mentalRng.NextGaussian(0, c.LeadSd)), 1, Players.AbilityScale.PhysMax99);

        // 実戦成長の隠し上限（Q8・2026-07-20）: 能力capと同じ「現在値＋gap＋Late上振れ」の流儀。
        // リードcapはさらに野球脳と相関（Q8(c)）＝「名捕手の天井」を個体で表現。mentalRng 末尾追加のため
        // 既存の mental/leadership/lead 値は不変（決定論の増分互換）。
        var mentalCap = (int)Math.Min(Players.AbilityScale.PhysMax99, Math.Max(mental + 2,
            Math.Round(mental + mentalRng.NextGaussian(c.MentalCapGapMean, c.CapGapSd)
                + (growth == GrowthType.Late ? c.LateCapBonus : 0))));
        var leadCap = (int)Math.Min(Players.AbilityScale.PhysMax99, Math.Max(lead + 2,
            Math.Round(lead + mentalRng.NextGaussian(c.CapGapMean, c.CapGapSd)
                + (growth == GrowthType.Late ? c.LateCapBonus : 0)
                + (mental - 50) * c.LeadCapMentalCorr)));

        // 性格（設計書23 §1.4）: 専用フォークストリームで、種タイプ（今の8タイプを重みで）→②③④の軸を代表値の周りに
        // σ12 で引く（能力・精神ロール列を1ビットも乱さない）。①統率は種タイプのずらしを今どおり足す。
        var personality = personalityCoeff.SampleAxes(rng.Fork(PersonalityStreamId(year, index)));
        var profile = personalityCoeff.Profile(personality.SeedType);
        leadership = (int)MathUtil.Clamp(leadership + profile.LeadershipMeanOffset, 1, 99);

        // 逸材（隠しフラグ, Issue #114 / Q20）: 専用Forkストリームで低確率ロール＝既存の能力ロール列を1ビットも
        // 乱さない（不変条件#2）。ProdigyProb=0 なら常に false（既定は 0.02＝YAML と一致, issue #402）。
        // SetWithCap（足のcap圧縮免除）と ApplyExp（trainability減衰免除）が p.IsProdigy を参照する。
        var isProdigy = rng.Fork(ProdigyStreamId(year, index)).NextDouble() < c.ProdigyProb;

        // 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072）: 入学時の個人差（中学での経験）を
        // 専用Forkストリームで抽選し、既存の能力ロール列を1ビットも乱さない（不変条件#2）。
        var leftExperiencePa = Math.Max(0.0, rng.Fork(LeftExperienceStreamId(year, index))
            .NextGaussian(c.LeftExperienceInitialMeanPa, c.LeftExperienceInitialSpreadPa));

        // 旧 PersonalityFactor のタイプ内ジッタ（σ0.06）は、勤勉さの連続値＋隠れた個人差（SampleAxes が性格の Fork の末尾で引く・Q47）が引き受けた。
        // 主ストリームの NextGaussian 消費数だけは従来どおり1回保つ＝後続の能力ロール列（怪我耐性ほか）を1ビットも動かさない。
        _ = rng.NextGaussian(0, 1);

        var p = new DevelopingPlayer
        {
            // 氏名は独立ストリーム(Fork)で抽選し、能力ロール列と分離（決定論・名前テスト非破壊）。
            // 重複回避のリロールも同じ Fork ストリーム内で完結する＝主RNGの消費列は不変。
            Name = PlayerNameGenerator.Generate(vocab, rng.Fork(NameStreamId(year, index)), usedGiven),
            Grade = 1,
            GrowthType = growth,
            PitchingGrowthType = pitchingGrowthType,
            BattingGrowthType = battingGrowthType,
            DefenseGrowthType = defenseGrowthType,
            IsProdigy = isProdigy,
            LeftExperiencePa = leftExperiencePa,
            PitchingGrowth = pitchingGrowth,
            BattingGrowth = battingGrowth,
            DefenseGrowth = defenseGrowth,
            Receptiveness = personality.Receptiveness,
            Diligence = personality.Diligence,
            Selflessness = personality.Selflessness,
            SelfGrowthJitter = personality.SelfGrowthJitter,
            Mental = mental,
            MentalCap = mentalCap,
            Leadership = leadership,
            Lead = lead,
            LeadCap = leadCap,
            // 怪我耐性（隠し, 設計書01 §1.1）。身体系と同様に才能と独立。
            InjuryResistance = MathUtil.Clamp(rng.NextGaussian(50, 15), 10, 90),
            // 調子の初期値（設計書02 §3.3, issue #50）: 週次AR(1)の定常分布から抽選。
            // 独立ストリームで抽選し既存の能力ロール列を1ビットも変えない（決定論・分布テスト非破壊）。
            ConditionValue = Players.FormModel.SampleInitialCondition(
                rng.Fork(ConditionStreamId(year, index)), formCoeff),
        };

        // 守備位置適性（設計書01 §1.1）: 本職は事前に決めず、地力＋系統の向き不向き＋ポジ個体差から創発させる。
        // 投手適性もここで全選手に振る（Issue #174: 投手も守備位置と同列の創発）。独立ストリーム(Fork)。
        AssignAptitudes(p, c, rng.Fork(AptitudeStreamId(year, index)));

        // 適性から決まるのは重みだけ（旧 PitcherShare コイン投げ廃止, Issue #174）。投手かどうかは
        // 生成の最後に出来上がった能力で決める（PitcherRoleResolver.LeansPitcher・#1792）＝ここでは判定しない。
        // w（能力の連続補間の重み）は素の適性差から作る＝明確な野手は w≈0 で打撃が total を保つ
        // （バイアスを w に混ぜると全野手の打撃が下がり帯が大きくずれるため分離）。
        // #377: 判定結果を選手へ書き戻さない（同じ式が2箇所に増えない）。
        // w＝能力の配分に使う重み（バイアス無し）、wRole＝「投手としてどれだけ読めるか」（バイアス込み・
        // 判定境界で 0.5）。持ち物（変化球・投法など）は wRole、能力の配分は w と使い分ける（PitcherRoleResolver 参照）。
        var (w, wRole) = ResolvePitcherWeights(p, c);
        // 左のプレミア（issue #1475）: 投手らしさが高いほど・強豪（能力中心が高い）ほど左投げ。
        p.Throws = HandednessModel.Throws(hand, wRole, talentCenter, c);

        // 「投手経歴」（旧 設計書01 §1.1b）は #366b で概念ごと廃止。野手の変化球上振れは
        // 投手適性からの連続配分（LearnPitches の wRole）に溶けているので、免罪符のフラグは要らない。
        // スキル（設計書10）: 独立ストリームで抽選し能力ロール列を乱さない。プールの出し分けも連続量。
        p.Skills = SkillGenerator.Generate(wRole, leadership, rng.Fork(SkillStreamId(year, index)), skillCoeff);

        // --- Stage 1: 運動能力ベースライン（中心は名声に半連動・SDは独立, §1.1b-2） ---
        var physicalCenter = c.PhysicalCenterFor(talentCenter);
        foreach (var k in Physical)
        {
            var level = (int)MathUtil.Clamp(Math.Round(rng.NextGaussian(physicalCenter, c.PhysicalSd)), 10, 92);
            SetWithCap(p, k, level, c, rng);
        }

        // 弾道は型属性（ゴロ型〜フライ型、優劣軸ではない）。中庸に振る。入学時の分布は型の決まり方であり、
        // 専用メニュー（issue #1166・TrainingMenu.FlyBallHitting/GroundBallHitting）で練習で少しだけ両方向に動く。
        {
            var lt = (int)MathUtil.Clamp(Math.Round(rng.NextGaussian(50, 15)), 1, 99);
            SetWithCap(p, AbilityKind.LaunchTendency, lt, c, rng);
        }

        // --- Stage 2: 総合力→専門能力へ凸凹配分（投手寄せは w で連続化, Issue #174） ---
        // 入学時の下げ（issue #865）: 総合力は「練習で伸びる能力」の尺度＝下げた中心から引く。
        // お任せで伸びない能力は、同じ素質を下げない尺度（total＋下げ幅）で読む＝改定前と同じ値になる。
        var drop = c.IntakeDropFor(talentCenter);
        var trainedCenter = talentCenter - drop;
        var total = MathUtil.Clamp(rng.NextGaussian(trainedCenter, c.TalentSd), c.TalentMin, c.TalentMax);
        var untrainedTotal = total + drop;
        var untrainedScale = total > 0 ? untrainedTotal / total : 1.0;
        var capBonus = c.IntakeDrop > 0 ? c.SkillCapGapBonus * drop / c.IntakeDrop : 0.0;
        var concentration = MathUtil.Clamp(rng.NextGaussian(c.ConcentrationMean, c.ConcentrationSd), 0.05, 1.0);
        // 投打の両立素質（#684）: 専用Forkで独立に引くので主RNG列は不変。ゲート未満の大多数は従来の 0.55 のまま。
        var dualRng = rng.Fork(DualTalentStreamId(year, index));
        var zTotal = c.TalentSd > 0 ? (total - trainedCenter) / c.TalentSd : 0.0;
        var zDual = c.DualTalentCorr * zTotal
                    + Math.Sqrt(Math.Max(0.0, 1.0 - c.DualTalentCorr * c.DualTalentCorr)) * dualRng.NextGaussian(0, 1);
        var offRatio = MathUtil.Clamp(
            c.OffSpecialtyFactor + c.DualTalentRatioSlope * Math.Max(0.0, zDual - c.DualTalentGateZ),
            c.OffSpecialtyFactor, 1.0);
        var offCenter = total * offRatio;

        // 球速levelの土台（隠れた中間値・選手には持たせない）: 野手水準(total×係数) ↔ 投手上振れ(total+bonus) を w で補間。
        // 二段分岐を廃し、投手適性に対して連続に振る（旧: isPitcher で total+bonus か total×0.45 の二択）。
        // 球速・球威の土台＝お任せで伸びない側なので、下げない尺度（untrainedTotal）で読む。
        var senseMean = Lerp(untrainedTotal * c.NonPitcherSenseFactor, untrainedTotal + c.PitcherSenseBonus, w);
        var veloFoundation = MathUtil.Clamp(senseMean + rng.NextGaussian(0, c.PitcherSenseSd), 5, 95);
        // 選手が持つ投手センス（隠し能力・issue #1472）は球速の土台とは切り離し、全員に同じ分布から独立に引く（issue #1523）。
        // 投手か野手かを見ない＝野手にも自然に高センスが混ざる（投手転向の「覚醒」の種）。専用ストリーム＝主RNGは消費しない
        // （他の能力・球速の生成結果は従来と1ビット一致）。今の物差し（物理Lv）で入れ、Intake の出口で −Δ する（DevelopingScale）。
        p.PitcherSense = (int)Math.Round(MathUtil.Clamp(
            c.PitcherSenseMean + rng.Fork(PitcherSenseStreamId(year, index)).NextGaussian(0, c.PitcherSenseIndependentSd), 5, 95));

        // 専門配分の中心・フロアも w で連続補間（w=1で投手が本業＝total／w=0で野手が本業＝total）。
        // 投手系(制球/キレ)は offCenter↔total、打撃・守備系は total↔offCenter を逆向きに補間する。
        var pitchingCenter = Lerp(offCenter, total, w);
        var battingCenter = Lerp(total, offCenter, w);
        var pitchingFloor = (int)Math.Round(Lerp(c.OffSpecialtyFloor, c.SpecialtyFloor, w));
        var battingFloor = (int)Math.Round(Lerp(c.SpecialtyFloor, c.OffSpecialtyFloor, w));
        Distribute(p, PitchingSkill, pitchingCenter, concentration, pitchingFloor, c, rng, untrainedScale, capBonus);
        Distribute(p, BattingSkill, battingCenter, concentration, battingFloor, c, rng, untrainedScale, capBonus);

        // 投手球速level = 地肩 ＋ 投手センス（設計書01 §1.1b-3）。地肩は Stage1 で確定済み。
        var arm = p.Level(AbilityKind.ArmStrength);
        var veloLevel = (int)MathUtil.Clamp(
            Math.Round(arm * c.VelocityArmWeight + veloFoundation * c.VelocitySenseWeight), 1, Players.AbilityScale.PhysMax100);

        // 球質タイプ（設計書01 §1.1b「技巧派投手」）: #377 で役割分岐を廃し、**全員に抽選して
        // オフセットを wRole で薄める**（投手として読めない選手ほど振れ幅が小さい）。投手総合はほぼ変えず
        // 球速・制球・スタミナ・キレの配分だけ振り替える。専用Forkストリームで抽選＝主RNG非消費。
        // 反映は AdjustLevel（才能上限を引き直さない）＝**役割によって主RNGの消費数が変わらない**。
        // archetype はこのブロックの外（能力ごとの伸びやすさ・issue #2066）でも使うため外側へ残す。
        PitcherArchetype archetype;
        {
            archetype = PitcherArchetypes.Sample(
                rng.Fork(ArchetypeStreamId(year, index)), c.Archetypes);
            var (dv, dc, ds, dr) = PitcherArchetypes.Offsets(archetype, c.Archetypes);
            // オフセットで専門外フロア（「できない」を作らない, Stage2 の pitchingFloor）を割らせない。
            // 旧実装は投手だけが通る道で floor が SpecialtyFloor(14) と高く問題にならなかったが、
            // 全員が通るようになると野手の制球が OffSpecialtyFloor(8) を割る（実測3件/1635）。
            int Adjusted(AbilityKind k, double delta) => Math.Max(pitchingFloor, Lv(p.Level(k) + delta));
            veloLevel = Lv(veloLevel + dv * wRole);
            // 剛腕の制球は割合（issue #908）。割合も wRole で薄める＝投手として読めない選手ほど 1 に近い。
            var controlFactor = 1.0 + (PitcherArchetypes.ControlFactor(archetype, c.Archetypes) - 1.0) * wRole;
            AdjustLevel(p, AbilityKind.Control,
                Math.Max(pitchingFloor, Lv(p.Level(AbilityKind.Control) * controlFactor + dc * wRole)));
            // スタミナは上限なし（issue #356）＝軟投派等の正オフセットを100で頭打ちにしない。
            AdjustLevel(p, AbilityKind.Stamina,
                Math.Max(pitchingFloor, LvStamina(p.Level(AbilityKind.Stamina) + ds * wRole)));
            AdjustLevel(p, AbilityKind.PitchRank, Adjusted(AbilityKind.PitchRank, dr * wRole));
            // 型と当てた割合を残す（issue #2535）。投手総合・継投・背番号1が差し引いて比べる材料。
            // 明確な野手にも型が残る（割合がほぼ0）＝型の有無で投手かどうかを決めない。
            p.Archetype = archetype;
            p.ArchetypeWeight = wRole;
        }

        // 投法（サイドスロー, 設計書02 §2.2・issue #1974）: 球質タイプと同じ流儀＝専用Forkで抽選し主RNG非消費。
        // 投手らしさ(wRole)で確率を薄める＝明確な野手(wRole≈0)はほぼ出ない。入部時に決まり固定。
        var sidearmProb = c.SidearmShare * MathUtil.Clamp(wRole, 0.0, 1.0);
        p.ThrowingStyle = rng.Fork(ThrowingStyleStreamId(year, index)).NextDouble() < sidearmProb
            ? ThrowingStyle.Sidearm
            : ThrowingStyle.Overhand;
        // 投げ方の癖（issue #1975）: 投法の中心からのずれ4つ。専用Fork（0x1975）で引く＝主RNG非消費・ほかの抽選も不変。
        // 全員に振る（wRole で薄めない。理由は DeliveryQuirks）。入部時に決まり固定。
        DeliveryQuirks.Sample(rng.Fork(DeliveryQuirkStreamId(year, index)), c).ApplyTo(p);
        // 隠し能力（親 issue #2043）: 定義表の全行。専用Fork（0x2043）の下で行ごとに Fork＝主RNG非消費・行を足してもほかは不変。
        p.Hidden = HiddenTraitSampler.Sample(rng.Fork(HiddenTraitStreamId(year, index)), c);
        if (p.ThrowingStyle == ThrowingStyle.Sidearm)
        {
            // 球速は出ないが伸びの上限も低い（同issue）: wRoleで薄め、current値そのものを下げる
            // （SetWithCap の cap は current+gap の相対式＝current を下げれば伸びの上限も相対的に下がる）。
            veloLevel = Lv(veloLevel - (int)Math.Round(c.SidearmVelocityLevelPenalty * wRole));
        }
        SetWithCap(p, AbilityKind.Velocity, veloLevel, c, rng);

        // 球威（Issue #274）: ストレートのホップ成分を担う育成軸。球速練習の主効果に接続。
        // 本流 rng を1ビットも消費しないよう専用 Fork ストリームから引く（本流の乱数の列の後方互換を保つ）。
        // #377: 二択を廃止。もともと真側が w 補間で、w=0 では偽側と一致するので分岐を畳むだけで連続になる。
        {
            var stuffRng = rng.Fork(StuffStreamId(year, index));
            var stuffBase = Lerp(untrainedTotal * c.NonPitcherSenseFactor, veloLevel + c.PitcherSenseBonus * 0.3, w);
            var stuffLevel = (int)MathUtil.Clamp(Math.Round(stuffBase + stuffRng.NextGaussian(0, 8)), 5, 95);
            SetWithCap(p, AbilityKind.Stuff, stuffLevel, c, stuffRng);
        }

        // 変化球レパートリー（設計書02 §2.2）。ストレートは必修（含めない）。
        // 投手: 1〜3球種／野手: 0〜1。判定は創発ロール。
        LearnPitches(p, wRole, c, rng);

        // 打つ手（issue #1475）: 右投げは俊足・巧打寄りほど左打ち。能力が出揃ってから判定する（乱数は冒頭で引き済み）。
        p.Bats = HandednessModel.Bats(hand, p.Throws,
            HandednessModel.BatterTypeScore(p.Level(AbilityKind.Contact), p.Level(AbilityKind.Power),
                p.Level(AbilityKind.Speed), p.Level(AbilityKind.ArmStrength)), c);

        // 投手寄り判定の遊み「前回判定」の初期値（issue #1792）。能力が出揃った直後に一度だけ判定して
        // 書き込む＝入部時点の投手寄り率はこの1回（前回判定が無い＝遊び無しの素の比較）で決まる。
        // 乱数は使わない（決定論。LeansPitcher 自体も乱数を読まない純粋な比較）。
        PitcherRoleResolver.LeansPitcher(p, c);

        // 能力ごとの伸びやすさ（得意分野・issue #2066・設計書02 §5.1b）: 分野の伸びしろの上に、見える・練習で
        // 伸びる能力1つずつへ個体差の倍率（既定±15%程度）を振る。専用Forkストリームで引き、既存の能力ロール列を
        // 1ビットも乱さない（不変条件#2）。投手は直前に抽選した球質タイプの得意方向（オフセットの符号）へ、
        // 打者はミート/パワー軸へ弱く寄せる（型と逆の選手も普通にいる＝オーナー決定2026-12-05）。
        {
            var aptRng = rng.Fork(AbilityGrowthAptitudeStreamId(year, index));
            // 投手: 投手として読めない選手ほど相関を薄める（wRole＝0なら完全に対称ロール）。
            var pitcherLean = MathUtil.Clamp(wRole, 0.0, 1.0);
            var (adv, adc, ads, adr) = PitcherArchetypes.Offsets(archetype, c.Archetypes);
            SetGrowthAptitude(p, AbilityKind.Velocity, adv, pitcherLean, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Control, adc, pitcherLean, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Stamina, ads, pitcherLean, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.PitchRank, adr, pitcherLean, aptRng, c);

            // 打者: ミート寄り・パワー寄りの軸を半々で決め、互いに逆方向へ弱く寄せる（相関の強さは満額）。
            var meetPowerLean = aptRng.NextDouble() < 0.5 ? 1.0 : -1.0;
            SetGrowthAptitude(p, AbilityKind.Contact, meetPowerLean, 1.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Power, -meetPowerLean, 1.0, aptRng, c);

            // 残りの見える・練習で伸びる能力は型と相関させず、個体差だけ対称に振る。
            SetGrowthAptitude(p, AbilityKind.Speed, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.ArmStrength, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Fielding, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Catching, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.ThrowAccuracy, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Bunt, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Steal, 0, 0.0, aptRng, c);
            SetGrowthAptitude(p, AbilityKind.Baserunning, 0, 0.0, aptRng, c);
            // 隠し能力（選球眼・弾道・球威）は今回対象外（オーナー決定2026-12-05: 振るのは見える能力だけ）＝既定1.0のまま。
            // 走塁は決定の後に隠した（#3669）が、育ち方は今のまま＝上で振ったまま残す。
        }

        // 足の上げ方（表示専用）: 入部時の打力の傾きに寄せて抽選。専用Fork＝主RNG非消費・ほかの抽選も不変。入部時に決まり固定。
        p.LegLift = Players.BatterLegLifts.Decide(p.Level(AbilityKind.Power), p.Level(AbilityKind.Contact),
            rng.Fork(LegLiftStreamId(year, index)).NextDouble());

        return p;
    }

    /// <summary>
    /// 能力ごとの伸びやすさ（issue #2066）を1つロールして設定する。<paramref name="leanSign"/> が非0なら
    /// その符号の方向へ <see cref="RosterCoefficients.AbilityGrowthAptitudeLeanProb"/> の確率
    /// （<paramref name="leanStrength"/> 0〜1 で薄める）で寄せる。leanSign=0 なら常に対称（0.5）ロール。
    /// </summary>
    internal static void SetGrowthAptitude(DevelopingPlayer p, AbilityKind k, double leanSign, double leanStrength,
        IRandomSource rng, RosterCoefficients c)
    {
        var dev = Math.Abs(rng.NextGaussian(0, c.AbilityGrowthAptitudeSd));
        var sign = Math.Sign(leanSign);
        double prob;
        if (sign == 0)
        {
            prob = 0.5;
        }
        else
        {
            var lean = 0.5 + (c.AbilityGrowthAptitudeLeanProb - 0.5) * MathUtil.Clamp(leanStrength, 0.0, 1.0);
            prob = sign > 0 ? lean : 1.0 - lean;
        }
        var dir = rng.NextDouble() < prob ? 1.0 : -1.0;
        var value = MathUtil.Clamp(c.AbilityGrowthAptitudeMean + dir * dev,
            c.AbilityGrowthAptitudeMin, c.AbilityGrowthAptitudeMax);
        p.SetAbilityGrowthAptitude(k, value);
    }

    private static IReadOnlyList<PitchType> BreakingTypes => PitchSlot.BreakingTypes;

    /// <summary>
    /// 変化球レパートリーの習得（#377: 役割の三分岐を連続量へ）。3回の抽選を**必ず**引くので
    /// 主RNGの消費数が役割に依存しない（旧実装は分岐ごとに消費数が違った）。
    ///
    /// 重みは「投手としてどれだけ読めるか」（<see cref="PitcherRoleResolver.RoleWeight"/>＝バイアス込み・
    /// 判定境界で 0.5）を使う。能力配分の w（バイアス無し）を使うと、判定を通った投手でも重みが
    /// 0.2〜0.3 に沈み、変化球を1本も持たない投手が15%出る（実測）。持ち物は役割寄りの量で決める。
    ///
    /// 1本目は「野手水準 ↔ 必ず1本」の補間、2本目・3本目は投手水準に比例。wRole→0 は従来の野手（0〜1本）、wRole→1 は従来の投手（1〜3本）と一致する。
    /// </summary>
    private static void LearnPitches(DevelopingPlayer p, double wRole, RosterCoefficients c, IRandomSource rng)
    {
        var firstProb = Lerp(c.FielderBreakingProb, 1.0, wRole);
        var secondProb = c.PitcherSecondPitchProb * wRole;
        var count = 0;
        if (rng.NextDouble() < firstProb) count++;
        if (rng.NextDouble() < secondProb) count++;
        if (rng.NextDouble() < c.PitcherThirdPitchProb * wRole) count++;

        // 重複しない球種を選ぶ。重み付きの抽選（スローカーブ・スイーパーはほかの半分・issue #3256）で、1本につき乱数は1回。
        var pool = new List<PitchType>(BreakingTypes);
        for (var i = 0; i < count && pool.Count > 0; i++)
        {
            var idx = WeightedIndex(pool, c, rng.NextDouble());
            var type = pool[idx];
            pool.RemoveAt(idx);
            var powerOff = (int)MathUtil.Clamp(Math.Round(rng.NextGaussian(0, c.PitchOffsetSd)), -20, 20);
            var sharpOff = (int)MathUtil.Clamp(Math.Round(rng.NextGaussian(0, c.PitchOffsetSd)), -20, 20);
            p.LearnedPitches.Add(new LearnedPitch(type, powerOff, sharpOff));
        }
    }

    /// <summary>重み（<see cref="RosterCoefficients.ProspectPitchWeight"/>）で pool の1つを選ぶ。<paramref name="u"/> は [0,1) の一様乱数。</summary>
    internal static int WeightedIndex(IReadOnlyList<PitchType> pool, RosterCoefficients c, double u)
    {
        var total = 0.0;
        foreach (var t in pool) total += Math.Max(0.0, c.ProspectPitchWeight(t));
        var r = u * total;
        for (var i = 0; i < pool.Count; i++)
        {
            var w = Math.Max(0.0, c.ProspectPitchWeight(pool[i]));
            if (r < w) return i;
            r -= w;
        }
        return pool.Count - 1;
    }

    /// <summary>総合力 center を kinds へ凸凹配分（重み=exp(N(0,σ))を平均1正規化 → mean(level)≈center）。</summary>
    /// <param name="untrainedScale">お任せで伸びない能力に掛ける倍率（入学時を下げない尺度へ戻す・issue #865）。</param>
    /// <param name="capBonus">入学時を下げた能力の才能上限に足す gap（<see cref="RosterCoefficients.SkillCapGapBonus"/>）。</param>
    private static void Distribute(DevelopingPlayer p, AbilityKind[] kinds, double center, double concentration,
        int floor, RosterCoefficients c, IRandomSource rng, double untrainedScale, double capBonus)
    {
        var n = kinds.Length;
        var weights = new double[n];
        var sum = 0.0;
        for (var i = 0; i < n; i++)
        {
            weights[i] = Math.Exp(rng.NextGaussian(0, concentration));
            sum += weights[i];
        }
        var wmean = sum / n;
        for (var i = 0; i < n; i++)
        {
            var trained = GrownByDefaultPlan.Contains(kinds[i]);
            var raw = center * weights[i] / wmean * (trained ? 1.0 : untrainedScale);
            var level = (int)MathUtil.Clamp(Math.Round(raw), floor, 90);
            SetWithCap(p, kinds[i], level, c, rng, trained ? capBonus : 0.0);
        }
    }

    // 全9守備位置（適性付与の反復用, enum順）。DH を含めないため AptitudeRoller の定義を共有する
    // （複製するとどちらかに DH が混ざったとき絵にも例外にも出ずに投手判定だけが壊れる, #377）。
    private static FieldPosition[] AllPositions => AptitudeRoller.AllPositions;

    /// <summary>
    /// 守備位置適性を創発的に付与（設計書01 §1.1）。本職は事前に決めない。
    /// 地力(base)＋系統(投/捕/内/外)ごとの独立な向き不向き＋ポジ個体差の和。
    /// 全ポジ器用・捕手専門・器用貧乏など、結果としてのプロフィールがそのまま個性になる。
    /// ロール本体は <see cref="AptitudeRoller"/> に共有（Issue #177: AI校と同じロールを使う）。
    /// </summary>
    private static void AssignAptitudes(DevelopingPlayer p, RosterCoefficients c, IRandomSource rng)
    {
        var apt = AptitudeRoller.Roll(c, rng);
        foreach (var pos in AllPositions)
            p.SetAptitude(pos, apt[(int)pos]);
    }

    /// <summary>
    /// 既に確定した能力の現在値だけを置き直す（才能上限を引き直さない＝**乱数を消費しない**, #377）。
    /// 球質タイプのオフセット反映に使う。cap は「現在値＋2」を下回らないよう最小限だけ押し上げる
    /// （上限の抽選をやり直すと、役割ごとに主RNGの消費数が変わって決定論が役割依存になる）。
    /// </summary>
    private static void AdjustLevel(DevelopingPlayer p, AbilityKind k, int level)
    {
        p.SetLevel(k, level);
        var floor = k == AbilityKind.Stamina ? level + 2 : Math.Min(CapCeiling(k), level + 2);
        if (p.Cap(k) < floor) p.SetCap(k, floor);
    }

    /// <summary>才能上限の天井（今の物差し）。能力は 99+Δ（表示99・issue #1080）、弾道は物差しの外なので 99 のまま。</summary>
    internal static int CapCeiling(AbilityKind k) => k == AbilityKind.LaunchTendency ? 99 : Players.AbilityScale.PhysMax99;

    /// <summary>
    /// 伸びしろ（才能上限の gap）の mean/sd にかける係数。能力別の圧縮（足）を、逸材（IsProdigy）は免除する。
    /// 新入生（<see cref="SetWithCap"/>）と転任先の部員の推定（TransferRosterConversion）が同じ式を使う（issue #3065）。
    /// </summary>
    internal static double CapGapFactorFor(DevelopingPlayer p, AbilityKind k, RosterCoefficients c)
    {
        var gapFactor = c.CapGapFactor(k);
        return p.IsProdigy ? Math.Max(1.0, gapFactor) : gapFactor;
    }

    private static void SetWithCap(DevelopingPlayer p, AbilityKind k, int level,
        RosterCoefficients c, IRandomSource rng, double extraGap = 0.0)
    {
        // 能力別 cap gap 圧縮（Issue #114）: 素質固定能力（足）は天井も近い＝両方きつく。逸材（IsProdigy）は免除。
        // gap の mean/sd を同率で縮める。NextGaussian は mean/sd に依らず同数の乱数を消費するため、
        // 係数1.0（既定・非逸材の他能力）では従来と1ビットも変わらない（不変条件#2）。
        var gapFactor = CapGapFactorFor(p, k, c);
        // 晩成の上乗せ（issue #866）は能力 k が属する分野の成長タイプで判定する（分野外は基本タイプ）。
        var gap = rng.NextGaussian(c.CapGapMean * gapFactor, c.CapGapSd * gapFactor)
                  + (p.GrowthTypeFor(k) == GrowthType.Late ? c.LateCapBonus : 0)
                  + extraGap;
        // スタミナだけ才能上限の天井（99）を外す（issue #356）＝伸ばした分だけ長く投げられる。
        // 乱数消費列は不変（NextGaussian は上で共通に引き済み）＝クランプ上限の差し替えだけ（不変条件#2）。
        var rounded = Math.Round(level + gap);
        var cap = k == AbilityKind.Stamina
            ? (int)Math.Max(level + 2, rounded)
            : (int)Math.Min(CapCeiling(k), Math.Max(level + 2, rounded));
        p.SetLevel(k, level);
        p.SetCap(k, cap);
    }

    /// <summary>氏名抽選用の独立ストリームID（学年×連番で一意, 学年間の名前相関を避ける）。</summary>
    private static ulong NameStreamId(int year, int index) => (ulong)(year * 1000 + index + 1);

    /// <summary>精神系の独立ストリームID（氏名ストリームと衝突しない上位ビットを立てる）。</summary>
    private static ulong MentalStreamId(int year, int index) => 0x3E37_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>スキル抽選の独立ストリームID（他ストリームと別の上位ビット）。</summary>
    private static ulong SkillStreamId(int year, int index) => 0x5C11_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>守備位置適性の独立ストリームID（他ストリームと別の上位ビット）。</summary>
    private static ulong AptitudeStreamId(int year, int index) => 0x7A19_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>性格抽選の独立ストリームID（他ストリームと別の上位ビット）。</summary>
    private static ulong PersonalityStreamId(int year, int index) => 0x9D2B_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>投打の両立素質の独立ストリームID（能力ロール列を1ビットも乱さない, #684）。</summary>
    private static ulong DualTalentStreamId(int year, int index) => 0x4E61_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>投手センス（隠し能力）の独立ストリームID（能力ロール列を1ビットも乱さない, #1523）。</summary>
    private static ulong PitcherSenseStreamId(int year, int index) => 0x5E45_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>球質タイプ抽選の独立ストリーム（能力ロール列を乱さない）。</summary>
    private static ulong ArchetypeStreamId(int year, int index) => 0x7B15_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>投法（サイドスロー）抽選の独立ストリーム（issue #1974、能力ロール列を乱さない）。</summary>
    private static ulong ThrowingStyleStreamId(int year, int index) => 0x5A2D_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>足の上げ方（表示専用）の独立ストリームID（能力ロール列を乱さない）。</summary>
    private static ulong LegLiftStreamId(int year, int index) => 0x1E61_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>投げ方の癖（issue #1975）抽選の独立ストリームID（0x1975_0000・能力ロール列を乱さない）。</summary>
    private static ulong DeliveryQuirkStreamId(int year, int index) => (DeliveryQuirks.StreamSalt << 16) ^ (ulong)(year * 1000 + index + 1);

    /// <summary>隠し能力（親 issue #2043）抽選の独立ストリームID（0x2043_0000・能力ロール列を乱さない）。</summary>
    private static ulong HiddenTraitStreamId(int year, int index) => (HiddenTraitCatalog.StreamSalt << 16) ^ (ulong)(year * 1000 + index + 1);

    /// <summary>調子の初期値抽選の独立ストリームID（他ストリームと別の上位ビット, issue #50）。</summary>
    private static ulong ConditionStreamId(int year, int index) => 0x2F84_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>逸材フラグ抽選の独立ストリームID（他ストリームと別の上位ビット, Issue #114）。</summary>
    private static ulong ProdigyStreamId(int year, int index) => 0x6C43_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>球威抽選の独立ストリームID（本流の乱数の列を1ビットも乱さない, Issue #274）。</summary>
    private static ulong StuffStreamId(int year, int index) => 0x8D52_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>成長タイプの分野別化抽選の独立ストリームID（能力ロール列を1ビットも乱さない, issue #866）。</summary>
    private static ulong GrowthDomainStreamId(int year, int index) => 0x1F9A_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>能力ごとの伸びやすさ（issue #2066）専用Fork。</summary>
    private static ulong AbilityGrowthAptitudeStreamId(int year, int index) => 0x2066_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>自校の新入生の怪物ロール（issue #1468）の Fork ソルト（年度ごと・他ストリームと別の上位ビット）。</summary>
    private static ulong PhenomStreamId(int year) => 0x9E11_0000UL ^ (ulong)(year + 1);

    /// <summary>対左投手経験の初期値（issue #1072）用の専用Forkストリームキー。</summary>
    private static ulong LeftExperienceStreamId(int year, int index) => 0x1E57_0000UL ^ (ulong)(year * 1000 + index + 1);

    /// <summary>球質タイプのオフセットを載せたレベルを能力域へ丸める。</summary>
    private static int Lv(double level) => (int)MathUtil.Clamp(Math.Round(level), 1, Players.AbilityScale.PhysMax100);

    /// <summary>スタミナ専用の丸め（issue #356）＝上限なし（下限1のみ）。他能力の Lv とは別経路。</summary>
    private static int LvStamina(double level) => (int)Math.Max(1, Math.Round(level));

    /// <summary>線形補間（Issue #174: 投手寄せ重み w による能力中心の連続補間）。</summary>
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>
    /// 投手寄せ重み w∈[0,1] と投手らしさ wRole を返す（Issue #174）。投手かどうかの判定はしない。
    /// wRole: 供給バイアス込みの重み（判定境界で 0.5）。持ち物に使う。
    /// w: 素の適性差 (投手適性 − 最良守備適性) をスパンでロジスティック squash（バイアス非混入）。
    ///    明確な野手は w≈0 で打撃が total を保ち、明確な投手は w≈1 で投手能力が total になる。
    /// </summary>
    private static (double Weight, double RoleWeight) ResolvePitcherWeights(
        DevelopingPlayer p, RosterCoefficients c)
    {
        var aptPitcher = p.Aptitude(FieldPosition.Pitcher);
        var bestField = 0;
        foreach (var pos in AllPositions)
            if (pos != FieldPosition.Pitcher) bestField = Math.Max(bestField, p.Aptitude(pos));
        // 重みの式は PitcherRoleResolver にしか無い（#377: 式のコピーを作らない）。
        return (PitcherRoleResolver.PitcherWeight(aptPitcher, bestField, c),
                PitcherRoleResolver.RoleWeight(aptPitcher, bestField, c));
    }

    internal static GrowthType SampleGrowthType(IRandomSource rng, RosterCoefficients c)
    {
        var r = rng.NextDouble();
        if (r < c.GrowthTypeEarlyCutoff) return GrowthType.Early;
        if (r < c.GrowthTypeStandardCutoff) return GrowthType.Standard;
        return GrowthType.Late;
    }

    /// <summary>
    /// 成長タイプの分野別抽選（設計書02 §5.2・issue #866）。<paramref name="baseType"/>（基本タイプ）を基準に、
    /// 投球・打撃・守備の各分野を <see cref="RosterCoefficients.GrowthDomainSameProb"/> の確率で基本タイプと
    /// 同じにし、外れたら基本タイプと異なる方のタイプ（<see cref="GrowthTypeNames.OtherTypes"/>）を一様に選ぶ。
    /// 呼び出し側は独立 Fork ストリームの <paramref name="rng"/> を渡すこと（既存の生成列を乱さない）。
    /// </summary>
    internal static (GrowthType Pitching, GrowthType Batting, GrowthType Defense) SampleGrowthDomains(
        GrowthType baseType, IRandomSource rng, RosterCoefficients c)
    {
        GrowthType Pick()
        {
            if (rng.NextDouble() < c.GrowthDomainSameProb) return baseType;
            var others = GrowthTypeNames.OtherTypes(baseType);
            return others[rng.NextInt(0, others.Length)];
        }
        return (Pick(), Pick(), Pick());
    }
}
