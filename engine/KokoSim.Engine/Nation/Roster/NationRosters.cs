using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Nation.Roster;

/// <summary>
/// 全国の永続ロスター保持庫（設計書 OPEN-QUESTIONS Q19 / #80）。学校ID→<see cref="AiSchoolRoster"/>。
/// 使い捨て生成（<see cref="StrengthTeamFactory.ForSchool"/>）を廃し、全4000校の選手個人を年をまたいで
/// 継続させる。Shell（NationService）が横断状態として1つ保持し、カレンダー節目で成長・代替わりを駆動する。
/// ロスターは (校ID, 入学年度) の純関数で初期化＝観測・対戦の有無に依らない（不変条件#2）。
/// </summary>
public sealed class NationRosters
{
    private readonly Dictionary<int, AiSchoolRoster> _rosters = new();
    private readonly AiRosterDeps _deps;
    // 全国裏試合をバックグラウンドスレッドで回すため（設計書05 §1.4）、辞書構造の競合をロックで防ぐ。
    // 生成済みロスターの Player リストは試合中は不変（成長はカレンダー節目＝メインスレッドのみ）ため、
    // ロックするのは辞書の読み書き（GetOrBootstrap の追加・TryGet の参照）だけでよい。
    private readonly object _gate = new();

    public NationRosters(AiRosterDeps deps) => _deps = deps;

    /// <summary>
    /// 「その年度は夏の引退週を過ぎているか」（年度→真偽）。遅延ブートストラップは暦を見ないので、これが真の年度では
    /// 生成の直後に3年生を引退させる＝既存校が <see cref="RetireGraduatesAll"/> で引退した後の姿と揃える。
    /// null（既定）＝常に引退前として生成する（暦を持たない呼び出し・テスト）。
    /// </summary>
    public System.Func<int, bool>? GraduatesRetiredFor { get; set; }

    private AiSchoolRoster BootstrapFor(School school, int yearIndex)
    {
        var r = AiRosterFactory.Bootstrap(school, yearIndex, _deps);
        if (GraduatesRetiredFor?.Invoke(yearIndex) == true) AiRosterCycle.RetireGraduates(r);
        return r;
    }

    public AiRosterDeps Deps => _deps;

    /// <summary>登録済み（ブートストラップ済み）学校ID のスナップショット。</summary>
    public IReadOnlyCollection<int> Schools
    {
        get { lock (_gate) return new List<int>(_rosters.Keys); }
    }

    public bool TryGet(int schoolId, out AiSchoolRoster roster)
    {
        lock (_gate) return _rosters.TryGetValue(schoolId, out roster!);
    }

    /// <summary>
    /// セーブ復元専用（issue #507・<see cref="Saves.AiRosterSaves"/> だけが使う）。生成済みロスターを直接据える。
    /// 遅延ブートストラップ（<see cref="GetOrBootstrap"/>）と違い、年度を跨いで進化させた実体をそのまま持ち越す
    /// （＝(校ID, 現在年度) の再生成に頼らず、materialize 済みの状態を厳密復元する）。
    /// </summary>
    internal void RestoreRoster(AiSchoolRoster roster)
    {
        lock (_gate) _rosters[roster.SchoolId] = roster;
    }

    /// <summary>
    /// 転任（issue #641）: 学校のロスターを差し替える。旧校の部員を AI校のロスターとして据える／
    /// 生成校へ戻るとき書き戻す。既存のロスターは捨てる。
    /// </summary>
    public void Put(AiSchoolRoster roster)
    {
        lock (_gate) _rosters[roster.SchoolId] = roster;
    }

    /// <summary>
    /// 転任（issue #641）: 学校のロスターを取り出して保持庫から外す。監督が率いることになった生成校の部員は
    /// 自校のロスターへ移るので、全国側に残すと同じ選手が2校に居ることになる。無ければ null。
    /// </summary>
    public AiSchoolRoster? Take(int schoolId)
    {
        lock (_gate)
        {
            if (!_rosters.TryGetValue(schoolId, out var r)) return null;
            _rosters.Remove(schoolId);
            return r;
        }
    }

    /// <summary>セーブ復元専用: 保持中の全ロスターを捨てる（復元前の一掃）。</summary>
    internal void ClearRosters()
    {
        lock (_gate) _rosters.Clear();
    }

    /// <summary>
    /// セーブ保存用: materialize 済みロスターの一覧（<see cref="AiSchoolRoster.SchoolId"/> 昇順・スナップショット）。
    /// Shell（別アセンブリ）が保存対象を取り出すための public 入口。
    /// </summary>
    public IReadOnlyList<AiSchoolRoster> Snapshot()
    {
        List<AiSchoolRoster> list;
        lock (_gate) list = new List<AiSchoolRoster>(_rosters.Values);
        list.Sort((a, b) => a.SchoolId.CompareTo(b.SchoolId));
        return list;
    }

    /// <summary>
    /// セーブ復元用: deps を注入した空の保持庫に、生成済みロスター一式を据えて返す（Shell が呼ぶ public 入口）。
    /// </summary>
    public static NationRosters FromSaved(AiRosterDeps deps, IEnumerable<AiSchoolRoster> rosters)
    {
        var nr = new NationRosters(deps);
        foreach (var r in rosters) nr.RestoreRoster(r);
        return nr;
    }

    /// <summary>学校のロスターを取得（未生成なら (校ID, 現在年度) から3学年ブートストラップ）。</summary>
    public AiSchoolRoster GetOrBootstrap(School school, int yearIndex)
    {
        lock (_gate)
        {
            if (!_rosters.TryGetValue(school.Id, out var r))
            {
                r = BootstrapFor(school, yearIndex);
                _rosters[school.Id] = r;
            }
            else if (!r.MentalBackfillChecked)
            {
                // 旧セーブ（精神系を振っていない世代＝全員 50/50/50）の後埋め（issue ai-school-mental-fixed-50）。
                // 校ごとに一度だけ検査する。能力は触らない（決定論 Fork＝同じセーブなら同じ値）。
                AiMentalModel.BackfillIfUnrolled(r, school, _deps);
                r.MentalBackfillChecked = true;
            }
            return r;
        }
    }

    /// <summary>
    /// セーブ復元の直後に1回: 旧セーブ（精神系を振っていない世代）の後埋めを、保持している全校へ一度ずつ行う（issue #3000）。
    /// 値は (校ID, 選手ID) の決定論 Fork＝いつ行っても同じだが、<see cref="PeekTeamFor"/>・年度替わり・成長の節目は辞書を直接引くので
    /// <see cref="GetOrBootstrap"/> の遅延検査を通らない。ここで先に済ませれば呼ばれる順で結果が変わらない。
    /// <paramref name="schoolById"/> で解決できない学校は触らない（遅延検査が残る）。
    /// </summary>
    public void BackfillMentalAll(System.Func<int, School?> schoolById)
    {
        List<AiSchoolRoster> snapshot;
        lock (_gate) snapshot = new List<AiSchoolRoster>(_rosters.Values);
        foreach (var r in snapshot)
        {
            if (r.MentalBackfillChecked || schoolById(r.SchoolId) is not { } s) continue;
            AiMentalModel.BackfillIfUnrolled(r, s, _deps);
            r.MentalBackfillChecked = true;
        }
    }

    /// <summary>全参加校をあらかじめブートストラップする（ゲーム開始時の一括生成・性能実測対象）。</summary>
    public void BootstrapAll(IEnumerable<School> schools, int yearIndex)
    {
        foreach (var s in schools) GetOrBootstrap(s, yearIndex);
    }

    /// <summary>
    /// 学校の現在ロスターから試合可能な Team を組む（展望・実戦の単一ソース）。<paramref name="aceRest"/> は
    /// エース温存判断（issue #42）の入力（既定 null＝常時エース先発＝展望・従来呼び出しと同じ挙動）。
    /// </summary>
    public Team TeamFor(School school, int yearIndex, ModernRules? modernRules = null, int? calendarYear = null,
        AceRestContext? aceRest = null)
        => AiTeamBuilder.Build(GetOrBootstrap(school, yearIndex), school, yearIndex, _deps, modernRules, calendarYear,
            aceRest);

    /// <summary>
    /// 表示用に、学校の「いま戦えば出てくるチーム」を<b>ロスターを保存せずに</b>組む（issue #737）。
    /// 生成済みならそのロスターから、未生成なら <see cref="TeamFor"/> が生成するのと同じロスターをその場で作って捨てる。
    /// 画面を開いたかどうかで世界（以後の進級・成長の対象校）が変わらないようにするための入口。
    /// </summary>
    public Team PeekTeamFor(School school, int yearIndex, ModernRules? modernRules = null, int? calendarYear = null)
    {
        AiSchoolRoster? r;
        lock (_gate) _rosters.TryGetValue(school.Id, out r);
        r ??= BootstrapFor(school, yearIndex);
        return AiTeamBuilder.Build(r, school, yearIndex, _deps, modernRules, calendarYear);
    }

    /// <summary>
    /// 夏大会後の代替わり: 生成済み全校の3年生を引退させる（秋の新チーム＝下級生のみ）。
    /// カレンダー節目（メインスレッド）でのみ呼ぶ＝背景フルシムと同時実行しない前提。
    /// </summary>
    public void RetireGraduatesAll()
    {
        List<AiSchoolRoster> snapshot;
        lock (_gate) snapshot = new List<AiSchoolRoster>(_rosters.Values);
        foreach (var r in snapshot) AiRosterCycle.RetireGraduates(r);
    }

    /// <summary>年度替わり（4月）: 渡した全校で進級・新入生加入・逆算配分成長を適用する（未生成は生成してから）。</summary>
    public void AdvanceYearAll(IEnumerable<School> schools, int newYearIndex)
    {
        foreach (var s in schools)
        {
            var r = GetOrBootstrap(s, newYearIndex - 1);
            AiRosterCycle.AdvanceOneYear(r, s, newYearIndex, _deps);
        }
    }

    /// <summary>
    /// 年度替わり（4月）: 既にブートストラップ済みの学校だけ進める（全4000校を毎年触らない）。
    /// <paramref name="schoolById"/> は成長ターゲット（進化後Strength）を引くための学校解決。
    /// カレンダー節目（メインスレッド）でのみ呼ぶ。
    /// </summary>
    public void AdvanceExistingYear(System.Func<int, School?> schoolById, int newYearIndex)
    {
        List<int> ids;
        lock (_gate) ids = new List<int>(_rosters.Keys);
        foreach (var id in ids)
        {
            var s = schoolById(id);
            if (s is null) continue;
            AiSchoolRoster r;
            lock (_gate) { if (!_rosters.TryGetValue(id, out r!)) continue; }
            AiRosterCycle.AdvanceOneYear(r, s, newYearIndex, _deps);
        }
    }

    /// <summary>
    /// 年度替わり（4月）: 既にブートストラップ済みの学校だけ進める（<see cref="AdvanceExistingYear"/> と同じ対象選定）。
    /// 代替わり（進級・新入生加入・3年引退）を適用し、ずれた分（学校の進化・新入生の先読みとの差・丸め）だけを
    /// その場で逆算配分で補正する。年間の成長は前年の夏の節目（<see cref="ApplyGrowthNodeExisting"/>）で積んだ予算を
    /// 夏・秋・冬で消費済み（issue #843 / #1058。<see cref="AiRosterCycle.BeginYear"/>）。
    /// </summary>
    public void BeginExistingYear(System.Func<int, School?> schoolById, int newYearIndex)
        => BeginExistingYear(schoolById, newYearIndex, parallel: true);

    /// <summary>
    /// <see cref="BeginExistingYear(System.Func{int, School?}, int)"/> の並列／逐次の切り替え版（issue #3151）。
    /// 学校ごとのロスターは互いの状態を読み書きしない（新入生の先読みも (校ID, 年度) の専用シード）ので、
    /// 学校ごとの処理は順序に依らず同じ結果になる。<paramref name="parallel"/>=false は突き合わせ用の参照実装。
    /// <paramref name="schoolById"/> は並列区間の前に呼び出しスレッドで順に引く（並列区間では呼ばない）。
    /// </summary>
    public void BeginExistingYear(System.Func<int, School?> schoolById, int newYearIndex, bool parallel)
    {
        var work = new List<(AiSchoolRoster Roster, School School)>();
        foreach (var r in SnapshotRosters())
            if (schoolById(r.SchoolId) is { } s) work.Add((r, s));
        ForEachSchool(work, parallel, w => AiRosterCycle.BeginYear(w.Roster, w.School, newYearIndex, _deps));
    }

    /// <summary>
    /// 年3節目（<see cref="AiGrowthNode"/>）の1つを、既にブートストラップ済みの全校に適用する
    /// （全国の未生成校は今どおり触らない＝遅延生成を崩さない。issue #843）。
    /// 夏の節目（3年引退の後）は、まず翌年度（<paramref name="yearIndex"/>+1）の夏に向けた年間予算を
    /// 学校ごとに逆算して積み直す（<see cref="AiRosterCycle.PlanNextYear"/>・issue #1058）。ターゲットを引くので
    /// <paramref name="schoolById"/> が要る（解決できない学校は積み直さず、残っている予算の消費だけ行う）。
    /// 秋・冬は積んだ予算を消費するだけ。カレンダー節目（メインスレッド）でのみ呼ぶ。
    /// </summary>
    public void ApplyGrowthNodeExisting(AiGrowthNode node, System.Func<int, School?> schoolById, int yearIndex)
        => ApplyGrowthNodeExisting(node, schoolById, yearIndex, parallel: true);

    /// <summary>
    /// <see cref="ApplyGrowthNodeExisting(AiGrowthNode, System.Func{int, School?}, int)"/> の並列／逐次の切り替え版（issue #3151）。
    /// 学校ごとの処理は互いに独立（<see cref="BeginExistingYear(System.Func{int, School?}, int, bool)"/> と同じ理由）。
    /// </summary>
    public void ApplyGrowthNodeExisting(AiGrowthNode node, System.Func<int, School?> schoolById, int yearIndex, bool parallel)
    {
        var work = new List<(AiSchoolRoster Roster, School? School)>();
        foreach (var r in SnapshotRosters())
            work.Add((r, node == AiGrowthNode.Summer ? schoolById(r.SchoolId) : null));
        ForEachSchool(work, parallel, w =>
        {
            if (w.School is { } s) AiRosterCycle.PlanNextYear(w.Roster, s, yearIndex, _deps);
            AiRosterCycle.ApplyGrowthNode(w.Roster, _deps, node);
        });
    }

    private List<AiSchoolRoster> SnapshotRosters()
    {
        lock (_gate) return new List<AiSchoolRoster>(_rosters.Values);
    }

    /// <summary>学校ごとの仕事を回す。並列でも各学校は自分のロスターだけを触る（辞書は触らない＝ロック不要）。</summary>
    private static void ForEachSchool<T>(List<T> work, bool parallel, System.Action<T> body)
    {
        if (!parallel || work.Count < 2)
        {
            foreach (var w in work) body(w);
            return;
        }
        System.Threading.Tasks.Parallel.ForEach(work, body);
    }
}
