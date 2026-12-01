namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 新規ゲームの母種（マスターシード）。1セッションに1回だけ非決定的に引く＝ここが唯一のエントロピー注入点。
    /// 以降の大会シード等はこの母種から導出するため、母種を固定すればゲーム全体が完全再現される（決定論は維持）。
    /// これにより「毎回まったく同じ試合」を解消しつつ、同じ母種のロードでは同じ展開に再現できる。
    ///
    /// 注: 不変条件#2（乱数はシード付き IRandomSource・System.Random/Guid 禁止）は「エンジンの内部ロジック」に対する規定。
    /// ここは Shell（UnityEngine 層）での「新規ゲームの初期種の採取」であり、エンジンの決定論を壊さない唯一の外部入力。
    /// 将来はセーブデータへ母種を保存し、ロード時に Reset で復元する。
    ///
    /// <para><b>設計書17 §3.1 / §8（Q18-1 確定・2026-07-21）</b>: 方針は「観測は残す、操作は消す」。
    /// 母種の<b>表示</b>（<see cref="Master"/> / <see cref="MasterHex"/> / 起動ログ1行）は読み取り専用の数字＝
    /// 操作経路にならないのでリリースビルドにも残す（バグ報告からその人のプレイを丸ごと再現できる）。
    /// 母種の<b>固定</b>（<see cref="Reset"/>）は任意のシードを引き直せてしまうので <c>KOKOSIM_DEBUG</c> の内側に閉じる。</para>
    /// </summary>
    public static class GameSeed
    {
        private static ulong _master = RollMaster();
        private static bool _legacyFixedSeeds;

        /// <summary>この新規ゲームの母種。全ての派生シードのもと。</summary>
        public static ulong Master => _master;

        /// <summary>
        /// 週次の抽選（怪我・成長・気づき・調子）と AI校の新入生（<c>CohortSeed</c>）の乱数へ混ぜる値（issue #1228）。
        /// 新規ゲームは母種＝プレイごとに列が変わる。母種を混ぜる前のセーブは 0＝それまでの固定の列のまま
        /// （進行中のセーブの展開を変えない）。
        /// </summary>
        public static ulong SeedMix => _legacyFixedSeeds ? 0UL : _master;

        private static bool _rerollOnLoad = true;
        private static ulong _loadSalt;
        private static ulong _saltCounter;

        /// <summary>
        /// セーブを読み直すたびに自校の試合の展開と今週の調子を変えるか（issue #1855）。新規ゲームの設定で決め、そのセーブの間は固定。
        /// 既定は「入」。「切」なら塩を引かず、同じセーブ・同じ采配で同じ結果になる（従来どおり）。
        /// </summary>
        public static bool RerollOnLoad => _rerollOnLoad;

        /// <summary>
        /// ロードの塩（issue #1855）。セーブを読み込むたびにここで1回だけ新しく引く＝Shell が唯一の外からの入力で、
        /// engine には値として渡すだけ（<c>GameContext.MatchSalt</c>）。読み込まずに遊んでいる間は変えない。
        /// 「切」・新規ゲーム・まだ一度も読み込んでいない間は 0＝塩を混ぜない。
        /// </summary>
        public static ulong LoadSalt => _rerollOnLoad ? _loadSalt : 0UL;

        /// <summary>母種の16進表記（バグ報告・再現トークンへの貼り付け用）。</summary>
        public static string MasterHex => Hex(_master);

        private static ulong RollMaster()
        {
            var master = unchecked((ulong)System.DateTime.UtcNow.Ticks * 0x9E3779B97F4A7C15UL);
            // 設計書17 §8（Q18-1）: 母種ログ1行は KOKOSIM_DEBUG の「外」＝define非依存で常に出す。
            // 出力先は Debug.Log なので Player.log に残り、バグ報告からそのプレイを丸ごと再現できる。
            UnityEngine.Debug.Log("[KokoSim] master seed = " + Hex(master));
            return master;
        }

        /// <summary>
        /// 新規ゲーム開始のたびに母種を引き直す（2026-08-29 ユーザー指摘で新設）。<see cref="_master"/> は
        /// 従来クラス初回アクセス時（＝プロセス起動時）にしか採らなかったため、同一プロセス内で
        /// 「最初から」を繰り返すと母種が変わらず、新入生10人（<see cref="RosterService"/>）をはじめ
        /// 母種依存の初期状態がすべて同じになっていた。「新規ゲームの完全リセット」の一部として、
        /// デバッグ面のシード固定（<see cref="Reset(ulong)"/>）とは別に、常時（リリースビルドでも）呼ぶ。
        /// </summary>
        public static void RerollForNewGame()
        {
            _master = RollMaster();
            _legacyFixedSeeds = false;
            _rerollOnLoad = true;   // 設定画面の確定が SetRerollOnLoad で上書きする。既定は「入」
            _loadSalt = 0UL;
        }

        /// <summary>新規ゲームの「ロードのたびに展開を変える」設定を据える（新規ゲーム設定画面の確定から。issue #1855）。</summary>
        public static void SetRerollOnLoad(bool on)
        {
            _rerollOnLoad = on;
            _loadSalt = 0UL;
        }

        /// <summary>非決定的に塩を1つ引く（0にはしない）。呼ぶのは <see cref="Restore"/> だけ。</summary>
        private static ulong RollSalt()
        {
            var salt = unchecked((ulong)System.DateTime.UtcNow.Ticks * 0xBF58476D1CE4E5B9UL + ++_saltCounter * 0x94D049BB133111EBUL);
            salt ^= salt >> 31;
            return salt == 0UL ? 1UL : salt;
        }

        private static string Hex(ulong v)
            => "0x" + v.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);

        // セーブ往復（issue #507）。母種の「表示」と同じく読み書きは define の外に置く。
        // 「固定（Reset）」は任意シードの引き直し＝操作面なので debug ゲート内に残すが、こちらは
        // 復元専用の別径路（保存した母種を戻すだけ）＝設計書17 §8 の「表示は残す・固定は消す」を崩さない。

        /// <summary>セーブ保存: 母種を DTO へ写す。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s)
        {
            s.MasterSeed = _master;
            s.LegacyFixedSeeds = _legacyFixedSeeds;
            s.RerollOnLoad = _rerollOnLoad;
            s.LoadSalt = LoadSalt;
        }

        /// <summary>セーブ復元: 保存した母種を据える（同じ母種で同じ展開へ再現・不変条件#2）。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            _master = s.MasterSeed;
            _legacyFixedSeeds = s.LegacyFixedSeeds;
            _rerollOnLoad = s.RerollOnLoad;
            // 読み込むたびに新しい塩を1つ引く（issue #1855）。保存していた塩（s.LoadSalt）は記録で、復元には使わない。
            _loadSalt = _rerollOnLoad ? RollSalt() : 0UL;
            UnityEngine.Debug.Log("[KokoSim] master seed restored <- " + Hex(_master)
                + (_rerollOnLoad ? " / load salt = " + Hex(_loadSalt) : " / reroll off"));
        }

// デバッグ面のゲート（設計書17 §8）。Editor と Development Build では常に有効、
// リリースビルドでは KOKOSIM_DEBUG を明示しない限り型ごと消える。先頭の3項の並びは
// Assets/KokoSim/Debug/ 配下と同一（grep で1箇所も漏らさないための単一の書き方）。
// KOKOSIM_BENCHMARK（計測版・issue #1314）だけここと Benchmark/ 配下に足している＝母種を固定して同じ展開で
// 測るために要る。計測版は製品版の配布物には入れない（tools/build-player.sh bench）。
#if KOKOSIM_BENCHMARK || KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// 母種を明示設定（デバッグ・将来のセーブ復元用）。同じ値を入れれば同じ展開に再現。
        /// 設計書17 §8（Q18-1）: 「固定」は操作面なのでリリースビルドからは型ごと消える。
        /// セーブ復元でこれが必要になったら、復元専用の別APIとして define の外へ切り出すこと
        /// （「表示は残す・固定は消す」の線は動かさない）。
        /// </summary>
        public static void Reset(ulong master)
        {
            _master = master;
            UnityEngine.Debug.Log("[KokoSim] master seed <- " + Hex(master));
        }

        /// <summary>16進文字列（"0x..." 可）から母種を設定する。解釈できなければ false。</summary>
        public static bool TryResetHex(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return false;
            var s = hex.Trim();
            if (s.StartsWith("0x", System.StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            if (!ulong.TryParse(s, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var v)) return false;
            Reset(v);
            return true;
        }
#endif
    }
}
