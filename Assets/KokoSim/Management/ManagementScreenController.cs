using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Unity.Components;  // 部品辞書（RankChip / ScoreboardStrip）
using KokoSim.Unity.Shell;       // WeekAdvance / TopBarMeters / RosterService / TeamOverall

namespace KokoSim.Unity.Management
{
    /// <summary>
    /// 経営画面（設計書06 §3.7・設計書04 §1.4 資金・設計書03 §4 施設）。
    /// 状態は <see cref="ManagementState"/>、組み立ては <see cref="ManagementBoard"/>。ここは操作の受け口と確認の窓だけを持つ。
    /// 購入の可否・資金の減算はエンジン（<see cref="KokoSim.Engine.Career.FacilityPurchase"/>）が判定する（UI-BUILD-METHOD 大原則④）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ManagementScreenController : MonoBehaviour
    {
        private ManagementState _state;
        private VisualElement _root;
        private VisualElement _confirm;
        private System.Action _onConfirmYes;   // 確認で「はい」を押したときの実行（購入／契約）

        private void OnEnable()
        {
            _state = new ManagementState();
            _root = GetComponent<UIDocument>().rootVisualElement;

            // 全タブ共通の進週処理へ集約（issue #134: 大会モード中はホームへ回送して日送りへ引き継ぐ）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            // 購入・年契約の確認（issue #1534）。暗幕のクリックと Esc は「いいえ」と同じ。
            _confirm = _root.Q<VisualElement>("mn-confirm");
            _onConfirmYes = null;
            if (_confirm != null)
            {
                _confirm.style.display = DisplayStyle.None;
                _confirm.focusable = true;
                _confirm.RegisterCallback<ClickEvent>(_ => CloseConfirm());
                _confirm.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode == KeyCode.Escape) { CloseConfirm(); e.StopPropagation(); }
                });
                _confirm.Q<VisualElement>(className: "modal-card")?.RegisterCallback<ClickEvent>(e => e.StopPropagation());
                var yes = _confirm.Q<Button>("mn-confirm-yes");
                if (yes != null) yes.clicked += () =>
                {
                    var run = _onConfirmYes;
                    CloseConfirm();
                    run?.Invoke();
                };
                var no = _confirm.Q<Button>("mn-confirm-no");
                if (no != null) no.clicked += CloseConfirm;
            }

            Render();
        }

        /// <summary>購入・年契約の前に「○○を○万で買いますか？ はい／いいえ」を出す（issue #1534）。</summary>
        private void AskConfirm(FacilityLedgerRow r, System.Action onYes)
        {
            if (_confirm == null) { onYes(); return; }
            var q = _confirm.Q<Label>("mn-confirm-q");
            if (q != null) q.text = ManagementState.ConfirmQuestion(r);
            _onConfirmYes = onYes;
            _confirm.style.display = DisplayStyle.Flex;
            _confirm.BringToFront();
            _confirm.Focus();
        }

        private void CloseConfirm()
        {
            _onConfirmYes = null;
            if (_confirm != null) _confirm.style.display = DisplayStyle.None;
        }

        /// <summary>確認を開いている間の問い（自動検証用・閉じていれば null）。</summary>
        public string PendingConfirmQuestion
            => _confirm != null && _confirm.resolvedStyle.display == DisplayStyle.Flex
                ? _confirm.Q<Label>("mn-confirm-q")?.text
                : null;

        /// <summary>スクショ・自動検証用に1段買う（通常はカードの「買う」）。</summary>
        public void Buy(string facilityId)
        {
            _state.Buy(facilityId);
            Render();
        }

        /// <summary>年契約の段を1つ上げる（契約する）。</summary>
        public void Sign(string contractId)
        {
            _state.Sign(contractId);
            Render();
        }

        /// <summary>年契約の解約を予約する（段が下がるのは年度末の総括の後）。</summary>
        public void Cancel(string contractId)
        {
            _state.Cancel(contractId);
            Render();
        }

        /// <summary>解約の予約を取り消す。</summary>
        public void CancelCancel(string contractId)
        {
            _state.CancelCancel(contractId);
            Render();
        }

        private void Render()
        {
            var v = _state.BuildView();
            RenderTopBar();
            ManagementBoard.FillBand(_root.Q("mn-band"), v);
            ManagementBoard.FillShelves(_root.Q("mn-body"), v, new ManagementActions
            {
                // 押したら確認を挟む（issue #1534）
                Buy = r => AskConfirm(r, () => Buy(r.Id)),
                Sign = r => AskConfirm(r, () => Sign(r.Id)),
                Cancel = r => Cancel(r.Id),
                Keep = r => CancelCancel(r.Id),
            });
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
