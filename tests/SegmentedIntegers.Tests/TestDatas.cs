using System.Globalization;

namespace SegmentedIntegers.Tests;

internal static class TestDatas
{
    public static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "TestDatas", name);

    /// <summary>쉼표로 이은 번호들.</summary>
    public static long[] Read(string name) =>
        [.. File.ReadAllText(PathOf(name)).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(static s => long.Parse(s, CultureInfo.InvariantCulture))];
}
