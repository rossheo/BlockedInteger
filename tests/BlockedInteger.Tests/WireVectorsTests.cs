using System.Globalization;
using System.Text.Json;
using Google.Protobuf;
using TUnit.Assertions.Enums;

namespace Blocked.Integers.Tests;

using Kind = BlockedInteger.Types.Block.BlockOneofOneofCase;

/// <summary>
/// 인코딩 결과의 바이트를 고정하는 테스트. 이미 저장된 데이터와 다른 언어로 구현한 디코더가 이 형식에 의존하므로,
/// 실패하면 형식이나 블록 선택 방식이 바뀐 것이다.
/// 다른 언어의 디코더도 <c>TestDatas/blocked_integer_vectors.json</c>으로 검증할 수 있다(큰 정수의 정밀도 손실을 막기 위해 값을 문자열로 저장했다).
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
            if (vector.Name == "defaults") continue;  // 인코더가 생성하지는 않지만 형식상 유효한 블록들

            var proto = vector.Name == "shuffled_set" ? BlockedIntegers.EncodeSet(vector.Values.Reverse()) : BlockedIntegers.Encode(vector.Values.AsSpan());
            await Assert.That(Convert.ToHexString(proto.ToByteArray())).IsEqualTo(Convert.ToHexString(vector.Bytes)).Because(vector.Name);
        }
    }
}
