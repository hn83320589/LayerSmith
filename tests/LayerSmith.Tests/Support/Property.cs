using System.Globalization;

namespace LayerSmith.Tests.Support;

/// <summary>
/// 固定種子的性質測試。失敗時印出該案例的種子；
/// 設定環境變數 LAYERSMITH_SEED 後重跑同一測試，即只執行該案例。
/// </summary>
public static class Property
{
    public const string SeedVariable = "LAYERSMITH_SEED";

    public static void Check(int seed, int count, Action<Random> body)
    {
        string? replay = Environment.GetEnvironmentVariable(SeedVariable);
        if (!string.IsNullOrEmpty(replay))
        {
            Run(int.Parse(replay, CultureInfo.InvariantCulture), 0, body);
            return;
        }

        for (int i = 0; i < count; i++)
        {
            Run(CaseSeed(seed, i), i, body);
        }
    }

    public static int CaseSeed(int seed, int index) => unchecked((int)((uint)seed * 2654435761u + (uint)index * 40503u)) & int.MaxValue;

    private static void Run(int caseSeed, int index, Action<Random> body)
    {
        try
        {
            body(new Random(caseSeed));
        }
        catch (Exception ex)
        {
            throw new PropertyFailedException(
                $"性質測試在第 {index} 個案例失敗，種子 {caseSeed}。重現方式：設定 {SeedVariable}={caseSeed} 後重跑此測試。\n{ex.Message}", ex);
        }
    }
}

public sealed class PropertyFailedException(string message, Exception inner) : Exception(message, inner);
