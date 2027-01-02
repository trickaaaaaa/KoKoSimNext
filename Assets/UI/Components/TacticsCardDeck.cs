using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// TacticsCardDeck（部品辞書 / 試合画面改修）: 采配指示を「重なって並ぶ手札」として出すカード列。
    /// 定義は <see cref="SignDef"/>（1件足せばカードが1枚増える）。
    ///
    /// ①カード同士を重ねる ②カーソルが乗った1枚を最前面へ出す、がUSSだけでは書けないため
    /// （USS に隣接セレクタも z-index も無い）。重なりと最前面化は C# 側の絶対配置＋描画順で作る。
    ///
    /// カードは将来 <see cref="SignDef.Icon"/> の位置に絵を入れる前提で大きめに取る。
    /// 名前も絵も「隣のカードに隠れない左の帯」の中央へ置く＝カード全幅で中央揃えにすると
    /// 隣の下に潜って読めない（トランプの隅の数字と同じ考え方）。
    ///
    /// <b>当たり判定はカード自身が持たない</b>。カードは重なり順を入れ替える（＝木から外して付け直す）ので、
    /// そこにポインタの出入りを持たせると、押している最中に対象が木から消えてクリックが成立しない。
    /// 判定は「並びが一生変わらない透明な短冊」(<c>_hits</c>) に持たせ、カードは表示専用にする。
    /// 選択は Click ではなく PointerDown で採る（押した時点で確定＝合成イベントに依存しない）。
    ///
    /// <para>手札は1列で左右に分ける（issue #1473・2026-11-23 オーナー判断）。左＝サイン（その1球・その打席で使うと解ける）、
    /// 右＝構え（解除するまで続く）。どちらに出すかは <see cref="SignDef.Stance"/>。塊ごとに独立した手札
    /// （重なり・持ち上げ・当たり判定）で、間は余白だけ空ける。カードの寸法・帯の高さは従来と同じ。</para>
    /// </summary>
    public sealed class TacticsCardDeck : VisualElement
    {
        // カードの箱の寸法はこの部品が持つ（BaseballFieldElement / Match2DPlaybackElement と同じく、
        // 座標を自分で計算する自作要素は自分の幾何を持つ）。components.uss 側は色と枠だけを担当する。
        /// <summary>カード1枚の幅の下限（名前が短い手札の幅）。将来ここへ絵を入れる前提で大きめに取る。
        /// 実際の幅は手札の名前の長さで決める（<see cref="StepFor"/>・issue #1533）。</summary>
        public const float CardWidth = 106f;
        /// <summary>カード1枚の高さ（絵：名前 ≒ 2:1）。</summary>
        public const float CardHeight = 144f;
        /// <summary>隣のカードに覆われる幅。CardWidth − Overlap が「隠れない左の帯」になる。</summary>
        public const float Overlap = 30f;

        /// <summary>帯（隣に隠れない左の幅）の下限＝名前が短い手札の帯。</summary>
        private const float BaseStep = CardWidth - Overlap;

        /// <summary>名前の段（カード下部）の高さ比。絵の面は残り。</summary>
        private const float CapHeightRatio = 0.38f;

        /// <summary>行送りの見込み（級数に対する1行の実高）。実測 1.3 前後なので余裕をみて 1.45 で割る。</summary>
        private const float LineHeightFactor = 1.45f;

        /// <summary>この字数からは名前を2行に割る（「コントロール重視」を1行に収めると読めない級数になる）。</summary>
        private const int WrapFromLength = 4;

        /// <summary>カード名の級数は<b>1行あたりの</b>文字数で決める（左の帯 76px に収まる比率。モックで詰めた値）。</summary>
        private static readonly float[] CapRatioByLen = { 0.34f, 0.34f, 0.30f, 0.24f, 0.19f, 0.155f, 0.135f };

        /// <summary>
        /// カード名の級数の下限（issue #1533・オーナー決定）。字数で級数を変える作り（2字19px・3字18px…）は残し、
        /// 4字以上で 14px 未満になっていた名前（6字10px など）だけ 14px へ底上げする。短い名前は以前と同じ大きさ。
        /// </summary>
        private const float MinNameFontSize = 14f;

        /// <summary>名前1字ぶんの幅（下限 14px の Noto Sans JP の実測: 「コントロール」6字で 85px）。4字以上の行はこの幅で帯を決める。</summary>
        private const float NameCharWidth = 85f / 6f;

        /// <summary>名前の箱の左右に1pxずつ残す（0.8倍描画では字幅がわずかに広がり、帯の端や隣の枠に触れる）。</summary>
        private const float NameSlack = 2f;

        /// <summary>カードの左の枠（components.uss の .tcard の border-left-width＝--nb-shadow-card）。</summary>
        private const float CardBorderLeft = 7f;

        /// <summary>
        /// いまの手札の帯の幅（隣のカードに隠れない左の幅）。名前は帯のうち左の枠の内側（<see cref="NameBand"/>）の中央に置く。
        /// 手札でいちばん長い1行（下限 14px）がこの内側に入る幅まで、<see cref="BaseStep"/> から広げる（issue #1533）。
        /// 3字までの行は級数が大きい（18〜23px）が字数が少ないので <see cref="BaseStep"/> の帯に入る（モックで詰めた比率）。
        /// 攻撃の手札（最長「セーフティ」「エンドラン」5字）は 80px、守備の手札（「コントロール」6字）は 94px。
        /// 1列に並べた手札は盤面の幅（<see cref="MaxHandWidth"/>）に収める（攻撃 6＋7枚は帯 73px で 1025px・守備 1＋9枚は 1016px）。
        /// 守備の手札はこれ以上広げると盤面の左右の打順表に重なる（帯 96px で 1036px＝ちょうど縁まで）。
        /// </summary>
        private float _step = BaseStep;

        /// <summary>手札1列の幅の上限（盤面の幅。1600×900 で 1036px）。これを超える枚数では帯を狭めて1列に収める。</summary>
        public const float MaxHandWidth = 1036f;

        /// <summary>サインと構えの塊の間（components.uss の .tcards__row--stance の margin-left＝--sp-4）。</summary>
        private const float RowGap = 16f;

        private float Step => _step;
        private float CardWidthNow => _step + Overlap;
        private float NameBand => _step - CardBorderLeft;

        /// <summary>手札の名前（割った後の各行）から帯の幅を決める。</summary>
        private static float StepFor(IEnumerable<string> names)
        {
            var longest = 0;
            foreach (var n in names)
                foreach (var line in (n ?? "").Split('\n'))
                    longest = Mathf.Max(longest, line.Length);
            var need = Mathf.Ceil(longest * NameCharWidth) + NameSlack + CardBorderLeft;
            return Mathf.Max(BaseStep, need);
        }

        /// <summary>
        /// 手札が1列に収まる帯の幅の上限（2027-01-02 オーナーが「細くして1列」を選んだ・issue #3683）。
        /// 攻撃の手札は 6＋7枚で 73px。守備（10枚）は名前で決まる 94px のまま。
        /// </summary>
        private static float FitStep(int cards, int rows)
            => cards <= 0 ? float.MaxValue
                : Mathf.Floor((MaxHandWidth - rows * Overlap - (rows - 1) * RowGap) / cards);

        /// <summary>名前の級数の上限＝1行が帯の内側に入る大きさ（帯を狭めた手札でだけ効く。0.5px 刻み）。</summary>
        private static float MaxFontForBand(float band, int perLine)
            => Mathf.Floor((band - NameSlack) / Mathf.Max(1, perLine) / (NameCharWidth / MinNameFontSize) * 2f) / 2f;

        /// <summary>長い名前を2行に割る（自動折り返しに任せず、割る位置を自分で決めて級数を確定させる）。</summary>
        private static string WrapLabel(string label, string cardLabel = null)
        {
            // 割り方を明示した名前はそのまま（語の途中で割らない・issue #1533）
            if (!string.IsNullOrEmpty(cardLabel)) return cardLabel;
            var s = label ?? "";
            if (s.Length < WrapFromLength) return s;
            var head = (s.Length + 1) / 2;
            return s.Substring(0, head) + "\n" + s.Substring(head);
        }

        private readonly Row _signRow;     // 左＝サイン
        private readonly Row _stanceRow;   // 右＝構え
        private IReadOnlyList<SignDef> _defs = Array.Empty<SignDef>();
        // グループ→選択中の非既定カードId（既定選択はエントリなし＝無点灯）。フェーズ切替でも保持する。
        private readonly Dictionary<string, string> _selected = new();
        private readonly Dictionary<string, VisualElement> _byId = new();
        private bool _offense;
        private bool _built;
        // 全カードへ掛ける全体ゲート（投手がモーションに入ったら締め切る。issue #493）。
        // 個々の EnabledIf とは OR で効かせる＝どちらか片方でも不可なら tcard--off。
        private bool _accepting = true;

        public TacticsCardDeck()
        {
            AddToClassList("tcards");
            pickingMode = PickingMode.Ignore;   // 帯の余白はクリックを盤面へ通す（中断ポップアップが開く）
            // 構えの塊を後ろの兄弟に置く＝持ち上がったカードが隣の塊にかかっても、構え側が上に描かれる。
            _signRow = new Row(this);
            _signRow.AddToClassList("tcards__row--sign");
            Add(_signRow);
            _stanceRow = new Row(this);
            _stanceRow.AddToClassList("tcards__row--stance");
            Add(_stanceRow);
        }

        /// <summary>指示の定義一式を差し替える。</summary>
        public void SetDefs(IReadOnlyList<SignDef> defs)
        {
            _defs = defs ?? Array.Empty<SignDef>();
            _built = false;
            Rebuild();
        }

        /// <summary>攻守フェーズを切り替える（攻撃中=攻撃指示だけ／守備中=守備指示だけ）。</summary>
        public void SetPhase(bool offense)
        {
            if (_built && _offense == offense) return;
            _offense = offense;
            Rebuild();
        }

        /// <summary>
        /// プログラム選択（クリックと同じ経路で OnSelect も呼ぶ）。<b>点いているカードをもう一度選ぶと消える</b>
        /// ＝トグル。既定カード（任せ/通常）は置かない＝同じカードをもう一度押して消す。
        /// </summary>
        public void Select(string id)
        {
            var def = FindDef(id);
            if (def == null) return;
            if (_selected.TryGetValue(def.Group, out var cur) && cur == def.Id)
            {
                _selected.Remove(def.Group);
                def.OnClear?.Invoke();
                RefreshHighlights();
                return;
            }
            // 同グループの別カードから移るときは、前のカードの解除も通す（方針の後始末）。
            if (cur != null && FindDef(cur) is { } prev) prev.OnClear?.Invoke();
            _selected[def.Group] = def.Id;
            def.OnSelect?.Invoke();
            RefreshHighlights();
        }

        /// <summary>全グループを消灯へ戻す。OnSelect/OnClear は呼ばない（1球消費後の自動解除用）。</summary>
        public void ClearSelection()
        {
            _selected.Clear();
            RefreshHighlights();
        }

        /// <summary>指定グループだけ消灯へ戻す（使い切りの指示だけを消し、常時方針は点けたまま残す）。</summary>
        public void ClearSelection(params string[] groups)
        {
            if (groups == null) return;
            foreach (var g in groups) _selected.Remove(g);
            RefreshHighlights();
        }

        /// <summary>
        /// 「いま選べるか」（<see cref="SignDef.EnabledIf"/>）を評価し直す。走者の有無で
        /// バント/盗塁の可否が変わるので、打席が確定するたびに呼ぶ。選択状態は保持する。
        /// </summary>
        public void RefreshEnabled()
        {
            foreach (var pair in _byId)
            {
                var def = FindDef(pair.Key);
                var on = (def?.EnabledIf?.Invoke() ?? true) && _accepting;
                pair.Value.EnableInClassList("tcard--off", !on);
                // 局面で名前が変わる札（盗塁→三盗→重盗・issue #622）は可否と一緒に文字も引き直す。
                // 可否だけ更新すると「本盗の局面なのに『盗塁』と書かれた札が点く」ことになる。
                RefreshArt(pair.Value, def);
                if (def?.LabelOf == null) continue;
                var name = pair.Value.Q<Label>(className: "tcard__name");
                if (name != null) name.text = WrapLabel(def.LabelOf());
            }
        }

        /// <summary>
        /// 全カードへ掛ける全体ゲート（投手がモーションに入るまでで受付を締め切る。issue #493）。
        /// false の間は <see cref="RefreshEnabled"/> の可否と OR で全カードが tcard--off になり、
        /// 当たり判定（<see cref="IsOff"/> 経由）も止まる。締切前に押した選択自体は消灯しない
        /// （選び直しを止めるだけで、選んだ結果を取り消さない）。
        /// </summary>
        public void SetAcceptingInput(bool accepting)
        {
            if (_accepting == accepting) return;
            _accepting = accepting;
            RefreshEnabled();
        }

        /// <summary>診断/スクショ用: 全体ゲートが受付中か（issue #493）。</summary>
        public bool IsAcceptingInputForCapture => _accepting;

        /// <summary>スクショ用: 指定カードをホバー拡大の状態にする（実際のカーソルは要らない）。</summary>
        public void SetHotForCapture(string id)
        {
            _signRow.ClearHot();
            _stanceRow.ClearHot();
            if (id == null || !_byId.TryGetValue(id, out var card)) return;
            if (!_signRow.SetHotCard(card)) _stanceRow.SetHotCard(card);
        }

        /// <summary>撮影用: そのカードがいまの局面で表示されていて押せるか（tcard--off でない）。</summary>
        public bool IsSelectableForCapture(string id)
            => id != null && _byId.TryGetValue(id, out var card) && !card.ClassListContains("tcard--off");

        private SignDef FindDef(string id)
        {
            foreach (var d in _defs) if (d.Id == id) return d;
            return null;
        }

        private void Rebuild()
        {
            _built = true;
            _signRow.Clear();
            _stanceRow.Clear();
            _byId.Clear();

            var names = new List<string>();
            foreach (var def in _defs)
                if (def.Offense == _offense) names.Add(CardText(def));
            int signs = 0, stances = 0;
            foreach (var def in _defs)
                if (def.Offense == _offense) { if (def.Stance) stances++; else signs++; }
            _step = Mathf.Min(StepFor(names), FitStep(signs + stances, (signs > 0 ? 1 : 0) + (stances > 0 ? 1 : 0)));

            foreach (var def in _defs)
            {
                if (def.Offense != _offense) continue;
                var card = BuildCard(def);
                _byId[def.Id] = card;
                (def.Stance ? _stanceRow : _signRow).AddCard(def, card);
            }
            _signRow.Layout();
            _stanceRow.Layout();
            RefreshHighlights();
        }

        private VisualElement BuildCard(SignDef def)
        {
            var card = new VisualElement { pickingMode = PickingMode.Ignore };   // 判定は _hits が持つ
            card.AddToClassList("tcard");
            var enabled = (def.EnabledIf?.Invoke() ?? true) && _accepting;
            if (!enabled) card.AddToClassList("tcard--off");

            // 上＝絵。Art があれば絵を、無ければ Icon の1文字を淡く敷いて「絵の枠」だと分かるようにする。
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.AddToClassList("tcard__art");
            if (!string.IsNullOrEmpty(def.Art))
            {
                var pic = new VisualElement { pickingMode = PickingMode.Ignore };
                pic.AddToClassList("tcard__pic");
                art.Add(pic);
                SetArt(pic, def.ArtOf?.Invoke() ?? def.Art);
            }
            else
            {
                var ghost = new Label(def.Icon ?? "") { pickingMode = PickingMode.Ignore };
                ghost.AddToClassList("tcard__ghost");
                art.Add(ghost);
            }
            card.Add(art);

            // 下＝名前。左の帯（隣に隠れない幅）の中央へ置く。
            var cap = new VisualElement { pickingMode = PickingMode.Ignore };
            cap.AddToClassList("tcard__cap");
            var name = new Label(CardText(def)) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("tcard__name");
            name.AddToClassList("f-body-bd");
            cap.Add(name);
            card.Add(cap);
            return card;
        }

        /// <summary>局面で絵が変わる札（<see cref="SignDef.ArtOf"/>）の絵を引き直す。</summary>
        private static void RefreshArt(VisualElement card, SignDef def)
        {
            var pic = def?.ArtOf == null ? null : card.Q(className: "tcard__pic");
            if (pic != null) SetArt(pic, def.ArtOf());
        }

        private static void SetArt(VisualElement pic, string art)
        {
            if (pic.userData is string old && old != art) pic.RemoveFromClassList("tcard__pic--" + old);
            pic.userData = art;
            pic.AddToClassList("tcard__pic--" + art);
        }

        /// <summary>カードの名前の段に出す字（割り方込み）。</summary>
        private static string CardText(SignDef def)
            => def.LabelOf != null ? WrapLabel(def.LabelOf()) : WrapLabel(def.Label, def.CardLabel);

        private void RefreshHighlights()
        {
            foreach (var pair in _byId)
            {
                var def = FindDef(pair.Key);
                var on = def != null
                         && _selected.TryGetValue(def.Group, out var sel) && sel == pair.Key;
                pair.Value.EnableInClassList("tcard--on", on);
            }
        }

        /// <summary>
        /// 手札の1塊（サインか構え）。重なり・持ち上げ（最前面化）・当たり判定の短冊はこの中で閉じる＝塊をまたいで並びが干渉しない。
        /// </summary>
        private sealed class Row : VisualElement
        {
            private readonly TacticsCardDeck _deck;
            private readonly VisualElement _inner;
            private readonly VisualElement _hits;
            private readonly List<VisualElement> _cards = new();      // 表示順（＝重なり順）
            private int _hotIndex = -1;

            public Row(TacticsCardDeck deck)
            {
                _deck = deck;
                AddToClassList("tcards__row");
                pickingMode = PickingMode.Ignore;
                _inner = new VisualElement { pickingMode = PickingMode.Ignore };
                _inner.AddToClassList("tcards__inner");
                Add(_inner);
                // 当たり判定の層。カードより後ろの兄弟＝常に手前で拾う。中身の短冊は並べ替えない。
                _hits = new VisualElement { pickingMode = PickingMode.Ignore };
                _hits.AddToClassList("tcards__hits");
                Add(_hits);
            }

            public new void Clear()
            {
                _inner.Clear();
                _hits.Clear();
                _cards.Clear();
                _hotIndex = -1;
            }

            public void AddCard(SignDef def, VisualElement card)
            {
                _cards.Add(card);
                _inner.Add(card);
                _hits.Add(BuildHit(def, _cards.Count - 1));
            }

            /// <summary>撮影用: この段にあるカードなら持ち上げて true。</summary>
            public bool SetHotCard(VisualElement card)
            {
                var index = _cards.IndexOf(card);
                if (index < 0) return false;
                SetHot(index);
                return true;
            }

            // 当たり判定の短冊。位置はカードと同じだが、こちらは並べ替えないので
            // 押している最中に木から外れることがない（＝クリックが必ず成立する）。
            private VisualElement BuildHit(SignDef def, int index)
            {
                var hit = new VisualElement { pickingMode = PickingMode.Position };
                hit.AddToClassList("tcards__hit");
                hit.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    ClearHot();
                    if (!IsOff(index)) SetHot(index);
                });
                hit.RegisterCallback<PointerLeaveEvent>(_ => ClearHot());
                // 押した時点で確定（Click は down/up の対と合成に依存するので使わない）。
                hit.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (IsOff(index)) return;
                    _deck.Select(def.Id);
                    evt.StopPropagation();
                });
                return hit;
            }

            private bool IsOff(int index) =>
                index < 0 || index >= _cards.Count || _cards[index].ClassListContains("tcard--off");

            // カードは絶対配置で Step ずつずらして敷く。重なり順を変えても位置が動かないので、
            // 最前面化（BringToFront）と復帰（元の添字へ Insert）を絵のずれ無しで行える。
            public void Layout()
            {
                // 札の無い塊は畳む（どちらも空にならない構成だが、空の塊で幅と余白を取らない）。
                style.display = _cards.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                style.height = CardHeight;
                var Step = _deck.Step;
                var CardWidth = _deck.CardWidthNow;
                var NameBand = _deck.NameBand;
                var width = _cards.Count > 0 ? Step * (_cards.Count - 1) + CardWidth : 0f;
                _inner.style.width = width;
                _hits.style.width = width;

                for (var i = 0; i < _cards.Count; i++)
                {
                    var card = _cards[i];
                    card.style.left = i * Step;
                    card.style.width = CardWidth;
                    card.style.height = CardHeight;

                    // 短冊は「見えている帯」の幅。最後の1枚だけ何にも覆われないので全幅を取る。
                    var hit = _hits[i];
                    hit.style.left = i * Step;
                    hit.style.width = i == _cards.Count - 1 ? CardWidth : Step;

                    // 絵も名前も「隣に隠れない左の帯」の中央へ。帯の幅＝Step。
                    var ghost = card.Q<Label>(className: "tcard__ghost");
                    if (ghost != null)
                    {
                        ghost.style.width = Step;
                        ghost.style.fontSize = Mathf.Round(BaseStep * 0.62f);   // 帯を広げても敷き字の大きさは変えない
                    }
                    // 絵（tcard__pic）は絵の面いっぱいに敷く（USS）。読ませる物は絵の側で左の帯に収めてある（issue #1893）。
                    var cap = card.Q(className: "tcard__cap");
                    var capHeight = CardHeight * CapHeightRatio;
                    if (cap != null) cap.style.height = capHeight;

                    var name = card.Q<Label>(className: "tcard__name");
                    if (name != null)
                    {
                        name.style.width = NameBand;
                        // 級数は幅（1行の字数・帯 76px 基準＝以前と同じ大きさ）と高さ（行数）の両方で決め、
                        // 下限 14px へ底上げする（帯は手札の最長の行が 14px で入る幅まで広げてある）。
                        // 2行でも段に入る（段 55px ÷ (2行×行送り1.45) ≒ 19px ≧ 14px）。
                        var rows = (name.text ?? "").Split('\n');
                        var perLine = 1;
                        foreach (var row in rows) perLine = Mathf.Max(perLine, row.Length);
                        var byWidth = BaseStep * CapRatioByLen[Mathf.Clamp(perLine, 1, CapRatioByLen.Length - 1)];
                        var byHeight = capHeight / (rows.Length * LineHeightFactor);
                        var size = Mathf.Max(MinNameFontSize, Mathf.Round(Mathf.Min(byWidth, byHeight)));
                        name.style.fontSize = Mathf.Min(size, MaxFontForBand(NameBand, perLine));
                    }
                }
            }

            private void SetHot(int index)
            {
                var card = _cards[index];
                card.AddToClassList("tcard--hot");
                card.BringToFront();   // 拡大したカードが隣に隠れないよう最前面へ
                _hotIndex = index;
            }

            public void ClearHot()
            {
                if (_hotIndex < 0 || _hotIndex >= _cards.Count) return;
                var card = _cards[_hotIndex];
                card.RemoveFromClassList("tcard--hot");
                // 重なり順を定義順へ戻す（絶対配置なので入れ直しても位置は動かない）。
                _inner.Insert(_hotIndex, card);
                _hotIndex = -1;
            }
        }
    }
}
