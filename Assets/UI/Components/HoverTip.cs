using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// マウスを乗せている間だけ出る説明の吹き出し（部品辞書・2026-12-02 オーナー指示）。
    /// UI Toolkit の <c>tooltip</c> はエディタの中でしか出ないため、ゲームの中で出す説明はこれを使う。
    /// 乗せると出て、ポインタに付いて動き、外すと自動で消える。吹き出しは画面のルート（クラス <c>root</c> の祖先）に
    /// 1つだけ置き、使い回す。見た目は components.uss の <c>.hover-tip</c>。
    /// </summary>
    public static class HoverTip
    {
        private const string PopupName = "hover-tip";
        private static readonly Vector2 Offset = new Vector2(14f, 18f);

        /// <summary>要素に説明を付ける（空の文字なら何もしない）。</summary>
        public static void Attach(VisualElement target, string text)
        {
            if (target == null || string.IsNullOrEmpty(text)) return;
            target.RegisterCallback<PointerEnterEvent>(e => Show(target, text, e.position));
            target.RegisterCallback<PointerMoveEvent>(e => Move(target, e.position));
            target.RegisterCallback<PointerLeaveEvent>(_ => Hide(target));
            target.RegisterCallback<DetachFromPanelEvent>(_ => Hide(target));
        }

        private static VisualElement Host(VisualElement target)
        {
            VisualElement host = null;
            for (var e = target; e != null; e = e.parent)
                if (e.ClassListContains("root")) host = e;
            return host ?? target.panel?.visualTree;
        }

        private static Label Popup(VisualElement host, bool create)
        {
            var popup = host.Q<Label>(PopupName);
            if (popup != null || !create) return popup;
            popup = new Label { name = PopupName, pickingMode = PickingMode.Ignore };
            popup.AddToClassList("hover-tip");
            popup.AddToClassList("f-body-bd");
            popup.style.position = Position.Absolute;
            host.Add(popup);
            return popup;
        }

        private static void Show(VisualElement target, string text, Vector2 pointer)
        {
            var host = Host(target);
            if (host == null) return;
            var popup = Popup(host, true);
            popup.text = text;
            popup.style.display = DisplayStyle.Flex;
            popup.BringToFront();
            Place(host, popup, pointer);
        }

        private static void Move(VisualElement target, Vector2 pointer)
        {
            var host = Host(target);
            var popup = host == null ? null : Popup(host, false);
            if (popup == null || popup.style.display == DisplayStyle.None) return;
            Place(host, popup, pointer);
        }

        private static void Hide(VisualElement target)
        {
            var host = Host(target);
            var popup = host == null ? null : Popup(host, false);
            if (popup != null) popup.style.display = DisplayStyle.None;
        }

        /// <summary>ポインタの右下に置く。画面の右端・下端からはみ出すときは左・上へ回す。</summary>
        private static void Place(VisualElement host, VisualElement popup, Vector2 pointer)
        {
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
