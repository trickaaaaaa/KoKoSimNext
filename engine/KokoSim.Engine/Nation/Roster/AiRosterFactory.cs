using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation.Roster;

/// <summary>
/// AI校の永続ロスターの生成（設計書 OPEN-QUESTIONS Q19/Q20 / #80/#82）。新入生コホートを
/// (校ID, 入学年度) シードで決定論生成し、怪物（Phenom）をロールする。セーブ開始時の3学年
/// ブートストラップもここが担う（<see cref="StrengthTeamFactory.ForSchool"/> の使い捨て生成を置換）。
/// </summary>
public static class AiRosterFactory
{
    // 守備8位置（各コホートに1人ずつ＝2学年でベンチ20のポジション網羅を保証）。
    private static readonly FieldPosition[] FieldSlots =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
        FieldPosition.CenterField, FieldPosition.RightField,
    };

    /// <summary>
    /// (校ID, 入学年度) から新入生コホートの生成シードを導く（決定論・不変条件#2）。ForSchool とは別ソルト。
    /// <paramref name="seedMix"/> はゲームの母種（issue #1228）。0＝母種なし＝従来と1ビットも違わない列
    /// （engine テスト・Balance CLI・母種導入前のセーブ）。0 以外ならプレイごとに全国の新入生が変わる。
    /// </summary>
    public static IRandomSource CohortSeed(int schoolId, int enrollmentYearIndex, ulong seedMix = 0)
        => new Xoshiro256Random(
            0x0C0F_0000UL ^ (ulong)(long)schoolId ^ ((ulong)(long)enrollmentYearIndex * 0x9E37_79B9UL) ^ seedMix);

    /// <summary>
    /// 新入生コホート（1学年ぶん・全員 Grade=1）を生成する。IDは <paramref name="nextPlayerId"/> から連番で払い出し、
    /// 払い出し後の値を更新して返す。怪物は学校×年ごとにロールし、種別に合う1名へパッケージを適用する。
    /// </summary>
    public static IReadOnlyList<AiPlayer> NewcomerCohort(
        School school, int enrollmentYearIndex, ref int nextPlayerId, AiRosterDeps deps)
    {
        var rng = CohortSeed(school.Id, enrollmentYearIndex, deps.SeedMix);
        var pc = deps.Persistent;
        var center = RecruitCenter(school, pc, deps.Roster);

        var usedGiven = new HashSet<string>();
        var players = new List<AiPlayer>();
        var profileSalt = 0x51E1_0000UL;
        var salt = 0x50A1_0000UL;
        var archSalt = 0x7B25_0000UL;
        var nameSalt = 0x4E27_0000UL;
        // 打者の型（issue #1066）用の専用ソルト。既存ストリームと別の上位ビット（主RNG非消費）。
        const ulong batterArchSalt = 0x3C44_0000UL;
        var rc = deps.Roster;
        // 精神力・統率・リードの中心＝圧縮前の学校強度と校風（issue ai-school-mental-fixed-50。AiMentalModel が単一ソース）。
        // 新入生は学年アーク前の値。進級（AiRosterCycle.AdvanceOneYear）とブートストラップの上級生でアークを載せる。
        var mental = new AiMentalDraw(
            AiMentalModel.MentalCenter(school.Strength, school.Style, rc), AiMentalModel.StyleBonus(school.Style, rc));

        // コホートは「守備8枠＋投手プール」ではなく**同じ生成器を通した N 人**（issue #384）。
        // 一人ひとり守備位置適性をロールし、そこから投手寄せ重み w（打撃の連続補間）と
        // 「投手として育っているか」を導く。誰がどこを守るかは AiTeamBuilder が毎回選抜する
        // ＝選手は配置を持たない（#366）。適性ロールは Fork＝主RNGの消費列を乱さない。
        var apts = new int[pc.CohortSize][];
        var leans = new bool[pc.CohortSize];
        var weights = new double[pc.CohortSize];
        var roleWeights = new double[pc.CohortSize];
        for (var i = 0; i < pc.CohortSize; i++)
        {
            var aptitudes = AptitudeRoller.Roll(rc, rng.Fork(AptitudeSalt + (ulong)i));
            var pitcherApt = aptitudes[(int)FieldPosition.Pitcher];
            var bestField = AptitudeRoller.BestField(aptitudes);
            // 判定も重みも PitcherRoleResolver に集約された式を使う（自校と同じ係数・同じ分布）。
            // 旧実装は AI校だけ PitcherEmergenceBias=15 という別の下駄を履いていたが、これは
            // 「候補6人プールから選ぶ」構造の歪みを補うためのもので、全員が適性を持つ今は要らない。
            apts[i] = aptitudes;
            leans[i] = PitcherRoleResolver.IsNaturalPitcher(pitcherApt, bestField, rc);
            weights[i] = PitcherRoleResolver.PitcherWeight(pitcherApt, bestField, rc);
            roleWeights[i] = PitcherRoleResolver.RoleWeight(pitcherApt, bestField, rc);
        }

        // 上位集中＝スター型（issue prefecture-dominance-star）: 圧縮で削った分（raw−圧縮後）を学年ごとに
        // エース格（投手に寄った者から順に AiStarPitchersPerCohort 人）と主軸（野手から Fork で AiStarHittersPerCohort 人）へ戻す。
        // 脇役は圧縮後の中心のまま＝逆算配分（AiRosterCycle.Settle）がチーム総合を圧縮後の目標へ寄せる。
        // 投手に寄った者がいない学年はエース格なし（「エース不在の代」も自然に出る）。
        var lift = rc.StarLift(school.Strength);
        var (starPitchers, starHitters) = PickStars(leans, weights, rc, rng.Fork(StarSalt));

        // 校風の型（issue #1691）: 新入生の中心にも学校の型を乗せる＝永続ロスターは代替わりしても型が保たれる。
        // StrengthTeamFactory.Create と同じ写像（単一ソース＝SchoolStyleAllocation）を通す。
        var styleSharpness = Players.SchoolStyleAllocation.Sharpness(school.StyleIntensityRoll, rc.SchoolStyles);
        var fielderStyle = Players.SchoolStyleAllocation.ForFielder(school.Style, styleSharpness, rc.SchoolStyles);
        var aceStyle = Players.SchoolStyleAllocation.ForPitcher(school.Style, styleSharpness, isAce: true, rc.SchoolStyles);
        var otherPitcherStyle = Players.SchoolStyleAllocation.ForPitcher(school.Style, styleSharpness, isAce: false, rc.SchoolStyles);

        for (var i = 0; i < pc.CohortSize; i++)
        {
            var aptitudes = apts[i];
            var leansPitcher = leans[i];
            var weight = weights[i];

            var name = PlayerNameGenerator.Generate(deps.NameVocab, rng.Fork(nameSalt++), usedGiven);
            var pr = StrengthTeamFactory.Profile(rc, rng, ref profileSalt, starter: i == 0);
            // 打撃は w の連続量（#377）。投手として育っている者だけが投手能力を主RNGから引き、
            // それ以外は肩からの推定で埋まる（#381）＝「全員が投手能力を持つが、投げ慣れた者が上」。
            var snap = leansPitcher
                ? StrengthTeamFactory.Pitcher(name, center, weight, rng, deps.Personality,
                        salt++, rc.Archetypes, archSalt++, rc, mental,
                        pitchingLift: starPitchers.Contains(i) ? lift : 0.0,
                        styleOffset: starPitchers.Contains(i) ? aceStyle : otherPitcherStyle)
                    with { Grade = 1 }
                : StrengthTeamFactory.PositionPlayer(
                        BestFieldPosition(aptitudes), center, rng, deps.Personality, salt++, name, mental, rc,
                        battingLift: starHitters.Contains(i) ? lift : 0.0, styleOffset: fielderStyle)
                    with { Grade = 1 };

            // 打者の型（issue #1066）: 長所は伸び短所は伸びない成長配分を決める。マウンドに置かれるかに関わらず
            // 全選手へ付与する（全選手が打席に立つ・#381 と同じ対称性）。専用 Fork＝主RNG非消費。
            var batterRng = rng.Fork(batterArchSalt + (ulong)i);
            var batterArchetype = BatterArchetypes.Sample(batterRng, rc.BatterArchetypes);
            var batterFocus = batterArchetype == BatterArchetype.OneTool
                ? BatterArchetypes.SampleFocus(batterRng)
                : (BatterAttribute?)null;
            var batterIntensity = BatterArchetypes.IntensityForStrength(school.Strength, rc.BatterArchetypes);
            snap = ApplyBatterArchetype(snap, batterArchetype, batterFocus, batterIntensity, rc);

            // 投打の利き（issue #1475・設計書01 §1.1c）: 投手らしさ（適性から創発）と学校の強さ（新入生の中心）で左投げ、
            // 打者の型（能力の傾き・型の反映後）で左打ち。乱数は Profile で引き済み（Fork＝主RNG非消費）。式は自校と同じ HandednessModel。
            snap = StrengthTeamFactory.WithHandedness(snap, pr.Hand, roleWeights[i], center, rc);

            players.Add(new AiPlayer(nextPlayerId++, enrollmentYearIndex, aptitudes, PhenomType.None, 1, snap));
        }

        // 怪物ロール（学校×年ごと・全4000校一様, Q20 §2）。種別に合う1名へパッケージ適用。
        var phenomRng = rng.Fork(0x9E01_0000UL);
        var phenomType = PhenomPackages.Roll(pc.Phenom, phenomRng);
        if (phenomType != PhenomType.None)
        {
            var idx = PickPhenomMember(players, phenomType, phenomRng, rc);
            if (idx >= 0)
            {
                var ai = players[idx];
                var grown = PhenomPackages.Apply(ai.Snapshot, phenomType, pc.Phenom, phenomRng);
                players[idx] = new AiPlayer(
                    ai.Id, ai.EnrollmentYearIndex, ai.Aptitudes.ToArray(), phenomType, 1, grown);
            }
        }

        // SourceId（成績帰属キー）を確定した Id で焼き込む。
        // ここまで今の物差し（物理Lv）で作った。表示Lvへ一律 −Δ（issue #1080。天井 +Δ・下限は物理のまま）。
        foreach (var ai in players)
            ai.Snapshot = AbilityScale.ToDisplay(ai.Snapshot) with { SourceId = ai.Id };

        return players;
    }

    /// <summary>
    /// セーブ開始時の3学年ブートストラップ（設計書 Q19 §5 / Q20 §4 遡及適用）。入学年度が異なる3コホート
    /// （現在=1年・−1=2年・−2=3年）を生成し、上級生には過年度ぶんの成長を適用してロスターを組む。
    /// これで初年度から2・3年生（怪物含む）が存在し得る。純関数（(校ID, 現在年度) だけで決まる）。
    /// </summary>
    public static AiSchoolRoster Bootstrap(School school, int currentYearIndex, AiRosterDeps deps)
    {
        var nextId = 1;
        var roster = new AiSchoolRoster(school.Id, System.Array.Empty<AiPlayer>(), nextId);

        // 古いコホートから順に加入させ、加入後に「その学年へ上がるまでの成長」を適用する。
        for (var grade = 3; grade >= 1; grade--)
        {
            var enrollment = currentYearIndex - (grade - 1);
            var cohort = NewcomerCohort(school, enrollment, ref nextId, deps);
            foreach (var ai in cohort)
            {
                ai.Grade = grade;
                // 上級生は (grade−1) 学年ぶんの精神力アークを載せる（進級と同じ量＝ブートストラップと通常進行で同じ値）。
                ai.Snapshot = AiMentalModel.WithGradeArc(ai.Snapshot with { Grade = grade }, grade, deps.Roster);
                // 怪物は逆算配分の対象外（Settle が絞る）なので、通常の進級で毎年受ける固定成長をここで過年度ぶん載せる。
                if (ai.Phenom.IsPhenom())
                    for (var g = 2; g <= grade; g++)
                        ai.Snapshot = AiRosterCycle.BumpTo(
                            ai.Snapshot, AiRosterCycle.PhenomPromotionGrowth(deps.Persistent, g), deps.Roster);
                roster.Add(ai);
            }
        }
        roster.NextPlayerId = nextId;

        // 上級生の過年度成長を逆算配分でならす（ブートストラップ直後にチーム総合が Strength 近傍へ来るように）。
        AiRosterCycle.SettleToTarget(roster, school, currentYearIndex, deps);
        return roster;
    }

    /// <summary>コホートの適性ロール用 Fork ソルト（他ストリームと別の上位ビット）。</summary>
    private const ulong AptitudeSalt = 0x6F3A_0000UL;

    /// <summary>主軸の選抜用 Fork ソルト（他ストリームと別の上位ビット）。</summary>
    private const ulong StarSalt = 0x57A3_0000UL;

    /// <summary>
    /// コホート内のエース格（投手に寄った者を重み順に <see cref="RosterCoefficients.AiStarPitchersPerCohort"/> 人）と
    /// 主軸（投手に寄っていない者から Fork で <see cref="RosterCoefficients.AiStarHittersPerCohort"/> 人）の添字。
    /// 全野手候補を1回ずつ引く（消費数固定）。
    /// </summary>
    internal static (HashSet<int> Pitchers, HashSet<int> Hitters) PickStars(
        bool[] leans, double[] weights, RosterCoefficients rc, IRandomSource rng)
    {
        var pitchers = new HashSet<int>();
        var hitters = new HashSet<int>();
        var pitcherOrder = Enumerable.Range(0, leans.Length).Where(i => leans[i])
            .OrderByDescending(i => weights[i]).ThenBy(i => i).ToList();
        for (var k = 0; k < Math.Min(rc.AiStarPitchersPerCohort, pitcherOrder.Count); k++) pitchers.Add(pitcherOrder[k]);

        var fielders = Enumerable.Range(0, leans.Length).Where(i => !leans[i]).ToArray();
        for (var i = 0; i < fielders.Length - 1; i++)
        {
            var j = rng.NextInt(i, fielders.Length);
            (fielders[i], fielders[j]) = (fielders[j], fielders[i]);
        }
        for (var k = 0; k < Math.Min(Math.Max(0, rc.AiStarHittersPerCohort), fielders.Length); k++) hitters.Add(fielders[k]);
        return (pitchers, hitters);
    }

    /// <summary>
    /// 適性が最も高い守備位置（投手を除く8つ）。生成時の <see cref="Player.Position"/> の置き場所と
    /// 怪物の系統判定に使う。<see cref="Player.Position"/> は配置なので <see cref="AiTeamBuilder"/> が
    /// 選抜時に置き直す（控え野手もこの式で置く・#2959）＝ここで置くのは「まだ選抜を通っていない状態の見た目」でしかない。
    /// </summary>
    internal static FieldPosition BestFieldPosition(IReadOnlyList<int> aptitudes)
    {
        var best = FieldPosition.CenterField;
        var bestValue = int.MinValue;
        foreach (var pos in AptitudeRoller.AllPositions)
        {
            if (pos == FieldPosition.Pitcher) continue;
            if (aptitudes[(int)pos] <= bestValue) continue;
            bestValue = aptitudes[(int)pos];
            best = pos;
        }
        return best;
    }

    /// <summary>
    /// 打者の型のオフセットを、生成直後のスナップショットへ1回だけ適用する（issue #1066）。
    /// オフセットは学校の強さで決まる尖り方の強さ（<see cref="BatterArchetypes.IntensityForStrength"/>）を
    /// 掛けてから適用する＝弱い学校はほぼバランス型・強豪校ほど長所短所が尖る。尖り方は毎年の成長
    /// （<see cref="Nation.Roster.AiRosterCycle.BumpTo"/>）でも使うので <see cref="Player.BatterArchetypeIntensity"/>
    /// へ焼き込む（学年成長時は学校を参照できないため）。
    /// </summary>
    private static Player ApplyBatterArchetype(
        Player p, BatterArchetype archetype, BatterAttribute? focus, double intensity, RosterCoefficients rc)
    {
        int Apply(int v, BatterAttribute attr)
            => rc.ApplyBatterOffset(v, BatterArchetypes.NormalizedOffset(archetype, attr, focus, rc.BatterArchetypes) * intensity);
        return p with
        {
            BatterArchetype = archetype,
            BatterArchetypeFocus = focus,
            BatterArchetypeIntensity = intensity,
            Contact = Apply(p.Contact, BatterAttribute.Contact),
            Power = Apply(p.Power, BatterAttribute.Power),
            Discipline = Apply(p.Discipline, BatterAttribute.Discipline),
            Speed = Apply(p.Speed, BatterAttribute.Speed),
            ArmStrength = Apply(p.ArmStrength, BatterAttribute.ArmStrength),
            ThrowAccuracy = Apply(p.ThrowAccuracy, BatterAttribute.ThrowAccuracy),
            Fielding = Apply(p.Fielding, BatterAttribute.Fielding),
            Catching = Apply(p.Catching, BatterAttribute.Catching),
            Bunt = Apply(p.Bunt, BatterAttribute.Bunt),
            Steal = Apply(p.Steal, BatterAttribute.Steal),
            Baserunning = Apply(p.Baserunning, BatterAttribute.Baserunning),
            Lead = Apply(p.Lead, BatterAttribute.Lead),
            LaunchTendency = (int)MathUtil.Clamp(
                p.LaunchTendency + Math.Round(BatterArchetypes.LaunchOffset(archetype, rc.BatterArchetypes) * intensity), 10, 99),
        };
    }

    /// <summary>新入生の能力中心（未熟スタート＝Strength − FreshmanGap ＋ 名声上振れ）。</summary>
    /// <summary>
    /// 入学時の能力中心。<b>実ゲームのAI校はこちらが本線</b>（永続ロスター #80 は
    /// <see cref="StrengthTeamFactory.Create"/> を通らず <see cref="StrengthTeamFactory.Pitcher"/> /
    /// <c>PositionPlayer</c> を直接呼ぶ）＝ティア圧縮（issue #578）は Create 側と**両方**に要る。
    /// 圧縮は強度に対してだけ掛け、新入生ギャップ・名声の上振れは圧縮後の空間で絶対値のまま足す。
    /// </summary>
    internal static double RecruitCenter(School school, PersistentRosterCoefficients c, RosterCoefficients rc)
        => MathUtil.Clamp(
            rc.CompressStrength(school.Strength) - c.FreshmanGap + (school.Fame - 50.0) * c.FameRecruitWeight,
            10.0, 95.0);

    /// <summary>
    /// 怪物種別に合うコホート成員を選ぶ（投手系→投手向き・鉄砲肩→捕外向き・打撃系→野手向き）。見つからねば −1。
    /// 投手寄りかどうかは生成が終わった個体の実際の能力で判定する（issue #1792・自校の
    /// <see cref="Season.ProspectPhenom"/> と同じ物差し＝<see cref="PitcherRoleResolver.LeansPitcher(Season.DevelopingPlayer, RosterCoefficients)"/>）。
    /// <see cref="ScoutedTeamProfile.ToDeveloping"/> で投影した使い捨ての <see cref="Season.DevelopingPlayer"/> に
    /// 判定させる（この個体だけの遊び状態なので初回＝素の比較）。鉄砲肩の守備位置は配置でなく**適性**
    /// （issue #384。選手が配置を持たなくなったので「その守備位置が最良適性か」で読み替える）。
    /// </summary>
    private static int PickPhenomMember(
        List<AiPlayer> players, PhenomType type, IRandomSource rng, RosterCoefficients rc)
    {
        bool LeansPitcher(AiPlayer p) => PitcherRoleResolver.LeansPitcher(ScoutedTeamProfile.ToDeveloping(p.Snapshot), rc);

        bool Match(AiPlayer p) => type switch
        {
            PhenomType.Ace or PhenomType.Finesse => LeansPitcher(p),
            PhenomType.StrongArm => !LeansPitcher(p) && BestFieldPosition(p.Aptitudes)
                is FieldPosition.Catcher or FieldPosition.LeftField
                or FieldPosition.CenterField or FieldPosition.RightField,
            PhenomType.Slugger or PhenomType.Speedster => !LeansPitcher(p),
            PhenomType.AllRound => true,
            _ => false,
        };
        var candidates = new List<int>();
        for (var i = 0; i < players.Count; i++)
            if (Match(players[i])) candidates.Add(i);
        if (candidates.Count == 0) return -1;
        return candidates[rng.NextInt(0, candidates.Count)];
    }
}
