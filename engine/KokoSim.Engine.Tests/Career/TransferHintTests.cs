using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>転任判定の前の匂わせ（issue #1606・設計書04 §1.3）。会話を出す年と信頼度の段の出し分け。</summary>
public sealed class TransferHintTests
{
    private static readonly CareerCoefficients C = new();

    private static Manager Teacher(double trust, int yearsAtSchool = -1) => new()
    {
        Status = ManagerStatus.Teacher, Trust = trust,
        YearsAtSchool = yearsAtSchool < 0 ? C.MinTenureYears - 1 : yearsAtSchool,   // 既定＝最初の抽選がある年
        KoshienAppearances = 0, Fame = 10,
    };

    [Fact]
    public void TierFor_OnlyInYearsWhereTheDrawHappens()
    {
        // 赴任N年目の2月の YearsAtSchool は N-1。最低在任年数の最後の年（5年目）の年度末から抽選がある。
        for (var years = 0; years < C.MinTenureYears + 3; years++)
            Assert.Equal(years + 1 >= C.MinTenureYears, TransferHint.TierFor(Teacher(60, years), C) != null);
    }

    [Fact]
    public void TierFor_DefaultMinTenureIsFiveYears_FirstDrawAtEndOfFifthYear()
    {
        Assert.Equal(5, C.MinTenureYears);
        Assert.Null(TransferHint.TierFor(Teacher(0, 3), C));      // 4年目の年度末まで抽選なし
        Assert.NotNull(TransferHint.TierFor(Teacher(0, 4), C));   // 5年目の年度末から抽選あり
    }

    [Fact]
    public void TierFor_AgreesWithEvaluate_AboutWhetherTheDrawHappens()
    {
        // 総括（YearsAtSchool++）の後の Evaluate が抽選に入る年と、匂わせを出す年が一致する。
        // Trust=0・乱数0.99なら抽選に入れば必ず強制転任＝ForcedTransfer かどうかが「抽選があったか」。
        var nation = NationGenerator.Generate(new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(2026));
        for (var years = 0; years < 6; years++)
        {
            var hint = TransferHint.TierFor(Teacher(0, years), C) != null;

            var afterSummary = Teacher(0, years);
            afterSummary.YearsAtSchool++;   // 総括で在任が1つ進む
            var result = ManagerTransferModel.Evaluate(afterSummary, 13, nation, new FixedDoubleRandom(0.99), C);
            Assert.Equal(result.Kind == TransferEventKind.ForcedTransfer, hint);
        }
    }

    private sealed class FixedDoubleRandom(double value) : IRandomSource
    {
        private readonly IRandomSource _inner = new Xoshiro256Random(1);
        public ulong NextUInt64() => _inner.NextUInt64();
        public double NextDouble() => value;
        public int NextInt(int minInclusive, int maxExclusive) => _inner.NextInt(minInclusive, maxExclusive);
        public double NextGaussian(double mean = 0.0, double stdDev = 1.0) => _inner.NextGaussian(mean, stdDev);
        public IRandomSource Fork(ulong streamId) => _inner.Fork(streamId);
    }

    [Fact]
    public void TierFor_FreeAgentNeverGetsTheTalk()
    {
        var m = Teacher(50);
        m.Status = ManagerStatus.Free;
        Assert.Null(TransferHint.TierFor(m, C));
    }

    [Fact]
    public void TierFor_TeacherWhoQualifiesForFreeAgency_HasNoDraw_SoNoTalk()
    {
        var byKoshien = Teacher(50);
        byKoshien.KoshienAppearances = C.FreeKoshienThreshold;
        Assert.Null(TransferHint.TierFor(byKoshien, C));

        var byFame = Teacher(50);
        byFame.Fame = C.FreeFameThreshold;
        Assert.Null(TransferHint.TierFor(byFame, C));
    }

    [Theory]
    [InlineData(20, TransferHintTier.Low)]
    [InlineData(49.9, TransferHintTier.Low)]
    [InlineData(50, TransferHintTier.Mid)]     // 中点−傾き
    [InlineData(60, TransferHintTier.Mid)]     // 中点
    [InlineData(69.9, TransferHintTier.Mid)]
    [InlineData(70, TransferHintTier.High)]    // 中点＋傾き
    [InlineData(95, TransferHintTier.High)]
    public void TierFor_SplitsTrustAroundTheRetainMidpoint(double trust, TransferHintTier expected)
    {
        Assert.Equal(expected, TransferHint.TierFor(Teacher(trust), C));
    }

    [Fact]
    public void TierFor_FollowsTheRetainCoefficients()
    {
        var c = new CareerCoefficients { RetainTrustThreshold = 40, RetainTrustSpread = 5 };
        Assert.Equal(TransferHintTier.High, TransferHint.TierFor(Teacher(45), c));
        Assert.Equal(TransferHintTier.Mid, TransferHint.TierFor(Teacher(40), c));
        Assert.Equal(TransferHintTier.Low, TransferHint.TierFor(Teacher(34), c));
    }

    /// <summary>就任の誘いを断って教員のままでいる監督には、また転任の抽選があるので、前触れの会話も出る（issue #3630）。</summary>
    [Fact]
    public void TierFor_ComesBack_AfterDecliningAnInvitation()
    {
        var m = Teacher(63);
        m.KoshienAppearances = C.FreeKoshienThreshold;
        Assert.Null(TransferHint.TierFor(m, C));
        m.FreeInviteDeclined = true;
        Assert.Equal(TransferHintTier.Mid, TransferHint.TierFor(m, C));
    }

    [Fact]
    public void TierFor_DoesNotTouchTheManager()
    {
        var m = Teacher(63);
        TransferHint.TierFor(m, C);
        Assert.Equal(63, m.Trust);
        Assert.Equal(C.MinTenureYears - 1, m.YearsAtSchool);
    }
}
