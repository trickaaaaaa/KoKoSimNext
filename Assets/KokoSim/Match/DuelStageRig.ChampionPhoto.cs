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
        /// <summary>撮り始めの刻みの端数[s]。0ちょうどだと、足し算の誤差で進むコマが前後する。</summary>
        private const float PhotoPhase = 0.002f;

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

        // ── 紙面ごとの構図 ──

        /// <summary>
        /// 写真の構図。カメラと注視点（ステージのローカル座標）・縦に収める実寸[m]で1枚描き、そのうち <see cref="Center"/> を中心に
        /// 縦 <see cref="Size"/> の範囲を切り出す（どちらも、縦に収める実寸を1とした割合。<see cref="Center"/> は絵の中心からのずれ）。
        /// </summary>
        private readonly struct PhotoFrame
        {
            public readonly Vector3 Camera, Look;
            public readonly float Height, Size;
            public readonly Vector2 Center;
            /// <summary>0でなければ、写す選手の腰がこの位置（切り出した絵の中の割合・左下が原点）へ来るように切り出す（<see cref="Center"/> は使わない）。</summary>
            public readonly Vector2 HipsAt;
            public PhotoFrame(Vector3 camera, Vector3 look, float height, float size, Vector2 center, Vector2 hipsAt = default)
            {
                Camera = camera; Look = look; Height = height; Size = size; Center = center; HipsAt = hipsAt;
            }

            /// <summary>左右を入れ替えた構図（左投げ・左打ち）。</summary>
            public PhotoFrame Mirrored() => new PhotoFrame(new Vector3(-Camera.x, Camera.y, Camera.z), new Vector3(-Look.x, Look.y, Look.z), Height, Size,
                new Vector2(-Center.x, Center.y), HipsAt == default ? default : new Vector2(1f - HipsAt.x, HipsAt.y));
        }

        /// <summary>輪の中心（マウンド）。</summary>
        private static readonly Vector3 Ring = new Vector3(0f, 0f, 18.4f);
        private static readonly Vector3 TeamCamera = Ring + new Vector3(-4.5f, 1.5f, -9f), TeamLook = Ring + new Vector3(0f, 1.45f, 0f);
        private static readonly PhotoFrame TeamFrame = new PhotoFrame(TeamCamera, TeamLook, 3.6f, 0.7145f, new Vector2(0f, 0.134f));
        private static readonly PhotoFrame StreakFrame = new PhotoFrame(TeamCamera, TeamLook, 3.6f, 0.4997f, new Vector2(0f, 0.06f));
        private static readonly PhotoFrame SkyFrame = new PhotoFrame(Ring + new Vector3(-2f, 11f, -9f), Ring + new Vector3(0f, 0.8f, 0f), 6.6f, 0.863f, Vector2.zero);
        private static readonly PhotoFrame StadiumFrame = new PhotoFrame(new Vector3(-4.5f, 1.8f, -13f), new Vector3(9f, 6.5f, 60f), 28f, 0.4785f, new Vector2(0f, -0.2607f));
        private static readonly PhotoFrame SwingFrame = new PhotoFrame(new Vector3(-2.4f, 1.35f, 9.5f), new Vector3(-0.72f, 1.20f, 0.1f), 2.55f, 1f, new Vector2(0.0146f, 0f));
        // 投げ方（上手・横手）で体の出る所が違うので、真横からの写真は腰の位置に合わせて切り出す
        private static readonly Vector3 SideCamera = new Vector3(-9f, 1.5f, 16.5f), SideLook = new Vector3(0f, 1.25f, 16.5f);
        private static readonly PhotoFrame StrideFrame = new PhotoFrame(SideCamera, SideLook, 3.0f, 0.58f, default, new Vector2(0.58f, 0.40f));
        private static readonly PhotoFrame ReleaseFrame = new PhotoFrame(SideCamera, SideLook, 3.0f, 0.6f, default, new Vector2(0.58f, 0.46f));

        /// <summary>優勝の輪の写し方。</summary>
        public enum RingView { Team, Streak, Sky }

        /// <summary>輪の写真を撮る頃合い（全員がそろってから[s]）。</summary>
        private const float RingPhotoAt = 0.7f, SkyPhotoAt = 1.6f;

        /// <summary>
        /// マウンドの輪の写真。いまその場面が映っていれば、そのまま撮る（組み直しは0.2秒かかる）。サヨナラや委任で終えた試合では、輪を組み直して撮る。
        /// </summary>
        public RenderTexture ShootRingPhoto(int width, int height, TeamColors own, TeamColors opponent, int benchCount, RingView view)
        {
            if (!Available) return null;
            if (!RingIsUp)
            {
                if (!BeginPhoto(own, opponent, batterLeft: false, pitcherLeft: false)) return null;
                if (!BeginChampionScene(Mathf.Max(benchCount, 9), true)) return null;
                float at = view == RingView.Sky ? SkyPhotoAt : RingPhotoAt;
                for (int i = 0; i < 600 && WalkoffCelebrateSeconds < at; i++) Tick(1f / 30f);
            }
            var photo = ShootFrame(width, height, view == RingView.Sky ? SkyFrame : view == RingView.Streak ? StreakFrame : TeamFrame, _pitcher);
            EndWalkoffScene();
            return photo;
        }

        /// <summary>マウンドの輪が、もう全員そろって映っているか。</summary>
        internal bool RingIsUp => _woActive && _woChampion && !_chDuel && WalkoffCelebrateSeconds >= RingPhotoAt;

        /// <summary>スタンドまで入れた引きの写真（自校が守っている）。</summary>
        public RenderTexture ShootStadiumPhoto(int width, int height, TeamColors own, TeamColors opponent, bool throwsLeft, bool sidearm)
        {
            if (!BeginPhoto(own, opponent, batterLeft: false, throwsLeft)) return null;
            SetPitcherSidearm(sidearm);
            OnPitchReleased(-1f, DuelPitchOutcome.SwingMiss, PhotoPitch());
            for (int i = 0; i < 11; i++) Tick(1f / 30f);
            EnsureFieldCast();
            PlaceFieldCastAtDefault();
            SetFieldCastVisible(true);
            for (int i = 0; i < 2; i++) Tick(PhotoStep);
            var photo = ShootFrame(width, height, StadiumFrame, _pitcher);
            SetFieldCastVisible(false);
            HideBall();
            return photo;
        }

        /// <summary>真横から撮った投手。<paramref name="release"/>＝腕を振り切るところ（既定は、足を踏み出して腕を上げたところ）。</summary>
        public RenderTexture ShootPitcherSidePhoto(int width, int height, TeamColors own, TeamColors opponent, bool throwsLeft, bool sidearm, bool release)
        {
            if (!BeginPhoto(own, opponent, batterLeft: false, throwsLeft)) return null;
            SetPitcherSidearm(sidearm);
            OnPitchWindup(PhotoFlight);
            for (float t = 0f; t < WindupSeconds - (release ? 0.02f : 0.10f); t += PhotoStep) Tick(PhotoStep);
            var f = release ? ReleaseFrame : StrideFrame;
            return ShootFrame(width, height, throwsLeft ? f.Mirrored() : f, _pitcher);
        }

        /// <summary>打者の連続写真を撮る時刻（球を離してから[s]。当たるのは <see cref="PhotoFlight"/>）。</summary>
        public static readonly float[] SwingSequence = { 0.20f, 0.40f, 0.48f, 0.80f };
        /// <summary>バットを体の前へ振り抜いたところ（当たる瞬間は、顔が肩に隠れる選手がいる）・振り切ったところ。</summary>
        public const float SwingThrough = 0.48f, SwingFollow = 0.56f;

        /// <summary>投手の側から見た打者の写真を、時刻ごとに1枚ずつ撮る。</summary>
        public RenderTexture[] ShootSwingPhotos(int width, int height, TeamColors own, TeamColors opponent, bool batsLeft, bool pitcherLeft, params float[] at)
        {
            if (!BeginPhoto(opponent, own, batsLeft, pitcherLeft)) return null;
            OnPitchWindup(PhotoFlight);
            for (float t = 0f; t < WindupSeconds; t += PhotoStep) Tick(PhotoStep);
            var ball = new KokoSim.Engine.Match.Timeline.Playback.ArcSegment(0, 0, 0, 1.0, batsLeft ? 12f : -12f, 34f, 24f);
            OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, PhotoPitch(), ball);
            HoldBatterFinish(3f);
            var photos = new RenderTexture[at.Length];
            float now = 0f;
            for (int k = 0; k < at.Length; k++)
            {
                for (; now < at[k]; now += PhotoStep) Tick(PhotoStep);
                photos[k] = ShootFrame(width, height, batsLeft ? SwingFrame.Mirrored() : SwingFrame, _batter);
            }
            HideBall();
            return photos;
        }

        /// <summary>構図どおりに描いて切り出し、試合の構図と画質へ戻す。</summary>
        private RenderTexture ShootFrame(int width, int height, PhotoFrame f, Actor hero)
        {
            int w = _rtW, h = _rtH;
            FramePreview(f.Camera, f.Look, f.Height);
            EnsureSize(PhotoStageWidth, PhotoFrameStageHeight);
            RenderNow();
            float aspect = Target.width / (float)Target.height;
            var size = new Vector2(f.Size * width / height / aspect, f.Size);
            var center = new Vector2(0.5f + f.Center.x / aspect, 0.5f + f.Center.y);
            if (f.HipsAt != default) center = PhotoPoint(hero, HumanBodyBones.Hips) - Vector2.Scale(f.HipsAt - new Vector2(0.5f, 0.5f), size);
            var head = PhotoPoint(hero, HumanBodyBones.Head);
            HeroInPhotoForCapture = new Vector2((head.x - center.x) / size.x + 0.5f, (head.y - center.y) / size.y + 0.5f);
            var photo = CopyRegion(width, height, new Rect(center - size * 0.5f, size));
            ClearPreviewFrame();
            ApplyCalibration(_cal);
            EnsureSize(w, h);
            return photo;
        }

        /// <summary>構図を決めて撮るときの描画の高さ[px]（横は <see cref="PhotoStageWidth"/>）。</summary>
        private const int PhotoFrameStageHeight = 1400;

        private static DuelPitchFlight PhotoPitch() => new DuelPitchFlight(0f, 0.85f, 0f, 0.85f, PhotoFlight, 0.4f, 0.1f, 138f);

        private bool BeginPhoto(TeamColors defense, TeamColors offense, bool batterLeft, bool pitcherLeft)
        {
            if (!Available) return false;
            if (FieldPlayActive) EndFieldPlay();
            EndWalkoffScene();
            ClearPreviewFrame();
            ApplyCalibration(_cal);
            if (defense != null || offense != null) SetTeamColors(defense, offense);
            SetRootMotion(_batter, true);   // 優勝の場面（負けた打者のうなだれ）が切ったまま＝踏み込みと腰の回転が抜け、頭が肩に隠れる
            ClearPitcherForm();
            SetHandedness(batterLeft, pitcherLeft);
            ResetForNewPlateAppearance();
            _acc = PhotoPhase;   // 姿勢の刻み（1/PoseFps）の端数が試合から残っていると、撮る瞬間の形が1コマずれる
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
