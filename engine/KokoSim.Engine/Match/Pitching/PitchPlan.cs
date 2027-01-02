using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>1球の配球結果。球種・狙い位置・実測球速・球威（stuff）を持つ。</summary>
public sealed record PitchPlan
{
    /// <summary>選択した球種。</summary>
    public required PitchType Type { get; init; }

    /// <summary>狙い位置（本塁面 X, Y）[m]。</summary>
    public required double AimX { get; init; }
    public required double AimY { get; init; }

    /// <summary>この1球の実測球速[km/h]（最速を天井にサンプリング×球種の球速比, 設計書02 §1.1d）。</summary>
    public required double VelocityKmh { get; init; }

    /// <summary>球威スコア（打者のミートと突き合わせて空振り率を決める無次元量）。</summary>
    public required double Stuff { get; init; }

    /// <summary>
    /// 打者の反応に使う球速[km/h]（設計書21・<see cref="Players.AbilityEffectCoefficients.PitchingKmh"/>）。
    /// 実球速 <see cref="VelocityKmh"/> は表示・弾道（飛翔時間・変化量）にそのまま使い、球威・タイミング・打球質・バント難度は
    /// こちらを読む。null＝実球速と同じ（テスト等で直接組んだ PitchPlan の後方互換）。
    /// </summary>
    public double? ReactionVelocityKmh { get; init; }

    /// <summary>反応球速（未設定なら実球速）。</summary>
    public double ReactionKmh => ReactionVelocityKmh ?? VelocityKmh;

    /// <summary>
    /// この球を投げた投手のコントロールLevel。打球質（芯を外させる度合い）の算出に使う
    /// （<see cref="Batting.ContactModel.PitcherContactQualityBias"/>）。既定50＝リーグ平均で恒等。
    /// </summary>
    public double ControlLevel { get; init; } = 50.0;

    /// <summary>
    /// 選択した球種のランク（<see cref="Players.PitchSlot.Rank"/>＝球威/キレのうち有効軸）。球種の慣れ
    /// （設計書02 §2.3b 案A・issue #836）の割引に使う: ランクが高いほど慣れられても抑えられる。
    /// 既定50＝平均ランク相当（テスト等で直接組んだ PitchPlan の後方互換・恒等）。
    /// </summary>
    public int PitchRank { get; init; } = 50;

    /// <summary>
    /// この球の実着弾位置のゾーン縁への近さ（<see cref="Field.StrikeZone.EdgeProximity"/>。ゾーン外は1）。
    /// 縁の球ほど芯を外させる打球質の補正（<see cref="Batting.ContactModel.PitcherContactQualityBias"/>・issue #872）に使う。
    /// null＝未設定（テスト等で直接組んだ PitchPlan）＝基準値扱いで補正0。
    /// </summary>
    public double? EdgeProximity { get; init; }

    /// <summary>
    /// 攻め・かわし（隠し能力・issue #2061）で狙いをずらした量[狙い散布σの何倍か]。正＝かわし（四隅へ）・負＝攻め（真ん中へ）。
    /// 観測（1球トレースの途中の袋）用の写しで、判定は読まない。0＝平均の投手。
    /// </summary>
    public double AimAttackShiftSigma { get; init; }

    /// <summary>
    /// 腕の振り（隠し能力・issue #2062）の、平均からの実効Lvのずれ（<see cref="ArmDeception.EffectLv"/>）。変化球のときだけ0でない。
    /// 打者の追いかけ率（<see cref="Batting.BatterDecision.SwingProbability"/>）と空振り（<see cref="Batting.ContactModel.WhiffProbability"/>）に効く。
    /// 既定0＝平均の投手・ストレート・テスト等で直接組んだ PitchPlan（恒等）。
    /// </summary>
    public double ArmDeceptionLv { get; init; }

    /// <summary>
    /// 緩急の幅（隠し能力・issue #2063）で動かしたこの球の球速比（<see cref="SpeedSpread.RatioOverride"/>）。null＝球種の既定の比
    /// （平均の投手・カーブとチェンジアップ以外・テスト等で直接組んだ PitchPlan）。比べるストレートの球速を戻すときに読む。
    /// </summary>
    public double? SpeedRatioOverride { get; init; }

    /// <summary>
    /// 前の球との球速差[km/h]（反応球速・issue #2047）。＋＝前の球より速い。打席の頭の1球は0（前の球を打席の頭で忘れる）。
    /// <see cref="Batting.SpeedChange"/> が空振り・打球の強さ・方向に効かせる。打席の進行（AtBatSession）が入れる。既定0＝恒等。
    /// </summary>
    public double SpeedChangeKmh { get; init; }

    /// <summary>打者の狙い球（issue #3683）。<see cref="Batting.SitOnPitch"/> が入れる。None＝指示なし。</summary>
    public Tactics.PitchSit Sit { get; init; }

    /// <summary>狙い球による空振りの logit への上乗せ（狙いどおり＝負・違う球＝正・指示なし＝0）。</summary>
    public double SitWhiffLogit { get; init; }

    /// <summary>狙い球によるコンタクトの質への上乗せ（狙いどおり＝正・違う球＝負・指示なし＝0）。</summary>
    public double SitQualityShift { get; init; }

    /// <summary>狙い球による見極めのずれ（<see cref="Batting.SitOnPitch.SwingFactor"/>。指示なし＝0）。</summary>
    public double SitEye { get; init; }
}

/// <summary>
/// 自動配球（設計書01 §2①）。Phase 簡略版: レパートリーから球種を選び、
/// 最速を天井に毎球の球速をサンプリングし（§1.1d）、球速＋球種2軸ランクから球威を算出（§2.2）。
/// 球種選択は捕手リードが50超のぶんだけ投手の強い軸（ストレート=球威／変化球=キレ）へ寄る
/// （設計書01 §2①「捕手リード…から球種・コースを選択」）。
/// 采配接続（狙い球・配球方針・慣れ）は設計書09/§2.3b で拡張する。
/// </summary>
public static class PitchSelection
{
    /// <summary>
    /// 毎球の球速の天井と落ち幅の平均（issue #2343・2026-12-13 オーナー決定 案A）。表示の最速（調子・疲れで動く前＝
    /// <see cref="PitcherAttributes.BaseMaxVelocityKmh"/>）が絶対の天井。調子・当日の出来・全力投球の上乗せは天井を上げず、
    /// その分だけ落ち幅の平均を縮める（下限あり・σも縮める＝issue #2371 案A2）＝最速に近い球が出やすくなる。
    /// 疲れ・不調・軽く投げる（下げる側）は今までどおり天井を下げる。乱数は引かない。
    /// </summary>
    public static (double Ceiling, double DropMean) VelocityCeiling(PitcherAttributes pitcher, PitcherGear gear, PitchingCoefficients pitching)
    {
        var effective = pitcher.MaxVelocityKmh + gear switch
        {
            PitcherGear.Push => pitching.GearPushVelocityBonusKmh,
            PitcherGear.Coast => -pitching.GearCoastVelocityPenaltyKmh,
            _ => 0.0,
        };
        var cap = pitcher.BaseMaxVelocityKmh;
        if (effective <= cap) return (effective, pitching.VelocityDropMeanKmh);
        return (cap, Math.Max(pitching.VelocityDropMeanFloorKmh, pitching.VelocityDropMeanKmh - (effective - cap)));
    }

    /// <summary>
    /// 落ち幅のσ（issue #2371・案A）。平均を上乗せで縮めたぶん σ も √ に比例して縮める＝上乗せが重なっても全球が一点に潰れず、
    /// 「ちょうど最速」の塊も作らない。縮んでいない（平均が既定）ときは σ そのまま＝今とビット同一。
    /// </summary>
    public static double VelocityDropSigma(double dropMean, PitchingCoefficients pitching) =>
        dropMean == pitching.VelocityDropMeanKmh
            ? pitching.VelocityDropSigmaKmh
            : pitching.VelocityDropSigmaKmh * Math.Pow(dropMean / pitching.VelocityDropMeanKmh, pitching.VelocityDropSigmaExponent);

    public static PitchPlan Select(
        PitcherAttributes pitcher,
        Field.StrikeZone zone,
        BattingCoefficients coeff,
        PitchingCoefficients pitching,
        IRandomSource rng,
        PitcherGear gear = PitcherGear.Normal,
        Tactics.PitchDirective? directive = null,
        double catcherLead = 50,
        int pitcherSense = 50,
        (int Balls, int Strikes)? count = null)
    {
        // 配球方針（設計書09 §2.2）。無指示なら恒等＝従来と完全一致。
        var d = directive ?? Tactics.PitchDirective.Identity;

        // ゾーン中心を狙い、意図的なばらつき（AimSigma）を加える。実際の散布は後段のコントロールσで別途加算。
        // 方針は狙い位置（低め/内角）と散らし幅（コントロール重視）に効く＝効果は物理から出る。
        // 制球の高い投手ほど隅を狙う（issue walk-rate-floor-vs-elite-pitcher）: 狙い散布を制球に応じて広げる。
        // 制球の低い投手は逆に真ん中を狙う（隅を狙う余裕が無い＝倍率<1・下限0.5）。50 で恒等。
        // 乱数の消費は従来と同じ（同じガウス2発に倍率を掛けるだけ）。
        // 制球50未満の側は別の傾き（issue #1589）。下側の傾きを使うのは本来の制球も50未満の投手だけ
        //（ばてて一時的に50を割った好投手は従来どおりの傾き）。
        var aimSlope = pitcher.Control < 50 && pitcher.BaseControl < 50
            ? coeff.AimSpreadControlSlopeBelowPerPoint
            : coeff.AimSpreadControlSlopePerPoint;
        var spread = Math.Max(0.5, 1.0 + aimSlope * (pitcher.Control - 50));
        var gaussX = rng.NextGaussian(0.0, coeff.AimSigmaXMeters * d.AimSigmaFactor * spread);
        var gaussY = rng.NextGaussian(0.0, coeff.AimSigmaYMeters * d.AimSigmaFactor * spread);
        // 攻め・かわし（隠し能力・issue #2061・設計書25 §4.7）: 狙いの中心を真ん中寄り（攻め）／四隅寄り（かわし）へずらす。
        // 広さ（spread＝制球）は掛けない・乱数は引かない・平均の Lv で0（今と1ビットも同じ）。配球方針のずらし・くさい所より前
        // ＝指示はこの上に乗る（くさい所の縁の外し方は変えない）。球種の選び方（捕手リード・投手センス）には触らない。
        var attackShift = AttackAimShiftSigma(pitcher, coeff);
        if (attackShift != 0.0)
        {
            gaussX = ShiftFromCenter(gaussX, attackShift * coeff.AimSigmaXMeters);
            gaussY = ShiftFromCenter(gaussY, attackShift * coeff.AimSigmaYMeters);
        }
        var aimX = gaussX + d.AimXOffsetM;
        var aimY = zone.CenterY + gaussY + d.AimYOffsetM;

        // くさい所（issue #872）: 縁を重みつきで1本選び、その縁の上をわずかに外へ狙う。引くのは縁の抽選1回だけで、
        // 縁に沿う座標は上のガウスをそのまま使う（ゾーン内へ収める）＝指示なしの打席は乱数を1発も増やさない。
        if (d.Edge is { } edge)
        {
            var total = edge.WeightLow + edge.WeightOutside + edge.WeightHigh + edge.WeightInside;
            var r = rng.NextDouble() * total;
            aimX = MathUtil.Clamp(aimX, -zone.HalfWidthM, zone.HalfWidthM);
            aimY = MathUtil.Clamp(aimY, zone.BottomM, zone.TopM);
            if ((r -= edge.WeightLow) < 0.0) aimY = zone.BottomM - edge.OvershootM;
            else if ((r -= edge.WeightOutside) < 0.0) aimX = edge.OutsideSignX * (zone.HalfWidthM + edge.OvershootM);
            else if ((r -= edge.WeightHigh) < 0.0) aimY = zone.TopM + edge.OvershootM;
            else aimX = -edge.OutsideSignX * (zone.HalfWidthM + edge.OvershootM);
        }

        // ① 球種選択（Phase 簡略: ストレート基礎シェア±方針の重み、残りを変化球で等分。
        //    捕手リードが50超のぶんだけ投手の強い軸へ寄せる＝設計書01 §2①）。
        //    投手センス（issue #1472）も選び分けの配球力に足す（球威の上乗せには足さない）。
        //    カウントの癖（issue #3683）: 打者有利ならストレートが増え、追い込めば変化球が増える。count を渡さない呼び出しは癖なし。
        var slot = ChoosePitch(pitcher, pitching, rng,
            d.StraightShareDelta + (count is { } at ? CountStraightShift(pitcher, at.Balls, at.Strikes, pitching) : 0.0),
            catcherLead + (pitcherSense - 50) * pitching.PitcherSenseLeadWeight);
        // 伸びで狙いの高さを変える（issue #2179）: ストレートに決まった球だけ、伸びる投手×良い捕手は高めへ・伸びない投手は低めへ。
        // 「くさい所」の指示があるときは触らない。乱数は使わない（リード50・平均の球威は0＝今と1ビットも同じ）。
        if (d.Edge is null && slot.Type == PitchType.Fastball)
            aimY += RideAimShiftM(slot.Power, catcherLead + (pitcherSense - 50) * pitching.PitcherSenseLeadWeight, zone, coeff);

        // ② 毎球の球速サンプリング（§1.1d）: 表示の最速を天井に、平均−3〜5km/hの分布（上乗せは落ち幅を縮める・issue #2343）。
        var (ceiling, dropMean) = VelocityCeiling(pitcher, gear, pitching);
        var drop = MathUtil.Clamp(
            rng.NextGaussian(dropMean, VelocityDropSigma(dropMean, pitching)),
            0.0, pitching.VelocityDropMaxKmh);
        var rawVelo = ceiling - drop;

        // 球種の球速比を掛けた実投球速度（表示・実況・タイムライン用）。
        // 緩急の幅（隠し能力・issue #2063）: カーブとチェンジアップの比を投手ごとに動かす。平均の投手・ほかの球種は既定の比＝恒等。
        var ratioOverride = SpeedSpread.RatioOverride(pitcher, slot.Type, pitching, coeff.AbilityEffect);
        var speedRatio = ratioOverride ?? pitching.AxisFor(slot.Type).SpeedRatio;
        var pitchVelo = rawVelo * speedRatio;
        // 打者の反応に使う球速（設計書21）: 効きが焼いた反応オフセット（速い投手ほど負）を足す＝ストレートの速さの差だけを
        // Lv50=132km/h 軸で寝かせ、消耗・ギア・ドロップ・球種の緩急はそのまま。オフセット0（効き1.0／平均投手）で rawVelo と同値。
        // エクステンション（issue #1975）は d0/(d0−e) 倍で入る。入口は PitchReaction だけ（バントと共有）。
        var reactionRaw = PitchReaction.Kmh(rawVelo, pitcher);

        // ③ 球威 = 腕の振り（生球速）成分 ＋ 捕手リード成分。
        // 球種ランク（球威×キレ）の効きは設計書15 Phase E-2 で弾道由来の変化量へ完全移管した
        // （Sharpness→rpm→変化量の経路で既に織り込み済みのため、ここでの直参照は廃止＝二重計上回避）。
        // 捕手リード（設計書01 §2①）: 良い配球ほど球威が引き立つ。50=平均で恒等（帯不変）。
        var stuff = coeff.ArmStuff(reactionRaw)
                    + (catcherLead - 50) * pitching.CatcherLeadStuffPerPoint;

        return new PitchPlan
        {
            Type = slot.Type,
            AimX = aimX,
            AimY = aimY,
            VelocityKmh = pitchVelo,
            ReactionVelocityKmh = reactionRaw * speedRatio,
            Stuff = stuff,
            ControlLevel = pitcher.Control,
            PitchRank = slot.Rank,
            AimAttackShiftSigma = attackShift,
            ArmDeceptionLv = ArmDeception.EffectLv(pitcher, slot.Type, coeff.AbilityEffect),
            SpeedRatioOverride = ratioOverride,
        };
    }

    /// <summary>
    /// 攻め・かわし（issue #2061）の狙いのずれ[狙い散布σの何倍か]。正＝かわし（象限の隅の向きへ外へ）・負＝攻め（真ん中へ）。
    /// −<see cref="BattingCoefficients.AimAttackShiftSigmaPerPoint"/>×(効き(Lv)−効き(平均))。効きは投球の入口
    /// （<see cref="AbilityEffectCoefficients.Pitching(int)"/>・不変条件#1）を通す。持っていない投手・平均の Lv は0。
    /// </summary>
    public static double AttackAimShiftSigma(PitcherAttributes pitcher, BattingCoefficients coeff)
    {
        if (coeff.AimAttackShiftSigmaPerPoint == 0.0) return 0.0;
        var lv = (int)Math.Round(pitcher.Hidden.Get(HiddenTraitCatalog.PitcherAttack));
        var effect = coeff.AbilityEffect.Pitching(lv) - coeff.AbilityEffect.Pitching(AbilityScale.AverageDisplay);
        return effect == 0 ? 0.0 : -coeff.AimAttackShiftSigmaPerPoint * effect;
    }

    /// <summary>
    /// 狙いのガウスの1軸を、その符号の向き（ゾーン中心から見たその球の象限の隅の向き）へ <paramref name="shiftM"/> だけ動かす。
    /// 負（攻め）は真ん中で止める（反対側へ越えない）。0 は恒等。
    /// </summary>
    internal static double ShiftFromCenter(double g, double shiftM)
    {
        if (shiftM == 0.0 || g == 0.0) return g;
        var m = Math.Abs(g) + shiftM;
        if (m <= 0.0) return 0.0;
        return g > 0.0 ? m : -m;
    }

    /// <summary>
    /// カウントによるストレートの割合のずれ（issue #3683・設計書02 §2.1b）。表は <see cref="PitchingCoefficients.CountStraightShift"/>。
    /// 投手の型（ストレートの質−変化球の質の平均）で、増える側の幅と全体を少し寄せる＝変化球の得意な投手は、ボールが先行しても
    /// 変化球を混ぜてくる。乱数は使わない。初球（0-0）と、変化球を持たない投手は0。
    /// </summary>
    public static double CountStraightShift(PitcherAttributes pitcher, int balls, int strikes, PitchingCoefficients c)
    {
        if (balls == 0 && strikes == 0) return 0.0;   // 初球は癖なし（基礎の割合のまま）
        var rep = pitcher.EffectiveRepertoire;
        if (rep.Count - CountFastballs(rep) <= 0) return 0.0;
        var lean = c.CountLeanFullRankGap <= 0.0
            ? 0.0
            : MathUtil.Clamp((FastballRank(rep) - AverageBreakingRank(rep)) / c.CountLeanFullRankGap, -1.0, 1.0);
        var shift = c.CountStraightShift[Math.Clamp(strikes, 0, 2) * 4 + Math.Clamp(balls, 0, 3)];
        return (shift > 0.0 ? shift * (1.0 + c.CountLeanScale * lean) : shift) + c.CountLeanShift * lean;
    }

    private static PitchSlot ChoosePitch(
        PitcherAttributes pitcher, PitchingCoefficients c, IRandomSource rng, double straightShareDelta, double catcherLead)
    {
        var rep = pitcher.EffectiveRepertoire;
        if (rep.Count == 1) return rep[0];

        // ストレートを基礎シェア±配球方針で選択、残りを変化球で等分。
        var share = MathUtil.Clamp(c.StraightShare + straightShareDelta, 0.05, 0.95);
        var breaking = rep.Count - CountFastballs(rep);

        // 捕手リード（設計書01 §2①）: Lead が50から離れたぶんだけ、投手の中で有効な軸
        // （ストレート=球威／変化球=キレ平均）が強い側へ配球を寄せる（50超）／弱い側へ寄る（50未満）。
        // 既存の CatcherLeadStuffPerPoint と同じ対称設計（(Lead−50)に符号あり）。50で恒等・軸互角も恒等。
        var leadFactor = MathUtil.Clamp((catcherLead - 50) / 50.0, -1.0, 1.0);
        if (leadFactor != 0.0 && breaking > 0)
        {
            var rankGap = MathUtil.Clamp((FastballRank(rep) - AverageBreakingRank(rep)) / 99.0, -1.0, 1.0);
            share = MathUtil.Clamp(share + leadFactor * rankGap * c.LeadStraightShareMaxShift, 0.05, 0.95);
        }

        if (rng.NextDouble() < share)
        {
            for (var i = 0; i < rep.Count; i++)
            {
                if (rep[i].Type == PitchType.Fastball) return rep[i];
            }
        }
        if (breaking <= 0) return rep[0];

        // スローカーブ（issue #3256）: 等分に入れず、たまに混ぜる球にする。引くのは下の抽選と同じ1回だけ（乱数の回数を変えない）。
        // スローカーブを持たない投手・割合0以下はここを通らない＝今と1ビットも同じ。
        if (IndexOfType(rep, PitchType.SlowCurve) is var slow && slow >= 0
            && (breaking > 1 ? c.SlowCurveShare : c.SlowCurveOnlyShare) > 0.0)
        {
            return ChooseWithSlowCurve(rep, slow, share, breaking, leadFactor, c, rng);
        }

        // 変化球が複数あり、リードが平均から離れているときだけキレ(Rank)の高い側（50未満は低い側）へ
        // 重み付け抽選。ちょうど50・変化球1本以下は従来どおり一様抽選（RNG消費列を変えない＝決定論baseline保持）。
        if (leadFactor != 0.0 && breaking > 1)
        {
            return ChooseWeightedBreaking(rep, leadFactor * c.LeadPitchWeightMaxExponent, rng);
        }

        var pick = rng.NextInt(0, breaking);
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball) continue;
            if (pick-- == 0) return rep[i];
        }
        return rep[0];
    }

    private static int FastballRank(IReadOnlyList<PitchSlot> rep)
    {
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball) return rep[i].Rank;
        }
        return 50;
    }

    private static double AverageBreakingRank(IReadOnlyList<PitchSlot> rep)
    {
        double sum = 0.0;
        var n = 0;
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball) continue;
            sum += rep[i].Rank;
            n++;
        }
        return n > 0 ? sum / n : 50.0;
    }

    /// <summary>
    /// スローカーブを持つ投手の変化球の選び方（issue #3256）。変化球を選んだ球のうち 割合÷(1−ストレートの割合) をスローカーブにし
    /// （1で止める）、残りはほかの変化球（ほかに無ければストレート）を今と同じ選び方（捕手リードの重み付け／一様）で選ぶ。
    /// 割合はほかの変化球があれば <see cref="PitchingCoefficients.SlowCurveShare"/>、スローカーブだけなら <see cref="PitchingCoefficients.SlowCurveOnlyShare"/>。
    /// 乱数は <c>NextDouble</c> 1回だけ。
    /// </summary>
    private static PitchSlot ChooseWithSlowCurve(
        IReadOnlyList<PitchSlot> rep, int slow, double share, int breaking, double leadFactor, PitchingCoefficients c, IRandomSource rng)
    {
        var u = rng.NextDouble();
        var others = breaking - 1;
        var target = others > 0 ? c.SlowCurveShare : c.SlowCurveOnlyShare;
        var pSlow = share < 1.0 ? MathUtil.Clamp(target / (1.0 - share), 0.0, 1.0) : 1.0;
        if (u < pSlow) return rep[slow];
        if (others <= 0)
        {
            for (var i = 0; i < rep.Count; i++)
            {
                if (rep[i].Type == PitchType.Fastball) return rep[i];
            }
            return rep[slow];
        }
        var v = (u - pSlow) / (1.0 - pSlow);   // 残りの区間を [0,1) へ引き伸ばす
        if (leadFactor != 0.0 && others > 1)
        {
            return WeightedBreaking(rep, leadFactor * c.LeadPitchWeightMaxExponent, v, PitchType.SlowCurve);
        }
        var pick = Math.Min((int)(v * others), others - 1);
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball || rep[i].Type == PitchType.SlowCurve) continue;
            if (pick-- == 0) return rep[i];
        }
        return rep[slow];
    }

    private static int IndexOfType(IReadOnlyList<PitchSlot> rep, PitchType type)
    {
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == type) return i;
        }
        return -1;
    }

    /// <summary>変化球群から weight=Rank^exponent の重み付け抽選（exponent=0で一様と等価）。</summary>
    private static PitchSlot ChooseWeightedBreaking(IReadOnlyList<PitchSlot> rep, double exponent, IRandomSource rng)
        => WeightedBreaking(rep, exponent, rng.NextDouble(), null);

    /// <summary>
    /// 重み付け抽選の本体。<paramref name="u"/> は [0,1) の一様乱数。<paramref name="skip"/> の球種は候補から外す（null＝外さない）。
    /// </summary>
    private static PitchSlot WeightedBreaking(IReadOnlyList<PitchSlot> rep, double exponent, double u, PitchType? skip)
    {
        var total = 0.0;
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball || rep[i].Type == skip) continue;
            total += Math.Pow(rep[i].Rank, exponent);
        }
        var r = u * total;
        var fallback = rep[0];
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball || rep[i].Type == skip) continue;
            fallback = rep[i];
            var w = Math.Pow(rep[i].Rank, exponent);
            if (r < w) return rep[i];
            r -= w;
        }
        return fallback;
    }

    /// <summary>
    /// 伸びで狙いの高さを変える量[m]（issue #2179・＋＝上）。<see cref="BattingCoefficients.AimRideHeightShiftPerEffect"/> ×
    /// 球威の実効値（試合に入る <see cref="PitchSlot.Power"/>＝効きを通し済み・不変条件#1）の 50 からのずれ ×
    /// バッテリーの配球力 (<paramref name="battery"/>−50)/50（±1で止める）× ゾーンの半分の高さ。
    /// </summary>
    public static double RideAimShiftM(int stuffPower, double battery, Field.StrikeZone zone, BattingCoefficients coeff)
    {
        if (coeff.AimRideHeightShiftPerEffect == 0.0) return 0.0;
        // 試合に入る球威（PitchSlot.Power）は効きを通した実効値＝回転数の式（PitchSpinModel.FastballSpin）と同じく 50 が平均。
        var effect = stuffPower - 50;
        var lead = MathUtil.Clamp((battery - 50) / 50.0, -1.0, 1.0);
        if (effect == 0 || lead == 0.0) return 0.0;
        return coeff.AimRideHeightShiftPerEffect * effect * lead * zone.HalfHeightM;
    }

    private static int CountFastballs(IReadOnlyList<PitchSlot> rep)
    {
        var n = 0;
        for (var i = 0; i < rep.Count; i++)
        {
            if (rep[i].Type == PitchType.Fastball) n++;
        }
        return n;
    }
}
