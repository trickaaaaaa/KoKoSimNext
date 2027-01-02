using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>試合中のチーム可変状態（打順位置・現投手・疲労・得点）。</summary>
public sealed partial class TeamState
{
    private readonly Team _team;
    private int _battingIndex;

    /// <summary>この試合のベンチ入りの人数（<see cref="Team.BenchEntry"/>。試合中の交代では変わらない）。表示専用（issue #1176）。</summary>
    public int BenchEntryCount => _team.BenchEntry.Count;

    // ===== 可変ラインナップ（設計書09 §6, 選手交代）。無交代なら初期＝_team.BattingOrder と一致。 =====
    private readonly Player[] _lineup;          // 打順9スロットの現在の選手
    // 控え（打順外の全員）。継投・代打・代走・守備交代の共通の供給元＝投手控えと野手控えに分けない
    // （issue #381。二分は「投手か否か」という属性を前提にした構造で #366 と衝突する）。
    // 並びは背番号順＝プレイヤーが決めた優先度（issue #270）。使った選手はここから抜く。
    private readonly List<Player> _reserves;
    private readonly HashSet<Player> _retired = new(); // 退場者（高校野球=リエントリー禁止で再出場不可）
    private readonly List<Player> _retiredOrder = new(); // 退場者の退いた順（伝令役の候補の並びを決定論にする）
    private IReadOnlyList<MatchInjuryEvent> _matchInjuries = Array.Empty<MatchInjuryEvent>();
    // ボックススコアの出場表記用（観測専用＝試合結果・乱数に触れない）。途中出場の入り方・入った打順枠・誰の代わりか、
    // 守備に就いた位置の並び（順番どおり・直前と同じ位置は足さない）。守備位置は「実際に守った位置」だけを持ち、選手本来の適性は使わない。
    private readonly List<Player> _entrants = new();
    private readonly Dictionary<Player, (BoxEntry Kind, int Slot, string ForName)> _entry = new();
    private readonly Dictionary<Player, List<FieldPosition>> _positionTrail = new();
    // 途中出場の記録を持たない選手（救援投手など）が最初に打席に立った打順枠。表の並び位置に使う。
    private readonly Dictionary<Player, int> _batSlot = new();
    private bool _usesDh;
    private int _dhSlot;
    private int _pitcherSlot;
    private readonly Player _starter;           // 先発投手。ボックススコアの基準。
    // 大谷ルール（公認野球規則5.11(b)・issue #2330）: 先発投手が DH の打順にも入っている。投手を降りても DH として残り（再登板は不可）、
    // DH を退いても投手は続ける（打席には戻れない）。一度退いた役には戻れない。
    // 「まだ投げている／まだ DH にいる」は印で持たず、いまの投手・DH 枠の選手から毎回導出する（issue #2361）。
    private readonly bool _twoWay;

    /// <param name="abilityDelta">能力の物差しの下げ幅（issue #1080・試合の係数束の Δ）。主将の統率力・結束が精神力を
    /// 今の物差しで読むのに使う。既定は <see cref="AbilityScale.Delta"/>。</param>
    public TeamState(Team team, int abilityDelta = AbilityScale.Delta)
    {
        _abilityDelta = abilityDelta;
        _team = team;
        _lineup = team.BattingOrder.ToArray();
        _reserves = new List<Player>(team.Reserves);
        _usesDh = team.UsesDh;
        _dhSlot = team.DhSlot;
        _pitcherSlot = team.PitcherSlot;
        // DH制（設計書09 §6）: 投手は打順外＝StartingPitcher から供給。
        var starter = team.UsesDh
            ? team.StartingPitcher ?? throw new ArgumentException("DH制では StartingPitcher が必須です。", nameof(team))
            : team.BattingOrder[team.PitcherSlot];
        // 「投」枠に誰を置いても、その選手自身の投手能力で投げる（#93 / #381）。全選手が
        // PitcherAttributes を持つので、先発が普段マウンドに立たない選手でも実体化は要らない。
        CurrentPitcher = _starter = starter;
        _twoWay = _usesDh && _lineup[_dhSlot] == starter;
        PitchesThrown = 0;
        Runs = 0;
        // スタメンの並びは開始時の位置から（DHは「指」から）。
        for (var i = 0; i < 9; i++)
        {
            // 投手兼DH（大谷ルール）の成績表の守備位置は「投・指」（途中で守備に就いた選手と同じ並べ方・issue #2361）。
            if (_twoWay && i == _dhSlot) NotePosition(_lineup[i], FieldPosition.Pitcher);
            NotePosition(_lineup[i], _usesDh && i == _dhSlot ? FieldPosition.DesignatedHitter : _lineup[i].Position);
        }
    }

    private readonly List<int> _inningRuns = new();

    public string Name => _team.Name;
    public Player CurrentPitcher { get; private set; }

    /// <summary>いまマウンドにいるのが先発投手か（救援に替わっていれば false）。</summary>
    public bool CurrentPitcherIsStarter => KeyOf(CurrentPitcher).Equals(KeyOf(_starter));

    /// <summary>
    /// 捕手（盗塁刺しの送球主体）。DH枠は守備に就かないので引かない（控えから繰り上げたDHは控え時の守備位置を残す）。
    /// 捕手が打順にいなければ守備に就いている先頭の選手で代用。
    /// </summary>
    public Player Catcher => FielderAt(FieldPosition.Catcher)
                             ?? _lineup[Enumerable.Range(0, 9).First(i => !IsDhSlot(i))];

    private bool IsDhSlot(int slot) => _usesDh && slot == _dhSlot;

    /// <summary>大谷ルール（先発投手が DH を兼ねる・公認野球規則5.11(b)）で始まった試合か（issue #2330）。</summary>
    public bool IsTwoWay => _twoWay;

    /// <summary>大谷ルールの制限が掛かっているか＝大谷ルールで始まり、DH がまだ生きている（DH が消えたら通常の規則）。</summary>
    private bool TwoWayLive => _twoWay && _usesDh;

    /// <summary>大谷ルールの選手（先発投手）がまだマウンドにいるか。</summary>
    public bool TwoWayStillPitching => TwoWayLive && IsTwoWayPlayer(CurrentPitcher);

    /// <summary>大谷ルールの選手がまだ DH として打順にいるか。</summary>
    public bool TwoWayStillBatting => TwoWayLive && IsTwoWayPlayer(_lineup[_dhSlot]);

    /// <summary>
    /// 大谷ルールの試合で、その交代を今受け付けない理由（受け付けるなら <see cref="TwoWayRefusal.None"/>・issue #2361）。
    /// engine の各交代（<see cref="ReleaseDh"/>・<see cref="PromoteDhToMound"/>・<see cref="RelieveWith"/>・
    /// <see cref="ConvertPitcherAndRelieve"/>）の門と、画面の無効表示・理由が読む「できるか」の単一ソース。
    /// </summary>
    public TwoWayRefusal TwoWayRefusalFor(TwoWayOp op)
    {
        if (!TwoWayLive) return TwoWayRefusal.None;
        var pitching = TwoWayStillPitching;
        var batting = TwoWayStillBatting;
        switch (op)
        {
            case TwoWayOp.ConvertPitcher:
                return pitching ? TwoWayRefusal.PitcherCannotField : TwoWayRefusal.None;
            case TwoWayOp.DhToField:
            case TwoWayOp.DhWithdraw:
                return pitching ? TwoWayRefusal.DhFixedWhilePitching : TwoWayRefusal.None;
            case TwoWayOp.DhToMound:
                return batting ? TwoWayRefusal.CannotPitchAgain : TwoWayRefusal.None;
            case TwoWayOp.DhToMoundPitcherStays:
                return batting ? TwoWayRefusal.CannotPitchAgain
                    : pitching ? TwoWayRefusal.PitcherCannotBat : TwoWayRefusal.None;
            case TwoWayOp.PromoteFielder:
            case TwoWayOp.PromoteFielderPitcherStays:
                return pitching || batting ? TwoWayRefusal.FielderCannotPitch : TwoWayRefusal.None;
            default:
                return TwoWayRefusal.None;
        }
    }

    /// <summary>
    /// 大谷ルールの先発で、すでにマウンドを降りた選手か（DH の生死とは別に見る・issue #2956）。
    /// 降りた先発は DH として残ることも、DH 解除で守備に就くこともできるが、投手へは戻れない（規則5.11(b)）。
    /// </summary>
    public bool IsBarredFromMound(Player p) => _twoWay && IsTwoWayPlayer(p) && !IsTwoWayPlayer(CurrentPitcher);

    /// <summary>この選手を投手に指名するのを大谷ルールが断る理由（受け付けるなら None・画面の理由表示用・issue #2956）。</summary>
    public TwoWayRefusal TwoWayRefusalForPitching(Player p)
        => IsBarredFromMound(p) ? TwoWayRefusal.CannotPitchAgain : TwoWayRefusal.None;

    private bool IsTwoWayPlayer(Player p) => _twoWay && KeyOf(p).Equals(KeyOf(_starter));

    /// <summary>守備位置 <paramref name="pos"/> に就いている打順内の選手（DH枠は除く）。投手は呼び出し側で扱う。</summary>
    private Player? FielderAt(FieldPosition pos)
    {
        for (var i = 0; i < 9; i++)
        {
            if (IsDhSlot(i)) continue;
            if (_lineup[i].Position == pos) return _lineup[i];
        }
        return null;
    }

    /// <summary>
    /// いまのバッテリー（<paramref name="pitcher"/>×<see cref="Catcher"/>）の相性 K（設計書23 §2.4）。乱数不使用。
    /// 自校（<see cref="Team.BatteryInnings"/> あり）は記録のイニング数、無ければ同じ学校の年数で近似する。
    /// </summary>
    public double BatteryK(Player pitcher, BatteryChemistryCoefficients c)
    {
        var catcher = Catcher;
        double? innings = null;
        if (_team.BatteryInnings is { } ledger)
        {
            innings = pitcher.SourceId is int pid && catcher.SourceId is int cid
                      && ledger.TryGetValue((pid, cid), out var v) ? v : 0.0;
        }
        return BatteryChemistry.For(pitcher, catcher, innings, c);
    }

    // 結束（設計書23 §3）。顔ぶれは試合開始時の打順＋控え（＝ベンチ入り）で決め、試合中は変えない。
    private readonly int _abilityDelta;
    private double? _cohesion;
    private CohesionCoefficients? _cohesionCoeff;

    /// <summary>
    /// このチームの結束 U（0〜100）＝顔ぶれの土台 U0（打順＋控え＋DHの先発投手・主将）＋ΔU（<see cref="Team.CohesionDelta"/>）。
    /// 係数ごとに一度だけ計算する（乱数不使用）。
    /// </summary>
    public double CohesionValue(CohesionCoefficients c)
    {
        if (_cohesion is { } u && ReferenceEquals(_cohesionCoeff, c)) return u;
        var value = Cohesion.ForTeam(_team, c, _abilityDelta);
        _cohesion = value;
        _cohesionCoeff = c;
        return value;
    }

    // バッテリーごとの守備アウト数（設計書23 §2.3。自校の積み重ねの記録の材料）。ID を持つ選手だけ数える。
    private readonly Dictionary<(int PitcherId, int CatcherId), int> _batteryOuts = new();

    /// <summary>打席で取ったアウトを、いまのバッテリーに付ける（観測のみ＝結果・乱数順に影響しない）。</summary>
    public void NoteBatteryOuts(Player pitcher, int outs)
    {
        if (outs == 0 || pitcher.SourceId is not int pid || Catcher.SourceId is not int cid) return;
        if (ReferenceEquals(pitcher, Catcher)) return;
        _batteryOuts.TryGetValue((pid, cid), out var n);
        // 負＝盗塁死の巻き戻し（issue #2515）。0 になった組は出力から落とす。
        if (n + outs <= 0) _batteryOuts.Remove((pid, cid));
        else _batteryOuts[(pid, cid)] = n + outs;
    }

    /// <summary>バッテリーごとの守備アウト数（投手ID→捕手IDの昇順＝決定論）。</summary>
    public IReadOnlyList<BatteryOutsLine> BuildBatteryOutsLines()
        => _batteryOuts.OrderBy(kv => kv.Key.PitcherId).ThenBy(kv => kv.Key.CatcherId)
            .Select(kv => new BatteryOutsLine(kv.Key.PitcherId, kv.Key.CatcherId, kv.Value)).ToList();

    // 選手ID×守備位置ごとの守備アウト数（issue #1636。自校の守った位置の適性の育ちの材料）。ID を持つ選手だけ数える。
    private readonly Dictionary<(int PlayerId, FieldPosition Position), int> _fieldingOuts = new();

    /// <summary>
    /// 打席で取ったアウトを、いま守っている9人それぞれの位置に付ける（観測のみ＝結果・乱数順に影響しない）。
    /// 投手は打席の投手（<paramref name="pitcher"/>）に付ける。
    /// </summary>
    public void NoteFieldingOuts(Player pitcher, int outs)
    {
        if (outs == 0) return;
        foreach (var pos in FieldingPositions)
        {
            var p = pos == FieldPosition.Pitcher ? pitcher : FielderAt(pos);
            if (p?.SourceId is not int id) continue;
            _fieldingOuts.TryGetValue((id, pos), out var n);
            if (n + outs <= 0) _fieldingOuts.Remove((id, pos));
            else _fieldingOuts[(id, pos)] = n + outs;
        }
    }

    private static readonly FieldPosition[] FieldingPositions =
    {
        FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
        FieldPosition.RightField,
    };

    /// <summary>選手×守備位置ごとの守備アウト数（選手ID→位置の昇順＝決定論）。</summary>
    public IReadOnlyList<FieldingOutsLine> BuildFieldingOutsLines()
        => _fieldingOuts.OrderBy(kv => kv.Key.PlayerId).ThenBy(kv => kv.Key.Position)
            .Select(kv => new FieldingOutsLine(kv.Key.PlayerId, kv.Key.Position, kv.Value)).ToList();

    /// <summary>その守備位置に就いている選手（不在なら null）。観測用＝結果・乱数順に影響しない。</summary>
    public Player? PlayerAtPosition(FieldPosition pos)
        => pos == FieldPosition.Pitcher
            ? CurrentPitcher
            : FielderAt(pos);
    public int PitchesThrown { get; private set; }
    public int Runs { get; set; }
    /// <summary>いまの打席が始まった時点の得点。打席中の暴投・捕逸・重盗の生還も「その打席の失点」に数えるための控え（issue #2985）。</summary>
    public int PaStartRuns { get; set; }
    public int PitcherChanges { get; private set; }
    /// <summary>直近の継投の詳細（issue #209 表現。イニング非依存。ドライバがイニングを付けてログ化する）。観測専用。</summary>
    public PitchingChangeOutcome? LastPitchingChange { get; private set; }
    /// <summary>本塁クロスプレーで刺された自軍走者の数（バックホーム憤死, 設計書12 §3 F2。統計参考値）。</summary>
    public int HomePlayOuts { get; set; }
    /// <summary>単打の一塁→三塁レースで三塁憤死した自軍走者の数（Issue #89, 設計書12 §3.5。統計参考値）。</summary>
    public int ThirdPlayOuts { get; set; }
    /// <summary>この攻撃で併殺打（二塁封殺＋打者一塁アウト）を打った数（GIDP, Issue #369。統計参考値）。</summary>
    public int DoublePlayCount { get; set; }

    // ===== design-14 第1段（P1）新プレー発生数（統計参考値。試合結果には影響しない） =====
    public int FieldersChoiceCount { get; set; }
    /// <summary>先の走者だけを封殺して打者を一塁に残した数（issue #797）。</summary>
    public int LeadRunnerForceOnlyCount { get; set; }
    public int DroppedThirdStrikeCount { get; set; }
    public int ErrorExtraAdvanceCount { get; set; }
    /// <summary>失策の打席の走者アウト・捕球ミス時の二塁走者の帰趨（issue #903。統計参考値）。</summary>
    public int ErrorPlayRunnerOuts { get; set; }
    public int CatchErrorSecondRunnerCount { get; set; }
    public int CatchErrorSecondRunnerOutAtThird { get; set; }
    public int CatchErrorSecondRunnerHeld { get; set; }
    public int IntentionalWalkCount { get; set; }
    public int DoubleStealThirdBreakCount { get; set; }
    /// <summary>暴投・パスボールの合算発生数（design-14 P2-8。当面は投手責/捕手責を分けず統計参考値のみ）。</summary>
    public int WildPitchCount { get; set; }

    // ===== 速報記録（試合結果に影響しない集計） =====
    public int Hits { get; private set; }
    public int Errors { get; private set; }
    /// <summary>攻撃したイニングごとの得点（表/裏の各ハーフで1要素追加）。</summary>
    public IReadOnlyList<int> InningRuns => _inningRuns;
    public void AddHit() => Hits++;
    public void RecordInningRuns(int runs)
    {
        _inningRuns.Add(runs + _carriedRuns);
        _carriedRuns = 0;
    }

    // 場面ジャンプで1回から始めたとき、注入した得点を最初の半回の記録へ足すための持ち越し（通常の試合では常に0）。
    private int _carriedRuns;
    internal void CarryRunsIntoFirstInning(int runs) => _carriedRuns += runs;

    /// <summary>
    /// 失策をチーム計＋当該守備選手へ帰属させる（issue #91）。fielder が解決できない場合（想定外）でも
    /// チーム計は必ず加算する＝<see cref="Errors"/> と個人失策の合計が食い違わないようにする。
    /// </summary>
    public void RecordFieldingError(Player? fielder, FieldPosition role)
    {
        Errors++;
        if (fielder is null) return;
        var key = KeyOf(fielder);
        if (!_field.TryGetValue(key, out var a)) { a = new FieldAccum(); _field[key] = a; }
        a.Position = role;
        a.Errors++;
    }

    // ===== 采配の集計（設計書09。記録のみ＝試合結果には影響しない。無指示なら常に0） =====
    public int StealAttempts { get; private set; }
    public int StealSuccesses { get; private set; }
    /// <summary>うち三盗の企図・成功（issue #949 の実測用。<see cref="StealAttempts"/> の内数）。</summary>
    public int StealThirdAttempts { get; private set; }
    public int StealThirdSuccesses { get; private set; }
    /// <summary>一・二塁の重盗を仕掛けた球の数と、2人とも生きた球の数（issue #2430 の実測用）。1回の成功は個人の盗塁では2つ。</summary>
    public int DoubleStealAttempts { get; private set; }
    public int DoubleStealSuccesses { get; private set; }
    public int SacrificeBunts { get; private set; }
    public int SacrificeBuntSuccesses { get; private set; }
    public int Squeezes { get; private set; }
    // 封殺率の実測用（issue bunt-no-take-on-ball-pitches）。
    public int BuntForceOuts { get; private set; }
    /// <summary>バント内野安打（オールセーフ含む）の実測用（issue #1092）。<see cref="SacrificeBunts"/> と同じ
    /// 分母（バントが実際にプレーされた回数）を共有する。</summary>
    public int BuntInfieldHits { get; private set; }
    public int SqueezeBallInPlay { get; private set; }
    public int SqueezeRunnerOutAtHome { get; private set; }

    /// <summary>盗塁企図を走者個人＋チーム計へ記録する（issue #91）。</summary>
    public void RecordSteal(Player runner, bool success, bool third = false)
    {
        StealAttempts++;
        if (success) StealSuccesses++;
        if (third) { StealThirdAttempts++; if (success) StealThirdSuccesses++; }
        var key = KeyOf(runner);
        if (!_bat.TryGetValue(key, out var a)) { a = new BatAccum(); _bat[key] = a; }
        if (success) a.SB++; else a.CS++;
    }
    /// <summary>
    /// issue #626: 無効になった盗塁企図の記録を取り消す（ファウル＝ボールデッド／打球＝打球優先）。
    ///
    /// <para>盗塁は投球より前に完全解決してから実球を投げる構造なので、投球結果が「無かったことにする球」
    /// だったと判るのは記録の後になる。乱数消費順を動かさないために<b>解決はそのまま走らせて記録だけ戻す</b>
    /// （<see cref="RecordSteal"/> と対称。ここで乱数も試合状態も動かさない）。</para>
    /// </summary>
    public void UndoSteal(Player runner, bool success, bool third = false)
    {
        StealAttempts--;
        if (success) StealSuccesses--;
        if (third) { StealThirdAttempts--; if (success) StealThirdSuccesses--; }
        if (!_bat.TryGetValue(KeyOf(runner), out var a)) return;
        if (success) a.SB--; else a.CS--;
    }

    /// <summary>一・二塁の重盗1回を数える（<paramref name="delta"/> −1＝取り消し。個人の記録は <see cref="RecordSteal"/> が持つ）。</summary>
    public void RecordDoubleSteal(bool success, int delta = 1)
    {
        DoubleStealAttempts += delta;
        if (success) DoubleStealSuccesses += delta;
    }

    /// <summary>issue #626: 無効になった得点の個人帰属を取り消す（本盗・重盗の生還）。</summary>
    public void UndoRun(Player runner)
    {
        if (_bat.TryGetValue(KeyOf(runner), out var a)) a.R--;
    }

    public void RecordSacrificeBunt(bool success) { SacrificeBunts++; if (success) SacrificeBuntSuccesses++; }
    public void RecordBuntForceOut() => BuntForceOuts++;
    public void RecordBuntInfieldHit() => BuntInfieldHits++;
    public void RecordSqueeze() => Squeezes++;
    /// <summary>スクイズでボールが実際にプレーされた回数と、そのうち三塁走者が本塁で刺された回数
    /// （issue bunt-no-take-on-ball-pitches・design-02 §4.4「三塁走者スタート」）。</summary>
    public void RecordSqueezeBallInPlay(bool runnerOut)
    {
        SqueezeBallInPlay++;
        if (runnerOut) SqueezeRunnerOutAtHome++;
    }

    // ===== 個人成績（ボックススコア） =====
    private sealed class BatAccum
    {
        public int PA, AB, H, Doubles, Triples, HR, RBI, BB, SO, HBP, SB, CS, R, SF, SH;
        /// <summary>このうち対左投手の打席数（対左経験の蓄積の材料, 設計書02 §2.3・issue #1072）。</summary>
        public int PaVsLeft;
        /// <summary>打球データ（設計書06 §3.2b・観測専用）。</summary>
        public int BattedBalls;
        public double ExitVelocitySumKmh, LaunchAngleSumDeg, MaxExitVelocityKmh, LongestHomeRunM;
    }
    private sealed class PitAccum
    {
        public int BF, H, Runs, EarnedRuns, SO, BB, Outs, Pitches, HB, HRA;
        /// <summary>初めて成績が積まれた順（＝登板順）。</summary>
        public int Seq;
        /// <summary>球速の記録（設計書06 §3.2b・観測専用）。</summary>
        public int VelocitySamples;
        public double VelocitySumKmh, MaxVelocityKmh;
        public readonly Dictionary<PitchType, PitchTypeAccum> ByPitch = new();

        public void AddSpeed(double velocityKmh)
        {
            VelocitySamples++;
            VelocitySumKmh += velocityKmh;
            if (velocityKmh > MaxVelocityKmh) MaxVelocityKmh = velocityKmh;
        }

        public void AddFaced(PlateAppearanceResult r, int runs, int outs, int pitches, PitchType? decisivePitch, int unearnedRuns)
        {
            BF++;
            if (r.IsHit()) H++;
            Runs += runs;
            EarnedRuns += runs - unearnedRuns;
            if (r == PlateAppearanceResult.HomeRun) HRA++;   // 被本塁打（issue #77）
            if (r == PlateAppearanceResult.Strikeout) SO++;
            if (r == PlateAppearanceResult.Walk) BB++;
            if (r == PlateAppearanceResult.HitByPitch) HB++;
            Outs += outs;
            Pitches += pitches;
            if (decisivePitch.HasValue && r.IsBattedBall())
            {
                if (!ByPitch.TryGetValue(decisivePitch.Value, out var pa)) { pa = new PitchTypeAccum(); ByPitch[decisivePitch.Value] = pa; }
                pa.AtBats++;
                if (r.IsHit()) pa.Hits++;
                if (r == PlateAppearanceResult.HomeRun) pa.HomeRuns++;
            }
        }
    }
    private sealed class PitchTypeAccum { public int AtBats, Hits, HomeRuns; }
    private sealed class FieldAccum { public FieldPosition Position; public int Errors; }
    private readonly Dictionary<Player, BatAccum> _bat = new();
    private readonly Dictionary<Player, PitAccum> _pit = new();

    private PitAccum GetOrAddPit(Player key)
    {
        if (!_pit.TryGetValue(key, out var a)) { a = new PitAccum { Seq = _pit.Count }; _pit[key] = a; }
        return a;
    }

    // 登板ごとの成績（マウンドに上がってから降りるまで）。累計 _pit とは別の観測用の列で、同じ記録を二重に積むだけ
    // ＝累計・試合結果・乱数には影響しない。投手が別の投手に替わるたびに新しい登板になる（同じ投手が戻れば別の行）。
    private readonly List<(Player Key, PitAccum Acc)> _appearances = new();

    /// <summary>
    /// 今の登板の成績。onMound＝マウンドで起きた記録（対戦・球・打席外アウト）で、直前の登板と投手が違えば新しい登板を始める。
    /// onMound でない記録（引き継ぎ走者の失点を前の投手へ付ける）は、その投手の最後の登板へ積む。
    /// </summary>
    private PitAccum AppearanceOf(Player key, bool onMound)
    {
        if (onMound)
        {
            if (_appearances.Count == 0 || !_appearances[_appearances.Count - 1].Key.Equals(key)) _appearances.Add((key, new PitAccum()));
            return _appearances[_appearances.Count - 1].Acc;
        }
        for (var i = _appearances.Count - 1; i >= 0; i--)
            if (_appearances[i].Key.Equals(key)) return _appearances[i].Acc;
        _appearances.Add((key, new PitAccum()));
        return _appearances[_appearances.Count - 1].Acc;
    }
    private readonly Dictionary<Player, FieldAccum> _field = new();

    /// <summary>
    /// 成績の帰属キーの読み替え表（守備位置を書き換えた新インスタンス → 元の選手のキー）。
    ///
    /// <para><see cref="Player"/> は record ＝既定の値等価が <see cref="Player.Position"/> を含むので、
    /// コンバート・投野交代・DH解除（この型が <see cref="Player.AtPosition"/> で差し替える箇所）を挟むと
    /// 同じ選手の成績が2つの辞書エントリへ割れる。実害は ①ボックススコアに同じ選手が2行出る
    /// （原本スタメン行＝交代前の分／末尾に交代後の分）②通算成績の出場試合数が二重計上される
    /// （<see cref="Stats.StatBook.FoldGame"/> は行単位で畳み込む）③試合内累積で効くスキル（尻上がり等）の
    /// 打席数が守備位置変更でリセットされる、の3つ。</para>
    ///
    /// <para>比較器で Position を無視する手は<b>採れない</b>。守備位置以外に個人を識別する情報を持たない
    /// 選手（同能力・無名・背番号なし）が同じチームに複数居ると全員が1人に潰れ、複数のスタメン行が
    /// 同じ集計を共有して合計が食い違う。そこで「位置を書き換えた瞬間に元のキーへ結び直す」形にする＝
    /// 守備位置が動かない通常の試合では表が空のままで、従来と1ビットも変わらない。</para>
    /// </summary>
    private readonly Dictionary<Player, Player> _accountKey = new();

    /// <summary>同じ選手か（守備位置の書き換えで実体が変わっても同じ本人とみなす）。観測用。</summary>
    internal bool IsSamePerson(Player a, Player b) => KeyOf(a).Equals(KeyOf(b));

    /// <summary>成績を積む先のキー（守備位置を書き換える前の選手）。読み替えが無ければ本人。</summary>
    private Player KeyOf(Player p) => _accountKey.TryGetValue(p, out var k) ? k : p;

    /// <summary>
    /// 守備位置を書き換えた新インスタンス <paramref name="to"/> を、元の選手 <paramref name="from"/> の
    /// 帰属キーへ結び付けて返す。<see cref="Player.AtPosition"/>（守備力も就く位置の値になる・issue #2463）は必ずこれを通す。
    /// 守備位置だけを <c>with</c> で書き換えない＝前の位置の適性の守備力が残る。
    /// </summary>
    private Player Rekey(Player from, Player to)
    {
        if (!from.Equals(to)) _accountKey[to] = KeyOf(from);
        return to;
    }

    /// <summary>
    /// 打者の1打席を記録（rbi ≈ そのプレーで入った得点）。isSacFly＝犠飛（issue #68）／
    /// isSacBunt＝犠打（issue sacrifice-bunt-counted-as-at-bat）はどちらも打数から除外する。
    /// </summary>
    public void RecordBatting(Player batter, PlateAppearanceResult r, int rbi, bool isSacFly = false, bool isSacBunt = false)
    {
        var key = KeyOf(batter);
        if (!_bat.TryGetValue(key, out var a)) { a = new BatAccum(); _bat[key] = a; }
        if (!_batSlot.ContainsKey(key)) { var slot = IndexOf(batter); if (slot >= 0) _batSlot[key] = slot; }
        a.PA++;
        if (isSacFly) a.SF++;
        if (isSacBunt) a.SH++;
        if (r.IsAtBat() && !isSacFly && !isSacBunt) a.AB++;
        if (r.IsHit()) a.H++;
        if (r == PlateAppearanceResult.Double) a.Doubles++;
        if (r == PlateAppearanceResult.Triple) a.Triples++;
        if (r == PlateAppearanceResult.HomeRun) a.HR++;
        if (r == PlateAppearanceResult.Walk) a.BB++;
        if (r == PlateAppearanceResult.HitByPitch) a.HBP++;
        if (r == PlateAppearanceResult.Strikeout) a.SO++;
        a.RBI += rbi;
    }

    /// <summary>走者/打者の生還を記録（得点＝個人の生還数, issue #77）。打席と独立に本塁到達で1加算。</summary>
    public void RecordRun(Player runner)
    {
        var key = KeyOf(runner);
        if (!_bat.TryGetValue(key, out var a)) { a = new BatAccum(); _bat[key] = a; }
        a.R++;
    }

    /// <summary>
    /// 打者のインプレー打球の初速・角度を記録する（設計書06 §3.2b）。<paramref name="homeRunDistanceM"/> は本塁打の飛距離（本塁打以外は null）。
    /// 解決済みの値の写しを積むだけ＝乱数・試合結果に影響しない観測専用。
    /// </summary>
    public void RecordBattedBall(Player batter, BattedBall ball, double? homeRunDistanceM)
    {
        var key = KeyOf(batter);
        if (!_bat.TryGetValue(key, out var a)) { a = new BatAccum(); _bat[key] = a; }
        a.BattedBalls++;
        var kmh = ball.ExitVelocityKmh;
        a.ExitVelocitySumKmh += kmh;
        a.LaunchAngleSumDeg += ball.LaunchAngleDeg;
        if (kmh > a.MaxExitVelocityKmh) a.MaxExitVelocityKmh = kmh;
        if (homeRunDistanceM is { } d && d > a.LongestHomeRunM) a.LongestHomeRunM = d;
    }

    /// <summary>投手が投げた1球の球速を記録する（設計書06 §3.2b・観測専用）。</summary>
    public void RecordPitchSpeed(Player pitcher, double velocityKmh)
    {
        if (velocityKmh <= 0) return;
        var key = KeyOf(pitcher);
        GetOrAddPit(key).AddSpeed(velocityKmh);
        AppearanceOf(key, onMound: true).AddSpeed(velocityKmh);
    }

    /// <summary>投手の対戦1打者を記録。decisivePitch＝打席確定球の球種（インプレー/被安打を生んだ球のみ, issue #180）。
    /// unearnedRuns＝runs の内、失策/失策連鎖に起因する自責点対象外の得点数（issue #69）。</summary>
    public void RecordPitching(Player pitcher, PlateAppearanceResult r, int runs, int outs, int pitches,
        PitchType? decisivePitch = null, int unearnedRuns = 0)
    {
        var key = KeyOf(pitcher);
        NoteFielders();
        GetOrAddPit(key).AddFaced(r, runs, outs, pitches, decisivePitch, unearnedRuns);
        AppearanceOf(key, onMound: true).AddFaced(r, runs, outs, pitches, decisivePitch, unearnedRuns);
    }

    /// <summary>守備側の打席を1つ消化するたびに、いま守っている選手とその位置を控える（ボックススコアの「実際に守った位置」）。</summary>
    private void NoteFielders()
    {
        for (var i = 0; i < 9; i++)
        {
            if (_usesDh && i == _dhSlot) continue;   // DHは守備に就かない
            NotePosition(_lineup[i], _lineup[i].Position);
        }
    }

    /// <summary>選手の位置の並びへ足す。直前と同じ位置なら足さない。</summary>
    private void NotePosition(Player p, FieldPosition pos)
    {
        var key = KeyOf(p);
        if (!_positionTrail.TryGetValue(key, out var trail)) { trail = new List<FieldPosition>(); _positionTrail[key] = trail; }
        if (trail.Count == 0 || trail[trail.Count - 1] != pos) trail.Add(pos);
    }

    private IReadOnlyList<FieldPosition> TrailOf(Player key)
        => _positionTrail.TryGetValue(key, out var t) ? t.ToArray() : System.Array.Empty<FieldPosition>();

    /// <summary>
    /// 失点・自責点を投手 <paramref name="pitcher"/> の行へ直接積む（issue inherited-runner-run-attribution）。
    /// 引き継ぎ走者の生還（責任投手＝前の投手）と、打席の外で入る得点（本盗・重盗・暴投/捕逸）に使う。
    /// <see cref="RecordPitching"/> の runs は「その打席の投手に付く分」だけになり、残りはここで責任投手へ付ける。
    /// 負値は巻き戻し（issue #626 の盗塁無効化）。対戦記録（BF/H/SO/BB…）は動かさない。
    /// </summary>
    public void ChargeRuns(Player pitcher, int runs, int unearnedRuns = 0)
    {
        var key = KeyOf(pitcher);
        var a = GetOrAddPit(key);
        a.Runs += runs;
        a.EarnedRuns += runs - unearnedRuns;
        var st = AppearanceOf(key, onMound: false);
        st.Runs += runs;
        st.EarnedRuns += runs - unearnedRuns;
    }

    /// <summary>
    /// 打席の外で成立した走塁アウト（盗塁死・エンドランの憤死・スクイズ挟殺）を投手のアウト数（投球回）へ計上する。
    /// これらは打席確定を通らず <see cref="RecordPitching"/> に乗らないため、計上しないと完投でも
    /// アウト合計が27に届かず「9回投げたのに8回2/3」と表示される。対戦記録（BF等）は動かさない。
    /// outs=-1 は issue #626 の巻き戻し用（ファウル/打球で無効になった盗塁死と対で呼ぶ）。
    /// </summary>
    public void RecordRunnerOut(Player pitcher, int outs = 1)
    {
        var key = KeyOf(pitcher);
        var a = GetOrAddPit(key);
        a.Outs += outs;
        AppearanceOf(key, onMound: true).Outs += outs;
        // バッテリーと9人の守備アウトも対で動かす（issue #2515。負＝巻き戻し）。
        NoteBatteryOuts(pitcher, outs);
        NoteFieldingOuts(pitcher, outs);
    }

    /// <summary>
    /// 打席が未決着のまま終わった球（3アウト目の盗塁死・スクイズ挟殺・打席途中のサヨナラ）を投手の球数へ積む
    /// （issue #779）。打席確定を通らず <see cref="RecordPitching"/> に乗らないため。対戦記録（BF等）は動かさない。
    /// </summary>
    public void RecordUnresolvedPitches(Player pitcher, int pitches)
    {
        if (pitches <= 0) return;
        var key = KeyOf(pitcher);
        var a = GetOrAddPit(key);
        a.Pitches += pitches;
        AppearanceOf(key, onMound: true).Pitches += pitches;
    }

    /// <summary>
    /// 打席の途中で継投したとき、前の投手がその打席で投げた球数と疲労（ギア込み）を前の投手へ確定させる（issue #2957）。
    /// 交代の時点でスティントは保存済みなのでそこへ足し、登板記録（週の球数上限・成績）にも足す。対戦記録は動かさない。
    /// </summary>
    public void CommitMidPaPitches(Player outgoing, int pitches, double fatiguePitches)
    {
        if (pitches <= 0) return;
        var key = KeyOf(outgoing);
        _stint.TryGetValue(key, out var s);
        _stint[key] = (s.Pitches + pitches, s.Fatigue + fatiguePitches);
        RecordUnresolvedPitches(outgoing, pitches);
    }

    /// <summary>当該試合でこの打者が既に完了した打席数（尻上がり等の試合内非線形スキル用, 設計書10）。</summary>
    public int PriorPlateAppearances(Player batter) => _bat.TryGetValue(KeyOf(batter), out var a) ? a.PA : 0;

    // 打者×投手の試合内対戦回数（設計書02 §2.3b「慣れ」・issue times-through-order-familiarity）。
    // キーは帰属キー（守備位置の書き換えで実体が変わっても同じ選手）。継投で新しい投手が来れば自然に0から。
    private readonly Dictionary<(Player Batter, Player Pitcher), int> _matchupPa = new();

    /// <summary>この打者がこの試合でこの投手と既に完了した打席数（慣れの蓄積値）。相手が変われば0。</summary>
    public int PriorPlateAppearancesAgainst(Player batter, Player pitcher)
        => _matchupPa.TryGetValue((KeyOf(batter), KeyOf(pitcher)), out var n) ? n : 0;

    /// <summary>打席の確定で対戦回数を1つ進める（<see cref="RecordBatting"/> と同じ打席境界で呼ぶ）。</summary>
    public void RecordMatchup(Player batter, Player pitcher)
    {
        var bkey = KeyOf(batter);
        var key = (bkey, KeyOf(pitcher));
        _matchupPa[key] = (_matchupPa.TryGetValue(key, out var n) ? n : 0) + 1;

        // 対左投手経験の蓄積の材料（設計書02 §2.3・issue #1072）: この打席が左投手との対戦だったか。
        // 実際の加重蓄積・反映は試合後（Unity側 GameSession の LeftExperienceGrowthModel.Apply）が行う＝
        // ここはボックススコアへ数えるだけで、試合結果・乱数順には影響しない（観測のみ）。
        if (pitcher.Throws == Handedness.Left)
        {
            if (!_bat.TryGetValue(bkey, out var a)) { a = new BatAccum(); _bat[bkey] = a; }
            a.PaVsLeft++;
        }
    }

    // 打者×投手の球種の慣れ（設計書02 §2.3b 案A・issue #836）。試合内（打席をまたいで）持続し、
    // 投手が変われば新しいインスタンス＝自然に0から（キーは帰属キー・_matchupPa と同じ仕組み）。
    private readonly Dictionary<(Player Batter, Player Pitcher), Batting.PitchFamiliarityTracker> _pitchFamiliarity = new();

    /// <summary>
    /// この打者×この投手の球種慣れトラッカー（無ければ新規作成して返す）。<see cref="AtBat.AtBatSession"/> が
    /// 毎球これを読み書きする参照を保持する＝打席をまたいでも同じインスタンス、投手が変われば別インスタンス。
    /// </summary>
    public Batting.PitchFamiliarityTracker PitchFamiliarityTrackerFor(Player batter, Player pitcher)
    {
        var key = (KeyOf(batter), KeyOf(pitcher));
        if (!_pitchFamiliarity.TryGetValue(key, out var tracker))
        {
            tracker = new Batting.PitchFamiliarityTracker();
            _pitchFamiliarity[key] = tracker;
        }
        return tracker;
    }

    /// <summary>当該試合でこの投手が既に対戦した打者数（尻上がり/打者一巡用, 設計書10）。継投でリセット。</summary>
    public int PriorBattersFaced(Player pitcher) => _pit.TryGetValue(KeyOf(pitcher), out var a) ? a.BF : 0;

    /// <summary>打順順の打撃成績（スタメン9人＋途中出場で打席に立った選手）。</summary>
    public IReadOnlyList<BattingLine> BuildBattingLines()
    {
        var lines = new List<BattingLine>(9);
        var starters = new HashSet<Player>();
        for (var i = 0; i < 9; i++)
        {
            // 投手枠は実体化後のインスタンス（成績の帰属キー）で引く。実体化が恒等なら _team.BattingOrder[i] と同一。
            var p = !_team.UsesDh && i == _team.PitcherSlot ? _starter : _team.BattingOrder[i];
            starters.Add(KeyOf(p));
            var a = _bat.TryGetValue(KeyOf(p), out var acc) ? acc : new BatAccum();
            // DHスロットは守備に就かない＝表示だけ FieldPosition.DesignatedHitter（内部の本来守備位置は
            // Player.Position に温存＝守備適性計算・DH解除時の引き継ぎに使う, issue #70）。
            var displayPos = _team.UsesDh && i == _team.DhSlot ? FieldPosition.DesignatedHitter : p.Position;
            lines.Add(Line(i + 1, p, displayPos, a) with { Positions = TrailOf(KeyOf(p)) });
        }
        // 代打・代走・守備交代で入った選手は、打席に立たなくても載せる（入った打順枠の直下・誰の代わりか・守った位置つき）。
        foreach (var key in _entrants)
        {
            if (starters.Contains(key)) continue;
            var a = _bat.TryGetValue(key, out var acc) ? acc : new BatAccum();
            var e = _entry[key];
            lines.Add(Line(e.Slot + 1, key, key.Position, a) with
            {
                Entry = e.Kind, EnteredFor = e.ForName, Positions = TrailOf(key),
            });
        }
        // 救援投手など途中出場の記録を持たずに打席に立った選手を追記（合計がチーム安打と一致する）。
        foreach (var kv in _bat)
        {
            if (starters.Contains(kv.Key) || _entry.ContainsKey(kv.Key)) continue;
            var order = (_batSlot.TryGetValue(kv.Key, out var slot) ? slot : _team.PitcherSlot) + 1;
            lines.Add(Line(order, kv.Key, kv.Key.Position, kv.Value) with { Positions = TrailOf(kv.Key) });
        }
        // 打順の枠順（同じ枠は スタメン→途中出場の入った順）。OrderBy は安定ソート。
        return lines.OrderBy(l => l.Order).ToList();

        static BattingLine Line(int order, Player p, FieldPosition displayPos, BatAccum a)
            => new(order, displayPos, p.Name, a.PA, a.AB, a.H, a.Doubles, a.Triples, a.HR, a.RBI, a.BB, a.SO, p.SourceId,
                a.HBP, a.SB, a.CS, a.R, a.SF, a.SH) {
                PlateAppearancesVsLeft = a.PaVsLeft, BattedBalls = a.BattedBalls, ExitVelocitySumKmh = a.ExitVelocitySumKmh,
                LaunchAngleSumDeg = a.LaunchAngleSumDeg, MaxExitVelocityKmh = a.MaxExitVelocityKmh, LongestHomeRunM = a.LongestHomeRunM,
            };
    }

    /// <summary>
    /// 1人ぶんの今日の打撃成績（打席に立っていなければ null）。試合中の能力ビューアの詳細欄（issue #923）が引く
    /// 観測データ＝読むだけで状態を変えない。守備位置は帰属キーの実体のもの（表示には使わない）。
    /// </summary>
    public BattingLine? TodayBattingOf(Player p)
    {
        if (p is null || !_bat.TryGetValue(KeyOf(p), out var a)) return null;
        return new BattingLine(0, p.Position, p.Name, a.PA, a.AB, a.H, a.Doubles, a.Triples, a.HR, a.RBI, a.BB, a.SO,
            p.SourceId, a.HBP, a.SB, a.CS, a.R, a.SF, a.SH) {
                PlateAppearancesVsLeft = a.PaVsLeft, BattedBalls = a.BattedBalls, ExitVelocitySumKmh = a.ExitVelocitySumKmh,
                LaunchAngleSumDeg = a.LaunchAngleSumDeg, MaxExitVelocityKmh = a.MaxExitVelocityKmh, LongestHomeRunM = a.LongestHomeRunM,
            };
    }

    /// <summary>1人ぶんの今日の投手成績（登板していなければ null）。観測データ（issue #923）。</summary>
    public PitchingLine? TodayPitchingOf(Player p)
    {
        if (p is null || !_pit.TryGetValue(KeyOf(p), out var a)) return null;
        return new PitchingLine(p.Name, a.Outs, a.BF, a.H, a.Runs, a.SO, a.BB, a.Pitches, p.SourceId, a.HB,
            p.UniformNumber, a.HRA, null, a.EarnedRuns)
        {
            VelocitySamples = a.VelocitySamples, VelocitySumKmh = a.VelocitySumKmh, MaxVelocityKmh = a.MaxVelocityKmh,
        };
    }

    /// <summary>失策があった選手の守備成績（issue #91）。0件の選手は載せない＝合計はチーム計 <see cref="Errors"/> と一致する。</summary>
    public IReadOnlyList<FieldingLine> BuildFieldingLines()
    {
        var lines = new List<FieldingLine>(_field.Count);
        foreach (var kv in _field)
            lines.Add(new FieldingLine(kv.Key.SourceId, kv.Value.Position, kv.Key.Name, kv.Value.Errors));
        return lines;
    }

    private static PitchingLine ToPitchingLine(Player p, PitAccum a)
    {
        IReadOnlyDictionary<PitchType, PitchTypeBattingLine>? byPitch = a.ByPitch.Count > 0
            ? a.ByPitch.ToDictionary(kv => kv.Key, kv => new PitchTypeBattingLine(kv.Value.AtBats, kv.Value.Hits, kv.Value.HomeRuns))
            : null;
        return new PitchingLine(p.Name, a.Outs, a.BF, a.H, a.Runs, a.SO, a.BB, a.Pitches, p.SourceId, a.HB, p.UniformNumber, a.HRA, byPitch, a.EarnedRuns)
        {
            VelocitySamples = a.VelocitySamples, VelocitySumKmh = a.VelocitySumKmh, MaxVelocityKmh = a.MaxVelocityKmh,
        };
    }

    /// <summary>登板順の投手成績（先発→登板した控え）。</summary>
    public IReadOnlyList<PitchingLine> BuildPitchingLines()
    {
        var lines = new List<PitchingLine>();
        var seen = new HashSet<Player>();
        void Add(Player p)
        {
            if (p == null || seen.Contains(KeyOf(p)) || !_pit.TryGetValue(KeyOf(p), out var a)) return;
            seen.Add(KeyOf(p));
            lines.Add(ToPitchingLine(p, a));
        }
        Add(_starter);
        // 先発の次は実際に投げた順（成績が最初に積まれた順）。控え（Reserves）の背番号順ではない。
        // 在フィールドから昇格した野手（issue #209 Phase C）も _pit に成績があるので同じ経路で拾える。
        foreach (var kv in _pit.OrderBy(kv => kv.Value.Seq)) Add(kv.Key);
        return lines;
    }

    /// <summary>
    /// 登板ごとの投手成績（実際にマウンドに上がった順・同じ投手が戻れば別の行）。観測データ（issue #1693）。
    /// 同じ投手の行の合計は <see cref="BuildPitchingLines"/> の1行と一致する。
    /// </summary>
    public IReadOnlyList<PitchingLine> BuildPitchingAppearanceLines()
    {
        var lines = new List<PitchingLine>(_appearances.Count);
        foreach (var (key, acc) in _appearances) lines.Add(ToPitchingLine(key, acc));
        return lines;
    }

    /// <summary>
    /// ライブ観戦のスタメン列（現在の打順9人・交代反映済み）＋各選手の今日の成績（打数/安打/打点/本塁打/盗塁）。
    /// <see cref="BuildBattingLines"/> はオリジナル9人基準のボックススコアなので、現ラインナップの per-slot 表示には
    /// こちらを使う。観測データ＝試合結果に影響しない。
    /// </summary>
    public IReadOnlyList<LiveBatterSlot> LiveLineup()
    {
        var slots = new List<LiveBatterSlot>(9);
        for (var i = 0; i < 9; i++)
        {
            var p = _lineup[i];
            var a = _bat.TryGetValue(KeyOf(p), out var acc) ? acc : null;
            // 現在DHが解除されていれば(_usesDh=false)このスロットは実守備位置を表示する（issue #70）。
            var displayPos = _usesDh && i == _dhSlot ? FieldPosition.DesignatedHitter : p.Position;
            slots.Add(new LiveBatterSlot(
                i + 1, p.SourceId, p.UniformNumber, p.Name, displayPos, p.Bats,
                a?.AB ?? 0, a?.H ?? 0, a?.RBI ?? 0, p.ConditionValue, p.Grade, p.Throws,
                a?.HR ?? 0, a?.SB ?? 0, p.Pitching.Style));
        }
        return slots;
    }

    /// <summary>
    /// ライブ観戦のラインスコア（回別得点＋R/H/E）。<see cref="InningRuns"/> は半回が終わって初めて
    /// 記録されるので、進行中の半回で入った点は「総得点 − 記録済みの合計」として分離して返す
    /// （UI側で差分を取らせない＝数値はエンジン集計から引く、の徹底）。観測データ。
    /// </summary>
    public LiveLineScore LiveLine()
    {
        var recorded = 0;
        foreach (var r in _inningRuns) recorded += r;
        return new LiveLineScore(Name, _inningRuns.ToList(), Runs - recorded, Runs, Hits, Errors);
    }

    /// <summary>
    /// ライブ観戦の現投手の今日の成績（球数/投球回/失点/奪三振）。観測データ。
    /// <paramref name="pendingPitches"/>＝進行中の打席で既に投げた球数（未確定・issue #397）。
    /// スタミナ残量にも同じ値をギア倍率抜き（1.0）の近似で加える（打席確定時に正値へ収束）。
    /// </summary>
    public LivePitcherToday LivePitcherLine(int pendingPitches = 0)
    {
        var p = CurrentPitcher;
        var a = _pit.TryGetValue(KeyOf(p), out var acc) ? acc : null;
        return new LivePitcherToday(
            p.SourceId, p.UniformNumber, p.Name, p.Throws,
            a?.Pitches ?? 0, a?.Outs ?? 0, a?.Runs ?? 0, a?.SO ?? 0, p.ConditionValue,
            p.Grade, ReliefOrderOf(p), StaminaRemainingOf(p, FatiguePitches + pendingPitches),
            pendingPitches, a?.BB ?? 0, a?.HB ?? 0, a?.EarnedRuns ?? 0,
            EffectiveBaseStamina(p), PriorWeekPitchesOf(p), _weeklyPitchLimit, p.Bats, p.Pitching.Style);
    }

    /// <summary>
    /// 登板順（1＝先発・2＝2番手…）。実際に投げた投手の並び（<see cref="_appearances"/>・初登板の順）から出す。
    /// すでに投げていればその順番、まだなら「投げた投手の人数＋1」（いまの投手がまだ投げていなければその次を空けておく）。
    /// <see cref="PitcherChanges"/> は代打→守りの頭の継投などで1球も投げずに増えるので使わない（#2998）。
    /// </summary>
    private int ReliefOrderOf(Player p)
    {
        var seen = new List<Player>();
        foreach (var (key, _) in _appearances)
            if (!seen.Exists(k => k.Equals(key))) seen.Add(key);
        var idx = seen.FindIndex(k => k.Equals(KeyOf(p)));
        if (idx >= 0) return idx + 1;
        var currentPitched = seen.Exists(k => k.Equals(KeyOf(CurrentPitcher)));
        return seen.Count + 1 + (ReferenceEquals(p, CurrentPitcher) || currentPitched ? 0 : 1);
    }

    /// <summary>ライブ観戦の控え（未出場の交代候補・背番号順）。打順は持たないので Order=0。観測データ。</summary>
    public IReadOnlyList<LiveBatterSlot> LiveReserves()
    {
        var list = new List<LiveBatterSlot>(_reserves.Count);
        foreach (var p in _reserves)
        {
            var a = _bat.TryGetValue(KeyOf(p), out var acc) ? acc : null;
            list.Add(new LiveBatterSlot(
                0, p.SourceId, p.UniformNumber, p.Name, p.Position, p.Bats,
                a?.AB ?? 0, a?.H ?? 0, a?.RBI ?? 0, p.ConditionValue, p.Grade, p.Throws,
                a?.HR ?? 0, a?.SB ?? 0, p.Pitching.Style));
        }
        return list;
    }

    /// <summary>
    /// ライブ観戦の「投げられる控え」（未登板・名簿順）。観測データ。
    /// 控えは1本なので、ここでは投手として置かれている控え（Position==Pitcher）だけを拾う＝
    /// 継投の見通しを出すための絞り込みであって、登板できる範囲を狭めるものではない（#93）。
    /// </summary>
    public IReadOnlyList<LivePitcherToday> LiveReservePitchers()
    {
        var list = new List<LivePitcherToday>();
        foreach (var p in _reserves)
        {
            if (p.Position != FieldPosition.Pitcher) continue;
            var a = _pit.TryGetValue(KeyOf(p), out var acc) ? acc : null;
            list.Add(new LivePitcherToday(
                p.SourceId, p.UniformNumber, p.Name, p.Throws,
                a?.Pitches ?? 0, a?.Outs ?? 0, a?.Runs ?? 0, a?.SO ?? 0, p.ConditionValue,
                p.Grade, ReliefOrderOf(p), 1.0, Walks: a?.BB ?? 0, HitByPitch: a?.HB ?? 0,
                EarnedRuns: a?.EarnedRuns ?? 0, Bats: p.Bats, Style: p.Pitching.Style));
        }
        return list;
    }

    /// <summary>次の打者を返し、打順を1つ進める。投手スロットは現投手が打席に立つ（DH制では投手は打たない）。</summary>
    public Player NextBatter()
    {
        var batter = PeekBatter();
        _battingIndex = (_battingIndex + 1) % 9;
        return batter;
    }

    /// <summary>次の打者（打順は進めない）。采配判断・サイン実行が打順消費前に打者を知るために使う。</summary>
    public Player PeekBatter() => BatterAt(_battingIndex);

    /// <summary>現在の打者の打順（1-9）。ライブ観戦のスタメン列ハイライト用（打順消費前に読むこと）。</summary>
    public int CurrentBatterOrder => _battingIndex + 1;

    /// <summary>打順をn人分さかのぼった打者（タイブレークの走者配置用, 設計書09 §7）。</summary>
    public Player PreviousBatter(int back) => BatterAt(((_battingIndex - back) % 9 + 9) % 9);

    private Player BatterAt(int slot) => _lineup[slot];

    // ===== 采配（設計書09） =====
    private ITacticsBrain? _tacticsOverride;
    public ITacticsBrain? Tactics => _tacticsOverride ?? _team.Tactics;

    /// <summary>
    /// 試合中に采配ブレインを差し替える（スキップ＝以降を委任する時＝設計書11の委任采配）。null で解除し Team 既定へ戻す。
    /// 既定（未設定）では _team.Tactics がそのまま流れるため、従来挙動・決定論ゲートに影響しない。
    /// </summary>
    public void OverrideTactics(ITacticsBrain? brain) => _tacticsOverride = brain;

    // ===== 1球采配の手動指示（設計書15 §2.3, Phase C-3）=====
    // プレイヤーの手動1球指示は ITacticsBrain を経由せず、ここへ直接セットする（PinchHitNext と同型の
    // 「保留→次に読まれた時に1回だけ消費してクリア」パターン）。無指示（未セット）ならバッチと完全一致。
    private PitchBattingOverride? _pendingPitchBattingOverride;
    private PitchPolicy? _pendingPitchPolicy;
    private Pitching.PitcherGear? _pendingPitchGear;
    private DefenseDepth? _pendingPitchInfield;
    private DefenseDepth? _pendingPitchOutfield;
    private bool? _pendingPitchBuntShift;
    private bool _pendingIntentionalWalk;
    private bool _pendingPitchout;

    /// <summary>次の1球への打撃指示（強攻/待て）を予約する。null=指示解除。</summary>
    public void SetPendingPitchBattingOverride(PitchBattingOverride? v) => _pendingPitchBattingOverride = v;

    /// <summary>
    /// 予約済みで**まだ消費していない**打撃指示（issue #490 実機確認 2026-08-06）。表示専用の読み口で、
    /// 値を返すだけ＝乱数も状態も動かさない（帯不変）。
    ///
    /// <para>絵の側は「次の球がバントか」を**投球の前に**知る必要がある。バント構えへの移行は
    /// 1.10秒かかるのに対しリリース〜着弾は 0.45秒しかなく、解決後に確定する
    /// <c>PitchToken.BattingSign</c> を待つと squaring の途中で球が来る。振りかぶり（1.30秒）を
    /// 助走に使うにはここを読むしかない。</para>
    /// </summary>
    public PitchBattingOverride? PendingPitchBattingOverride => _pendingPitchBattingOverride;

    /// <summary>
    /// 次の1球への守備上書き（配球方針/ギア/内野・外野の深さ）を予約する（issue #492: 陣形も1球単位へ）。
    /// 全項目null=指示解除。「解除するまで続く」寿命は呼び出し側（UI）が采配窓ごとに再予約して維持する。
    /// buntShift（issue #1473）＝バントシフト（一・三塁手チャージ）。null=brain の判断のまま。
    /// </summary>
    public void SetPendingPitchDefenseOverride(
        PitchPolicy? policy, Pitching.PitcherGear? gear, DefenseDepth? infield = null, DefenseDepth? outfield = null,
        bool? buntShift = null)
    {
        _pendingPitchPolicy = policy;
        _pendingPitchGear = gear;
        _pendingPitchInfield = infield;
        _pendingPitchOutfield = outfield;
        _pendingPitchBuntShift = buntShift;
    }

    /// <summary>
    /// 申告敬遠を予約する（issue #1473・設計書09 §2.2「ウエスト／申告敬遠は独立コマンド」）。この側が守備のとき、
    /// 次に解決される打席の頭か、打席途中なら次の1球の手前で消費され、その打席は投球なしの四球で終わる。
    /// 読み書きだけで乱数を使わない（未予約なら AI 駆動のシムは1ビットも変わらない）。
    /// </summary>
    public void SetPendingIntentionalWalk(bool on) => _pendingIntentionalWalk = on;

    /// <summary>予約された申告敬遠を読み出して消費する。</summary>
    public bool ConsumePendingIntentionalWalk()
    {
        var v = _pendingIntentionalWalk;
        _pendingIntentionalWalk = false;
        return v;
    }

    /// <summary>
    /// ウエスト（ピッチアウト）を次の1球に予約する（issue #1473）。この側が守備のとき、次の1球を打者の届かない
    /// 高め外へ外す（ボール1つ・3ボールなら外さない）。盗塁は捕手が優位に、スクイズは外されて三塁走者が挟まれる。
    /// 読み書きだけで乱数を使わない。
    /// </summary>
    public void SetPendingPitchout(bool on) => _pendingPitchout = on;

    /// <summary>予約されたウエストを読み出して消費する（1球限り）。</summary>
    public bool ConsumePendingPitchout()
    {
        var v = _pendingPitchout;
        _pendingPitchout = false;
        return v;
    }

    /// <summary>予約された打撃指示を読み出して消費する（1球限り＝次球は自動でnullに戻る）。</summary>
    public PitchBattingOverride? ConsumePendingPitchBattingOverride()
    {
        var v = _pendingPitchBattingOverride;
        _pendingPitchBattingOverride = null;
        return v;
    }

    /// <summary>1球の守備上書き（配球/ギア/陣形/バントシフト）が予約されたまま残っているか。読むだけ（issue #2998）。</summary>
    public bool HasPendingPitchDefenseOverride =>
        _pendingPitchPolicy is not null || _pendingPitchGear is not null || _pendingPitchInfield is not null
        || _pendingPitchOutfield is not null || _pendingPitchBuntShift is not null;

    /// <summary>予約された守備上書き（配球/ギア/陣形）を読み出して消費する（1球限り）。</summary>
    public (PitchPolicy? Policy, Pitching.PitcherGear? Gear, DefenseDepth? Infield, DefenseDepth? Outfield, bool? BuntShift)
        ConsumePendingPitchDefenseOverride()
    {
        var v = (_pendingPitchPolicy, _pendingPitchGear, _pendingPitchInfield, _pendingPitchOutfield, _pendingPitchBuntShift);
        _pendingPitchPolicy = null;
        _pendingPitchGear = null;
        _pendingPitchInfield = null;
        _pendingPitchOutfield = null;
        _pendingPitchBuntShift = null;
        return v;
    }

    /// <summary>
    /// いま見えている守備（brain の指示＋常時方針＋まだ消費していない1球の予約）。相手の采配AIに見せる読み口（issue #2465）で、
    /// 予約は消費しない＝乱数も状態も動かさない。
    /// </summary>
    public DefensiveTactics PreviewDefense(DefensiveTactics d)
    {
        d = ApplyStandingDefense(d);
        if (_pendingPitchInfield is null && _pendingPitchOutfield is null && _pendingPitchBuntShift is null) return d;
        return d with
        {
            Infield = _pendingPitchInfield ?? d.Infield,
            Outfield = _pendingPitchOutfield ?? d.Outfield,
            BuntShift = _pendingPitchBuntShift ?? d.BuntShift,
        };
    }

    // ===== プレイヤーの采配指示（2026-07-31・采配カードの拡充）=====
    // 寿命が2種類ある。①「解除するまで続く方針」＝打席頭で毎回読むだけ（消費しない） ②「その場の1手」＝
    // 読んだら消える。エンジンの既存モデル（守備指示＝常時設定 / 1球指示＝使い捨て）にそのまま重ねている。
    // どれも未設定なら読み取りだけでRNGを1発も引かない＝バッチ実行と完全一致（統計帯・digest不変）。

    /// <summary>打撃姿勢（解除するまで継続）。既定 Normal＝従来と完全一致。</summary>
    public BattingApproach BattingApproach { get; private set; } = BattingApproach.Normal;

    /// <summary>打撃姿勢を設定する（<see cref="BattingApproach.Normal"/> で解除）。</summary>
    public void SetBattingApproach(BattingApproach v) => BattingApproach = v;

    private PitchPolicy? _standingPolicy;
    private Pitching.PitcherGear? _standingGear;
    private DefenseDepth? _standingInfield;
    private DefenseDepth? _standingOutfield;
    private bool? _standingBuntShift;

    /// <summary>守備の常時方針（配球・ギア・内野/外野の深さ・バントシフト）。null の項目は brain の判断のまま。
    /// 画面は高速モードの間だけ使う（采配窓が開かず、1球の口を予約し直せないため。issue #2466）。</summary>
    public void SetStandingDefense(PitchPolicy? policy, Pitching.PitcherGear? gear,
        DefenseDepth? infield, DefenseDepth? outfield, bool? buntShift = null)
    {
        _standingBuntShift = buntShift;
        _standingPolicy = policy;
        _standingGear = gear;
        _standingInfield = infield;
        _standingOutfield = outfield;
    }

    /// <summary>
    /// brain が返した守備指示へ常時方針を上書きする（打席頭。指定のある項目だけ差し替える）。
    /// 敬遠は brain の判断をそのまま通す＝プレイヤーの方針カードとは別の軸。
    /// </summary>
    public DefensiveTactics ApplyStandingDefense(DefensiveTactics d)
    {
        if (_standingPolicy is null && _standingGear is null
            && _standingInfield is null && _standingOutfield is null && _standingBuntShift is null) return d;
        return d with
        {
            Policy = _standingPolicy ?? d.Policy,
            Gear = _standingGear ?? d.Gear,
            Infield = _standingInfield ?? d.Infield,
            Outfield = _standingOutfield ?? d.Outfield,
            BuntShift = _standingBuntShift ?? d.BuntShift,
        };
    }

    /// <summary>
    /// 際どい所（旧名くさい所・issue #872）をプレイヤーが押したか。ほかの構えと同じく<b>解除するまで続く</b>
    /// （2026-11-23 オーナー判断・issue #1473。以前は打席の確定でエンジンが下ろしていた）。未設定ならフィールド読み取りだけでRNG非消費。
    /// </summary>
    public bool PitchAround { get; private set; }

    /// <summary>際どい所を入れる／解く。</summary>
    public void SetPitchAround(bool on) => PitchAround = on;

    /// <summary>
    /// ゴロゴー（issue #3521）: 内野ゴロなら三塁走者が必ずホームへ走る。その打席の間だけ続き、打席が終わるとエンジンが下ろす。
    /// </summary>
    public bool ContactPlay { get; private set; }

    /// <summary>ゴロゴーを入れる／解く。</summary>
    public void SetContactPlay(bool on) => ContactPlay = on;

    private readonly Queue<bool> _recentTakeOrders = new();

    /// <summary>2ストライク前の1球ごとに、見送りの指示（待て・待球策）が出ていたかを控える（issue #3687。相手に気づかれるかの材料）。</summary>
    public void NoteTakeOrder(bool ordered, int window)
    {
        _recentTakeOrders.Enqueue(ordered);
        while (_recentTakeOrders.Count > window) _recentTakeOrders.Dequeue();
    }

    /// <summary>見送りの指示が続いていて、相手バッテリーに気づかれているか（この球より前の球だけで決める）。</summary>
    public bool TakeOrdersNoticed(int count)
    {
        var n = 0;
        foreach (var ordered in _recentTakeOrders) if (ordered) n++;
        return n >= count;
    }

    /// <summary>狙い球（issue #3683）。その打席の間だけ続き、2ストライクになるか打席が終わるとエンジンが下ろす。</summary>
    public PitchSit PitchSit { get; private set; } = PitchSit.None;

    /// <summary>狙い球を入れる／解く（<see cref="PitchSit.None"/>）。</summary>
    public void SetPitchSit(PitchSit v) => PitchSit = v;

    private OffensiveSign? _pendingOffensiveSign;

    /// <summary>次の打席の攻撃サインを予約する（エンドラン等）。null=解除。1打席限り。</summary>
    public void SetPendingOffensiveSign(OffensiveSign? v) => _pendingOffensiveSign = v;

    /// <summary>予約された攻撃サインを読み出して消費する（1打席限り）。</summary>
    public OffensiveSign? ConsumePendingOffensiveSign()
    {
        var v = _pendingOffensiveSign;
        _pendingOffensiveSign = null;
        return v;
    }

    private StartType? _pendingSteal;
    private StealTarget _pendingStealTarget = StealTarget.Second;

    /// <summary>次の1球で盗塁を試みる（<paramref name="start"/> null=解除）。</summary>
    public void SetPendingSteal(StartType? start, StealTarget target)
    {
        _pendingSteal = start;
        _pendingStealTarget = target;
    }

    /// <summary>予約された盗塁を読み出して消費する（1球限り）。</summary>
    public (StartType Start, StealTarget Target)? ConsumePendingSteal()
    {
        if (_pendingSteal is not { } start) return null;
        var target = _pendingStealTarget;
        _pendingSteal = null;
        _pendingStealTarget = StealTarget.Second;
        return (start, target);
    }

    /// <summary>伝令の残回数（攻守各3回, §3）。延長は回の頭で <see cref="ResetExtraInningTimeouts"/> が1へ置き直す。</summary>
    public int OffenseTimeoutsLeft { get; private set; } = TimeoutsPerGame;
    public int DefenseTimeoutsLeft { get; private set; } = TimeoutsPerGame;

    /// <summary>伝令の枠（規定回まで）＝攻守それぞれ1試合3回（特別規則 15(2)①(3)①）。</summary>
    public const int TimeoutsPerGame = 3;
    /// <summary>延長回の伝令の枠＝1イニングにつき1回（特別規則 15(2)②(3)②）。</summary>
    public const int TimeoutsPerExtraInning = 1;

    /// <summary>
    /// 延長回の頭で伝令の残りを攻守とも1にする（高校野球特別規則 15(2)②(3)②「延長回に入った場合は、
    /// それ以前の回数に関係なく、1イニングにつき1回だけ」）。9回までの残りも、延長の回で使わなかった分も
    /// 次へ持ち越さない＝足し込まずに代入する（旧実装は +1 で、使わずに延長へ入ると4回・5回と増えていた）。
    /// </summary>
    public void ResetExtraInningTimeouts()
    {
        OffenseTimeoutsLeft = TimeoutsPerExtraInning;
        DefenseTimeoutsLeft = TimeoutsPerExtraInning;
    }

    public bool TryUseOffenseTimeout()
    {
        if (OffenseTimeoutsLeft <= 0) return false;
        OffenseTimeoutsLeft--;
        return true;
    }

    public bool TryUseDefenseTimeout()
    {
        if (DefenseTimeoutsLeft <= 0) return false;
        DefenseTimeoutsLeft--;
        return true;
    }

    /// <summary>伝令の効果窓（残り打席数）。効いている間はプレッシャー負補正を緩和。</summary>
    public int OffenseCalmPa { get; private set; }
    public int DefenseCalmPa { get; private set; }
    /// <summary>いま効いている攻撃／守備伝令の伝令役（issue #716）。null＝伝令役なし（記録員が走る・係数1.0）。</summary>
    public Player? OffenseMessenger { get; private set; }
    public Player? DefenseMessenger { get; private set; }
    /// <summary>
    /// 伝令役が出したときにベンチに居たか（issue #2305）。主将の上乗せ（#860 B）はベンチの主将にだけ付ける＝
    /// スタメン（DH を含む）の主将が伝令に行くときは普通の伝令役（上限 1.4）。「スタメンなら全員の底上げ、
    /// ベンチなら伝令で大きく効く」を保つ（オーナー決定 2026-12-12）。伝令役なしは false。
    /// </summary>
    public bool OffenseMessengerFromBench { get; private set; }
    public bool DefenseMessengerFromBench { get; private set; }
    /// <summary>
    /// 伝令役がベンチの主将か（主将の上乗せを付けるか）。出した時点で本人判定まで済ませて持つ。
    /// 控えを出場させるときは守備位置の写しを作るので、退いた選手は <see cref="Captain"/> と参照が一致しない。
    /// そのため参照比較でなく <see cref="IsSamePerson"/> で決める。
    /// </summary>
    public bool OffenseMessengerIsBenchCaptain { get; private set; }
    public bool DefenseMessengerIsBenchCaptain { get; private set; }
    private bool IsBenchCaptain(Player? messenger) =>
        messenger is not null && Captain is { } cap && !IsInPlay(messenger) && IsSamePerson(messenger, cap);
    public void StartOffenseCalm(int pa, Player? messenger = null)
    {
        OffenseCalmPa = Math.Max(OffenseCalmPa, pa);
        OffenseMessenger = messenger;
        OffenseMessengerFromBench = messenger is not null && !IsInPlay(messenger);
        OffenseMessengerIsBenchCaptain = IsBenchCaptain(messenger);
    }
    public void StartDefenseCalm(int pa, Player? messenger = null)
    {
        DefenseCalmPa = Math.Max(DefenseCalmPa, pa);
        DefenseMessenger = messenger;
        DefenseMessengerFromBench = messenger is not null && !IsInPlay(messenger);
        DefenseMessengerIsBenchCaptain = IsBenchCaptain(messenger);
    }
    public void TickOffenseCalm() { if (OffenseCalmPa > 0) OffenseCalmPa--; }
    public void TickDefenseCalm() { if (DefenseCalmPa > 0) DefenseCalmPa--; }

    /// <summary>投手の「動揺」（連続出塁で発生, §3）。伝令・イニング跨ぎ・継投、またはアウト累積の自然回復で解除。</summary>
    public bool PitcherRattled { get; private set; }
    private int _consecutiveBaserunners;
    private int _outsSinceRattled;

    /// <summary>
    /// rattledThreshold: 精神力込みの発生閾値（<see cref="Tactics.TacticsCoefficients.RattledThresholdFor"/>）。
    /// outsThisPa/recoveryOuts: 動揺中に無失点でアウトを積んだ数がrecoveryOutsに達すると自然回復（issue #73）。
    /// runsThisPa: その打席で入った得点（打席の途中の暴投・捕逸・重盗の生還も含む）。失点した打席は立ち直りに数えず、積んだアウトも数え直す（issue #2985）。
    /// </summary>
    public void NotePitchingResult(PlateAppearanceResult r, int rattledThreshold, int outsThisPa, int recoveryOuts,
        int runsThisPa = 0)
    {
        // 打者が生きてアウトが増えなかった打席（野選の全員セーフ・振り逃げ）も出塁（#2998）。
        if (r.IsHit() || r is PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch
            or PlateAppearanceResult.ReachedOnError || outsThisPa == 0)
        {
            _consecutiveBaserunners++;
            if (_consecutiveBaserunners >= rattledThreshold) PitcherRattled = true;
            _outsSinceRattled = 0;
        }
        else
        {
            _consecutiveBaserunners = 0;
            if (PitcherRattled && runsThisPa > 0)
            {
                _outsSinceRattled = 0;
            }
            else if (PitcherRattled)
            {
                _outsSinceRattled += outsThisPa;
                if (_outsSinceRattled >= recoveryOuts) ClearRattled();
            }
        }
    }

    /// <summary>
    /// 伝令の効き目に使う監督の采配能力（issue #714）。チームに明示があればそれ、無ければ采配AI
    /// （敵AI・スキップ後の委任）の采配能力、それも無ければ <paramref name="neutral"/>。
    /// </summary>
    public int TimeoutSense(int neutral)
        => _team.ManagerTacticalSense
           ?? (Tactics as AiTacticsBrain)?.Profile.TacticalSense
           ?? neutral;

    /// <summary>
    /// 守備としてこちらの作戦（スクイズ・盗塁）を読む力の倍率（issue #1490）。采配AI（敵AI・スキップ後の委任）なら
    /// 采配能力とティアで変わり、プレイヤー自身の采配・標準采配は常に1.0（従来どおり）。
    /// </summary>
    public double ReadMultiplier => (Tactics as AiTacticsBrain)?.ReadMultiplier ?? 1.0;

    /// <summary>場面ジャンプ（設計書17 §3.4）で「動揺した状態で始める」ための注入口。連続出塁の数え直しは0から。</summary>
    public void StartRattled()
    {
        PitcherRattled = true;
        _consecutiveBaserunners = 0;
        _outsSinceRattled = 0;
    }

    public void ClearRattled()
    {
        PitcherRattled = false;
        _consecutiveBaserunners = 0;
        _outsSinceRattled = 0;
    }

    /// <summary>
    /// プレッシャー負補正の緩和量（0〜1）: ムードメーカーの在場（設計書10）＋伝令の効果窓（§3）。
    /// offense=true なら攻撃側（打者へ）、false なら守備側（投手へ）。
    /// 主将の常時効果（§8.1）は<see cref="CaptainPresenceMultiplier"/>に一本化した（issue #860・2026-11-10 監督決定。
    /// 負側だけに効く緩和では精神力50以上の選手に無風だったため、全員にかかる正の倍率へ置き換えた）。
    /// </summary>
    public double MitigationFor(bool offense, TacticsCoefficients c, SkillCoefficients? skills = null)
    {
        var m = MoodmakerMitigation(skills);
        if (offense && OffenseCalmPa > 0) m += c.TimeoutMitigation;
        if (!offense && DefenseCalmPa > 0) m += c.TimeoutMitigation;
        return Math.Min(1.0, m);
    }

    /// <summary>
    /// ムードメーカー（設計書10）の緩和量。出場中（投手 or 守備でフィールドに立っている）の誰か1人でも
    /// 保有していれば加算する。主将の統率力とは別枠＝複数人保有していても加算は1回だけ。
    /// </summary>
    private double MoodmakerMitigation(SkillCoefficients? skills)
    {
        if (skills is null) return 0.0;
        if (CurrentPitcher.Skills.Has(Skill.Moodmaker)) return skills.MoodmakerMitigationBonus;
        for (var i = 0; i < 9; i++)
        {
            if (_usesDh && i == _dhSlot) continue;
            if (!_usesDh && i == _pitcherSlot) continue;
            if (_lineup[i].Skills.Has(Skill.Moodmaker)) return skills.MoodmakerMitigationBonus;
        }
        return 0.0;
    }

    /// <summary>主将（§8）。null=不在。伝令役の人選（issue #716/#860 B）で「伝令役が主将か」を見るのに使う。</summary>
    public Player? Captain => _team.Captain;

    /// <summary>
    /// 主将の常時底上げ倍率（issue #860 A・設計書09 §8.1）。チーム全員の実効能力（打者=ミート／投手=制球）に
    /// 常時掛かる＝1以上。退場すると<see cref="IsOnField"/>がfalseになり次の打席から即ベンチ扱いに落ちる。
    /// 統率力 = 統率傾向×精神力/100（0〜100）。不在なら1.0（恒等）。
    /// スキル「精神的支柱」（設計書10）を持つ主将は上乗せが拡大する（設計書09 §8 の統率力寄与）。
    /// </summary>
    public double CaptainPresenceMultiplier(TacticsCoefficients c, SkillCoefficients? skills = null)
    {
        var cap = _team.Captain;
        if (cap is null) return 1.0;
        var power = Season.CaptainSelector.LeadershipPower(cap, _abilityDelta);
        var presence = IsOnField(cap) ? 1.0 : c.CaptainBenchFactor;
        var pillar = cap.Skills.Has(Skill.SpiritualPillar)
            ? (skills ?? new SkillCoefficients()).SpiritualPillarCaptainFactor
            : 1.0;
        return 1.0 + power * c.CaptainPresencePerPower * presence * pillar;
    }

    private bool IsOnField(Player p)
    {
        if (IsSamePerson(p, CurrentPitcher)) return true; // 守備位置の書き換え後の実体でも本人とみなす（#2527）
        for (var i = 0; i < 9; i++)
        {
            // DHも試合に出ている＝底上げは満額（issue #2986・オーナー決定 2026-12-25）。伝令は別（#2305）。
            if (!_usesDh && i == _pitcherSlot) continue; // 投手枠は現投手で判定済み
            if (IsSamePerson(_lineup[i], p)) return true;
        }
        return false;
    }

    /// <summary>
    /// このチームの投手疲労係数（issue #55, 監督傾向, 決定4: B-1）＝試合の係数に継投の余裕の倍率を掛けたもの
    /// （<see cref="Team.FatigueFor"/>。issue #1047）。GameEngine は継投判定・実効能力の算出でこれを使う。
    /// </summary>
    public FatigueCoefficients FatigueFor(FatigueCoefficients contextFatigue) => _team.FatigueFor(contextFatigue);

    /// <summary>ギア重み込みの実効消費球数（設計書02 §1.1e-f）。疲労判定はこちらを使う。</summary>
    public double FatiguePitches { get; private set; }

    /// <summary>
    /// スタミナ残量（1=満タン、0=目安投球数を使い切った）。継投の目安として見せるための観測値で、
    /// 実際の継投判定は <see cref="PitchingFatigue.ShouldRelieve"/>（目安投球数＋マージン。ハードキャップ撤廃, issue #356）が行う。
    /// </summary>
    private double StaminaRemainingOf(Player pitcher, double fatiguePitches)
    {
        var stamina = EffectiveBaseStamina(pitcher);
        if (stamina <= 0) return 0.0;
        var remaining = 1.0 - fatiguePitches / stamina;
        return remaining < 0.0 ? 0.0 : remaining > 1.0 ? 1.0 : remaining;
    }

    // ===== 試合間の回復モデル（設計書02 §1.1e-2, issue #41 本流配線） =====
    private IReadOnlyDictionary<Player, double>? _pitchRecovery;

    /// <summary>
    /// 大会台帳（<see cref="Nation.Tournaments.TournamentPitchLedger"/>）から求めた実効目安投球数を注入する
    /// （<see cref="GameEngine.NewProgress"/> から。null/未登録の投手は素の <c>Pitching.StaminaPitches</c> のまま
    /// ＝一発トーナメント序盤・Balance CLI 等は従来挙動と完全一致）。選手能力そのもの
    /// （<see cref="Players.PitcherAttributes.StaminaPitches"/>）は書き換えない。
    /// </summary>
    public void SetPitchRecovery(IReadOnlyDictionary<Player, double>? effectiveStaminaPitches)
        => _pitchRecovery = effectiveStaminaPitches;

    // ===== 気温による実効目安球数の縮小（design-05, issue #1071） =====
    private double _weatherStaminaFactor = 1.0;

    /// <summary>
    /// 気温による実効目安球数の倍率（<see cref="WeatherModel.StaminaPitchFactor"/>・<see cref="GameEngine.NewProgress"/>
    /// から試合開始時に一度だけ注入）。既定1.0＝従来挙動と完全一致（Weather null/無効/屋内は常にこちら）。
    /// </summary>
    public void SetWeatherStaminaFactor(double factor) => _weatherStaminaFactor = factor;

    /// <summary>
    /// その投手の実効目安投球数（気温による縮小を反映済みの、素の目安投球数）。これを縮めるだけで、バテ始め（OnsetRatio）・
    /// 目安到達時の低下量・<see cref="PitchingFatigue.ShouldRelieve"/>（継投判断）が同じ式で全部ついてくる（issue #1071）。
    ///
    /// <para>連戦の消耗（<see cref="SetPitchRecovery"/>）は、ここ（タンクの大きさ）では縮めず、初登板の開始時に
    /// <see cref="RecoveryDeficitPitches"/> ぶんの疲れを最初から積む形で表す（issue #2060・2026-12-07 オーナー決定 A2）。
    /// 目安・継投・投げすぎの故障に届く球数は今までと同じで、スタミナバーと球の落ち始めだけが開始時から欠ける。</para>
    /// </summary>
    public double EffectiveBaseStamina(Player pitcher) => pitcher.Pitching.StaminaPitches * _weatherStaminaFactor;

    /// <summary>
    /// 連戦で戻りきっていない分[実効消費球数]（issue #2060）＝(素の目安 − 回復モデルの実効目安)×気温の倍率。初登板の開始時の疲れ。
    /// 回復の注入が無い・十分に休んだ投手は0（＝今と1ビットも同じ）。
    /// </summary>
    public double RecoveryDeficitPitches(Player pitcher)
    {
        // 守備位置を書き換えた選手（Rekey）も元の選手のキーで引く（issue #2091 で見つけた・調子と同じ穴）。
        if (_pitchRecovery is null || !_pitchRecovery.TryGetValue(KeyOf(pitcher), out var effective)) return 0.0;
        var deficit = (pitcher.Pitching.StaminaPitches - effective) * _weatherStaminaFactor;
        return deficit > 0.0 ? deficit : 0.0;
    }

    /// <summary>
    /// 試合開始時の先発投手に、連戦で戻りきっていない分の疲れを積む（issue #2060）。<see cref="SetPitchRecovery"/>・
    /// <see cref="SetWeatherStaminaFactor"/> の後に1回だけ呼ぶ（<see cref="GameEngine"/> の試合開始）。継投で上がる投手は
    /// 初登板のとき <see cref="LoadStintOf"/> が同じ量を積む。
    /// </summary>
    public void BeginWithRecoveryDeficit()
    {
        if (PitchesThrown == 0 && FatiguePitches == 0.0) FatiguePitches = RecoveryDeficitPitches(CurrentPitcher);
    }

    // ===== 試合限りの好不調 dayForm（設計書02 §3.3b, issue dayform-dictionary-shared-across-teams） =====
    private IReadOnlyDictionary<Player, double>? _dayForm;

    /// <summary>
    /// 当日の出来（<see cref="GameEngine.NewProgress"/> の抽選結果）を注入する。<see cref="_pitchRecovery"/>
    /// と同じ理由でチームごとに別辞書にする＝ <see cref="Player"/> が値等価の record なので、両チームを
    /// 1本の辞書へ merge すると別校の選手が偶然全属性一致したとき同一キーに潰れかねない
    /// （校内は背番号が一意なので同一チーム内では衝突しない）。
    /// </summary>
    public void SetDayForm(IReadOnlyDictionary<Player, double> dayForm) => _dayForm = dayForm;

    /// <summary>当日の出来を引く（途中出場等で未登録なら0=平常）。守備位置を書き換えた選手（<see cref="Rekey"/>）は
    /// 元の選手のキーで引く＝入れ替え・コンバートの後も同じ出来のまま（issue #2091 で見つけた: 入れ替えると0に戻っていた）。</summary>
    public double DayFormOf(Player p)
        => _dayForm is not null && _dayForm.TryGetValue(KeyOf(p), out var v) ? v : 0.0;

    /// <summary>球数を加算。staminaWeight はギア「飛ばす/流す」の消耗倍率（既定1.0＝Normal）。</summary>
    public void AddPitches(int pitches, double staminaWeight = 1.0)
        => AddPitchesWithFatigue(pitches, pitches * staminaWeight);

    /// <summary>球数と、ギアの消耗を掛けた球数を別々に加算する（打席の途中でギアが変わったとき。issue #2461）。</summary>
    public void AddPitchesWithFatigue(int pitches, double fatiguePitches)
    {
        PitchesThrown += pitches;
        FatiguePitches += fatiguePitches;
    }

    // ===== 球数制限（設計書05 §1.3, 現代ルール。既定は上限なしで無効） =====
    private IReadOnlyDictionary<Player, int>? _priorWeekPitches;
    private int _weeklyPitchLimit = int.MaxValue;

    /// <summary>週の球数上限と持ち越し球数を設定（GameEngine.Play から注入。null/上限なしで無効）。</summary>
    public void SetWeeklyPitchBudget(int limit, IReadOnlyDictionary<Player, int>? priorWeekPitches)
    {
        _weeklyPitchLimit = limit;
        _priorWeekPitches = priorWeekPitches;
    }

    /// <summary>その投手の週間累計球数（持ち越し＋当試合の記録球数）。</summary>
    public int WeeklyPitchesFor(Player pitcher)
    {
        // 守備位置を書き換えた選手（登板時の Rekey）も元の選手のキーで引く（issue #2475）
        var key = KeyOf(pitcher);
        var prior = _priorWeekPitches is not null && _priorWeekPitches.TryGetValue(key, out var v) ? v : 0;
        var inGame = _pit.TryGetValue(key, out var a) ? a.Pitches : 0;
        return prior + inGame;
    }

    /// <summary>その選手が週の球数上限にまだ余裕があるか（上限なしは常に真・issue #2476）。</summary>
    public bool HasWeeklyPitchRoom(Player pitcher) => WeeklyPitchesFor(pitcher) < _weeklyPitchLimit;

    /// <summary>
    /// 手動の継投で sub を投手に指名してよいか（オーナー決定 2026-12-23・issue #2476）。週の上限に達した選手は、控えでも
    /// 守備に就いている選手でも指名できない。ただし候補（<see cref="ReliefRankingCandidates"/>＝控え全員＋在フィールドの野手）が
    /// 全員上限に達しているときだけは、試合を止めないため誰でも指名できる。
    /// </summary>
    public bool MayNominateAsPitcher(Player sub)
        => HasWeeklyPitchRoom(sub) || !ReliefRankingCandidates.Any(HasWeeklyPitchRoom);

    /// <summary>現投手が球数上限に達したか（達したら次打者は投げられない＝継投必須）。</summary>
    public bool CurrentPitcherAtWeeklyLimit() => WeeklyPitchesFor(EffectiveMoundPitcher()) >= _weeklyPitchLimit;

    /// <summary>
    /// 次に投げる投手。非DHで今の投手が代打・代走で退いていて、投手の打順枠に別の選手が居れば、
    /// 守備に就く半回の頭でマウンドへ上がるその選手（<see cref="TakeMoundFromPinchHitter"/> と同じ条件・issue #2477）。
    /// 退いた投手の球数で強制交代を立てないための読み替えで、状態は変えない。
    /// </summary>
    public Player EffectiveMoundPitcher()
    {
        if (_usesDh || !IsRetired(CurrentPitcher)) return CurrentPitcher;
        var occupant = _lineup[_pitcherSlot];
        if (KeyOf(occupant).Equals(KeyOf(CurrentPitcher)) || IsRetired(occupant)) return CurrentPitcher;
        return occupant;
    }

    /// <summary>
    /// その投手の<b>持ち越し</b>球数（当試合ぶんを含まない）。HUD が「残り球数」を出すための観測値で、
    /// 当試合ぶんは <see cref="LivePitcherToday.Pitches"/>＋PendingPitches として別に出ているため
    /// ここで足さない（足すと UI 側で二重に数える）。
    /// </summary>
    public int PriorWeekPitchesOf(Player pitcher)
        => _priorWeekPitches is not null && _priorWeekPitches.TryGetValue(KeyOf(pitcher), out var v) ? v : 0;

    /// <summary>
    /// 控えが残っていれば継投する（既定の指名ラッパ）。動揺はリセット。
    /// 採るのは<b>名簿順（背番号順）で最初の「投手として置かれた控え」</b>＝控えを二分していた頃の先頭と同じ選手。
    /// 投手枠の控えが尽きたら名簿先頭の控えが緊急登板する（#93: 内部の投/野区分でゲートしない）。
    /// </summary>
    public bool TryChangePitcher()
    {
        if (_reserves.Count == 0) return false;
        // 週の上限に達した控えは飛ばす。全員が達していれば従来の順（試合を止めない・issue #2476）。
        foreach (var p in _reserves)
            if (p.Position == FieldPosition.Pitcher && HasWeeklyPitchRoom(p)) return ChangePitcherTo(p);
        foreach (var p in _reserves)
            if (HasWeeklyPitchRoom(p)) return ChangePitcherTo(p);
        foreach (var p in _reserves)
            if (p.Position == FieldPosition.Pitcher) return ChangePitcherTo(p);
        return ChangePitcherTo(_reserves[0]);
    }

    /// <summary>
    /// 控えの任意の選手を指名して継投する（設計書09 §6・プレイヤー采配の継投）。
    /// 控えに sub が居なければ false（＝既に登板済み／退場済みは指名できない＝リエントリー禁止）。
    /// 動揺はリセット（新しい投手は落ち着いて入る）。
    /// </summary>
    public bool ChangePitcherTo(Player sub)
    {
        if (!_reserves.Contains(sub)) return false;
        // 代打で退いた投手が居るまま継投しない（リエントリー禁止・issue #2477）。先に代打の選手をマウンドへ上げる。
        TakeMoundFromPinchHitter();
        LeaveBench(sub);
        // 退いた投手は再登板できない（リエントリー禁止）。非DHでは打順からも外れる。
        var outgoing = CurrentPitcher;
        // 実況上の区別は「控えから出たか／守備に就いていた者が回ったか」。ここは常に控えからの登板。
        // 大谷ルール（issue #2330）: DH にまだ居れば打順に残る（退場させない）。マウンドには戻れない。両方の役を退いたら退場。
        if (!(TwoWayStillPitching && TwoWayStillBatting)) Retire(KeyOf(outgoing));
        // 誰が上がっても本人の投手能力で投げる（#381。旧実装はここで潜在能力を詰め替えていた）。
        // 守備位置は「投手」へ揃える。控えの本来の守備位置（中堅など）のまま打順へ入れると、
        // 打順の守備位置が重複して守備位置から打順を引く側（交代パネルの打順表）が同じ選手を2行出す（issue #1063）。
        CurrentPitcher = Rekey(sub, sub.AtPosition(FieldPosition.Pitcher));
        // 非DH制では投手は打順内。新投手を投手スロットへ反映（打者としても入れ替わる）。
        if (!_usesDh) _lineup[_pitcherSlot] = CurrentPitcher;
        // 球数・疲労は選手単位（issue #235）。退場した投手は戻れないので従来と同じ見え方になる。
        SaveStintOf(outgoing);
        LoadStintOf(CurrentPitcher);
        PitcherChanges++;
        LastPitchingChange = new PitchingChangeOutcome(
            PitchingChangeKind.ReserveRelief,
            outgoing.Name, outgoing.UniformNumber, outgoing.SourceId,
            CurrentPitcher.Name, CurrentPitcher.UniformNumber, CurrentPitcher.SourceId,
            null, null, 0, null);
        ClearRattled();
        return true;
    }

    /// <summary>
    /// 攻撃中に投手へ代打・代走を送っていたら、守備に就く半回の頭でその選手がそのまま投手に就く（issue #1052）。
    /// 非DHで、今の投手が退場済み（代打・代走で退いた）かつ投手の打順に別の選手が入っているときだけ動く。
    /// 代打は退いた投手の守備位置（投手）を引き継いで入っているので、マウンドへ上げるのは「今の投手」の付け替えだけ。
    /// 回の頭から別の投手にするなら、この後の継投判断（<see cref="ChangePitcherTo"/> 等）がこの選手を退かせる。
    /// 乱数を使わない。成立したら true（<see cref="LastPitchingChange"/> を更新）。
    /// </summary>
    public bool TakeMoundFromPinchHitter()
    {
        if (_usesDh || !IsRetired(CurrentPitcher)) return false;
        var occupant = _lineup[_pitcherSlot];
        if (KeyOf(occupant).Equals(KeyOf(CurrentPitcher)) || IsRetired(occupant)) return false;
        var outgoing = CurrentPitcher;
        var mound = occupant.Position == FieldPosition.Pitcher
            ? occupant
            : Rekey(occupant, occupant.AtPosition(FieldPosition.Pitcher));
        _lineup[_pitcherSlot] = mound;
        CurrentPitcher = mound;
        SaveStintOf(outgoing);
        LoadStintOf(mound);
        PitcherChanges++;
        LastPitchingChange = new PitchingChangeOutcome(
            PitchingChangeKind.ReserveRelief,
            outgoing.Name, outgoing.UniformNumber, outgoing.SourceId,
            mound.Name, mound.UniformNumber, mound.SourceId,
            null, null, 0, null);
        ClearRattled();
        return true;
    }

    /// <summary>まだ使っていない控え（名簿順＝背番号順）。交代UIの指名候補。</summary>
    public IReadOnlyList<Player> AvailableReserves => _reserves;

    /// <summary>この試合の名簿（出場中・控え・退いた選手）から引く。校内IDがあればIDで、無ければ名前で。</summary>
    public Player? FindOnRoster(int? sourceId, string name)
    {
        Player? byName = null;
        foreach (var p in Nation.StrengthTeamFactory.AllPlayers(_team))
        {
            if (sourceId is { } id && p.SourceId == id) return p;
            if (byName is null && p.Name == name) byName = p;
        }
        return byName;
    }

    private void Retire(Player key)
    {
        if (_retired.Add(key)) _retiredOrder.Add(key);
    }

    /// <summary>この試合の怪我の記録（<see cref="GameProgress.Injuries"/>）を結ぶ。伝令役の候補から怪我で退いた選手を外すのに使う（観測専用）。</summary>
    internal void BindMatchInjuries(IReadOnlyList<MatchInjuryEvent> injuries) => _matchInjuries = injuries;

    /// <summary>この試合で怪我をした選手か（<see cref="GameResult.Injuries"/> に積む試合中の怪我。試合前から故障中は含まない）。</summary>
    public bool WasInjuredThisMatch(Player p)
    {
        foreach (var e in _matchInjuries)
        {
            if (e.TeamName != Name) continue;
            if (e.PlayerSourceId is int id && p.SourceId is int pid ? id == pid
                : e.PlayerName == p.Name && e.PlayerNumber == p.UniformNumber) return true;
        }
        return false;
    }

    /// <summary>
    /// 伝令役の候補（設計書09 §3・issue #1736）＝ベンチに居る選手。未出場の控え（<see cref="AvailableReserves"/>・先頭）に続けて、
    /// 交代で退いた選手を退いた順に並べる。控えを先頭に置くので、控えの添字だけで記録された従来の決定列は同じ人を指す。
    /// 出場中の選手と、この試合で怪我をして退いた選手は入らない（試合前から故障中の選手は入る）。
    /// </summary>
    public IReadOnlyList<Player> MessengerCandidates
    {
        get
        {
            if (_retiredOrder.Count == 0) return _reserves;
            var list = new List<Player>(_reserves);
            foreach (var p in _retiredOrder)
            {
                if (IsInPlay(p) || WasInjuredThisMatch(p)) continue;
                list.Add(p);
            }
            return list;
        }
    }

    /// <summary>
    /// 攻守で決まる伝令役の候補（issue #2305）。<see cref="MessengerCandidates"/>（控え→退いた選手）の<b>後ろに</b>、
    /// 出場中でも伝令に出せるスタメンを足す＝控え・退いた選手の添字で記録された決定列（#718）は同じ人を指す。
    /// <list type="bullet">
    /// <item>攻撃伝令：打者本人（<see cref="PeekBatter"/>）と塁上の走者（<paramref name="runnersOnBase"/>）以外のスタメンを打順の順に。
    /// DH 制なら投手（打順に居ない）を最後に。</item>
    /// <item>守備伝令：DH の選手（守備の間はベンチに居る）。</item>
    /// </list>
    /// この試合で怪我をした選手は入らない。乱数は使わない。
    /// </summary>
    public IReadOnlyList<Player> MessengerCandidatesFor(bool asOffense, IEnumerable<Player>? runnersOnBase = null)
    {
        var list = new List<Player>(MessengerCandidates);
        void Add(Player p)
        {
            var k = KeyOf(p);
            if (!list.Contains(k) && !WasInjuredThisMatch(k)) list.Add(k);
        }
        if (asOffense)
        {
            var excluded = new HashSet<Player> { KeyOf(PeekBatter()) };
            if (runnersOnBase != null) foreach (var r in runnersOnBase) excluded.Add(KeyOf(r));
            foreach (var l in _lineup) if (!excluded.Contains(KeyOf(l))) Add(l);
            if (_usesDh && !excluded.Contains(KeyOf(CurrentPitcher))) Add(CurrentPitcher);
        }
        else if (_usesDh && !KeyOf(_lineup[_dhSlot]).Equals(KeyOf(CurrentPitcher)))
        {
            // 投手兼DH（大谷ルール）が投げている間は、DH＝マウンドにいる本人＝伝令には出せない（issue #2361）。
            Add(_lineup[_dhSlot]);
        }
        return list;
    }

    private bool IsInPlay(Player p)
    {
        if (KeyOf(CurrentPitcher).Equals(p)) return true;
        foreach (var l in _lineup) if (KeyOf(l).Equals(p)) return true;
        return false;
    }

    // ===== 約束の見張り（設計書04 §2.4）。PromiseGuard が null なら全部が従来の値をそのまま返す。 =====

    /// <summary>約束の見張り（自校の公式戦だけ。null＝見張らない）。</summary>
    public MatchPromiseGuard? PromiseGuard => _team.PromiseGuard;

    /// <summary>試合開始時の打順9人（交代の前）。</summary>
    public IReadOnlyList<Player> StartingLineup => _team.BattingOrder;

    /// <summary>試合開始時の打順（スタメン）に居たか。途中出場の選手は false（約束「代打を出さない」はスタメンの子だけ見る・issue #3065）。</summary>
    public bool StartedGame(Player? p) => StartedGame(_team.BattingOrder, p);

    /// <summary>スタメン一覧に選手が居るか（選手の同一性は <see cref="Player.SourceId"/>。無ければ名前＋背番号）。</summary>
    public static bool StartedGame(IReadOnlyList<Player> startingLineup, Player? p)
    {
        if (p is null) return false;
        foreach (var s in startingLineup)
        {
            if (p.SourceId is { } id && s.SourceId is { } sid) { if (id == sid) return true; }
            else if (s.Name == p.Name && s.UniformNumber == p.UniformNumber) return true;
        }
        return false;
    }

    /// <summary>采配AIに見せる控え＝途中から出すと約束を破る子を除いた控え（見張りが無ければ控えそのもの）。</summary>
    public IReadOnlyList<Player> EligibleReserves
    {
        get
        {
            if (_team.PromiseGuard is not { } g) return _reserves;
            var list = new List<Player>(_reserves.Count);
            foreach (var p in _reserves) if (!g.BlocksEntry(p)) list.Add(p);
            return list;
        }
    }

    /// <summary>采配AIに見せる継投の候補＝登板させると約束を破る子を除いた <see cref="ReliefRankingCandidates"/>。</summary>
    public IReadOnlyList<Player> EligibleReliefCandidates
    {
        get
        {
            var all = ReliefRankingCandidates;
            if (_team.PromiseGuard is not { } g) return all;
            var list = new List<Player>(all.Count);
            foreach (var p in all) if (!g.BlocksPitching(p)) list.Add(p);
            return list;
        }
    }

    /// <summary>
    /// 采配AIに見せる継投の候補（人選用）。<see cref="EligibleReliefCandidates"/> から、いま登板させても意味のない
    /// 野手を外す（issue #1742）: ①この回に投手から守備へ回ったばかりの選手（同じ回に投手へ戻して往復しない）、
    /// ②この試合で投げた疲れが持ち回しで残っていて、目安投球数に達している選手（戻した瞬間に、またはすぐ疲労の基本トリガー
    /// （<see cref="PitchingFatigue.ShouldRelieve"/>）に当たる＝目安＋マージンの手前で止める）、③この試合ですでに一度マウンドへ戻した選手。
    /// 外すだけで、残りの並びは変えない。
    /// </summary>
    public IReadOnlyList<Player> ReliefCandidatesForAi(FatigueCoefficients fatigue, int inning)
    {
        NoteInning(inning);
        var all = EligibleReliefCandidates;
        List<Player>? kept = null;
        for (var i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (IsSpentForMound(c, fatigue)) { kept ??= new List<Player>(all.Take(i)); continue; }
            kept?.Add(c);
        }
        var result = (IReadOnlyList<Player>)(kept ?? all);
        // 週の球数上限に達した選手は外す。残りが無ければ従来の並びに落とす（issue #2476）。
        if (_weeklyPitchLimit != int.MaxValue && result.Any(c => !HasWeeklyPitchRoom(c)))
        {
            var withRoom = result.Where(HasWeeklyPitchRoom).ToList();
            if (withRoom.Count > 0) return withRoom;
        }
        return result;
    }

    private bool IsSpentForMound(Player candidate, FatigueCoefficients fatigue)
    {
        if (_reserves.Contains(candidate)) return false;   // 控えはまだ投げていない
        if (_returnsToMound.GetValueOrDefault(KeyOf(candidate)) >= 1) return true;   // 一度戻した投手は、また降りたら戻さない
        if (_demotions.TryGetValue(KeyOf(candidate), out var d) && d.Inning == _inning && _inning > 0) return true;
        var asPitcher = candidate.AtPosition(FieldPosition.Pitcher);
        return _stint.TryGetValue(KeyOf(candidate), out var s)
               && PitchingFatigue.ShouldRelieve(asPitcher, s.Fatigue, fatigue, EffectiveBaseStamina(asPitcher) - fatigue.RelievePitchMargin);
    }

    // ===== 投手→野手→投手の往復（公認野球規則 5.10・issue #1742） =====
    // 投手が守備へ回った回に、同じ回で投手へ戻れるのは1度まで。回は呼び出し側が NoteInning で知らせる
    // （0＝知らされていない＝追跡しない。直接 TeamState を触るテスト・統計用の素組みは従来のまま）。
    private int _inning;
    private readonly Dictionary<Player, (int Inning, int Returns)> _demotions = new();

    /// <summary>この試合で一度マウンドを降りてから、また投手へ戻った回数（AI は一度戻した選手を再び戻さない＝往復の歯止め）。</summary>
    private readonly Dictionary<Player, int> _returnsToMound = new();

    /// <summary>いまの回を知らせる（往復の規則の判定用）。</summary>
    public void NoteInning(int inning) => _inning = inning;

    private void NoteDemotedToField(Player pitcher)
    {
        if (_inning <= 0) return;
        var key = KeyOf(pitcher);
        _demotions[key] = (_inning, _demotions.TryGetValue(key, out var d) && d.Inning == _inning ? d.Returns : 0);
    }

    /// <summary>
    /// 投野交代の②（旧投手退場＋ベンチ野手で補充）になるときの、補充に入るベンチ野手。①（両者残留）なら null（状態は変えない）。
    /// 空き守備を旧投手より明確に上手く守れる控えが居て、かつ旧投手を残す打撃的価値が低いときだけ入る。
    /// <see cref="PromoteFielderToMound"/> の判定と、同じ回の往復を断る事前の判定（<see cref="RefusesRoundTripDemotion"/>）が共有する。
    /// </summary>
    private Player? BenchBackfillFor(Player retiringPitcher, FieldPosition vacated, ReliefBackfillCoefficients backfill, bool allowBenchBackfill)
    {
        var benchFielder = allowBenchBackfill ? BestReserveDefender(vacated) : null;
        if (benchFielder is null) return null;
        // 旧投手が左投げで空き守備に就けないなら、差の条件を問わず控えで補充する（居なければ①へ落とす・issue #2479）。
        var retiringCannotFill = retiringPitcher.Throws == Players.Handedness.Left
            && Field.FieldPositions.IsRightThrowOnly(vacated);
        // 打撃平均は今の物差しの値（issue #1080）＝表示Lvに Δ を足して比べる。
        var battingDelta = (retiringPitcher.Contact + retiringPitcher.Power) / 2.0 + _abilityDelta - backfill.LeagueAverageBatting;
        var requiredMargin = backfill.BaseFieldingMargin + backfill.BattingRetentionWeight * battingDelta;
        return retiringCannotFill || benchFielder.FieldingAt(vacated) - retiringPitcher.FieldingAt(vacated) >= requiredMargin
            ? benchFielder : null;
    }

    /// <summary>
    /// 同じ回に投手へ戻った選手を、また守備へ回す交代は断る（公認野球規則 5.10(d) 原注・issue #3064）。
    /// 投手→野手→投手の後は、同じ回に他の守備位置へ就けない。守備へ回った投手を別の守備位置へ動かす入替（投手→野手→野手）は
    /// 規則どおり通す＝ここは「いまマウンドにいる投手が、この回に一度戻っている」ときだけ見る。
    /// いまの投手が退場して控えが補充に入る形（②）・DH 制で今の投手が退場する形は守備へ回らないので通す。
    /// 状態は変えない。
    /// </summary>
    private bool RefusesRoundTripDemotion(Player sub, bool starterToField, ReliefBackfillCoefficients backfill, bool allowBenchBackfill)
    {
        if (!CurrentPitcherReturnedThisInning()) return false;
        var fSlot = OnFieldReliefSlot(sub);
        if (fSlot < 0) return false;   // 控えからの継投＝いまの投手は退場する
        if (_usesDh) return starterToField;   // DH 制は先発を守備に残す形だけが守備へ回す
        return BenchBackfillFor(CurrentPitcher, _lineup[fSlot].Position, backfill, allowBenchBackfill) is null;
    }

    /// <summary>いまマウンドにいる投手が、この回に投手→野手→投手と戻ってきているか。</summary>
    private bool CurrentPitcherReturnedThisInning()
        => _inning > 0 && _demotions.TryGetValue(KeyOf(CurrentPitcher), out var d) && d.Inning == _inning && d.Returns >= 1;

    /// <summary>この回に投手から守備へ回って、すでにマウンドへ1度戻った選手は、同じ回に再び投手へ戻れない。</summary>
    private bool MayReturnToMound(Player onField)
        => _inning <= 0 || !_demotions.TryGetValue(KeyOf(onField), out var d) || d.Inning != _inning || d.Returns < 1;

    private void NoteReturnedToMound(Player onField, bool wasPitcher)
    {
        if (wasPitcher) _returnsToMound[KeyOf(onField)] = _returnsToMound.GetValueOrDefault(KeyOf(onField)) + 1;
        if (_inning > 0 && _demotions.TryGetValue(KeyOf(onField), out var d) && d.Inning == _inning)
            _demotions[KeyOf(onField)] = (d.Inning, d.Returns + 1);
    }

    /// <summary>
    /// 既定の継投（<see cref="TryChangePitcher"/>）の約束を守る版。見張りが無ければ従来とまったく同じ。
    /// 見張りがあれば、約束の子を飛ばして名簿順で控えの投手→控えの誰か、の順に選び、控えに投げられる子が
    /// いなければ守っている野手をマウンドへ回す（オーナー決定 2026-11-24「野手を投手に回してでも約束を守る」）。
    /// 野手は制球＋球速の高い順（緊急登板の目安。乱数は使わない）。誰もいなければ交代しない。
    /// </summary>
    public bool TryChangePitcherKeepingPromises(ReliefBackfillCoefficients? backfill = null)
    {
        if (_team.PromiseGuard is not { } g) return TryChangePitcher();
        foreach (var p in _reserves)
            if (p.Position == FieldPosition.Pitcher && !g.BlocksPitching(p) && HasWeeklyPitchRoom(p)) return ChangePitcherTo(p);
        foreach (var p in _reserves)
            if (!g.BlocksPitching(p) && HasWeeklyPitchRoom(p)) return ChangePitcherTo(p);
        foreach (var p in _reserves)
            if (p.Position == FieldPosition.Pitcher && !g.BlocksPitching(p)) return ChangePitcherTo(p);
        foreach (var p in _reserves)
            if (!g.BlocksPitching(p)) return ChangePitcherTo(p);

        var skip = _usesDh ? _dhSlot : _pitcherSlot;
        Player? best = null;
        var bestScore = double.MinValue;
        for (var i = 0; i < _lineup.Length; i++)
        {
            if (i == skip) continue;
            var f = _lineup[i];
            if (g.BlocksPitching(f) || IsBarredFromMound(f)) continue;
            var score = f.Pitching.Control + f.Pitching.MaxVelocityKmh;
            if (score > bestScore) { best = f; bestScore = score; }
        }
        // 控えから守備を補充しない＝現投手がその野手の守備位置へ回る（補充の控えが約束の子になりうるため）。
        return best is not null && RelieveWith(best, backfill, allowBenchBackfill: false);
    }

    /// <summary>
    /// 投手交代で指名できる全候補＝控え全員（issue #137: 誰でも投手として登板できる）。
    /// 添字は <see cref="ChangePitcherTo"/> 呼び出しの Player 引数解決に使う（SubstitutionCommands/GameReplay 共通）。
    /// </summary>
    public IReadOnlyList<Player> AvailablePitcherCandidates => _reserves;

    /// <summary>
    /// 継投人選のランキング候補（issue #209 Phase C）。控え全員（Phase B）に加え、
    /// <b>在フィールドのレギュラー野手</b>（現投手を除く打順の守備者）を含める。緊急登板で二刀流の主力を
    /// マウンドへ上げられるようにする。在フィールド野手を引くと守備に穴が開くため、実登板は
    /// <see cref="RelieveWith"/>→<see cref="PromoteFielderToMound"/> が投野交代で backfill する。
    /// DH制でも在フィールド野手を含める（issue #209 Phase C で DH の投野交代を実装済み。<see cref="PromoteFielderToMoundDh"/>
    /// が野手登板＝DH解除として backfill する）。除くのは非DHなら現投手スロット、DHならDHスロット（守備に就かない）。
    /// 返す要素は <see cref="_lineup"/> の実インスタンス（<see cref="RelieveWith"/> の参照一致判定に使う）。
    /// </summary>
    public IReadOnlyList<Player> ReliefRankingCandidates
    {
        get
        {
            var list = new List<Player>(_reserves.Count + 8);
            list.AddRange(_reserves);
            // 大谷ルールの試合（issue #2330）は野手の登板を受け付けない＝控えだけを候補にする。
            if (TwoWayRefusalFor(TwoWayOp.PromoteFielder) != TwoWayRefusal.None) return list;
            // 在フィールドの守備野手を横断候補に含める。非DHは現投手スロットを、DHはDHスロット（守備に就かない）を除く。
            // DHでは投手は打順外＝_lineup に居ないので、DHスロットを除けば残り8人がそのまま守備8人になる。
            // 降りた大谷ルールの先発は DH 解除で守備に就いていても候補に入れない（#2956）。
            var skip = _usesDh ? _dhSlot : _pitcherSlot;
            for (var i = 0; i < _lineup.Length; i++)
            {
                if (i != skip && !IsBarredFromMound(_lineup[i])) list.Add(_lineup[i]);
            }
            return list;
        }
    }

    /// <summary>
    /// 指名された投手で継投する（issue #209 Phase C の交代ルータ）。sub が在フィールドのレギュラー野手なら
    /// 投野交代（<see cref="PromoteFielderToMound"/>）で backfill し、控えからなら従来の
    /// <see cref="ChangePitcherTo"/>。参照一致で「今守備に就いている sub」を特定する。
    /// <paramref name="backfill"/> は在フィールド野手登板時の ①/② 判定係数（null＝既定）。
    /// <paramref name="allowBenchBackfill"/>=false なら②（ベンチ野手で補充）を選ばず、必ず①＝<b>現投手と守備位置を
    /// そのまま入れ替える</b>（issue #452）。プレイヤーが打順表の2枠を指してする明示操作は「誰が空き守備へ入るか」を
    /// エンジンの判定に委ねない＝画面の見込みと結果が必ず一致する。AIの継投は既定の true のまま＝帯不変。
    /// </summary>
    public bool RelieveWith(Player sub, ReliefBackfillCoefficients? backfill = null, bool allowBenchBackfill = true,
        bool starterToField = false)
    {
        // 受け付けない指名は何も変えずに断る（代打の選手をマウンドへ上げるのも、成立すると分かってから）。
        backfill ??= new ReliefBackfillCoefficients();
        if (!CanRelieveWith(sub, starterToField, allowBenchBackfill, backfill)) return false;
        var fSlot = OnFieldReliefSlot(sub);
        if (fSlot < 0) return ChangePitcherTo(sub);
        // 代打で退いた投手が居るまま継投しない（リエントリー禁止・issue #2477）。先に代打の選手をマウンドへ上げる。
        // 動くのは投手の打順枠だけ＝fSlot（投手の枠は対象外）は変わらない。
        TakeMoundFromPinchHitter();
        // 昇格に渡すのは打順の現物（古い実体の Position で空き守備を決めると別の位置を backfill する）。
        var onField = _lineup[fSlot];
        var wasPitcher = _stint.ContainsKey(KeyOf(onField));
        var ok = _usesDh
            ? PromoteFielderToMoundDh(onField, fSlot, backfill, allowBenchBackfill, starterToField)
            : PromoteFielderToMound(onField, fSlot, backfill, allowBenchBackfill);
        if (ok) NoteReturnedToMound(onField, wasPitcher);
        return ok;
    }

    /// <summary>
    /// <see cref="RelieveWith"/> がこの指名を受け付けるか（状態は変えない）。代打の選手を先にマウンドへ上げて交代ログへ積む
    /// <see cref="SubstitutionCommands"/> が、断られる継投でマウンドだけ変えてしまわないよう先に引く（issue #2477）。
    /// </summary>
    public bool CanRelieveWith(Player sub, bool starterToField = false, bool allowBenchBackfill = true,
        ReliefBackfillCoefficients? backfill = null)
    {
        if (IsBarredFromMound(sub)) return false;   // 降りた大谷ルールの先発は DH 解除後も再登板できない（#2956）
        var fSlot = OnFieldReliefSlot(sub);
        if (fSlot < 0) return _reserves.Contains(sub);
        if (!MayReturnToMound(_lineup[fSlot])) return false;   // 同じ回に投手→野手→投手は1度まで（規則5.10）
        // 同じ回に投手へ戻った選手を、また守備へ回す形は断る（規則5.10(d)・issue #3064）。
        if (RefusesRoundTripDemotion(sub, starterToField, backfill ?? new ReliefBackfillCoefficients(), allowBenchBackfill)) return false;
        // 大谷ルールの試合で野手を登板させると DH が消え、大谷ルールの選手の扱いが細かくなる＝受け付けない（issue #2330）
        return TwoWayRefusalFor(starterToField ? TwoWayOp.PromoteFielderPitcherStays : TwoWayOp.PromoteFielder) == TwoWayRefusal.None;
    }

    /// <summary>
    /// 在フィールドの選手を、回 <paramref name="inning"/> の今、投手へ上げるのを、同じ回の往復の規則（規則5.10・#1742・#3064）が
    /// 断るか。断るなら、どちらの選手のせいかも返す（状態は変えない・issue #3010）。控えなら <see cref="MoundReturnRefusal.None"/>。
    /// <see cref="CanRelieveWith"/> は <see cref="NoteInning"/> で知らされた回で判定するので、画面が確定前に問い合わせるための入口。
    /// </summary>
    public MoundReturnRefusal MoundReturnRefusalAt(int inning, Player sub, bool starterToField = false, bool allowBenchBackfill = true,
        ReliefBackfillCoefficients? backfill = null)
    {
        var saved = _inning;
        _inning = inning;
        try
        {
            var fSlot = OnFieldReliefSlot(sub);
            if (fSlot < 0) return MoundReturnRefusal.None;
            if (!MayReturnToMound(_lineup[fSlot])) return MoundReturnRefusal.IncomingAlreadyReturned;
            // 投手に代打を出した直後は、退いた投手が CurrentPitcher に残る。次にマウンドへ立つのは代打の選手＝往復はしていない
            if (!ReferenceEquals(EffectiveMoundPitcher(), CurrentPitcher)) return MoundReturnRefusal.None;
            return RefusesRoundTripDemotion(sub, starterToField, backfill ?? new ReliefBackfillCoefficients(), allowBenchBackfill)
                ? MoundReturnRefusal.PitcherCannotTakeField : MoundReturnRefusal.None;
        }
        finally { _inning = saved; }
    }

    /// <summary>継投に指名された選手が、いま守備に就いている打順スロット（投手・DHの枠は除く）。控えなら -1。</summary>
    private int OnFieldReliefSlot(Player sub)
    {
        var skip = _usesDh ? _dhSlot : _pitcherSlot;
        for (var i = 0; i < _lineup.Length; i++)
            if (i != skip && ReferenceEquals(_lineup[i], sub)) return i;
        // 参照で拾えないときだけ帰属キーで引き直す＝コンバート後の実体を渡されても在フィールドと判る。
        // 控えに残っている選手は対象外（同値の控えと守備者を取り違えないため。従来どおり継投へ回す）。
        if (_reserves.Contains(sub)) return -1;
        var s2 = IndexOf(sub);
        return s2 >= 0 && s2 != skip ? s2 : -1;
    }

    /// <summary>
    /// 在フィールド野手の緊急登板（issue #209 Phase C）。<paramref name="fielder"/>（打順スロット
    /// <paramref name="fSlot"/>）をマウンドへ上げ、空いた守備位置を backfill する。ベンチにその守備を旧投手より
    /// 明確に上手く守れる野手が居て、かつ旧投手を残す打撃的価値が低ければ ②（旧投手退場＋ベンチ野手で補充）、
    /// それ以外は ①（投野交代＝旧投手を空き守備へ回す・両者残留）。判定は <paramref name="backfill"/> 係数駆動。
    /// <paramref name="allowBenchBackfill"/>=false は②を検討せず必ず①＝単純な入れ替え（issue #452）。
    /// </summary>
    private bool PromoteFielderToMound(Player fielder, int fSlot, ReliefBackfillCoefficients backfill,
        bool allowBenchBackfill = true)
    {
        var retiringPitcher = CurrentPitcher;
        var vacated = fielder.Position;   // 野手が空ける守備位置
        // マウンドへ動かすのは守備位置だけ（issue #381）。投手能力は全選手が最初から持っているので、
        // 登板の瞬間に詰め替える工程（旧 Materialize）は要らない＝詰め替え漏れという失敗の形が消える。
        var mound = Rekey(fielder, fielder.AtPosition(FieldPosition.Pitcher));

        // ②判定: 空き守備を旧投手より明確に上手く守れるベンチ野手が居るか（打力で基準を補正）。
        var benchFielder = BenchBackfillFor(retiringPitcher, vacated, backfill, allowBenchBackfill);
        if (benchFielder is not null)
        {
            // ②: 旧投手は退場（リエントリー禁止）。ベンチ野手が旧投手の打順スロットへ入り、空いた守備位置を守る。
            LeaveBench(benchFielder);
            Retire(KeyOf(retiringPitcher));
            _lineup[_pitcherSlot] = Rekey(benchFielder, benchFielder.AtPosition(vacated));
            NoteEnteredLineup(_lineup[_pitcherSlot], _pitcherSlot, retiringPitcher.Name, pitchedBefore: false);
            _lineup[fSlot] = mound;
            CurrentPitcher = mound;
            _pitcherSlot = fSlot;
            SaveStintOf(retiringPitcher);
            LoadStintOf(mound);
            PitcherChanges++;
            Substitutions++;   // ベンチ野手の投入は選手交代として計上
            LastPitchingChange = new PitchingChangeOutcome(
                PitchingChangeKind.FielderReliefWithBackfill,
                retiringPitcher.Name, retiringPitcher.UniformNumber, retiringPitcher.SourceId,
                mound.Name, mound.UniformNumber, mound.SourceId,
                vacated, benchFielder.Name, benchFielder.UniformNumber, benchFielder.SourceId);
            ClearRattled();
            return true;
        }

        // ①: 投野交代（旧投手を空き守備へ回す・両者残留）。_retired/_bench に触れない＝リエントリー禁止に抵触しない。
        // 同じ回に投手へ戻った選手は、また守備へ回せない（規則 5.10(d)・issue #3064）。状態を変える前に断る。
        if (CurrentPitcherReturnedThisInning()) return false;
        NoteDemotedToField(retiringPitcher);
        _lineup[_pitcherSlot] = Rekey(retiringPitcher, retiringPitcher.AtPosition(vacated));
        _lineup[fSlot] = mound;
        CurrentPitcher = mound;
        _pitcherSlot = fSlot;   // 投手の打順スロットは新投手（元野手）のスロットへ移る（非DH不変条件を維持）
        // ①は旧投手が守備に残る＝後で再登板できる。降板時の球数・疲労を本人に紐づけて持ち回す（issue #235）。
        SaveStintOf(retiringPitcher);
        LoadStintOf(mound);
        PitcherChanges++;
        // ①の backfill は旧投手本人（空いた守備位置へ）。
        LastPitchingChange = new PitchingChangeOutcome(
            PitchingChangeKind.TwoWaySwap,
            retiringPitcher.Name, retiringPitcher.UniformNumber, retiringPitcher.SourceId,
            mound.Name, mound.UniformNumber, mound.SourceId,
            vacated, retiringPitcher.Name, retiringPitcher.UniformNumber, retiringPitcher.SourceId);
        ClearRattled();
        return true;
    }

    /// <summary>
    /// DH制での在フィールド野手の緊急登板（issue #209）。<paramref name="fielder"/>（打順スロット <paramref name="fSlot"/>）を
    /// マウンドへ上げ、DHを解除する。DHでは旧投手は打順外なので**必ず退場**（非DHの①「両者残留」は成立しない）。
    /// 空いた守備位置の補充は非DHと同じ②判定：ベンチ最良守備者が元DHより明確に上手ければベンチ野手が入り元DHは退場、
    /// そうでなければ元DHが守備に就く（DHを失って野手化・打順スロットは維持）。判定は <paramref name="backfill"/> 係数駆動。
    /// <paramref name="allowBenchBackfill"/>=false は②を検討せず必ず「元DHが空き守備へ」（issue #452）。
    /// </summary>
    private bool PromoteFielderToMoundDh(Player fielder, int fSlot, ReliefBackfillCoefficients backfill,
        bool allowBenchBackfill = true, bool starterToField = false)
    {
        var retiringPitcher = CurrentPitcher;   // DHでは打順外＝必ず退場
        var vacated = fielder.Position;         // 野手が空ける守備位置
        var mound = Rekey(fielder, fielder.AtPosition(FieldPosition.Pitcher));
        var dh = _lineup[_dhSlot];              // 元DH（守備に就いていない・打順スロット _dhSlot）

        if (starterToField)
        {
            // 先発投手を空いた守備へ残す形（issue #2330 ②・規則5.11(a)(8)(14)）: 野手が登板し、投手は空いた守備へ回って
            // DH の打順へ入る。元DH は退場し、DH は消える。監督が打順を指名する（2人以上の交代＝規則5.10）。
            if (CurrentPitcherReturnedThisInning()) return false;   // 同じ回に投手へ戻った選手を守備へ回さない（規則 5.10(d)・issue #3064）
            Retire(KeyOf(dh));
            NoteDemotedToField(retiringPitcher);
            _lineup[_dhSlot] = Rekey(retiringPitcher, retiringPitcher.AtPosition(vacated));
            NoteEnteredLineup(_lineup[_dhSlot], _dhSlot, dh.Name, pitchedBefore: true);
            _lineup[fSlot] = mound;
            CurrentPitcher = mound;
            _pitcherSlot = fSlot;
            _usesDh = false;
            SaveStintOf(retiringPitcher);
            LoadStintOf(mound);
            PitcherChanges++;
            Substitutions++;
            LastPitchingChange = new PitchingChangeOutcome(
                PitchingChangeKind.FielderReliefWithBackfill,
                retiringPitcher.Name, retiringPitcher.UniformNumber, retiringPitcher.SourceId,
                mound.Name, mound.UniformNumber, mound.SourceId,
                vacated, retiringPitcher.Name, retiringPitcher.UniformNumber, retiringPitcher.SourceId);
            ClearRattled();
            return true;
        }

        // ②判定: 空き守備を元DHより明確に上手く守れるベンチ野手が居るか（元DHの打力で基準を補正＝好打者DHは残す）。
        var benchFielder = allowBenchBackfill ? BestReserveDefender(vacated) : null;
        var useBench = false;
        if (benchFielder is not null)
        {
            // 打撃平均は今の物差しの値（issue #1080）＝表示Lvに Δ を足して比べる。
            var battingDelta = (dh.Contact + dh.Power) / 2.0 + _abilityDelta - backfill.LeagueAverageBatting;
            var requiredMargin = backfill.BaseFieldingMargin + backfill.BattingRetentionWeight * battingDelta;
            // 元DHが左投げで空き守備に就けないときは、差の条件を問わず控えで補充する（issue #2479）。
            var dhCannotFill = dh.Throws == Players.Handedness.Left && Field.FieldPositions.IsRightThrowOnly(vacated);
            useBench = dhCannotFill || benchFielder.FieldingAt(vacated) - dh.FieldingAt(vacated) >= requiredMargin;
        }

        // 共通: 野手Fをマウンドへ（打順スロット維持）、旧投手Pは退場、DH解除。
        Retire(KeyOf(retiringPitcher));
        _lineup[fSlot] = mound;
        CurrentPitcher = mound;
        _pitcherSlot = fSlot;

        Player backfiller;
        if (useBench)
        {
            // ②: ベンチ野手が空き守備へ・元DHの打順スロットへ入る。元DHは退場（リエントリー禁止）。
            LeaveBench(benchFielder!);
            Retire(KeyOf(dh));
            _lineup[_dhSlot] = Rekey(benchFielder!, benchFielder!.AtPosition(vacated));
            NoteEnteredLineup(_lineup[_dhSlot], _dhSlot, dh.Name, pitchedBefore: false);
            backfiller = benchFielder!;
        }
        else
        {
            // ①相当: 元DHが空き守備に就く（DHを失って野手化・打順スロット維持）。
            _lineup[_dhSlot] = Rekey(dh, dh.AtPosition(vacated));
            backfiller = dh;
        }

        _usesDh = false;   // 野手登板でDHは消滅（設計書09 §6 の ReleaseDh と同じ終着＝非DH整合状態）
        SaveStintOf(retiringPitcher);
        LoadStintOf(mound);
        PitcherChanges++;
        Substitutions++;   // DH解除はロスターイベント（ReleaseDh と同じく計上）
        LastPitchingChange = new PitchingChangeOutcome(
            PitchingChangeKind.FielderReliefWithBackfill,
            retiringPitcher.Name, retiringPitcher.UniformNumber, retiringPitcher.SourceId,
            mound.Name, mound.UniformNumber, mound.SourceId,
            vacated, backfiller.Name, backfiller.UniformNumber, backfiller.SourceId);
        ClearRattled();
        return true;
    }

    /// <summary>控えで <paramref name="pos"/> の守備力が最も高い選手（空き守備位置の backfill 候補。居なければ null）。決定論・同値は先頭優先。</summary>
    private Player? BestReserveDefender(FieldPosition pos)
    {
        Player? best = null;
        foreach (var p in _reserves)
        {
            if (!StandardTacticsBrain.CanFillPosition(p, pos)) continue;   // 投手枠の控え・左投げの不可位置は除く（issue #2479）
            if (best is null || p.FieldingAt(pos) > best.FieldingAt(pos)) best = p;
        }
        return best;
    }

    // ===== 選手交代（設計書09 §6）。高校野球ルール＝リエントリー禁止（退いた選手は再出場できない）。 =====
    /// <summary>現在の打順9人（交代反映済み）。UI・テスト・采配判断用。</summary>
    public IReadOnlyList<Player> CurrentLineup => _lineup;
    /// <summary>控え（まだ使っていない交代要員・名簿順）。</summary>
    public IReadOnlyList<Player> Reserves => _reserves;
    /// <summary>この試合で行われた選手交代の回数（投手交代は含まない）。</summary>
    public int Substitutions { get; private set; }
    /// <summary>DH制が生きているか（DH解除後は false）。</summary>
    public bool UsesDh => _usesDh;

    /// <summary>控えにこの選手が残っているか（交代可否の判定）。</summary>
    public bool IsAvailable(Player sub) => _reserves.Contains(sub);

    /// <summary>この試合で退場済みか（リエントリー禁止＝再出場できない）。交代UIのグレーアウト判定に使う。</summary>
    public bool IsRetired(Player p) => _retired.Contains(KeyOf(p));

    /// <summary>試合開始時の控え（交代UIが「使い切った控え」をグレーアウト表示するための原本）。</summary>
    public IReadOnlyList<Player> RosterReserves => _team.Reserves;

    /// <summary>投手が入っている打順スロット（0始まり。DH制では「投手が入る予定の」スロット＝DH解除で確定）。</summary>
    public int PitcherSlot => _pitcherSlot;

    /// <summary>DHが入っている打順スロット（0始まり。DH制のときだけ意味を持つ）。</summary>
    public int DhSlot => _dhSlot;

    /// <summary>成績の帰属キー（守備位置の書き換えで変わらない本人）。交代の差分取り（<see cref="LineupPicture"/>）用。</summary>
    internal Player AccountKey(Player p) => KeyOf(p);

    /// <summary>打順スロット slot（0始まり）の表示上の守備位置（DHの枠は DH）。<see cref="LiveLineup"/> と同じ規則。</summary>
    internal FieldPosition DisplayPositionAt(int slot)
        => _usesDh && slot == _dhSlot ? FieldPosition.DesignatedHitter : _lineup[slot].Position;

    /// <summary>途中出場の入り方（代打・代走・守備交代）。スタメン・継投・ベンチからの補充は null。</summary>
    internal BoxEntry? EntryKindOf(Player p) => _entry.TryGetValue(KeyOf(p), out var e) ? e.Kind : null;

    /// <summary>
    /// 代打で入ってまだ打席を終えていない選手か（場内放送の「バッター、◯◯くん」・issue #919）。
    /// 代打で入った後に守備に就いて次の打席が回ってきた選手は、普通の打者として紹介する。観測専用。
    /// </summary>
    public bool IsFreshPinchHitter(Player p) => EntryKindOf(p) == BoxEntry.PinchHit && PriorPlateAppearances(p) == 0;

    /// <summary>テスト用: 打順スロット指定で代打の入り方を作る（<see cref="PinchHitNext"/> は次打者固定のため）。</summary>
    internal bool SubstituteForTest(int slot, Player sub) => SubstituteAtSlot(slot, sub, BoxEntry.PinchHit);

    /// <summary>次打者へ代打を送る（退いた打者の打順・守備位置を継承）。控えに sub が無ければ false。</summary>
    public bool PinchHitNext(Player sub) => SubstituteAtSlot(_battingIndex, sub, BoxEntry.PinchHit);

    /// <summary>塁上の走者 runner を控え sub に代える（代走）。打順・守備位置を継承。塁の差し替えは呼び出し側（BaseState）。</summary>
    public bool PinchRunFor(Player runner, Player sub) => PinchRunFor(runner, sub, out _);

    /// <summary>
    /// 代走の内部版。<paramref name="inserted"/> は<b>実際に打順へ入った実体</b>で、呼び出し側は
    /// これをそのまま塁へ差す。呼び出し側で <c>sub with { Position = runner.Position }</c> と組み直すと、
    /// 渡された runner が古い実体だったときに打順の実体とズレ、塁上の走者の得点が別の帰属キーへ積まれる。
    /// </summary>
    public bool PinchRunFor(Player runner, Player sub, out Player? inserted)
    {
        inserted = null;
        var slot = IndexOf(runner);
        if (slot < 0 || !SubstituteAtSlot(slot, sub, BoxEntry.PinchRun)) return false;
        inserted = _lineup[slot];
        return true;
    }

    /// <summary>
    /// 守備交代: 出場中の outgoing を控え sub に代える（守備位置を継承）。守備に就いている野手枠だけが対象＝
    /// 投手枠・DH枠は <see cref="IsSwappableDefenseSlot"/> で弾く（登板の変更は <see cref="RelieveWith"/>、DH解除は <see cref="ReleaseDh"/>）。
    /// </summary>
    public bool DefensiveSub(Player outgoing, Player sub)
    {
        var slot = IndexOf(outgoing);
        return slot >= 0 && AssignFielderToSlot(slot, sub);
    }

    /// <summary>
    /// 出場中の2人の守備位置を入れ替える（コンバート・設計書09 §2 / issue #235）。
    /// 選手の出入りが無いので野球ルール上「交代」ではない＝<see cref="Substitutions"/> を消費せず、
    /// 回数制限もない（審判告知のみ）。リエントリー禁止にも抵触しない。
    /// 交換なので9守備位置の一意性は自動で保たれる（<see cref="Season.DefenseAssignment"/> と同じ規則）。
    /// 投手スロット（非DH）とDHスロットは対象外＝投手が動くのは登板の変更なので
    /// <see cref="RelieveWith"/> / <see cref="ConvertPitcherAndRelieve"/> を使う。
    /// </summary>
    public bool SwapDefensivePositions(int slotA, int slotB)
    {
        if (slotA == slotB || !IsSwappableDefenseSlot(slotA) || !IsSwappableDefenseSlot(slotB)) return false;
        // 守備位置の入替規則はスタメン設定（試合前）と同一の単一ソース Season.DefenseAssignment.Swap を通す
        // （issue #233/#256 の「規則の二重実装を解消」）。2枠の交換なので挙動は従来と同一＝帯不変。
        var positions = new FieldPosition[_lineup.Length];
        for (var i = 0; i < _lineup.Length; i++) positions[i] = _lineup[i].Position;
        var next = Season.DefenseAssignment.Swap(positions, slotA, slotB);
        for (var i = 0; i < _lineup.Length; i++)
            if (_lineup[i].Position != next[i]) _lineup[i] = Rekey(_lineup[i], _lineup[i].AtPosition(next[i]));
        return true;
    }

    /// <summary>守備位置を入れ替えられる打順スロットか（投手・DHは対象外）。UIの選択可否と同じ判定。</summary>
    public bool IsSwappableDefenseSlot(int slot)
    {
        if (slot < 0 || slot > 8) return false;
        return _usesDh ? slot != _dhSlot : slot != _pitcherSlot;
    }

    /// <summary>
    /// 守備割当（issue #256 統合守備割当）。控えの <paramref name="sub"/> を守備スロット
    /// <paramref name="slot"/> に就かせる（守備固め／守備割当）。就いていた選手は退場する（リエントリー禁止）。
    /// 就く守備位置は slot の現守備位置を継承する。投手スロット・DHスロットは対象外＝登板の変更は
    /// <see cref="RelieveWith"/>、DH解除は <see cref="ReleaseDh"/> を使う。役割（投/野）で候補を分けない（#93）。
    /// </summary>
    public bool AssignFielderToSlot(int slot, Player sub)
        => IsSwappableDefenseSlot(slot) && SubstituteAtSlot(slot, sub, BoxEntry.DefensiveSub);

    /// <summary>
    /// コンバート継投（issue #235 方針②）: 現投手を守備位置 <paramref name="to"/> へ回し、控え投手
    /// <paramref name="reliever"/>（控えの誰か）を登板させる。<paramref name="to"/> を守っていた野手は
    /// 退場し、その打順スロットが空く。
    /// 非DH＝元投手は自分の打順スロットに残ったまま守備位置だけ移り、新投手が空いたスロットへ入る。
    /// DH制＝元投手は打順外だったので、空いた打順スロットを引き継いで守備に就く。DHは消滅し（規則5.11・#1296）、
    /// 元DHは退場、新投手がDHの打順スロットで打つ（<see cref="UsesDh"/> は false になる）。
    /// 元投手は<b>退場していない</b>＝打席に立ち続け、後で再登板もできる（リエントリー禁止は退場者にのみ適用）。
    /// 球数・スティント疲労は選手単位で持ち回すので、コンバートを挟んでもスタミナは回復しない。
    /// </summary>
    public bool ConvertPitcherAndRelieve(FieldPosition to, Player reliever)
    {
        if (!CanConvertPitcherAndRelieve(to, reliever)) return false;
        var fSlot = SlotFieldingAt(to);
        // 代打で退いた投手が居るまま継投しない（リエントリー禁止・issue #2477）。先に代打の選手をマウンドへ上げる。
        // 動くのは投手の打順枠だけ＝fSlot（投手の枠は対象外）は変わらない。
        TakeMoundFromPinchHitter();
        LeaveBench(reliever);

        var oldPitcher = CurrentPitcher;
        var displaced = _lineup[fSlot];
        var mound = Rekey(reliever, reliever.AtPosition(FieldPosition.Pitcher));

        Retire(KeyOf(displaced));
        if (_usesDh)
        {
            // 規則5.11: 投手が守備に就けば DH は消滅する。元投手は押し出された野手の打順スロットで打ち、
            // 新投手が DH の打順スロットへ入る（打順は9人のまま）。元 DH は守る位置が無く退場する。
            var dh = _lineup[_dhSlot];
            Retire(KeyOf(dh));
            _lineup[fSlot] = Rekey(oldPitcher, oldPitcher.AtPosition(to));
            NoteEnteredLineup(_lineup[fSlot], fSlot, displaced.Name, pitchedBefore: true);
            _lineup[_dhSlot] = mound;
            _pitcherSlot = _dhSlot;
            _usesDh = false;
        }
        else
        {
            _lineup[_pitcherSlot] = Rekey(oldPitcher, oldPitcher.AtPosition(to));
            _lineup[fSlot] = mound;
            _pitcherSlot = fSlot;
        }

        NoteDemotedToField(oldPitcher);
        SaveStintOf(oldPitcher);
        CurrentPitcher = mound;
        LoadStintOf(mound);
        PitcherChanges++;
        Substitutions++;   // 押し出された野手が退場して控えが入る＝選手交代1回（位置移動そのものは無料）
        LastPitchingChange = new PitchingChangeOutcome(
            PitchingChangeKind.PitcherConvertedRelief,
            oldPitcher.Name, oldPitcher.UniformNumber, oldPitcher.SourceId,
            mound.Name, mound.UniformNumber, mound.SourceId,
            to, oldPitcher.Name, oldPitcher.UniformNumber, oldPitcher.SourceId);
        ClearRattled();
        return true;
    }

    /// <summary><see cref="ConvertPitcherAndRelieve"/> がこの指名を受け付けるか（状態は変えない。issue #2477）。</summary>
    public bool CanConvertPitcherAndRelieve(FieldPosition to, Player reliever)
    {
        if (to is FieldPosition.Pitcher or FieldPosition.DesignatedHitter) return false;
        // 大谷ルールの投手を守備へ回すと DH が消え、本人の打順の扱いが細かくなる＝この試合では受け付けない（issue #2330）
        if (TwoWayRefusalFor(TwoWayOp.ConvertPitcher) != TwoWayRefusal.None) return false;
        if (CurrentPitcherReturnedThisInning()) return false;   // 同じ回に投手へ戻った選手を守備へ回さない（規則 5.10(d)・issue #3064）
        return SlotFieldingAt(to) >= 0 && _reserves.Contains(reliever);
    }

    /// <summary>その守備位置に就いている打順スロット（投手・DHの枠は除く）。居なければ -1。</summary>
    private int SlotFieldingAt(FieldPosition pos)
    {
        for (var i = 0; i < 9; i++)
        {
            if (!IsSwappableDefenseSlot(i)) continue;
            if (_lineup[i].Position == pos) return i;
        }
        return -1;
    }

    // ===== スティント疲労の選手単位持ち回し（issue #235） =====
    // コンバートで守備に回った元投手は退場していない＝後で再登板できる。降板時の球数・疲労を選手ごとに
    // 保存し、再登板時に復元することで「コンバートを挟むとスタミナが回復する」抜け道を塞ぐ。
    // 退場した投手は戻れないので、既存の交代経路の見え方は変わらない。
    // キーは成績と同じ本人の帰属キー（KeyOf）＝守る位置が変わって能力の値が変わっても、同じ選手の球数を引く。
    private readonly Dictionary<Player, (int Pitches, double Fatigue)> _stint = new();

    private void SaveStintOf(Player pitcher)
    {
        _stint[KeyOf(pitcher)] = (PitchesThrown, FatiguePitches);
        _lastPitcherChangeInning = _inning;   // 投手が替わるすべての経路がここを通る
    }

    private int _lastPitcherChangeInning;

    /// <summary>この回（<see cref="NoteInning"/> で知らされた回）にすでに投手が替わっているか。0＝回を知らされていない＝常に false。</summary>
    public bool PitcherChangedInInning(int inning) => inning > 0 && _lastPitcherChangeInning == inning;

    /// <summary>その投手の前回降板時点の球数・疲労を復元する（初登板なら球数0・疲れは連戦で戻りきっていない分＝issue #2060）。</summary>
    private void LoadStintOf(Player pitcher)
    {
        if (_stint.TryGetValue(KeyOf(pitcher), out var s)) { PitchesThrown = s.Pitches; FatiguePitches = s.Fatigue; }
        else { PitchesThrown = 0; FatiguePitches = RecoveryDeficitPitches(pitcher); }
    }

    /// <summary>
    /// DH解除（設計書09 §6）: 以降 DH は消滅し、投手が打順に入る。
    /// dhFieldsAt を指定するとDHの選手が<b>自分の打順のまま</b>その守備位置に就き（元の守備者は退場）、
    /// 投手は退いた守備者の打順スロットへ入る（現実ルール・#1284）。
    /// null なら DH の選手はそのまま退場し、投手が DH の打順スロットで打席へ立つ。
    /// </summary>
    public bool ReleaseDh(FieldPosition? dhFieldsAt = null)
    {
        if (!_usesDh) return false;
        // 大谷ルールの選手が投げている間は、DH を外すと投手が打順へ戻る（本人が DH なら守備にも就く）＝受け付けない（issue #2330・#2361）
        if (TwoWayRefusalFor(dhFieldsAt is null ? TwoWayOp.DhWithdraw : TwoWayOp.DhToField) != TwoWayRefusal.None) return false;
        var dhPlayer = _lineup[_dhSlot];
        var pitcher = Rekey(CurrentPitcher, CurrentPitcher.AtPosition(FieldPosition.Pitcher));
        int pitcherSlot;
        string replacedName;
        if (dhFieldsAt is { } pos)
        {
            var fielder = FielderAt(pos);
            var target = fielder is null ? -1 : IndexOf(fielder);
            if (target < 0) return false;
            Retire(KeyOf(_lineup[target]));
            replacedName = _lineup[target].Name;
            _lineup[_dhSlot] = Rekey(dhPlayer, dhPlayer.AtPosition(pos));   // 守備力も就く位置の適性で作り直す（#1245）
            pitcherSlot = target;
        }
        else
        {
            Retire(KeyOf(dhPlayer));
            replacedName = dhPlayer.Name;
            pitcherSlot = _dhSlot;
        }
        NoteEnteredLineup(pitcher, pitcherSlot, replacedName, pitchedBefore: true);
        _lineup[pitcherSlot] = pitcher;
        CurrentPitcher = pitcher;
        _pitcherSlot = pitcherSlot;
        _usesDh = false;
        Substitutions++;
        return true;
    }

    /// <summary>
    /// DHの選手の登板（公認野球規則5.11）: DH の選手が<b>自分の打順スロットのまま</b>マウンドへ上がり、DH は消滅する
    /// （<see cref="UsesDh"/> は false）。今の投手は打順外なので退場する（リエントリー禁止）。守備位置の補充は無い
    /// ＝野手は誰も動かない。球数・疲労は新投手の分を選手単位で読む（<see cref="LoadStintOf"/>・#235）。
    /// DH制でなければ false。乱数を使わない。
    /// </summary>
    public bool PromoteDhToMound(FieldPosition? starterTo = null)
    {
        if (!_usesDh) return false;
        // 大谷ルールの選手は DH から再登板できず、DH を退いた投手は打順に戻れない（規則5.11(b)・issue #2330・#2361）
        if (TwoWayRefusalFor(starterTo is null ? TwoWayOp.DhToMound : TwoWayOp.DhToMoundPitcherStays) != TwoWayRefusal.None) return false;
        var outgoing = CurrentPitcher;
        var dh = _lineup[_dhSlot];
        var mound = Rekey(dh, dh.AtPosition(FieldPosition.Pitcher));
        FieldPosition? vacatedFor = null;
        if (starterTo is { } to)
        {
            // 先発投手を守備に残す形（issue #2330 ③・規則5.11(a)(8)(12)）: DH が登板し、投手は守備位置 to へ回って、そこを守っていた
            // 野手の打順を引き継ぐ。その野手は退場し、DH は消える。
            if (to is FieldPosition.Pitcher or FieldPosition.DesignatedHitter) return false;
            if (CurrentPitcherReturnedThisInning()) return false;   // 同じ回に投手へ戻った選手を守備へ回さない（規則 5.10(d)・issue #3064）
            var fs = SlotFieldingAt(to);
            if (fs < 0) return false;
            var displaced = _lineup[fs];
            Retire(KeyOf(displaced));
            NoteDemotedToField(outgoing);
            _lineup[fs] = Rekey(outgoing, outgoing.AtPosition(to));
            NoteEnteredLineup(_lineup[fs], fs, displaced.Name, pitchedBefore: true);
            vacatedFor = to;
        }
        else Retire(KeyOf(outgoing));
        _lineup[_dhSlot] = mound;
        CurrentPitcher = mound;
        _pitcherSlot = _dhSlot;
        _usesDh = false;
        SaveStintOf(outgoing);
        LoadStintOf(mound);
        PitcherChanges++;
        Substitutions++;   // DH解除はロスターイベント（ReleaseDh と同じく計上）
        LastPitchingChange = new PitchingChangeOutcome(
            PitchingChangeKind.DhToMound,
            outgoing.Name, outgoing.UniformNumber, outgoing.SourceId,
            mound.Name, mound.UniformNumber, mound.SourceId,
            vacatedFor, vacatedFor is null ? null : outgoing.Name, vacatedFor is null ? 0 : outgoing.UniformNumber,
            vacatedFor is null ? null : outgoing.SourceId);
        ClearRattled();
        return true;
    }

    /// <summary>
    /// スロット slot の選手を控え sub に置換する共通処理（退いた選手の守備位置を継承・リエントリー禁止）。
    /// 非DHの投手スロットへ代打した場合、投手本人は退場扱いになる。守備再開前に継投するか、代打がそのままマウンドへ上がる
    /// （<see cref="TakeMoundFromPinchHitter"/>・issue #1052）。継投するときは TryChangePitcher が投手スロットの打者を新投手で上書きする。
    /// </summary>
    private bool SubstituteAtSlot(int slot, Player sub, BoxEntry kind)
    {
        // 控えは1本の名簿＝代打・代走・守備交代も継投も同じプールから起用する（#93 / issue #256 / #381）。
        if (!LeaveBench(sub)) return false;
        var outgoing = _lineup[slot];
        _lineup[slot] = Rekey(sub, sub.AtPosition(outgoing.Position));
        var entrantKey = KeyOf(_lineup[slot]);   // 成績の帰属キー（守備位置を書き換える前の選手）
        if (!_entry.ContainsKey(entrantKey)) _entrants.Add(entrantKey);
        _entry[entrantKey] = (kind, slot, outgoing.Name);
        // 守備交代で入った選手は、就いた位置から始まる（代打・代走は守備に就いた打席から足す）。
        if (kind == BoxEntry.DefensiveSub) NotePosition(_lineup[slot], _lineup[slot].Position);
        // 大谷ルール（issue #2330）: マウンドにいる大谷ルールの選手に代打・代走が出ても、投手は続ける（DH は代わった選手へ）。
        if (!(IsDhSlot(slot) && TwoWayStillPitching && IsTwoWayPlayer(outgoing))) Retire(KeyOf(outgoing));
        Substitutions++;
        return true;
    }

    /// <summary>
    /// 試合に出ていた選手（先発投手・救援投手）が打順の枠へ入ったとき、または控えが空いた守備へ補充で入ったときに、
    /// 打席が無くても成績表へ載せる印を付ける（入った枠の直下・誰の代わりか）。先発投手だけは「スタメン」のまま。
    /// 守備位置の並びは入った位置から始める（<paramref name="pitchedBefore"/>＝その前に投げていた）。
    /// </summary>
    private void NoteEnteredLineup(Player inserted, int slot, string replacedName, bool pitchedBefore)
    {
        var key = KeyOf(inserted);
        if (_entry.ContainsKey(key)) return;
        var kind = key.Equals(KeyOf(_starter)) ? BoxEntry.Starter : BoxEntry.DefensiveSub;
        _entrants.Add(key);
        _entry[key] = (kind, slot, replacedName);
        if (pitchedBefore) NotePosition(inserted, FieldPosition.Pitcher);
        NotePosition(inserted, inserted.Position);
    }

    /// <summary>
    /// その選手が今就いている打順スロット（0始まり。居なければ -1）。
    ///
    /// <para>参照でなく値で引くので、守備位置を書き換えた後（コンバート・投野交代・DH解除）の実体と
    /// 書き換える前の実体は<b>別物</b>になる。そのままだと <see cref="PinchRunFor"/> /
    /// <see cref="DefensiveSub"/> が -1 を受けて<b>黙って不成立</b>になる（例外も記録も残らない）。
    /// 帰属キー（<see cref="KeyOf"/>）へ揃えてから比べることで、どちらの実体を渡されても同じ枠を指す。
    /// 読み替えが1件も無い＝守備位置が動いていない試合では従来の値一致と完全に同じ。</para>
    /// </summary>
    private int IndexOf(Player p)
    {
        var key = KeyOf(p);
        for (var i = 0; i < 9; i++)
            if (_lineup[i] == p || KeyOf(_lineup[i]).Equals(key)) return i;
        return -1;
    }

    /// <summary>守備陣（打順の非投手8人＋現投手）を守備位置に配置する。DH制ではDHが守備に就かない（§6）。</summary>
    public IReadOnlyList<Fielder> DefensiveAlignment(FieldGeometry field)
        => DefensiveAlignment(field, Players.AbilityEffectCoefficients.Identity);

    /// <summary>守備陣（表示→物理の効き付き・設計書21）。試合の解決はこちらを通す。</summary>
    public IReadOnlyList<Fielder> DefensiveAlignment(FieldGeometry field, Players.AbilityEffectCoefficients effect)
    {
        var byPos = new Dictionary<FieldPosition, FielderAttributes>();
        var skipSlot = _usesDh ? _dhSlot : _pitcherSlot;
        for (var i = 0; i < 9; i++)
        {
            if (i == skipSlot) continue;
            var p = _lineup[i];
            byPos[p.Position] = p.ToFielder(effect);
        }
        byPos[FieldPosition.Pitcher] = CurrentPitcher.ToFielder(effect);
        return field.AlignmentFrom(byPos);
    }
}
