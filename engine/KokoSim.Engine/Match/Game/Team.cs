using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// チーム編成（不変ロースター）。打順9人（うち1人が投手スロット）と控え（1本の名簿）。
/// 試合中の可変状態は <see cref="TeamState"/> が持つ。
/// </summary>
public sealed record Team
{
    public string Name { get; init; } = "チーム";

    /// <summary>打順（9人）。守備位置を各自が持つ。</summary>
    public required IReadOnlyList<Player> BattingOrder { get; init; }

    /// <summary>打順のうち投手が入るスロット番号（0〜8, 慣例で8＝9番）。DH制（DhSlot≧0）では使わない。</summary>
    public int PitcherSlot { get; init; } = 8;

    /// <summary>
    /// 控え（打順外の全員。継投・代打・代走・守備交代の共通の供給元）。空＝交代なし（従来挙動と一致）。
    ///
    /// **投手控えと野手控えに二分しない**（issue #381）。二分は「投手か否か」という選手の属性を前提にした
    /// 構造で、#366「投手は配置であって属性ではない」と衝突する。継投は投手能力の高い者から選べばよく、
    /// 実際 <c>ITacticsBrain</c> の人選は元々この名簿全体を横断して能力で比較している。
    ///
    /// 並びは<b>背番号順＝プレイヤーが決めた優先度</b>（issue #270）。継投の既定指名（
    /// <see cref="TeamState.TryChangePitcher"/>）はこの並びで最初に見つかる「投手として置かれた控え」
    /// （<c>Position == FieldPosition.Pitcher</c>）を採る＝控えを二分していた頃の投手控え先頭と同じ選手になる。
    /// </summary>
    public IReadOnlyList<Player> Reserves { get; init; } = Array.Empty<Player>();

    /// <summary>
    /// 監督采配（設計書09）。null=無指示（従来挙動と完全一致）。
    /// プレイヤーの手動采配・委任・敵AI（設計書11）はすべて同じ ITacticsBrain を差す。
    /// </summary>
    public Tactics.ITacticsBrain? Tactics { get; init; }

    /// <summary>
    /// 監督の采配能力（1〜100）。伝令の効き目に使う（設計書09 §3・issue #714）。null なら
    /// 敵AI/委任の采配（<see cref="KokoSim.Engine.Match.Tactics.AiTacticsBrain.Profile"/>）から取り、それも無ければ中立値。
    /// </summary>
    public int? ManagerTacticalSense { get; init; }

    /// <summary>主将（設計書09 §8）。在場時は統率力に応じて全員の実効能力へ常時の底上げの倍率がかかる（<see cref="TeamState.CaptainPresenceMultiplier"/>・issue #860）。null=不在。</summary>
    public Player? Captain { get; init; }

    /// <summary>
    /// DH制（設計書09 §6, 現代ルールトグル）。−1=DHなし（従来）。0〜8 のとき該当スロットが打撃専門で、
    /// 投手は打順に入らない（StartingPitcher が必須）。
    /// </summary>
    public int DhSlot { get; init; } = -1;

    /// <summary>DH制のときの先発投手（打順外）。DhSlot≧0 なら必須。</summary>
    public Player? StartingPitcher { get; init; }

    /// <summary>
    /// この試合のベンチ入り（試合開始時の打順＋控え＋DH制の先発投手）。試合中の交代では変わらない
    /// （退いた選手もベンチに居る）。結束の顔ぶれ（設計書23 §3）とサヨナラの場面の人数（issue #1176）の単一ソース。
    /// </summary>
    public IReadOnlyList<Player> BenchEntry
    {
        get
        {
            var members = new List<Player>(BattingOrder);
            members.AddRange(Reserves);
            // 投手兼DH（大谷ルール）の先発投手は打順に入っているので二重に数えない（issue #2361）。
            if (UsesDh && StartingPitcher is not null && !BattingOrder.Contains(StartingPitcher)) members.Add(StartingPitcher);
            return members;
        }
    }

    /// <summary>
    /// 継投の余裕（<see cref="FatigueCoefficients.RelievePitchMargin"/>）に掛ける倍率
    /// （issue #55, 監督傾向「エース酷使／継投早め」, 決定4: B-1）。既定 1.0＝<c>GameContext.Fatigue</c> そのまま（帯不変）。
    /// 係数を丸ごと持たず倍率だけを持つのは、試合の係数（天候で消耗の勾配が変わる・#803/#971）を
    /// 監督の癖で上書きしないため（issue #1047）。疲労の減衰カーブは試合の係数のまま＝監督は継投「時期」だけを変える。
    /// </summary>
    public double RelieveMarginFactor { get; init; } = 1.0;

    /// <summary>このチームが使う投手疲労係数＝試合の係数に継投の余裕の倍率だけを掛けたもの（倍率1なら同一参照）。</summary>
    public FatigueCoefficients FatigueFor(FatigueCoefficients contextFatigue)
        => RelieveMarginFactor == 1.0
            ? contextFatigue
            : contextFatigue with { RelievePitchMargin = contextFatigue.RelievePitchMargin * RelieveMarginFactor };

    /// <summary>
    /// チームの勢い段階（0〜MomentumCoefficients.MaxLevel、既定3。issue #863・design-05想定節）。
    /// 格上撃破・サヨナラ勝ち・終盤の逆転勝ちで上がり、大会の敗退・大会の終了で0に戻る（Unity側 GameSession が
    /// 自校ぶんだけ大会の進行状態として保持・計算する）。AI校・裏試合・統計シムは常にこの既定0のまま
    /// （帯不変）＝<see cref="MomentumModel"/> は0のとき恒等。
    /// </summary>
    public int MomentumLevel { get; init; } = 0;

    /// <summary>
    /// 学校の強さ（<c>School.Strength</c>・0〜100）。格下の上振れ（issue #2185・<see cref="Players.FormModel.UnderdogSurgeProb"/>）で
    /// どちらが格下かと強さの差を読む。両校とも値があるときだけ効く＝null（統計シム・能力の掃引・デバッグの試合）は恒等。
    /// </summary>
    public double? SchoolStrength { get; init; }

    /// <summary>
    /// 士気（0〜100・設計書02 §3・issue #1270 M1）。自校だけが持ち、値はチーム状態＝結束 U（Unity側が渡す・issue #1603）。
    /// プレッシャーの負側の緩和に土台を足す（<see cref="PressureModel.MoraleMitigation"/>）。
    /// null＝士気を持たない（AI校・裏試合・統計シム）＝恒等＝帯不変。
    /// </summary>
    public double? Morale { get; init; }

    /// <summary>
    /// 自校側だけのプレッシャー指数の加点（設計書02 §3.1・issue #1467 P2）。マスコミ取材の後の最初の公式戦で +1。
    /// このチームの打者の打席・投手の投球のときだけ足す（相手には効かない）。0（既定・AI校・裏試合・統計シム）は恒等。
    /// </summary>
    public int ExtraPressure { get; init; }

    /// <summary>
    /// バッテリーの積み重ね（設計書23 §2.3・issue #933）: 投手ID×捕手ID（<see cref="Player.SourceId"/>）ごとの
    /// 一緒に守ったイニング数（重み付き）。自校だけが持つ（Unity側 GameSession が <c>BatteryLedger</c> から渡す）。
    /// null＝記録を持たない（AI校・裏試合・統計シム）＝同じ学校で過ごした年数（学年）から近似する（Q39）。
    /// </summary>
    public IReadOnlyDictionary<(int PitcherId, int CatcherId), double>? BatteryInnings { get; init; }

    /// <summary>
    /// 結束の出来事による上下 ΔU（設計書23 §3.3・issue #934）。合宿・選手間イベントで動き、週ごとに0へ戻る。
    /// 自校だけが持つ（Unity側 GameSession が渡す）。AI校・裏試合・統計シムは既定0（顔ぶれの土台 U0 だけ＝Q40）。
    /// </summary>
    public double CohesionDelta { get; init; }

    /// <summary>
    /// 約束の見張り（設計書04 §2.4）。采配AIが約束の相手に代打・バント・途中出場・登板をさせないための除外。
    /// 自校の公式戦だけが持つ（Unity側が組む）。AI校・裏試合・統計シムは null＝従来どおり。
    /// </summary>
    public MatchPromiseGuard? PromiseGuard { get; init; }

    /// <summary>DH制か。</summary>
    public bool UsesDh => DhSlot >= 0;

    /// <summary>
    /// 打順だけを差し替えた新しいチームを返す。投手枠・DH枠は<b>差し替え後の並びから参照で引き直す</b>
    /// （<see cref="Season.DefenseAssignment.SlotOf"/> と同じ「配列から引き直す」思想。issue #352）。
    /// 打順の並べ替え（<c>ITacticsBrain.ComposeBattingOrder</c> 等）は必ずこの入口を通す＝
    /// 「投を別の打順へ動かしたのに <see cref="PitcherSlot"/> が古いまま＝別の野手が登板扱いになる」
    /// ズレが起きない形にする。
    /// <paramref name="reordered"/> は <see cref="BattingOrder"/> の順列（同じ Player 参照の並べ替え）であること。
    /// 枠の選手を見つけられなければ黙って -1 にせず例外＝投手を同定できないまま試合を始めさせない。
    /// </summary>
    public Team WithBattingOrder(IReadOnlyList<Player> reordered)
    {
        if (reordered is null) throw new ArgumentNullException(nameof(reordered));
        if (reordered.Count != BattingOrder.Count)
            throw new ArgumentException("打順の差し替えは同じ人数の順列である必要があります。", nameof(reordered));

        // DH制では投手は打順外（StartingPitcher）＝PitcherSlot は打順を指していないので引き直さない。
        var pitcherSlot = UsesDh ? PitcherSlot : SlotAfter(PitcherSlot, nameof(PitcherSlot));
        var dhSlot = UsesDh ? SlotAfter(DhSlot, nameof(DhSlot)) : DhSlot;
        return this with { BattingOrder = reordered, PitcherSlot = pitcherSlot, DhSlot = dhSlot };

        int SlotAfter(int slot, string label)
        {
            if (slot < 0 || slot >= BattingOrder.Count) return slot;   // 未設定（-1）・範囲外はそのまま
            var occupant = BattingOrder[slot];
            for (var i = 0; i < reordered.Count; i++)
                if (ReferenceEquals(reordered[i], occupant)) return i;
            throw new ArgumentException(
                $"{label} の選手が差し替え後の打順に居ません（順列ではありません）。", nameof(reordered));
        }
    }
}
