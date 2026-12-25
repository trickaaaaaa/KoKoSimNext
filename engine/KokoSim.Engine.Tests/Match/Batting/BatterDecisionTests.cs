using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 打者判断（設計書15 Phase E-3）の物理妥当性テスト。誘発変化合成量がゾーン内外で対称（符号反転のみ）に
/// 効くこと、ゾーン外の釣られ確率がゾーンからの距離に対して単調減少のままであることを固定する。
/// </summary>
public sealed class BatterDecisionTests
{
    // 初球・序盤カウントの係数は恒等にそろえる（カウントを渡さない既存テストの前提＝strikes/balls 既定 0-0 を保つ。issue #683）
    private static readonly BattingCoefficients Coeff = new() { FirstPitchSwingFactor = 1.0, EarlyCountSwingFactor = 1.0 };
    private static readonly BatterAttributes Batter = BatterAttributes.LeagueAverage;

    [Fact]
    public void SwingProbability_BreakMagnitude_IsSymmetricAcrossZoneBoundary()
    {
        // ゾーン内−／ゾーン外+が同一係数で効くことを固定（ユーザー承認: 対称性を崩す非対称化はしない）。
        // ゾーン外側は distanceOutsideM=0（境界上）に固定し、距離減衰項を切り離して係数の対称性だけを見る。
        const double breakMagnitude = 0.4;

        var baseInZone = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, Coeff);
        var withBreakInZone = BatterDecision.SwingProbability(true, 0.0, breakMagnitude, Batter, Coeff);

        var baseOutOfZone = BatterDecision.SwingProbability(false, 0.0, 0.0, Batter, Coeff);
        var withBreakOutOfZone = BatterDecision.SwingProbability(false, 0.0, breakMagnitude, Batter, Coeff);

        var deltaInZone = withBreakInZone - baseInZone;
        var deltaOutOfZone = withBreakOutOfZone - baseOutOfZone;

        Assert.True(deltaInZone < 0, "ゾーン内は変化量が大きいほど見送り方向（スイング率低下）のはず");
        Assert.True(deltaOutOfZone > 0, "ゾーン外は変化量が大きいほど釣られる方向（スイング率上昇）のはず");
        Assert.Equal(-deltaInZone, deltaOutOfZone, 9); // 同一係数・符号反転のみ
    }

    [Fact]
    public void SwingProbability_ChaseAtMaxBreak_StillDecaysMonotonically_WithDistanceFromZone()
    {
        // 大外れの球が変化量だけで釣れる不自然を防ぐガード（ユーザー指定の物理妥当性テスト）。
        const double maxBreakMagnitude = 1.0; // 現実的なレンジの上限相当

        // 下限クランプ(0.02)へ張り付く領域では等しくなり得るため非増加（単調非増加）で判定する。
        // クランプ前の領域（0.0〜0.3）では厳密な減少も別途確認する。
        var distances = new[] { 0.0, 0.1, 0.2, 0.3, 0.5, 0.8, 1.2 };
        double? previous = null;
        foreach (var d in distances)
        {
            var p = BatterDecision.SwingProbability(false, d, maxBreakMagnitude, Batter, Coeff);
            if (previous is not null)
            {
                Assert.True(p <= previous, $"distance={d}: チェイス確率 {p} は直前の距離({previous})以下でなければならない");
            }
            previous = p;
        }

        var pNear = BatterDecision.SwingProbability(false, 0.0, maxBreakMagnitude, Batter, Coeff);
        var pFar = BatterDecision.SwingProbability(false, 0.3, maxBreakMagnitude, Batter, Coeff);
        Assert.True(pFar < pNear, "クランプ前の領域では距離が離れるほど厳密に低くなるはず");
    }

    [Fact]
    public void SwingProbability_ChaseIncreasesWithBreakMagnitude_AtFixedDistance()
    {
        var magnitudes = new[] { 0.0, 0.1, 0.2, 0.3, 0.5 };
        double? previous = null;
        foreach (var m in magnitudes)
        {
            var p = BatterDecision.SwingProbability(false, 0.1, m, Batter, Coeff);
            if (previous is not null)
            {
                Assert.True(p > previous, $"magnitude={m}: チェイス確率 {p} は直前の変化量({previous})より高くなければならない");
            }
            previous = p;
        }
    }

    [Fact]
    public void SwingProbability_InZone_DistanceHasNoEffect()
    {
        // ゾーン内は常に distanceOutsideM=0 が渡される想定だが、仮に非0が渡っても効かないことを固定
        // （距離減衰はゾーン外専用のガードであり、ゾーン内の見誤り確率には無関係）。
        var atZero = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, Coeff);
        var atNonZero = BatterDecision.SwingProbability(true, 0.5, 0.3, Batter, Coeff);

        Assert.Equal(atZero, atNonZero, 9);
    }

    [Fact]
    public void SwingProbability_InZone_DecreasesLinearlyWithEdgeProximity()
    {
        // 「隅のいい球は見逃されやすい」（issue #403）: 縁への近さに対して線形に p_swing が下がる。
        var center = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, Coeff, zoneEdgeProximity: 0.0);
        var half = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, Coeff, zoneEdgeProximity: 0.5);
        var edge = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, Coeff, zoneEdgeProximity: 1.0);

        Assert.True(edge < half && half < center, "縁に近いほどスイング率が下がるはず");
        Assert.Equal(Coeff.ZoneEdgeSwingPenalty, center - edge, 9);          // 縁上で係数ぶんちょうど見送る
        Assert.Equal(Coeff.ZoneEdgeSwingPenalty * 0.5, center - half, 9);    // 線形
    }

    [Fact]
    public void SwingProbability_EdgeProximityDefault_IsIdentity()
    {
        // 既定 0.0（＝中心）は、縁の減衰を0にした係数束で縁（1.0）を渡したときと同じ（issue #2684）。
        var withoutArg = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, Coeff);
        var noPenalty = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, Coeff with { ZoneEdgeSwingPenalty = 0.0 }, zoneEdgeProximity: 1.0);

        Assert.Equal(withoutArg, noPenalty, 9);
    }

    [Fact]
    public void SwingProbability_OutOfZone_EdgeProximityHasNoEffect()
    {
        // ゾーン外では縁減衰は掛からない（チェイス側は ChaseDistanceSlope の距離減衰が同役を担う）。
        var atZero = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, Coeff, zoneEdgeProximity: 0.0);
        var atOne = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, Coeff, zoneEdgeProximity: 1.0);

        Assert.Equal(atZero, atOne, 9);
    }

    // --- カウント依存のスイング判断（設計書01 §2③「カウントで判定」、見逃し三振率の調査） ---

    [Fact]
    public void SwingProbability_CountCoefficientsAtIdentity_StrikesAndBallsHaveNoEffect()
    {
        // 2ストライク/3-0系の係数を明示的に恒等（boost=0, factor=1）にすれば、strikes/balls を
        // 渡しても渡さなくても結果は同一（既存呼び出しへの後方互換の担保。実際の既定値は校正済みで
        // 恒等ではない＝Coeff（既定 new()）ではなく明示した係数束で検証する）。breakMagnitudeM は
        // strikes>=2・ゾーン内では使わない項（issue #1967）になったため0に固定する（関係する検証は
        // 別テスト群・2ストライク専用の縁・変化球の効きで持つ）。
        var identityCoeff = Coeff with
        {
            TwoStrikeSwingBoost = 0.0, ThreeZeroSwingFactor = 1.0,
            TwoStrikeZoneEdgePenalty = 0.0, TwoStrikeMiddleBreakSlope = 0.0,
        };

        var inZoneBase = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, identityCoeff, strikes: 0, balls: 0);
        var inZoneTwoStrikes = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, identityCoeff, strikes: 2, balls: 1);
        Assert.Equal(inZoneBase, inZoneTwoStrikes, 9);

        var outOfZoneBase = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, identityCoeff, strikes: 0, balls: 0);
        var outOfZoneThreeZero = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, identityCoeff, strikes: 0, balls: 3);
        Assert.Equal(outOfZoneBase, outOfZoneThreeZero, 9);
    }

    [Fact]
    public void SwingProbability_TwoStrikes_BoostsBothZones_OnlyAtTwoOrMoreStrikes()
    {
        // 1変数原則（ChaseBreakSlope と同じ）: ゾーン内外どちらにも同一値を加点する。ゾーン内は
        // strikes>=2 専用の縁・変化球の項（issue #1967）を恒等にして、TwoStrikeSwingBoost 単体の効きを見る。
        var coeff = Coeff with
        {
            TwoStrikeSwingBoost = 0.15, TwoStrikeZoneEdgePenalty = 0.0, TwoStrikeMiddleBreakSlope = 0.0,
        };

        var inZoneZero = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: 0);
        var inZoneOne = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: 1);
        var inZoneTwo = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: 2);
        Assert.Equal(inZoneZero, inZoneOne, 9);
        Assert.Equal(coeff.TwoStrikeSwingBoost, inZoneTwo - inZoneZero, 9);

        var outZoneZero = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, coeff, strikes: 0);
        var outZoneTwo = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, coeff, strikes: 2);
        Assert.Equal(coeff.TwoStrikeSwingBoost, outZoneTwo - outZoneZero, 9);
    }

    [Fact]
    public void SwingProbability_ThreeZero_ScalesDownSwingRate_OnlyAtThreeBallsZeroStrikes()
    {
        var coeff = Coeff with { ThreeZeroSwingFactor = 0.15 };

        var inZoneNormal = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, coeff, strikes: 0, balls: 2);
        var inZoneThreeZero = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, coeff, strikes: 0, balls: 3);
        Assert.Equal(inZoneNormal * coeff.ThreeZeroSwingFactor, inZoneThreeZero, 9);
        Assert.True(inZoneThreeZero < inZoneNormal, "3-0はスイング率が下がるはず");

        var outZoneNormal = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, coeff, strikes: 0, balls: 2);
        var outZoneThreeZero = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, coeff, strikes: 0, balls: 3);
        Assert.Equal(outZoneNormal * coeff.ThreeZeroSwingFactor, outZoneThreeZero, 9);
    }

    [Fact]
    public void SwingProbability_FirstPitchAndEarlyCount_ScaleDown_OnlyBeforeTwoStrikes()
    {
        // issue #683: 初球は FirstPitchSwingFactor、0-1/1-0/1-1/2-1 等は EarlyCountSwingFactor、
        // 2ストライク以降と3ボールは対象外（待球は2ストライク前の様子見だけ）。
        // breakMagnitudeMは0固定（strikes>=2・ゾーン内ではissue #1967の専用項に置き換わり使わない）。
        var coeff = Coeff with
        {
            FirstPitchSwingFactor = 0.6, EarlyCountSwingFactor = 0.8, TwoStrikeSwingBoost = 0.0,
            TwoStrikeZoneEdgePenalty = 0.0, TwoStrikeMiddleBreakSlope = 0.0,
        };
        double P(int s, int b) => BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: s, balls: b);
        // ゾーン外（チェイス）は初球・序盤係数の対象外
        Assert.Equal(
            BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, Coeff, strikes: 0, balls: 0),
            BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, coeff, strikes: 0, balls: 0), 9);
        var plain = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, Coeff with { TwoStrikeSwingBoost = 0.0 }, strikes: 0, balls: 1);

        Assert.Equal(plain * 0.6, P(0, 0), 9);   // 0-0
        Assert.Equal(plain * 0.8, P(1, 0), 9);   // 0-1（1ストライク）
        Assert.Equal(plain * 0.8, P(0, 1), 9);   // 1-0
        Assert.Equal(plain * 0.8, P(1, 2), 9);   // 2-1
        Assert.Equal(plain, P(2, 0), 9);         // 0-2（追い込まれ）は対象外
        Assert.Equal(plain, P(2, 3), 9);         // フルカウントも対象外
        Assert.Equal(plain * 0.15, P(0, 3), 9);  // 3-0 は ThreeZeroSwingFactor だけ（初球・序盤係数は掛けない）
    }

    [Fact]
    public void SwingProbability_ThreeZero_DoesNotApply_WhenStrikesIsNonZero()
    {
        // 3ボール2ストライク（フルカウント）は「3ボール」だが「0ストライク」ではないので対象外
        // （フルカウントで待てにする必要はない＝別のロジック）。
        var coeff = Coeff with { ThreeZeroSwingFactor = 0.15 };

        var fullCount = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, coeff, strikes: 2, balls: 3);
        var twoStrikesOnly = BatterDecision.SwingProbability(true, 0.0, 0.3, Batter, coeff, strikes: 2, balls: 1);

        Assert.Equal(twoStrikesOnly, fullCount, 9);
    }

    // --- 2ストライク・ゾーン内専用の位置の効き（issue #1967。縁は見送り・真ん中は振る、真ん中の変化球だけ例外） ---

    [Fact]
    public void SwingProbability_TwoStrikes_InZone_EdgeIsLowerThanCenter_ByExactlyThePenalty()
    {
        // 基準点（TwoStrikeZoneEdgeRef）からの2乗差で効かせる平均保存型の式: 中心(0)と縁(1)の差は
        // 基準点に関係なく常に TwoStrikeZoneEdgePenalty そのもの（p0-p1 = k*ref² + k*(1-ref²) = k）。
        var coeff = Coeff with
        {
            TwoStrikeSwingBoost = 0.0, TwoStrikeZoneEdgePenalty = 0.3, TwoStrikeZoneEdgeRef = 0.76,
            TwoStrikeMiddleBreakSlope = 0.0,
        };

        var center = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: 0.0);
        var edge = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: 1.0);

        Assert.True(edge < center, "縁は中心よりスイング率が低い（見送りやすい）はず");
        Assert.Equal(coeff.TwoStrikeZoneEdgePenalty, center - edge, 9);
    }

    [Fact]
    public void SwingProbability_TwoStrikes_InZone_EdgeProximity_IsMonotonicallyNonIncreasing()
    {
        var coeff = Coeff with
        {
            TwoStrikeSwingBoost = 0.0, TwoStrikeZoneEdgePenalty = 0.3, TwoStrikeZoneEdgeRef = 0.76,
            TwoStrikeMiddleBreakSlope = 0.0,
        };
        double? previous = null;
        foreach (var e in new[] { 0.0, 0.2, 0.4, 0.6, 0.8, 1.0 })
        {
            var p = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: e);
            if (previous is not null) Assert.True(p <= previous, $"edgeProximity={e}: スイング率 {p} は直前以下のはず");
            previous = p;
        }
    }

    [Fact]
    public void SwingProbability_TwoStrikes_InZone_Center_BreakingBallIsLowerThanStraight()
    {
        // 真ん中（縁への近さ0）でも、ストレートからの外れ（relativeBreakMagnitudeM）が大きいほど見送りが残る
        // （issue #1967「真ん中の変化球だけ例外」）。重みは中心(1-0)²=1で満額効く。
        var coeff = Coeff with
        {
            TwoStrikeSwingBoost = 0.0, TwoStrikeZoneEdgePenalty = 0.0, TwoStrikeMiddleBreakSlope = 0.3,
        };

        var straight = BatterDecision.SwingProbability(
            true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: 0.0, relativeBreakMagnitudeM: 0.0);
        var breaking = BatterDecision.SwingProbability(
            true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: 0.0, relativeBreakMagnitudeM: 0.5);

        Assert.True(breaking < straight, "真ん中でも変化球はストレートより見送りやすいはず");
        Assert.Equal(coeff.TwoStrikeMiddleBreakSlope * 0.5, straight - breaking, 9);
    }

    [Fact]
    public void SwingProbability_TwoStrikes_InZone_MiddleBreakSlope_HasNoEffect_AtTheEdge()
    {
        // (1−縁への近さ)² の重みにより、縁（近さ1.0）では変化球の項が完全に無効（issue #1967）。
        // 縁は位置だけで十分見送られるため、ここへ重ねて縁の見送りを増やさない。
        var coeff = Coeff with
        {
            TwoStrikeSwingBoost = 0.0, TwoStrikeZoneEdgePenalty = 0.0, TwoStrikeMiddleBreakSlope = 0.3,
        };

        var straight = BatterDecision.SwingProbability(
            true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: 1.0, relativeBreakMagnitudeM: 0.0);
        var breaking = BatterDecision.SwingProbability(
            true, 0.0, 0.0, Batter, coeff, strikes: 2, zoneEdgeProximity: 1.0, relativeBreakMagnitudeM: 0.5);

        Assert.Equal(straight, breaking, 9);
    }

    [Fact]
    public void SwingProbability_RelativeBreakMagnitudeDefault_IsIdentity()
    {
        // 既定0.0は、変化量の効きを0にした係数束で大きな変化量を渡したときと同じ（issue #2684）。
        var withoutArg = BatterDecision.SwingProbability(true, 0.0, 0.0, Batter, Coeff, strikes: 2, zoneEdgeProximity: 0.0);
        var noEffect = BatterDecision.SwingProbability(
            true, 0.0, 0.0, Batter, Coeff with { TwoStrikeMiddleBreakSlope = 0.0 }, strikes: 2, zoneEdgeProximity: 0.0, relativeBreakMagnitudeM: 0.5);

        Assert.Equal(withoutArg, noEffect, 9);
    }

    [Fact]
    public void SwingProbability_LessThanTwoStrikes_InZone_IgnoresTwoStrikeZoneCoefficients()
    {
        // TwoStrikeZoneEdgePenalty・TwoStrikeMiddleBreakSlope は strikes>=2 のゾーン内分岐でのみ使う。
        // 0〜1ストライクの見送り方（ChaseBreakSlope・ZoneEdgeSwingPenalty）は変えない（issue #1967 の制約）。
        var withTwoStrikeCoeffs = Coeff with
        {
            TwoStrikeSwingBoost = 0.0, TwoStrikeZoneEdgePenalty = 999.0, TwoStrikeZoneEdgeRef = 0.3,
            TwoStrikeMiddleBreakSlope = 999.0,
        };

        foreach (var strikes in new[] { 0, 1 })
        {
            var baseline = BatterDecision.SwingProbability(
                true, 0.0, 0.3, Batter, Coeff with { TwoStrikeSwingBoost = 0.0 }, strikes: strikes, zoneEdgeProximity: 0.5);
            var withLargeTwoStrikeCoeffs = BatterDecision.SwingProbability(
                true, 0.0, 0.3, Batter, withTwoStrikeCoeffs, strikes: strikes, zoneEdgeProximity: 0.5,
                relativeBreakMagnitudeM: 1.0);
            Assert.Equal(baseline, withLargeTwoStrikeCoeffs, 9);
        }
    }

    [Fact]
    public void SwingProbability_OutOfZone_IgnoresTwoStrikeZoneCoefficientsAndRelativeBreak()
    {
        // ゾーン外はもともと strikes>=2 分岐自体に入らない（inZone二値で分岐）ので、
        // TwoStrikeZoneEdgePenalty・TwoStrikeMiddleBreakSlope・relativeBreakMagnitudeM は一切無関係。
        var withTwoStrikeCoeffs = Coeff with { TwoStrikeZoneEdgePenalty = 999.0, TwoStrikeMiddleBreakSlope = 999.0 };

        var baseline = BatterDecision.SwingProbability(false, 0.1, 0.3, Batter, Coeff, strikes: 2, zoneEdgeProximity: 0.0);
        var withLargeTwoStrikeCoeffs = BatterDecision.SwingProbability(
            false, 0.1, 0.3, Batter, withTwoStrikeCoeffs, strikes: 2, zoneEdgeProximity: 0.0, relativeBreakMagnitudeM: 1.0);

        Assert.Equal(baseline, withLargeTwoStrikeCoeffs, 9);
    }
}
