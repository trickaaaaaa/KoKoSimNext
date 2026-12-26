using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// マウスを乗せている間だけ出る説明の吹き出し（部品辞書・2026-12-02 オーナー指示）。
    /// UI Toolkit の <c>tooltip</c> はエディタの中でしか出ないため、ゲームの中で出す説明はこれを使う。
    /// 乗せると出て、ポインタに付いて動き、外すと自動で消える。吹き出しは画面のルート（クラス <c>root</c> の祖先。
    /// 無い画面ではいちばん外側の <c>ui-root</c>）に1つだけ置き、使い回す。見た目は components.uss の <c>.hover-tip</c>（同じ値をコードでも入れている）。
    /// </summary>
    public static class HoverTip
    {
        private const string PopupName = "hover-tip";
        private static readonly Vector2 Offset = new Vector2(14f, 18f);

        /// <summary>要素ごとの説明の文字と、いま吹き出しを出している置き場（作り直しで残らないよう外す側が使う）。</summary>
        private sealed class TipState
        {
            public string Text;
            public VisualElement ShownHost;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, TipState> States =
            new System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, TipState>();

        /// <summary>要素に説明を付ける（空の文字なら何もしない）。後から文字を替えるなら <see cref="Set"/>。</summary>
        public static void Attach(VisualElement target, string text)
        {
            if (target == null || string.IsNullOrEmpty(text)) return;
            Set(target, text);
        }

        /// <summary>
        /// 説明の文字を設定する。何度呼んでも登録は1回だけ（二重に出ない）。空の文字で説明なしに戻る。
        /// 中身が変わる部品（打球方向・投球位置・交代の札など）はこちらで毎回差し替える。
        /// </summary>
        public static void Set(VisualElement target, string text)
        {
            if (target == null) return;
            if (!States.TryGetValue(target, out var state))
            {
                if (string.IsNullOrEmpty(text)) return;
                state = new TipState();
                States.Add(target, state);
                target.RegisterCallback<PointerEnterEvent>(e => Show(target, state, e.position));
                target.RegisterCallback<PointerMoveEvent>(e => Move(target, state, e.position));
                target.RegisterCallback<PointerLeaveEvent>(_ => Hide(state));
                target.RegisterCallback<DetachFromPanelEvent>(_ => Hide(state));
            }
            state.Text = text;
            if (string.IsNullOrEmpty(text)) Hide(state);
            else if (state.ShownHost != null) { var pop = Popup(state.ShownHost, false); if (pop != null) pop.text = text; }
        }

        /// <summary>現在の説明の文字（テスト・撮影用）。無ければ空。</summary>
        public static string TextOf(VisualElement target) =>
            target != null && States.TryGetValue(target, out var s) ? s.Text ?? "" : "";

        /// <summary>
        /// 吹き出しの置き場＝画面のルート（画面の USS・書体が届く範囲）。クラス <c>root</c> が無い画面（スタメン設定・
        /// メンバー設定・練習・試合）は <c>ui-root</c> を使う。<c>ui-root</c> は画面の中の帯やポップアップの幕にも付いているので、
        /// いちばん外側のものを採る（小さな帯の中に置くと吹き出しが切れる）。
        /// </summary>
        internal static VisualElement Host(VisualElement target)
        {
            VisualElement outermost = null;
            for (var e = target; e != null; e = e.parent)
            {
                if (e.ClassListContains("root")) return e;
                if (e.ClassListContains("ui-root")) outermost = e;
            }
            return outermost ?? target.panel?.visualTree;
        }

        private static Label Popup(VisualElement host, bool create)
        {
            var popup = host.Q<Label>(PopupName);
            if (popup != null || !create) return popup;
            popup = new Label { name = PopupName, pickingMode = PickingMode.Ignore };
            popup.AddToClassList("hover-tip");
            popup.AddToClassList("f-body-bd");
            // 見た目は USS が届かない場所でも崩れないようにコードでも決めておく（墨の地に白の太字）。
            popup.style.position = Position.Absolute;
            popup.style.backgroundColor = (Color)new Color32(0x1d, 0x1b, 0x18, 0xf2);
            popup.style.color = Color.white;
            popup.style.fontSize = 14;
            popup.style.maxWidth = 300;
            popup.style.paddingLeft = 10; popup.style.paddingRight = 10;
            popup.style.paddingTop = 6; popup.style.paddingBottom = 6;
            popup.style.borderTopLeftRadius = 6; popup.style.borderTopRightRadius = 6;
            popup.style.borderBottomLeftRadius = 6; popup.style.borderBottomRightRadius = 6;
            popup.style.whiteSpace = WhiteSpace.Normal;
            // 出した瞬間は大きさがまだ決まっていない＝右端・下端の判定ができない。大きさが決まったら（文字が替わったときも）置き直す
            popup.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (e.oldRect.size != e.newRect.size && popup.userData is Vector2 at) Place(host, popup, at);
            });
            host.Add(popup);
            return popup;
        }

        private static void Show(VisualElement target, TipState state, Vector2 pointer)
        {
            if (string.IsNullOrEmpty(state.Text)) return;
            var host = Host(target);
            if (host == null) return;
            var popup = Popup(host, true);
            popup.text = state.Text;
            popup.style.display = DisplayStyle.Flex;
            popup.BringToFront();
            state.ShownHost = host;
            Place(host, popup, pointer);
        }

        private static void Move(VisualElement target, TipState state, Vector2 pointer)
        {
            if (state.ShownHost == null) return;
            var popup = Popup(state.ShownHost, false);
            if (popup == null || popup.style.display == DisplayStyle.None) return;
            Place(state.ShownHost, popup, pointer);
        }

        private static void Hide(TipState state)
        {
            var host = state.ShownHost;
            state.ShownHost = null;
            var popup = host == null ? null : Popup(host, false);
            if (popup != null) popup.style.display = DisplayStyle.None;
        }

        /// <summary>ポインタの右下に置く。画面の右端・下端からはみ出すときは左・上へ回す。</summary>
        private static void Place(VisualElement host, VisualElement popup, Vector2 pointer)
        {
            popup.userData = pointer;
            var p = host.WorldToLocal(pointer);
            var w = float.IsNaN(popup.layout.width) ? 0f : popup.layout.width;
            var h = float.IsNaN(popup.layout.height) ? 0f : popup.layout.height;
            var x = p.x + Offset.x;
            var y = p.y + Offset.y;
            if (x + w > host.layout.width - 4f) x = p.x - Offset.x - w;
            if (y + h > host.layout.height - 4f) y = p.y - Offset.y - h;
            popup.style.left = Mathf.Max(4f, x);
            popup.style.top = Mathf.Max(4f, y);
        }
    }
}
