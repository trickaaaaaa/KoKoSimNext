using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Unity.Components;  // 部品辞書（RankChip / AbilityRow）
using KokoSim.Unity.Players;     // AbilityBar / RadarAxis を共用
using KokoSim.Unity.Shell;       // GameClock / RosterService / RankPalette

namespace KokoSim.Unity.Practice
{
    /// <summary>
    /// 練習試合画面（設計書03 §週ターン③ 週末アクション・設計書04 §名声）。
    /// 左に同県内の申込先テーブル（行高32px・数値右揃え）、右に選択した相手の6角形＋6指標＋申込条件。
    /// 主要操作は「申し込む」1つだけ（UI原則⑦）。アクセント（lamp）もそのCTAだけに使う（UI原則②）。
    /// 6角形の描画はチーム総合力パネルと同じ流儀（Painter2D＋頂点カラーメッシュ・ランク連動色）で、
    /// 軸の並びも同一なので自校のレーダーと見比べられる。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PracticeMatchController : MonoBehaviour
    {
        private PracticeMatchState _state;
        private VisualElement _root;
        private RadarChartView _radar;

        private readonly List<AbilityBar> _factors = new List<AbilityBar>();

        // 高さ190の枠に、軸の名前と数字（1行・高さ約30）を上下に置いた残りが図の大きさ。左右は図の頂点の外へ逃がす（#3461）。
        internal const float RadiusFactor = 0.31f;
        private const float LabelOffset = 1.32f;
        private const float LabelSpreadX = 1.56f;

        internal static RadarChartView BuildRadar(VisualElement host)
            => new RadarChartView(host, RadiusFactor, LabelOffset, RadarLabelSize.Normal, LabelSpreadX);

        private void OnEnable()
        {
            _state = new PracticeMatchState();
            _root = GetComponent<UIDocument>().rootVisualElement;

            // 全タブ共通の進週処理へ集約（issue #134: 大会モード中はホームへ回送して日送りへ引き継ぐ）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            var request = _root.Q<Button>("pm-request");
            if (request != null) request.clicked += () => { _state.Request(); Render(); };

            // レーダーは部品辞書の共通部品（描画＋軸ラベル配置は RadarChartView が持つ）。
            _radar = BuildRadar(_root.Q<VisualElement>("pm-radar"));

            Render();
        }

        /// <summary>スクショ・自動検証用に相手を選ぶ（通常は行クリック）。</summary>
        public void SelectOpponent(int schoolId)
        {
            _state.Select(schoolId);
            Render();
        }

        private void Render()
        {
            var v = _state.BuildView();

            RenderTopBar();
            SetText("pm-own", v.OwnLabel);
            SetText("pm-cost", v.CostText);
            SetText("pm-count", v.Opponents.Count + "校");
            // 遠征（年契約）を結んだ年は県外校も並ぶので、見出しの但し書きを合わせる。
            SetText("pm-list-title", v.IncludesAwaySchools ? "申込先（県内校＋遠征先）" : "申込先（県内校）");

            RenderList(v.Opponents, v.SelectedSchoolId);
            RenderDetail(v.Selected);

            var status = _root.Q<Label>("pm-status");
            if (status != null)
            {
                status.text = v.StatusText;
                status.EnableInClassList("pm-status--warn", v.StatusIsWarning);
            }

            var cta = _root.Q<Button>("pm-request");
            if (cta != null)
            {
                cta.text = v.ActionLabel;
                cta.SetEnabled(v.ActionEnabled);
                cta.EnableInClassList("pm-cta--off", !v.ActionEnabled);
            }
        }

        /// <summary>共通トップバーの動的値（週・メーター・自校の総合ランク）を埋める。他画面と同じ単一ソース。</summary>
        private void RenderTopBar()
        {
            KokoSim.Unity.Components.ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);   // 部費残高・名声（ManagerService 単一ソース）
            var rank = _root.Q<VisualElement>("team-rank");
            if (rank == null) return;
            rank.Clear();
            rank.Add(UiComponents.RankChipLegacy(TeamOverall.GradeOf(RosterService.Active)));
        }

        private void RenderList(List<PracticeOpponentRow> rows, int selectedId)
        {
            var host = _root.Q<VisualElement>("pm-list");
            if (host == null) return;
            host.Clear();
            foreach (var r in rows) host.Add(BuildRow(r, selectedId));
        }

        private VisualElement BuildRow(PracticeOpponentRow r, int selectedId)
        {
            var row = new VisualElement();
            row.AddToClassList("pm-row");
            if (r.SchoolId == selectedId) row.AddToClassList("pm-row--on");

            // 学校の欄。遠征契約中は県外校も並ぶので、県外の行にだけ県名を小さく添える
            // （どこへ遠征するのかが行を読むだけで拾える・UI原則⑥）。県内の行は従来どおり校名だけ。
            var nameCell = new VisualElement();
            nameCell.AddToClassList("pm-row__namecell");
            var name = new Label(r.Name);
            name.AddToClassList("pm-row__name");
            name.AddToClassList("f-display");   // 校名は明朝（書体3役）
            nameCell.Add(name);
            if (!string.IsNullOrEmpty(r.PrefectureName))
            {
                var pref = new Label(r.PrefectureName);
                pref.AddToClassList("pm-row__pref");
                nameCell.Add(pref);
            }
            row.Add(nameCell);

            var tier = new VisualElement();
            tier.AddToClassList("pm-row__tier");
            tier.Add(UiComponents.RankChip(r.TierLetter));
            row.Add(tier);

            var overall = new Label(r.Overall.ToString());
            overall.AddToClassList("pm-row__num");
            overall.AddToClassList("f-num-bd");
            row.Add(overall);

            var trad = new Label(r.Tradition);
            trad.AddToClassList("pm-row__trad");
            row.Add(trad);

            // 受諾見込み。低い相手は淡色にして「断られやすさ」を一目で拾えるようにする（UI原則⑥）。
            var accept = new Label(r.AcceptPercent + "%");
            accept.AddToClassList("pm-row__num");
            var weak = r.AcceptPercent < 40;
            accept.AddToClassList(weak ? "f-minor" : "f-num-bd");
            if (weak) accept.AddToClassList("pm-row__num--weak");
            row.Add(accept);

            var id = r.SchoolId;
            row.RegisterCallback<ClickEvent>(_ => SelectOpponent(id));
            return row;
        }

        private void RenderDetail(PracticeOpponentDetail d)
        {
            SetText("pm-detail-name", d == null
                ? "未選択"
                : d.Name + "　総合 " + d.TierLetter + "（" + d.Overall + "）　受諾見込み " + d.AcceptPercent + "%");

            _factors.Clear();
            if (d != null) _factors.AddRange(d.Factors);

            var host = _root.Q<VisualElement>("pm-factors");
            if (host != null)
            {
                host.Clear();
                if (d == null)
                {
                    var empty = new Label("左の一覧から相手校を選ぶと、6指標の戦力が表示されます");
                    empty.AddToClassList("pm-empty");
                    empty.AddToClassList("f-minor");
                    host.Add(empty);
                }
                else
                {
                    foreach (var f in _factors)
                        host.Add(UiComponents.AbilityRow(new AbilityRowData
                        {
                            Label = f.Label,
                            Value = f.Value.ToString(),
                            Pct = f.Pct,
                            Grade = f.Grade,
                            Size = AbilityRowSize.Compact,   // 6行がカードの高さに収まる行高（通常の行だと押しつぶされて項目名がずれる）
                        }));
                }
            }

            _radar.SetData(d?.Radar, d?.TierLetter);
        }

        private void SetText(string name, string text)
        {
            var l = _root.Q<Label>(name);
            if (l != null) l.text = text;
        }

    }
}
