using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match.Telops
{
    /// <summary>流れるテロップの種類（素材・色・位置の組）。作り・重ね順・タイムラインは共通。</summary>
    public enum GameTelopKind
    {
        PlayBall,
        GameSet,
        /// <summary>タイブレーク（プレイボールと同じ作り・素材と位置だけ差し替え。厚みと横棒はスクールカラー）。</summary>
        TieBreak,
    }

    /// <summary>
    /// プレイボール／ゲームセット／タイブレーク（issue #1179 §1・§4）。作り・重ね順・タイムラインは共通で、
    /// 素材・色・位置だけ差し替える（<see cref="Play"/> の <see cref="GameTelopKind"/>）。合計約4.0秒、右から流れてきて
    /// 少し中央で止まり、左へ抜けていく。寿命の正典は呼び出し側（MatchLiveControllerの
    /// gameTelopHoldSeconds）のまま＝ここは渡された経過秒(elapsed)を動きへ変換するだけ。
    /// </summary>
    public sealed class GameTelopView
    {
        private static readonly Color GameSetTint = new Color32(0x24, 0x32, 0x4a, 0xff);

        private readonly VisualElement _dim;
        private readonly VisualElement _linesHost;
        private readonly VisualElement[] _lines;
        private readonly VisualElement _group;
        private readonly VisualElement _shadow;
        private readonly VisualElement _extrude;
        private readonly VisualElement _face;
        private readonly VisualElement _sub;
        private readonly VisualElement _barLeft;
        private readonly VisualElement _barRight;

        public GameTelopView(VisualElement root)
        {
            _dim = root.Q<VisualElement>("gt-dim");
            _linesHost = root.Q<VisualElement>("gt-lines");
            _lines = new[]
            {
                root.Q<VisualElement>("gt-line-1"), root.Q<VisualElement>("gt-line-2"),
                root.Q<VisualElement>("gt-line-3"), root.Q<VisualElement>("gt-line-4"),
                root.Q<VisualElement>("gt-line-5"),
            };
            _group = root.Q<VisualElement>("gt-group");
            _shadow = root.Q<VisualElement>("gt-shadow");
            _extrude = root.Q<VisualElement>("gt-extrude");
            _face = root.Q<VisualElement>("gt-face");
            _sub = root.Q<VisualElement>("gt-sub");
            _barLeft = root.Q<VisualElement>("gt-bar-left");
            _barRight = root.Q<VisualElement>("gt-bar-right");
        }

        /// <summary>種類ごとの USS のクラスの頭（tl-pb-／tl-gs-／tl-tb-）。位置・素材は USS（Telops.uss）が持つ。</summary>
        private static readonly string[] Prefixes = { "tl-pb", "tl-gs", "tl-tb" };

        private static string PrefixOf(GameTelopKind kind)
        {
            switch (kind)
            {
                case GameTelopKind.GameSet: return "tl-gs";
                case GameTelopKind.TieBreak: return "tl-tb";
                default: return "tl-pb";
            }
        }

        /// <summary>この回の素材・色を決める（プレイボール・タイブレーク＝スクールカラー／ゲームセット＝濃紺固定）。
        /// 呼び出し側（MatchLiveController）が器の表示/非表示とクロックをまだ持つ＝ここでは変えない。</summary>
        public void Play(GameTelopKind kind, Color accent)
        {
            var p = PrefixOf(kind);
            SetVariant(_shadow, $"{p}-shadow");
            SetVariant(_extrude, $"{p}-extrude");
            SetVariant(_face, $"{p}-face");
            SetVariant(_sub, $"{p}-sub");
            SetVariant(_barLeft, $"{p}-bar {p}-bar-left");
            SetVariant(_barRight, $"{p}-bar {p}-bar-right");
            var isGameSet = kind == GameTelopKind.GameSet;

            // 厚みの型（extrude）の着色: プレイボール＝スクールカラー／ゲームセット＝濃紺固定
            // （issue #1179 §4「勝っても負けても同じトーン」）。
            var tint = isGameSet ? GameSetTint : accent;
            _extrude.style.unityBackgroundImageTintColor = new StyleColor(tint);

            // スピード線3本目とプレイボール・タイブレークの横棒だけが差し色（issue §1・§4）。ゲームセットの横棒は
            // 白固定（USSの tl-gs-bar が塗る）＝前の回のインラインの色を外してUSSへ戻す（外さないとスクールカラーが残る）。
            _lines[2].style.backgroundColor = new StyleColor(tint);
            var barColor = isGameSet ? new StyleColor(StyleKeyword.Null) : new StyleColor(accent);
            _barLeft.style.backgroundColor = barColor;
            _barRight.style.backgroundColor = barColor;

            Tick(0.0);
        }

        /// <summary>毎フレーム呼ぶ。elapsedは再生速度で縮めた後の秒数（呼び出し側のgameTelopClock）。</summary>
        public void Tick(double elapsed)
        {
            // 1) 暗幕: 0.00→0.60 フェードイン、3.40まで保つ、3.40→4.00 フェードアウト。
            double dimOpacity;
            if (elapsed < 0.60) dimOpacity = TelopEasing.Segment(elapsed, 0.0, 0.60, 0.0, 1.0, TelopEasing.EaseInOut);
            else if (elapsed < 3.40) dimOpacity = 1.0;
            else dimOpacity = TelopEasing.Segment(elapsed, 3.40, 4.00, 1.0, 0.0, TelopEasing.EaseInOut);
            _dim.style.opacity = (float)dimOpacity;

            // 2) スピード線: 1回目0.00-0.55（最大不透明度1）、2回目3.15-3.85（最大0.9）。
            //    どちらも「まとめてxを+1700から-1700へ」・不透明度は最初0.1秒で立ち上がり終わりで戻す。
            if (elapsed >= 0.0 && elapsed <= 0.55) ApplyLinesBurst(elapsed, 0.0, 0.55, 1.0);
            else if (elapsed >= 3.15 && elapsed <= 3.85) ApplyLinesBurst(elapsed, 3.15, 3.85, 0.9);
            else _linesHost.style.opacity = 0f;

            // 3) 巨大な英字(ghost)は出さない（2026-11-21 監督決定＝やかましい）。番号は issue の表に合わせて欠番のまま。

            // 4) 文字のまとまり（shadow/extrude/face/sub/バー、issue表の4〜7）: 1つのwrapperに translateX。
            //    0.00→0.65 OutExpo(+1800→0)。0.65→3.20 等速(0→-32)。3.20→3.90 InExpo(-32→-1900)。
            double groupX;
            if (elapsed < 0.65) groupX = TelopEasing.Segment(elapsed, 0.0, 0.65, 1800.0, 0.0, TelopEasing.OutExpo);
            else if (elapsed < 3.20) groupX = TelopEasing.Segment(elapsed, 0.65, 3.20, 0.0, -32.0, TelopEasing.Linear);
            else groupX = TelopEasing.Segment(elapsed, 3.20, 3.90, -32.0, -1900.0, TelopEasing.InExpo);
            _group.style.translate = new Translate(new Length((float)groupX), 0, 0);
        }

        private void ApplyLinesBurst(double elapsed, double burstStart, double burstEnd, double maxOpacity)
        {
            var dur = burstEnd - burstStart;
            var local = elapsed - burstStart;
            var x = TelopEasing.Segment(local, 0.0, dur, 1700.0, -1700.0, TelopEasing.Linear);
            double op;
            if (local < 0.1) op = TelopEasing.Segment(local, 0.0, 0.1, 0.0, maxOpacity, TelopEasing.Linear);
            else if (local > dur - 0.1) op = TelopEasing.Segment(local, dur - 0.1, dur, maxOpacity, 0.0, TelopEasing.Linear);
            else op = maxOpacity;
            _linesHost.style.translate = new Translate(new Length((float)x), 0, 0);
            _linesHost.style.opacity = (float)op;
        }

        /// <summary>種類のクラス（tl-pb-／tl-gs-／tl-tb- で始まるもの）を全部外してから、この回のクラスを付ける。</summary>
        private static void SetVariant(VisualElement e, string classes)
        {
            foreach (var c in new System.Collections.Generic.List<string>(e.GetClasses()))
                foreach (var p in Prefixes)
                    if (c.StartsWith(p + "-", System.StringComparison.Ordinal)) { e.RemoveFromClassList(c); break; }
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
        }
    }
}
