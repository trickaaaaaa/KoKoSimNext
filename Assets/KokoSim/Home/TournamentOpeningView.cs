using System;
using KokoSim.Engine.Match.Field;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 大会の開幕の幕（設計書06 §3.10c・2026-12-30 オーナー決定「A 入場行進の幕」）。ホームの全画面の幕。
    /// 上に決勝の球場の全景、帯（自校の色）に大会名、下に出場校の数・勝ち上がれる数・初戦の日と相手。球場の絵が無い
    /// ブラウザ体験版は、自校の色の地にグラウンドの白線を引く。押せばすぐ、何もしなければ
    /// <see cref="EndSec"/> 秒で閉じる。中身は <see cref="TournamentOpeningFacts"/>。
    /// </summary>
    public sealed class TournamentOpeningView
    {
        private const float ShadeSec = 0.20f, BandSec = 0.45f, TitleFrom = 0.25f, FactsFrom = 0.45f, FadeSec = 0.35f;
        /// <summary>この時刻から消え始める[秒]。</summary>
        public const float HoldUntil = 2.6f;
        /// <summary>閉じる時刻[秒]。</summary>
        public const float EndSec = HoldUntil + 0.3f;
        private const float MaxStep = 0.05f;    // 重いコマの後に場面が飛ばないようにする[秒]

        private readonly VisualElement _host, _body, _photo, _band, _title, _facts, _goalBox, _opponentBox, _opponentRank;
        private readonly Label _stadium, _season, _name, _schools, _goalLabel, _goal, _first, _opponent;
        private Texture2D _picture;
        private readonly Action _onClosed;
        private bool _open;
        private float _clock;

        public TournamentOpeningView(VisualElement host, Action onClosed)
        {
            _host = host;
            _onClosed = onClosed;
            if (_host == null) return;
            _body = _host.Q("to-body");
            _photo = _host.Q("to-photo");
            _body.Q("to-lines").generateVisualContent += PaintField;
            _stadium = _host.Q<Label>("to-stadium");
            _band = _host.Q("to-band");
            _title = _host.Q("to-title");
            _facts = _host.Q("to-facts");
            _season = _host.Q<Label>("to-season");
            _name = _host.Q<Label>("to-name");
            _schools = _host.Q<Label>("to-schools");
            _goalBox = _host.Q("to-goal-box");
            _goalLabel = _host.Q<Label>("to-goal-label");
            _goal = _host.Q<Label>("to-goal");
            _first = _host.Q<Label>("to-first");
            _opponentBox = _host.Q("to-opponent-box");
            _opponent = _host.Q<Label>("to-opponent");
            _opponentRank = _host.Q("to-opponent-rank");
            _host.RegisterCallback<PointerDownEvent>(OnPress);
        }

        public bool IsOpen => _open;

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            _host?.UnregisterCallback<PointerDownEvent>(OnPress);
            _open = false;
            DropPicture();
        }

        /// <summary>幕を開く。中身が無ければ何もせず false。</summary>
        public bool Open(TournamentOpeningFacts facts, Color accent)
        {
            if (_host == null || facts == null) return false;
            _season.text = facts.Season;
            _name.text = facts.Name;
            _name.EnableInClassList("to-name--long", facts.Name.Length > 12);
            DropPicture();
            _picture = PhotoFor(facts.Stadium);
            _photo.style.backgroundImage = _picture != null ? Background.FromTexture2D(_picture) : StyleKeyword.None;
            _body.EnableInClassList("to--plain", _picture == null);
            _body.style.backgroundColor = accent;
            _stadium.text = facts.StadiumLabel;
            Show(_stadium, _picture != null && facts.StadiumLabel != "");
            _band.style.backgroundColor = accent;
            _schools.text = facts.Schools.ToString();
            Show(_goalBox, facts.GoalLabel != "");
            _goalLabel.text = facts.GoalLabel;
            _goal.text = facts.GoalSchools.ToString();
            _first.text = facts.FirstMatch;
            Show(_opponentBox, facts.Opponent != "");
            _opponent.text = facts.Opponent;
            _opponent.EnableInClassList("to-opponent--long", facts.Opponent.Length > 7);
            _opponentRank.Clear();
            if (facts.OpponentGrade != "") _opponentRank.Add(UiComponents.RankChip(facts.OpponentGrade));

            _clock = 0f;
            _open = true;
            _host.style.display = DisplayStyle.Flex;
            Pose();
            return true;
        }

        /// <summary>毎コマ呼ぶ（ホームの Update）。</summary>
        public void Tick(float dt)
        {
            if (!_open) return;
            _clock += Mathf.Clamp(dt, 0f, MaxStep);
            if (_clock >= EndSec) { Close(); return; }
            Pose();
        }

        private void OnPress(PointerDownEvent _)
        {
            if (_open) Close();
        }

        private void Close()
        {
            _open = false;
            _host.style.display = DisplayStyle.None;
            DropPicture();
            _onClosed?.Invoke();
        }

        private void Pose()
        {
            _host.style.opacity = Mathf.Min(Mathf.Clamp01(_clock / ShadeSec), Mathf.Clamp01((EndSec - _clock) / (EndSec - HoldUntil)));
            _band.style.scale = new Scale(new Vector2(1f - Mathf.Pow(1f - Mathf.Clamp01(_clock / BandSec), 3f), 1f));
            _title.style.opacity = Mathf.Clamp01((_clock - TitleFrom) / FadeSec);
            var f = Mathf.Clamp01((_clock - FactsFrom) / FadeSec);
            _facts.style.opacity = f;
            _facts.style.translate = new Translate(0f, 40f * Mathf.Pow(1f - f, 3f));
        }

        /// <summary>球場の絵の引き方。検査・撮影でブラウザ体験版（絵が無い）の見た目にするために差し替える。</summary>
        internal static Func<Stadium, Texture2D> PhotoFor = StadiumPhotos.Load;

#if UNITY_EDITOR
        /// <summary>【撮影用】ブラウザ体験版の見た目（球場の絵なし）にする／戻す。</summary>
        public static void HidePhotosForCapture() => PhotoFor = _ => null;
        public static void ShowPhotosForCapture() => PhotoFor = StadiumPhotos.Load;
#endif

        private void DropPicture()
        {
            if (_picture == null) return;
            _photo.style.backgroundImage = StyleKeyword.None;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_picture);
            else UnityEngine.Object.DestroyImmediate(_picture);
            _picture = null;
        }

        /// <summary>グラウンドの白線（本塁を画面の下に置いた内野と外野フェンス）。絵が無いときの背景。</summary>
        private static void PaintField(MeshGenerationContext ctx)
        {
            var r = ctx.visualElement.contentRect;
            if (r.width < 4f || r.height < 4f) return;
            var p = ctx.painter2D;
            float cx = r.width * 0.5f, home = r.height * 1.12f, d = r.height * 0.522f;   // d＝塁間の対角線の半分
            p.strokeColor = new Color(1f, 1f, 1f, 0.2f);
            p.lineWidth = 10f;
            void Line(params Vector2[] points)
            {
                p.BeginPath();
                p.MoveTo(points[0]);
                for (var i = 1; i < points.Length; i++) p.LineTo(points[i]);
                p.Stroke();
            }
            Line(new Vector2(cx - 2f * d, home - 2f * d), new Vector2(cx, home), new Vector2(cx + 2f * d, home - 2f * d));
            Line(new Vector2(cx - d, home - d), new Vector2(cx, home - 2f * d), new Vector2(cx + d, home - d));
            p.BeginPath();
            p.Arc(new Vector2(cx, home - d), 74f, 0f, 360f);
            p.Stroke();
            p.fillColor = new Color(1f, 1f, 1f, 0.34f);
            foreach (var b in new[] { new Vector2(cx - d, home - d), new Vector2(cx, home - 2f * d), new Vector2(cx + d, home - d) })
            {
                p.BeginPath();
                p.MoveTo(b + new Vector2(0f, -28f));
                p.LineTo(b + new Vector2(28f, 0f));
                p.LineTo(b + new Vector2(0f, 28f));
                p.LineTo(b + new Vector2(-28f, 0f));
                p.ClosePath();
                p.Fill();
            }
        }

        private static void Show(VisualElement e, bool on) => e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
