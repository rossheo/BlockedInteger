using TUnit.Assertions.Enums;

namespace SegmentedIntegers.Tests;

using Block = BlockedInteger.Types.Block;

public class TryDecodeTests
{
    [Test]
    public async Task TheLimitIsExact_AndNothingIsReturnedPastIt()
    {
        long[] numbers = [.. Enumerable.Range(1, 500).Select(static i => (long)i)];
        var proto = BlockedIntegers.EncodeSet(numbers);

        await Assert.That(BlockedIntegers.TryDecode(proto, 500, out var values)).IsTrue();
        await Assert.That(values).IsEquivalentTo(numbers, CollectionOrdering.Matching);
        await Assert.That(BlockedIntegers.TryDecode(proto, 499, out values)).IsFalse();
        await Assert.That(values).IsEmpty();
    }

    [Test]
    public async Task AMissingField_IsAnEmptyList()
    {
        await Assert.That(BlockedIntegers.TryDecode(null, 500, out var values)).IsTrue();
        await Assert.That(values).IsEmpty();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task ALimitBelowOne_Throws_EvenWithoutAField(int limit)
    {
        await Assert.That(() => BlockedIntegers.TryDecode(null, limit, out _)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task BrokenBlocks_AreRefused()
    {
        // 음수 개수로 합계를 낮춰 상한을 지나려는 것.
        BlockedInteger negative = new();
        negative.Blocks.Add(new Block { Constant = new() { Count = -8_000 } });
        negative.Blocks.Add(new Block { Constant = new() { Count = 8_192 } });

        await Assert.That(BlockedIntegers.TryDecode(negative, 500, out _)).IsFalse();
        await Assert.That(BlockedIntegers.TryDecode(new BlockedInteger { Blocks = { new Block() } }, 500, out _)).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task AMessageFullOfBrokenBlocks_IsRefusedAtTheFirstOne()
    {
        // 64KB를 두 바이트짜리 빈 블록으로 채운 것. 블록마다 까닭을 적으면 수 MB가 된다.
        BlockedInteger proto = new();
        for (int i = 0; i < 32_768; i++) proto.Blocks.Add(new Block());
        BlockedIntegers.TryDecode(proto, 500, out _);

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool valid = BlockedIntegers.TryDecode(proto, 500, out _);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(valid).IsFalse();
        await Assert.That(used).IsLessThan(10_000);
    }

    /// <summary>한 번에 풀기와 까닭을 모으는 검사의 판정은 늘 같다.</summary>
    [Test]
    public async Task ItAgreesWithTryValidate_OnRandomMessages()
    {
        var random = new Random(958);
        int refused = 0;
        List<int> different = [];
        for (int round = 0; round < 5_000; round++)
        {
            BlockedInteger proto = new();
            for (int n = random.Next(4); n > 0; n--) proto.Blocks.Add(Any(random));
            int limit = random.Next(1, 40);

            bool valid = BlockedIntegers.TryValidate(proto, limit, out _);
            refused += valid ? 0 : 1;
            if (BlockedIntegers.TryDecode(proto, limit, out var values) != valid
                || values.Count != (valid ? BlockedIntegers.Decode(proto).Count : 0)) different.Add(round);
        }

        await Assert.That(different).IsEmpty();
        await Assert.That(refused).IsBetween(500, 4_500);
    }

    private static Block Any(Random random) => random.Next(9) switch
    {
        0 => new Block(),
        1 => new Block { Constant = new() { Value = 3, Count = random.Next(-2, 20) } },
        2 => new Block { Arithmetic = new() { Step = 2, Count = random.Next(-2, 20) } },
        3 => new Block { AscendingBitmap = new() { Bits = random.Next(6) == 0 ? ulong.MaxValue : (ulong)random.Next(1 << 12) } },
        4 => new Block { DescendingBitmap = new() { First = random.Next(6) == 0 ? long.MinValue : 0, Bits = (ulong)random.Next(1 << 12) } },
        5 => new Block { Ascending = new() { Diffs = { 1, 2 } } },
        6 => new Block { Descending = new() { Diffs = { 1, 2 } } },
        7 => new Block { DeltaOfDelta = new() { DeltaOfDeltas = { random.Next(16_000) } } },
        _ => new Block { Delta = new() { Deltas = { 0, random.Next(16_000) } } },
    };
}
