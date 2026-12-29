using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Unity.Components;  // 部品辞書（RankChip）
using KokoSim.Unity.Shell;       // WeekAdvance / ScoreboardStrip / TopBarMeters / ScreenRouter

namespace KokoSim.Unity.Scout
{
    /// <summary>
    /// スカウト画面（設計書06 §3.6・設計書04 §2.1 受動枠 ／ §2.4 スカウト）。
    /// 状態は <see cref="ScoutState"/>、組み立ては <see cref="ScoutBoard"/>。ここは操作の受け口だけを持つ。
    /// 候補の表で押した子が空いた枠のカードに入り、カードの「訪問する」で口説く。
    /// 表示するのは <see cref="ProspectService"/> / <see cref="ScoutService"/> が持つ確定済みの状態だけで、
    /// ここでは何も抽選しない。スカウト網の契約はスカウトとの会話で決める（issue #1064・#1594）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ScoutScreenController : MonoBehaviour
    {
        private ScoutState _state;
        private VisualElement _root;
        private ScoutView _view;
        /// <summary>選んでいる候補（<see cref="ScoutView.Rows"/> の添字。-1＝なし）。</summary>
        private int _picked = -1;
        /// <summary>枠のカードの並び（口説き始めた順）。画面を離れて戻っても保つ。</summary>
        private readonly List<int> _order = new List<int>();
        private string _notice = "";

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;

            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(() => { _notice = ""; Render(); });

            _state = new ScoutState { Tab = ScoutState.DefaultTab() };

            // 条件の会話（入部の約束）から戻ったときは、訪問していた候補を選び直す。
            _picked = ScoutService.TakeReturnSelection();
            _notice = "";
            Render();
        }

        /// <summary>候補を選ぶ（撮影・自動検証からも呼ぶ）。</summary>
        public void Select(int index)
        {
            _picked = index;
            _notice = ""; // 前の候補の訪問結果の文を残さない（issue #2584）
            Render();
        }

        /// <summary>タブを切り替える（撮影・自動検証からも呼ぶ）。</summary>
        public void SelectTab(ScoutTab tab)
        {
            _state.Tab = tab;
            _picked = -1;
            _notice = "";
            Render();
        }

        /// <summary>撮影・自動検証用に、選んでいる候補（無ければ先頭）を訪問する。</summary>
        public void Visit() => Visit(_picked >= 0 ? _picked : 0);

        /// <summary>1回訪問する（費用は部費から）。まだ対象にしていなければ枠を1つ使う。</summary>
        public void Visit(int index)
        {
            if (_view == null || index < 0 || index >= _view.Rows.Count || !_view.Rows[index].IsScout) return;
            _picked = index;
            // 手応えはカードに出る（訪問した時点の感触・4段）。入部の見込み（%）は出さない。
            _notice = ScoutService.Visit(index) switch
            {
                VisitResult.Visited => "",
                VisitResult.VisitedWithRivalMove => "競合校も動いた",
                VisitResult.SlotsFull => "枠が埋まっている",
                VisitResult.NotEnoughFunds => "部費が足りない",
                _ => "いまは訪問できない",
            };
            Render();
        }

        private void Render()
        {
            _view = _state.BuildView();
            RenderTopBar();

            var actions = new ScoutBoardActions
            {
                SelectTab = SelectTab,
                SelectField = i => { _state.SelectField(i); Render(); },
                // 押すと契約→分野の会話を積み、ホームで読み終えたらこの画面へ戻る（回送は ScoutService.NavigatePending）。
                Contract = () => ScoutService.RaiseContractFromScreen(),
                Pick = Select,
                Visit = Visit,
            };
            ScoutBoard.FillBand(_root.Q<VisualElement>("sc-band"), _view, actions);
            ScoutBoard.FillBody(_root.Q<VisualElement>("sc-body"), _view,
                ScoutState.SlotCards(_view, _order, _picked), _picked, _notice, actions);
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
