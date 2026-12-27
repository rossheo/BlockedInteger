using TUnit.Assertions.Enums;

namespace Blocked.Integers.Tests;

public class EncodeSetTests
{
    [Test]
    public async Task SortsAndDropsDuplicates_ButKeepsEveryNumber()
    {
        var decoded = BlockedIntegers.Decode(BlockedIntegers.EncodeSet([9, 5, long.MaxValue, 5, -3, 0, long.MinValue, 9]));

        await Assert.That(decoded).IsEquivalentTo([long.MinValue, -3, 0, 5, 9, long.MaxValue], CollectionOrdering.Matching);
        await Assert.That(BlockedIntegers.EncodeSet([]).Blocks).IsEmpty();
    }

    [Test]
    public async Task ShuffledNumbers_AreTenTimesShorterThanEncode()
    {
        // 정렬되지 않은 입력에서 Encode보다 충분히 작아야 한다.
        var random = new Random(7);
        long[] shuffled = [.. Enumerable.Range(1, 500).Select(static i => (long)i).OrderBy(_ => random.Next())];

        await Assert.That(BlockedIntegers.EncodeSet(shuffled).CalculateSize() * 10)
            .IsLessThan(BlockedIntegers.Encode(shuffled.AsSpan()).CalculateSize());
    }

    [Test]
    public async Task RandomSets_AreExact_AndAtMostTwoBytesLongerThanEncode()
    {
        var random = new Random(20261225);
        List<string> wrong = [];
        for (int round = 0; round < 3_000; round++)
        {
            // 간격이 좁은 구간, 넓은 구간, 일정한 구간을 섞고, 일부는 long.MinValue 근처에서 시작한다.
            long next = random.Next(4) switch { 0 => long.MinValue, 1 => -50L, 2 => 1L, _ => random.NextInt64() / 2 };
            List<long> set = [];
            for (int part = random.Next(1, 6); part > 0; part--)
            {
                int step = random.Next(5) switch { 0 => 1, 1 => 3, 2 => 200, 3 => 100_000, _ => 7 };
                bool steady = random.Next(2) == 0;
                for (int n = random.Next(1, 90); n > 0; n--)
                {
                    set.Add(next);
                    next += steady ? step : random.Next(1, step * 2);
                }
            }

            var encoded = BlockedIntegers.EncodeSet(set);
            int limit = BlockedIntegers.Encode(set).CalculateSize() + 2;
            if (!BlockedIntegers.TryDecode(encoded, set.Count, out var decoded) || !decoded.SequenceEqual(set))
                wrong.Add($"{round}회차: 값이 다름");
            if (encoded.CalculateSize() > limit)
                wrong.Add($"{round}회차: {encoded.CalculateSize()} > {limit}");
        }

        await Assert.That(wrong).IsEmpty();
    }

    [Test]
    public async Task LongLists_AreSplit_AndTheEndsAreReached()
    {
        foreach (long[] set in new long[][]
        {
            [.. Enumerable.Range(0, 20_000).Select(static i => (long)i)],
            [.. Enumerable.Range(0, 20_000).Select(static i => 1_000L * i + i % 7)],
            [long.MinValue, long.MaxValue],
            [long.MinValue, long.MinValue + 1, 0, long.MaxValue - 63, long.MaxValue],
        })
        {
            await Assert.That(BlockedIntegers.TryDecode(BlockedIntegers.EncodeSet(set), set.Length, out var decoded)).IsTrue();
            await Assert.That(decoded).IsEquivalentTo(set, CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task Null_Throws()
    {
        await Assert.That(() => BlockedIntegers.EncodeSet(null!)).Throws<ArgumentNullException>();
    }
}
