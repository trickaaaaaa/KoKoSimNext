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
    /// 投手がどの癖で・どの球の前に「ゆらっ」とするか（表示専用。オーナー決定 2026-12-29「毎球はくどい。たまーにでいい。ランダム性もたせて」）。
    ///
    /// <para>癖の種類と出やすさは投手の名前から決まる＝試合が変わっても、監督が学校を移っても同じ。出るかどうかは1球ごとの抽選で、10球に1回ほど。
    /// 続けては出さない（<see cref="MinGap"/>）。打席の頭でマウンドを足でならすかも、同じ列から決める（<see cref="DrawRake"/>）。乱数は試合の種から始める自前の列＝同じ試合を見直すと同じ所で出る。engine の乱数には触らない。</para>
    /// </summary>
    public sealed class PitcherSwayPlan
    {
        /// <summary>一度出たら、少なくともこの球数は出さない。</summary>
        public const int MinGap = 4;
        /// <summary>1球ごとの抽選に当たる割合の下限・上限（投手ごと）。続けて出さない分を引いて、実際はおよそ14〜8球に1回になる。</summary>
        public const float MinRate = 0.10f, MaxRate = 0.20f;

        public PitcherSwayKind Kind { get; private set; }
        public float Rate { get; private set; }

        private string _name;
        private uint _x = 0x9E3779B9u;
        private bool _seeded;
        private int _since;

        /// <summary>いま投げる投手を伝える。同じ投手なら何もしない。乱数の列は試合で1本＝攻守が替わっても続きから引く。</summary>
        public void SetPitcher(string name, ulong gameSeed)
        {
            if (!_seeded) { _seeded = true; _x = Mix((uint)(gameSeed ^ (gameSeed >> 32)) ^ 0x51ED270Bu); if (_x == 0u) _x = 1u; }
            if (name == _name) return;
            _name = name;
            _since = 0;
            if (string.IsNullOrEmpty(name)) { Kind = PitcherSwayKind.None; Rate = 0f; return; }
            uint h = Hash(name);
            Kind = (PitcherSwayKind)(1 + (int)(h % 3u));
            Rate = MinRate + (MaxRate - MinRate) * ((Mix(h) >> 8) / 16777216f);
        }

        /// <summary>撮影・検査用: 種類を決め打ちし、毎回出す。</summary>
        internal void Force(PitcherSwayKind kind) { Kind = kind; Rate = 1f; _name = "\0"; _forced = true; }
        private bool _forced;

        /// <summary>次の球の前に出すか。1球につき1回だけ呼ぶ。</summary>
        public bool Draw()
        {
            _since++;
            if (Kind == PitcherSwayKind.None) return false;
            if (_forced) return true;
            bool hit = Next() < Rate;   // 出せない球でも引く＝列が間隔の数え方に左右されない
            if (!hit || _since <= MinGap) return false;
            _since = 0;
            return true;
        }

        /// <summary>マウンドを足でならすのは、一度出たら少なくともこの人数の打者には出さない。</summary>
        public const int RakeMinGap = 3;
        private int _sinceRake = RakeMinGap;

        /// <summary>
        /// 打席の頭で、マウンドを足でならすか。打席につき1回だけ呼ぶ。回の先頭（相手の投手が掘った後）は3人に1人、ほかは12人に1人ほど。
        /// </summary>
        public bool DrawRake(bool firstBatterOfHalf)
        {
            bool hit = Next() < (firstBatterOfHalf ? 0.36f : 0.09f);
            if (Kind == PitcherSwayKind.None || !hit || _sinceRake < RakeMinGap) { _sinceRake++; return false; }
            _sinceRake = 0;
            return true;
        }

        /// <summary>何回かくか（2回か3回）。</summary>
        public int NextStrokes() => Next() < 0.65f ? 2 : 3;

        /// <summary>采配を待つ間など、次の球がいつか分からないときの、次に出すまでの秒。</summary>
        public float NextWaitSeconds() => 7f + 11f * Next();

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
