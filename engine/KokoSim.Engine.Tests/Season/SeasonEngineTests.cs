using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// Phase 3 DoD: 10年自動プレイが無エラー完走し、育成が起きロスターが定常化する。
/// イベント基盤が発火し、シミュレーションは決定論。
/// </summary>
public sealed class SeasonEngineTests
{
    internal static SeasonContext LoadContext()
    {
        var coeffPath = BalanceRegressionTests.FindDataFile("coefficients.yaml");
        var eventsPath = BalanceRegressionTests.FindDataFile("events.yaml");
        var b = CoefficientsLoader.LoadFromFile(coeffPath);
        return new SeasonContext
        {
            Training = b.Training,
            Roster = b.Roster,
            Events = EventsLoader.LoadFromFile(eventsPath),
        };
    }

    [Fact]
    public void TenYearCareer_CompletesWithoutError()
    {
        var summary = SeasonEngine.Run(10, LoadContext(), new Xoshiro256Random(42));
        Assert.Equal(10, summary.Years.Count);
    }

    [Fact]
    public void Roster_ReachesSteadyState()
    {
        var summary = SeasonEngine.Run(10, LoadContext(), new Xoshiro256Random(42));
        // 3年生3学年ぶん（各10人前後）で概ね25〜35人に定常化。
        var lastYear = summary.Years[^1];
        Assert.InRange(lastYear.RosterCount, 22, 38);
    }

    [Fact]
    public void GraduatingPlayers_ImprovedOverIntakeBaseline()
    {
        var summary = SeasonEngine.Run(10, LoadContext(), new Xoshiro256Random(42));
        // 新入生の中核初期値は約32。卒業生（3年間育成）はそれを上回るはず。
        var graduatingAverages = summary.Years
            .Where(y => y.GraduatingAvgLevel > 0)
            .Select(y => y.GraduatingAvgLevel)
            .ToList();
        Assert.NotEmpty(graduatingAverages);
        Assert.True(graduatingAverages.Average() > 33.0,
            $"卒業生平均 {graduatingAverages.Average():F1} が初期値32を上回らない");
    }

    [Fact]
    public void HigherBudgetMinutes_RaisesGraduatingAverage()
    {
        // 施設で練習時間(budget)を増やすと、卒業生の平均能力が上がる（要件4の統合検証）。
        var baseCtx = LoadContext();
        var richCtx = baseCtx with { BudgetMinutes = baseCtx.Training.DefaultBudgetMinutes * 3 / 2 }; // 1.5倍

        double GradAvg(SeasonContext ctx) => SeasonEngine.Run(10, ctx, new Xoshiro256Random(42))
            .Years.Where(y => y.GraduatingAvgLevel > 0).Average(y => y.GraduatingAvgLevel);

        Assert.True(GradAvg(richCtx) > GradAvg(baseCtx),
            "練習時間を増やしても卒業生平均が上がらない");
    }

    [Fact]
    public void Fame_Unset_MatchesLegacyBehavior()
    {
        // 不変条件#2: Fame未注入（既定null）は従来のシムと1ビット一致する。
        var ctx = LoadContext();
        var withoutFameField = SeasonEngine.Run(10, ctx, new Xoshiro256Random(42));
        var withNullFame = SeasonEngine.Run(10, ctx with { Fame = null }, new Xoshiro256Random(42));
        for (var i = 0; i < withoutFameField.Years.Count; i++)
        {
            Assert.Equal(withoutFameField.Years[i].RosterCount, withNullFame.Years[i].RosterCount);
            Assert.Equal(withoutFameField.Years[i].AvgLevelRegulars, withNullFame.Years[i].AvgLevelRegulars, 9);
        }
    }

    [Fact]
    public void HigherFame_RaisesGraduatingAverage()
    {
        // 「勝つ→名声→良い新入生」の正フィードバック（issue #127）。名声が高いほど卒業生平均が上がる。
        var baseCtx = LoadContext();
        var famousCtx = baseCtx with { Fame = 100 };

        double GradAvg(SeasonContext ctx) => SeasonEngine.Run(10, ctx, new Xoshiro256Random(42))
            .Years.Where(y => y.GraduatingAvgLevel > 0).Average(y => y.GraduatingAvgLevel);

        Assert.True(GradAvg(famousCtx) > GradAvg(baseCtx with { Fame = 0 }),
            "名声を上げても卒業生平均が上がらない");
    }

    [Fact]
    public void Events_Fire()
    {
        var summary = SeasonEngine.Run(10, LoadContext(), new Xoshiro256Random(42));
        Assert.True(summary.TotalEventsFired > 0);
    }

    [Fact]
    public void Simulation_IsDeterministic()
    {
        var ctx = LoadContext();
        var a = SeasonEngine.Run(10, ctx, new Xoshiro256Random(7));
        var b = SeasonEngine.Run(10, ctx, new Xoshiro256Random(7));
        for (var i = 0; i < a.Years.Count; i++)
        {
            Assert.Equal(a.Years[i].RosterCount, b.Years[i].RosterCount);
            Assert.Equal(a.Years[i].AvgLevelRegulars, b.Years[i].AvgLevelRegulars, 6);
            Assert.Equal(a.Years[i].EventsFired, b.Years[i].EventsFired);
        }
    }

    [Fact]
    public void Run_MatchesGolden_AfterAdvanceYearExtraction()
    {
        // issue #535: 年度替わりロジックを RosterLifecycle.AdvanceYear へ切り出した前後で SeasonEngine.Run の
        // 出力が1ビット一致することを固定する。
        // AdvanceYear が SeasonEngine の消費する乱数列・進級・卒業・新入生を1つでも変えれば、この表が割れる。
        // 採り直し履歴:
        //   issue #578 Step 2（球速のバリューを2倍・whiff_intercept で平均三振率は据え置き）で
        //     実戦成長の入力が変わるため再採取。
        //   issue #613（設備・資金イベントを3件新設）/ #615（練習効率イベントを3件新設）で
        //     **週次抽選のプールと重み合計が変わる**ため再採取。
        //     イベント表への追加は必ずここを割る（＝どの週に何が当たるかが動く）。data/events.yaml に
        //     Random/Choice を足したら、この表は採り直す前提で考える。
        //   2026-08-15（案D: base_main_exp 85→130・level_up_growth 1.05→1.04・身体系の名声連動）で
        //     育成の到達レベルが変わるため再採取。乱数消費列（部員数・イベント数）は不変で、レベルの列だけ動いた。
        //   2026-08-16（issue matchup-gap-saturation-k-rate: 投打差の soft-cap／fatigue-gradual-before-threshold:
        //     消耗カーブ／本格派の制球オフセット −12→−7）で実戦成長の入力（試合結果）が変わるため再採取。
        //     部員数・イベント数は不変で、レベルの列だけ動いた。
        //   2026-08-18（issue pitcher-barely-affects-contact-quality: 投手の打球品質寄与 ×3＋球質タイプのオフセット再校正
        //     ＋quality_mean 0.63。同日の本塁打判定の正し／初速上限は年次の列を動かさなかった）で再採取。
        //     部員数・イベント数は不変で、レベルの列だけ動いた。
        //   2026-10-26（#684 投打の両立素質: 新入生の専門外の中心係数が一部の選手で上がる）で再採取。
        //     部員数・イベント数は不変（専用Forkで主RNG列を乱さない）で、レベルの列だけ動いた。
        //   2026-10-28（#694 成長イベントの拡充: 覚醒 0.0015→0.007・大覚醒/伸びしろアップ/新球種を新設）で再採取。
        //     成長イベントは専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（+0.1〜0.2）。
        //   2026-10-29（#680 練習計画の既定を全員バランス型へ: 投手らしさの判定で投手お任せ/野手お任せを選ばない）で再採取。
        //     部員数・イベント数は不変で、レベルの列だけ動いた（−1〜−3。全員に投球が混ざり、投手寄りは球速・変化球が減る）。
        //   2026-11-10（issue #866: 成長タイプの分野別化。能力の分野ごとに成長段階係数が別タイプで掛かるため）で再採取。
        //     新入生の分野別タイプ抽選は専用Fork＝主RNG列は不変で、部員数・イベント数は不変。レベルの列だけ動いた。
        //   2026-11-12（issue #865: 育成式の改定。training.base_main_exp 130→290・roster.intake_drop 12（練習で伸びる
        //     能力だけ入学時を下げる）・技能の才能上限 +20・施設の効き×0.35。部員数・イベント数は不変（練習・新入生生成は
        //     主RNG列を乱さない既存経路）で、レベルの列だけ動いた。
        //   2026-11-14（issue #908: 球質タイプに尖った3型＝剛腕/精密機械/変化球の魔術師を各3%追加。剛腕の制球は割合）で再採取。
        //     型の抽選は専用Fork＝部員数・イベント数は不変で、7〜10年目のレベルの列だけ動いた（新入生の一部の型が変わる）。
        //   2026-11-14（issue #907: 特殊能力の見直し＝打撃系・投手系スキルの追加/削除と付与確率 play_skill_prob）で再採取。
        //     スキル抽選は専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（スキルの持ち方と試合結果が変わる）。
        //   2026-11-14（issue #932: 性格の4軸化。自主成長が旧 PersonalityFactor（タイプ中心＋σ0.06）から勤勉さの軸の式へ、
        //     指導の入りやすさが素直さの軸の式へ）で再採取。部員数・イベント数は不変（主RNGの消費数は保った）で、レベルの列だけ動いた。
        //     同日 Q44 決着（16タイプが3%以上出るよう種を5つ追加・代表値を4つ調整）で再採取。部員数・イベント数は不変。
        //     同日 Q47 決着（自主成長に勤勉さとは別の隠れた個人差 σ0.055 を足す。性格の Fork の末尾で引く）で再採取。
        //     主RNGの列・部員数・イベント数は不変で、レベルの列だけ動いた（自主成長の個人差が戻った分）。
        //     ※ この golden は 2026-11-14 の性格 PR を main（#907 特殊能力の見直し）へ載せ直した上で採った。
        //   2026-11-15（issue #976 追補: フェンス際の回収に跳ね返りの処理の秒を乗せた＝試合結果が変わり実戦成長の入力が動く）で再採取。
        //     部員数・イベント数は不変で、7〜9年目のレベルの列だけ動いた（同日の剛腕のキレ +30→+3 はこの表を動かさない）。
        //   2026-11-23（issue #1409: 守備練習→捕球の副効果倍率 0.4→0.7）で再採取。部員数・イベント数は不変で、レベルの列だけ動いた。
        //   2026-11-23（issue #1204: 成長イベントを練習時間の入っている分野に絞る。夏の引退後の3年は練習しないので起きなくなる）
        //     で再採取。部員数・イベント数は不変で、レベルの列だけ動いた。
        //   2026-11-23（issue #1222: シムを実ゲームの経路へ揃える＝新入生へ安定Idを振り練習リーダー/お手本が効く・
        //     道具/医務室の効果を施設から解決・引退した3年に週次の調子/怪我/成長を回さない）で再採取。
        //     部員数・イベント数は不変（調子/怪我/成長は専用Fork）で、レベルの列だけ動いた。
        //   2026-11-23（issue #1224: お任せプリセットから休養枠を外した＝配分が budget ちょうどになり育成時間が約1〜2割増える）で再採取。
        //     部員数・イベント数は不変で、レベルの列だけ動いた。
        //   2026-11-23（issue #1326: 体質系の正負ペア＝故障しにくい⇔ケガしやすい・練習熱心⇔サボり癖を同時に持たない）で再採取。
        //     スキル抽選は専用Fork＝部員数・イベント数は不変で、6〜9年目のレベルの列だけ動いた。
        //   2026-11-23（issue #1471: 特殊能力の後天習得・克服＝覚醒で有益スキル・年度替わりにサボり癖/ケガしやすいを克服）で再採取。
        //     判定は専用Fork＝部員数・イベント数は不変で、5〜10年目のレベルの列だけ動いた（サボり癖の克服で経験値効率が戻る分）。
        //     同日 Q58 決着（学年の克服を勤勉さに連動。守備/走塁の覚醒には付けない）で再採取。部員数・イベント数は不変。
        //   2026-11-23（issue #1472: 投手センスを能力に。投手系の伸びやすさ・配球の選び分け・盗塁の読みに効く）で再採取。
        //     センスは生成時の一時値を持たせただけ＝部員数・イベント数は不変で、レベルの列だけ動いた。
        //     同日 オーナー判断（投手系の伸びの傾き 0.012→0.03・倍率0.5〜1.0＝上乗せせず下だけ効かせる）で再採取。部員数・イベント数は不変。
        //   2026-11-24（issue #1523: 投手センスを球速の土台から切り離し、全員に独立の乱数で引く＝投手系の伸びの倍率が全員で変わる）で再採取。
        //     センスは専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（±0.3）。
        //   2026-11-26（issue #1489: 特殊能力「スロースターター」を足す＝練習の成長段階係数を後ろへ寄せる体質スキル）で再採取。
        //     スキル抽選は専用Forkの末尾に1回足しただけ＝部員数・イベント数は不変で、レベルの列だけ動いた（±0.1）。
        //   2026-11-28（issue #1731: 固定イベントの draft_meeting を廃止＝ドラフトの会話は指名の確定で1場面だけ積む）で、毎年のイベント数だけ -1。
        //     固定イベントは抽選も乱数も引かない＝部員数・レベルの列は不変。
        //   2026-11-28（issue #1792: 投手寄りかどうかを守備位置適性ではなく実際の投手能力で判定し直す）で再採取。
        //     判定は乱数を使わない純粋な比較＝部員数・イベント数は不変。「投手」「野手」の振り分けが変わるので
        //     レギュラー（野手9人）の平均Lvの列だけ動いた（卒業生の平均Lvは変わらない年がある＝投手の卒業が無かった年）。
        //   2026-12-03（issue #1974: サイドスローを有効化。入部時に専用Forkで一定割合を横手にし、最高球速Levelを
        //     下げる）で再採取。抽選は専用Fork＝主RNG非消費・部員数/イベント数は不変。横手に当たった投手の
        //     球速が下がった年だけレギュラー平均Lvの列が動いた（Year10のみ。他年はこの seed では横手が
        //     レギュラーに回らなかったため不変）。#1988（剛腕の調整）の採り直しの後に載せ直した。
        //   2026-12-04（issue #1988: 制球50超の効きを強め、剛腕の制球の割合 0.55→0.58・キレ +3→+30）で再採取。
        //     型の抽選は専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（3・4・5・7・8・9年目、+0.1〜0.3）。
        //   2026-12-06（issue #2066: 能力ごとの伸びやすさ。見える・練習で伸びる能力1つずつに個体差の倍率
        //     （既定±15%程度）を振り、投手は型・打者はミート/パワー軸へ弱く寄せる）で再採取。生成は専用Fork
        //     （0x2066）＝主RNG非消費・部員数/イベント数は不変で、レベルの列だけ動いた（±0.4以内）。
        //   2026-12-06（issue #2085: バランス型＝練習計画を組まない選手の既定に球速練習20分・変化球練習10分を足す
        //     （土台は打撃90→70・投げ込み50のまま・遠投40→30））で再採取。練習は乱数を使わない＝部員数・イベント数は不変で、
        //     レベルの列だけ動いた（野手の能力に回る時間が減った分、レギュラー −0.3〜−1.7・卒業生 −0.3〜−2.4。8年目の卒業生だけ +0.5）。
        //   2026-12-06（issue #2090: 特殊能力「クセ球」を外す＝生成の投手系プールと覚醒・実戦の投手系の候補から1つ減る）で再採取。
        //     スキル抽選は専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（スキルの持ち方と試合結果が変わる・±0.9以内）。
        //   2026-12-07（issue #2086: 1メニューが週の6割以上なら exp×1.2・才能上限に届いた後の exp を同じ分野の次の長所へ回す）
        //     で再採取。練習は乱数を使わない＝部員数・イベント数は不変で、
        //     レベルの列だけ動いた（上限の後の exp が捨てられなくなった分 +0.0〜+0.3）。
        //   2026-12-07（issue #2044: スイングスピード＝打者の隠し能力を足し、特殊能力「速球打ち」を外す）で再採取。
        //     生成は専用Fork（0x2044）・スキル抽選も専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた
        //     （スキルの持ち方と試合結果が変わる・±0.6以内）。
        //   2026-12-07（issue #2046: 積極性＝打者の隠し能力を足し、特殊能力「初球から振る」を外す）で再採取。
        //     生成は専用Fork（0x2046）＝部員数・イベント数は不変で、レベルの列だけ動いた
        //     （初球・0〜1ストライクの振り方と試合経験の伸びが変わる・±0.8以内）。
        //   2026-12-09（issue #2048: 変化球対応＝打者の隠し能力を足し、特殊能力「変化球打ち」を外す）で再採取。
        //     生成は専用Fork（0x2048）・スキル抽選も専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた
        //     （変化球への対応と実戦経験の伸びが変わる・±1.5以内）。
        //   2026-12-10（issue #2250: 回転数を球速に比例させ、球質タイプの配分（本格・軟投・精密・剛腕の球速／制球／キレの上乗せ）を測り直す）で再採取。
        //     型の抽選は専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（±0.9以内）。
        //   2026-12-11（issue #2263: ストレートの回転数を上の端で頭打ち・剛腕のキレ +3→+28）で再採取。
        //     型の抽選は専用Fork＝部員数・イベント数は不変で、レベルの列だけ動いた（3・4・5・7・8・9年目、+0.1〜0.3）。
        //   2026-12-24（issue #2530: 怪我中の週は覚醒・新球種などの成長イベントを起こさない）で再採取。
        //     怪我で休んだ選手のイベントが外れて乱数の流れが変わり、6・7・8・10年目のレベルだけ動いた（±0.2以内）。部員数・イベント数は不変。
        //   2026-12-24（issue #2531: 引退した3年の練習リーダー/お手本が後輩の練習に効かない＝実ゲームと同じ）で再採取。
        //     乱数は使わない＝部員数・イベント数は不変で、レベルの列だけ動いた（−0.03〜−0.17）。
        //     値は #2530 と #2531 の両方が入った状態で採った。
        //   2026-12-24（issue #2535: 自校の投手も球質タイプの上乗せを差し引いて比べる）で再採取。
        //     部員数・イベント数は不変で、3〜6年目のレベルの列だけ動いた（#2530・#2531 の上で採った値）。投手寄り判定が変わった選手は、平均に数える能力の組が替わる:
        //     4年目 −0.06＝技巧派1人が投手側に残り本格派1人が野手側へ／6年目 −0.59＝技巧派1人が投手側に残る。3年目・5年目の卒業生の +0.02〜0.03 は成長イベントが1回増えた1人の分。
        // （物理層・育成式・イベント表を意図して変えたときだけ採り直す。#535 の性質は不変）
        var golden = new (int Year, int Roster, double Reg, double Grad, int Events)[]
        {
            (1, 11, 0, 0, 28),
            (2, 21, 44.73030303030302, 0, 22),
            (3, 30, 46.83968253968254, 0, 31),
            (4, 29, 45.612280701754386, 46.66666666666667, 32),
            (5, 29, 44.95438596491228, 49.06, 29),
            (6, 30, 44.160000000000004, 45.333333333333336, 34),
            (7, 29, 43.99166666666667, 46.67666666666666, 33),
            (8, 28, 43.357894736842105, 44.626666666666665, 31),
            (9, 26, 42.97407407407408, 45.016666666666666, 32),
            (10, 29, 43.44705882352941, 43.01111111111111, 32),
        };

        var summary = SeasonEngine.Run(10, LoadContext(), new Xoshiro256Random(20260808));
        Assert.Equal(golden.Length, summary.Years.Count);
        for (var i = 0; i < golden.Length; i++)
        {
            var g = golden[i];
            var y = summary.Years[i];
            Assert.Equal(g.Year, y.Year);
            Assert.Equal(g.Roster, y.RosterCount);
            // 平均Lvは表示Lv（issue #1080: 今の物差し −Δ）。golden は今の物差しの値＝育成は物差しによらず同じ。
            Assert.Equal(g.Reg, g.Reg == 0 ? y.AvgLevelRegulars : y.AvgLevelRegulars + KokoSim.Engine.Players.AbilityScale.Delta, 12);
            Assert.Equal(g.Grad, g.Grad == 0 ? y.GraduatingAvgLevel : y.GraduatingAvgLevel + KokoSim.Engine.Players.AbilityScale.Delta, 12);   // 卒業生なし＝0
            Assert.Equal(g.Events, y.EventsFired);
        }
    }

    [Fact]
    public void EventScheduler_LoadsFromYaml()
    {
        var events = EventsLoader.LoadFromFile(BalanceRegressionTests.FindDataFile("events.yaml"));
        Assert.NotEmpty(events);
        Assert.Contains(events, e => e.Id == "summer_camp");
    }
}
