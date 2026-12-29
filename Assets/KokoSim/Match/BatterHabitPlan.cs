namespace KokoSim.Unity.Match
{
    /// <summary>打者が構え直すしぐさの種類（打者の癖）。</summary>
    public enum BatterHabitKind
    {
        /// <summary>しない（打者が分からないとき）。</summary>
        None,
        /// <summary>手首でバットの先を小さく回す。</summary>
        Waggle,
        /// <summary>バットを下ろして足元を見て、捕手側の足で土をかき、ぐりぐりと踏む。</summary>
        DigIn,
        /// <summary>バットの先で本塁をトントンと叩いてから担ぐ。</summary>
        PlateTap,
    }

    /// <summary>
    /// 打者が構え直すしぐさを、いつ出すか（表示専用。オーナー承認 2026-12-29）。どれをするかは打者の名前から決まる癖＝試合が変わっても同じ。
    /// 打席の頭で3人に1人ほど。バットを軽く回す癖の打者だけ、球の合間にも10球に1回ほど。いつ出るかは抽選で、続けては出しすぎない。
    /// </summary>
    public sealed class BatterHabitPlan
    {
        /// <summary>打席の頭・球の合間に出る割合。</summary>
        public const float HeadRate = 0.36f, BetweenRate = 0.11f;
        /// <summary>打席の頭で、続けて出してよい人数。</summary>
        public const int HeadRunMax = 2;

        public BatterHabitKind Kind { get; private set; }

        private string _name;
        private ViewDice _dice;
        private int _run;
        private bool _justDid;

        /// <summary>いま打席にいる打者を伝える。同じ打者なら何もしない。乱数の列は試合で1本。</summary>
        public void SetBatter(string name, ulong gameSeed)
        {
            if (!_dice.Seeded) _dice = new ViewDice(gameSeed, 0x2F6B1A4Du);
            if (name == _name) return;
            _name = name;
            Kind = string.IsNullOrEmpty(name) ? BatterHabitKind.None : (BatterHabitKind)(1 + (int)(ViewDice.Hash(name) / 7u % 3u));
        }

        /// <summary>打席の頭で出すか。打席につき1回だけ呼ぶ。</summary>
        public bool DrawAtHead()
        {
            bool hit = _dice.Next() < HeadRate && Kind != BatterHabitKind.None && _run < HeadRunMax;
            _run = hit ? _run + 1 : 0; _justDid = hit;
            return hit;
        }

        /// <summary>見逃しやファウルのあと構えに戻ったとき、次の球の前に出すか。1球につき1回だけ呼ぶ。</summary>
        public bool DrawBetweenPitches()
        {
            bool hit = _dice.Next() < BetweenRate && Kind == BatterHabitKind.Waggle && !_justDid;
            _justDid = hit;
            return hit;
        }

        /// <summary>大きさの倍率（1回ごとに少し変える）。</summary>
        public float NextSize() => 0.88f + 0.27f * _dice.Next();
    }
}
