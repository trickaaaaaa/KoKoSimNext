namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 表示専用の乱数（投手・打者のしぐさをいつ出すか）。試合の種から始める1本の列＝同じ試合を見直すと同じ所で出る。engine の乱数には触らない。
    /// </summary>
    internal struct ViewDice
    {
        private uint _x;

        public ViewDice(ulong gameSeed, uint salt) { _x = Mix((uint)(gameSeed ^ (gameSeed >> 32)) ^ salt); if (_x == 0u) _x = 1u; }

        public bool Seeded => _x != 0u;
        public bool Odd => (_x & 1u) != 0u;

        /// <summary>0以上1未満。</summary>
        public float Next()
        {
            _x ^= _x << 13; _x ^= _x >> 17; _x ^= _x << 5;
            return (_x >> 8) / 16777216f;
        }

        /// <summary>名前から決まる数（癖の種類）。</summary>
        public static uint Hash(string s)
        {
            uint x = 2166136261u;
            foreach (var ch in s) x = (x ^ ch) * 16777619u;
            return Mix(x);
        }

        public static uint Mix(uint x)
        {
            x = (x ^ (x >> 16)) * 0x85EBCA6Bu;
            x = (x ^ (x >> 13)) * 0xC2B2AE35u;
            return x ^ (x >> 16);
        }
    }
}
