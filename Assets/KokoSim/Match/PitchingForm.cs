using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>投球フォームで動かせる体の場所。名前は保存ファイルに入るので変えない。</summary>
    public enum PitchingFormPart
    {
        Hips, Waist, Chest, Head,
        /// <summary>肩（鎖骨）</summary>
        ThrowShoulder,
        /// <summary>腕全体を肩から振る（ひじの曲がりはそのまま）。腕の角度を変えるのはここ</summary>
        ThrowSwing,
        /// <summary>手の位置・ひじの張り出し・手首</summary>
        ThrowArm,
        GloveShoulder, GloveSwing, GloveArm,
        PivotLeg, StrideLeg,
        /// <summary>体でなく、動きの進む速さ</summary>
        Tempo,
    }

    /// <summary>
    /// 1つの場所を、土台の動きからどれだけずらすか。座標は投手から見た向き（左投手でも同じ値で鏡写しになる）。
    /// </summary>
    [Serializable]
    public struct PitchingFormPose : IEquatable<PitchingFormPose>
    {
        /// <summary>位置のずれ[m]。x＝利き腕側・y＝上・z＝本塁側。腰・手・足だけが使う。</summary>
        public Vector3 Move;
        /// <summary>向きのずれ[度]。x＝前へ倒す・y＝利き腕側へひねる・z＝利き腕側へ倒す（3つで1つの回転ベクトル）。</summary>
        public Vector3 Turn;
        /// <summary>ひじ・ひざの張り出す向きを、肩と手（股と足）を結ぶ線のまわりに回す角度[度]。</summary>
        public float Swivel;
        /// <summary>動きの進む速さの段（<see cref="PitchingFormPart.Tempo"/> だけが使う）。0＝収録のまま・1＝2倍・−1＝半分。</summary>
        public float Tempo;

        public bool IsZero => Move == Vector3.zero && Turn == Vector3.zero && Swivel == 0f && Tempo == 0f;

        public bool Equals(PitchingFormPose o) => Move == o.Move && Turn == o.Turn && Swivel == o.Swivel && Tempo == o.Tempo;
        public override bool Equals(object o) => o is PitchingFormPose p && Equals(p);
        public override int GetHashCode() => Move.GetHashCode() ^ (Turn.GetHashCode() * 397) ^ Swivel.GetHashCode() ^ (Tempo.GetHashCode() * 31);

        internal float this[int i]
        {
            get => i < 3 ? Move[i] : i < 6 ? Turn[i - 3] : i == 6 ? Swivel : Tempo;
            set { if (i < 3) Move[i] = value; else if (i < 6) Turn[i - 3] = value; else if (i == 6) Swivel = value; else Tempo = value; }
        }

        internal const int Channels = 8;

        /// <summary>ある値から次の値までの差。ひじ・ひざの向き（<see cref="Swivel"/>）は角度なので、近いほうへ回る差＝170度と−170度の間は20度。</summary>
        internal static float Step(int channel, float from, float to) => channel == 6 ? Mathf.DeltaAngle(from, to) : to - from;

        /// <summary>向きのずれを回転にする（x＝利き腕側・y＝上・z＝本塁側 の座標）。</summary>
        public static Quaternion ToRotation(Vector3 turn)
        {
            var v = new Vector3(turn.x, turn.y, -turn.z);   // Unity の z まわりの正の回転は「上を左へ倒す」＝利き腕と逆
            float deg = v.magnitude;
            return deg < 1e-5f ? Quaternion.identity : Quaternion.AngleAxis(deg, v / deg);
        }

        /// <summary><see cref="ToRotation"/> の逆。180度を超えない側で返す。</summary>
        public static Vector3 ToTurn(Quaternion q)
        {
            q.ToAngleAxis(out float deg, out var axis);
            if (deg > 180f) deg -= 360f;
            if (Mathf.Abs(deg) < 1e-4f || float.IsInfinity(axis.x) || float.IsNaN(axis.x)) return Vector3.zero;
            var v = axis * deg;
            return new Vector3(v.x, v.y, -v.z);
        }
    }

    [Serializable]
    public sealed class PitchingFormKey
    {
        /// <summary>投球の収録の中の時刻[秒]。</summary>
        public float Time;
        public PitchingFormPose Pose;
    }

    [Serializable]
    public sealed class PitchingFormTrack : ISerializationCallbackReceiver
    {
        [SerializeField] private string _part = "";
        [NonSerialized] public PitchingFormPart Part;
        public List<PitchingFormKey> Keys = new List<PitchingFormKey>();

        // 番号でなく名前で保存する＝場所を足しても古いファイルが壊れない・ファイルを読んで分かる
        public void OnBeforeSerialize() => _part = Part.ToString();
        public void OnAfterDeserialize() { if (Enum.TryParse(_part, out PitchingFormPart p)) Part = p; }
    }

    /// <summary>
    /// 投球フォーム1つ。収録した上手投げ（またはサイドスローの補正を当てた形）を土台に、**ずらす分だけ**をキーで持つ
    /// ＝収録そのものは変えない。動きの進む速さ（テンポ）と球を離す時刻も、土台からの差で持つ
    /// （design-18 の掟「クリップ内部の緩急は改変しない」の例外・2026-12-31 オーナー指示）。
    /// 開発用の「投球フォームエディター」で作る。骨への当て方は <see cref="PitchingFormBones"/>。
    /// </summary>
    [Serializable]
    public sealed class PitchingForm
    {
        /// <summary>
        /// 動かせる区間[収録の秒]。始まり＝セットから投げ始める切り口、終わり＝フォロースルーを打ち切る所。
        /// 両端では必ず土台の形に戻る＝セットや次の球とのつなぎ目で体が跳ばない。
        /// </summary>
        public const float StartTime = DuelStageRig.DeliveryStartTime;
        public const float EndTime = DuelStageRig.ReleaseTime + DuelStageRig.FollowSeconds;

        /// <summary>隣のキーとの最小の間[秒]（1コマ）。</summary>
        public const float MinGap = 1f / 60f;

        public int Version = 1;
        public string Name = "";
        /// <summary>土台をサイドスローにするか（false＝上手投げ）。</summary>
        public bool Sidearm;
        /// <summary>球を離す所を、いつもの時刻からどれだけずらすか[収録の秒]。マイナス＝早く離す。</summary>
        public float ReleaseShift;
        public List<PitchingFormTrack> Tracks = new List<PitchingFormTrack>();

        public bool HasKeys => Tracks.Any(t => t.Keys.Count > 0);

        public PitchingFormTrack Find(PitchingFormPart part)
        {
            for (int i = 0; i < Tracks.Count; i++) if (Tracks[i].Part == part) return Tracks[i];
            return null;
        }

        /// <summary>時刻を1コマ（1/60秒）の刻みにそろえ、動かせる区間の内側へ収める。</summary>
        public static float Snap(float t)
            => Mathf.Clamp(Mathf.Round(t * 60f) / 60f, Mathf.Ceil(StartTime * 60f + 0.5f) / 60f, Mathf.Floor(EndTime * 60f - 0.5f) / 60f);

        public PitchingFormKey KeyAt(PitchingFormPart part, float t)
        {
            var track = Find(part);
            if (track == null) return null;
            t = Snap(t);
            foreach (var k in track.Keys) if (Mathf.Abs(k.Time - t) < MinGap * 0.5f) return k;
            return null;
        }

        /// <summary>この時刻のキーを置く（あれば書き換える）。</summary>
        public PitchingFormKey SetKey(PitchingFormPart part, float t, PitchingFormPose pose)
        {
            var key = KeyAt(part, t);
            if (key != null) { key.Pose = pose; return key; }
            var track = Find(part);
            if (track == null) Tracks.Add(track = new PitchingFormTrack { Part = part });
            key = new PitchingFormKey { Time = Snap(t), Pose = pose };
            track.Keys.Add(key);
            track.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
            return key;
        }

        public void RemoveKey(PitchingFormPart part, float t)
        {
            var key = KeyAt(part, t);
            if (key != null) Find(part).Keys.Remove(key);
        }

        /// <summary>キーの時刻を動かす。隣のキーは追い越さない。動いた先の時刻を返す。</summary>
        public float MoveKey(PitchingFormPart part, PitchingFormKey key, float t)
        {
            var keys = Find(part)?.Keys;
            int i = keys?.IndexOf(key) ?? -1;
            if (i < 0) return t;
            float lo = i > 0 ? keys[i - 1].Time + MinGap : Snap(StartTime), hi = i < keys.Count - 1 ? keys[i + 1].Time - MinGap : Snap(EndTime);
            return key.Time = Mathf.Clamp(Snap(t), lo, hi);
        }

        /// <summary>
        /// この時刻のずれ。キーの間は行き過ぎない3次の曲線（単調なエルミート）でつなぐ＝
        /// キーの値より大きくはみ出さず、折れ曲がりもしない。ひじ・ひざの向きは近いほうへ回してつなぐ（遠回りすると、間のコマで腕が1回転する）。
        /// </summary>
        public PitchingFormPose Evaluate(PitchingFormPart part, float t)
        {
            var keys = Find(part)?.Keys;
            if (keys == null || keys.Count == 0 || t <= StartTime || t >= EndTime) return default;
            int hi = 0;
            while (hi < keys.Count && keys[hi].Time <= t) hi++;   // hi-1 と hi の間（-1 と Count は両端の「ずれ0」）
            float h = TimeAt(keys, hi) - TimeAt(keys, hi - 1);
            float u = h > 1e-6f ? Mathf.Clamp01((t - TimeAt(keys, hi - 1)) / h) : 0f;
            float u2 = u * u, u3 = u2 * u;
            var pose = new PitchingFormPose();
            for (int c = 0; c < PitchingFormPose.Channels; c++)
            {
                float from = ValueAt(keys, hi - 1, c);
                pose[c] = from + (3f * u2 - 2f * u3) * PitchingFormPose.Step(c, from, ValueAt(keys, hi, c))
                    + (u3 - 2f * u2 + u) * h * SlopeAt(keys, hi - 1, c) + (u3 - u2) * h * SlopeAt(keys, hi, c);
            }
            return pose;
        }

        private static float TimeAt(List<PitchingFormKey> k, int i) => i < 0 ? StartTime : i >= k.Count ? EndTime : k[i].Time;
        private static float ValueAt(List<PitchingFormKey> k, int i, int c) => i < 0 || i >= k.Count ? 0f : k[i].Pose[c];

        /// <summary>行き過ぎない傾き（Fritsch–Butland）。山と谷では0。</summary>
        private static float SlopeAt(List<PitchingFormKey> k, int i, int c)
        {
            if (i < 0 || i >= k.Count) return 0f;
            float h0 = TimeAt(k, i) - TimeAt(k, i - 1), h1 = TimeAt(k, i + 1) - TimeAt(k, i);
            if (h0 < 1e-6f || h1 < 1e-6f) return 0f;
            float d0 = PitchingFormPose.Step(c, ValueAt(k, i - 1, c), ValueAt(k, i, c)) / h0, d1 = PitchingFormPose.Step(c, ValueAt(k, i, c), ValueAt(k, i + 1, c)) / h1;
            if (d0 * d1 <= 0f) return 0f;
            float w0 = 2f * h1 + h0, w1 = h1 + 2f * h0;
            return (w0 + w1) / (w0 / d0 + w1 / d1);
        }

        // ===== 時間 =====

        /// <summary>球を離す所をずらせる範囲[収録の秒]。これより外は、手が体の後ろか、振り下ろした後になる。</summary>
        public const float MinReleaseShift = -0.12f, MaxReleaseShift = 0.08f;
        /// <summary>速さの段の範囲（1/16倍〜4倍）。</summary>
        public const float MinTempo = -4f, MaxTempo = 2f;

        public bool ChangesTime => ReleaseShift != 0f || Find(PitchingFormPart.Tempo)?.Keys.Count > 0;

        /// <summary>試合の時計の0秒（球が出る瞬間）に、体が居る所[収録の秒]。</summary>
        public float AnchorTime => DuelStageRig.ReleaseTime + ReleaseShift;

        /// <summary>この時刻の動きの速さ[倍]。1＝収録のまま。</summary>
        public float SpeedAt(float clipTime) => Mathf.Pow(2f, Evaluate(PitchingFormPart.Tempo, clipTime).Tempo);

        /// <summary>投げ始めから球が出るまで・そこから終わりまでの、実際の長さ[秒]。</summary>
        public float WindupSeconds => ChangesTime ? RealAt(AnchorTime) : DuelStageRig.WindupSeconds;
        public float FollowSeconds => ChangesTime ? RealAt(EndTime) - RealAt(AnchorTime) : DuelStageRig.FollowSeconds;

        private const int TableRate = 240;
        [NonSerialized] private float[] _real;   // 収録の時刻（StartTime から 1/240秒ごと）→ 投げ始めからの実際の秒
        [NonSerialized] private int _realKey;

        private float[] RealTable()
        {
            var keys = Find(PitchingFormPart.Tempo)?.Keys;
            if (keys == null || keys.Count == 0) return null;
            int key = keys.Count;
            foreach (var k in keys) key = unchecked((key * 397) ^ k.Time.GetHashCode() ^ (k.Pose.Tempo.GetHashCode() * 31));
            if (_real != null && _realKey == key) return _real;
            int n = Mathf.CeilToInt((EndTime - StartTime) * TableRate);
            var table = new float[n + 1];
            for (int i = 1; i <= n; i++) table[i] = table[i - 1] + 1f / TableRate / SpeedAt(StartTime + (i - 0.5f) / TableRate);
            _realKey = key;
            return _real = table;
        }

        /// <summary>収録のこの時刻の形になるのは、投げ始めてから何秒後か。</summary>
        public float RealAt(float clipTime)
        {
            var table = RealTable();
            float x = (clipTime - StartTime) * TableRate;
            if (table == null || x <= 0f) return clipTime - StartTime;
            if (x >= table.Length - 1) return table[table.Length - 1] + (x - (table.Length - 1)) / TableRate;
            int i = (int)x;
            return Mathf.Lerp(table[i], table[i + 1], x - i);
        }

        /// <summary><see cref="RealAt"/> の逆: 投げ始めて <paramref name="seconds"/> 秒後は、収録のどの時刻の形か。</summary>
        public float ClipAt(float seconds)
        {
            var table = RealTable();
            if (table == null || seconds <= 0f) return StartTime + seconds;
            int hi = table.Length - 1;
            if (seconds >= table[hi]) return StartTime + hi / (float)TableRate + (seconds - table[hi]);
            int lo = 0;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (table[m] <= seconds) lo = m; else hi = m; }
            return StartTime + (lo + (seconds - table[lo]) / Mathf.Max(1e-6f, table[hi] - table[lo])) / TableRate;
        }

        /// <summary>この時刻から <paramref name="seconds"/> 秒たったときの、収録の時刻。</summary>
        public float Advance(float clipTime, float seconds)
            => Find(PitchingFormPart.Tempo)?.Keys.Count > 0 ? ClipAt(RealAt(clipTime) + seconds) : clipTime + seconds;

        /// <summary>腕を振り始める手前[収録の秒]。ここより前の「止まる所」だけが、走者がいるときに縮む。</summary>
        private const float HoldUntil = 2.60f;

        /// <summary>
        /// 走者がいるときの投げ方: 投げ始めてから球が出るまでが <paramref name="windupSeconds"/> 秒に収まるよう、止まる所（動きが遅い所）だけを縮める。
        /// 体の形と、踏み出してからの腕の振りの速さは変えない。もともと収まっていれば自分をそのまま返す。
        /// </summary>
        public PitchingForm Quickened(float windupSeconds)
        {
            if (WindupSeconds <= windupSeconds + 0.005f) return this;
            float lo = MinTempo, hi = 0f;   // 動きの遅さの下限（速さの段）。0＝止まらずに収録の速さで動く
            for (int i = 0; i < 20; i++) { float mid = 0.5f * (lo + hi); if (Hurried(mid).WindupSeconds > windupSeconds) lo = mid; else hi = mid; }
            return Hurried(hi);
        }

        private PitchingForm Hurried(float slowest)
        {
            var form = Clone();
            foreach (var key in form.Find(PitchingFormPart.Tempo).Keys) if (key.Time < HoldUntil) key.Pose.Tempo = Mathf.Max(key.Pose.Tempo, slowest);
            return form;
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        /// <summary>保存ファイルから読む。壊れていれば null。</summary>
        public static PitchingForm FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            PitchingForm f;
            try { f = JsonUtility.FromJson<PitchingForm>(json); }
            catch (ArgumentException) { return null; }
            if (f?.Tracks == null) return null;
            // 手で書き換えたファイルでも、時刻は並び順・区間の内側にそろえる
            f.ReleaseShift = Mathf.Clamp(f.ReleaseShift, MinReleaseShift, MaxReleaseShift);
            foreach (var t in f.Tracks)
            {
                foreach (var k in t.Keys) k.Time = Snap(k.Time);
                t.Keys = t.Keys.GroupBy(k => Mathf.RoundToInt(k.Time * 60f)).Select(g => g.Last()).OrderBy(k => k.Time).ToList();
            }
            return f;
        }

        public PitchingForm Clone() => FromJson(ToJson());
    }
}
