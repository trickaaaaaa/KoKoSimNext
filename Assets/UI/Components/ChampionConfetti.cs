using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 全国大会で優勝したときに降る紙吹雪。1枚ずつの落ち方は番号と時刻だけで決まる（乱数なし＝同じ時刻なら同じ絵）。
    /// 時計は持ち主（優勝のテロップ）が <see cref="Set"/> で渡す。
    /// </summary>
    public sealed class ChampionConfetti : VisualElement
    {
        private const int Pieces = 110;
        public static readonly Color Gold = new Color32(255, 205, 64, 255);
        private static readonly Color Cream = new Color32(255, 247, 222, 255);
        private float _time = -1f;
        private Color _school = Gold;

        public ChampionConfetti()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.top = style.right = style.bottom = 0f;
            generateVisualContent += Draw;
        }

        /// <summary>時刻[s]を渡して描き直す。負＝出さない。</summary>
        public void Set(float time, Color school)
        {
            _time = time;
            _school = school;
            MarkDirtyRepaint();
        }

        private static float Hash(int i, float k) => Mathf.Repeat(Mathf.Sin(i * 12.9898f + k * 78.233f) * 43758.5453f, 1f);

        /// <summary><paramref name="i"/> 枚目の時刻 <paramref name="t"/> の位置（幅・高さに対する割合）・傾き[度]・見えている幅の割合。まだ降り始めていなければ false。</summary>
        public static bool Piece(int i, float t, out Vector2 at, out float angle, out float face)
        {
            float wait = Hash(i, 1f) * 2.6f, fall = Mathf.Lerp(0.20f, 0.34f, Hash(i, 2f)), age = t - wait;
            at = default; angle = face = 0f;
            if (age < 0f) return false;
            float y = Mathf.Repeat(age * fall, 1.15f) - 0.08f;   // 下まで落ちたら、また上から降る
            float sway = Mathf.Sin(age * Mathf.Lerp(1.6f, 3.0f, Hash(i, 3f)) + i) * 0.018f;
            at = new Vector2(Hash(i, 4f) + sway, y);
            angle = Hash(i, 5f) * 360f + age * Mathf.Lerp(-140f, 140f, Hash(i, 6f));
            face = Mathf.Abs(Mathf.Cos(age * Mathf.Lerp(3f, 6.5f, Hash(i, 7f)) + i));   // ひらひら裏返る
            return true;
        }

        private void Draw(MeshGenerationContext ctx)
        {
            if (_time < 0f) return;
            float w = contentRect.width, h = contentRect.height;
            if (!(w > 0f) || !(h > 0f)) return;
            var p = ctx.painter2D;
            for (int i = 0; i < Pieces; i++)
            {
                if (!Piece(i, _time, out var at, out var angle, out var face)) continue;
                var c = new Vector2(at.x * w, at.y * h);
                float a = angle * Mathf.Deg2Rad, len = Mathf.Lerp(5f, 9f, Hash(i, 8f)), wide = len * 0.62f * Mathf.Max(0.12f, face);
                Vector2 u = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * len, v = new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * wide;
                p.fillColor = i % 3 == 0 ? _school : i % 3 == 1 ? Gold : Cream;
                p.BeginPath();
                p.MoveTo(c + u + v); p.LineTo(c + u - v); p.LineTo(c - u - v); p.LineTo(c - u + v);
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
