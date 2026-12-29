using System.Collections.Generic;
using KokoSim.Engine.Match.Field;                // FieldPositionNames
using KokoSim.Engine.Match.Timeline.Playback;   // ScoutFieldCard
using KokoSim.Engine.Nation;                     // Tiers
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 守備力の図。球場の絵（<see cref="MemberFieldArtElement"/>）の上に、守備位置ごとの
    /// 「位置のチップ＋ランク＋数字」のカードを並べる。試合中の選手能力（#3432）と選手一覧（#3454）が使う。
    /// カードの大きさは画面が渡す（置く場所の計算に使うので USS では決めない）。中身の大きさは画面の USS が決める。
    /// <para>「向いている位置」を勧める印は付けない（守備位置はプレイヤーが決める・.claude/rules/ui.md）。
    /// 赤枠は<b>いま試合で就いている位置</b>（<see cref="ScoutFieldCard.IsNow"/>）だけ。</para>
    /// </summary>
    public sealed class FieldDefenseMap : VisualElement
    {
        private readonly MemberFieldArtElement _art = new MemberFieldArtElement();
        private readonly VisualElement _slots = new VisualElement { pickingMode = PickingMode.Ignore };

        private readonly string _numberClass;

        private readonly Vector2 _cardSize;
        private readonly float _emptyWidth;

        /// <param name="cardSize">カードの大きさ。</param>
        /// <param name="emptyWidth">値の無い位置（位置のチップだけ）のカードの幅。</param>
        /// <param name="numberClass">数字の書体クラス。試合中の画面は #3445 の③で太字へそろえるまで中太（f-num）のまま。</param>
        public FieldDefenseMap(Vector2 cardSize, float emptyWidth = 0f, string numberClass = "f-num-bd")
        {
            _cardSize = cardSize;
            _emptyWidth = emptyWidth > 0f ? emptyWidth : cardSize.x;
            _numberClass = numberClass;
            AddToClassList("field-map");
            _slots.AddToClassList("field-map__slots");
            Add(_art);
            Add(_slots);
            _art.RegisterCallback<GeometryChangedEvent>(_ => Place());
        }

        /// <param name="cards">投捕一二三遊左中右の順（<c>MatchScoutView.FieldCards</c> が作る並び）。</param>
        public void SetCards(IReadOnlyList<ScoutFieldCard> cards)
        {
            _slots.Clear();
            for (var i = 0; i < cards.Count; i++) _slots.Add(Card(cards[i], i));
            Place();
        }

        private VisualElement Card(ScoutFieldCard c, int index)
        {
            var card = new VisualElement { userData = index, pickingMode = PickingMode.Ignore };
            card.AddToClassList("field-map__card");
            card.style.width = c.Value == null ? _emptyWidth : _cardSize.x;
            card.style.height = _cardSize.y;
            if (c.IsNow) card.AddToClassList("field-map__card--now");
            card.Add(new PositionChip(FieldPositionNames.Abbr(c.Position)));
            if (c.Value is not { } v)
            {
                card.AddToClassList("field-map__card--empty");   // 位置のチップだけの小さい半透明のカード
                return card;
            }
            card.Add(UiComponents.RankChip(Tiers.FromStrength(v).ToString(), RankChipSize.Small));
            var num = new Label(v.ToString());
            num.AddToClassList("field-map__v");
            num.AddToClassList(_numberClass);
            card.Add(num);
            return card;
        }

        // カードの中心を球場の絵の座標へ合わせる（絵が縮めば置き場所も同じ倍率で動く。カードの大きさは変えない）。
        // translate で半分ずらす・組み上がった大きさ（画素に丸めた値）で割ると、位置が画素の間に落ちて文字がにじむ。
        private void Place()
        {
            if (_art.Scale <= 0f) return;
            foreach (var card in _slots.Children())
            {
                if (!(card.userData is int n) || n < 0 || n >= MemberFieldArtElement.CardCenter.Length) continue;
                var c = _art.ToLocal(MemberFieldArtElement.CardCenter[n]);
                card.style.left = c.x - (card.ClassListContains("field-map__card--empty") ? _emptyWidth : _cardSize.x) * 0.5f;
                card.style.top = c.y - _cardSize.y * 0.5f;
            }
        }
    }
}
