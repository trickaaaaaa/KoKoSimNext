namespace KokoSim.Balance;

/// <summary>
/// 引数の間違い（数値でない・値の欠け・知らない Id・無い入力ファイル）を表す。CLI はこの例外だけを「引数エラー」の1行にする。
/// 測定の実行中に出たほかの例外（engine の不具合）は包まず、スタックトレースのまま出す（issue #3017）。
/// </summary>
public sealed class UsageException : ArgumentException
{
    public UsageException(string message) : base(message) { }
}
