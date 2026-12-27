using System.Globalization;
using System.Text.Json;
using Google.Protobuf;
using TUnit.Assertions.Enums;

namespace Blocked.Integers.Tests;

using Kind = BlockedInteger.Types.Block.BlockOneofOneofCase;

/// <summary>
/// 묶은 바이트를 못 박는다. 저장해 둔 것과 다른 언어로 만든 풀기가 여기에 기대므로, 이 시험이 깨지면 형식이나 고르는 법이 바뀐 것이다.
/// 다른 언어의 풀기도 <c>TestDatas/blocked_integer_vectors.json</c>으로 확인할 수 있다(큰 수가 깎이지 않게 값은 글자로 적었다).
/// </summary>
public class WireVectorsTests
{
    private sealed record Vector(string Name, byte[] Bytes, long[] Values);

    private static Vector[] Vectors()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(TestDatas.PathOf("blocked_integer_vectors.json")));
        return [.. json.RootElement.EnumerateArray().Select(static v => new Vector(
            v.GetProperty("name").GetString()!,
            Convert.FromHexString(v.GetProperty("hex").GetString()!),
            [.. v.GetProperty("values").EnumerateArray().Select(static n => long.Parse(n.GetString()!, CultureInfo.InvariantCulture))]))];
    }

    [Test]
    public async Task EveryVector_DecodesToItsValues()
    {
        var kinds = new HashSet<Kind>();
        foreach (var vector in Vectors())
        {
            var proto = BlockedInteger.Parser.ParseFrom(vector.Bytes);
            kinds.UnionWith(proto.Blocks.Select(static b => b.BlockOneofCase));

            await Assert.That(BlockedIntegers.TryDecode(proto, 1_000, out var values)).IsTrue().Because(vector.Name);
            await Assert.That(values).IsEquivalentTo(vector.Values, CollectionOrdering.Matching).Because(vector.Name);
        }

        await Assert.That(kinds).IsEquivalentTo(Enum.GetValues<Kind>().Where(static k => k != Kind.None));
    }

    [Test]
    public async Task TheEncoder_WritesTheSameBytes()
    {
        foreach (var vector in Vectors())
        {
            if (vector.Name == "defaults") continue;  // 인코더는 고르지 않지만 형식으로는 옳은 블록들

            var proto = vector.Name == "shuffled_set" ? BlockedIntegers.EncodeSet(vector.Values.Reverse()) : BlockedIntegers.Encode(vector.Values.AsSpan());
            await Assert.That(Convert.ToHexString(proto.ToByteArray())).IsEqualTo(Convert.ToHexString(vector.Bytes)).Because(vector.Name);
        }
    }
}
