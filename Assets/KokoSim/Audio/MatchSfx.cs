using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Audio
{
    /// <summary>
    /// 試合の効果音（打球音・捕手の捕球音）と観客の歓声。表示専用＝判定・帯には一切関与しない。
    ///
    /// 効果音は On-Jin ～音人～（https://on-jin.com/）の野球SE。規約で「素材のまま第三者が取得できる状態」
    /// が禁止なので Git 管理外（.gitignore の Assets/KokoSim/Audio/Vendor/）に置き、Resources から読む。
    /// 審判の声は 2026-11-14 にやめた（issue #919。声は場内放送 MatchAnnouncer だけ）。
    /// **素材が無い環境では黙って鳴らさない**（購入素体と同じ流儀＝ゲームは動く）。
    ///
    /// 強さは「段（どのクリップ群か）」と「音量・ピッチ」の2つで出す。素材は段ごとに数本しか無いので、
    /// 段の中の連続的な差は音量とピッチで付ける。同じ段の中は順番に回す（乱数は使わない）。
    /// </summary>
    public static class MatchSfx
    {
        private const string SfxDir = "Sfx/OnJin/";
        private const string CheerDir = "Sfx/Cheer/";
        // 死球の当たった音は自作の合成（tools/audio/synth-hbp-thud.py）＝素材ではないので Git に入れてよい（Assets/KokoSim/Audio/Own/）
        private const string OwnDir = "Sfx/Own/";
        // ほかの効果音と並べた音量（捕球音 0.65〜0.8 と同じ聞こえ方。合成はピーク0.9で書き出し済み）
        private const float HitByPitchBodyVolume = 0.85f;
        private const float HitByPitchLegVolume = 0.75f;

        // 捕球音の段の境目[km/h]（画面に出る、四捨五入した球速で見る）。高校生の球速帯（110〜150）を3つに割る
        private const float CatchMidKmh = 120f;
        private const float CatchStrongKmh = 140f;
        // 速い球の捕球音の上限（155km/h）。120km/h 以下は従来の直線のまま、そこから上限へ寄せる（耳で決める値）
        private const float CatchFastMaxVolume = 0.8f;

        // 打球の強さ 0..1 に写す打ち出し直後の速さ[m/s]（≒90〜160km/h）
        private const float BatWeakMps = 25f;
        private const float BatStrongMps = 44f;
        // これ以上は「芯で捉えた」大きい音のクリップへ
        private const float BatStrongThreshold = 0.7f;

        private static GameObject _host;
        private static readonly List<AudioSource> _voices = new();
        private static int _nextVoice;
        private static readonly Dictionary<string, AudioClip[]> _banks = new();
        private static readonly Dictionary<string, int> _rotation = new();

        /// <summary>
        /// 捕球音の段。境目は<b>画面に出る球速</b>（四捨五入した数字）で決める＝「140」と出た球は、139.6km/h でも強い音になる
        /// （オーナー決定 2026-12-30）。丸め方は球速の表示（MatchLiveController）と同じ <see cref="Mathf.RoundToInt"/>。
        /// </summary>
        internal static string CatchBank(float kmh)
        {
            int shown = Mathf.RoundToInt(kmh);
            return shown >= CatchStrongKmh ? "catch_strong" : shown >= CatchMidKmh ? "catch_mid" : "catch_light";
        }

        /// <summary>
        /// 捕手の捕球音。<paramref name="velocityKmh"/> が速いほど強い段・大きい音。
        /// 球速が不明（0以下）なら中くらいで鳴らす。
        /// </summary>
        public static void PlayCatch(float velocityKmh)
        {
            float kmh = velocityKmh > 0f ? velocityKmh : 128f;
            string bank = CatchBank(kmh);
            float s = Mathf.InverseLerp(100f, 155f, kmh);
            float volume = Mathf.Lerp(0.65f, 1.0f, s);
            if (kmh > CatchMidKmh)
            {
                float atMid = Mathf.Lerp(0.65f, 1.0f, Mathf.InverseLerp(100f, 155f, CatchMidKmh));
                volume = Mathf.Lerp(atMid, CatchFastMaxVolume, Mathf.InverseLerp(CatchMidKmh, 155f, kmh));
            }
            Play(SfxDir + bank, volume, Mathf.Lerp(0.97f, 1.04f, s));
        }

        /// <summary>
        /// 打球音（金属バット）。<paramref name="strength01"/> は 0=当たり損ね〜1=芯で痛烈。
        /// バントは専用の「コツッ」を使う。
        /// </summary>
        public static void PlayBat(float strength01, bool isBunt)
        {
            float s = Mathf.Clamp01(strength01);
            if (isBunt)
            {
                Play(SfxDir + "bat_bunt", 0.8f, 1f);
                return;
            }
            string bank = s >= BatStrongThreshold ? "bat_hit_strong" : "bat_hit";
            // 素材は控えめな音量で収録されているので、強い当たりは上限まで出す
            Play(SfxDir + bank, Mathf.Lerp(0.45f, 1.0f, s), Mathf.Lerp(0.92f, 1.03f, s));
        }

        /// <summary>
        /// 死球が体に当たった鈍い音（issue #3306）。<paramref name="onLeg"/> は足に当たったとき＝少し高く短い音。
        /// </summary>
        public static void PlayHitByPitch(bool onLeg)
            => Play(OwnDir + (onLeg ? "hit_leg" : "hit_body"), onLeg ? HitByPitchLegVolume : HitByPitchBodyVolume, 1f);

        /// <summary>
        /// いまの試合が甲子園か（歓声の種類を選ぶ）。試合の頭で MatchLiveController が設定する。
        /// </summary>
        public static bool IsKoshienMatch { get; set; }

        /// <summary>
        /// 観客の歓声。得点のテロップと「ホームラン」の判定で鳴らす（ホームランは両方で鳴って重なる＝
        /// 歓声が厚く長くなる。2026-11-09 監督決定）。甲子園は大きい球場の歓声、それ以外は歓声と拍手。
        /// </summary>
        public static void PlayCheer()
            => Play(CheerDir + (IsKoshienMatch ? "cheer_koshien" : "cheer_local"), 0.85f, 1f);

        /// <summary>「優勝」の文字が出た（快音＋もう一段の歓声）。</summary>
        public static void PlayChampion()
        {
            Play(SfxDir + "bat_hit_strong", 0.7f, 1f);
            PlayCheer();
        }

        // ── 新入部員のお披露目（ホームの演出）。野球の音だけで組む＝新しい素材を足さない ──

        /// <summary>名札が1枚積み上がった（ミットの音）。続けて鳴るので控えめ・後ろの札ほど少し高く。</summary>
        public static void PlayShowcaseLand(float progress01)
            => Play(SfxDir + "catch_light", 0.55f, Mathf.Lerp(0.92f, 1.12f, Mathf.Clamp01(progress01)));

        /// <summary>全員そろって虹に変わった（快音＋歓声）。</summary>
        public static void PlayShowcaseLit()
        {
            Play(SfxDir + "bat_hit_strong", 0.9f, 1f);
            Play(CheerDir + "cheer_local", 0.45f, 1f);
        }

        /// <summary>リールが1つ止まった（ミットの音）。</summary>
        public static void PlayShowcaseStop() => Play(SfxDir + "catch_mid", 0.6f, 1f);

        /// <summary>その部員の一番の武器が出た（快音）。</summary>
        public static void PlayShowcaseGem() => Play(SfxDir + "bat_hit_strong", 0.85f, 1.03f);

        /// <summary>主将が決まった（名前に判子が押された。ミットの音を低く）。</summary>
        public static void PlayCaptainStamp() => Play(SfxDir + "catch_mid", 0.95f, 0.72f);

        /// <summary>
        /// 打ち出し直後の速さ[m/s]から打球の強さ 0..1 を出す。
        /// </summary>
        public static float BatStrengthFromSpeed(float launchSpeedMps)
            => Mathf.InverseLerp(BatWeakMps, BatStrongMps, launchSpeedMps);

        /// <param name="bank">Resources 内の連番クリップの頭（例 "Sfx/OnJin/bat_hit"）。</param>
        private static void Play(string bank, float volume, float pitch)
        {
            // Edit mode（EditMode テスト・撮影・実測で対決ステージを回したとき）は鳴らさない。
            // Edit mode の PlayOneShot は鳴らずに溜まり、次に再生ボタンを押した瞬間にまとめて「カキーン」と鳴っていた。
            // 隠しオブジェクトのスピーカーもドメインリロードのたびに組み直されて溜まっていた（2026-11-17 実測で19組）
            if (!Application.isPlaying) return;
            var clips = Bank(bank);
            if (clips.Length == 0) return;
            _rotation.TryGetValue(bank, out int i);
            _rotation[bank] = i + 1;
            var clip = clips[i % clips.Length];

            var src = Voice();
            if (src == null) return;
            src.pitch = pitch;
            src.PlayOneShot(clip, volume * KokoSim.Unity.Shell.GameSettings.SeScale);   // 設定の効果音の音量（#1315）
        }

        private static AudioClip[] Bank(string bank)
        {
            if (_banks.TryGetValue(bank, out var cached)) return cached;
            // bat_hit_01, bat_hit_02 … のように連番で置く（bat_hit_strong_* は別の段なので混ぜない）
            var list = new List<AudioClip>();
            for (int n = 1; n <= 9; n++)
            {
                var c = Resources.Load<AudioClip>(bank + "_" + n.ToString("00"));
                if (c != null) list.Add(c);
            }
            var arr = list.ToArray();
            _banks[bank] = arr;
            return arr;
        }

        /// <summary>
        /// 鳴らす口を返す。前の音を切らずに重ねられるよう数本を回す
        /// （ピッチは口ごとの設定なので、PlayOneShot を1本で重ねると前の音のピッチまで変わる）。
        /// </summary>
        private static AudioSource Voice()
        {
            if (_host == null)
            {
                _voices.Clear();
                _host = new GameObject("MatchSfx");
                Object.DontDestroyOnLoad(_host);   // Play 中しか来ない（Play() が Edit mode を弾く）
                for (int i = 0; i < 4; i++)
                {
                    var s = _host.AddComponent<AudioSource>();
                    s.playOnAwake = false;
                    s.spatialBlend = 0f;   // 2D＝カメラ位置に関係なく同じ聞こえ方
                    _voices.Add(s);
                }
                // 聞き手が居ないシーンでは鳴らないので、無ければ自前で持つ
                if (Object.FindAnyObjectByType<AudioListener>() == null)
                    _host.AddComponent<AudioListener>();
            }
            var v = _voices[_nextVoice % _voices.Count];
            _nextVoice++;
            return v;
        }
    }
}
