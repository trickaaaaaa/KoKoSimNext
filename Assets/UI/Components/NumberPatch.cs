using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 背番号布（スコアブック試作スキン・scorebook.uss の .sbk-patch）。ユニフォームに縫い付けた布の見た目。
    /// 数字は f-num（数字だけのセル）。0 は未割当として空にする。
    /// </summary>
    public sealed class NumberPatch : Label
    {
        public NumberPatch(int number = 0)
        {
            AddToClassList("sbk-patch");
            AddToClassList("f-num-bd");
            Set(number);
        }

        public void Set(int number) => text = number > 0 ? number.ToString() : "";

        /// <summary>一覧の背番号。背番号の無い部員（ベンチ外・練習試合のBチーム #3662）は布なしの「—」。</summary>
        public static VisualElement OrDash(int number)
        {
            if (number > 0) return new NumberPatch(number);
            var none = new Label("—");
            none.AddToClassList("sbk-patch-none");
            none.AddToClassList("f-num");
            return none;
        }
    }
}
