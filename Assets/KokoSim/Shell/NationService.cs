using System.Linq;
using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 架空全国（4000校）の単一ソース。従来は HomeState が private static で抱えていたため、
    /// 練習試合の申込先（県内校）を引く画面が同じ母集団を参照できなかった。ここに集約し、
    /// 大会の出場校も練習試合の相手も同じ Nation・同じ School インスタンスを見るようにする。
    /// 生成は決定論（seed=2026 固定・不変条件#2）で初回アクセス時に1回だけ走る。
    /// </summary>
    public static class NationService
    {
        /// <summary>自校ID（生成校と衝突しない専用ID）。</summary>
        public const int ManagerSchoolId = -1;

        /// <summary>本拠県・校名の既定（新規ゲーム設定画面が無かった頃の固定値。旧セーブの補完値でもある）。</summary>
        public const int DefaultPrefectureId = 13;   // 神奈川（Prefecture.Id は0基点＝JIS番号-1）
        public const string DefaultSchoolName = "桜丘";

        /// <summary>
        /// 本拠県（issue #585 でセッション状態へ）。新規ゲーム設定画面が確定し、セーブにも載る。
        /// 全国生成（seed=2026）はこの値に依存しない＝どの県を選んでも全国4000校の顔ぶれは同じ。
        /// </summary>
        public static int PrefectureId { get; private set; } = DefaultPrefectureId;

        /// <summary>自校の校名（「高校」を含まない幹。表示側で付ける）。</summary>
        public static string ManagerSchoolName { get; private set; } = DefaultSchoolName;

        /// <summary>
        /// 自校の表示名（幹＋「高校」・issue #2348）。試合画面・大会・試合結果・記録など、校名を出す所はこれを使う
        /// （AI校の「〜高校」込みの校名と揃う）。入口はこれ1つ（「県立」は付けない＝校名はプレイヤーが自由に決める・issue #2366）。照合・同名判定・セーブ・イベント文（「{school}野球部」）は幹のまま
        /// （<see cref="ManagerSchoolName"/>）。左上の HUD は両校とも幹（<see cref="SchoolNames.Stem"/>）。
        /// </summary>
        public static string ManagerSchoolDisplayName => SchoolNames.Full(ManagerSchoolName);

        /// <summary>県内地区（0基点。地区を持たない県は null。設計書05 §2.2）。</summary>
        public static int? DistrictId { get; private set; }

        /// <summary>
        /// 自校の同定を据える（新規ゲーム設定の確定／セーブ復元の1経路）。県が変わると
        /// 「本拠県の全高校」「県外の遠征先」のキャッシュが意味を失うので必ず捨てる。
        /// </summary>
        public static void SetSchoolIdentity(string name, int prefectureId, int? districtId)
        {
            // 自校名は「高校」を含まない幹で持つ（SchoolNames の約束）。#1358 より前の新規作成は末尾の「高校」を
            // 外さずに保存していた＝読み込みでも幹へ揃える（表示で「検証高校高校」になっていた）。
            var stem = string.IsNullOrWhiteSpace(name) ? "" : KokoSim.Engine.Nation.SchoolNames.Stem(name.Trim());
            ManagerSchoolName = stem.Length == 0 ? DefaultSchoolName : stem;
            PrefectureId = prefectureId;
            DistrictId = districtId;
            _prefecture = null;
            _away = null;
        }

        // ===== 校名の編集（issue #946）=====
        // 改名はこのセーブだけに効く。他校は全国への差分（NationOverlay.Renames）、自校は自校名そのもの
        // （ManagerSchoolName）を差し替え、改名前の名前を NationOverlay.ManagerGeneratedName に控える。
        // 記録（大会結果・優勝校の履歴・転任候補）が持つ校名の文字列は書き換えず、表示のときに
        // DisplayName で ID から今の名前を引く＝改名を取り消せば記録も元の名前で出る。
        // 校名は乱数・シード・指紋に入れない（不変条件#2）。チームカラー・応援曲は学校ID基準のまま。

        /// <summary>自校の生成時の名前（幹）。改名していなければ今の自校名。「元に戻す」の戻り先。</summary>
        public static string ManagerSchoolGeneratedName => _overlay.ManagerGeneratedName ?? ManagerSchoolName;

        /// <summary>自校を改名しているか。</summary>
        public static bool ManagerSchoolRenamed => _overlay.ManagerGeneratedName != null;

        /// <summary>他校を改名しているか（全国に無い学校は false）。</summary>
        public static bool IsRenamed(int schoolId)
            => schoolId == ManagerSchoolId ? ManagerSchoolRenamed : _overlay.Renames.ContainsKey(schoolId);

        /// <summary>
        /// 校名を変える（issue #946）。<paramref name="input"/> は幹（末尾の「高校」・前後の空白は落とす）。
        /// 空なら改名の取り消し＝生成時の名前に戻す。生成時の名前と同じ名前も取り消しとして扱う
        /// （改名表に「元と同じ名前」を残さない）。上限超え・全国に無い学校は false で何もしない。
        /// </summary>
        public static bool RenameSchool(int schoolId, string input)
        {
            if (!SchoolNames.TryNormalizeStem(input, out var stem)) return false;
            if (stem != null && IsNameTaken(schoolId, stem)) return false;
            if (schoolId == ManagerSchoolId)
            {
                var original = ManagerSchoolGeneratedName;
                var next = stem ?? original;
                _overlay.ManagerGeneratedName = next == original ? null : original;
                ManagerSchoolName = next;
                GameSession.Current.RenameManagerSchoolInstances(next);
                return true;
            }
            var school = SchoolById(schoolId);
            if (school == null) return false;
            if (stem != null && stem == SchoolNames.Stem(school.GeneratedName)) stem = null;
            _overlay.SetRename(school, stem);
            return true;
        }

        /// <summary>
        /// その幹が同じ県のほかの学校の今の名前と重なるか（新規作成画面と同じ約束＝県内で同名を作らない）。
        /// 大会の表・校別詳細は校名で学校を引く箇所があり、県内の同名は見分けが付かなくなる。
        /// </summary>
        public static bool IsNameTaken(int schoolId, string stem)
        {
            if (string.IsNullOrEmpty(stem)) return false;
            int prefectureId;
            if (schoolId == ManagerSchoolId) prefectureId = PrefectureId;
            else
            {
                var school = SchoolById(schoolId);
                if (school == null) return false;
                prefectureId = school.PrefectureId;
            }
            if (schoolId != ManagerSchoolId && prefectureId == PrefectureId && SchoolNames.Stem(ManagerSchoolName) == stem)
                return true;
            foreach (var s in Nation.InPrefecture(prefectureId))
                if (s.Id != schoolId && SchoolNames.Stem(s.Name) == stem) return true;
            return false;
        }

        /// <summary>
        /// 記録した校名を、学校IDから引いた<b>今の名前</b>にして返す（issue #946「過去の記録も新しい名前に揃える」）。
        /// 表記は記録した文字列に合わせる（「〜高校」込みで記録した欄は「〜高校」、幹で記録した欄は幹）。自校は記録の表記によらず「〜高校」込み（古いセーブに幹で焼かれた分も揃う・issue #2366）。
        /// 自校（ID -1、および監督がいま率いている生成校の ID）は今の自校名、全国に無い ID は記録した名前のまま。
        /// <para>転任前の自校の記録も ID -1 で残っているので、ここでは今の自校名で出る。当時の学校名を出したい欄（記録の歴代大会の優勝校）は呼び出し側が <c>PostingHistory.SchoolNameAt</c> を使う（issue #2582）。</para>
        /// </summary>
        public static string DisplayName(int schoolId, string storedName)
        {
            if (string.IsNullOrEmpty(storedName)) return storedName;
            var own = schoolId == ManagerSchoolId || schoolId == _overlay.ManagedSchoolId;
            string current;
            if (own) current = ManagerSchoolName;
            else
            {
                var school = SchoolById(schoolId);
                if (school == null) return storedName;
                current = school.Name;
            }
            return SchoolNames.Restyle(current, storedName, own);
        }

        /// <summary>トーナメント表の校名（試合行・枠・優勝校）を今の名前へ引き直す（表示専用・<see cref="DisplayName"/>）。</summary>
        public static TournamentBracketView DisplayBracket(TournamentBracketView view)
            => view?.Renamed(DisplayName);

        /// <summary>
        /// 新規ゲームの校名の重複チェック（issue #1251）。前の進行の改名・転任の差分が乗った <see cref="Nation"/> ではなく、
        /// 生成時の名前で照合する＝まっさらな全国に対する答えになる（新規ゲームは全国を作り直すため）。
        /// </summary>
        public static bool IsNewGameStemTaken(int prefectureId, string stem)
            => SchoolNames.IsGeneratedStemTaken(GeneratedNation.InPrefecture(prefectureId), stem);

        private static readonly NationCoefficients Coeff = new NationCoefficients();
        private static Nation _generated;
        private static Nation _nation;
        // 転任で全国に残った学校・監督が率いる生成校（issue #641）。決定論で再生成した全国に重ねる差分。
        private static NationOverlay _overlay = new NationOverlay();
        private static List<School> _prefecture;
        private static List<School> _away;
        // 裏のシム（QualifierStatsRecovery の裏スレッド）と表が同時に全国・校ID表を引く（issue #1946）。
        // 組み立ては作り終えてから公開し、組み立て自体はこのロックで1回に直列化する。
        private static readonly object CacheLock = new object();

        // ===== AI校の年次進化（issue wire-ai-school-evolve-into-game・設計書05 §2.3）=====
        // 学校の Strength/Fame は生成値のまま固定されていた（Evolve を呼ぶ箇所が無かった）＝県内一強が
        // 23大会続く。年間の校別勝数を台帳へ積み、年度替わりに1回 AiSchoolEvolution.ApplyYear で進化させ、
        // 進化後の値はセーブへ載せる（学校・県の名前は決定論再生成で戻るので変化する2値だけ保存する）。

        /// <summary>今年度の校別勝数（自県ブラケット＋他県裏試合）。年度末の進化で消費して空にする。</summary>
        public static AiSchoolYearLedger YearLedger { get; } = new AiSchoolYearLedger();

        /// <summary>一度でも進化した（or セーブから進化後の値を受けた）か。真なら Capture で全校の値を保存する。</summary>
        private static bool _hasEvolution;
        /// <summary>セーブから受けた進化後の値。<see cref="Nation"/> を再生成した直後に上書きして消費する。</summary>
        private static List<SchoolEvolutionState> _pendingSchoolStates;

        /// <summary>
        /// 全国4000校。<b>県内地区（DistrictId）の割当を渡して生成する</b>（issue #585）。地区の付与は
        /// 独立Fork（NationGenerator 側）なので強さ・名声・校風の生成列は乱れない＝全国生成は不変。
        /// セーブ復元直後は生成した実体へ進化後の Strength/Fame を上書きする（同一インスタンスなので
        /// 校IDで引く側＝ロスターの成長ターゲット・出場校は自動で追従する）。
        /// </summary>
        public static Nation Nation
        {
            get
            {
                var built = _nation;
                if (built != null) return built;
                lock (CacheLock)
                {
                    if (_nation != null) return _nation;
                    built = _overlay.Apply(GeneratedNation);
                    if (_pendingSchoolStates != null)
                    {
                        AiSchoolEvolution.Restore(built, _pendingSchoolStates);
                        _pendingSchoolStates = null;
                    }
                    _nation = built;
                    return built;
                }
            }
        }

        /// <summary>
        /// 決定論で再生成した素の全国（seed=2026）。転任の差分（<see cref="_overlay"/>）を当てる前。
        /// 大会・練習試合などはすべて差分込みの <see cref="Nation"/> を見る。
        /// </summary>
        private static Nation GeneratedNation
        {
            get
            {
                var generated = _generated;
                if (generated != null) return generated;
                lock (CacheLock)
                {
                    return _generated ??= NationGenerator.Generate(
                        SchoolNameVocabProvider.Default, Coeff, new Xoshiro256Random(2026),
                        districtPlan: DistrictPlanProvider.Plan, districtWeights: DistrictPlanProvider.Weights);
                }
            }
        }

        /// <summary>
        /// 監督の転任（設計書04 §1.3・issue #641）。旧校を AI校として全国に残し（旧部員はそのロスターへ）、
        /// 転任先 AI校の部員を新しい自校の部員として返す。転任先は全国から外れる（自校は専用ID で出場）。
        /// 自校の同定（校名・県）は呼び出し側が <see cref="SetSchoolIdentity"/> で据え直す。
        /// <paramref name="departingCareer"/>＝去る学校の在任中の通算成績（全国側の通算へ据える）。戻り値の
        /// <see cref="SchoolTransferResult.ArrivingCareer"/> は転任先の AI 時代の通算を新しい部員のIDへ付け替えたもの
        /// （issue #1261・呼び出し側が自校ストアの通算へ据える）。
        /// </summary>
        public static SchoolTransferResult TransferManager(
            DepartingSchool departing, IReadOnlyList<DevelopingPlayer> departingActive, School target,
            int yearIndex, int nextPlayerId, StatBook departingCareer)
        {
            _ = Nation;   // 保留中の年次進化を当ててから差分を動かす
            // 改名（issue #946）は学校に付いて回る: 自校の改名は全国へ残る旧校へ、転任先の改名は新しい自校名へ。
            // 旧校は改名前の名前（departing.Name）で全国へ戻し、今の名前は改名表に載せる＝「元に戻す」が効く。
            var departingRename = ManagerSchoolRenamed ? ManagerSchoolName : null;
            var targetRenamed = _overlay.Renames.Remove(target.Id);
            var result = SchoolTransfer.Execute(_overlay, GeneratedNation, Rosters, departing, departingActive,
                target, yearIndex, nextPlayerId, GameSeed.Master, TournamentStats, departingCareer);
            if (departingRename != null) _overlay.Renames[result.OldSchoolId] = departingRename;
            else _overlay.Renames.Remove(result.OldSchoolId);
            _overlay.ManagerGeneratedName = targetRenamed ? SchoolNames.Stem(target.GeneratedName) : null;
            _nation = null;
            _prefecture = null;
            _away = null;
            _schoolById = null;
            return result;
        }

        /// <summary>
        /// 年度替わり（4月）に1回、終了した年度 <paramref name="endedYearIndex"/> の勝数で全AI校を進化させる
        /// （<see cref="GameClock"/> が <see cref="AdvanceAiYear"/> の<b>前</b>に呼ぶ＝進化後の Strength を
        /// 逆算配分の目標にする）。乱数は母種×年度の専用ストリーム＝他の抽選列は不変（不変条件#2）。
        /// 甲子園王者は台帳が持ち回る（8月に決まり進化は翌4月＝年をまたぐ）。
        /// 自校は <see cref="Nation"/> に含まれない（専用ID）ので、自校が優勝した年は対象校なし＝無しと同じ。
        /// </summary>
        public static void EvolveAiSchools(int endedYearIndex)
        {
            AiSchoolEvolution.ApplyYear(Nation, YearLedger.Snapshot(), YearLedger.ChampionId, Coeff,
                GameSeed.Master, endedYearIndex);
            YearLedger.Clear();
            _hasEvolution = true;
            // 遠征先は強さ順の等間隔抽出＝勢力図が動いたら並べ直す（県内校リストは生成順なので不変）。
            _away = null;
        }

        /// <summary>本拠県の全高校（自校は含まない）。順序は生成順で安定。</summary>
        public static IReadOnlyList<School> PrefectureSchools
        {
            get
            {
                if (_prefecture != null) return _prefecture;
                _prefecture = new List<School>();
                foreach (var s in Nation.InPrefecture(PrefectureId))
                {
                    if (s.Id == ManagerSchoolId) continue;
                    _prefecture.Add(s);
                }
                return _prefecture;
            }
        }

        /// <summary>
        /// 県外の練習試合相手（年契約「遠征」・design-04 §1.4a）。全国4000校をそのまま並べても選べないので
        /// <see cref="AwaySchoolCount"/> 校へ絞るが、<b>絞り方は「強い順の上位」ではなく「強さ順の等間隔」</b>。
        ///
        /// <para>各県の最強校だけを並べると総合66〜95に固まり、赴任直後（総合33前後）の監督には
        /// 受諾率2%＝一生組めない相手しか並ばない＝20万/年を払う意味が無くなる（実測で確認した）。
        /// 等間隔に取れば全国最強から自校と同格まで散るので、名声が上がるほど上の相手に手が届く段階ができる。</para>
        ///
        /// <para>乱数は使わず、同点は校IDの昇順で割る＝同じ全国生成なら常に同じ顔ぶれ（不変条件#2）。
        /// 自校の強さには依存しないので、年をまたいでも作り直しが要らない。</para>
        /// </summary>
        public static IReadOnlyList<School> AwaySchools
        {
            get
            {
                if (_away != null) return _away;

                var all = new List<School>();
                foreach (var s in Nation.Schools)
                    if (s.PrefectureId != PrefectureId) all.Add(s);

                all.Sort((a, b) =>
                {
                    var c = b.Strength.CompareTo(a.Strength);
                    return c != 0 ? c : a.Id.CompareTo(b.Id);
                });

                var list = new List<School>();
                if (all.Count <= AwaySchoolCount)
                {
                    list.AddRange(all);
                }
                else
                {
                    // 先頭（全国最強）を必ず含め、そこから末尾まで等間隔に拾う。
                    for (var i = 0; i < AwaySchoolCount; i++)
                        list.Add(all[(int)((long)i * (all.Count - 1) / (AwaySchoolCount - 1))]);
                }

                _away = list;
                return _away;
            }
        }

        /// <summary>遠征先として並べる県外校の数（1画面でスキャンできる長さに抑える）。</summary>
        private const int AwaySchoolCount = 24;

        /// <summary>県ID→県名（遠征先の行に添える）。見つからなければ空文字。</summary>
        public static string PrefectureName(int prefectureId)
        {
            foreach (var p in Nation.Prefectures)
                if (p.Id == prefectureId) return p.Name;
            return "";
        }

        /// <summary>
        /// 自校（School 表現）。強さは共有ロスター由来の総合力（TeamOverall＝6指標の標準化総合）で、
        /// チーム総合力パネルの表示値と同じ尺度になる。3年生以下の在籍だけで測り、部員0人なら強さ40。
        /// 大会の進行・復元・先読みが同じ自校を組むための唯一の口（#3029）。
        /// </summary>
        /// <param name="savedStrength">復元のとき入場時に保存した強さ（無い旧セーブは null＝計算し直す）。</param>
        public static School ManagerSchool(double? savedStrength = null)
        {
            var trainable = RosterService.Active.Where(p => p.Grade <= 3).ToList();
            return new School
            {
                Id = ManagerSchoolId,
                Name = ManagerSchoolDisplayName,
                PrefectureId = PrefectureId,
                DistrictId = DistrictId,
                Strength = savedStrength ?? (trainable.Count == 0 ? 40.0 : TeamOverall.Of(trainable)),
            };
        }

        // ===== AI校の永続ロスター（#80）＋全国通算成績（#43）=====
        // 使い捨て生成（StrengthTeamFactory.ForSchool）を廃し、全4000校の選手個人を年をまたいで継続させる。
        // 生成はロスター参照時に (校ID, 年度) から遅延ブートストラップ（決定論）。GameContext と同様、係数は既定
        // （Unity側は coefficients.yaml を読まない従来挙動に合わせる。調整はテスト/Balance CLI 経由）。

        // 新入生の生成シードへ母種を混ぜる（issue #1228）。GameSeed の新規ゲーム／ロード後に作り直す。
        private static AiRosterDeps RosterDeps => new AiRosterDeps { SeedMix = GameSeed.SeedMix };
        private static NationRosters _rosters;
        private static NationTournamentStats _tournamentStats;
        private static Dictionary<int, School> _schoolById;

        /// <summary>全国の永続ロスター保持庫（遅延生成の単一ソース）。</summary>
        public static NationRosters Rosters => _rosters ?? (_rosters = WithClock(new NationRosters(RosterDeps)));

        private static NationRosters WithClock(NationRosters rosters)
        {
            rosters.GraduatesRetiredFor = GameClock.GraduatesRetired;
            return rosters;
        }

        /// <summary>全国の学校別成績（裏試合フルシムが積む単一ソース。今大会＋通算の2スコープ）。</summary>
        public static NationTournamentStats TournamentStats
            => _tournamentStats ?? (_tournamentStats = new NationTournamentStats());

        /// <summary>
        /// 成績を (校ID, 選手ID) で引く単一の入口（issue #634）。自校ストア（<see cref="GameSession.Stats"/>）と
        /// 全国ストア（<see cref="TournamentStats"/>）の振り分けは engine の <see cref="SchoolStatsLookup"/> に
        /// 集約されている＝画面ごとに「SourceId があれば自校」と書かない。
        /// <para>参照するストア実体はセーブ復元で差し替わる（<see cref="GameSession.Current"/> ごと入れ替わる）ので
        /// 都度組む＝軽い値オブジェクト。</para>
        /// </summary>
        public static SchoolStatsLookup StatsLookup
            => new SchoolStatsLookup(ManagerSchoolId, GameSession.Current.Stats, TournamentStats);

        /// <summary>学校ID→School 解決（成長ターゲット＝進化後Strength を引く）。自校IDは対象外＝null。</summary>
        public static School SchoolById(int id)
        {
            var table = _schoolById;
            if (table == null)
            {
                lock (CacheLock)
                {
                    table = _schoolById;
                    if (table == null)
                    {
                        table = new Dictionary<int, School>();
                        foreach (var s in Nation.Schools) table[s.Id] = s;
                        _schoolById = table;
                    }
                }
            }
            return table.TryGetValue(id, out var found) ? found : null;
        }

        /// <summary>セーブ保存: materialize 済み全国ロスターと今大会成績を DTO へ写す（issue #507）。
        /// 学校・県（<see cref="Nation"/>）は決定論再生成なので保存しない（School.cs 設計注記）。</summary>
        public static void Capture(KokoSim.Engine.Saves.SaveState s)
        {
            s.NationRosters = new List<AiSchoolRoster>(Rosters.Snapshot());
            s.TournamentStats = TournamentStats;
            // AI校の進化状態（v13）。一度も進化していなければ空＝生成値のまま（旧セーブと同じ意味）。
            s.NationSchools = _hasEvolution ? AiSchoolEvolution.Snapshot(Nation) : new List<SchoolEvolutionState>();
            s.NationYearWins = new Dictionary<int, int>(YearLedger.Snapshot());
            s.NationKoshienChampionId = YearLedger.ChampionId;
            s.NationOverlay = _overlay;   // 転任の差分（v21・issue #641）
            // 自校の同定（issue #585・v4）。学校・県と違い再生成では出てこないので保存する。
            s.SchoolName = ManagerSchoolName;
            s.PrefectureId = PrefectureId;
            s.DistrictId = DistrictId;
        }

        /// <summary>セーブ復元: 全国ロスター・今大会成績を据え、学校/県キャッシュを落として決定論再生成させる。</summary>
        public static void Restore(KokoSim.Engine.Saves.SaveState s)
        {
            _rosters = WithClock(NationRosters.FromSaved(RosterDeps, s.NationRosters));
            _tournamentStats = s.TournamentStats;
            lock (CacheLock)
            {
                _overlay = s.NationOverlay ?? new NationOverlay();
                _generated = null;
                _nation = null;
                _schoolById = null;
                _away = null;
                // AI校の進化状態（v13）: 再生成の直後に上書きするため保留に置く。空＝生成値のまま。
                _pendingSchoolStates = s.NationSchools != null && s.NationSchools.Count > 0 ? s.NationSchools : null;
                _hasEvolution = _pendingSchoolStates != null;
            }
            YearLedger.Clear();
            if (s.NationYearWins != null) YearLedger.AddWins(s.NationYearWins);
            YearLedger.SetChampion(s.NationKoshienChampionId);
            // 自校の同定（旧セーブは Migrate が桜丘・神奈川で補ってくる）。県別キャッシュもここで落ちる。
            SetSchoolIdentity(s.SchoolName, s.PrefectureId, s.DistrictId);
            // 旧セーブの精神系の後埋めを全校へ一度ずつ（issue #3000）。全国は進化後の強さが載ってから引く。
            _rosters.BackfillMentalAll(id => SchoolById(id));
        }

        /// <summary>
        /// 新規ゲームの完全リセット: 全国・ロスター・今大会成績のキャッシュを落とす（次アクセスで再生成）。
        /// 自校の同定は<b>ここでは戻さない</b>＝新規ゲーム設定画面が確定した直後に呼ばれても
        /// 選んだ県・校名が消えないようにする（既定へ戻したいときは <see cref="SetSchoolIdentity"/> を明示で呼ぶ）。
        /// </summary>
        public static void Reset()
        {
            lock (CacheLock)
            {
                _overlay = new NationOverlay();
                _generated = null;
                _nation = null;
                _prefecture = null;
                _away = null;
                _schoolById = null;
                _hasEvolution = false;
                _pendingSchoolStates = null;
            }
            _rosters = null;
            _tournamentStats = null;
            YearLedger.Clear();
        }

        /// <summary>夏大会後の代替わり: 生成済み全校の3年生を引退させる（秋の新チーム＝下級生のみ）。</summary>
        public static void RetireAiGraduates()
        {
            Rosters.RetireGraduatesAll();
            // 卒業した他校の選手の通算成績は持ち続けない（issue #2194）。
            TournamentStats.DropCareerOfPlayersNotOn(Rosters.Snapshot());
        }

        /// <summary>
        /// 年度替わり（4月）: 生成済み全校で進級・新入生加入を適用し、ずれた分（学校の進化・新入生・丸め）だけ
        /// その場で逆算配分で補正する。年間の成長は前年の夏の節目（<see cref="ApplyAiGrowthNode"/>）で翌夏に向けて
        /// 積んだ予算を夏・秋・冬で消費済み（issue #843 / #1058）。
        /// </summary>
        public static void AdvanceAiYear(int newYearIndex) => Rosters.BeginExistingYear(SchoolById, newYearIndex);

        /// <summary>
        /// 年3節目（夏大会後／秋大会後／冬明け）の1つを、生成済み全校へ適用する（<see cref="GameClock"/> が
        /// カレンダー節目で呼ぶ・issue #843）。夏の節目は翌年度（<paramref name="yearIndex"/>+1）の夏に向けた
        /// 成長予算を学校ごとに逆算して積み直してから消費する（issue #1058）。秋・冬は積んだ予算を消費する。
        /// </summary>
        public static void ApplyAiGrowthNode(AiGrowthNode node, int yearIndex)
            => Rosters.ApplyGrowthNodeExisting(node, SchoolById, yearIndex);
    }
}
