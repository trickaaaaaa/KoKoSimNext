using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Saves;

/// <summary>
/// セーブ一覧のカードに出す概要。本体を組み立てずに見出しの流し読み（<see cref="SaveCodec.PeekHeader(System.IO.TextReader)"/>）で
/// 取り出せるよう、セーブの最上位に単純な値として書く（部員全員の能力や通算記録を読み直さないため）。
/// </summary>
/// <param name="Phase">時期の名前（「夏の大会前」「地区予選」など）。</param>
/// <param name="Overall">チーム総合の点数（0〜100）。ランクはこの点数から決まるので持たない。</param>
/// <param name="Wins">監督通算の勝ち（歴任校を通した公式戦）。</param>
/// <param name="Losses">監督通算の負け。</param>
/// <param name="SpringAppearances">センバツの出場回数（監督通算）。</param>
/// <param name="SummerAppearances">夏の甲子園の出場回数（監督通算）。</param>
public sealed record SaveSummary(
    string Phase, int Overall, int Wins, int Losses, int SpringAppearances, int SummerAppearances)
{
    /// <summary>
    /// カードの色の帯に塗るスクールカラー（表示用に変換した後の色・"#RRGGBB"）。6項目とは別のキーで書き、
    /// 無い（色を書く前のセーブ）・形が違うときは null＝画面は炭色で塗る。null でも概要そのものは有効。
    /// </summary>
    public string? Color { get; init; }
}

/// <summary>
/// セーブ1本ぶんの中身（セーブ DTO・issue #507）。純C#・<c>UnityEngine</c> 非依存（不変条件#3）。
/// 画面状態・スクリーン遷移など Unity 固有の一時状態は<b>載せない</b>。全国の学校・県は決定論再生成なので
/// 保存せず（School.cs の設計注記）、保存するのは「進行して変化した実体」だけ＝自校部員・監督メタ・施設・
/// materialize 済み全国ロスター・成績/戦績・母種シード・暦。
///
/// <para><b>大会中も試合と試合の間なら保存できる</b>（issue #565 F1。#483 論点3「大会中は不可」の撤回）。
/// 進行体の可変状態は <see cref="Tournament"/> に載る。<b>観戦中（<c>MatchProgression</c> を持つ）の
/// 中断セーブだけは対象外</b>で、これは F2 の話。</para>
///
/// <para>Shell の各 static サービスは <c>Capture()</c> でこの DTO を組み、<c>Restore()</c> で押し戻す。
/// DI が要る <see cref="Nation.Roster.NationRosters"/> は <see cref="Nation.Roster.NationRosters.FromSaved"/> で
/// 復元し、成績/戦績はサービス側の実体へ据える。</para>
/// </summary>
public sealed class SaveState
{
    /// <summary>
    /// セーブ一覧のカードに出す概要（保存した時点の値）。復元には使わない＝表示専用。
    /// これが無い古いセーブは null（一覧では「—」になる）。
    /// </summary>
    public SaveSummary? Summary { get; set; }

    /// <summary>スキーマ版（先頭・マイグレーション用）。</summary>
    public int Version { get; set; } = SaveCodec.CurrentVersion;

    // --- 乱数マスタ・暦 ---
    public ulong MasterSeed { get; set; }

    /// <summary>
    /// 母種を週次抽選・AI校の新入生へ混ぜない旧い乱数の作り方で進行しているか（issue #1228）。
    /// 母種導入前のセーブは true（それまでの展開を変えない）。新規ゲームのセーブは false。
    /// </summary>
    public bool LegacyFixedSeeds { get; set; }

    /// <summary>
    /// 保存した時点で効いていたロードの塩（issue #1855・<see cref="Match.Game.GameContext.MatchSalt"/>）。バグ報告から
    /// そのプレイを再現するための記録で、読み込みのたびに新しい塩へ引き直す。0＝まだ読み直していない。
    /// </summary>
    public ulong LoadSalt { get; set; }
    public int Week { get; set; }
    public int YearIndex { get; set; } = 1;

    // --- 自校部員（背番号・引退フラグ含む。生成順の全員） ---
    public List<DevelopingPlayer> Roster { get; set; } = new();

    /// <summary>
    /// 卒業生の名前の表（v41・issue #1414）。<see cref="Roster"/> には在籍（引退済みの3年を含む）だけが載り、
    /// 卒業生は選手データ本体を持たずここへ「ID・名前・入学/卒業年度」だけ残す。v40 以前のセーブが
    /// <see cref="Roster"/> に抱えていた卒業生（Grade&gt;3）は読み込み時にここへ移される。
    /// </summary>
    public GraduateRoll Graduates { get; set; } = new();

    /// <summary>
    /// いまの学校が新設校として始まった（歴史が無い）か（issue #1615）。true の間は卒業生が1人も出ていなければ
    /// OB が居ない＝OB 会の寄付などのイベントを出さない。転任先（もともと AI 校）は歴史があるので false。
    /// 版は上げずに足した項目＝キーが無い旧セーブは false（従来どおり OB が居る扱い）。
    /// </summary>
    public bool SchoolFoundedNew { get; set; }

    /// <summary>
    /// 自校選手の安定IDの続き番号（issue #644）。0＝未保存（この項目より前のセーブ）＝復元側がロスターと
    /// 成績ストアの最大IDから推定する（<see cref="Season.PlayerIdCounter.Resume"/>）。
    /// </summary>
    public int NextPlayerId { get; set; }

    // --- 監督メタ・施設・年契約・監督成長の二重適用ガード ---
    public Manager Manager { get; set; } = new();
    public FacilitySet Facilities { get; set; } = new();
    /// <summary>年契約の契約状態（設計書04 §1.4a）。v3 で追加。</summary>
    public ContractSet Contracts { get; set; } = ContractSet.Initial();
    public int ManagerLastGrownYear { get; set; }
    public int ManagerGrownWinsBaseline { get; set; }
    public int ManagerGrownKoshienBaseline { get; set; }
    /// <summary>
    /// 前回の年度更新時点の自校の甲子園・センバツの勝ち（大会報奨の単価を分ける・issue #1469）。
    /// null＝このキーを持たない旧セーブ（読み込み時に今の通算で採り直す＝過去の勝ちをまとめて払わない）。
    /// </summary>
    public int? ManagerGrownKoshienWinsBaseline { get; set; }
    /// <summary>今年度の教え子のプロ入りの名声（年度末の総括で上昇側に入れる・issue #1270 D1）。指名（10月）→総括（3月）の間に載る。</summary>
    public double ManagerPendingDraftFame { get; set; }
    /// <summary>
    /// 今年度の自校公式戦の番狂わせ名声デルタ（試合ごと・<see cref="Career.FameUpsetModel.MatchDelta"/> の値）。
    /// 年度末の監督成長で畳み込んで消費する。v12 で追加（2026-08-15・番狂わせ加点の実ゲーム配線）。
    /// </summary>
    public List<double> ManagerPendingUpsetDeltas { get; set; } = new();
    /// <summary>
    /// 今年度に大差負け（<see cref="Season.MatchConditionModel.IsBlowoutLoss"/>）があったか（大敗からの学びの条件・issue #1483・v51）。
    /// 年度末の総括で落とす。旧セーブは false。v66 からは「今年の抽選を済ませたか」（大敗した試合ごとには引かない・issue #3571）。
    /// </summary>
    public bool ManagerBlowoutLossThisYear { get; set; }
    /// <summary>今年度の春季大会の勝ち数（年度末の名声だけ割り引く・issue #1820・v65）。年度末の総括で 0 に戻す。旧セーブは 0。</summary>
    public int ManagerSpringWinsThisYear { get; set; }
    /// <summary>
    /// 今年度に最初に戦った強さティア S/A の学校の ID（名将との練習試合の条件・issue #1483・v51）。未対戦は -1。
    /// 年度末の総括で落とす。旧セーブは -1。
    /// </summary>
    public int ManagerPowerhouseSchoolId { get; set; } = -1;
    /// <summary>監督の1年の記録（年度の始めの値・その年のイベント・次の週に出す大敗の話。issue #3571・v66）。旧セーブは空。</summary>
    public Career.ManagerYearLog ManagerYear { get; set; } = new();
    /// <summary>
    /// 最後に練習試合を消化した絶対週（未消化は null）。週の試合数の判定を保存→読込で消さないための値。
    /// v36 で追加（issue #1114）。
    /// </summary>
    public int? PracticeLastPlayedWeek { get; set; }

    /// <summary>その週に消化した練習試合の数（issue #3662・v67）。週に1回だった頃のセーブは、消化していれば1。</summary>
    public int PracticePlayedInLastWeek { get; set; }

    // --- 全国（materialize 済みロスターのみ。学校・県は再生成） ---
    public List<AiSchoolRoster> NationRosters { get; set; } = new();

    /// <summary>
    /// 決定論で再生成した全国へ重ねる差分（v21・issue #641）。転任で AI校として残った新設校と、
    /// 監督がいま率いている生成校（全国から外す）。
    /// </summary>
    public NationOverlay NationOverlay { get; set; } = new();
    public NationTournamentStats TournamentStats { get; set; } = new();
    /// <summary>
    /// AI校の進化後 Strength/Fame（issue wire-ai-school-evolve-into-game・v13）。<b>空＝一度も年度末を跨いでいない</b>
    /// （旧セーブも空）＝生成値のまま。年度末の <see cref="Nation.AiSchoolEvolution.ApplyYear"/> 以降は全校ぶん載る。
    /// 学校・県の名前は決定論再生成で戻るので、変化する2値だけを持つ。
    /// </summary>
    public List<SchoolEvolutionState> NationSchools { get; set; } = new();
    /// <summary>今年度の校別勝数（年度末の進化で消費・v13）。校ID→勝数。空＝今年度まだ大会が無い。</summary>
    public Dictionary<int, int> NationYearWins { get; set; } = new();

    /// <summary>
    /// 今年度の甲子園王者（校ID・v15）。<c>-1</c>＝未確定／自校が優勝。校別勝数と同じ寿命
    /// （8月に決まり年度末の進化で消費する）なので同じ区画に置く。
    /// </summary>
    public int NationKoshienChampionId { get; set; } = -1;

    // --- 大会をまたぐ成績・戦績（Normal モードで保存＝進行体は持たない） ---
    public int SessionYear { get; set; } = 1;
    public PlayerStatStore Stats { get; set; } = new();
    public SchoolRecordBook Records { get; set; } = new();

    // --- 新チーム発足待ち ---
    public bool NewTeamPending { get; set; }
    public List<string> NewTeamRetiredNames { get; set; } = new();
    /// <summary>
    /// 主将指名の次の「新チームの背番号決定」待ちか（issue #954・v33）。確定するまで週を進められない。
    /// </summary>
    public bool UniformNumberPending { get; set; }
    /// <summary>
    /// 新チームを発足させた年度（YearIndex。0＝今年度はまだ）（issue #954・v33）。夏の敗退直後に発足させた年は
    /// 第18週の固定フックを安全網として素通りさせる（二度目の引退・主将の選び直しをしない）判定に使う。
    /// </summary>
    public int NewTeamStartedYear { get; set; }

    // --- 監督オファー待ち（設計書04 §1.3・転任システム。v18 で追加） ---
    /// <summary>年度末の転任判定の結果、プレイヤーの選択待ちか。</summary>
    public bool ManagerTransferPending { get; set; }
    /// <summary>選ぶ画面の前の校長との会話を出したか（issue #3630）。前の版のセーブには無い＝まだ（読んだら1回だけ会話を出す）。</summary>
    public bool ManagerTransferTalked { get; set; }
    /// <summary><see cref="TransferEventKind"/> の int 値。Pending=false のときは無効。</summary>
    public int ManagerTransferKind { get; set; }
    /// <summary>提示中の移籍先候補（残留可否は <see cref="ManagerTransferKind"/> から導く）。</summary>
    public List<TransferCandidate> ManagerTransferCandidates { get; set; } = new();

    // --- 自校チームカラー上書き（null＝校IDからの自動割り当て） ---
    public TeamColors? TeamColorOverride { get; set; }

    /// <summary>
    /// 自校でない学校の配色（校ID→配色。v38・issue #1261）。配色は学校に付いて回る＝転任で去った学校の配色は
    /// ここに残り、<see cref="TeamColorOverride"/> は今の自校の配色だけを指す。
    /// </summary>
    public Dictionary<int, TeamColors> SchoolColorOverrides { get; set; } = new();

    // --- 自校の同定（新設校スタート・issue #585。v4 で追加） ---
    /// <summary>自校の校名（「高校」を含まない幹の部分）。旧セーブは "桜丘" で補う。</summary>
    public string SchoolName { get; set; } = "桜丘";
    /// <summary>本拠県（Prefecture.Id ＝ JIS順0基点）。旧セーブは13＝神奈川で補う。</summary>
    public int PrefectureId { get; set; } = 13;
    /// <summary>県内地区（0基点。地区を持たない県・旧セーブは null）。</summary>
    public int? DistrictId { get; set; }

    // --- 入部予定者（3月確定→4月仮入部・issue #587。v5 で追加） ---
    /// <summary>
    /// 入部予定者の学年1つぶん。<b>null＝まだ一度も3月を跨いでいない</b>（旧セーブ・初年度の途中）。
    /// 4月に合流すると選手の実体は落ちて見立てだけが残る（<see cref="IncomingClass.Joined"/>）。
    /// </summary>
    public IncomingClass? Incoming { get; set; }

    /// <summary>
    /// 転任した年だけ、次の4月の年度替わり（新入生・克服の抽選）の乱数列を旧校と分ける塩と、それが効く年度（YearIndex・issue #2542）。
    /// 3月の確定週以降に転任してから4月の年度替わりまでの間だけ値を持つ。載せないと、転任後にロードを挟んだときと挟まないときで
    /// 4月の結果が変わる。版は上げずに足した項目＝キーが無い旧セーブは 0/0＝塩なし。
    /// </summary>
    public int TransferSaltYear { get; set; }
    public ulong TransferSalt { get; set; }

    // --- スカウト（年契約「スカウト網」の段で解禁・issue #867。v26 で追加。旧 Recruiting(v6) を置き換え） ---
    /// <summary>
    /// 候補リストと訪問の状態。<b>null＝スカウト網が未契約／まだ秋を跨いでいない</b>（旧セーブも null）。
    /// 3月の判定で使い切り、次の秋に新しいリストで上書きされる。
    /// </summary>
    public ScoutingState? Scouting { get; set; }

    /// <summary>
    /// 探す分野の選択（issue #867）。次のスカウト候補リスト生成（<see cref="SeasonCalendar.RecruitListWeek"/>）
    /// に使われる値で、生成されるまでは何度でも変えられる。既定はおまかせ（旧セーブも同様）。
    /// </summary>
    public ScoutField ScoutFieldSelection { get; set; } = ScoutField.Omakase;

    // --- 試合ごとの乱数ストリームの連番（issue #1249。キーが無い＝0 で読めるので版は上げない） ---
    /// <summary>試合後の怪我判定を何試合ぶん引いたか。ロード後も続きから＝同じセーブから同じ結果になる。</summary>
    public int MatchInjurySeq { get; set; }

    /// <summary>大舞台イベントの判定を何試合ぶん引いたか。</summary>
    public int BigStageSeq { get; set; }

    // --- 教え子名鑑（過年度のドラフト指名確定・issue #586。v7 で追加） ---
    /// <summary>
    /// 監督キャリアに紐づく指名実績の台帳（設計書20 §6）。空＝一度も指名が出ていない
    /// （旧セーブは Unity側でドラフトが走っていなかったので必ず空）。
    /// </summary>
    public DraftHistory Draft { get; set; } = new();

    /// <summary>
    /// 指名を確定した最後の年度（1始まり・0＝まだ・issue #1731）。大会中の日送りでも指名が確定する＝大会の途中でセーブして
    /// 読み込んだとき、同じ年度の指名を二度確定しない（教え子名鑑・祝い金・場面の二重）ための印。キーを持たない旧セーブは0。
    /// </summary>
    public int DraftNominatedYearIndex { get; set; }

    // --- 歴代大会結果（年度別の到達ラウンドと優勝校・issue #600。v8 で追加） ---
    /// <summary>
    /// 自校の歴代大会結果（設計書06 §3.9）。空＝まだ大会を1つも終えていない
    /// （旧セーブは年度別の記録を持っていなかったので必ず空＝過去ぶんは復元できない）。
    /// </summary>
    public TournamentHistory TournamentHistory { get; set; } = new();

    // --- 自校の公式戦の戦績（1試合ごとの記録・issue #1413。v40 で追加） ---
    /// <summary>
    /// 自校の公式戦の戦績（<see cref="MatchRecordBook"/>）。全部残す。空＝旧セーブ（試合の中身は捨てていた
    /// ので過去ぶんは復元できない）か、まだ公式戦をしていない。
    /// </summary>
    public MatchRecordBook MatchRecords { get; set; } = new();

    // --- 注目試合の再生データ（issue #1580。v53 で追加） ---
    /// <summary>
    /// 注目試合（自校の全試合＋自県の上位ティア校＋甲子園）を同じエンジンで解き直すための入力
    /// （<see cref="MatchReplayBook"/>）。再生した中身は持たない。残す期間は <see cref="MatchReplayPolicy"/> による（自校の公式戦＝全履歴・自校の練習試合＝今年度だけ・他校＝直近2年・版違いは捨てる）。
    /// 空＝旧セーブか、まだ記録した試合がない。
    /// </summary>
    public MatchReplayBook MatchReplays { get; set; } = new();

    // --- 自校の試合の1球・1打席・1打球の記録（設計書24・issue #1912。v57 で追加） ---
    /// <summary>自校の全試合（公式戦と練習試合）の記録。全部残す。空＝旧セーブか、まだ試合をしていない。</summary>
    public Analytics.Events.AnalyticsEventStore Analytics { get; set; } = new();

    /// <summary>成績から見える特徴の会話を話した記録（issue #3672・古い順）。同じ年度に同じ話をくり返さないために残す。空＝旧セーブか、まだ話していない。</summary>
    public List<TraitTalkRecord> TraitTalks { get; set; } = new();

    // --- 週次イベントの発火状態（issue #609。v9 で追加） ---
    /// <summary>
    /// クールダウンと年次フラグ（設計書03 §5）。<b>null＝旧セーブ</b>（イベントが週送りに繋がる前の進行）。
    /// 載せないとロードでクールダウンが全部明けて、直前に見たイベントが即もう一度出る。
    /// </summary>
    public EventSchedulerSaveState? Events { get; set; }

    // --- チュートリアルの進み具合（issue #1496。v42 で追加） ---
    /// <summary>
    /// 見た説明の場面と「もう説明はいらない」（<see cref="TutorialProgress"/>）。v41 以前のセーブは
    /// 読み込み時に「全部見た扱い」で埋まる（<see cref="SaveCodec"/> の Migrate）。
    /// </summary>
    public TutorialProgress Tutorial { get; set; } = TutorialProgress.Fresh();

    // --- 期間つきの練習効率補正（issue #615。v10 で追加） ---
    /// <summary>
    /// イベントが作った「N週だけ効率が上がる」の残り（設計書03 §5）。空＝補正なし。
    /// 載せないと、強化指定を受けた直後にロードすると効果が消える。
    /// </summary>
    public List<TrainingBoostSaveState> TrainingBoosts { get; set; } = new();

    /// <summary>練習の週テンプレート（issue #2583）。保存した順。旧セーブ（キー欠損）は空で読む＝版上げ不要。</summary>
    public List<TrainingTemplate> TrainingTemplates { get; set; } = new();

    /// <summary>
    /// 大会モードの進行（issue #565 F1）。<b>null＝通常モードのセーブ</b>（v1 のセーブは常に null）。
    /// 大会に入っていても保存できるのは<b>試合と試合の間</b>だけで、観戦中の中断は F2。
    /// </summary>
    public TournamentSaveState? Tournament { get; set; }

    /// <summary>
    /// <b>自校が出場していない</b>夏の甲子園の進行（v15・設計書05 §1.1a）。null＝開催中でない
    /// （＝自校が出場している年は <see cref="Tournament"/> 側に載る／甲子園が終わった後も null）。
    ///
    /// <para>自校が県予選で敗退した年も甲子園は開催され、大会展望とトーナメント表を閲覧できる。
    /// プレイヤーは通常モードのまま週を進め、その経過日ぶんだけブラケットが消化される
    /// ＝進行体をセーブへ載せないと、ロード後に優勝校が永久に決まらない。</para>
    /// </summary>
    public TournamentSaveState? Koshien { get; set; }

    /// <summary>
    /// 観るだけのセンバツ（自校が選ばれていない年・v16）。<see cref="Koshien"/> と同じ理由でセーブに載せる。
    /// </summary>
    public TournamentSaveState? Senbatsu { get; set; }

    /// <summary>
    /// 選考発表を待つセンバツ32校の校ID（v16）。神宮大会が終わった時点で確定済みだが、実際の大会モードへの
    /// 遷移は選考発表週（<see cref="SeasonCalendar.SenbatsuAnnounceWeek"/>）から＝その間セーブ/ロードを挟んでも
    /// 選考結果が失われないよう保存する。空＝未確定 or 発表済み。
    /// </summary>
    public List<int> PendingSenbatsuFieldIds { get; set; } = new();

    /// <summary>選考発表時点の神宮枠地区（表示用・v16）。空文字＝該当なし。</summary>
    public string PendingSenbatsuJinguRegion { get; set; } = "";

    /// <summary>自校が21世紀枠で選ばれたか（issue #1866）。旧セーブは既定false（一般選考扱い）。</summary>
    public bool PendingSenbatsuManagerIsCentury { get; set; }

    /// <summary>
    /// 直近のセンバツで21世紀枠で選ばれた校の校ID（issue #1937・大会展望とパンフレットの「21世紀枠」の印）。
    /// 選考（神宮大会の後）で書き、次の年の選考まで持つ＝選考発表から大会が終わるまで印を出せる。
    /// 版は上げず追加（旧セーブは空＝印なしとして読める）。
    /// </summary>
    public List<int> SenbatsuCenturyIds { get; set; } = new();

    /// <summary>
    /// 直近のセンバツの出場校が、秋の大会で何番目だったか（issue #3428・大会展望の「九州大会優勝」）。選考で書き、次の年の選考まで持つ
    /// （元になる地区大会の順位は、選考発表で消える）。版は上げず追加（旧セーブは空＝結果を出さない）。
    /// </summary>
    public List<Nation.Tournaments.SchoolPlacing> SenbatsuPlacings { get; set; } = new();

    /// <summary>
    /// 選考発表済み・開幕週待ちのセンバツ32校の校ID（issue #1864）。選考発表週は読み上げるだけで通常モードへ戻り、
    /// 開幕日（<c>senbatsu_open_month/day</c>＝既定3月19日）が入る暦週になるまでここへ控える。
    /// 空＝控えなし（未発表 or 開幕済み）。版は上げず追加（旧セーブは空＝「控えなし」として読める）。
    /// </summary>
    public List<int> PendingSenbatsuOpeningFieldIds { get; set; } = new();

    /// <summary>控えているセンバツの大会名（表示用・issue #1864）。発表時点で確定した文言を開幕時にも使う。</summary>
    public string PendingSenbatsuOpeningTitle { get; set; } = "";

    /// <summary>控えているセンバツの発表時点の年度（issue #1864）。開幕時の乱数シード・暦年決定にそのまま使う。</summary>
    public int PendingSenbatsuOpeningYearIndex { get; set; }

    /// <summary>
    /// 開幕週待ちの地区大会の出場校の校ID（issue #1847・v56）。秋季県大会の後始末で出場校・シード（年度から
    /// 機械的に導く乱数の種）は確定済みだが、開幕日（<c>regional_open_month/day</c>＝既定10月18日）までの
    /// 間隔が1週以上空くときは通常モードへ戻り、開幕日が入る暦週になるまでここへ控える
    /// （<see cref="KokoSim.Engine.Season.TournamentDate.GapWeeksBeforeOpening"/>）。空＝控えなし（未確定 or 開幕済み）。
    /// </summary>
    public List<int> PendingRegionalOpeningFieldIds { get; set; } = new();

    /// <summary>控えている地区大会の大会名（表示用・issue #1847）。確定時点の文言を開幕時にも使う。</summary>
    public string PendingRegionalOpeningTitle { get; set; } = "";

    /// <summary>控えている地区大会の確定時点の年度（issue #1847）。開幕時の乱数シード・暦年決定にそのまま使う。</summary>
    public int PendingRegionalOpeningYearIndex { get; set; }

    /// <summary>
    /// 開幕週待ちの明治神宮大会の出場校の校ID（issue #1847・v56）。<see cref="PendingRegionalOpeningFieldIds"/> と同型
    /// （開幕日＝既定11月15日）。地区大会の後始末で出場校・シードは確定済み。空＝控えなし。
    /// </summary>
    public List<int> PendingJinguOpeningFieldIds { get; set; } = new();

    /// <summary>控えている明治神宮大会の大会名（表示用・issue #1847）。</summary>
    public string PendingJinguOpeningTitle { get; set; } = "";

    /// <summary>控えている明治神宮大会の確定時点の年度（issue #1847）。</summary>
    public int PendingJinguOpeningYearIndex { get; set; }

    /// <summary>
    /// 控えている明治神宮大会の、確定時点の自地区の順位付き出場校ID（先頭が地区王者・issue #1847・v56）。
    /// 地区王者が自校でない年のセンバツ選考が使う（<see cref="PendingJinguOpeningFieldIds"/> とは別物）。
    /// </summary>
    public List<int> PendingJinguOpeningMyRegionPlacementIds { get; set; } = new();

    /// <summary>
    /// 開幕週待ちの春季地区大会の出場校の校ID（issue #2300）。<see cref="PendingRegionalOpeningFieldIds"/> の春版
    /// （春季県大会の後始末で確定・開幕日＝既定5月17日の入る暦週まで控える）。空＝控えなし。
    /// 版数は上げない：読み込みは Has 分岐で、項目が無い旧セーブは「控えなし」と同じに読む。
    /// </summary>
    public List<int> PendingSpringRegionalOpeningFieldIds { get; set; } = new();

    /// <summary>控えている春季地区大会の大会名（表示用・issue #2300）。</summary>
    public string PendingSpringRegionalOpeningTitle { get; set; } = "";

    /// <summary>控えている春季地区大会の確定時点の年度（issue #2300）。</summary>
    public int PendingSpringRegionalOpeningYearIndex { get; set; }

    // --- 大会連鎖の中継値（v19。夏: 県大会→甲子園／秋: 県大会→地区大会→明治神宮→センバツ選考） ---
    //
    // 連鎖の後段は必ずこれらを読む（例: MyRegionPlacementIds が null だとセンバツ選考が丸ごと飛ぶ）。
    // 「大会中は保存できない」前提で一時値として持っていたが、issue #565 F1 で試合と試合の間の保存が
    // 解禁された時点でその前提は崩れていた＝地区大会・明治神宮の最中にロードすると連鎖が切れる
    // （issue autumn-chain-placements-not-saved）。順位は数百バイトなので素直に載せる。

    /// <summary>直近に終わった夏の県大会の優勝校ID（＝自県の甲子園代表）。null＝未確定。</summary>
    public int? LastPrefChampionId { get; set; }

    /// <summary>直近に終わった秋季地区予選の優勝校ID（＝秋季県大会の自地区代表）。null＝未確定、
    /// または自校の県が地区予選を持たない（そのときは秋季県大会が直接始まる）。</summary>
    public int? LastDistrictChampionId { get; set; }

    /// <summary>直近に終わった秋季地区予選の県大会進出校ID（順位順。上位 advance_per_group 校・v22・issue #688）。
    /// 空＝未確定、または旧セーブ（その場合は <see cref="LastDistrictChampionId"/> 1校だけが進出校）。</summary>
    public List<int> LastDistrictQualifierIds { get; set; } = new();

    /// <summary>直近に終わった秋季県大会の順位付き出場校ID（＝地区大会の出場枠判定の材料）。空＝未確定。</summary>
    public List<int> LastAutumnPlacementIds { get; set; } = new();

    /// <summary>直近に終わった夏の県大会の順位付き出場校ID（秋季地区予選のブロック分けのシード分散・v23・issue #772）。空＝未確定。</summary>
    public List<int> LastSummerPlacementIds { get; set; } = new();

    /// <summary>直近に自校が戦い終えた春季県大会の順位付き出場校ID（優勝校が先頭・春季地区大会の出場枠判定の材料・
    /// issue #1814・v63）。空＝未確定（春季大会を行わなかった・まだ決まっていない）。</summary>
    public List<int> LastSpringPlacementIds { get; set; } = new();

    /// <summary>夏の県大会のシードに使う春季県大会の順位（校ID→順位・0＝優勝・issue #1816・v63）と、
    /// その年度（<see cref="YearIndex"/> と同じ基準の年度インデックス）。年度が今年度と違えば無効
    /// （読み込み側が <see cref="SpringSeedRanksYear"/> を見て判断する）。空＝未確定。</summary>
    public Dictionary<int, int> SpringSeedRanks { get; set; } = new();

    /// <inheritdoc cref="SpringSeedRanks"/>
    public int SpringSeedRanksYear { get; set; }

    /// <summary>直近に終わった地区大会の優勝校ID（＝明治神宮大会の自地区代表）。null＝未確定。</summary>
    public int? LastRegionalChampionId { get; set; }

    /// <summary>直近に終わった地区大会の順位付き出場校ID（＝センバツ選考の自地区ぶんの材料）。空＝未確定。</summary>
    public List<int> LastRegionalPlacementIds { get; set; } = new();

    /// <summary>秋季県大会／地区大会で各校が負けた試合の点差（校ID→点差・v56・issue #1847）。センバツ選考の比較枠が読む。
    /// 県大会〜神宮大会の間に通常プレイの週が入りロードを挟めるようになったので、読み直しで選考が変わらないよう載せる。空＝無し。</summary>
    public Dictionary<int, int> LastAutumnLossMargins { get; set; } = new();

    /// <inheritdoc cref="LastAutumnLossMargins"/>
    public Dictionary<int, int> LastRegionalLossMargins { get; set; } = new();

    /// <summary>自校が出ず同期で解いた秋季県大会／地区大会の全カード（v56・issue #1847）。センバツ出場校の地区大会成績の
    /// 打ち直しが読む。空＝自校が対話で戦った（または未消化）。</summary>
    public List<BracketMatch> LastAutumnMatches { get; set; } = new();

    /// <inheritdoc cref="LastAutumnMatches"/>
    public List<BracketMatch> LastRegionalMatches { get; set; } = new();

    /// <summary>直近に終わった明治神宮大会の優勝校ID（＝センバツ選考の神宮枠）。null＝未確定。</summary>
    public int? LastJinguChampionId { get; set; }

    /// <summary>
    /// 前の試合で確定したスタメンの記憶（issue lineup-carry-over-previous-game・v14）。スタメン設定画面の既定に使う。
    /// 選手IDで持つ純データ。<b>null＝まだ一度も確定していない</b>（v13 以前のセーブは常に null＝自動シード）。
    /// </summary>
    public LineupMemory? LastLineup { get; set; }

    /// <summary>練習試合のBチームで前に確定したスタメン（issue #3662・v67）。null＝まだ一度も確定していない。</summary>
    public LineupMemory? LastPracticeBLineup { get; set; }

    /// <summary>
    /// 自校のチームの勢い段階（issue #863・v24）。大会の進行状態として持つ＝大会中に保存→再開しても
    /// 消えない。大会の敗退・大会の終了で0に戻す（<see cref="Match.Game.MomentumModel"/>）。
    /// 旧セーブは勢いという概念が存在しえない＝既定0で補う。
    /// </summary>
    public int MomentumLevel { get; set; }
    /// <summary>次の公式戦1試合だけ自校側のプレッシャー指数に足す点（マスコミ取材・issue #1467）。</summary>
    public int PendingMatchPressure { get; set; }

    /// <summary>
    /// 自校のバッテリーの積み重ね（設計書23 §2.3・issue #933・v28）。投手ID×捕手IDの組ごとの一緒に守ったイニング数。
    /// 旧セーブは記録が無い＝空（全組0イニングから）で補う。
    /// </summary>
    public List<Season.BatteryInningsEntry> BatteryInnings { get; set; } = new();

    /// <summary>
    /// 自校の結束の出来事による上下 ΔU（設計書23 §3.3・issue #934・v29）。合宿・選手間イベントで動き週ごとに0へ戻る。
    /// 旧セーブは結束という値が存在しえない＝0で補う。
    /// </summary>
    public double CohesionDelta { get; set; }

    /// <summary>
    /// 今年度の夏／冬の合宿を見送ったか（issue #1482・v49）。年度末の総括で費用を引いたあと落とす。
    /// 旧セーブは合宿が自動だった＝どちらも行う（false）で補う。
    /// </summary>
    public bool SummerCampSkipped { get; set; }
    public bool WinterCampSkipped { get; set; }

    /// <summary>
    /// 会話で見せて決まった今年度の合宿費[万円]（issue #2294）。0＝まだ決まっていない（年度末の総括の時点の式で引く）。
    /// 版数は上げない：項目が無い旧セーブは 0＝未決定で読む。
    /// </summary>
    public double SummerCampCostFixed { get; set; }
    public double WinterCampCostFixed { get; set; }

    /// <summary>
    /// 春季大会を辞退した年度（YearIndex・issue #1813）。0＝辞退していない。キーが無い旧セーブも0で補う。
    /// この項目自体は版数を上げずに追加された（旧セーブで欠けても「辞退していない」で正しい）。
    /// セーブの版は春季大会⑦（issue #1818・v63）で <see cref="LastSpringPlacementIds"/>／<see cref="SpringSeedRanks"/>
    /// とまとめて上がった。
    /// </summary>
    public int SpringDeclinedYear { get; set; }

    /// <summary>
    /// 春季地区予選を免除されて春季県大会から出る学校ID（前年秋の県大会の上位・自校は -1・issue #1819）と、使う年度（YearIndex）。
    /// 版数を上げずに追加（キーが無い旧セーブは空/0＝免除なし。秋をまたいで次の春に効くだけの値）。
    /// </summary>
    public List<int> SpringExemptIds { get; set; } = new();
    public int SpringExemptYear { get; set; }

    /// <summary>
    /// 退任済みの赴任履歴（issue #980・v32）。<see cref="ManagerPostingHistory.Closed"/>。
    /// 旧セーブは転任が一度も記録されていない＝空で補う。
    /// </summary>
    public List<ManagerPosting> ManagerPostings { get; set; } = new();

    /// <summary>
    /// 今の赴任の就任年度（<see cref="ManagerPostingHistory.CurrentStartYearIndex"/>・issue #980・v32）。
    /// 旧セーブは <c>Manager.YearsAtSchool</c> と暦から推定して補う
    /// （<see cref="ManagerPostingYears.EstimateCurrentStartYearIndex"/>）。
    /// </summary>
    public int ManagerPostingStartYearIndex { get; set; } = 1;

    /// <summary>
    /// 今の赴任が始まった時点の自校通算戦績（<see cref="ManagerPostingHistory"/> の基準値、issue #980・v32）。
    /// 旧セーブは転任という区切りが存在しえない＝0（＝通算そのものが今の赴任ぶん）で補う。
    /// </summary>
    public int ManagerPostingBaselineWins { get; set; }
    public int ManagerPostingBaselineLosses { get; set; }
    public int ManagerPostingBaselineSummerAppearances { get; set; }
    public int ManagerPostingBaselineSpringAppearances { get; set; }
}
