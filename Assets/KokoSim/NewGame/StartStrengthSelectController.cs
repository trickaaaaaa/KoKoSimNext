using KokoSim.Engine.Season;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.NewGame
{
    /// <summary>
    /// 始めるときの強さの選択画面（体験版だけ・issue #2288）。タイトルの「はじめから」→ここで弱小／中堅／強豪の
    /// 1枚を押す → そのまま県選択（<see cref="PrefectureSelectController"/>）へ。確定ボタンは置かない（案A）。
    ///
    /// 決めるのは強さだけ（<see cref="NewGameSelection.StartStrength"/> に据える）。学校を作るのは設定画面の
    /// <c>SaveGameIO.StartNewSchool</c> の1経路のまま。製品版ではこの画面に来ない（<see cref="DemoGate.Enabled"/>）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StartStrengthSelectController : MonoBehaviour
    {
        public const string ScreenName = "StartStrengthSelect";

        private VisualElement _root;
        private Button _back;
        private VisualElement _weak, _middle, _strong;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _back = _root.Q<Button>("sss-back");
            _weak = _root.Q<VisualElement>("sss-weak");
            _middle = _root.Q<VisualElement>("sss-middle");
            _strong = _root.Q<VisualElement>("sss-strong");

            var strongAim = _root.Q<Label>("sss-strong-aim");
            if (strongAim != null) strongAim.text = StrongAimText(DisplayNames.Current.Koshien);
            var strongGoal = _root.Q<Label>("sss-strong-goal");
            if (strongGoal != null) strongGoal.text = "めざせ" + DisplayNames.Current.Koshien;
            DrawShape(_weak, "sss-weak-radar", StartStrength.Weak);
            DrawShape(_middle, "sss-middle-radar", StartStrength.Middle);
            DrawShape(_strong, "sss-strong-radar", StartStrength.Strong);

            if (_back != null) _back.clicked += OnBack;
            _weak?.RegisterCallback<ClickEvent>(OnWeak);
            _middle?.RegisterCallback<ClickEvent>(OnMiddle);
            _strong?.RegisterCallback<ClickEvent>(OnStrong);
        }

        private void OnDisable()
        {
            if (_back != null) _back.clicked -= OnBack;
            _weak?.UnregisterCallback<ClickEvent>(OnWeak);
            _middle?.UnregisterCallback<ClickEvent>(OnMiddle);
            _strong?.UnregisterCallback<ClickEvent>(OnStrong);
        }

        private static readonly CustomStyleProperty<Color> CardColor = new CustomStyleProperty<Color>("--sss-color");

        /// <summary>始めたときの6つの力の形。強さは形の大きさだけで見せる（数字は出さない）。</summary>
        private void DrawShape(VisualElement card, string radarName, StartStrength strength)
        {
            if (card == null) return;
            var radar = new RadarChartView(_root.Q(radarName), 0.38f, 1.18f, RadarLabelSize.Large);
            radar.SetData(TeamRadarAxes.WithoutNumbers(StartStrengthShapes.Of(strength)), "D");
            card.RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                if (e.customStyle.TryGetValue(CardColor, out var color)) radar.SetAccent(color);
            });
        }

        /// <summary>「強豪」のカードの文。大会名は表示名の表から差し込む（実名を UXML に直書きしない・#1319）。</summary>
        public static string StrongAimText(string koshien) => "上位校とも互角に戦える。\n" + koshien + "も夢ではない！？";

        private static void OnWeak(ClickEvent _) => Pick(StartStrength.Weak);
        private static void OnMiddle(ClickEvent _) => Pick(StartStrength.Middle);
        private static void OnStrong(ClickEvent _) => Pick(StartStrength.Strong);

        /// <summary>強さを据えて県選択へ進む（撮影・テストからも呼ぶ）。</summary>
        public static void Pick(StartStrength strength)
        {
            NewGameSelection.SetStartStrength(strength);
            // クリック配信中に同期 Show すると UITK のイベント木が壊れる（ScreenRouter.cs 冒頭コメント）。
            ScreenRouter.Instance?.ShowDeferred(PrefectureSelectController.ScreenName);
        }

        private static void OnBack() => ScreenRouter.Instance?.ShowDeferred("TitleScreen");
    }
}
