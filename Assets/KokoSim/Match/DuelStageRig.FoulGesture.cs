using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 球審のファウルの身ぶり（issue #3675・オーナー依頼 2027-01-02「審判が見えるシーンでは、ファウルのジェスチャーさせて」）。両手を頭の上へ上げて、
    /// 構えへ戻る。対決ビューのまま見せるファウルは当たった少し後、守備ビューで見せるファウルは行方が決まった時（一・三塁の塁審は
    /// <see cref="PlaceLineUmpire"/>）。収録は死球のタイムと同じ（<see cref="UmpireTimeClipName"/>）。絵だけで、判定は変えない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>収録の頭出し[秒]（手が動き出す手前）・速さ・構えからのつなぎ[s]。</summary>
        private const float FgSeek = 1.0f, FgRate = 1.35f, FgFade = 0.2f;
        /// <summary>対決ビューで当たってから・守備ビューで画面が切り替わってから、動き出すまで[s]。</summary>
        private const float FgAfterContact = 0.25f, FgAfterCut = 0.15f;
        /// <summary>手を開いている区間[収録の秒]（上げながら開き、下ろしながら戻す）。</summary>
        private const float FgOpenFrom = 1.27f, FgOpenTo = 1.74f, FgCloseFrom = 3.36f, FgCloseTo = 4.04f;

        /// <summary>手が下りたら構えへ戻り始める所[収録の秒]と、しゃがむまで[s]。収録の残りは約1.2秒立ったままで、終わりで構えへ飛ぶ。</summary>
        private const float FgReturnAt = 3.65f, FgReturnSeconds = 0.6f;

        /// <summary>捕手の返球を見せない球（2倍速以上など）は次の球までが短い＝身ぶりと構えへの戻りを速くする。</summary>
        private const float FgQuickRate = 2.2f, FgQuickReturnSeconds = 0.4f;

        private bool _fgQuick; private float _fgIn = -1f; private bool _fgFieldDone; private HbBlend _fgBlend;

        /// <summary>対決ビューのまま見せるファウルで、球審に両手を上げさせる。「ファール」を出す時に呼ぶ。</summary>
        public void UmpireCallsFoul() { if (Available && _umpire != null && !_hbOn) _fgIn = FgAfterContact; }

        private bool FoulGesturing => _umpire?.Clip != null && _umpire.Clip.name == UmpireTimeClipName && !_hbOn && !_toActive;

        private void StepFoulGesture(float dt)
        {
            if (_fgBlend != null && (_fgBlend.T += dt) >= _fgBlend.Dur) _fgBlend = null;
            // 身ぶりの間に体は約30cm 動いている。姿勢と場所をまとめてつなぐ（収録だけ替えると、1コマで元の場所へ飛ぶ）
            if (FoulGesturing && _umpire.Time >= FgReturnAt && _umpire.IdleClip != null)
            {
                RtnSwitch(_umpire, ref _fgBlend, _umpire.IdleClip, 0f, 1f, 0f, _umpire.BasePos, null, _fgQuick ? FgQuickReturnSeconds : FgReturnSeconds);
                PinUmpire(); HbApplyBlend(_fgBlend);
            }
            if (_fgIn < 0f) return; _fgIn -= dt; if (_fgIn < 0f) StartFoulGesture(0f, !_rtnOn);
        }

        /// <summary>守備ビューで見せるファウル: 行方が決まったら。本塁まわりのファウルフライやバックネット直撃では、球審が画面に写っている。</summary>
        private void FieldFoulGesture(float t)
        {
            if (_fgFieldDone || _fieldPlay == null || _fieldPlay.FoulView == FoulViewKind.None || _fieldPlay.Judgements.Count == 0) return;
            float at = Mathf.Max((float)_fieldPlay.Judgements[0].T, _fieldT0 + FgAfterCut); if (t < at) return;
            _fgFieldDone = true; StartFoulGesture(t - at);
        }

        private void StartFoulGesture(float late, bool quick = false)
        {
            _fgQuick = quick; float rate = quick ? FgQuickRate : FgRate;
            var clip = LoadClip(UmpireTimeClipName); if (clip == null || _umpire?.Go == null) return;
            RtnSwitch(_umpire, ref _fgBlend, clip, FgSeek + late * rate, rate, clip.length - 0.02f, _umpire.BasePos, null, FgFade);   // 構えへ戻すのは StepFoulGesture
        }

        /// <summary>途中で場面が変わるとき: 予約を消し、上げていた手を構えへ戻す。</summary>
        private void EndFoulGesture()
        {
            _fgIn = -1f; _fgFieldDone = false; _fgBlend = null;
            if (FoulGesturing && _umpire.IdleClip != null) { SetActorClip(_umpire, _umpire.IdleClip, 0f, 0f); _umpire.Speed = 1f; PinUmpire(); }
        }

        /// <summary>構えへ替えた1枚目から、基準の場所に立たせる（替えた直後は横へ約35cm ずれる。次からは <see cref="Actor.RebaseXZWhileIdle"/> が戻す）。</summary>
        private void PinUmpire() { var g = _umpire.Go.transform; g.localPosition = new Vector3(_umpire.BasePos.x, g.localPosition.y, _umpire.BasePos.z); }

        /// <summary>姿勢のつなぎと手の形。ポーズを書き直したコマだけ。</summary>
        private void OpenFoulHands()
        {
            if (_umpire == null || !_umpire.PoseAdvanced) return; if (_fgBlend != null) HbApplyBlend(_fgBlend); if (!FoulGesturing) return; float c = _umpire.Time, w = Ssr(FgOpenFrom, FgOpenTo, c) * (1f - Ssr(FgCloseFrom, FgCloseTo, c));
            HbHand(_umpire.Animator, true, HandShapes.Halt, w); HbHand(_umpire.Animator, false, HandShapes.Halt, w);
        }

        /// <summary>検査・撮影用: 球審の両手のうち低いほうが、頭より何m高いか・収録の時刻。</summary>
        internal (float LowHandAboveHeadM, float Clip) UmpireHandsForTest()
        {
            float Y(HumanBodyBones b) => _umpire.Animator.GetBoneTransform(b).position.y;
            return (Mathf.Min(Y(HumanBodyBones.LeftHand), Y(HumanBodyBones.RightHand)) - Y(HumanBodyBones.Head), FoulGesturing ? _umpire.Time : -1f);
        }
    }
}
