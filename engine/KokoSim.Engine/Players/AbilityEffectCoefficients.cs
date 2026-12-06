using System;

namespace KokoSim.Engine.Players;

/// <summary>
/// 表示能力（1〜100）が物理層へ入るときの「効き」（issue prefecture-dominance-physics・OPEN-QUESTIONS Q24-5・設計書21）。
///
/// <para>実測（2026-08-18）でエンジンは「チーム全体が10Lv上＝勝率90%」と急で、AI校だけを生成で寝かせる圧縮
/// （<c>tier_compression_*</c>）は表示ランクと中身を乖離させた。ここでは<b>全員に対称</b>に、表示→物理の境界で
/// <c>effective = pivot + scale×(Lv − pivot)</c> を掛ける。表示Lv・最速km/h・目安球数・打球の3D表現は変えず、
/// 動くのは「Lv1あたりの結果の差」だけ。</para>
///
/// <para><b>入口は4つだけ</b>（不変条件#1: 表示層→物理層の変換は一箇所）:
/// 打者 <see cref="Player.ToBatter(AbilityEffectCoefficients)"/>／野手 <see cref="Player.ToFielder(AbilityEffectCoefficients)"/>／
/// 投手 <see cref="Pitcher(PitcherAttributes)"/>（制球・キレ・球威ランク）＋球速の反応 <see cref="PitchingKmh(double)"/>
/// （<see cref="Match.Pitching.PitchPlan.ReactionVelocityKmh"/>）。解決式で <see cref="Player"/> の能力を直接読む場所は
/// <see cref="Batting(int)"/> 等を通す。</para>
///
/// <para><b>投手の扱い</b>（オーナー決定 2026-08-19・案A「全員一律・エースはスターで突出」）: 制球・キレ・球威ランクは
/// Lv で寝かせる。<b>球速は km/h が画面に出る</b>（最速・毎球の球速表示）ので実球速は変えず、打者の反応
/// （球威・タイミング・打球質・バント難度）に使う <see cref="Match.Pitching.PitchPlan.ReactionVelocityKmh"/> だけを
/// Lv50 の 132km/h を軸に寝かせる。スタミナ（目安球数）も画面に出る単位なので寝かせない。</para>
///
/// <para><see cref="Delta"/>（issue #1080）はこれとは別の軸: 「効き」でなく「表示の物差し」を下げる。生成側が
/// 表示Lvを一律 −Delta して個性を出す（PR-B）一方、ここの4入口は読んだ Lv に +Delta してから従来どおりの
/// 計算（<see cref="Scale(int, double)"/> 等）に渡す＝Delta を何にしても物理・帯・勝率は不変。本PRは Delta=0 の
/// 配線のみで、実際に下げるのは別PR。</para>
/// </summary>
public sealed record AbilityEffectCoefficients
{
    /// <summary>不動点（リーグ平均）。ここの選手は効きの変更で1ビットも変わらない。</summary>
    public double Pivot { get; init; } = 50.0;

    // 実測（2026-08-19・永続ロスター同士＝実ゲーム経路・スター lift 0.25・300試合×2方向）:
    //   投手1.0/打撃1.0/守備1.0/走力1.0: 80vs75 74.5%／80vs70 86%／80vs65 96%／60vs50 94%（全能力+10 ≈ 勝率90%＝急すぎ）
    //   投手1.0/打撃0.5/守備0.4/走力0.5: 80vs75 65%／80vs70 78%／80vs65 89%／60vs50 85%、ただし 80vs80 が 1.3−1.3 の投手戦
    //   投手0.55/打撃0.55/守備0.45/走力0.55: 80vs75 65%／80vs70 82%／80vs65 88%／80vs60 94%／60vs50 81%、80vs80 2.4−2.4
    // → 案A（全員一律≈0.55）を採用。守備だけ 0.45 なのは守備+10 の得点価値（+1.43点）が打撃+10（+1.1点）より大きいため。
    // → issue #833（2026-11-09）: 一律に約1割寝かせ直し 0.50／守備0.41。#835/#837 で変化球が効くようになり、低ティアの自校が
    //   2ティア上に完封され率33〜36%へ悪化していた。全員一律の原則は保つ（2000試合: C60 得点1.60→1.80・完封され率33→29%）。
    /// <summary>打撃3能力（ミート/パワー/選球眼/バント）の効き。1.0＝従来どおり。</summary>
    public double BattingScale { get; init; } = 0.50;

    /// <summary>守備3能力（守備/捕球/送球精度）の効き。1.0＝従来どおり。肩は <see cref="ArmScale"/> が別に持つ。</summary>
    public double FieldingScale { get; init; } = 0.41;

    /// <summary>
    /// 肩（地肩→送球速度）の効き（issue #764）。送球は km/h で語られる量（「強肩遊撃手の140km/h」）なので、
    /// 球速と同じく表示どおりの km/h を物理に通す＝既定 1.0（肩20≈100km/h／肩50=115／肩100=140）。
    /// 守備と同じ 0.45 で寝かせていた頃は肩100でも約126km/h・肩20との差18km/hしかなく、肩の強弱が出なかった。
    /// 肩50 は不動点なのでリーグ平均の野手（統計帯の母集団）は1ビットも変わらない。
    /// </summary>
    public double ArmScale { get; init; } = 1.0;

    /// <summary>走力系（走力/盗塁/走塁）の効き。1.0＝従来どおり。</summary>
    public double RunningScale { get; init; } = 0.50;

    /// <summary>
    /// 投手系（制球/キレ/球威ランク/捕手リード）と球速の反応の効き。1.0＝従来どおり。
    /// 球速は km/h を変えず <see cref="PitchingKmh(double)"/> で打者側の反応だけを寝かせる。
    /// </summary>
    public double PitchingScale { get; init; } = 0.50;

    /// <summary>
    /// 外野手の守備の上位の頭打ち（issue #976 追補・オーナー決定 2026-11-15 ③）: <b>外野手</b>の守備3能力（守備/捕球/送球精度）は
    /// 表示Lvがこの膝を超えた分を <see cref="OutfieldDefenseTopSlope"/> 倍に寝かせてから <see cref="FieldingScale"/> を掛ける
    /// （<see cref="OutfieldFielding(int)"/>・上位ほど伸びが逓減）。各県の最強校の外野手（表示Lv 85〜90）が壁際の打球を一瞬で処理し、
    /// 夏の甲子園の三塁打が 0.03% だった（外野の守備系を神奈川並みに落とすと 2.98%）。内野手は対象外（名手の握り替えの速さ＝#765 を保つ）。
    /// 肩は送球の km/h で語る量（#764）なので寝かせない。膝より下は従来と1ビット一致。0以下＝無効。
    /// </summary>
    public double OutfieldDefenseTopKnee { get; init; } = 70.0;
    /// <summary>外野手の守備3能力の膝より上の傾き（1＝恒等）。<see cref="OutfieldDefenseTopKnee"/> 参照。</summary>
    public double OutfieldDefenseTopSlope { get; init; } = 0.5;

    /// <summary>
    /// ミートの上の段の傾き（issue #2086・設計書21 §3a・オーナー決定 2026-12-07）: 物理Lv が <see cref="Pivot"/>（50）を超えた分だけ、
    /// 効き <see cref="BattingScale"/> にさらにこの倍率を掛ける（<see cref="Contact(int)"/>）。50 以下は <see cref="Batting(int)"/> と1ビット一致。
    /// 解決式の側で 50→80 の伸びが 20→50 より寝ていた（得失点差の傾きの比 0.89）のを、1.1 で直線（1.04）に近づける＝
    /// 長所を伸ばした打者の上の段が損にならないようにする（尖った育て方・issue #2086）。1.0＝無効。
    /// </summary>
    public double ContactUpperSlope { get; init; } = 1.1;

    /// <summary>
    /// 走力の上の段の傾き（issue #2086・設計書21 §3a）: <see cref="ContactUpperSlope"/> と同じ形で、物理Lv50 を超えた分の走力の効き
    /// （<see cref="RunningScale"/>）にこの倍率を掛ける（<see cref="Speed(int)"/>）。得失点差の傾きの比 0.51 → 0.91。
    /// 盗塁・走塁判断は対象外（<see cref="Running(int)"/> のまま）。1.0＝無効。
    /// </summary>
    public double SpeedUpperSlope { get; init; } = 1.45;

    /// <summary>
    /// 表示能力の物差しの下げ幅（issue #1080・PR-A）。生成側が表示Lvを一律 −Delta して個性を出す一方、
    /// ここ（物理の入口）で +Delta して打ち消す＝物理層・帯・勝率は Delta の値によらず不変にする。
    /// 既定は <see cref="AbilityScale.Delta"/>（=7・PR-B）。試合の外（生成・育成・総合）は定数 <see cref="AbilityScale.Delta"/> を
    /// 読むので、ここだけ変えると物理がずれる（YAML の読み込みは別の値を拒む）。漏れ検出テストだけが 0 を入れて比べる。
    /// </summary>
    public double Delta { get; init; } = AbilityScale.Delta;

    /// <summary>恒等（従来と1ビット一致）。テストと非物理経路の既定。</summary>
    public static readonly AbilityEffectCoefficients Identity = new()
    {
        BattingScale = 1.0, FieldingScale = 1.0, ArmScale = 1.0, RunningScale = 1.0, PitchingScale = 1.0,
        OutfieldDefenseTopKnee = 0.0, ContactUpperSlope = 1.0, SpeedUpperSlope = 1.0,
    };

    public int Batting(int lv) => Scale(Physical(lv), BattingScale);
    public int Fielding(int lv) => Scale(Physical(lv), FieldingScale);
    /// <summary>外野手の守備3能力の効き（上位の頭打ち＋<see cref="FieldingScale"/>）。<see cref="OutfieldDefenseTopKnee"/> 参照。</summary>
    public int OutfieldFielding(int lv) => Scale(TopKnee(Physical(lv), OutfieldDefenseTopKnee, OutfieldDefenseTopSlope), FieldingScale);
    public int Arm(int lv) => Scale(Physical(lv), ArmScale);
    public int Running(int lv) => Scale(Physical(lv), RunningScale);

    /// <summary>ミートの効き（<see cref="Batting(int)"/>＋上の段の傾き <see cref="ContactUpperSlope"/>・issue #2086）。</summary>
    public int Contact(int lv) => ScaleUpper(Physical(lv), BattingScale, ContactUpperSlope);

    /// <summary>走力の効き（<see cref="Running(int)"/>＋上の段の傾き <see cref="SpeedUpperSlope"/>・issue #2086）。</summary>
    public int Speed(int lv) => ScaleUpper(Physical(lv), RunningScale, SpeedUpperSlope);
    public int Pitching(int lv) => Scale(Physical(lv), PitchingScale);

    /// <summary>表示Lv→物理Lv（<see cref="Delta"/> を足し戻す）。Delta=0 なら恒等（丸めも通さず1ビット一致）。</summary>
    private int Physical(int lv) => Delta == 0.0 ? lv : (int)Math.Round(lv + Delta);

    /// <summary>
    /// 表示Lv→今の物差しのLv（物理Lv）。効き（Scale）は通さない＝能力の絶対値をそのまま閾値・式に当てていた所
    /// （采配AIの閾値・精神力×プレッシャー・主将の統率力など）が使う（issue #1080）。試合の中はこれ（係数束の Delta）を読む。
    /// </summary>
    public int Phys(int lv) => Physical(lv);

    /// <summary>端数つき版（表示Lvの平均など）。</summary>
    public double Phys(double lv) => lv + Delta;

    /// <summary>Δ の整数（表示Lvの平均など整数でずらす所用）。</summary>
    public int DeltaInt => (int)Math.Round(Delta);

    /// <summary>
    /// 球速の反応[km/h]: 最速 v を Lv50 の最速（<see cref="PitcherAttributes.VelocityKmhFromLevel"/>(pivot)＝132km/h）を軸に
    /// <c>pivotKmh + scale×(v − pivotKmh)</c>。scale 1.0 で恒等。<see cref="Pitcher"/> がこれと実最速の差を
    /// <see cref="PitcherAttributes.ReactionVelocityOffsetKmh"/> に焼き、PitchSelection が毎球の実球速に足す＝
    /// 「その投手のストレートの速さの差」だけを寝かせ、消耗・調子・ギア・ドロップ・変化球の緩急はそのまま残す。
    /// </summary>
    public double PitchingKmh(double kmh)
    {
        if (PitchingScale == 1.0) return kmh;
        // 軸は今の物差しの Lv50（=132km/h）。km/h は物差しの外の単位なので Delta は関係しない。
        var pivotKmh = PitcherAttributes.VelocityKmhFromPhysicalLevel((int)Math.Round(Pivot));
        return pivotKmh + PitchingScale * (kmh - pivotKmh);
    }

    /// <summary>
    /// 投手能力の入口: 制球・キレ（PitchRank／各球種の Power・Sharpness）を寝かせ、球速の反応オフセットを焼いた写しを返す。
    /// 最速km/h・目安球数・投法・球質タイプは据え置き（画面に出る単位・型）。scale 1.0 なら同一インスタンス。
    /// </summary>
    public PitcherAttributes Pitcher(PitcherAttributes p)
    {
        if (PitchingScale == 1.0 && Delta == 0.0) return p;
        PitchSlot[]? rep = null;
        if (p.Repertoire is { Count: > 0 } r)
        {
            rep = new PitchSlot[r.Count];
            for (var i = 0; i < r.Count; i++)
                rep[i] = r[i] with { Power = Pitching(r[i].Power), Sharpness = Pitching(r[i].Sharpness) };
        }
        return p with
        {
            Control = Pitching(p.Control),
            PitchRank = Pitching(p.PitchRank),
            Repertoire = rep ?? p.Repertoire,
            ReactionVelocityOffsetKmh = PitchingKmh(p.MaxVelocityKmh) - p.MaxVelocityKmh,
        };
    }

    /// <summary>表示Lvの上位の頭打ち（膝より上を slope 倍）。膝0以下・傾き1は恒等（整数のまま返す＝従来と1ビット一致）。</summary>
    private static int TopKnee(int lv, double knee, double slope)
    {
        if (knee <= 0.0 || slope == 1.0 || lv <= knee) return lv;
        return (int)Math.Round(knee + slope * (lv - knee));
    }

    /// <summary>
    /// 不動点（<see cref="Pivot"/>）より上だけ傾きを <paramref name="upper"/> 倍にした効き（issue #2086）。不動点以下と upper=1 は
    /// <see cref="Scale(int, double)"/> と1ビット一致。丸め方・[1,100] の打ち切りは <see cref="Scale(int, double)"/> と同じ。
    /// </summary>
    private int ScaleUpper(int lv, double s, double upper)
    {
        if (upper == 1.0 || lv <= Pivot) return Scale(lv, s);
        return (int)Math.Clamp(Math.Round(Pivot + s * upper * (lv - Pivot), MidpointRounding.AwayFromZero), 1, 100);
    }

    private int Scale(int lv, double s)
    {
        if (s == 1.0) return lv;   // 恒等は丸めも通さない（従来と1ビット一致）
        // Pivotからの差が奇数のとき必ず.5になる（s=0.5時）。既定のMath.Roundは偶数丸めで「3段同じ・1段上がる」の
        // 不均一な刻みになり育成が効かない区間ができる（issue #1211）。Lv 2段ごとに均一に+1させるため丸め方向を固定する。
        return (int)Math.Clamp(Math.Round(Pivot + s * (lv - Pivot), MidpointRounding.AwayFromZero), 1, 100);
    }
}
