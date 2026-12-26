using KokoSim.Engine.Match.AtBat;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 1球の事実（issue #2984）: 1球の中で盗塁・憤死・挟殺・後逸・振り逃げ・打席の決着のどれが両立するかを決めるのに要る値だけをまとめる。
/// 投球の時点の塁とアウト（<see cref="FirstOccupiedAtPitch"/>・<see cref="OutsAtPitch"/>）と、その球を投げ終えた後に
/// 判明した事実（球の種別・打席の終わり方・盗塁の成否・走者のアウト）を持つ。判定は <see cref="PitchPlayRules"/> がこの値だけを読む。
/// 値の写しだけ＝乱数は一切持たない。
/// </summary>
internal readonly record struct PitchPlayFacts
{
    /// <summary>投球の時点で一塁に走者がいたか（盗塁・エンドラン・スクイズで動く前）。</summary>
    public bool FirstOccupiedAtPitch { get; init; }
    /// <summary>投球の時点のアウト数（この球の盗塁死・憤死を足す前）。</summary>
    public int OutsAtPitch { get; init; }
    /// <summary>いまのアウト数（この球の盗塁死・憤死・挟殺を足した後）。</summary>
    public int OutsNow { get; init; }
    /// <summary>いま塁上にいる走者の数。</summary>
    public int RunnersNow { get; init; }
    /// <summary>この球の種別（最後に投げた球。1球も投げていなければ null）。</summary>
    public PitchKind? Kind { get; init; }
    /// <summary>この球で打席が終わったか（三振・四球・死球・打球）。</summary>
    public bool EndsPlateAppearance { get; init; }
    /// <summary>この球はピッチアウト（ウエスト）として投げたか。</summary>
    public bool Pitchout { get; init; }
    /// <summary>投球記録上、外したスクイズの球（ウエスト）だったか（<see cref="PitchRecord.Pitchout"/>）。</summary>
    public bool LoggedPitchout { get; init; }
    /// <summary>この球の前に盗塁（重盗を含む）を試みたか。</summary>
    public bool StealAttempted { get; init; }
    /// <summary>盗塁の先頭の走者が生きたか。</summary>
    public bool StealSuccess { get; init; }
    /// <summary>盗塁の結果がこの球で取り消されずに残ったか（<see cref="PitchPlayRules.StealVoided"/> の後で決まる）。</summary>
    public bool StealStood { get; init; }
    /// <summary>盗塁死・エンドランの憤死で3アウト目になったか。</summary>
    public bool RunnerOutEndsHalf { get; init; }
    /// <summary>エンドランの憤死・スクイズの挟殺で走者がアウトになった球か（捕手が送球した球）。</summary>
    public bool RunnerPutOut { get; init; }
}

/// <summary>
/// 1球の中で起きてよいことの判定（issue #2984）。<see cref="PitchPlayFacts"/> だけを読む純関数で、乱数を引かない。
/// 呼び出し側は乱数を引く順と回数を変えずに、ここで「起きてよいか」だけを決める。
/// 組み合わせの表のテストは PitchPlayRulesTests。
/// </summary>
internal static class PitchPlayRules
{
    static bool IsStrike(PitchKind? k) => k is PitchKind.CalledStrike or PitchKind.SwingingStrike;

    /// <summary>
    /// 盗塁の取り消し（issue #626・#779・#1206・#2429・#2953）: 投げた球が盗塁の成立しない球だったか。
    /// ファウル（ボールデッド）・打球（打球優先）・死球（ボールデッド）／3アウト目の盗塁死で打席が決着した球／
    /// 2アウトからの三振（三振が3アウト目）／四球の球での一塁走者の盗塁死（安全進塁権）。
    /// 一塁が空いた単独の三盗死は四球でも残る（issue #3064）。
    /// </summary>
    public static bool StealVoided(in PitchPlayFacts f)
        => f.StealAttempted
           && (f.Kind is PitchKind.Foul or PitchKind.InPlay or PitchKind.HitByPitch
               // 3アウト目の盗塁死は、打席が三振で終わった球と、一塁が埋まっていて走者に安全進塁権が付く四球で取り消す。
               // 一塁が空いたままの四球（二塁走者の三盗死など）は進塁権が無い＝盗塁死が立って3アウト（issue #3064・規則 5.05(b)(1)）。
               || (f.RunnerOutEndsHalf && f.EndsPlateAppearance && (IsStrike(f.Kind) || f.FirstOccupiedAtPitch))
               || (f.OutsAtPitch == 2 && f.EndsPlateAppearance && IsStrike(f.Kind))
               || (!f.StealSuccess && f.FirstOccupiedAtPitch && f.EndsPlateAppearance && f.Kind == PitchKind.Ball));

    /// <summary>
    /// 後逸の抽選を引く球か（design-14 P2-8・issue #986）: 走者がいる（または盗塁が残った）・ピッチアウトでない・
    /// 捕手まで届いた球（ボール・見逃し・空振り）。確率が両方0の扱いは呼び出し側（係数）で見る。
    /// </summary>
    public static bool RollsBatteryMiss(in PitchPlayFacts f)
        => !(f.RunnersNow == 0 && !f.StealStood)
           && !f.Pitchout
           && f.Kind is PitchKind.Ball or PitchKind.CalledStrike or PitchKind.SwingingStrike;

    /// <summary>
    /// 打者が振り逃げで走れる第3ストライクか（issue #1206・#2421・#2469）。投球の時点の一塁・アウトで見る
    /// （盗塁・エンドラン・スクイズで空いた一塁へ打者は走れない）。この球の捕り損ねは振り逃げの判定が引き受ける。
    /// </summary>
    public static bool DroppedThirdStrikeDecides(in PitchPlayFacts f)
        => f.EndsPlateAppearance && IsStrike(f.Kind) && (!f.FirstOccupiedAtPitch || f.OutsAtPitch == 2);

    /// <summary>
    /// 後逸が成立するか（抽選に当たった後）: 外したスクイズの球でない（issue #2951）・捕り損ねうるコース（issue #525）・
    /// 振り逃げの判定へ回る第3ストライクでない（issue #1206）・走者をアウトにした送球の球でない（issue #2469）。
    /// </summary>
    public static bool BatteryMissStands(in PitchPlayFacts f, bool missableLocation)
        => !f.LoggedPitchout && missableLocation && !DroppedThirdStrikeDecides(f) && !f.RunnerPutOut;

    /// <summary>
    /// 投球の時点で一塁が埋まっていて2アウト未満だったか（規則 5.05(a)(2)・issue #2469）。
    /// 走者が盗塁・エンドラン・スクイズで動いても、三振の打者はアウト＝振り逃げできない。
    /// </summary>
    public static bool FirstBlockedForStrikeout(in PitchPlayFacts f)
        => f.FirstOccupiedAtPitch && f.OutsAtPitch < 2;

    /// <summary>
    /// エンドランの空振りで走者の憤死の勝負が起きるか（設計書09 §1・issue #779）。2アウトからの空振り三振は三振が3アウト目。
    /// 一塁走者がいること・エンドランであることは呼び出し側で見る。
    /// </summary>
    public static bool HitAndRunCaughtContest(in PitchPlayFacts f)
        => f.Kind == PitchKind.SwingingStrike && !(f.OutsNow >= 2 && f.EndsPlateAppearance);

    /// <summary>
    /// スクイズ不成立で飛び出した三塁走者の挟殺が起きるか（issue #1061・#2954）。同じ球の盗塁死・憤死で3アウトなら起きない。
    /// 2アウトからの三振の球は三振が3アウト目。
    /// </summary>
    public static bool SqueezeRundownAllowed(in PitchPlayFacts f)
        => f.OutsNow < 3 && !(f.OutsNow >= 2 && f.EndsPlateAppearance);

    /// <summary>
    /// 打席の終わった後の振り逃げの抽選を引くか（design-14 P1-2）: 三振で、いま一塁が空き or 2アウト、
    /// 投球の時点でも一塁が塞がっていなかった（<see cref="FirstBlockedForStrikeout"/>）、最後の球で後逸が起きていない（issue #1206）。
    /// </summary>
    public static bool RollsDroppedThirdStrike(
        bool strikeout, bool firstOccupiedNow, int outsNow, bool firstBlockedAtLastPitch, bool batteryMissEndedPa)
        => strikeout && (!firstOccupiedNow || outsNow == 2) && !firstBlockedAtLastPitch && !batteryMissEndedPa;

    /// <summary>
    /// 振り逃げが成立するか（抽選に当たった後）: 最後の球が見逃し・空振りのストライク（バントのファウルはボールデッド・issue #2955）で、
    /// 捕り損ねうるコース（issue #525）。
    /// </summary>
    public static bool DroppedThirdStrikeStands(PitchKind? lastKind, bool missableLocation)
        => IsStrike(lastKind) && missableLocation;
}
