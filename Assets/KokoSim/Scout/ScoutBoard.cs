using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Scout
{
    /// <summary>スカウト画面の操作（押されたら呼ぶ先）。</summary>
    public sealed class ScoutBoardActions
    {
        public Action<ScoutTab> SelectTab = _ => { };
        public Action<int> SelectField = _ => { };
        public Action Contract = () => { };
        /// <summary>候補の表の行（<see cref="ScoutView.Rows"/> の添字）。</summary>
        public Action<int> Pick = _ => { };
        public Action<int> Visit = _ => { };
    }

    /// <summary>
    /// スカウト画面の組み立て（設計書06 §3.6・2026-12-29 オーナー決定「B 枠と表」）。
    /// 上の帯と、時期で入れ替わる本体（<see cref="ScoutMode"/>）を作る。状態は持たない。
    /// </summary>
    public static class ScoutBoard
    {
        /// <summary>枠のカードに並べる足あとの数。これより多い訪問は回数を添える。</summary>
        private const int VisitMarks = 3;

        /// <summary>契約していないときに、段ごとの見え方を示すランク（実在の候補ではない）。</summary>
        private static readonly Tier[] SampleAxes = { Tier.B, Tier.C, Tier.E, Tier.D };
        private static readonly Tier[] SampleAbilities =
            { Tier.A, Tier.C, Tier.C, Tier.D, Tier.F, Tier.E, Tier.D, Tier.D, Tier.E, Tier.C, Tier.B };

        /// <summary>契約の段の見え方に並べる個別能力の名前。並びは <see cref="ProspectRow.Abilities"/> と同じ。</summary>
        private static readonly string[] SampleAbilityNames =
            { "ミート", "パワー", "走力", "盗塁", "守備", "捕球", "送球", "球速", "制球", "キレ", "スタミナ" };

        // ── 上の帯 ─────────────────────────────────────────
        public static void FillBand(VisualElement band, ScoutView v, ScoutBoardActions on)
        {
            if (band == null) return;
            band.Clear();
            if (v.HasScouting)
            {
                var seg = Box("sc-seg");
                seg.Add(Tab("候補", ScoutTab.Candidates, v, on));
                seg.Add(Tab("入部予定者", ScoutTab.Incoming, v, on));
                band.Add(seg);

                var slots = Box("sc-band__item");
                slots.Add(Text("枠", "sc-band__key", "f-body-bd"));
                for (var i = 0; i < v.Slots; i++) slots.Add(Icon(i < v.SlotsUsed ? "slot-on" : "slot-off", "band"));
                slots.Add(Text(v.SlotsUsed.ToString(), "sc-band__num", "f-num-bd"));
                slots.Add(Text(" / " + v.Slots + "人", "sc-band__unit", "f-body"));
                band.Add(slots);
                band.Add(BandItem("探す分野", v.FieldOptions[v.FieldIndex]));
                var net = BandItem("スカウト網", "Lv" + v.Level);
                net.Insert(1, Icon("net-" + v.Level, "net"));
                band.Add(net);
            }
            else
            {
                band.Add(Text("スカウト", "sc-band__title", "f-display"));
            }
            band.Add(Box("sc-spacer"));

            band.Add(Text(v.CountdownLabel, v.WeeksLeft > 0 ? "sc-band__key" : "sc-band__val", "f-body-bd"));
            if (v.WeeksLeft <= 0) return;
            band.Add(Text(v.WeeksLeft.ToString(), "sc-band__weeks", "f-display"));
            band.Add(Text("週", "sc-band__wk", "f-body-bd"));
            var ticks = Box("sc-ticks");
            var now = v.WeeksTotal - v.WeeksLeft;
            for (var i = 0; i < v.WeeksTotal; i++)
                ticks.Add(Box(i < now ? "sc-tick sc-tick--done" : i == now ? "sc-tick sc-tick--now" : "sc-tick"));
            band.Add(ticks);
        }

        private static Button Tab(string text, ScoutTab tab, ScoutView v, ScoutBoardActions on)
        {
            var b = new Button(() => on.SelectTab(tab)) { text = text, name = "sc-tab-" + tab.ToString().ToLowerInvariant() };
            b.AddToClassList("sc-seg__opt");
            b.AddToClassList("f-body-bd");
            b.EnableInClassList("sc-seg__opt--on", v.Tab == tab);
            return b;
        }

        private static VisualElement BandItem(string key, string value)
        {
            var item = Box("sc-band__item");
            item.Add(Text(key, "sc-band__key", "f-body"));
            item.Add(Text(value, "sc-band__val", "f-body-bd"));
            return item;
        }

        // ── 本体 ───────────────────────────────────────────
        public static void FillBody(
            VisualElement body, ScoutView v, IReadOnlyList<int> cards, int picked, string notice, ScoutBoardActions on)
        {
            if (body == null) return;
            body.Clear();
            switch (v.Mode)
            {
                case ScoutMode.Contract: FillContract(body, v, on); break;
                case ScoutMode.Waiting: FillWaiting(body, v, on); break;
                case ScoutMode.Candidates:
                    body.Add(SlotCardRow(v, cards, picked, notice, on));
                    body.Add(CandidateTable(body, v, picked, on));
                    break;
                case ScoutMode.Incoming: body.Add(IncomingTable(v)); break;
                default:
                    var empty = Box("sc-panel sc-panel--empty");
                    empty.Add(UiComponents.EmptyState("入部予定者は3月に決まります"));
                    body.Add(empty);
                    break;
            }
        }

        // ── 候補: 枠のカード ──────────────────────────────────
        private static VisualElement SlotCardRow(
            ScoutView v, IReadOnlyList<int> cards, int picked, string notice, ScoutBoardActions on)
        {
            var row = Box("sc-cards");
            for (var i = 0; i < cards.Count; i++)
            {
                VisualElement card;
                if (cards[i] >= 0)
                {
                    card = SlotCard(v, cards[i], cards[i] == picked, cards[i] == picked ? notice : "", on);
                }
                else
                {
                    card = Box("sc-card sc-card--empty");
                    card.Add(Icon("slot-off", "vacant"));
                    card.Add(Text("空き", "sc-card__vacant", "f-minor"));
                }
                card.EnableInClassList("sc-card--last", i == cards.Count - 1);
                row.Add(card);
            }
            return row;
        }

        private static VisualElement SlotCard(ScoutView v, int index, bool isPicked, string notice, ScoutBoardActions on)
        {
            var r = v.Rows[index];
            var card = Box("sc-card");
            // まだ訪問していない子（選んだだけ）は、見出しを白地にして口説いている子と分ける
            card.EnableInClassList("sc-card--fresh", !r.Targeted);

            var hd = Box("sc-card__hd");
            hd.Add(Text(r.Name, "sc-card__name", "f-display"));
            hd.Add(Text(r.Hometown + "・" + r.DistanceWord, "sc-card__from", "f-body-bd"));
            card.Add(hd);

            var body = Box("sc-card__body");
            card.Add(body);
            if (r.HasEstimate)
            {
                var axes = Box("sc-card__axes");
                for (var a = 0; a < ScoutState.Axes.Length; a++)
                {
                    var cell = Box("sc-card__axis");
                    cell.Add(Text(ScoutState.Axes[a], "sc-card__axisname", "f-body-bd"));
                    cell.Add(Rank(AxisTier(r.Estimate, a), 32));
                    axes.Add(cell);
                }
                body.Add(axes);
            }
            else
            {
                body.Add(Text(r.Blurb, "sc-card__blurb", "f-body"));
            }

            var line = Box("sc-card__line");
            line.Add(Text(r.CareerPathWord + "志向", "sc-card__path", "f-body-bd"));
            line.Add(Box("sc-spacer"));
            line.Add(Text("競合", "sc-card__rivalkey", "f-body"));
            line.Add(Rank(r.RivalGrade, 22));
            line.Add(Text(r.RivalWord, "sc-card__rival", "f-body-bd"));
            body.Add(line);

            var met = !string.IsNullOrEmpty(r.ResponseSentence);
            var resp = Box("sc-card__line sc-card__line--resp");
            resp.Add(Text(met ? r.ResponseSentence : "まだ会っていない", "sc-card__resp", met ? "f-body-bd" : "f-minor"));
            resp.Add(Box("sc-spacer"));
            if (!string.IsNullOrEmpty(notice)) resp.Add(Text(notice, "sc-card__notice", "f-body-bd"));
            body.Add(resp);
            body.Add(Box("sc-spacer"));

            var foot = Box("sc-card__foot");
            var done = Box("sc-card__done");
            done.Add(VisitSteps(r.Visits));
            if (!string.IsNullOrEmpty(r.PromiseLabel)) done.Add(UiComponents.PromiseTag(r.PromiseLabel, false));
            foot.Add(done);
            foot.Add(Box("sc-spacer"));
            if (r.Decided)
            {
                foot.Add(Text(r.Succeeded ? "入部が決まった" : "他校へ行った", "sc-card__result", r.Succeeded ? "f-body-bd" : "f-minor"));
            }
            else
            {
                var visit = new Button(() => on.Visit(index)) { text = "訪問する " + r.VisitCost.ToString("0") + "万" };
                visit.AddToClassList("sc-visit");
                visit.AddToClassList("f-body-bd");
                visit.SetEnabled(v.InScoutSeason);
                foot.Add(visit);
            }
            body.Add(foot);

            if (isPicked) card.Add(Frame("sc-frame"));
            return card;
        }

        // ── 候補: 表 ────────────────────────────────────────
        /// <summary>
        /// 4つの力を隣どうしに集めて主役にする。個別能力は表に全部は並べず、右端に「得意」2つだけを出し、
        /// 残りは行に乗せたときの内訳（<see cref="ShowPeek"/>）に回す（2026-12-29 オーナー決定）。
        /// </summary>
        private static VisualElement CandidateTable(VisualElement body, ScoutView v, int picked, ScoutBoardActions on)
        {
            var panel = Box("sc-panel");
            panel.AddToClassList("sc-panel--tier" + v.ReportTier);

            var head = Box("sc-thead");
            head.Add(Text("候補", "sc-c-name sc-th--lead", "f-display"));
            head.Add(Text("投打", "sc-c-hand sc-th", "f-body-bd"));
            head.Add(Text("出身", "sc-c-home sc-th", "f-body-bd"));
            if (v.ReportTier >= 2)
            {
                var axes = Box("sc-axes");
                foreach (var a in ScoutState.Axes) axes.Add(Text(a, "sc-ax sc-th sc-th--axis", "f-body-bd"));
                head.Add(axes);
            }
            head.Add(Text("進路", "sc-c-path sc-th", "f-body-bd"));
            head.Add(Text("競合", "sc-c-rival sc-th", "f-body-bd"));
            head.Add(Text("寸評", "sc-c-blurb sc-th", "f-body-bd"));
            if (v.ReportTier >= 3) head.Add(Text("得意", "sc-c-best sc-th", "f-body-bd"));
            panel.Add(head);

            for (var i = 0; i < v.Rows.Count; i++) panel.Add(CandidateRow(body, v, i, i == picked, on));
            return panel;
        }

        private static VisualElement CandidateRow(
            VisualElement body, ScoutView v, int index, bool isPicked, ScoutBoardActions on)
        {
            var r = v.Rows[index];
            var row = Box("sc-row");
            row.name = "sc-row-" + index;
            row.EnableInClassList("sc-row--chase", r.Targeted);

            row.Add(Fit(r.Name, "sc-c-name", "sc-name", "f-display"));
            row.Add(Text(r.Handedness, "sc-c-hand", "f-body"));
            row.Add(Text(r.Hometown, "sc-c-home", "f-body-bd"));
            if (v.ReportTier >= 2)
            {
                var axes = Box("sc-axes sc-axes--zone");
                for (var a = 0; a < ScoutState.Axes.Length; a++)
                {
                    var cell = Box("sc-ax");
                    cell.Add(Rank(AxisTier(r.Estimate, a), 30));
                    axes.Add(cell);
                }
                row.Add(axes);
            }
            row.Add(Text(r.CareerPathWord, "sc-c-path", "f-body-bd"));
            var rival = Box("sc-c-rival");
            rival.Add(Rank(r.RivalGrade, 20));
            rival.Add(Text(r.RivalWord, "sc-rival__word", "f-body"));
            row.Add(rival);
            row.Add(Fit(r.Blurb, "sc-c-blurb", "sc-blurb", "f-body"));
            if (v.ReportTier >= 3)
            {
                var best = Box("sc-c-best");
                foreach (var ab in r.Best) best.Add(Ability(ab, "sc-best", 20));
                row.Add(best);
                row.RegisterCallback<PointerEnterEvent>(_ => ShowPeek(body, row, r));
                row.RegisterCallback<PointerLeaveEvent>(_ => HidePeek(body));
            }

            // 押せるのは、空いた枠に置ける子と、もう口説いている子（どのカードかが分かる）。
            if (r.Targeted || ScoutState.CanPick(v, index))
            {
                row.AddToClassList("sc-row--can");
                // 選択は PointerDown で採る（Click は down/up の対と合成に依存する・UI-BUILD-METHOD 既知の罠）。
                row.RegisterCallback<PointerDownEvent>(_ => on.Pick(index));
                if (isPicked) row.Add(Frame("sc-frame sc-frame--row"));
            }
            return row;
        }

        // ── 候補: 行に乗せたときの内訳 ──────────────────────────────
        private const string PeekName = "sc-peek";

        /// <summary>
        /// 個別能力の内訳を、行の下（入らなければ上）に出す。右寄せにして、表の4つの力の列には掛けない。
        /// </summary>
        internal static VisualElement ShowPeek(VisualElement body, VisualElement row, ProspectRow r)
        {
            HidePeek(body);
            var peek = Box("sc-peek");
            peek.name = PeekName;
            peek.Add(Text(r.Name, "sc-peek__hd", "f-display"));
            var cols = Box("sc-peek__cols");
            for (var a = 0; a < ScoutState.Axes.Length; a++)
            {
                var col = Box("sc-peek__col");
                var axis = Box("sc-peek__axis");
                axis.Add(Text(ScoutState.Axes[a], "sc-peek__axisname", "f-body-bd"));
                axis.Add(Rank(AxisTier(r.Estimate, a), 30));
                col.Add(axis);
                foreach (var ab in r.Abilities.Where(x => x.Axis == a)) col.Add(Ability(ab, "sc-peek__row", 22));
                cols.Add(col);
            }
            peek.Add(cols);
            // 乗せている行から外れたことにならないよう、ポインタは素通しにする
            peek.pickingMode = PickingMode.Ignore;
            peek.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);

            var top = row.worldBound.yMax - body.worldBound.yMin;
            var above = top + PeekHeight > body.worldBound.height;
            peek.style.height = PeekHeight;
            peek.style.top = above ? row.worldBound.yMin - body.worldBound.yMin - PeekHeight : top;
            body.Add(peek);
            return peek;
        }

        /// <summary>内訳の高さ（見出し・4つの力・いちばん多い投手の4項目）。</summary>
        private const float PeekHeight = 190f;

        internal static void HidePeek(VisualElement body) => body.Q(PeekName)?.RemoveFromHierarchy();

        private static VisualElement Ability(AbilityRankRow ability, string cls, int px)
        {
            var e = Box(cls);
            e.Add(Text(ability.Label, cls + "__t", "f-body-bd"));
            e.Add(Rank(ability.Rank.ToString(), px));
            return e;
        }

        // ── 入部予定者 ───────────────────────────────────────
        private static VisualElement IncomingTable(ScoutView v)
        {
            var panel = Box("sc-panel sc-panel--incoming");
            var head = Box("sc-thead sc-thead--tall");
            head.Add(Text("入部予定者 " + v.Rows.Count + "人", "sc-i-name sc-th--lead", "f-display"));
            head.Add(Text("投打", "sc-i-hand sc-th", "f-body-bd"));
            foreach (var a in ScoutState.Axes) head.Add(Text(a, "sc-i-ax sc-th sc-th--axis", "f-body-bd"));
            head.Add(Text(KokoSim.Engine.Season.HiddenParameters.PotentialLabel, "sc-i-pot sc-th", "f-body-bd"));
            head.Add(Text("成長タイプ", "sc-i-grow sc-th", "f-body-bd"));
            head.Add(Text("性格", "sc-i-pers sc-th", "f-body-bd"));
            head.Add(Text("故障耐性", "sc-i-inj sc-th", "f-body-bd"));
            var hasComment = v.Rows.Any(r => r.Comment != "");
            if (hasComment) head.Add(Text("スカウト評", "sc-i-note sc-th", "f-body-bd"));
            panel.Add(head);

            foreach (var r in v.Rows)
            {
                var row = Box("sc-row");
                row.EnableInClassList("sc-row--chase", r.Recruited);   // スカウトで獲れた子
                row.Add(Fit(r.Name, "sc-i-name", "sc-i-name__t", "f-display"));
                row.Add(Text(r.Handedness, "sc-i-hand", "f-body"));
                for (var a = 0; a < ScoutState.Axes.Length; a++)
                {
                    var cell = Box("sc-i-ax");
                    // 未契約＝見立てが無い。雑音のランクを色付きで出さず「？」で通す。
                    cell.Add(r.HasEstimate ? Rank(AxisTier(r.Estimate, a), 30) : Text("？", "sc-i-val", "f-minor"));
                    row.Add(cell);
                }
                row.Add(Hidden(r.Potential, "sc-i-pot"));
                row.Add(Hidden(r.GrowthType, "sc-i-grow"));
                row.Add(Hidden(r.Personality, "sc-i-pers"));
                row.Add(Hidden(r.InjuryResistance, "sc-i-inj"));
                if (hasComment) row.Add(Text(r.Comment.Replace("。", "。\n").TrimEnd(), "sc-i-note", "f-body"));
                panel.Add(row);
            }
            return panel;
        }

        private static Label Hidden(string value, string col)
        {
            var text = string.IsNullOrEmpty(value) ? "？" : value;
            return Text(text, "sc-i-val " + col, UiComponents.ValueClass(text));
        }

        // ── 候補が届く前: 探す分野 ────────────────────────────────
        private static void FillWaiting(VisualElement body, ScoutView v, ScoutBoardActions on)
        {
            var line = Box("sc-columns");
            for (var i = 0; i < v.FieldPicks.Count; i++)
            {
                var pick = v.FieldPicks[i];
                var index = i;
                var card = Box("sc-card sc-pick");
                card.name = "sc-pick-" + i;
                card.EnableInClassList("sc-pick--on", i == v.FieldIndex);
                card.EnableInClassList("sc-card--last", i == v.FieldPicks.Count - 1);
                card.RegisterCallback<PointerDownEvent>(_ => on.SelectField(index));
                card.Add(Text(pick.Label, "sc-pick__hd", "f-display"));

                var inner = Box("sc-pick__body");
                inner.Add(Text(pick.RowsTitle, "sc-sec", "f-body-bd"));
                foreach (var (name, value) in pick.Rows)
                {
                    var row = Box("sc-pick__row");
                    row.Add(Text(name, "sc-pick__name", pick.RowsArePlayers ? "f-display" : "f-body-bd"));
                    row.Add(Box("sc-spacer"));
                    row.Add(Rank(Tiers.FromDisplayed(value).ToString(), 26));
                    row.Add(Text(Math.Round(value, MidpointRounding.AwayFromZero).ToString("0"), "sc-pick__num", "f-num-bd"));
                    inner.Add(row);
                }
                card.Add(inner);
                if (i == v.FieldIndex) card.Add(Frame("sc-frame sc-frame--pick"));
                line.Add(card);
            }
            body.Add(line);
        }

        // ── 契約していない: 3つの段 ───────────────────────────────
        private static void FillContract(VisualElement body, ScoutView v, ScoutBoardActions on)
        {
            var line = Box("sc-columns");
            var blurb = ScoutBlurbPhrasesProvider.Default.Pool("scout.blurb.batting.high").FirstOrDefault() ?? "";
            for (var i = 0; i < v.ContractTiers.Count; i++)
            {
                var t = v.ContractTiers[i];
                var card = Box("sc-card");
                card.EnableInClassList("sc-card--last", i == v.ContractTiers.Count - 1);
                var hd = Box("sc-plan__hd");
                hd.Add(Icon("net-" + t.Level, "net"));
                hd.Add(Text("スカウト網 Lv" + t.Level, "sc-plan__title", "f-display"));
                hd.Add(Box("sc-spacer"));
                hd.Add(Text(t.AnnualCost.ToString("0"), "sc-plan__cost", "f-num-bd"));
                hd.Add(Text("万円 / 年", "sc-plan__unit", "f-body"));
                card.Add(hd);

                var inner = Box("sc-plan__body");
                var nums = Box("sc-plan__nums");
                nums.Add(BigNumber("枠", t.Slots));
                nums.Add(BigNumber("候補", t.Candidates));
                inner.Add(nums);

                inner.Add(Text("寸評", "sc-sec", "f-body-bd"));
                inner.Add(Text("「" + blurb + "」", "sc-plan__blurb", "f-body"));
                if (t.Level >= 2)
                {
                    inner.Add(Text("4つの力", "sc-sec", "f-body-bd"));
                    var axes = Box("sc-plan__axes");
                    for (var a = 0; a < ScoutState.Axes.Length; a++) axes.Add(Named(ScoutState.Axes[a], SampleAxes[a], 32));
                    inner.Add(axes);
                }
                if (t.Level >= 3)
                {
                    inner.Add(Text(SampleAbilities.Length + "の能力", "sc-sec", "f-body-bd"));
                    var abilities = Box("sc-plan__abilities");
                    for (var k = 0; k < SampleAbilities.Length; k++) abilities.Add(Named(SampleAbilityNames[k], SampleAbilities[k], 24));
                    inner.Add(abilities);
                }
                card.Add(inner);
                line.Add(card);
            }
            body.Add(line);

            var foot = Box("sc-contractfoot");
            if (v.CanContract)
            {
                var contract = new Button(() => on.Contract()) { name = "sc-contract", text = "スカウトと契約する" };
                contract.AddToClassList("tp-cta");
                contract.AddToClassList("f-body-bd");
                foot.Add(contract);
            }
            else
            {
                foot.Add(Text("次に契約できるのは4月から", "sc-contractfoot__closed", "f-body-bd"));
            }
            body.Add(foot);
        }

        private static VisualElement BigNumber(string key, int value)
        {
            var b = Box("sc-plan__num");
            b.Add(Text(key, "sc-plan__numkey", "f-body-bd"));
            b.Add(Text(value.ToString(), "sc-plan__numval", "f-num-bd"));
            b.Add(Text("人", "sc-plan__numkey", "f-body-bd"));
            return b;
        }

        private static VisualElement Named(string name, Tier tier, int px)
        {
            var b = Box("sc-named");
            b.Add(Text(name, "sc-named__t", "f-body-bd"));
            b.Add(Rank(tier.ToString(), px));
            return b;
        }

        // ── 小さな部品 ───────────────────────────────────────
        private static VisualElement Box(string classes)
        {
            var e = new VisualElement();
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            return e;
        }

        /// <summary>
        /// この画面のアイコン（<c>Assets/UI/Images/scout/</c>。枠＝野球帽／訪問＝スパイクの足あと／スカウト網の段＝銅・銀・金のメダル。
        /// 2026-12-29 オーナー決定）。大きさは <paramref name="place"/>（置き場所）で決まる。
        /// </summary>
        /// <summary>訪問の足あと（お披露目の「スカウトで来た子」でも同じ物を出す）。</summary>
        internal static VisualElement VisitSteps(int visits)
        {
            var dots = Box("sc-card__dots");
            for (var i = 0; i < VisitMarks; i++)
            {
                var step = Icon(i < visits ? "visit-on" : "visit-off", "visit");
                step.EnableInClassList("sc-ic--left", i % 2 == 0);   // 左右交互＝歩いてきた足あと
                dots.Add(step);
            }
            if (visits > VisitMarks) dots.Add(Text(visits + "回", "sc-card__visits", "f-num-bd"));
            return dots;
        }

        private static VisualElement Icon(string name, string place) => Box("sc-ic sc-ic--" + name + " sc-ic--at-" + place);

        private static Label Text(string text, string classes, string font)
        {
            var l = new Label(text) { enableRichText = false };
            foreach (var c in classes.Split(' ')) l.AddToClassList(c);
            l.AddToClassList(font);
            return l;
        }

        /// <summary>列の幅に入らない長い中身だけ字を縮める（14px まで）。</summary>
        private static VisualElement Fit(string text, string column, string cls, string font)
        {
            var cell = Box(column + " sc-fit");
            var l = Text(text, cls, font);
            cell.Add(l);
            UiComponents.ShrinkToFit(l);
            return cell;
        }

        /// <summary>選択の枠線。中身の置き場所を動かさないよう、上に重ねる。</summary>
        private static VisualElement Frame(string classes)
        {
            var f = Box(classes);
            f.pickingMode = PickingMode.Ignore;
            return f;
        }

        private static string AxisTier(PlayerStrength s, int axis) => (axis switch
        {
            0 => s.BattingTier,
            1 => s.MobilityTier,
            2 => s.DefenseTier,
            _ => s.PitchingTier,
        }).ToString();

        private static Label Rank(string grade, int px)
        {
            var chip = UiComponents.RankChipLegacy(grade);
            chip.AddToClassList("sc-g");
            chip.AddToClassList("sc-g--" + px);
            return chip;
        }
    }
}
