namespace Blocked.Integers.Tests;

public class IntegerSamplesTests
{
    private static long[] Some(Random random, int from, int span, int take)
        => [.. Enumerable.Range(from, span).OrderBy(_ => random.Next()).Take(take).Select(static i => (long)i)];

    [Test]
    public async Task EachShapeOfNumbers_GetsItsOwnWay()
    {
        var random = new Random(3);
        var few = Enumerable.Range(0, 30).Select(_ => Some(random, 1, 2_000, 4)).ToList();
        var many = Enumerable.Range(0, 30).Select(_ => Some(random, 1_001, 500, 300)).ToList();
        var steps = Enumerable.Range(1, 30).Select(static i => Enumerable.Range(0, 100).Select(n => 5_000L - (n * i)).ToArray()).ToList();

        await Assert.That(IntegerSamples.Measure(few, orderMatters: false).Best).IsEqualTo(IntegerSamples.Way.Plain);
        await Assert.That(IntegerSamples.Measure(many, orderMatters: false).Best).IsEqualTo(IntegerSamples.Way.EncodeSet);
        await Assert.That(IntegerSamples.Measure(steps, orderMatters: true).Best).IsEqualTo(IntegerSamples.Way.Encode);
    }

    [Test]
    public async Task ASetIsNotOffered_WhenItWouldLoseTheOrder()
    {
        await Assert.That(IntegerSamples.Measure([[1, 2, 3], [3, 1, 2]], orderMatters: true).EncodeSetBytes).IsNull();
        await Assert.That(IntegerSamples.Measure([[1, 1, 2]], orderMatters: true).EncodeSetBytes).IsNull();
        await Assert.That(IntegerSamples.Measure([[1, 2, 3], []], orderMatters: true).EncodeSetBytes).IsNotNull();
        await Assert.That(() => IntegerSamples.Measure([], orderMatters: false)).Throws<ArgumentException>();
    }
}
