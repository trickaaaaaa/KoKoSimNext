using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 本塁のクロスプレーの見せ方（issue #3555・オーナー提案 2026-12-31）。送球が届く少し前に、対決ビューと同じくネット裏を背にした
    /// 低い角度のアップへ切り替える。切り替えに合わせて、球審は走者の来る側へ回って見て、アウト・セーフの身ぶりをする。
    /// カバーに来る投手は、本塁の横を通って球審と重ならない所に立つ。どれも絵だけで、判定と時刻は変えない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>見下ろす角度[度]・本塁からの距離[m]・縦に収める高さ[m]・見る点の高さ[m]。</summary>
        private const float HpPitchDeg = 5f, HpDistM = 40f, HpFrameM = 3.9f, HpLookM = 1.25f;
        /// <summary>横で捕る捕手へカメラを振る割合（立ち位置のずれに対して）。</summary>
        private const float HpPanShare = 0.45f;
        /// <summary>捕る何秒前から切り替えるか・触ったあと何秒見せるか。</summary>
        private const float HpLeadSeconds = 0.7f, HpStaySeconds = 1.8f;
        /// <summary>球審がプレーを見る場所[m]（本塁の後ろ、三塁側へ外れた所）。</summary>
        private const float HpUmpireX = -1.7f, HpUmpireZ = -2.7f;
        /// <summary>カバーの投手が本塁の横を通る幅[m]と、横へ寄り始める・寄り終える所（本塁からの距離[m]）。</summary>
        private const float HpBackupM = 2.9f, HpBackupFromZ = 8f, HpBackupToZ = 2.5f;
        /// <summary>球審の身ぶりの収録と、判定の時刻に合わせる頭出し[秒]・速さ。</summary>
        private const string HpOutClip = "AA_Baseball_Umpire_Crouch_Out", HpSafeClip = "AA_Baseball_Umpire_Crouch_Safe";
        private const float HpOutSeek = 0.90f, HpSafeSeek = 0.60f, HpCallRate = 1.3f;

        private bool _hpUmpMoved, _hpCalled; private Vector2 _hpUmpHome; private Quaternion _hpUmpRot;

        /// <summary>
        /// アウトをアップで見せる余裕の上限[秒]。余裕＝捕手がタッチの用意を終えてから、走者が着くまで。0.3秒は、走者がまだ約2m手前に居るくらい
        /// （本塁のタッチアウトの約1割がこれより余裕がある・1,200試合で測定）。オーナー決定 2026-12-31「余裕のあるアウトは出さない」。
        /// </summary>
        private const float HpCloseOutSeconds = 0.3f;
        /// <summary>この点差以上では、アップで見せない（同「5点差以上は出さない」）。</summary>
        public const int HomeCloseUpMaxDiff = 5;

        /// <summary>プレーの前の得点で、本塁のアップを使ってよいか。</summary>
        public static bool HomeCloseUpForScore(int awayRuns, int homeRuns) => Mathf.Abs(awayRuns - homeRuns) < HomeCloseUpMaxDiff;

        /// <summary>この打席で本塁のアップを使ってよいか（点差。<see cref="BeginFieldPlay"/> の前に渡す）。</summary>
        public bool HomePlayCloseUpAllowed { get; set; } = true;

        /// <summary>アウトの余裕[秒]。セーフは、球が先に着いてタッチが間に合わなかったときだけ対象になる＝いつも際どい。</summary>
        private static float HomeOutSpare(HomeTagTrack s, float tagAt) => tagAt - (s.TCatch + s.TagSeconds);

        /// <summary>検査用: 本塁のタッチアウトの余裕[秒]。対象のプレーでなければ NaN。</summary>
        public float HomeOutSpareForTest => _ht is { Tag: true, Out: true } s ? s.SpareShown : float.NaN;

        /// <summary>いま本塁のアップを見せているか（得点の表示などが場所を譲るのに使う）。</summary>
        public bool HomePlayCloseUp => _fieldPlay != null && HomePlayCameraOn(_fieldT);

        private bool HomePlayCameraOn(float t) => _ht is { Tag: true, CloseUp: true } s && t >= s.TCatch - HpLeadSeconds && t <= s.TTouch + HpStaySeconds;

        private void ApplyHomePlayCamera(float t)
        {
            if (!HomePlayCameraOn(t)) return;
            // 横で捕るときは、捕手が切れないように少し振っておき、戻るのに合わせて本塁へ戻す
            float pan = _ht.C.x * HpPanShare * (1f - Ssr(_ht.TRun, _ht.TTouch, t)); float pitch = HpPitchDeg * Mathf.Deg2Rad; var look = new Vector3(pan, HpLookM, 0f);
            FramePreview(look + new Vector3(0f, Mathf.Sin(pitch), Mathf.Cos(pitch)) * HpDistM, look, HpFrameM);
            StepHomeUmpire(t);
        }

        private void StepHomeUmpire(float t)
        {
            var u = _umpire; if (u?.Go == null) return;
            if (!_hpUmpMoved)
            {
                _hpUmpMoved = true; _hpCalled = false; _hpUmpHome = new Vector2(u.BasePos.x, u.BasePos.z); _hpUmpRot = u.BaseRot;
                SetActorXZ(u, HpUmpireX, HpUmpireZ); SetActorYaw(u, Mathf.Atan2(-HpUmpireX, -HpUmpireZ) * Mathf.Rad2Deg);
            }
            float call = _ht.Out ? _ht.TTouch + 0.05f : _ht.RunnerT1 + 0.05f; if (_hpCalled || t < call) return;
            _hpCalled = true; var clip = LoadClip(_ht.Out ? HpOutClip : HpSafeClip); if (clip == null) return;
            CrossfadeActorToClip(u, clip, (_ht.Out ? HpOutSeek : HpSafeSeek) + (t - call) * HpCallRate, 0f, 0.15f); u.Speed = HpCallRate;
        }

        /// <summary>球審を元の立ち位置と構えへ戻す（プレーを畳むとき）。</summary>
        private void EndHomePlay()
        {
            _ht = null; if (!_hpUmpMoved || _umpire?.Go == null) return;
            _hpUmpMoved = false; SetActorXZ(_umpire, _hpUmpHome.x, _hpUmpHome.y); SetActorYaw(_umpire, _hpUmpRot.eulerAngles.y); _umpire.Speed = 1f;
            if (_umpire.IdleClip != null) SetActorClip(_umpire, _umpire.IdleClip, 0f, 0f);
        }

        /// <summary>本塁のカバーへ走る投手を、捕手のいない側へよける。まっすぐ来ると本塁の上で捕手と重なり、最後は球審の真後ろに立つ。</summary>
        private void HomeBackupPlace(Actor a, ref float x, float z)
        {
            if (_ht is not { Tag: true, Home: true } s || a != FielderActor(FieldPosition.Pitcher)) return;
            float side = s.C.x > 0.9f ? -1f : 1f; x += side * HpBackupM * (1f - Ssr(HpBackupToZ, HpBackupFromZ, z));
        }
    }
}
