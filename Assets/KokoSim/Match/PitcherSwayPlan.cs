namespace KokoSim.Unity.Match
{
    /// <summary>投げる前の「ゆらっ」の種類（投手の癖）。</summary>
    public enum PitcherSwayKind
    {
        /// <summary>動かない（投手が分からないとき）。</summary>
        None,
        /// <summary>ひざを一度緩めて沈み、伸びて構え直す。</summary>
        KneeDip,
        /// <summary>前の足へ寄り、軸足へ戻る。</summary>
        Rock,
        /// <summary>肩で息を吸い、吐きながら構えへ落とす。</summary>
        Breath,
    }

    /// <summary>
    /// 投手がたまに見せるしぐさを、いつ・どちらにするか（表示専用）。投げる前の「ゆらっ」と、打席の頭でマウンドを足でならす動きを**交互に**出す。
    /// オーナー決定（2026-12-29）:「毎球はくどい。たまーにでいい。ランダム性もたせて」「交互に入れよう」「両方足して回数増やしていいよ」
    /// ＝それぞれ10球に1回ほど、合わせて5球に1回ほど。
    ///
    /// <para>ゆらっの種類と出やすさは投手の名前から決まる＝試合が変わっても、監督が学校を移っても同じ。いつ出るかは1球ごとの抽選で、続けては出さない
    /// （<see cref="MinGap"/>）。ならす番のときに当たったら、次の打席の頭まで取っておく（<see cref="RakeDue"/>）。乱数は試合の種から始める自前の列＝
    /// 同じ試合を見直すと同じ所で出る。engine の乱数には触らない。</para>
    /// </summary>
    public sealed class PitcherSwayPlan
    {
        /// <summary>一度出たら、少なくともこの球数は出さない。</summary>
        public const int MinGap = 2;
        /// <summary>1球ごとの抽選に当たる割合の下限・上限（投手ごと）。</summary>
        public const float MinRate = 0.30f, MaxRate = 0.60f;
        /// <summary>ならす番が来てから、これだけ投げても始められない（打席をまとめて描く経路など）ときは、ゆらっに替える。</summary>
        public const int RakeGiveUp = 20;

        public PitcherSwayKind Kind { get; private set; }
        public float Rate { get; private set; }

        private string _name;
        private uint _x = 0x9E3779B9u;
        private bool _seeded;
        private int _since;

        /// <summary>いま投げる投手を伝える。同じ投手なら何もしない。乱数の列は試合で1本＝攻守が替わっても続きから引く。</summary>
        public void SetPitcher(string name, ulong gameSeed)
        {
            if (!_seeded) { _seeded = true; _x = Mix((uint)(gameSeed ^ (gameSeed >> 32)) ^ 0x51ED270Bu); if (_x == 0u) _x = 1u; _rakeNext = (_x & 1u) != 0u; }
            if (name == _name) return;
            _name = name;
            if (string.IsNullOrEmpty(name)) { Kind = PitcherSwayKind.None; Rate = 0f; return; }
            uint h = Hash(name);
            Kind = (PitcherSwayKind)(1 + (int)(h % 3u));
            Rate = MinRate + (MaxRate - MinRate) * ((Mix(h) >> 8) / 16777216f);
        }

        /// <summary>撮影・検査用: 種類を決め打ちし、毎回出す。</summary>
        internal void Force(PitcherSwayKind kind) { Kind = kind; Rate = 1f; _name = "\0"; _forced = true; }
        private bool _forced;

        private bool _rakeNext;
        private int _rakeWaited;

        /// <summary>次の打席の頭で、マウンドを足でならすか。始められたら <see cref="Raked"/> を呼ぶ（汗ぬぐいと重なったら次の打席へ持ち越す）。</summary>
        public bool RakeDue { get; private set; }

        /// <summary>次の球の前にゆらっとするか。1球につき1回だけ呼ぶ。</summary>
        public bool Draw()
        {
            _since++;
            if (Kind == PitcherSwayKind.None) return false;
            if (_forced) return true;
            bool hit = Next() < Rate;   // 出せない球でも引く＝列が間隔の数え方に左右されない
            if (RakeDue) { if (++_rakeWaited < RakeGiveUp) return false; }
            else if (!hit || _since <= MinGap) return false;
            else if (_rakeNext) { RakeDue = true; _rakeWaited = 0; return false; }
            _since = 0; _rakeNext = true; RakeDue = false;
            return true;
        }

        /// <summary>マウンドをならし始めた。次はゆらっの番。</summary>
        public void Raked() { _since = 0; _rakeNext = false; RakeDue = false; }

        /// <summary>采配を待つ間など、次の球がいつか分からないときの、次にゆらっとするまでの秒。</summary>
        public float NextWaitSeconds() => 14f + 22f * Next();

        /// <summary>大きさの倍率・長さの倍率（1回ごとに少し変える）。</summary>
        public float NextSize() => 0.8f + 0.35f * Next();
        public float NextLength() => 1f + 0.35f * Next();

        private float Next()
        {
            _x ^= _x << 13; _x ^= _x >> 17; _x ^= _x << 5;
            return (_x >> 8) / 16777216f;
        }

        private static uint Hash(string s)
        {
            uint x = 2166136261u;
            foreach (var ch in s) x = (x ^ ch) * 16777619u;
            return Mix(x);
        }

        private static uint Mix(uint x)
        {
            x = (x ^ (x >> 16)) * 0x85EBCA6Bu;
            x = (x ^ (x >> 13)) * 0xC2B2AE35u;
            return x ^ (x >> 16);
        }
    }
}
