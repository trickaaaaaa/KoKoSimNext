using KokoSim.Unity.Components;   // 部品辞書（RankChip / ScoreboardStrip）
using KokoSim.Unity.MatchResult;  // 過去の試合の結果画面
using KokoSim.Unity.Shell;        // GameSession / RosterService / WeekAdvance
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Records
{
    /// <summary>
    /// 記録の画面（設計書06 §3.8・2026-12-30 オーナー決定「A+C」。旧キャリア画面もここへ統合した）。
    /// 状態は <see cref="RecordsState"/>、組み立ては <see cref="RecordsBoard"/>。ここは操作の受け口だけを持つ。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class RecordsScreenController : MonoBehaviour
    {
        /// <summary>
        /// 次に開いたとき選んでおく年（0＝既定のいちばん新しい年）。過去の試合の結果画面から「閉じる」で戻るとき、
        /// 見ていた年へ戻すために使う（issue #1413）。一度きり。
        /// </summary>
        public static int ReturnYear;

        /// <summary>次に開いたとき、その年の最後の試合まで一覧を送る（ホームの試合結果の通知から来たとき）。一度きり。</summary>
        public static bool ShowLastMatch;

        private RecordsState _state;
        private VisualElement _root;

        private void OnEnable()
        {
            _state ??= new RecordsState();
            _root = GetComponent<UIDocument>().rootVisualElement;
            // 結果画面から戻ったときだけ、見ていた年と個人記録の切り替えを保つ
            _state.Reset();
            if (ReturnYear > 0) _state.SelectYear(ReturnYear);
            else _state.SelectPage(0);
            ReturnYear = 0;

            // 全タブ共通の進週処理へ集約（issue #134: 大会モード中はホームへ回送して日送りへ引き継ぐ）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            Render();
            if (ShowLastMatch) ScrollToLastMatch();
            ShowLastMatch = false;
        }

        /// <summary>スクショ・自動検証用に年を選ぶ（通常は表の年を押す）。</summary>
        public void SelectYear(int year)
        {
            _state.SelectYear(year);
            Render();
        }

        /// <summary>スクショ・自動検証用に個人記録を切り替える（0＝通算・1＝シーズン・2＝教え子）。</summary>
        public void SelectPage(int page)
        {
            _state.SelectPage(page);
            Render();
        }

        private void Render()
        {
            RenderTopBar();
            RecordsBoard.Fill(_root.Q("rc-main"), _state.BuildView(), new RecordsActions
            {
                SelectYear = SelectYear,
                Turn = d => { _state.Turn(d); Render(); },
                SelectPage = SelectPage,
                OpenMatch = m => MatchResultController.ShowPast(m.Record, () =>
                {
                    ReturnYear = SeasonClock.TournamentCalendarYear(m.Record.Kind, m.Record.Year);
                    ScreenRouter.Instance?.ShowDeferred("RecordsScreen");
                }),
            });
        }

        private void ScrollToLastMatch()
        {
            var list = _root.Q("rc-year")?.Q<ScrollView>();
            if (list == null || list.childCount == 0) return;
            var last = list[list.childCount - 1];
            // 高さが決まってから送る（開いた直後はまだ配置されていない）
            list.schedule.Execute(() => list.ScrollTo(last)).ExecuteLater(0);
        }

        /// <summary>共通トップバーの動的値（週・メーター・自校の総合ランク）を埋める。他画面と同じ単一ソース。</summary>
        private void RenderTopBar()
        {
            ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);
            var rank = _root.Q<VisualElement>("team-rank");
            if (rank == null) return;
            rank.Clear();
            rank.Add(UiComponents.RankChipLegacy(TeamOverall.GradeOf(RosterService.Active)));
        }
    }
}
