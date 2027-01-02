using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 育成選手ロスター(<see cref="DevelopingPlayer"/>)から試合用 <see cref="Team"/> を編成する。
/// 能力は表示層をそのまま Player 属性へ写像（設計書01: 二層構造は物理層で解決）。
/// 投手の球速のみ Level→km/h 変換が必要（StrengthTeamFactory と同式でキャリブレーション整合）。
/// 選抜は決定論（能力平均順）。乱数不要。
/// </summary>
public static class RosterTeamBuilder
{
    // 野手8守備位置（投手を除く）。StrengthTeamFactory.FieldSlots と同順。
    internal static readonly FieldPosition[] FieldSlots =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
        FieldPosition.CenterField, FieldPosition.RightField,
    };

    /// <summary>
    /// ロスターから打順9人（8守備＋投手9番）＋控えの投手2枚のチームを組む。
    /// tactics に采配ブレイン（プレイヤー手動・委任・敵AI ＝ 設計書09/11 の共通 ITacticsBrain）を渡すと
    /// フル采配の試合になる。null（既定）＝無指示で従来の挙動。集計モデル（StrengthTeamFactory）は常に null 維持。
    /// </summary>
    public static Team Build(
        IReadOnlyList<DevelopingPlayer> roster, string name, Match.Tactics.ITacticsBrain? tactics = null)
    {
        var all = roster.OrderByDescending(p => p.AverageLevel()).ToList();

        var pitchers = all.Where(p => PitcherRoleResolver.LeansPitcher(p)).ToList();
        if (pitchers.Count == 0 && all.Count > 0) pitchers.Add(all[0]); // 投手不在なら最良を先発に

        var starter = pitchers.Count > 0 ? pitchers[0] : null;

        // 野手候補: 投手(先発)以外を能力順。不足時は残り選手で補完。
        var fielders = all.Where(p => !PitcherRoleResolver.LeansPitcher(p) && !ReferenceEquals(p, starter)).ToList();
        foreach (var p in all)
        {
            if (fielders.Count >= 8) break;
            if (!ReferenceEquals(p, starter) && !fielders.Contains(p)) fielders.Add(p);
        }

        // 主将（設計書09 §8）: 在場判定は参照同一性なので、打順/投手に入れた同一 Player を Team.Captain へ差す。
        var captainDp = roster.FirstOrDefault(p => p.IsCaptain);
        Player? captainPlayer = null;
        void TrackCaptain(DevelopingPlayer? dp, Player pl)
        {
            if (captainDp != null && ReferenceEquals(dp, captainDp)) captainPlayer = pl;
        }

        // 守備位置適性を反映した本職優先の割当（設計書01 §1.1, OPEN-QUESTIONS 未決2b）。
        // 打順（fielders の能力順）はそのまま維持し、どのポジションに就くかだけを適性で最適化する。
        var assignment = AssignFieldPositions(fielders, new FieldingCoefficients());

        var order = new List<Player>(9);
        for (var i = 0; i < FieldSlots.Length; i++)
        {
            var dp = i < fielders.Count ? fielders[i] : (starter ?? all.FirstOrDefault());
            var pos = FieldSlots[assignment[i]];
            var pl = ToPlayer(dp, pos);
            order.Add(pl);
            TrackCaptain(dp, pl);
        }
        var starterDp = starter ?? all.FirstOrDefault();
        var starterPlayer = ToPlayer(starterDp, FieldPosition.Pitcher);
        order.Add(starterPlayer);
        TrackCaptain(starterDp, starterPlayer);

        var bullpen = new List<Player>(2);
        // 打順に穴埋めで入った投手役は控えに重ねない（1人1枠・打順9人が優先。issue #1244）。
        foreach (var p in pitchers.Skip(1).Where(p => !fielders.Contains(p)).Take(2))
        {
            var pl = ToPlayer(p, FieldPosition.Pitcher);
            bullpen.Add(pl);
            TrackCaptain(p, pl);
        }

        // 主将が試合に出ない（ベンチ）場合も、統率力のベンチ緩和を効かせるため単独投影して差す。
        if (captainDp != null && captainPlayer == null)
        {
            captainPlayer = ToPlayer(captainDp,
                PitcherRoleResolver.LeansPitcher(captainDp) ? FieldPosition.Pitcher : FieldPosition.CenterField);
        }

        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = TeamReserves.Merge(bullpen, Array.Empty<Player>()),
            Tactics = tactics, Captain = captainPlayer,
        };
    }

    /// <summary>
    /// 登録メンバー（背番号1〜20＝ベンチ入り）だけで組むチーム。スタメン未設定のときの自校編成と、
    /// 大会展望の校別詳細（issue #667）が使う。<see cref="Build"/> は部員全員から能力順で選ぶので
    /// ベンチ外（背番号0）が打順に入り、控え野手も積まない＝約12人で背番号0が混ざっていた。
    /// こちらは候補をベンチ入りに絞り、使われなかったベンチ入りを控えに積んで20人にそろえる。
    /// ベンチ入りが9人に満たない（新規ゲーム直後など）ときは従来どおり全員から組む。
    /// </summary>
    public static Team BuildRegistered(
        IReadOnlyList<DevelopingPlayer> roster, string name, Match.Tactics.ITacticsBrain? tactics = null)
    {
        var benchIn = roster.Where(p => p.UniformNumber >= 1).ToList();
        if (benchIn.Count < 9) return Build(roster, name, tactics);

        var team = Build(benchIn, name, tactics);
        var used = new HashSet<int>();
        foreach (var p in team.BattingOrder.Concat(team.Reserves))
            if (p.SourceId is { } id) used.Add(id);
        var rest = benchIn.Where(dp => !used.Contains(dp.Id))
            .OrderBy(dp => dp.UniformNumber)
            .Select(dp => ToPlayer(dp, PitcherRoleResolver.LeansPitcher(dp)
                ? FieldPosition.Pitcher : FieldPosition.CenterField))
            .ToList();
        return team with { Reserves = TeamReserves.Merge(team.Reserves, rest) };
    }

    /// <summary>
    /// 野手8人を8守備位置へ、適性補正後の実効守備力（Fielding×AptitudeFactor）の総和が最大になるよう割り当てる
    /// （設計書01 §1.1「本職優先」/ OPEN-QUESTIONS 未決2b）。8!=40320通りの全探索（決定論・状態を持たない）。
    /// <paramref name="fielders"/> が8人に満たない場合、不足分の行は重み0で埋め、余った位置は
    /// <see cref="Build"/> 側の欠員補充（先発投手の使い回し等）にそのまま渡す。
    /// 全員の適性が同値（既定50）などで割当が同点の場合は、探索順の性質上 fielders[i]→FieldSlots[i]
    /// （割当前の既定順）が選ばれる。
    /// </summary>
    internal static int[] AssignFieldPositions(IReadOnlyList<DevelopingPlayer> fielders, FieldingCoefficients coeff)
    {
        var n = FieldSlots.Length;
        var m = Math.Min(fielders.Count, n);

        var weight = new double[n][];
        for (var i = 0; i < n; i++)
        {
            weight[i] = new double[n];
            if (i >= m) continue; // 実選手が足りない行は重み0＝どこに置いても総和に影響しない
            for (var j = 0; j < n; j++)
                weight[i][j] = EffectiveFielding.Raw(fielders[i], FieldSlots[j], coeff);
        }

        var used = new bool[n];
        var current = new int[n];
        var best = new int[n];
        var bestScore = double.NegativeInfinity;

        void Recurse(int i, double scoreSoFar)
        {
            if (i == n)
            {
                if (scoreSoFar > bestScore)
                {
                    bestScore = scoreSoFar;
                    Array.Copy(current, best, n);
                }
                return;
            }
            for (var j = 0; j < n; j++)
            {
                if (used[j]) continue;
                used[j] = true;
                current[i] = j;
                Recurse(i + 1, scoreSoFar + weight[i][j]);
                used[j] = false;
            }
        }

        Recurse(0, 0);
        return best;
    }

    /// <summary>
    /// 保存済みのスタメン（<see cref="LineupSpec"/>）が今もそのまま使えるか（issue #724）。
    /// スタメン確定の後に、メンバー設定で背番号を外した（ベンチ外にした）選手や、夏の引退・卒業で
    /// 在籍部員（<paramref name="active"/>）から外れた選手を参照していたら false。
    /// false のスタメンを <see cref="BuildFromLineup"/> へ渡すとベンチ外の安全網が例外を投げる。
    /// </summary>
    public static bool IsStillRegistrable(LineupSpec spec, IEnumerable<DevelopingPlayer> active)
    {
        var members = new HashSet<DevelopingPlayer>(active);
        var referenced = spec.BattingOrder.Select(s => s.Player)
            .Concat(spec.StartingPitcher != null ? new[] { spec.StartingPitcher } : Array.Empty<DevelopingPlayer>())
            .Concat(spec.Reserves ?? Array.Empty<DevelopingPlayer>());
        return referenced.All(p => (spec.AllowsUnregistered || p.UniformNumber >= 1) && members.Contains(p));
    }

    /// <summary>
    /// ユーザーが決めたスタメン（<see cref="LineupSpec"/>）から試合用 <see cref="Team"/> を組む。
    /// 打順・守備位置・DH・先発は spec 通り。投影は <see cref="ToPlayer"/> を再利用（自動編成 Build と同じ物理層写像）。
    /// 主将は出場登録に入っていれば同一 Player 参照を Team.Captain へ差す。ベンチ外の主将は null（両方のボーナスを失う・設計書09 §8.2）。
    /// </summary>
    public static Team BuildFromLineup(
        LineupSpec spec,
        InjuryCoefficients? injuryCoeff = null,
        FieldingCoefficients? fieldingCoeff = null,
        Players.PersonalityCoefficients? personalityCoeff = null,
        GrowthEventCoefficients? growthCoeff = null)
    {
        if (spec.BattingOrder.Count != 9)
            throw new ArgumentException("打順はちょうど9人必要です。", nameof(spec));
        if (spec.DhSlot < -1 || spec.DhSlot > 8)
            throw new ArgumentException("DhSlot は -1〜8 の範囲です。", nameof(spec));
        if (spec.UsesDh && spec.StartingPitcher == null)
            throw new ArgumentException("DH制では先発投手（StartingPitcher）が必須です。", nameof(spec));
        if (!spec.UsesDh && (spec.PitcherSlot < 0 || spec.PitcherSlot > 8))
            throw new ArgumentException("PitcherSlot は 0〜8 の範囲です。", nameof(spec));

        // spec が参照する全 DevelopingPlayer（打順＋先発＋控え）。
        var referenced = spec.BattingOrder.Select(s => s.Player)
            .Concat(spec.StartingPitcher != null ? new[] { spec.StartingPitcher } : Array.Empty<DevelopingPlayer>())
            .Concat(spec.Reserves ?? Array.Empty<DevelopingPlayer>())
            .ToList();

        // ベンチ入り検証（設計書06 §3.3b: 背番号1〜20＝ベンチ入り・0＝ベンチ外）。
        // 出場登録（スタメン／先発／控え）はベンチ入り選手のみ。UIが防ぐが安全網としてここで弾く。
        // 練習試合のBチームだけは全部員から選べる（issue #3662）。
        var benchOut = referenced.Where(p => p.UniformNumber < 1).Select(p => p.Name).Distinct().ToList();
        if (benchOut.Count > 0 && !spec.AllowsUnregistered)
            throw new ArgumentException(
                "ベンチ外（背番号なし）の選手は出場登録できません: " + string.Join("、", benchOut), nameof(spec));

        // 同じ選手が2枠に居ない（#2922）。例外は投手兼DH（DhSlot の打順枠と先発投手が同一人物）だけ。
        var distinct = new HashSet<DevelopingPlayer>();
        foreach (var s in spec.BattingOrder)
            if (!distinct.Add(s.Player))
                throw new ArgumentException("同じ選手が複数の打順枠に入っています: " + s.Player.Name, nameof(spec));
        foreach (var r in spec.Reserves ?? Array.Empty<DevelopingPlayer>())
            if (!distinct.Add(r))
                throw new ArgumentException("同じ選手が打順と控えの両方に入っています: " + r.Name, nameof(spec));
        if (spec.StartingPitcher != null && !distinct.Add(spec.StartingPitcher))
        {
            var isTwoWay = spec.UsesDh && spec.DhSlot >= 0
                && ReferenceEquals(spec.BattingOrder[spec.DhSlot].Player, spec.StartingPitcher);
            if (!isTwoWay)
                throw new ArgumentException("先発投手が打順にも入っています（投手兼DH以外）: " + spec.StartingPitcher.Name, nameof(spec));
        }

        // 主将（設計書09 §8）: 参照選手から1名を探し、同一 Player 参照を Team.Captain へ差す。
        var captainDp = referenced.FirstOrDefault(p => p.IsCaptain);
        Player? captainPlayer = null;
        void TrackCaptain(DevelopingPlayer? dp, Player pl)
        {
            if (captainDp != null && ReferenceEquals(dp, captainDp)) captainPlayer = pl;
        }

        Player Project(DevelopingPlayer dp, FieldPosition pos)
            => ToPlayer(dp, pos, injuryCoeff, fieldingCoeff, personalityCoeff, growthCoeff);

        // 大谷ルール（設計書09 §6.2b・#2330）: DH の打順に先発投手その人が入っている。
        // 打順の DH と先発投手を同じ Player にする（TeamState が同じ選手かで投手兼DHを見分ける）。
        var twoWay = spec.UsesDh && spec.DhSlot >= 0 && spec.StartingPitcher != null
            && ReferenceEquals(spec.BattingOrder[spec.DhSlot].Player, spec.StartingPitcher);

        var order = new List<Player>(9);
        for (var i = 0; i < 9; i++)
        {
            var slot = spec.BattingOrder[i];
            // DHスロットの守備位置は表示用（守備には就かない）。投手兼DHは投手として投影する。
            var pos = (!spec.UsesDh && i == spec.PitcherSlot) || (twoWay && i == spec.DhSlot)
                ? FieldPosition.Pitcher : slot.Position;
            var pl = Project(slot.Player, pos);
            order.Add(pl);
            TrackCaptain(slot.Player, pl);
        }

        Player? startingPitcher = null;
        if (spec.UsesDh)
        {
            if (twoWay)
            {
                startingPitcher = order[spec.DhSlot];
            }
            else
            {
                startingPitcher = Project(spec.StartingPitcher!, FieldPosition.Pitcher);
                TrackCaptain(spec.StartingPitcher, startingPitcher);
            }
        }

        // 守備網羅の検証（DefensiveAlignment が9ポジションを要求する。UIが防ぐが安全網として弾く）。
        var covered = new HashSet<FieldPosition>();
        for (var i = 0; i < 9; i++)
        {
            if (spec.UsesDh && i == spec.DhSlot) continue; // DHは守備に就かない
            covered.Add(order[i].Position);
        }
        if (spec.UsesDh) covered.Add(FieldPosition.Pitcher);
        if (covered.Count != 9)
            throw new ArgumentException("守備位置が9ポジションを一意に網羅していません。", nameof(spec));

        // 控えは1本の名簿（issue #381）。守備位置は「投手として置くか否か」を能力から導出して付ける
        // （#366: 属性ではなく配置。継投の既定指名・当日の出来のサンプリングがこの配置を見る）。
        var bench = new List<Player>();
        foreach (var dp in spec.Reserves ?? Array.Empty<DevelopingPlayer>())
        {
            var pl = Project(dp, PitcherRoleResolver.LeansPitcher(dp)
                ? FieldPosition.Pitcher : FieldPosition.CenterField);
            bench.Add(pl);
            TrackCaptain(dp, pl);
        }

        // 主将が出場登録（スタメン・先発・控え）に入っていなければ captainDp 自体が null（captainDp は登録済みの選手から探す）。
        // ベンチ外の主将は Team.Captain = null＝常時の底上げも伝令の効きも失う（設計書09 §8.2）。

        return new Team
        {
            Name = spec.Name,
            BattingOrder = order,
            PitcherSlot = spec.PitcherSlot,
            DhSlot = spec.DhSlot,
            StartingPitcher = startingPitcher,
            Reserves = TeamReserves.Merge(Array.Empty<Player>(), bench),
            Tactics = spec.Tactics,
            Captain = captainPlayer,
        };
    }

    private static readonly int PositionCount = Enum.GetValues(typeof(FieldPosition)).Length;

    /// <summary>
    /// 育成選手→試合用 Player 投影。野手能力は直写像、投手能力は PitcherAttributes へ。
    /// 怪我中は段階に応じた一律係数で能力ダウン（設計書03 §3.5「痛みを押しての出場」）。
    /// </summary>
    public static Player ToPlayer(DevelopingPlayer? dp, FieldPosition pos,
        InjuryCoefficients? injuryCoeff = null, FieldingCoefficients? fieldingCoeff = null,
        Players.PersonalityCoefficients? personalityCoeff = null, GrowthEventCoefficients? growthCoeff = null)
    {
        // 旧 asPitcher 引数は撤去した（issue #381）。投手として置くかは <paramref name="pos"/> が既に表しており、
        // 呼び出し側が両方を渡す形は「配置と役割がずれた選手」を作れてしまう＝#366 と衝突する。
        if (dp == null)
        {
            return new Player { Name = "選手", Position = pos };
        }

        // 性格④（設計書23 §1.2）: 姿勢の軸→試合効果スカラーを投影時に解決し Player へ焼き込む（ホットパスでの係数引き回し回避）。
        var pCoeff = personalityCoeff ?? new Players.PersonalityCoefficients();

        // 怪我の一律係数（健常=1.0）。表示層で乗算してから物理層変換に通す（パイプライン不変）。
        // スランプ中（設計書03 §5.5）は追加の一時係数（怪我より軽く、期間で解ける）。
        var injF = InjuryModel.PerformanceFactor(dp.Injury, injuryCoeff ?? new InjuryCoefficients());
        if (dp.SlumpWeeks > 0) injF *= (growthCoeff ?? new GrowthEventCoefficients()).SlumpPerformanceFactor;
        // 怪我の係数は掛け算＝今の物差し（物理Lv）で掛けて丸めてから表示Lvへ戻す（issue #1080。天井は 100+Δ）。
        int L(AbilityKind k) => LOf(dp.Level(k));
        int LOf(int level) => AbilityScale.Disp((int)MathUtil.Clamp(Math.Round(AbilityScale.Phys(level) * injF), 1, AbilityScale.PhysMax100));
        // スタミナは上限なし（issue #356）＝Lv100超の育成投手を試合用へ落とすとき100で頭打ちにしない。
        // 目安投球数（StaminaPitches）へは下でこの値を StaminaPitchesFromLevel に通す。
        int LStamina() => AbilityScale.Disp((int)Math.Max(1, Math.Round(AbilityScale.Phys(dp.Level(AbilityKind.Stamina)) * injF)));

        // 守備位置適性→実効守備力（設計書01 §1.1）。式は EffectiveFielding に集約（issue #371）。
        var fCoeff = fieldingCoeff ?? new FieldingCoefficients();
        // 全位置ぶんを持たせ、試合中に守る位置が変わったら就いた位置の値へ差し替える（Player.AtPosition・issue #2463）。
        var fieldingByPosition = new int[PositionCount];
        for (var i = 0; i < fieldingByPosition.Length; i++)
            fieldingByPosition[i] = AbilityScale.Disp((int)MathUtil.Clamp(
                Math.Round(EffectiveFielding.Raw(dp, (FieldPosition)i, fCoeff) * injF), 1, AbilityScale.PhysMax100));

        // 育成レイヤは全選手が投手5種レベル（球速/制球/スタミナ/キレ/球威）を隠し持つ。それを配置に関係なく
        // そのまま Pitching へ投影する（issue #209 Phase B → #381。二刀流スター＝隠し投手力の高い選手を再現）。
        // 新規乱数は引かない＝決定論・帯不変。
        var pitchRank = L(AbilityKind.PitchRank);
        // 表示の球種ランク（土台＋鍛えた分の平均・issue #2067）。鍛える球種を使っていなければ土台と同じ値＝従来と1ビット一致。
        // 球種ごとのキレ（Repertoire）の土台は共有の PitchRank のまま（鍛えた分は球種ごとに BuildRepertoire が足す）。
        var pitchRankShown = dp.PitchRankShown == dp.Level(AbilityKind.PitchRank) ? pitchRank : LOf(dp.PitchRankShown);
        var stuffLevel = L(AbilityKind.Stuff);
        var builtPitching = new PitcherAttributes
        {
            // 球速Level→km/h は PitcherAttributes に一箇所集約（不変条件#1）。相手校生成と同一の式。
            MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel(L(AbilityKind.Velocity)),
            Control = L(AbilityKind.Control),
            // スタミナ＝目安投球数（設計書02 §1.1e）。Level→球数の変換は一箇所に集約。上限なし（issue #356）。
            StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel(LStamina()),
            PitchRank = pitchRankShown,
            Repertoire = BuildRepertoire(dp, pitchRank, stuffLevel),
            // 投法（設計書02 §2.2・issue #1974）: 入部時に決まり固定。配置に関係なく全選手が持つ
            // （二刀流の隠し投手力と同じ流儀＝issue #209 Phase B→#381）。
            Style = dp.ThrowingStyle,
            // 球質タイプと当てた割合（issue #2535）: 継投の人選（ReliefScore）が地力で比べるための材料。
            Archetype = dp.Archetype,
            ArchetypeWeight = dp.ArchetypeWeight,
            // 投げ方の癖（issue #1975）: 投法と同じく入部時に決まり固定。物差しの外の物理量なので効きの入口は通さない。
            SpinTiltQuirkDeg = dp.SpinTiltQuirkDeg,
            ReleaseHeightOffsetM = dp.ReleaseHeightOffsetM,
            ReleaseSideOffsetM = dp.ReleaseSideOffsetM,
            ExtensionOffsetM = dp.ExtensionOffsetM,
            // 隠し能力（親 issue #2043）: 選手と同じものを写す（Player.WithHidden と同じ形）。
            Hidden = dp.Hidden,
        };
        // 投手として置くかで能力を作り分けない（issue #381）。材料は同じ隠しレベルなので、旧実装の
        // 「投手＝Pitching／野手＝LatentPitching」はどちらも同じ builtPitching を詰めていた＝値は完全に同一。

        return new Player
        {
            Name = dp.Name,
            SourceId = dp.Id,             // 成績集計の帰属キー（相手校の生成選手投影は Id 無し＝null のまま）
            UniformNumber = dp.UniformNumber,   // 背番号（0=ベンチ外/未割当・1〜=ベンチ入り）
            Grade = dp.Grade,                   // 学年（表示用・純データ）
            Position = pos,
            Throws = dp.Throws,
            Bats = dp.Bats,
            LeftExperiencePa = dp.LeftExperiencePa,   // 対左投手経験（設計書02 §2.3・issue #1072）
            LegLift = dp.LegLift,                     // 足の上げ方（表示専用・入部時に決まり固定）
            Phenom = dp.Phenom,                       // 怪物（隠しフラグ・issue #1468）
            Contact = L(AbilityKind.Contact),
            Power = L(AbilityKind.Power),
            LaunchTendency = dp.Level(AbilityKind.LaunchTendency), // 弾道は型属性（怪我で変わらない）
            Discipline = L(AbilityKind.Discipline),
            Speed = L(AbilityKind.Speed),
            ArmStrength = L(AbilityKind.ArmStrength),
            ThrowAccuracy = L(AbilityKind.ThrowAccuracy),
            Fielding = fieldingByPosition[(int)pos],
            FieldingByPosition = fieldingByPosition,
            Catching = L(AbilityKind.Catching),
            Bunt = L(AbilityKind.Bunt),
            Steal = L(AbilityKind.Steal),
            Baserunning = L(AbilityKind.Baserunning),
            Mental = dp.Mental,           // 精神系は怪我係数の対象外
            Leadership = dp.Leadership,
            Receptiveness = dp.Receptiveness,
            Diligence = dp.Diligence,
            Selflessness = dp.Selflessness,
            SelfGrowthJitter = dp.SelfGrowthJitter,
            BuntSuccessBonus = pCoeff.BuntSuccessBonus(dp.Selflessness),
            ChanceHitFactor = pCoeff.ChanceHitFactor(dp.Selflessness),
            Lead = dp.Lead,               // 捕手リード（設計書01 §2①）。怪我係数の対象外
            PitcherSense = dp.PitcherSense, // 投手センス（隠し・issue #1472）。怪我係数の対象外
            Skills = dp.Skills,           // スキルはフラグなので怪我係数の対象外
            Condition = FormModel.Quantize(dp.ConditionValue),
            ConditionValue = dp.ConditionValue,
            Injury = dp.Injury,
            InjuryResistance = dp.InjuryResistance, // 試合中の受傷判定用（観測系。物理層には流れない）
            Pitching = builtPitching,
            Hidden = dp.Hidden,   // 投手能力の写し（builtPitching.Hidden）と同じもの
        };
    }

    /// <summary>
    /// 育成レイヤの習得球種→試合用レパートリー（設計書02 §2.2）。
    /// ストレート必修＋習得変化球（ランク＝PitchRankレベル＋個体オフセット。育成で全球種が底上げされる）。
    /// Issue #274: ストレートの有効軸(Power)は球威(Stuff)レベルから設定する。
    /// <para>公開しているのは表示側（球種チャート）が同じ式で球種ごとのランクを出すため。UI で
    /// 「50＋オフセット×2」のような独自式を持つと、キレEの投手のチェンジアップがSと出る（2026-08-17 実害）。
    /// <paramref name="pitchRank"/>/<paramref name="stuffLevel"/> は呼び手が決める（試合用は怪我補正込み、
    /// 表示用は能力表と同じ素のレベル）。</para>
    /// </summary>
    public static IReadOnlyList<PitchSlot> BuildRepertoire(DevelopingPlayer dp, int pitchRank, int stuffLevel)
    {
        // ストレートの球威(Power)は育成能力「球威(Stuff)」から。
        // Sharpnessは将来拡張用に保持するが現在は未使用（ストレートの有効軸はPower）。
        var fastball = new PitchSlot
        {
            Type = Players.PitchType.Fastball,
            Power = stuffLevel,
            Sharpness = stuffLevel, // 将来拡張用（現在未使用）
        };
        var list = new List<PitchSlot>(1 + dp.LearnedPitches.Count) { fastball };
        foreach (var lp in dp.LearnedPitches)
        {
            list.Add(new PitchSlot
            {
                Type = lp.Type,
                // 範囲の切り詰めは今の物差しで（issue #1080。下限1・天井 100+Δ）＝表示Lvへ戻す。
                Power = AbilityScale.Disp((int)MathUtil.Clamp(AbilityScale.Phys(pitchRank) + lp.PowerOffset, 1, AbilityScale.PhysMax100)),
                // キレは土台＋生成・磨くのオフセット＋鍛えた分（issue #2067。鍛えていなければ0＝従来どおり）。
                Sharpness = AbilityScale.Disp((int)MathUtil.Clamp(AbilityScale.Phys(pitchRank) + lp.TotalSharpnessOffset, 1, AbilityScale.PhysMax100)),
            });
        }
        return list;
    }
}
