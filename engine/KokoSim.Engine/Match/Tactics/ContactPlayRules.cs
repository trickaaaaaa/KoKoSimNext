namespace KokoSim.Engine.Match.Tactics;

/// <summary>ゴロゴー（issue #3521）を出せる場面。試合の解決と采配カードが同じ式を読む。</summary>
public static class ContactPlayRules
{
    /// <summary>三塁に走者がいて、1アウト以下。2アウトは打った瞬間に全員が走るので、指示の意味が無い。</summary>
    public static bool IsAvailable(bool runnerOnThird, int outs) => runnerOnThird && outs < 2;
}
