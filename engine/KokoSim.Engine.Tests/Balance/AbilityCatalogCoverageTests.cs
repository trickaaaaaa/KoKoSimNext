using System.Reflection;
using System.Text.RegularExpressions;
using KokoSim.Balance;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 能力の台帳の載せ忘れの検査（設計書25 §2.2・日常ループ）。新しい能力・特殊能力を足したのに台帳・掃引・設計書25 に
/// 書き忘れると、ここが赤くなる。<see cref="CoefficientsDefaultsConsistencyTests"/> の除外リストと同じ流儀＝
/// 掃引しないものは理由を添えて除外に載せる。除外したものが台帳に載った・プロパティが消えた場合も赤くなる（外し忘れ防止）。
/// </summary>
public class AbilityCatalogCoverageTests
{
    /// <summary>
    /// 台帳に載せないプロパティ（数値・数値のリスト・列挙。<c>型名.プロパティ名</c> → 理由）。能力でないもの・試合で効かないもの・
    /// 別の能力から焼き込む値・場面でだけ振るもの。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> ExcludedProperties = new Dictionary<string, string>
    {
        ["Player.SourceId"] = "選手の ID（能力ではない）",
        ["Player.UniformNumber"] = "背番号（表示用）",
        ["Player.Grade"] = "学年（表示用・能力ではない）",
        ["Player.LeftExperiencePa"] = "対左投手の経験の量（試合が積む経験・設計書02 §2.3）。読めるかは analytics-profile §5 で測る",
        ["Player.Leadership"] = "統率傾向は主将・伝令でだけ効く。掃引はバッテリーの相性の場面（battery_affinity）で振る",
        ["Player.SelfGrowthJitter"] = "自主成長の隠れた個人差（育成だけ・試合では効かない）",
        ["Player.BatterArchetypeIntensity"] = "打者の型の尖り方（生成用・物理では読まない）",
        ["Player.InjuryResistance"] = "怪我耐性（受傷判定だけ・物理の解決では読まない）",
        ["PitcherAttributes.ReactionVelocityOffsetKmh"] = "効きの入口（AbilityEffectCoefficients.Pitcher）が焼き込む値（能力ではない）",
        ["PitcherAttributes.NativeControl"] = "消耗で下がる前の制球（試合中に作る値・能力は Control）",
        ["PitcherAttributes.NativeMaxVelocityKmh"] = "疲れ・調子で動く前の最速（試合中に作る値・回転数の代表の球速に使う・issue #2250。能力は MaxVelocityKmh）",
        ["PitcherAttributes.PitchRank"] = "持ち球が空のときのストレートの代用だけ（能力は PitchSlot.Power／Sharpness）",
        ["Player.FieldingByPosition"] = "守備（fielding）を位置ごとに持ち直した値。自校の選手が持ち、守る位置が変わると AtPosition が Fielding へ差し替える（掃引は Fielding を振る）",
        ["Player.PositionAptitudes"] = "守備位置の適性。敵AIの守備位置入替の評価（DefensePlacement.ScoreAt）だけが読む・物理層は読まない。未掃引（試合中のAIの配置判断の効きは別に測る）",
        ["Player.Position"] = "守備位置（配置であって能力ではない・プレイヤーが決める）",
        ["Player.Throws"] = "利き腕（能力ではない属性）",
        ["Player.Bats"] = "打席の左右（能力ではない属性）",
        ["Player.Phenom"] = "怪物の隠しフラグ（才能外れ値の生成・育成用）。試合の解決では読まない",
        ["Player.BatterArchetype"] = "打者の型（生成用・物理では読まない）",
        ["Player.BatterArchetypeFocus"] = "打者の型の尖らせる能力（生成用・物理では読まない）",
        ["Player.LegLift"] = "足の上げ方（表示専用の個性・能力ではない）",
        ["Player.Injury"] = "怪我の段階（出場可否は試合の外で決まる・試合の解決では読まない）",
        ["PitcherAttributes.Style"] = "投法（上手／横手の種類であって能力の量ではない）。#1974 で回転軸の寄せ・横手のスライダーの回転・同じ側の見えにくさに効くが、効きは ThrowingStyleTests と #1974 の測定で見る（掃引の段に並ばない）",
        ["PitcherAttributes.SpinTiltQuirkDeg"] = "回転軸の癖（#1975）。見送り（記録のみ・#2078 オーナー決定 2026-12-05）: 結果への経路を作らない。記録（E3）だけ。厳密には打球角度に1σで0.02〜0.3°ほど効く（球種で打ち消し合う）",
        ["PitcherAttributes.ReleaseSideOffsetM"] = "リリースの横位置のずれ（#1975）。見送り（記録のみ・#2078 オーナー決定 2026-12-05）: 打者の左右と組まないと効かず、横手の見慣れなさ（#1974）・投手の左右の得意不得意（#2073）と同じ指標になる。記録（E8）と観測用の弾道だけが読む",
        ["PitcherAttributes.ArchetypeWeight"] = "球質タイプの上乗せを当てた割合（issue #2535）。継投の人選が地力で比べるための材料で、試合結果には影響しない",
        ["PitcherAttributes.Archetype"] = "球質タイプ。型の効果は球速・制球・キレへ焼き込み済みで、試合結果には影響しない",
        ["PitchSlot.Type"] = "球種（能力ではなく持ち球の種類。変化球の本数は掃引の場面で振る）",
    };

    /// <summary>
    /// 掃引しない特殊能力（→ 理由）。試合に効くのに掃引していないものは「未掃引」と書き、掃引を足したら外す。
    /// </summary>
    private static readonly IReadOnlyDictionary<Skill, string> UnsweptSkills = new Dictionary<Skill, string>
    {
        [Skill.PracticeLeader] = "試合では効かない（育成）",
        [Skill.RoleModel] = "試合では効かない（育成）",
        [Skill.Diligent] = "試合では効かない（育成）",
        [Skill.Lazy] = "試合では効かない（育成）",
        [Skill.Durable] = "試合では効かない（怪我）",
        [Skill.InjuryProne] = "試合では効かない（怪我）",
        [Skill.SlowStarter] = "試合では効かない（成長段階）",
    };

    private static readonly Type[] AbilityHolders = { typeof(Player), typeof(PitcherAttributes), typeof(PitchSlot) };

    /// <summary>能力を持つ型の、書き込める数値・数値のリスト・列挙のプロパティ（<c>型名.プロパティ名</c>）。</summary>
    private static IEnumerable<string> TrackedProperties()
        => AbilityHolders.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && IsTracked(p.PropertyType))
            .Select(p => $"{t.Name}.{p.Name}"))
            // 隠し能力の定義表（親 issue #2043）の行は1行ずつ能力（HiddenTraits.Id）。表から台帳へ自動で並ぶ。
            .Concat(HiddenTraitCatalog.All.Select(HiddenTraitCatalog.CoverName));

    private static bool IsTracked(Type t)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        return IsNumeric(u) || u.IsEnum || IsNumericList(u);
    }

    private static bool IsNumeric(Type u)
        => u == typeof(int) || u == typeof(double) || u == typeof(float) || u == typeof(long);

    private static bool IsNumericList(Type t)
        => t.IsGenericType && t.GetGenericArguments().Length == 1
           && typeof(System.Collections.IEnumerable).IsAssignableFrom(t)
           && IsNumeric(t.GetGenericArguments()[0]);

    [Fact]
    public void HiddenDisplayAbilities_MatchTheCatalogVisibility()
    {
        var hiddenIds = AbilityCatalog.All.Where(a => a.Visibility == AbilityVisibility.Hidden)
            .Select(a => a.Id).ToHashSet();
        Assert.Contains("launch", hiddenIds);
        Assert.Contains("discipline", hiddenIds);
        Assert.Contains("pitcher_stuff", hiddenIds);
        Assert.Contains("baserunning", hiddenIds);
        Assert.DoesNotContain("steal", hiddenIds);
        Assert.True(KokoSim.Engine.Season.AbilityKinds.IsHidden(KokoSim.Engine.Season.AbilityKind.LaunchTendency));
        Assert.True(KokoSim.Engine.Season.AbilityKinds.IsHidden(KokoSim.Engine.Season.AbilityKind.Discipline));
        Assert.True(KokoSim.Engine.Season.AbilityKinds.IsHidden(KokoSim.Engine.Season.AbilityKind.Stuff));
        Assert.True(KokoSim.Engine.Season.AbilityKinds.IsHidden(KokoSim.Engine.Season.AbilityKind.Baserunning));
        Assert.Equal(4, KokoSim.Engine.Season.AbilityKinds.All.Count(KokoSim.Engine.Season.AbilityKinds.IsHidden));
    }

    [Fact]
    public void EveryTrackedProperty_IsInTheCatalog_OrExcludedWithAReason()
    {
        var covered = AbilityCatalog.All.SelectMany(a => a.Covers).ToHashSet();
        var missing = TrackedProperties().Where(p => !covered.Contains(p) && !ExcludedProperties.ContainsKey(p)).ToList();
        Assert.True(missing.Count == 0,
            "能力の台帳（AbilityCatalog）に無い数値・リスト・列挙のプロパティ: " + string.Join(", ", missing)
            + "。能力なら台帳に1行足す（設計書25 §2.6）。能力でなければ理由を添えて ExcludedProperties に載せる");
    }

    [Fact]
    public void Exclusions_AreNotStale()
    {
        var all = TrackedProperties().ToHashSet();
        var covered = AbilityCatalog.All.SelectMany(a => a.Covers).ToHashSet();
        foreach (var (name, reason) in ExcludedProperties)
        {
            Assert.True(all.Contains(name), $"除外の {name} はもう無い（外す）");
            Assert.False(covered.Contains(name), $"除外の {name} は台帳に載った（外す）");
            Assert.False(string.IsNullOrWhiteSpace(reason), $"除外の {name} に理由が要る");
        }
    }

    [Fact]
    public void Catalog_IdsAreUnique_AndCoversNameRealProperties()
    {
        var ids = AbilityCatalog.All.Select(a => a.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var sweepIds = AbilitySweep.Conditions.Select(c => c.Id).ToList();
        Assert.Equal(sweepIds.Count, sweepIds.Distinct().Count());

        var all = TrackedProperties().ToHashSet();
        foreach (var a in AbilityCatalog.All)
        {
            Assert.NotEmpty(a.Covers);
            foreach (var c in a.Covers) Assert.True(all.Contains(c), $"{a.Id}: Covers の {c} は数値・リスト・列挙のプロパティではない");
            Assert.True(a.Low < a.High, $"{a.Id}: Low < High でない");
        }
    }

    [Fact]
    public void EveryCatalogAbility_IsSwept()
    {
        var sweep = AbilitySweep.Conditions.Select(c => c.Id).ToHashSet();
        foreach (var a in AbilityCatalog.All) Assert.Contains(a.Id, sweep);
    }

    /// <summary>当て方が空振りしていない＝低い側と高い側で、書き換えると言ったプロパティの<b>どれも</b>値が変わる。</summary>
    [Fact]
    public void EveryCatalogAbility_Apply_ChangesWhatItCovers()
    {
        var team = AbilitySweep.UniformTeam("自校");
        foreach (var a in AbilityCatalog.All)
        {
            var target = team.BattingOrder.Concat(team.Reserves).First(p => InScope(a.Scope, p));
            var low = a.Apply(target, a.Low);
            var high = a.Apply(target, a.High);
            var unchanged = a.Covers.Where(c => Read(low, c).SequenceEqual(Read(high, c))).ToList();
            Assert.True(unchanged.Count == 0, $"{a.Id}: 20 と 80 で {string.Join("/", unchanged)} が変わらない（当て方が空振り。Covers を直すか Apply で書き換える）");
        }
    }

    [Fact]
    public void EverySkill_IsSwept_OrExcludedWithAReason()
    {
        var swept = AbilitySweep.Skills.Select(s => s.Skill).ToHashSet();
        foreach (Skill s in Enum.GetValues(typeof(Skill)))
        {
            Assert.True(swept.Contains(s) || UnsweptSkills.ContainsKey(s),
                $"特殊能力 {s} が掃引（AbilitySweep.Skills）にも除外（UnsweptSkills）にも無い");
            Assert.False(swept.Contains(s) && UnsweptSkills.ContainsKey(s), $"特殊能力 {s} は掃引に載った（除外から外す）");
        }
    }

    /// <summary>
    /// 台帳の能力は、指標の期待が1つ以上あるか、known_defects に side: inert で載っているか、inert_exempt（均一チームでは効く状況が無い）に
    /// 理由つきで載っているかのどれか（設計書25 §2.2・段階3）。新しい能力を足して期待を書き忘れると赤くなる。
    /// </summary>
    [Fact]
    public void EveryCatalogAbility_HasAMetricExpectation_OrAReasonNotTo()
    {
        var t = KokoSim.Config.BalanceTargetsLoader.LoadAbilitySensitivityFromFile(TestData.Find("balance-targets.yaml"));
        var catalog = AbilityCatalog.All.Select(a => a.Id).ToHashSet();
        var missing = AbilityCatalog.All.Select(a => a.Id).Where(id =>
            !(t.Abilities.TryGetValue(id, out var e) && e.Metrics.Count > 0)
            && t.KnownDefects.All(d => d.Ability != id || d.Side != "inert")
            && !t.InertExempt.ContainsKey(id)).ToList();
        Assert.True(missing.Count == 0,
            "指標の期待が無い台帳の能力: " + string.Join(", ", missing)
            + "。balance-targets.yaml の ability_sensitivity.abilities.<id>.metrics に書く（値は ability-sweep --metrics の実測から）");
        foreach (var id in t.InertExempt.Keys) Assert.True(catalog.Contains(id), $"inert_exempt の {id} は台帳に無い");
        var sweep = AbilitySweep.Conditions.Select(c => c.Id).ToHashSet();
        foreach (var id in t.Abilities.Where(a => a.Value.Metrics.Count > 0).Select(a => a.Key))
            Assert.True(sweep.Contains(id), $"指標の期待がある {id} は掃引の条件に無い");
    }

    /// <summary>設計書25 §4 の見出し（`#`）か表の行（`|`）に、台帳の全 Id が出る（本文に出るだけでは通さない）。</summary>
    [Fact]
    public void DesignDoc_HasASectionForEveryCatalogAbility()
    {
        var path = Path.Combine(Path.GetDirectoryName(TestData.Find("balance-targets.yaml"))!,
            "..", "docs", "design", "design-25-ability-verification.md");
        var text = File.ReadAllText(path);
        var section = text[text.IndexOf("## 4.", StringComparison.Ordinal)..text.IndexOf("## 5.", StringComparison.Ordinal)];
        var structural = string.Join("\n", section.Split('\n').Where(l => l.StartsWith('#') || l.StartsWith('|')));
        var missing = AbilityCatalog.All.Select(a => a.Id)
            .Where(id => !Regex.IsMatch(structural, $@"(?<![a-z_]){Regex.Escape(id)}(?![a-z_])"))
            .ToList();
        Assert.True(missing.Count == 0, "設計書25 §4 に節が無い能力: " + string.Join(", ", missing));
    }

    /// <summary>
    /// 均一チームでは効く状況が無い特殊能力の下ごしらえが、効く場面を作れている（掃引が0個でも「場面が悪い」のでないと言える）:
    /// 精神的支柱は有無とも同じ主将が出場している・ムードメーカーは精神力が50未満で、緩和が効く側（負側）に入る。
    /// </summary>
    [Fact]
    public void SkillScenes_PutTheSkillWhereItActs()
    {
        KokoSim.Engine.Match.Game.Team Build(string id, double v)
        {
            var c = AbilitySweep.Conditions.Single(x => x.Id == id);
            var team = AbilitySweep.Mutate(AbilitySweep.UniformTeam("自校"), c.Scope, p => c.Apply(c.Prelude?.Invoke(p) ?? p, v));
            return c.TeamPrelude?.Invoke(team) ?? team;
        }
        var tactics = new KokoSim.Engine.Match.Tactics.TacticsCoefficients();
        var skills = new SkillCoefficients();

        var none = new KokoSim.Engine.Match.Game.TeamState(Build("skill_spiritual_pillar", 0));
        var pillar = new KokoSim.Engine.Match.Game.TeamState(Build("skill_spiritual_pillar", 1));
        Assert.NotNull(none.Captain);
        Assert.False(none.Captain!.Skills.Has(Skill.SpiritualPillar));
        Assert.True(pillar.Captain!.Skills.Has(Skill.SpiritualPillar));
        Assert.Equal(FieldPosition.Catcher, pillar.Captain.Position);
        Assert.True(pillar.CaptainPresenceMultiplier(tactics, skills) > none.CaptainPresenceMultiplier(tactics, skills));
        Assert.True(none.CaptainPresenceMultiplier(tactics, skills) > 1.0);

        var calm = new KokoSim.Engine.Match.Game.TeamState(Build("skill_moodmaker", 0));
        var mood = new KokoSim.Engine.Match.Game.TeamState(Build("skill_moodmaker", 1));
        Assert.Equal(0.0, calm.MitigationFor(offense: true, tactics, skills));
        Assert.True(mood.MitigationFor(offense: true, tactics, skills) > 0.0);
        var mental = Build("skill_moodmaker", 1).BattingOrder[0].Mental;
        Assert.True(mental + AbilityScale.Delta < 50, "ムードメーカーの緩和は精神力50未満（重圧の負側）にだけ効く");
    }

    private static bool InScope(AbilityScope scope, Player p) => scope switch
    {
        AbilityScope.Catcher => p.Position == FieldPosition.Catcher,
        AbilityScope.Pitchers => p.Position == FieldPosition.Pitcher,
        AbilityScope.Battery => p.Position is FieldPosition.Pitcher or FieldPosition.Catcher,
        _ => true,
    };

    /// <summary><c>型名.プロパティ名</c> の値（持ち球は全球種ぶん）。</summary>
    private static IEnumerable<object?> Read(Player p, string covered)
    {
        var (type, name) = (covered[..covered.IndexOf('.')], covered[(covered.IndexOf('.') + 1)..]);
        var values = type switch
        {
            nameof(Player) => new[] { typeof(Player).GetProperty(name)!.GetValue(p) },
            nameof(PitcherAttributes) => new[] { typeof(PitcherAttributes).GetProperty(name)!.GetValue(p.Pitching) },
            nameof(PitchSlot) => p.Pitching.EffectiveRepertoire.Select(s => typeof(PitchSlot).GetProperty(name)!.GetValue(s)).ToArray(),
            // 隠し能力は選手と投手能力の写しの両方（Player.WithHidden）。
            nameof(HiddenTraits) => new object?[] { p.Hidden.TryGet(name, out var hv) ? hv : null, p.Pitching.Hidden.TryGet(name, out var pv) ? pv : null },
            _ => throw new ArgumentException(covered),
        };
        return values.SelectMany(v => v is System.Collections.IEnumerable list and not string
            ? list.Cast<object?>().Prepend("list")   // 先頭の目印で「リストあり（空）」と null を分ける
            : new[] { v });
    }
}
