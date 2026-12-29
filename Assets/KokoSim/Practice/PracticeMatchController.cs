using KokoSim.Engine.Practice;
using KokoSim.Unity.Components;  // UiComponents / ScoreboardStrip
using KokoSim.Unity.Shell;       // WeekAdvance / TopBarMeters / TeamOverall
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Practice
{
    /// <summary>
    /// 練習試合画面（設計書06 §3.3c）。状態は <see cref="PracticeMatchState"/>、組み立ては <see cref="PracticeBoard"/>。
    /// ここは操作の受け口だけを持つ。目的のタブで相手が入れ替わり、カードの「申し込む」で申し込む。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PracticeMatchController : MonoBehaviour
    {
        private PracticeMatchState _state;
        private VisualElement _root;

        private void OnEnable()
        {
            _state = new PracticeMatchState();
            _root = GetComponent<UIDocument>().rootVisualElement;

            // 全タブ共通の進週処理へ集約（issue #134: 大会モード中はホームへ回送して日送りへ引き継ぐ）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            Render();
        }

        /// <summary>目的を選ぶ（撮影・自動検証からも呼ぶ）。</summary>
        public void SelectAim(PracticeAim aim)
        {
            _state.SelectAim(aim);
            Render();
        }

        /// <summary>申し込む（撮影・自動検証からも呼ぶ）。</summary>
        public void Request(int schoolId)
        {
            _state.Request(schoolId);
            Render();
        }

        private void Render()
        {
            RenderTopBar();
            var v = _state.BuildView();
            PracticeBoard.FillBand(_root.Q("pm-band"), v);
            PracticeBoard.FillTabs(_root.Q("pm-tabs"), v, SelectAim);
            PracticeBoard.FillCards(_root.Q("pm-body"), v, Request);
        }

        /// <summary>共通トップバーの動的値（週・メーター・自校の総合ランク）を埋める。他画面と同じ単一ソース。</summary>
        private void RenderTopBar()
        {
            ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);   // 部費残高・名声（ManagerService 単一ソース）
            var rank = _root.Q<VisualElement>("team-rank");
            if (rank == null) return;
            rank.Clear();
            rank.Add(UiComponents.RankChipLegacy(TeamOverall.GradeOf(RosterService.Active)));
        }
    }
}
