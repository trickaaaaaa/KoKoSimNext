using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// issue #2984: 1球の中で盗塁の巻き戻し・後逸・振り逃げ・挟殺・憤死のどれが起きてよいかを、塁・アウト・球の種別の組み合わせの表で固定する。
/// 判定は <see cref="PitchPlayRules"/> の純関数だけ＝ここで表を変えずに通れば、PlayHalfSteps 側の挙動も変わらない。
/// </summary>
public sealed class PitchPlayRulesTests
{
    const PitchKind B = PitchKind.Ball, CS = PitchKind.CalledStrike, SS = PitchKind.SwingingStrike,
        F = PitchKind.Foul, IP = PitchKind.InPlay, HBP = PitchKind.HitByPitch;

    static PitchPlayFacts Facts(PitchKind kind, bool endsPa, bool first = false, int outs = 0, int? outsNow = null,
        int runners = 1, bool steal = false, bool stealSafe = false, bool stealStood = false, bool outEndsHalf = false,
        bool putOut = false, bool pitchout = false, bool loggedPitchout = false)
        => new()
        {
            FirstOccupiedAtPitch = first, OutsAtPitch = outs, OutsNow = outsNow ?? outs, RunnersNow = runners,
            Kind = kind, EndsPlateAppearance = endsPa, Pitchout = pitchout, LoggedPitchout = loggedPitchout,
            StealAttempted = steal, StealSuccess = stealSafe, StealStood = stealStood,
            RunnerOutEndsHalf = outEndsHalf, RunnerPutOut = putOut,
        };

    // 盗塁の取り消し: 種別 × 打席の決着 × 投球時のアウト × 一塁 × 成否 × 3アウト目の盗塁死。
    [Theory]
    // ファウル・打球・死球はボールデッド／打球優先
    [InlineData(F, false, true, 0, true, false, true)]
    [InlineData(IP, true, true, 0, true, false, true)]
    [InlineData(HBP, true, true, 0, true, false, true)]
    // 途中のボール・空振りは盗塁が残る
    [InlineData(B, false, true, 0, true, false, false)]
    [InlineData(SS, false, true, 0, false, false, false)]
    // 3アウト目の盗塁死で打席が決着した球（三振・四球）は打席が先（#779）
    [InlineData(SS, true, true, 2, false, true, true)]
    [InlineData(B, true, true, 2, false, true, true)]
    // 3アウト目の盗塁死でも打席が続く球は盗塁死が残る
    [InlineData(B, false, true, 2, false, true, false)]
    // 2アウトからの三振は盗塁の成功も無かったことに（#2953）
    [InlineData(CS, true, true, 2, true, false, true)]
    [InlineData(SS, true, false, 2, true, false, true)]
    // 1アウトの三振は盗塁が残る
    [InlineData(SS, true, true, 1, true, false, false)]
    [InlineData(SS, true, true, 1, false, false, false)]
    // 四球の球での一塁走者の盗塁死は安全進塁権で取り消し（#1206）。一塁が空き（三盗）なら残る
    [InlineData(B, true, true, 0, false, false, true)]
    [InlineData(B, true, false, 0, false, false, false)]
    // 四球の球の盗塁成功は残る
    [InlineData(B, true, true, 0, true, false, false)]
    public void StealVoided_Table(PitchKind kind, bool endsPa, bool first, int outs, bool safe, bool outEndsHalf, bool expected)
    {
        Assert.Equal(expected, PitchPlayRules.StealVoided(
            Facts(kind, endsPa, first, outs, steal: true, stealSafe: safe, outEndsHalf: outEndsHalf)));
        // 盗塁していない球は取り消すものが無い
        Assert.False(PitchPlayRules.StealVoided(Facts(kind, endsPa, first, outs, stealSafe: safe, outEndsHalf: outEndsHalf)));
    }

    [Theory]
    [InlineData(B, 1, false, false, true)]
    [InlineData(CS, 1, false, false, true)]
    [InlineData(SS, 1, false, false, true)]
    // 打者が触れた球・死球は捕手まで届かない
    [InlineData(F, 1, false, false, false)]
    [InlineData(IP, 1, false, false, false)]
    [InlineData(HBP, 1, false, false, false)]
    // 走者なしは引かない。盗塁が残っていれば（塁が空いていても）引く
    [InlineData(B, 0, false, false, false)]
    [InlineData(B, 0, true, false, true)]
    // ピッチアウトは捕手が構えた球（#986）
    [InlineData(B, 1, false, true, false)]
    public void RollsBatteryMiss_Table(PitchKind kind, int runners, bool stealStood, bool pitchout, bool expected)
        => Assert.Equal(expected, PitchPlayRules.RollsBatteryMiss(
            Facts(kind, false, runners: runners, stealStood: stealStood, pitchout: pitchout)));

    // 振り逃げの判定へ回る第3ストライク: 投球時の一塁 × アウト。
    [Theory]
    [InlineData(SS, true, false, 0, true)]
    [InlineData(CS, true, false, 1, true)]
    [InlineData(SS, true, true, 2, true)]     // 2アウトは一塁が埋まっていても
    [InlineData(SS, true, true, 1, false)]    // 一塁が埋まって2アウト未満は打者アウト＝暴投側
    [InlineData(SS, false, false, 0, false)]  // 途中の空振り
    [InlineData(B, true, false, 0, false)]    // 四球
    [InlineData(F, true, false, 0, false)]    // バントのファウルで三振（#2955）
    public void DroppedThirdStrikeDecides_Table(PitchKind kind, bool endsPa, bool first, int outs, bool expected)
        => Assert.Equal(expected, PitchPlayRules.DroppedThirdStrikeDecides(Facts(kind, endsPa, first, outs)));

    [Theory]
    [InlineData(SS, false, false, 0, false, false, true, true)]
    [InlineData(SS, false, false, 0, false, false, false, false)]  // 捕れるコース（#525）
    [InlineData(SS, false, false, 0, true, false, true, false)]    // 走者をアウトにした送球の球（#2469）
    [InlineData(B, false, false, 0, false, true, true, false)]     // 外したスクイズの球（#2951）
    [InlineData(SS, true, false, 0, false, false, true, false)]    // 振り逃げへ回る第3ストライク（#1206）
    [InlineData(SS, true, true, 0, false, false, true, true)]      // 一塁が埋まった三振は暴投で走者が進む
    [InlineData(SS, true, true, 2, false, false, true, false)]     // 2アウトの三振は振り逃げ側
    public void BatteryMissStands_Table(PitchKind kind, bool endsPa, bool first, int outs, bool putOut, bool loggedPitchout,
        bool missable, bool expected)
        => Assert.Equal(expected, PitchPlayRules.BatteryMissStands(
            Facts(kind, endsPa, first, outs, putOut: putOut, loggedPitchout: loggedPitchout), missable));

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)]
    [InlineData(false, 0, false)]
    public void FirstBlockedForStrikeout_Table(bool first, int outs, bool expected)
        => Assert.Equal(expected, PitchPlayRules.FirstBlockedForStrikeout(Facts(SS, true, first, outs)));

    // エンドランの憤死の勝負: いまのアウト × 打席の決着（2アウトの空振り三振は三振が3アウト目・#779）。
    [Theory]
    [InlineData(SS, false, 0, true)]
    [InlineData(SS, true, 1, true)]
    [InlineData(SS, false, 2, true)]
    [InlineData(SS, true, 2, false)]
    [InlineData(CS, false, 0, false)]
    [InlineData(F, false, 0, false)]
    public void HitAndRunCaughtContest_Table(PitchKind kind, bool endsPa, int outsNow, bool expected)
        => Assert.Equal(expected, PitchPlayRules.HitAndRunCaughtContest(Facts(kind, endsPa, outsNow: outsNow)));

    // スクイズの挟殺: いまのアウト（同じ球の盗塁死・憤死を足した後）× 打席の決着。
    [Theory]
    [InlineData(SS, false, 0, true)]
    [InlineData(SS, false, 2, true)]
    [InlineData(SS, true, 1, true)]
    [InlineData(SS, true, 2, false)]   // 2アウトからの三振は三振が3アウト目
    [InlineData(B, false, 3, false)]   // 同じ球の盗塁死が3アウト目（#2954）
    public void SqueezeRundownAllowed_Table(PitchKind kind, bool endsPa, int outsNow, bool expected)
        => Assert.Equal(expected, PitchPlayRules.SqueezeRundownAllowed(Facts(kind, endsPa, outsNow: outsNow)));

    [Theory]
    [InlineData(true, false, 0, false, false, true)]
    [InlineData(true, true, 2, false, false, true)]
    [InlineData(true, true, 1, false, false, false)]   // いま一塁が埋まって2アウト未満
    [InlineData(true, false, 1, true, false, false)]   // 投球の時点で一塁が埋まっていた（盗塁で空いた・#2421）
    [InlineData(true, false, 0, false, true, false)]   // 最後の球で後逸が起きた（#1206）
    [InlineData(false, false, 0, false, false, false)] // 三振でない
    public void RollsDroppedThirdStrike_Table(bool strikeout, bool firstNow, int outsNow, bool blocked, bool missEnded, bool expected)
        => Assert.Equal(expected, PitchPlayRules.RollsDroppedThirdStrike(strikeout, firstNow, outsNow, blocked, missEnded));

    [Theory]
    [InlineData(SS, true, true)]
    [InlineData(CS, true, true)]
    [InlineData(SS, false, false)]
    [InlineData(F, true, false)]   // バントのファウルで三振（#2955）
    public void DroppedThirdStrikeStands_Table(PitchKind kind, bool missable, bool expected)
        => Assert.Equal(expected, PitchPlayRules.DroppedThirdStrikeStands(kind, missable));

    [Fact]
    public void DroppedThirdStrikeStands_NoPitch_IsFalse()
        => Assert.False(PitchPlayRules.DroppedThirdStrikeStands(null, true));

    // 暴投・捕逸の確率の式は1つ（issue #2984）: 制球・捕球の効きで下がり、0〜1に収まる。
    [Fact]
    public void BatteryMissProbabilities_FollowsControlAndCatching()
    {
        var c = new BaserunningCoefficients { WildPitchProb = 0.01, WildPitchControlSlope = 0.0002, PassedBallProb = 0.005, PassedBallCatchingSlope = 0.0002 };
        var (wp, pb) = BaserunningModel.BatteryMissProbabilities(c, 50, 50);
        Assert.Equal(0.01, wp, 12);
        Assert.Equal(0.005, pb, 12);
        var (wpHi, pbHi) = BaserunningModel.BatteryMissProbabilities(c, 80, 60);
        Assert.Equal(0.01 - 30 * 0.0002, wpHi, 12);
        Assert.Equal(0.005 - 10 * 0.0002, pbHi, 12);
        var (wpMax, pbMax) = BaserunningModel.BatteryMissProbabilities(c, 120, 90);   // 下限0で止まる
        Assert.Equal(0.0, wpMax);
        Assert.Equal(0.0, pbMax);
        var (wpLow, _) = BaserunningModel.BatteryMissProbabilities(c, -5000, 50);    // 上限1で止まる
        Assert.Equal(1.0, wpLow);
    }
}
