using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Stats;

/// <summary>
/// 全国の学校別成績（設計書05 §1.4 / #43）。裏試合フルシム化で全4000校の全試合のボックススコアを
/// 学校ごとの <see cref="StatBook"/> へ畳み込み、対戦前に相手校の成績を参照できるようにする。
/// キーは (校ID, 校内選手ID)＝校ごとに StatBook を持ち、その中は選手ID（<see cref="Player.SourceId"/>）。
/// 純データ・決定論・UnityEngine 非依存。Shell（横断状態）が保持する。
///
/// <para>スコープは自校の <see cref="PlayerStatStore"/> と対（issue #634 / 設計書05 §1.4b）。
/// <b>今大会</b>（<see cref="ForSchool"/>）は大会開始時に <see cref="StartTournament"/> で全消去し、
/// <b>通算</b>（<see cref="CareerForSchool"/>）は年・大会をまたいで消さない。相手校の選手にも自校と
/// 同じ意味の「通算」を出すために通算スコープを持つ（自校 <see cref="PlayerStatStore.Career"/> と対）。
/// <b>県予選</b>（<see cref="PrefQualifierForSchool"/>）は甲子園の大会展望が「選手一人一人の県予選成績」を
/// 出すための焼き取りで、今大会が甲子園で消える前に <see cref="SnapshotPrefQualifier"/> が写す。</para>
/// </summary>
public sealed class NationTournamentStats
{
    private readonly Dictionary<int, StatBook> _bySchool = new();
    private readonly Dictionary<int, StatBook> _careerBySchool = new();
    private readonly Dictionary<int, StatBook> _prefQualifierBySchool = new();
    private readonly Dictionary<int, StatBook> _regionalQualifierBySchool = new();
    private readonly Dictionary<int, StatBook> _autumnQualifierBySchool = new();
    private int _autumnQualifierYear;
    // 「この秋の成績」（issue #1849）。県大会〜神宮の自県・地区の試合は Fold が積み、他県校の県大会の道のりは上の
    // _autumnQualifierBySchool が持つ（読むときに足す）。年度が0なら秋ではない＝積まない。
    private readonly Dictionary<int, StatBook> _autumnSeasonBySchool = new();
    private int _autumnSeasonYear;
    // 全国裏試合はバックグラウンドスレッドで回し得る（設計書05 §1.4）。自校県（メインスレッド）と
    // 他県（背景スレッド）が同時に別校を畳み込むため、辞書構造の競合をロックで防ぐ（校キーは disjoint）。
    private readonly object _gate = new();

    /// <summary>学校IDの今大会成績（未登録なら null）。UIの相手校成績欄・新聞が引く。<b>呼んだ時点の複写</b>を返す（以後の畳み込みは映らない）。</summary>
    public StatBook? ForSchool(int schoolId)
    {
        lock (_gate) return _bySchool.TryGetValue(schoolId, out var b) ? Snapshot(b) : null;
    }

    /// <summary>学校IDの通算成績（未登録なら null。大会をまたいで積む, issue #634）。</summary>
    public StatBook? CareerForSchool(int schoolId)
    {
        lock (_gate) return _careerBySchool.TryGetValue(schoolId, out var b) ? Snapshot(b) : null;
    }

    /// <summary>
    /// 監督が学校を去るとき、在任中の通算帳簿をその学校の通算へ<b>据える</b>（issue #1261）。
    /// 率いている間、学校の通算は自校ストア側に積まれ、ここの帳簿は止まっている（古いまま）。
    /// 去った学校のロスターは自校の選手IDをそのまま引き継ぐ（<c>TransferRosterConversion.ToAiRoster</c>）ので、
    /// 帳簿を<b>置き換える</b>だけでよい（足すと古い帳簿のキーと重なる）。
    /// </summary>
    public void ReplaceCareerBook(int schoolId, StatBook book)
    {
        lock (_gate) BookFor(_careerBySchool, schoolId).ReplaceWith(book);
    }

    /// <summary>
    /// 監督が学校を引き継ぐとき、その学校の通算帳簿を全国から外して返す（issue #1261）。選手IDは
    /// <paramref name="idMap"/>（AI校の選手ID→自校の選手ID）で付け替え、今の部員に居ない選手は捨てる。
    /// 以後この学校の通算は自校ストアが持つ（<see cref="SchoolStatsLookup"/> が自校ストアを引く）。
    /// </summary>
    public StatBook TakeCareerBook(int schoolId, IReadOnlyDictionary<int, int> idMap)
    {
        lock (_gate)
        {
            if (!_careerBySchool.Remove(schoolId, out var book)) return new StatBook();
            return book.Remapped(idMap);
        }
    }

    /// <summary>
    /// 卒業した他校の選手の通算成績を消す（issue #2194・2026-12-08 オーナー決定）。名簿を持つ学校は、名簿に居ない選手の行を
    /// 落とし、行が無くなった学校は帳簿ごと消す。名簿を持たない学校は誰が卒業したか分からないので触らない。
    /// 通算成績は画面（相手校の成績・試合中の成績欄）にしか使わない＝試合結果は変わらない。
    /// 夏の代替わり（AI校の3年生の引退）の直後と、セーブの読み込みで呼ぶ。消した行の数を返す。
    /// </summary>
    public int DropCareerOfPlayersNotOn(IEnumerable<Nation.Roster.AiSchoolRoster> rosters)
    {
        var dropped = 0;
        lock (_gate)
        {
            foreach (var roster in rosters)
            {
                if (!_careerBySchool.TryGetValue(roster.SchoolId, out var book)) continue;
                var ids = new HashSet<int>();
                foreach (var p in roster.Players) ids.Add(p.Id);
                dropped += book.RetainOnly(ids.Contains);
                if (book.Players.Count == 0) _careerBySchool.Remove(roster.SchoolId);
            }
        }
        return dropped;
    }

    /// <summary>学校の通算帳簿を捨てる（v37以前のセーブに残る、率いている学校の古い帳簿の掃除。issue #1261）。</summary>
    internal void DropCareerBook(int schoolId) { lock (_gate) _careerBySchool.Remove(schoolId); }

    /// <summary>成績を持つ学校ID一覧（新聞・注目選手の走査用・スナップショット）。</summary>
    public IReadOnlyCollection<int> Schools
    {
        get { lock (_gate) return new List<int>(_bySchool.Keys); }
    }

    /// <summary>通算成績を持つ学校ID一覧（セーブ用・スナップショット, issue #634）。</summary>
    public IReadOnlyCollection<int> CareerSchools
    {
        get { lock (_gate) return new List<int>(_careerBySchool.Keys); }
    }

    /// <summary>
    /// 学校IDの県予選成績（未登録なら null。設計書05 §1.4b）。甲子園の大会展望が引く。
    /// 自県の校は <see cref="SnapshotPrefQualifier"/> が今大会から写し、他県の代表校は
    /// 勝ち上がりの再シム（Shell の <c>KoshienQualifierStatsSim</c>）が
    /// <see cref="FoldPrefQualifier"/> で直接積む。
    /// </summary>
    public StatBook? PrefQualifierForSchool(int schoolId)
    {
        lock (_gate) return _prefQualifierBySchool.TryGetValue(schoolId, out var b) ? Snapshot(b) : null;
    }

    /// <summary>県予選成績を持つ学校ID一覧（セーブ用・スナップショット）。</summary>
    public IReadOnlyCollection<int> PrefQualifierSchools
    {
        get { lock (_gate) return new List<int>(_prefQualifierBySchool.Keys); }
    }

    /// <summary>大会切替時に<b>今大会スコープだけ</b>を全消去する（通算・県予選は保持）。</summary>
    public void StartTournament() { lock (_gate) _bySchool.Clear(); }

    /// <summary>
    /// 大会の開幕。今大会を0へ戻し、「この秋」は <see cref="AutumnStatsScope"/> の判定に従って戻すか延ばす
    /// （自校側 <see cref="PlayerStatStore.StartTournament(TournamentKind, int)"/> と同じ判定・issue #1849）。
    /// </summary>
    public void StartTournament(TournamentKind kind, int yearIndex)
    {
        lock (_gate)
        {
            _bySchool.Clear();
            if (AutumnStatsScope.ClearsOnStart(kind, _autumnSeasonYear, yearIndex)) _autumnSeasonBySchool.Clear();
            _autumnSeasonYear = AutumnStatsScope.ActiveYearAfterStart(kind, yearIndex);
        }
    }

    /// <summary>
    /// 学校IDの「この秋の成績」（未登録なら null・issue #1849）。秋の大会を通した帳簿＝積んだ試合（自県・地区の裏カード）に、
    /// 他県校の県大会の道のり（<see cref="AutumnQualifierForSchool"/>）を足した<b>呼んだ時点の複写</b>。
    /// </summary>
    public StatBook? AutumnSeasonForSchool(int schoolId)
    {
        lock (_gate)
        {
            var has = _autumnSeasonBySchool.TryGetValue(schoolId, out var season);
            var hasPath = _autumnQualifierBySchool.TryGetValue(schoolId, out var path);
            // 道のりの帳簿は年度が「この秋」と同じときだけ足す（転任の翌秋に去年の分が混ざらない・#2558）
            if (_autumnQualifierYear != _autumnSeasonYear) hasPath = false;
            if (!has && !hasPath) return null;
            var merged = new StatBook();
            if (has) merged.MergeFrom(season!);
            if (hasPath) merged.MergeFrom(path!);
            return merged;
        }
    }

    /// <summary>
    /// 学校IDの「この秋の成績」のうち、積んだ試合だけの<b>複写</b>（未登録なら null・セーブ用）。
    /// <see cref="AutumnSeasonForSchool"/> と違い県大会の道のり（別帳簿で保存される）を足さない＝二重に保存されない。
    /// </summary>
    public StatBook? AutumnSeasonOwnForSchool(int schoolId)
    {
        lock (_gate) return _autumnSeasonBySchool.TryGetValue(schoolId, out var b) ? Snapshot(b) : null;
    }

    /// <summary>「この秋の成績」を持つ学校ID一覧（セーブ用・スナップショット）。</summary>
    public IReadOnlyCollection<int> AutumnSeasonSchools
    {
        get { lock (_gate) return new List<int>(_autumnSeasonBySchool.Keys); }
    }

    /// <summary>「この秋の成績」がどの年度のものか（0＝いま秋ではない）。セーブに載る。</summary>
    public int AutumnSeasonYear
    {
        get { lock (_gate) return _autumnSeasonYear; }
    }

    /// <summary>
    /// 今大会スコープを県予選スコープへ焼き取る（夏の県予選の終了時に一度だけ呼ぶ）。
    /// <b>全消去してから写す</b>＝去年の県予選成績は残さない（展望が見せるのは「今年の夏の県予選」だけ）。
    /// 他県の代表校ぶんはこの後に再シム（<see cref="FoldPrefQualifier"/>）が足す。
    /// </summary>
    public void SnapshotPrefQualifier()
    {
        lock (_gate)
        {
            _prefQualifierBySchool.Clear();
            foreach (var kv in _bySchool) BookFor(_prefQualifierBySchool, kv.Key).ReplaceWith(kv.Value);
        }
    }

    /// <summary>
    /// 1試合の<b>片側だけ</b>を県予選スコープと通算へ積む（他県代表の勝ち上がり再シム専用）。
    /// 今大会には積まない＝甲子園の成績に混ぜない。通算にも積むのは、試合中の画面が相手校の選手に
    /// 通算を出すため（積まないと他県の代表は全員「—」・issue #1850）。再シムの勝敗は集計モデルの結果と
    /// 食い違い得る＝通算の勝敗（チームの勝ち負け）をこの再シムの結果の根拠にしない（設計書05 §1.4b。勝敗投手の記録は概念ごと撤去済み）。
    /// </summary>
    public void FoldPrefQualifier(int schoolId, GameResult result, bool schoolIsAway)
    {
        lock (_gate)
        {
            BookFor(_prefQualifierBySchool, schoolId).FoldGame(result, schoolIsAway);
            BookFor(_careerBySchool, schoolId).FoldGame(result, schoolIsAway);
        }
    }

    /// <summary>
    /// 学校IDの地区大会成績（未登録なら null。設計書05 §1.5b）。センバツの大会展望が引く。
    /// 自校は <see cref="PlayerStatStore.RegionalQualifier"/> 側（<see cref="SchoolStatsLookup"/> が振り分け）、
    /// 他校ぶんは、自校が対話で戦った地区大会なら今大会スコープの写し（<see cref="SnapshotRegionalQualifier"/>）、
    /// それ以外（他地区・自校が出ない年の自地区）は選出校の勝ち上がりの再シム（Shell の <c>SenbatsuQualifierStatsSim</c>）が
    /// <see cref="FoldRegionalQualifier"/> で積む（他地区の背景解決は <see cref="Nation.Tournaments.SummerResolution.ChampionsOnly"/> で
    /// 成績を畳んでいないため、写す元データが無い）。
    /// </summary>
    public StatBook? RegionalQualifierForSchool(int schoolId)
    {
        lock (_gate) return _regionalQualifierBySchool.TryGetValue(schoolId, out var b) ? Snapshot(b) : null;
    }

    /// <summary>地区大会成績を持つ学校ID一覧（セーブ用・スナップショット）。</summary>
    public IReadOnlyCollection<int> RegionalQualifierSchools
    {
        get { lock (_gate) return new List<int>(_regionalQualifierBySchool.Keys); }
    }

    /// <summary>
    /// 今大会スコープを地区大会スコープへ焼き取る（自校が対話で戦った地区大会・東京/北海道の県大会が終わった直後に一度だけ呼ぶ）。
    /// 他校どうしの試合は裏カードとして1球シムで解かれ今大会へ積まれているので、再シムせずそのまま写せる
    /// （再シムすると通算に二重に積まれる）。<b>全消去してから写す</b>＝去年の地区大会成績は残さない
    /// （<see cref="SnapshotPrefQualifier"/> の地区大会版）。
    /// </summary>
    public void SnapshotRegionalQualifier()
    {
        lock (_gate)
        {
            _regionalQualifierBySchool.Clear();
            foreach (var kv in _bySchool) BookFor(_regionalQualifierBySchool, kv.Key).ReplaceWith(kv.Value);
        }
    }

    /// <summary>
    /// 「この秋の道のり」帳簿が空でない校の分を地区大会帳簿へ写す（東京・北海道は県大会が地区大会を兼ねるので道のりが同じ）。
    /// 写せたら true。通算には触れない＝道のりの打ち直しは1回だけで済み、通算が二重に膨らまない。
    /// </summary>
    public bool CopyAutumnToRegionalQualifier(int schoolId)
    {
        lock (_gate)
        {
            if (!_autumnQualifierBySchool.TryGetValue(schoolId, out var autumn) || autumn.Players.Count == 0) return false;
            BookFor(_regionalQualifierBySchool, schoolId).ReplaceWith(autumn);
            return true;
        }
    }

    /// <summary>1試合の片側だけを地区大会スコープと通算へ積む（選出校の勝ち上がり再シム専用・通算に積む理由は <see cref="FoldPrefQualifier"/>）。</summary>
    public void FoldRegionalQualifier(int schoolId, GameResult result, bool schoolIsAway)
    {
        lock (_gate)
        {
            BookFor(_regionalQualifierBySchool, schoolId).FoldGame(result, schoolIsAway);
            BookFor(_careerBySchool, schoolId).FoldGame(result, schoolIsAway);
        }
    }

    /// <summary>
    /// 学校IDの「この秋の県大会の道のり」成績（未登録なら null。issue #1850）。秋の地区大会・神宮大会に出る他県校は
    /// 県大会を集計モデルで解いていて個人成績が無いので、勝ち上がった道のりだけを打ち直して積む
    /// （Shell の <c>AutumnQualifierStatsSim</c>）。<b>積み済みの目印</b>も兼ねる＝帳簿が空でない校は
    /// 二度打ち直さない（通算にも積むので、二重に積むと通算が膨らむ）。セーブに載る。
    /// </summary>
    public StatBook? AutumnQualifierForSchool(int schoolId)
    {
        lock (_gate) return _autumnQualifierBySchool.TryGetValue(schoolId, out var b) ? Snapshot(b) : null;
    }

    /// <summary>この秋の道のり成績を持つ学校ID一覧（セーブ用・スナップショット）。</summary>
    public IReadOnlyCollection<int> AutumnQualifierSchools
    {
        get { lock (_gate) return new List<int>(_autumnQualifierBySchool.Keys); }
    }

    /// <summary>この秋の道のり成績がどの年度（<c>YearIndex</c>）のものか（0＝未開始）。セーブに載る。</summary>
    public int AutumnQualifierYear
    {
        get { lock (_gate) return _autumnQualifierYear; }
    }

    /// <summary>
    /// 秋の道のりの打ち直しを始める前に呼ぶ。<b>年度が替わっていたら</b>去年の帳簿を捨てて年度を据える
    /// （去年の「積み済み」が今年の打ち直しを止めない）。同じ年度なら何もしない＝地区大会→神宮大会の2回目や
    /// ロード復帰で呼んでも、積み済みの校を二重に積まない。通算は消さない。
    /// </summary>
    public void BeginAutumnQualifier(int yearIndex)
    {
        lock (_gate)
        {
            if (_autumnQualifierYear == yearIndex) return;
            _autumnQualifierBySchool.Clear();
            _autumnQualifierYear = yearIndex;
        }
    }

    /// <summary>1試合の片側だけを「この秋の道のり」と通算へ積む（県大会の勝ち上がり再シム専用・理由は <see cref="FoldPrefQualifier"/>）。</summary>
    public void FoldAutumnQualifier(int schoolId, GameResult result, bool schoolIsAway)
    {
        lock (_gate)
        {
            BookFor(_autumnQualifierBySchool, schoolId).FoldGame(result, schoolIsAway);
            BookFor(_careerBySchool, schoolId).FoldGame(result, schoolIsAway);
        }
    }

    // 背景スレッドの畳み込みと読み手（UI・セーブ）が重なっても列挙中に書き換わらないよう、ロックの中で複写して渡す。
    private static StatBook Snapshot(StatBook book)
    {
        var copy = new StatBook();
        copy.ReplaceWith(book);
        return copy;
    }

    private static StatBook BookFor(Dictionary<int, StatBook> books, int schoolId)
    {
        if (!books.TryGetValue(schoolId, out var b)) { b = new StatBook(); books[schoolId] = b; }
        return b;
    }

    /// <summary>セーブ復元専用（issue #507・<see cref="Saves.StatsSaves"/> だけが使う）。校の帳簿を作って返す。</summary>
    internal StatBook GetOrCreateBook(int schoolId)
    {
        lock (_gate) return BookFor(_bySchool, schoolId);
    }

    /// <summary>セーブ復元専用（issue #634）。校の通算帳簿を作って返す。</summary>
    internal StatBook GetOrCreateCareerBook(int schoolId)
    {
        lock (_gate) return BookFor(_careerBySchool, schoolId);
    }

    /// <summary>セーブ復元専用（issue #634）。通算スコープだけを全消去する。</summary>
    internal void ClearCareer() { lock (_gate) _careerBySchool.Clear(); }

    /// <summary>セーブ復元専用。校の県予選帳簿を作って返す。</summary>
    internal StatBook GetOrCreatePrefQualifierBook(int schoolId)
    {
        lock (_gate) return BookFor(_prefQualifierBySchool, schoolId);
    }

    /// <summary>セーブ復元専用。県予選スコープだけを全消去する。</summary>
    internal void ClearPrefQualifier() { lock (_gate) _prefQualifierBySchool.Clear(); }

    /// <summary>セーブ復元専用。校の「この秋の道のり」帳簿を作って返す。</summary>
    internal StatBook GetOrCreateAutumnQualifierBook(int schoolId)
    {
        lock (_gate) return BookFor(_autumnQualifierBySchool, schoolId);
    }

    /// <summary>セーブ復元専用。「この秋の道のり」スコープを全消去して年度を据える（0＝未開始）。</summary>
    internal void ResetAutumnQualifier(int yearIndex)
    {
        lock (_gate)
        {
            _autumnQualifierBySchool.Clear();
            _autumnQualifierYear = yearIndex;
        }
    }

    /// <summary>セーブ復元専用（issue #1849）。校の「この秋の成績」帳簿を作って返す。</summary>
    internal StatBook GetOrCreateAutumnSeasonBook(int schoolId)
    {
        lock (_gate) return BookFor(_autumnSeasonBySchool, schoolId);
    }

    /// <summary>セーブ復元専用（issue #1849）。「この秋の成績」を全消去して年度を据える（0＝いま秋ではない）。</summary>
    internal void ResetAutumnSeason(int yearIndex)
    {
        lock (_gate)
        {
            _autumnSeasonBySchool.Clear();
            _autumnSeasonYear = yearIndex;
        }
    }

    /// <summary>セーブ復元専用。校の地区大会帳簿を作って返す。</summary>
    internal StatBook GetOrCreateRegionalQualifierBook(int schoolId)
    {
        lock (_gate) return BookFor(_regionalQualifierBySchool, schoolId);
    }

    /// <summary>
    /// 地区大会スコープだけを全消去する。セーブ復元と、センバツ選考の打ち直し（積む前）が呼ぶ
    /// ＝去年の地区大会成績は残さない（<see cref="SnapshotPrefQualifier"/> の県予選と同じ作法）。
    /// </summary>
    public void ClearRegionalQualifier() { lock (_gate) _regionalQualifierBySchool.Clear(); }

    /// <summary>
    /// 1試合ぶんを両校へ畳み込む。away=先攻校ID・home=後攻校ID。相手校の生成選手も SourceId（校内ID）を
    /// 持つので集計に乗る。
    /// </summary>
    public void FoldMatch(int awaySchoolId, int homeSchoolId, GameResult result)
    {
        lock (_gate)
        {
            Fold(awaySchoolId, result, schoolIsAway: true, isOfficial: true);
            Fold(homeSchoolId, result, schoolIsAway: false, isOfficial: true);
        }
    }

    /// <summary>
    /// 1試合の<b>片側だけ</b>を畳み込む（issue #634）。自校戦・練習試合の相手校側が入口で、
    /// 自校のボックススコアは自校ストア（<see cref="PlayerStatStore"/>）が持つため全国側へは積まない。
    /// </summary>
    public void FoldSchool(int schoolId, GameResult result, bool schoolIsAway, bool isOfficial = true)
    {
        lock (_gate) Fold(schoolId, result, schoolIsAway, isOfficial);
    }

    private void Fold(int schoolId, GameResult result, bool schoolIsAway, bool isOfficial)
    {
        BookFor(_careerBySchool, schoolId).FoldGame(result, schoolIsAway);
        // 練習試合（isOfficial=false）は通算だけ。今大会・この秋には積まない（issue #2554）
        if (!isOfficial) return;
        BookFor(_bySchool, schoolId).FoldGame(result, schoolIsAway);
        if (_autumnSeasonYear != 0) BookFor(_autumnSeasonBySchool, schoolId).FoldGame(result, schoolIsAway);
    }
}
