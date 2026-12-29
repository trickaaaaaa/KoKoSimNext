using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Scout
{
    /// <summary>個別能力1項目ぶんの表示行（スカウト候補の段3詳細・issue #867）。</summary>
    public readonly struct AbilityRankRow
    {
        /// <summary>どの力の内訳か（<see cref="ScoutState.Axes"/> の添字）。</summary>
        public readonly int Axis;
        public readonly string Label;
        public readonly Tier Rank;
        public AbilityRankRow(int axis, string label, Tier rank) { Axis = axis; Label = label; Rank = rank; }
    }

    /// <summary>入部予定者／スカウト候補1人ぶんの表示行（設計書04 §2.1・§2.4）。</summary>
    public sealed class ProspectRow
    {
        public string Name = "";
        /// <summary>投打（「右投左打」）。役割（投手/野手）は出さない＝ポジションはプレイヤーが決める（Issue #93）。</summary>
        public string Handedness = "";
        /// <summary>事前の見立て（推定カテゴリ強さ）。ランクチップはこの値から起こす。</summary>
        public PlayerStrength Estimate = new PlayerStrength(0, 0, 0, 0);
        /// <summary>見立てが有効か。スカウト網が未契約なら false＝<b>推定そのものを出さない</b>
        /// （開示0の推定は誤差σ20でほぼ雑音なので、色付きランクとして出すと嘘をつくことになる）。</summary>
        public bool HasEstimate;
        public int UnknownCount;

        // 隠しパラメータ（判明していなければ null＝画面は「？」）。
        public string GrowthType;
        public string Potential;
        public string Personality;
        public string InjuryResistance;

        /// <summary>スカウト評（見立てのいちばん高い軸を一言にしたもの。入部予定者の一覧で使う）。</summary>
        public string Comment = "";

        // ── スカウト候補のときだけ埋まる（issue #867・design-04 §2.4） ──
        /// <summary>スカウト候補の行か（false＝入部予定者）。</summary>
        public bool IsScout;
        /// <summary>出身県（「静岡県」）。</summary>
        public string Hometown = "";
        /// <summary>自校から見た遠さ（「遠方」）。</summary>
        public string DistanceWord = "";
        /// <summary>競合校の格（「A」）。</summary>
        public string RivalGrade = "";
        /// <summary>競合校の格を自校と比べた語（「格上」「同格」「格下」）。</summary>
        public string RivalWord = "";
        /// <summary>勧誘対象に指定しているか（枠を1つ使っている。訪問すると自動で立つ）。</summary>
        public bool Targeted;
        /// <summary>スカウトで獲った子か（入部予定者の一覧で印を付ける）。</summary>
        public bool Recruited;
        /// <summary>訪問回数。</summary>
        public int Visits;
        /// <summary>訪問1回の費用[万円]。</summary>
        public double VisitCost;
        /// <summary>3月の判定が済んでいるか。</summary>
        public bool Decided;
        /// <summary>判定の結果（<see cref="Decided"/> が true のときだけ意味を持つ）。</summary>
        public bool Succeeded;
        /// <summary>寸評（data/scout-blurbs.yaml 駆動）。</summary>
        public string Blurb = "";
        /// <summary>進路希望の短い語（「名門」「出場機会」「地元」）。</summary>
        public string CareerPathWord = "";
        /// <summary>最後の訪問の手応え（未訪問は空）。</summary>
        public string ResponseSentence = "";
        /// <summary>交わした約束の名前（約束していなければ空）。</summary>
        public string PromiseLabel = "";
        /// <summary>個別能力のランク（段3だけ埋まる）。</summary>
        public List<AbilityRankRow> Abilities = new List<AbilityRankRow>();
        /// <summary>見立てがいちばん高い個別能力（<see cref="ScoutState.BestCount"/> 個・高い順。段3だけ埋まる）。</summary>
        public List<AbilityRankRow> Best = new List<AbilityRankRow>();
    }

    /// <summary>左の名簿のタブ（設計書06 §3.6・issue #867）。</summary>
    public enum ScoutTab
    {
        /// <summary>入部予定者（受動枠・issue #587）。</summary>
        Incoming = 0,
        /// <summary>スカウト候補（issue #867・旧「中学生リスト」を置き換え）。</summary>
        Candidates = 1,
    }

    /// <summary>いまスカウト画面の本体に出すもの（設計書06 §3.6）。</summary>
    public enum ScoutMode
    {
        /// <summary>契約していない（スカウト網の3つの段を並べる）。</summary>
        Contract,
        /// <summary>契約していて、候補がまだ届いていない（探す分野を選ぶ）。</summary>
        Waiting,
        /// <summary>候補を選んで口説く（枠のカード＋候補の表）。</summary>
        Candidates,
        /// <summary>入部予定者の表。</summary>
        Incoming,
        /// <summary>入部予定者がまだ決まっていない。</summary>
        IncomingEmpty,
    }

    /// <summary>スカウト網の契約の段1つぶん（契約していないときの画面）。</summary>
    public readonly struct ContractTierRow
    {
        public readonly int Level;
        public readonly double AnnualCost;
        public readonly int Slots;
        public readonly int Candidates;
        public ContractTierRow(int level, double annualCost, int slots, int candidates)
        {
            Level = level; AnnualCost = annualCost; Slots = slots; Candidates = candidates;
        }
    }

    /// <summary>探す分野1つぶんのカード（候補が届く前の画面）。いまの1・2年生の力を添える。</summary>
    public sealed class FieldPick
    {
        public string Label = "";
        public string RowsTitle = "";
        /// <summary>行（おまかせ＝4つの力の平均／ほか＝その分野の高い順の部員）。</summary>
        public List<(string Name, double Value)> Rows = new List<(string, double)>();
        /// <summary>行の名前が選手名か（書体を変える）。</summary>
        public bool RowsArePlayers;
    }

    /// <summary>スカウト画面の ViewModel（設計書06 §3.6）。</summary>
    public sealed class ScoutView
    {
        public ScoutMode Mode;
        /// <summary>いま見ているタブ。</summary>
        public ScoutTab Tab;
        /// <summary>タブと枠を出せるか（スカウト網を契約して枠が解禁されている）。</summary>
        public bool HasScouting;
        /// <summary>いま訪問できるか（秋〜冬で、決着済みでないリストがある）。</summary>
        public bool InScoutSeason;

        // ── 上の帯 ──
        /// <summary>スカウト網の段（0＝未契約）。</summary>
        public int Level;
        /// <summary>使った枠の数（勧誘対象に指定した人数。入部が決まった人数ではない・#3094）。</summary>
        public int SlotsUsed;
        /// <summary>枠の数。リストが出ているあいだは、そのリストを作ったときの数。</summary>
        public int Slots;
        /// <summary>探す分野（選択肢の表示名）。</summary>
        public string[] FieldOptions = ScoutPitch.FieldChoices.Select(c => c.Label).ToArray();
        /// <summary>いま選んでいる分野（<see cref="FieldOptions"/> の添字）。</summary>
        public int FieldIndex;
        /// <summary>次の節目（「入部確定まで」）。決まった後は「入部が確定」で、<see cref="WeeksLeft"/> は0。</summary>
        public string CountdownLabel = "";
        public int WeeksLeft;
        /// <summary>前の節目から次の節目までの週数（目盛りの数）。</summary>
        public int WeeksTotal;

        // ── 契約していないとき・候補が届く前 ──
        /// <summary>「スカウトと契約する」を出すか（未契約で、今年ぶんの候補リストの生成前）。</summary>
        public bool CanContract;
        public List<ContractTierRow> ContractTiers = new List<ContractTierRow>();
        public List<FieldPick> FieldPicks = new List<FieldPick>();

        /// <summary>候補の見える範囲（1＝寸評だけ／2＝＋4つの力／3＝＋個別能力）。</summary>
        public int ReportTier;
        public List<ProspectRow> Rows = new List<ProspectRow>();
    }

    /// <summary>
    /// スカウト画面の状態（設計書04 §2.1 受動枠 ／ §2.4 スカウト・issue #867）。
    /// エンジンが確定した状態を読むだけで、ここでは何も抽選しない（UI-BUILD-METHOD 大原則④）。
    /// </summary>
    public sealed class ScoutState
    {
        private readonly SeasonCalendar _calendar = new SeasonCalendar();

        /// <summary>4つの力の名前（表の見出しの並び）。</summary>
        public static readonly string[] Axes = { "打撃力", "走力", "守備力", "投手力" };

        /// <summary>候補の表の「得意」に出す個別能力の数。</summary>
        public const int BestCount = 2;

        /// <summary>候補が届く前の画面で、1つの分野に並べる部員の上限。</summary>
        public const int FieldPickRows = 11;

        private static readonly TeamStrengthCoefficients StrengthCoeff = new TeamStrengthCoefficients();

        /// <summary>いま見ているタブ（画面から切り替える）。</summary>
        public ScoutTab Tab { get; set; }

        /// <summary>画面を開いたときのタブ。入部予定者が決まっていればそちら、ほかは候補。</summary>
        public static ScoutTab DefaultTab()
            => ProspectService.HasPending ? ScoutTab.Incoming : ScoutTab.Candidates;

        public ScoutView BuildView()
        {
            var list = CurrentList();
            var v = new ScoutView
            {
                Level = ScoutService.Level,
                HasScouting = ScoutService.Slots > 0,
                InScoutSeason = ScoutService.CanVisit,
                CanContract = ScoutService.CanContractNow,
                // 契約の更新（3月）で段が変わっても、見ているリストの枠の数は変えない
                Slots = list != null ? list.Slots : ScoutService.Slots,
                SlotsUsed = list?.TargetedCount ?? 0,
                FieldIndex = FieldIndexOf(list != null ? list.Field : ScoutService.SelectedField),
            };
            v.Tab = v.HasScouting ? Tab : ScoutTab.Incoming;
            BuildCountdown(v);

            if (v.Tab == ScoutTab.Candidates)
            {
                if (list == null) { v.Mode = ScoutMode.Waiting; BuildFieldPicks(v); return v; }
                v.Mode = ScoutMode.Candidates;
                v.ReportTier = list.Candidates[0].Report.Tier;
                foreach (var c in list.Candidates) v.Rows.Add(BuildScoutRow(c));
                return v;
            }

            // 入部した学年はここに載せない（1年生は選手一覧で見られる。入部済みの子が「入部予定者」に
            // 並ぶと紛らわしい＝2026-11-24 オーナー決定）。4月〜次の3月の確定までは空状態を出す。
            if (ProspectService.HasPending)
            {
                v.Mode = ScoutMode.Incoming;
                var cls = ProspectService.Current;
                for (var i = 0; i < cls.Reports.Count; i++) v.Rows.Add(BuildRow(cls, i));
                return v;
            }
            if (v.HasScouting) { v.Mode = ScoutMode.IncomingEmpty; return v; }

            v.Mode = ScoutMode.Contract;
            foreach (var c in ScoutPitch.ContractChoices(ManagerService.ContractList))
                if (c.Level > 0)
                    v.ContractTiers.Add(new ContractTierRow(c.Level, c.AnnualCost, c.Slots,
                        c.Slots * ScoutService.Coefficients.CandidatesPerSlot));
            return v;
        }

        /// <summary>探す分野を切り替える（候補リストが生成済みなら無視＝凍結）。</summary>
        public void SelectField(int fieldIndex)
        {
            if (!ScoutService.FieldChoosable) return;   // 今年ぶんのリストが出ていれば変えられない
            if (fieldIndex < 0 || fieldIndex >= ScoutPitch.FieldChoices.Count) return;
            ScoutService.SelectedField = ScoutPitch.FieldChoices[fieldIndex].Field;
        }

        /// <summary>
        /// 枠のカードに誰を置くか（<see cref="ScoutView.Rows"/> の添字。-1＝空き）。口説いている子を <paramref name="order"/>
        /// の順（口説き始めた順）に置き、次の空いた枠に、いま選んでいるまだ訪問していない子を置く。
        /// <paramref name="order"/> は呼び出し側が持ち続け、ここで今の状態に合わせる（訪問しても置き場所が動かない）。
        /// </summary>
        public static int[] SlotCards(ScoutView v, List<int> order, int picked)
        {
            order.RemoveAll(i => i < 0 || i >= v.Rows.Count || !v.Rows[i].Targeted);
            for (var i = 0; i < v.Rows.Count; i++)
                if (v.Rows[i].Targeted && !order.Contains(i)) order.Add(i);

            var cards = Enumerable.Repeat(-1, System.Math.Max(v.Slots, order.Count)).ToArray();
            for (var i = 0; i < order.Count; i++) cards[i] = order[i];
            if (order.Count < cards.Length && CanPick(v, picked)) cards[order.Count] = picked;
            return cards;
        }

        /// <summary>まだ口説いていない子を、空いた枠に置けるか。</summary>
        public static bool CanPick(ScoutView v, int index)
            => index >= 0 && index < v.Rows.Count && !v.Rows[index].Targeted && v.InScoutSeason && v.SlotsUsed < v.Slots;

        // ── 上の帯 ─────────────────────────────────────────
        private static int FieldIndexOf(ScoutField field)
        {
            for (var i = 0; i < ScoutPitch.FieldChoices.Count; i++)
                if (ScoutPitch.FieldChoices[i].Field == field) return i;
            return 0;
        }

        private void BuildCountdown(ScoutView v)
        {
            var week = GameClock.Week;
            if (week >= _calendar.ProspectConfirmWeek) { v.CountdownLabel = "入部が確定"; return; }
            var toList = week < _calendar.RecruitListWeek;
            v.CountdownLabel = toList ? "候補が届くまで" : "入部確定まで";
            v.WeeksLeft = (toList ? _calendar.RecruitListWeek : _calendar.ProspectConfirmWeek) - week;
            v.WeeksTotal = toList ? _calendar.RecruitListWeek : _calendar.ProspectConfirmWeek - _calendar.RecruitListWeek;
        }

        // ── 候補が届く前（探す分野） ─────────────────────────────
        /// <summary>来年も残る1・2年生の力を、分野ごとに高い順で添える（足りない所を見て決められるように）。</summary>
        private static void BuildFieldPicks(ScoutView v)
        {
            var members = RosterService.Active.Where(p => p.Grade <= 2)
                .Select(p => (p.Name, S: PlayerStrengthProfile.Compute(p, StrengthCoeff))).ToList();
            foreach (var c in ScoutPitch.FieldChoices)
            {
                var pick = new FieldPick { Label = c.Label };
                if (c.Field == ScoutField.Omakase)
                {
                    pick.RowsTitle = "1・2年生の平均";
                    if (members.Count > 0)
                    {
                        pick.Rows.Add((Axes[0], members.Average(m => m.S.Batting)));
                        pick.Rows.Add((Axes[1], members.Average(m => m.S.Mobility)));
                        pick.Rows.Add((Axes[2], members.Average(m => m.S.Defense)));
                        pick.Rows.Add((Axes[3], members.Average(m => m.S.Pitching)));
                    }
                }
                else
                {
                    pick.RowsTitle = "いまの1・2年生";
                    pick.RowsArePlayers = true;
                    pick.Rows.AddRange(members.Select(m => (m.Name, Value: ScoutModel.AxisValue(c.Field, m.S)))
                        .OrderByDescending(m => m.Value).Take(FieldPickRows));
                }
                v.FieldPicks.Add(pick);
            }
        }

        // ── スカウト候補（issue #867） ─────────────────────────────
        /// <summary>
        /// 今年度ぶんの候補リスト（合流年度＝今年度＋1）。4月に年度が替わったら前年度のリストは出さない
        /// ＝決着済みの候補（入部した子を含む）を次の秋まで並べ続けない。3月の決着〜年度替わりは結果つきで残る。
        /// </summary>
        private static ScoutingState CurrentList()
            => ScoutMilestones.HasListFor(ScoutService.Current, GameClock.YearIndex) ? ScoutService.Current : null;

        private static ProspectRow BuildScoutRow(ScoutCandidate c)
        {
            var r = c.Report;
            var row = new ProspectRow
            {
                IsScout = true,
                Name = c.Player.Name,
                Handedness = HandednessJp(c.Player),
                Estimate = new PlayerStrength(r.Batting, r.Mobility, r.Defense, r.Pitching),
                HasEstimate = r.Tier >= 2,
                Hometown = PrefectureNames.JapaneseOf(c.PrefectureId),
                DistanceWord = PrefectureRegions.DisplayName(c.Distance),
                RivalGrade = c.RivalTier.ToString(),
                RivalWord = RivalWord(c.RivalTier, HomeTier()),
                Targeted = c.Targeted,
                Visits = c.Visits,
                ResponseSentence = ResponseSentence(c.Response),
                PromiseLabel = c.Promised ? ScoutPromises.Label(c.Promise) : "",
                VisitCost = ScoutModel.VisitCost(c.Distance, ScoutService.Coefficients),
                Decided = c.Decided,
                Succeeded = c.Succeeded,
                Blurb = ScoutModel.BlurbText(c, ScoutBlurbPhrasesProvider.Default),
                CareerPathWord = CareerPathShort(c.Preference),
            };
            if (r.Tier < 3) return row;

            var values = new List<double>();
            void Add(int axis, string label, double value)
            {
                row.Abilities.Add(new AbilityRankRow(axis, label, Tiers.FromStrength(value)));
                values.Add(value);
            }
            Add(0, "ミート", r.Contact);
            Add(0, "パワー", r.Power);
            Add(1, "走力", r.Speed);
            Add(1, "走塁", r.Baserunning);
            Add(2, "守備", r.Fielding);
            Add(2, "捕球", r.Catching);
            Add(2, "送球", r.ThrowAccuracy);
            Add(3, "球速", r.Velocity);
            Add(3, "制球", r.Control);
            Add(3, "キレ", r.PitchRank);
            Add(3, "スタミナ", r.Stamina);
            row.Best.AddRange(row.Abilities.Select((a, i) => (Ability: a, Value: values[i]))
                .OrderByDescending(x => x.Value).Take(BestCount).Select(x => x.Ability));
            return row;
        }

        private static string CareerPathShort(CareerPathPreference p) => p switch
        {
            CareerPathPreference.Prestige => "名門",
            CareerPathPreference.PlayingTime => "出場機会",
            _ => "地元",
        };

        /// <summary>訪問の手応えの一文（4段。未訪問は空）。枠のカードに出す。</summary>
        public static string ResponseSentence(VisitResponse r) => r switch
        {
            VisitResponse.Eager => "目を輝かせて聞いていた",
            VisitResponse.Warm => "悪くない反応だった",
            VisitResponse.Lukewarm => "反応は薄かった",
            VisitResponse.Cold => "心ここにあらずだった",
            _ => "",
        };

        /// <summary>画面に出すランク（トップバーと同じ四捨五入後の点から決める）。入部の成功率・競合校の抽選は ScoutService.HomeTier のまま（#2971）。</summary>
        private static Tier HomeTier() => HomeTierOf(TeamOverall.Of(RosterService.Active));

        public static Tier HomeTierOf(double overall) => Tiers.FromDisplayed(overall);

        /// <summary>競合校の格を自校と比べた語。自校ランクは画面のランク（HomeTier）を渡す。</summary>
        public static string RivalWord(Tier rivalTier, Tier home)
        {
            var diff = ScoutModel.TierRank(rivalTier) - ScoutModel.TierRank(home);
            return diff > 0 ? "格上" : diff < 0 ? "格下" : "同格";
        }

        // ── 1行ぶん（入部予定者） ────────────────────────────────
        private ProspectRow BuildRow(IncomingClass cls, int index)
        {
            var r = cls.Reports[index];
            var player = PlayerAt(cls, index);

            var row = new ProspectRow
            {
                Name = string.IsNullOrEmpty(r.Name) ? "？" : r.Name,
                Estimate = new PlayerStrength(r.Batting, r.Mobility, r.Defense, r.Pitching),
                HasEstimate = cls.Disclosure > 0,
                UnknownCount = r.UnknownCount,
                Recruited = r.Recruited,
            };

            if (player != null)
            {
                row.Handedness = HandednessJp(player);
                // 隠しパラメータは「事前に判明した項目」だけ出す。入部すると、同じ言葉で選手画面に残る（issue #3455）。
                if (r.KnowsGrowthType) row.GrowthType = GrowthTypeNames.DisplayName(player.GrowthType);
                if (r.KnowsPotential) row.Potential = HiddenParameters.PotentialName(HiddenParameters.Potential(player));
                if (r.KnowsPersonality) row.Personality = Personalities.DisplayName(player.Personality);
                if (r.KnowsInjuryResistance) row.InjuryResistance = HiddenParameters.InjuryResistanceName(player.InjuryResistance);
            }

            // スカウト評は見立てから起こすので、見立てが無ければ出さない。
            if (row.HasEstimate) row.Comment = Comment(row);
            return row;
        }

        private static DevelopingPlayer PlayerAt(IncomingClass cls, int index)
            => index >= 0 && index < cls.Players.Count ? cls.Players[index] : null;

        // ── 表示語彙 ──────────────────────────────────────────

        private static string HandednessJp(DevelopingPlayer p)
            => ThrowJp(p.Throws) + "投" + BatJp(p.Bats) + "打";

        private static string ThrowJp(Handedness h) => h == Handedness.Left ? "左" : "右";

        private static string BatJp(Handedness h)
            => h == Handedness.Left ? "左" : h == Handedness.Switch ? "両" : "右";

        /// <summary>
        /// スカウト評。見立ての最も高い軸を一言にする（＝推定から機械的に起こすだけで、
        /// 新しい抽選はしない）。分からないことが多いほど言葉を濁す。
        /// </summary>
        private static string Comment(ProspectRow row)
        {
            var s = row.Estimate;
            var best = "打撃";
            var v = s.Batting;
            if (s.Pitching > v) { best = "投球"; v = s.Pitching; }
            if (s.Defense > v) { best = "守備"; v = s.Defense; }
            if (s.Mobility > v) { best = "走り"; v = s.Mobility; }

            var head = v >= 70 ? best + "は県内でも指折り"
                : v >= 55 ? best + "に見どころがある"
                : v >= 40 ? best + "は年相応"
                : "いまは何もかも粗い";
            var tail = row.UnknownCount >= 3 ? "。ただ、見えているものはまだ少ない。"
                : row.UnknownCount >= 1 ? "。伸びしろは入ってからだろう。"
                : "。ひととおり見え切った。";
            return head + tail;
        }
    }
}
