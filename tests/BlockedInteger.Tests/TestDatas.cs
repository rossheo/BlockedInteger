using System.Globalization;

namespace Blocked.Integers.Tests;

internal static class TestDatas
{
    public static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "TestDatas", name);

    /// <summary>쉼표로 구분된 정수 목록을 읽는다.</summary>
    public static long[] Read(string name) =>
        [.. File.ReadAllText(PathOf(name)).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(static s => long.Parse(s, CultureInfo.InvariantCulture))];
}
