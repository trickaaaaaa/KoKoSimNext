using KokoSim.Engine.Players;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Debugging;

/// <summary>
/// 強制発動（設計書17 §6.1, F4）。<b>唯一「結果を変える」層</b>で、デバッグ経路からしか触れない。
///
/// <para><b>実装方針</b>: 該当の抽選をスキップして結果を固定する。<b>打球の物理層は偽装しない</b>（不変条件#1）。
/// 「本塁打を強制」は「本塁打になる BattedBall を注入する」ではなく「打席結果を HomeRun として確定させる」。
/// つまりこれは<b>下流（表現・記録・UI）の検証</b>に使う道具で、物理モデルの検証には使えない。</para>
///
/// <para>強制した試合は <see cref="GameResult.HasForcedOutcomes"/> が真になり、
/// 決定論ゲート（digest）と統計集計から自動的に外れる。</para>
///
/// <para><b>ここに無いもの</b>（設計書17 §6.1 のスケッチから外した理由）:
/// TriplePlay / Balk / EnterTieBreak / WalkOff は、単独の抽選ゲートを持たず
/// 「守備の共同解決」や「試合状況の帰結」として現れる。無理に固定すると物理層の偽装か第二の解決経路が要り、
/// どちらも不変条件#1に反する。Squeeze はスクイズの成否そのものは固定しない
/// （本塁の勝負だけを固定する <see cref="SqueezeHomeOut"/>／<see cref="SqueezeHomeSafe"/> はある）。EnterTieBreak は <c>GameContext.TieBreakEnabled</c>＋シナリオの
/// 開始イニング指定で作れるため、強制発動としては持たない。</para>
/// </summary>
public enum ForcedOutcome
{
    None = 0,

    // ── 打席結果を固定する（AtBatSession が投球ループごとスキップして確定させる） ──
    HomeRun,
    Triple,
    Double,
    Single,
    Strikeout,
    Walk,
    HitByPitch,
    /// <summary>ゴロ凡打（打席結果は InPlayOut。進塁は通常どおり下流が解く）。</summary>
    GroundOut,
    /// <summary>フライ凡打（打席結果は InPlayOut）。</summary>
    FlyOut,
    /// <summary>失策出塁（打席結果は ReachedOnError）。</summary>
    ReachedOnError,
    IntentionalWalk,

    // ── 稀プレーの発動を固定する（該当ゲートの確率を1.0にする＝抽選そのものは残す） ──
    WildPitch,
    DroppedThirdStrike,
    FieldersChoice,
    DoublePlay,
    DoubleSteal,
    /// <summary>
    /// 送りバントを必ず転がす（空振り・ファウル・小フライ・ボール球の見送りを0にし、転がしの成功率を上限へ）。
    /// バントの指示そのもの（<c>PitchBattingOverride.Bunt</c>）は別に出す＝これは「指示したバントが転がる」だけを固定する。
    /// 転がしの成功率は式の上限 0.98 で頭打ちなので、約2%は転がしそこねの凡打になる（撮影側で撮り直す）。
    /// 守備ビューのバント処理の絵（issue #1089 等）を、シードを回さずに撮るためのもの。
    /// </summary>
    BuntInPlay,
    /// <summary>
    /// スクイズのバントが転がり、守備が本塁へ投げて走者を刺す（本塁タッチアウト）。<see cref="BuntInPlay"/> と同じくバント
    /// 指示（<c>PitchBattingOverride.Squeeze</c>）は別に出す。送球先は必ず本塁に寄せ、本塁の勝負は走者が負ける側へ寄せる
    /// （issue #1841 の撮影用。残る約1%・転がしそこね・ウエストは撮影側で撮り直す）。
    /// </summary>
    SqueezeHomeOut,
    /// <summary>スクイズで守備が本塁へ投げるが、走者が間に合う（野選／内野安打で生還）。<see cref="SqueezeHomeOut"/> の裏（issue #1841）。</summary>
    SqueezeHomeSafe,
    /// <summary>
    /// 打席の初球を「野手が追ったがあと一歩届かなかったファウルフライ」にする（issue #1074 の撮影用）。
    /// 初球は必ず振り、実際の守備位置で届かない打球を決まった順で探して当てる（乱数を引かない）。打席は続く。
    /// </summary>
    ChasedFoulFly,
    /// <summary>打席の初球を「ポール際の大ファウル」にする（issue #1074 の撮影用。<see cref="ChasedFoulFly"/> と同じ作り）。</summary>
    BigFoul,
    /// <summary>打席の初球を「打者が叩きつけて足元に落ちるファウル」にする（issue #1074「足元で跳ねる」の撮影用）。</summary>
    GroundFoul,
    /// <summary>打席の初球を「バックネット方向へ高く上がるファウル」にする（issue #1074「画面端で跳ね返る」の撮影用）。</summary>
    HighFoul,
    /// <summary>打席の初球を「鋭いライナー性のファウル」にする（issue #1766 の撮影用。対決ビューで一瞬で画面の外へ出る当たり）。</summary>
    LinerFoul,
    /// <summary>打席の初球を「三塁線のすぐ外を抜けるゴロのファウル」にする（issue #3675 の撮影用）。</summary>
    LineFoulThird,
    /// <summary>打席の初球を「一塁線のすぐ外を抜けるゴロのファウル」にする（同上）。</summary>
    LineFoulFirst,
    /// <summary>三塁線のすぐ外、外野へのファウルフライ（issue #3675）。</summary>
    LineFoulFly,
    /// <summary>打席の初球を「低くまっすぐ後ろへ飛んで、バックネットに直接当たるファウル」にする（同上）。</summary>
    BackstopFoul,
    /// <summary>
    /// 打席の初球を「三遊間（三塁手と遊撃手の間）を抜けるゴロの安打」にする（issue #1591 の撮影用）。
    /// 実際の守備位置で内野を抜け、両側の内野手が追う球を決まった順で探して当てる（乱数を引かない）。
    /// </summary>
    ThroughInfieldLeft,
    /// <summary>打席の初球を「二遊間（二塁手と遊撃手の間）を抜けるゴロの安打」にする（<see cref="ThroughInfieldLeft"/> と同じ作り）。</summary>
    ThroughInfieldMiddle,
    /// <summary>打席の初球を「一二塁間を抜けるゴロの安打」にする（<see cref="ThroughInfieldLeft"/> と同じ作り）。</summary>
    ThroughInfieldRight,
    /// <summary>
    /// 打席の初球を「二塁手が捕って一塁へ投げるゴロ」にし、捕ってから投げるまでのもたつきを
    /// <see cref="ForcedOutcomes.SlowHandleJitterSeconds"/> に固定する（2026-11-26 送球へのステップの撮影用）。
    /// 打球は <see cref="ThroughInfieldLeft"/> と同じく決まった順で探す（乱数を引かない）。失策は起こさない。
    /// </summary>
    SlowHandleGrounder,
    /// <summary>
    /// <see cref="SlowHandleGrounder"/> のさらに長い版（もたつき <see cref="ForcedOutcomes.VerySlowHandleJitterSeconds"/>＝
    /// 守備の低い野手の上限に近い保持）。捕球の収録を流し切っても余る時間を横歩きで寄る絵の撮影用。
    /// </summary>
    VerySlowHandleGrounder,
    /// <summary>
    /// 打席の初球を「二塁手が捕って一塁へ投げたが逸れ、一塁手が拾い直して塁へ戻ってアウト」のゴロにする
    /// （issue #1735 の撮影用）。悪送球を必ず引き、逸れ幅を小さくして拾い直しが間に合う形に寄せる（打球は
    /// <see cref="SlowHandleGrounder"/> と同じく決まった順で探す・乱数を引かない）。間に合わなかった打席は失策になる＝撮り直す。
    /// </summary>
    RecoveredWildThrowGrounder,
    /// <summary>
    /// 打席の初球を「二塁手が捕って一塁へ投げた送球が大きく逸れ、拾い直しが間に合わず失策」のゴロにする（issue #2592 の撮影用）。
    /// <see cref="RecoveredWildThrowGrounder"/> の裏＝悪送球を必ず引き、逸れ幅を大きくして回収レースに負ける形に寄せる。
    /// 打球は <see cref="SlowHandleGrounder"/> と同じく決まった順で探す（乱数を引かない）。
    /// </summary>
    WildThrowFirstGrounder,
    /// <summary>
    /// 打席の初球を「内野手が通り道でノーバウンド捕球するライナーのアウト」にする（issue #1724 の撮影用）。
    /// 実際の守備位置でライナー捕球が成立する打球を決まった順で探して当てる（乱数を引かない）。
    /// </summary>
    InfieldLineOut,

    // ── 走塁（盗塁企図を強制したうえで成否を固定する） ──
    StealSuccess,
    StealCaught,

    // ── 守備（打球の物理はそのまま・捕球の失策だけを確定させる） ──
    /// <summary>
    /// 前に飛んだ打球の最初の捕球を失策（お手玉・落球）にする（issue #1247 の撮影用）。<see cref="ReachedOnError"/> は
    /// 打席結果だけを固定して打球を作らない＝守備ビューに場面が出ないので、こちらは打球の物理を通したうえで
    /// 捕球の失策確率だけを 1 に寄せる。失策が起きなかった打席（三振・四球・外野へ抜けた安打・本塁打等）では
    /// 次の打席へ予約を持ち越す。
    /// </summary>
    FieldingError,
    /// <summary>
    /// 前に飛んだ内野ゴロの最初の捕球をトンネル（股・グラブの下を抜かれて外野へ転がる失策）にする（issue #2285 の撮影用）。
    /// <see cref="FieldingError"/> と同じく打球の物理を通し、捕球の失策確率とトンネルの内訳を 1 に寄せる。
    /// トンネルにならなかった打席（三振・四球・外野へ抜けた安打・フライ等）では次の打席へ予約を持ち越す。
    /// </summary>
    TunnelError,
    /// <summary>
    /// 走者なしの内野ゴロの捕球ミスを、拾い直してアウトにする（issue #817 の絵・#2594 の撮影用）。打球の物理を通し、捕球の失策確率を 1・
    /// こぼれ幅を小さくする。拾い直してアウトにならなかった打席（失策・安打・フライ・走者あり等）では次の打席へ予約を持ち越す。
    /// </summary>
    InfieldFumbleRecoveredOut,
    /// <summary>
    /// 内野ゴロの正確な送球を一塁手が捕り損ねる失策（<c>FieldingErrorKind.Receive</c>・issue #810 の絵・#2594 の撮影用）。
    /// 捕球・送球の失策は切り、受け手の失策確率だけ 1 にする。Receive にならなかった打席は次へ持ち越す。
    /// </summary>
    FirstBaseReceiveError,
    /// <summary>送りバントを一塁線へ転がす（一塁手が処理する絵の撮影用・issue #2304）。方位30°・初速7.5m/s に固定する。</summary>
    BuntFirstBaseLine,
    /// <summary>送りバントを三塁線へ転がす（三塁手が処理する絵の撮影用・issue #2304）。<see cref="BuntFirstBaseLine"/> の三塁側。</summary>
    BuntThirdBaseLine,
    /// <summary>
    /// 送りバントで守備が必ず前の走者（二塁）を狙う（封殺の絵の撮影用・issue #2304）。投手前の強いバントに寄せ、狙う判断のしきい値を
    /// 全開にし、一塁走者に出遅れ（0.8秒）を足す。刺せるかは時間の勝負のまま（撮影側で撮り直す）。
    /// </summary>
    BuntForceOutAtSecond,
    /// <summary>
    /// 中前への単打（<see cref="ThroughInfieldMiddle"/> と同じ打球）で本塁へ投げた送球が必ず悪送球になる（issue #2327 の絵の撮影用）。
    /// 走者が勝っても負けても逸れ、拾い直しも間に合わない。走者を送るかどうかは試合の判定のまま。
    /// </summary>
    WildThrowHome,
    /// <summary>右前への単打（<see cref="ThroughInfieldRight"/> と同じ打球）で一塁走者を三塁へ送り、三塁への送球が必ず悪送球になる（issue #2327 の絵の撮影用）。</summary>
    WildThrowThird,
    /// <summary>
    /// 一塁走者のいる場面で遊撃手の正面の速いゴロ（6-4-3）を併殺にいき、二塁→一塁の転送が必ず
    /// 悪送球になる（issue #2327 A2 の絵の撮影用）。併殺を狙うかは試合の判定のまま。
    /// </summary>
    WildPivotDoublePlay,
    /// <summary>
    /// 送りバントで前の走者（二塁）を狙い、その封殺の送球が必ず悪送球になる（issue #2327 A4 の絵の撮影用）。<see cref="BuntForceOutAtSecond"/> と同じ打球・
    /// 狙い方に、封殺の送球の悪送球の確率を 1 に寄せる。
    /// </summary>
    WildBuntForce,
    /// <summary>
    /// 走者が投球と同時に走り（盗塁の企図。走者一塁なら二盗・走者二塁だけなら三盗）、打球は内野手が捕るライナー
    /// （<see cref="InfieldLineOut"/> と同じ打球）。飛び出した走者への戻し送球が必ず悪送球になり、走者は次の塁へ進む
    /// （issue #2327 A2/A3 の絵の撮影用・issue #2359）。
    /// </summary>
    WildReturnThrow,
    /// <summary>
    /// 二遊間を抜けるゴロの安打（<see cref="ThroughInfieldMiddle"/> と同じ打球）を、回収した外野手が必ず弾く（issue #2393 の絵の撮影用）。
    /// 拾い直すまでの遅れは <see cref="ForcedOutcomes.OutfieldFumbleSeconds"/> に固定＝足元へ落としてその場で掴み直す。
    /// </summary>
    OutfieldFumble,
    /// <summary><see cref="OutfieldFumble"/> の遅れが長い版（<see cref="ForcedOutcomes.LongOutfieldFumbleSeconds"/>）＝こぼれた球を追って拾う。</summary>
    LongOutfieldFumble,
    /// <summary>
    /// 一塁走者を二塁で封殺したあと、一塁へ投げるが打者が先に着く（issue #2431 の撮影用）。打球は <see cref="WildPivotDoublePlay"/> と同じ。
    /// 封殺だけの場面（併殺を狙うほどの見込みは無い）に寄せ、二塁での握り替えを長くして転送をわずかに遅らせる。
    /// 判定と絵は同じ秒を使う＝絵と判定はずれない。
    /// </summary>
    LateRelayToFirst,
    /// <summary>
    /// 走者が盗塁した球が暴投になる（issue #2421 の撮影用）。盗塁の企図と <see cref="WildPitch"/> を同じ球に重ねる。
    /// </summary>
    StealWildPitch,
    /// <summary>
    /// 打席の初球を「三塁手がボテボテのゴロへ突っ込んで捕り、走りながら一塁へ投げてアウト」にする（issue #3288 の撮影用）。
    /// 打球は決まった順で探す（乱数を引かない）。印 <c>FieldingPlay.RunningThrow</c> が付かなかった打席は撮り直す。
    /// </summary>
    RunningThrowThird,
    /// <summary><see cref="RunningThrowThird"/> の遊撃手版（issue #3288）。</summary>
    RunningThrowShort,
    /// <summary>打席の初球を「三塁手が止まりかけのゴロを素手でつかんで一塁へ投げてアウト」にする（issue #3291 の撮影用）。
    /// 探し方は <see cref="RunningThrowThird"/> と同じで、素手の印 <c>FieldingPlay.BareHand</c> が付く打球だけを選ぶ。</summary>
    BareHandThird,
    /// <summary><see cref="BareHandThird"/> の遊撃手版（issue #3291）。</summary>
    BareHandShort,
    /// <summary>死球で中度の怪我（足首の捻挫）をして続けられない（issue #3305 の撮影用）。</summary>
    HitByPitchInjury,
    /// <summary>死球で軽度の怪我（足首の打撲）をするが、試合に残る（issue #3305 の撮影用）。</summary>
    HitByPitchBruise,
    /// <summary>凡打で走った打者の足がつる（1回目＝試合に残る）。気温・回に関係なく起きる（issue #3305 の撮影用）。</summary>
    BatterCramp,
    /// <summary>凡打で走った打者の足が、この試合で2回目につって続けられない（issue #3305 の撮影用）。</summary>
    BatterCrampOut,
    /// <summary>
    /// 打席の初球を、二塁手か遊撃手がほとんど動かずに捕る高い内野フライにする（issue #3531 の撮影用）。
    /// 0・1アウトの一二塁か満塁なら、インフィールドフライが宣告される。打球は決まった順で探す（乱数を引かない）。
    /// </summary>
    InfieldFlyCaught,
    /// <summary><see cref="InfieldFlyCaught"/> の落とす版。二塁手と遊撃手などがお見合いして、間に落ちる。</summary>
    InfieldFlyDropped,
}

/// <summary>強制発動の分類と、打席結果への写像。</summary>
public static class ForcedOutcomes
{
    /// <summary>打席結果そのものを固定する種別か（投球ループをスキップする側）。</summary>
    public static bool FixesPlateAppearance(this ForcedOutcome f) => ToPlateAppearance(f) is not null;

    /// <summary>打席結果への写像（打席結果を固定しない種別は null）。</summary>
    public static PlateAppearanceResult? ToPlateAppearance(ForcedOutcome f) => f switch
    {
        ForcedOutcome.HomeRun => PlateAppearanceResult.HomeRun,
        ForcedOutcome.Triple => PlateAppearanceResult.Triple,
        ForcedOutcome.Double => PlateAppearanceResult.Double,
        ForcedOutcome.Single => PlateAppearanceResult.Single,
        ForcedOutcome.Strikeout => PlateAppearanceResult.Strikeout,
        ForcedOutcome.Walk => PlateAppearanceResult.Walk,
        ForcedOutcome.IntentionalWalk => PlateAppearanceResult.Walk,
        ForcedOutcome.HitByPitch or ForcedOutcome.HitByPitchInjury or ForcedOutcome.HitByPitchBruise => PlateAppearanceResult.HitByPitch,
        ForcedOutcome.GroundOut or ForcedOutcome.BatterCramp or ForcedOutcome.BatterCrampOut => PlateAppearanceResult.InPlayOut,
        ForcedOutcome.FlyOut => PlateAppearanceResult.InPlayOut,
        ForcedOutcome.ReachedOnError => PlateAppearanceResult.ReachedOnError,
        _ => null,
    };

    /// <summary>死球で必ずする怪我（しない種別は null）。</summary>
    public static InjuryDraw? InjuryOf(ForcedOutcome f) => f switch
    {
        ForcedOutcome.HitByPitchInjury => new InjuryDraw(InjuryType.Sprain, InjurySite.Ankle, InjurySeverity.Moderate, 0.8),
        ForcedOutcome.HitByPitchBruise => new InjuryDraw(InjuryType.Bruise, InjurySite.Ankle, InjurySeverity.Minor, 0.5),
        _ => null,
    };

    /// <summary>この打席で打者の足がつったとき、試合で何回目にするか（つらない種別は 0）。</summary>
    public static int CrampCountOf(ForcedOutcome f) => f switch
    {
        ForcedOutcome.BatterCramp => 1,
        ForcedOutcome.BatterCrampOut => 2,
        _ => 0,
    };

    /// <summary>
    /// 1打席ぶんの守備係数（<see cref="ForcedOutcome.FieldingError"/>・<see cref="ForcedOutcome.TunnelError"/>・<see cref="ForcedOutcome.OutfieldFumble"/>／<see cref="ForcedOutcome.LongOutfieldFumble"/>・
    /// <see cref="ForcedOutcome.InfieldFumbleRecoveredOut"/>・<see cref="ForcedOutcome.FirstBaseReceiveError"/> だけが変える。他は同一参照＝乱数順・結果は不変）。
    /// 何をどう寄せるかは各 case のコメントを見る。抽選自体は残るので乱数の消費順は変わらない。
    /// </summary>
    public static Match.Fielding.FieldingCoefficients ApplyFielding(
        Match.Fielding.FieldingCoefficients c, ForcedOutcome f) => f switch
    {
        // 捕球の失策確率を下限・上限とも 1 にし、トンネルの分岐を止め（お手玉に揃える）、こぼれ幅を広げる。
        // こぼれ幅を広げる＝拾い直して一塁に間に合う（記録はアウト・issue #817）ことを減らす。間に合ってしまった打席は次へ持ち越す
        ForcedOutcome.FieldingError => c with { ErrorBaseProb = 1.0, ErrorMinProb = 1.0, ErrorMaxProb = 1.0, FlyErrorBaseProb = 1.0, TunnelShareProb = 0.0, CatchFumbleScatterSigmaM = 4.0 },
        // 内野の捕球エラーを必ずトンネルにする。下限（ErrorMinProb）はフライの落球にも効くので触らず、ゴロの基準確率だけを
        // 上限へ張り付かせる＝フライは従来どおり捕る（ゴロが来るまで持ち越す）
        ForcedOutcome.TunnelError => c with { ErrorBaseProb = 100.0, ErrorMaxProb = 1.0, TunnelShareProb = 1.0, TunnelShareZeroLateralM = 0.0 },
        // 外野手の回収を必ずファンブルにし、遅れは平均を大きくして上限で頭打ちにする（抽選は残る）。打球の速さが残っていれば確率は1
        ForcedOutcome.OutfieldFumble or ForcedOutcome.LongOutfieldFumble => c with
        {
            ErrorBaseProb = 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 1.0, IrregularBounceProb = 0.0,
            OutfieldFumbleBaseProb = 1000.0, OutfieldFumbleDelayMeanSeconds = 1000.0,
            OutfieldFumbleDelayMaxFactor = (f == ForcedOutcome.OutfieldFumble ? OutfieldFumbleSeconds : LongOutfieldFumbleSeconds) / 1000.0,
        },
        ForcedOutcome.InfieldFumbleRecoveredOut => c with
        {
            ErrorBaseProb = 1.0, ErrorMinProb = 1.0, ErrorMaxProb = 1.0, FlyErrorBaseProb = 0.0, TunnelShareProb = 0.0, CatchFumbleScatterSigmaM = 0.3,
        },
        ForcedOutcome.InfieldFlyCaught => c with { ErrorMinProb = 0.0, FlyErrorBaseProb = 0.0, FlyMixupBaseProb = 0.0 },
        ForcedOutcome.InfieldFlyDropped => c with { FlyMixupBaseProb = 10.0, FlyMixupMaxProb = 1.0, FlyMixupInfieldMult = 1.0 },
        ForcedOutcome.FirstBaseReceiveError => c with
        {
            ErrorBaseProb = 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 1.0, FlyErrorBaseProb = 0.0, ThrowErrorBaseProb = 0.0, ReceiveErrorBaseProb = 1.0,
        },
        _ => c,
    };

    /// <summary><see cref="ForcedOutcome.OutfieldFumble"/>／<see cref="ForcedOutcome.LongOutfieldFumble"/> で弾いてから拾い直すまで[s]。</summary>
    public const double OutfieldFumbleSeconds = 0.8, LongOutfieldFumbleSeconds = 2.4;

    /// <summary><see cref="ForcedOutcome.SlowHandleGrounder"/> のもたつき[s]（守備50の握り替えと合わせて捕ってから約2.1秒で投げる）。</summary>
    public const double SlowHandleJitterSeconds = 1.3;
    /// <summary><see cref="ForcedOutcome.VerySlowHandleGrounder"/> のもたつき[s]（捕ってから約2.9秒で投げる）。</summary>
    public const double VerySlowHandleJitterSeconds = 2.1;

    /// <summary>
    /// <see cref="ForcedOutcome.SlowHandleGrounder"/> の1打席ぶんの守備係数。もたつきの平均を非常に大きくし、上限で
    /// <see cref="SlowHandleJitterSeconds"/> に頭打ちさせる（抽選は残る＝乱数の消費順は変わらない）。守備力の伸縮・
    /// お手玉の失策・捕球と送球の失策は切る（もたつきの長さだけを固定して、絵の確認に余計な分岐を入れない）。
    /// </summary>
    public static Match.Fielding.FieldingCoefficients ApplySlowHandle(
        Match.Fielding.FieldingCoefficients c, double jitterSeconds = SlowHandleJitterSeconds)
    {
        const double mean = 1000.0;
        return c with
        {
            InfieldHandleJitterMeanSeconds = mean,
            InfieldHandleJitterMaxFactor = jitterSeconds / mean,
            InfieldHandleJitterFieldingSlope = 0.0,
            BobbleErrorMinJitterSeconds = 0.0,
            ErrorBaseProb = 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 0.0,
            ThrowErrorBaseProb = 0.0,
            IrregularBounceProb = 0.0,
        };
    }

    /// <summary>
    /// <see cref="ForcedOutcome.RecoveredWildThrowGrounder"/> の1打席ぶんの守備係数。悪送球の確率を1へ寄せ（捕球の失策・
    /// イレギュラーは切る）、逸れ幅の標準偏差を小さくして一塁手の拾い直しが間に合う形にする。
    /// </summary>
    public static Match.Fielding.FieldingCoefficients ApplyRecoveredWildThrow(Match.Fielding.FieldingCoefficients c)
        => c with
        {
            ErrorBaseProb = 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 1.0,
            ThrowErrorBaseProb = 50.0,
            IrregularBounceProb = 0.0,
            WildThrowScatterSigmaM = 2.0,
        };

    /// <summary>
    /// <see cref="ForcedOutcome.WildThrowFirstGrounder"/> の1打席ぶんの守備係数。悪送球の確率を1へ寄せ（捕球の失策・イレギュラーは切る）、
    /// 逸れ幅を大きくして一塁手・バックアップの拾い直しが間に合わない失策にする（issue #2592）。
    /// </summary>
    public static Match.Fielding.FieldingCoefficients ApplyWildThrowFirst(Match.Fielding.FieldingCoefficients c)
        => c with
        {
            ErrorBaseProb = 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 1.0,
            ThrowErrorBaseProb = 50.0,
            IrregularBounceProb = 0.0,
            WildThrowScatterSigmaM = 12.0,
            RecoveryReactionSeconds = 30.0,   // 拾い直しは必ず間に合わない（逸れ幅の乱数に依らず失策にする）
        };

    /// <summary>盗塁企図そのものを起こす種別か（走者一塁・二塁空きが前提）。</summary>
    public static bool ForcesStealAttempt(this ForcedOutcome f)
        => f is ForcedOutcome.StealSuccess or ForcedOutcome.StealCaught or ForcedOutcome.DoubleSteal or ForcedOutcome.WildReturnThrow
            or ForcedOutcome.StealWildPitch;

    /// <summary>
    /// 稀プレーのゲート確率を1.0へ寄せた1打席ぶんの走塁係数を作る。抽選自体は残るので
    /// 乱数の消費順は「既定オンの状態」と同じになる（既定オフのゲートだけ消費が増える）。
    /// </summary>
    public static Match.Game.BaserunningCoefficients Apply(
        Match.Game.BaserunningCoefficients c, ForcedOutcome f) => f switch
    {
        // 暴投は着弾コースのゲート（CanBatteryMiss）と投手の制球の傾きでも絞られる＝確率1.0だけでは強制にならず
        // 最初の打席に暴投が出ない（撮影が空振りする）。コースのゲートを全開・制球の傾きを0にして最初の対象球で必ず出す。
        ForcedOutcome.WildPitch or ForcedOutcome.StealWildPitch => c with
        {
            WildPitchProb = 1.0, WildPitchControlSlope = 0.0, PassedBallProb = 0.0, BatteryMissLowY = 99.0,
        },
        ForcedOutcome.DroppedThirdStrike => c with { DropThirdStrikeReachProb = 1.0, DropThirdStrikeCatchingSlope = 0.0 },
        ForcedOutcome.FieldersChoice => c with { FieldersChoiceProb = 1.0, DoublePlayProb = 0.0 },
        ForcedOutcome.DoublePlay => c with { DoublePlayProb = 1.0, SpeedSlope = 0.0 },
        ForcedOutcome.DoubleSteal => c with { DoubleStealThirdBreakProb = 1.0 },
        ForcedOutcome.BuntInPlay => BuntInPlay(c),
        // 本塁へ投げる（threshold 超＝走者が間に合う見込みでも投げる）。勝負の側は到達バイアスを大きく振って固定する
        // （HomeSuccessBias は margin に足す秒＝負へ振れば走者が負け、正へ振れば勝つ。確率は 0.01/0.99 に張り付く）。
        ForcedOutcome.SqueezeHomeOut => BuntInPlay(c) with { SqueezeHomeThrowSafeThreshold = 2.0, SqueezeHomeSuccessBias = -50.0 },
        ForcedOutcome.SqueezeHomeSafe => BuntInPlay(c) with { SqueezeHomeThrowSafeThreshold = 2.0, SqueezeHomeSuccessBias = 50.0 },
        // 方位と強さを固定してラインぎわへ（issue #2304）。左右は一塁側の確率を 1／0 に張り付かせる。
        ForcedOutcome.BuntFirstBaseLine => BuntInPlay(c) with
        {
            BuntLaunchFirstBaseLineBase = 1.0, BuntLaunchLeftBatterFirstBaseLineBonus = 0.0,
            BuntLaunchBearingMinDeg = 30.0, BuntLaunchBearingMaxDeg = 30.0, BuntLaunchSpeedMinMps = 7.5, BuntLaunchSpeedMaxMps = 7.5,
        },
        ForcedOutcome.BuntThirdBaseLine => BuntInPlay(c) with
        {
            BuntLaunchFirstBaseLineBase = 0.0, BuntLaunchLeftBatterFirstBaseLineBonus = 0.0,
            BuntLaunchBearingMinDeg = 30.0, BuntLaunchBearingMaxDeg = 30.0, BuntLaunchSpeedMinMps = 7.5, BuntLaunchSpeedMaxMps = 7.5,
        },
        // 投手前の強いバント＋前の走者を必ず狙う（狙う判断のしきい値を全開）。刺せるかは時間の勝負（issue #2304）。
        ForcedOutcome.BuntForceOutAtSecond => BuntInPlay(c) with
        {
            BuntLaunchBearingMinDeg = 4.0, BuntLaunchBearingMaxDeg = 4.0, BuntLaunchSpeedMinMps = 10.0, BuntLaunchSpeedMaxMps = 10.0,
            BuntForceOutLeadRunnerSafeThreshold = 2.0,
            // 撮影の場面の一塁走者は足が速い（盗塁の検証用）＝そのままでは間に合わない。出遅れを足して封殺の絵を撮れるようにする
            // （判定と絵が同じ秒を使う＝絵と判定はずれない）。
            BuntForceR1StartDelaySeconds = 0.8,
        },
        ForcedOutcome.WildThrowHome => c with
        {
            RelayThrowErrorBaseProb = 1.0, WildThrowOnSafeHomeRaceProb = 1.0, WildThrowAccuracySlope = 0.0, WildThrowScatterSigmaM = 200.0,
        },
        ForcedOutcome.WildPivotDoublePlay => c with { DoublePlayPivotThrowErrorBaseProb = 1.0, WildThrowAccuracySlope = 0.0 },
        ForcedOutcome.LateRelayToFirst => c with
        {
            DoublePlayAttemptMinRelaySuccess = 2.0, DoublePlayForceOnlyMaxRunnerSuccess = 1.0, DoublePlayRelayMaxLateSeconds = 10.0,
            DoublePlayPivotTransferSeconds = 1.25, DoublePlayPivotThrowErrorBaseProb = 0.0,
        },
        ForcedOutcome.WildReturnThrow => c with { DoubledOffThrowErrorBaseProb = 1.0, WildThrowAccuracySlope = 0.0 },
        ForcedOutcome.WildBuntForce => Apply(c, ForcedOutcome.BuntForceOutAtSecond) with
        {
            BuntForceThrowErrorBaseProb = 1.0, WildThrowAccuracySlope = 0.0,
        },
        ForcedOutcome.WildThrowThird => c with
        {
            ThirdSuccessBias = 5.0, OutfieldThirdSuccessBias = 5.0, ThirdThrowErrorBaseProb = 1.0, WildThrowAccuracySlope = 0.0,
        },
        _ => c,
    };

    private static Match.Game.BaserunningCoefficients BuntInPlay(Match.Game.BaserunningCoefficients c) => c with
    {
        BuntTakeBase = 0.0, BuntTakeCap = 0.0,
        BuntMissShare = 0.0, BuntMissFloor = 0.0, BuntMissSkillSlope = 0.0,
        BuntMissVelocitySlope = 0.0, BuntMissStuffSlope = 0.0,
        BuntFoulShare = 0.0, BuntFoulFloor = 0.0, BuntFoulSkillSlope = 0.0,
        BuntPopShare = 0.0, BuntPopFloor = 0.0, BuntPopSkillSlope = 0.0,
        BuntPopVelocitySlope = 0.0, BuntPopStuffSlope = 0.0,
        // 転がしそこねをファウルに振り分けない（issue #1092）＝残る2%の転がしそこねは小フライのまま
        BuntMisrollFoulShare = 0.0,
        // 転がしの成功率（SuccessRate）は Clamp(…, 0.05, 0.98)。基準を上げて上限へ張り付かせる
        BuntBase = 1.0,
    };

    /// <summary>
    /// enum 名（大文字小文字を無視）から解釈する。未知なら false（例外を投げない）。
    /// 綴りは enum 名の1つだけ（<c>WildPitch</c>。<c>wild_pitch</c> や数値は通さない）＝CLI・Unity・DebugBridge・シナリオYAMLで同じ。
    /// </summary>
    public static bool TryParse(string? name, out ForcedOutcome outcome)
    {
        outcome = ForcedOutcome.None;
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var n in System.Enum.GetNames(typeof(ForcedOutcome)))
        {
            if (!string.Equals(n, name, System.StringComparison.OrdinalIgnoreCase)) continue;
            outcome = (ForcedOutcome)System.Enum.Parse(typeof(ForcedOutcome), n);
            return true;
        }
        return false;
    }
}
