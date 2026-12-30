using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match.Telops
{
    /// <summary>
    /// 「優勝」のテロップ。盤面の中央へ大きく叩きつけるように出し、少し見せてからスタンドの上へ縮めて寄せ、そのまま残す
    /// （喜ぶ選手を隠さない）。自校が優勝した試合では、これが「ゲームセット」の代わりになる。全国大会だけ紙吹雪も降る。
    /// 時計は実時間（再生速度で縮めない）。
    /// </summary>
    public sealed class ChampionTelopView
    {
        /// <summary>出切るまで・中央に置く終わり・寄せ終わり・見せ終わり[s]。</summary>
        public const double InSeconds = 0.28, HoldUntil = 1.25, SettleUntil = 1.70, TotalSeconds = 6.0;
        /// <summary>盤面をクリックしたあと、最低これだけは見せる[s]。</summary>
        public const double SkippedSeconds = 1.6;

        private const float InScale = 3.4f, SettledScale = 0.54f;
        /// <summary>中央での下げ幅と、寄せた先（盤面の大きさに対する割合・中央から）。</summary>
        private const float CenterDown = 0.18f, SettledRight = 0.176f, SettledUp = 0.25f;

        private readonly VisualElement _root, _board, _group, _flash;
        private readonly Label _tournament, _reward;
        private readonly KokoSim.Unity.Components.ChampionConfetti _confetti;
        private Color _school;
        private bool _national;
        private double _elapsed = -1.0;

        /// <param name="board">3Dの盤面。テロップの器はこの枠にぴったり重ねる（左右のスタメン欄や采配カードには掛からない）。</param>
        public ChampionTelopView(VisualElement root, VisualElement board)
        {
            _root = root;
            _board = board;
            _group = root.Q<VisualElement>("ch-group");
            _flash = root.Q<VisualElement>("ch-flash");
            _tournament = root.Q<Label>("ch-tournament");
            _reward = root.Q<Label>("ch-reward");
            _confetti = new KokoSim.Unity.Components.ChampionConfetti();
            root.Insert(0, _confetti);
        }

        public bool IsPlaying => _elapsed >= 0.0;
        public double Elapsed => _elapsed;

        public void Play(ChampionTitle title, Color school)
        {
            _elapsed = 0.0;
            _school = school == KokoSim.Unity.Shell.SchoolAccent.Charcoal ? KokoSim.Unity.Components.ChampionConfetti.Gold : school;   // 黒い紙はゴミに見える
            _national = title?.IsNational ?? false;
            _tournament.text = title?.Tournament ?? "";
            _reward.text = title?.Reward ?? "";
            _tournament.style.display = _tournament.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _reward.style.display = _reward.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _root.style.display = DisplayStyle.Flex;
            FitToBoard();
            Apply(0.0);
        }

        public void Tick(double deltaTimeSeconds)
        {
            if (_elapsed < 0.0) return;
            _elapsed += deltaTimeSeconds;
            Apply(_elapsed);
        }

        public void Hide()
        {
            _elapsed = -1.0;
            _root.style.display = DisplayStyle.None;
        }

        /// <summary>時刻から、拡大率・不透明度・中央からのずれ（盤面の大きさに対する割合）・白い光の濃さを出す。</summary>
        public static void Pose(double t, out float scale, out float opacity, out float right, out float down, out float flash)
        {
            double u = System.Math.Clamp(t / InSeconds, 0.0, 1.0), back = (1.0 - u) * (1.0 - u);
            float s = (float)TelopEasing.EaseInOut((t - HoldUntil) / (SettleUntil - HoldUntil));
            scale = (1f + (InScale - 1f) * (float)back) * Mathf.Lerp(1f, SettledScale, s);
            opacity = (float)System.Math.Clamp(t / 0.10, 0.0, 1.0);
            right = SettledRight * s;
            down = Mathf.Lerp(CenterDown, -SettledUp, s);
            flash = 0.55f * (float)(1.0 - System.Math.Clamp(t / 0.16, 0.0, 1.0));
        }

        private void Apply(double t)
        {
            Pose(t, out var scale, out var opacity, out var right, out var down, out var flash);
            _group.style.scale = new Scale(new Vector2(scale, scale));
            _group.style.opacity = opacity;
            _group.style.translate = new Translate(right * _size.x, down * _size.y);
            _flash.style.opacity = flash;
            _confetti.Set(_national ? (float)t : -1f, _school);
        }

        private Vector2 _size;

        /// <summary>器を3Dの盤面の枠に重ねる（枠が無ければ画面いっぱいのまま）。</summary>
        private void FitToBoard()
        {
            if (_board == null || _root.parent == null) return;
            var b = _root.parent.WorldToLocal(_board.worldBound);
            if (!(b.width > 0f) || !(b.height > 0f)) return;
            _size = b.size;
            _root.style.left = b.x;
            _root.style.top = b.y;
            _root.style.width = b.width;
            _root.style.height = b.height;
            _root.style.right = _root.style.bottom = StyleKeyword.Auto;
        }
    }
}
