using KokoSim.Engine.Nation;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 優勝の号外の写真（2026-12-30 オーナー決定）。喜びの場面が終わった後に、主役の決め場面を対決ビューの役者で組み直して1枚撮る。
    /// 本物のプレーの途中を撮るのではないので、委任・高速で飛ばした試合でも同じように撮れる。
    ///
    /// <para>3D の選手には目や口が無い（素体の決まり）。正面の大写しはのっぺらぼうに見えるので、投手は後ろ姿、打者は振り切った
    /// 横顔で撮る。撮り終わると役者は対決ビューの形のまま残る＝次の試合の頭で、いつもどおり組み直される。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>撮るときの描画の横幅[px]。試合の画質（<see cref="BaseWidth"/>）のままだと、引き伸ばして粗く見える。</summary>
        private const int PhotoStageWidth = 2048;
        private const float PhotoFlight = 0.45f, PhotoStep = 1f / 60f;

        /// <summary>
        /// いま映っている絵（喜びの輪）を写し取る。<paramref name="center"/>／<paramref name="size"/>＝切り取る範囲（絵に対する割合・左下が原点）。
        /// </summary>
        public RenderTexture CopyStage(int width, int height, Vector2 center, float size)
        {
            if (!Available || Target == null) return null;
            float h = size, w = size * Target.height / Target.width * width / height;
            return CopyRegion(width, height, new Rect(center.x - w * 0.5f, center.y - h * 0.5f, w, h));
        }

        private RenderTexture CopyRegion(int width, int height, Rect uv)
        {
            uv.width = Mathf.Min(uv.width, 1f);
            uv.height = Mathf.Min(uv.height, 1f);
            uv.x = Mathf.Clamp(uv.x, 0f, 1f - uv.width);
            uv.y = Mathf.Clamp(uv.y, 0f, 1f - uv.height);
            var photo = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { name = "champion-photo", filterMode = FilterMode.Bilinear };
            var keep = RenderTexture.active;
            var filter = Target.filterMode;
            Target.filterMode = FilterMode.Bilinear;
            Graphics.Blit(Target, photo, uv.size, uv.position);
            Target.filterMode = filter;
            RenderTexture.active = keep;
            return photo;
        }

        /// <summary>
        /// 投手が主役の写真: 三振で決めた直後、両手を突き上げた後ろ姿へ、奥から捕手が駆けてくる。<paramref name="own"/>＝自校の色。
        /// </summary>
        public RenderTexture ShootPitcherPhoto(int width, int height, TeamColors own, TeamColors opponent, bool throwsLeft, bool sidearm, int benchCount)
        {
            if (!BeginPhoto(own, opponent, batterLeft: false, throwsLeft)) return null;
            SetPitcherSidearm(sidearm);
            OnPitchReleased(-1f, DuelPitchOutcome.SwingMiss, PhotoPitch());
            ArmChampionStrikeout(Mathf.Max(benchCount, 9), true, calledStrike: false);
            for (int i = 0; i < 400 && !(ChampionInDuelView && _woT >= PitcherPhotoAt); i++) Tick(PhotoStep);
            if (!ChampionInDuelView) return null;
            // 投手と捕手が並ぶ枠: 縦は「捕手の上げた手の少し上」から「投手の腰」まで
            var top = PhotoPoint(_catcher, HumanBodyBones.LeftHand);
            var head = PhotoPoint(_pitcher, HumanBodyBones.Head);
            var hips = PhotoPoint(_pitcher, HumanBodyBones.Hips);
            float high = top.y + 0.035f, low = hips.y - (head.y - hips.y) * 0.55f;
            // 投手は左寄り・捕手は中央（右側は大見出しが重なる）
            var photo = ShootRegion(width, height, new Vector2(Mathf.Lerp(head.x, PhotoPoint(_catcher, HumanBodyBones.Head).x, 0.45f), (high + low) * 0.5f), high - low, head);
            EndWalkoffScene();
            return photo;
        }

        /// <summary>写真に使う瞬間（場面の時計[s]）。投手は両手を上げて跳び、捕手は本塁を離れて走っている。</summary>
        private const float PitcherPhotoAt = 2.03f;

        /// <summary>打者が主役の写真: 振り切った横顔。<paramref name="own"/>＝自校の色（打つ側）。</summary>
        public RenderTexture ShootBatterPhoto(int width, int height, TeamColors own, TeamColors opponent, bool batsLeft, bool pitcherLeft)
        {
            if (!BeginPhoto(opponent, own, batsLeft, pitcherLeft)) return null;
            var ball = new KokoSim.Engine.Match.Timeline.Playback.ArcSegment(0, 0, 0, 1.0, batsLeft ? 12f : -12f, 34f, 24f);
            OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, PhotoPitch(), ball);
            HoldBatterFinish(3f);
            for (float t = 0f; t < PhotoFlight + BatterPhotoAfterContact; t += PhotoStep) Tick(PhotoStep);
            HideBall();
            var head = PhotoPoint(_batter, HumanBodyBones.Head);
            var knee = PhotoPoint(_batter, HumanBodyBones.LeftLowerLeg);
            float body = head.y - knee.y;   // 頭から膝まで。バットの分だけ上を空ける
            float high = head.y + body * 0.62f, low = knee.y - body * 0.02f;
            return ShootRegion(width, height, new Vector2(head.x + (high - low) * 0.02f, (high + low) * 0.5f), high - low, head);
        }

        /// <summary>当たってから撮るまで[s]（バットを振り切って止まるところ）。</summary>
        private const float BatterPhotoAfterContact = 0.36f;

        private static DuelPitchFlight PhotoPitch() => new DuelPitchFlight(0f, 0.85f, 0f, 0.85f, PhotoFlight, 0.4f, 0.1f, 138f);

        private bool BeginPhoto(TeamColors defense, TeamColors offense, bool batterLeft, bool pitcherLeft)
        {
            if (!Available) return false;
            if (FieldPlayActive) EndFieldPlay();
            EndWalkoffScene();
            ClearPreviewFrame();
            ApplyCalibration(_cal);
            if (defense != null || offense != null) SetTeamColors(defense, offense);
            SetHandedness(batterLeft, pitcherLeft);
            ResetForNewPlateAppearance();
            return true;
        }

        /// <summary>検査用: 最後に撮った写真の中の、主役の頭の位置（割合・左下が原点）。</summary>
        internal Vector2 HeroInPhotoForCapture { get; private set; }

        /// <summary>役者の骨が、いまの構図の絵のどこに映るか（割合・左下が原点）。</summary>
        private Vector2 PhotoPoint(Actor a, HumanBodyBones bone) => _camera.WorldToViewportPoint(a.Animator.GetBoneTransform(bone).position);

        /// <summary>画質を上げて描き、<paramref name="center"/> を中心に縦 <paramref name="size"/>（割合）の範囲を切り出す。</summary>
        private RenderTexture ShootRegion(int width, int height, Vector2 center, float size, Vector2 hero)
        {
            float across = size * Target.height / Target.width * width / height;
            HeroInPhotoForCapture = new Vector2((hero.x - center.x) / across + 0.5f, (hero.y - center.y) / size + 0.5f);
            int w = _rtW, h = _rtH;
            EnsureSize(PhotoStageWidth, Mathf.RoundToInt(PhotoStageWidth * (float)h / Mathf.Max(1, w)));
            RenderNow();
            var photo = CopyStage(width, height, center, size);
            EnsureSize(w, h);
            return photo;
        }
    }
}
