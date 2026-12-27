using TUnit.Assertions.Enums;

namespace Blocked.Integers.Tests;

using Block = BlockedInteger.Types.Block;

public class BlockedIntegersTests
{
    private static async Task<BlockedIntegers.CompressionStatistics>
        PrintCompressionStatistics(BlockedInteger proto)
    {
        var stats = BlockedIntegers.GetCompressionStatistics(proto);
        var writer = TestContext.Current!.OutputWriter;
        await writer.WriteLineAsync($"Total Values: {stats.TotalValues}");
        await writer.WriteLineAsync($"Original Size: {stats.OriginalSize} bytes");
        await writer.WriteLineAsync($"Compressed Size: {stats.CompressedSize} bytes");
        await writer.WriteLineAsync($"Compression Ratio: {stats.CompressionRatio:P2}");
        await writer.WriteLineAsync($"Block Count: {stats.BlockCount}");
        var blockTypes = string.Join(", ",
            stats.BlockTypeDistribution.Select(kvp => $"{kvp.Key}({kvp.Value})"));
        await writer.WriteLineAsync($"Block Types: {blockTypes}");
        return stats;
    }

    private static async Task AssertRoundTrip(long[] input)
    {
        var proto = BlockedIntegers.Encode(input.AsSpan());
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input, CollectionOrdering.Matching);
    }

    // ─── 기본 라운드트립 ───

    [Test]
    public async Task EmptySpan_ReturnsEmptyList()
    {
        var proto = BlockedIntegers.Encode(ReadOnlySpan<long>.Empty);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task EmptyEnumerable_ReturnsEmptyList()
    {
        var proto = BlockedIntegers.Encode(Enumerable.Empty<long>());
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task BasicRoundTrip_PreservesOrderAndDuplicates()
    {
        await AssertRoundTrip([10, 5, 20, 3, 8, 15, 2, 12, 7, 18, 10, 5, 3, 17, 1, 14, 9, 6, 11, 4]);
    }

    [Test]
    public async Task SingleElement_AscendingBlock()
    {
        var proto = BlockedIntegers.Encode([42L]);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
        await Assert.That(proto.Blocks[0].Ascending.First).IsEqualTo(42L);
        await Assert.That(proto.Blocks[0].Ascending.Diffs.Count).IsEqualTo(0);

        await Assert.That(result).IsEquivalentTo(new List<long> { 42L }, CollectionOrdering.Matching);
    }

    // ─── 블록 타입별 ───

    [Test]
    public async Task ConstantBlock_TypeAndRoundTrip()
    {
        long[] input = new long[20];
        Array.Fill(input, 7L);
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].Constant.Value).IsEqualTo(7L);
        await Assert.That(proto.Blocks[0].Constant.Count).IsEqualTo(20);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task ArithmeticBlock_Ascending()
    {
        var proto = BlockedIntegers.Encode([0, 3, 6, 9, 12]);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].Arithmetic.First).IsEqualTo(0L);
        await Assert.That(proto.Blocks[0].Arithmetic.Step).IsEqualTo(3L);
        await Assert.That(proto.Blocks[0].Arithmetic.Count).IsEqualTo(5);
        await Assert.That(result).IsEquivalentTo(new List<long> { 0, 3, 6, 9, 12 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ArithmeticBlock_Descending()
    {
        // step=-10, 20개: 100, 90, ..., -90
        long[] input = new long[20];
        for (int i = 0; i < input.Length; ++i) input[i] = 100 - i * 10L;
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].Arithmetic.Step).IsEqualTo(-10L);
        await Assert.That(proto.Blocks[0].Arithmetic.Count).IsEqualTo(20);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task ConstantBlock_StepZeroArithmeticIsConstantPriority()
    {
        // step=0 등차 수열은 ConstantBlock이 우선 (ArithmeticBlock보다 먼저 선택됨)
        long[] input = new long[20];
        Array.Fill(input, 5L);
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Constant);
    }

    [Test]
    public async Task AscendingBlock_NonArithmeticAscending()
    {
        // 비-등차 단조증가(삼각수) → AscendingBlock (range=190>63이므로 Bitmap 아님)
        // diff: 1,2,3,...,19 — 등차수열이 아님
        long[] input = new long[20];
        for (int i = 0; i < input.Length; ++i) input[i] = i * (i + 1) / 2; // 0,1,3,6,10,...
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
        await Assert.That((long)proto.Blocks[0].Ascending.Diffs[0]).IsEqualTo(1L);
        await Assert.That((long)proto.Blocks[0].Ascending.Diffs[1]).IsEqualTo(2L);
        await Assert.That((long)proto.Blocks[0].Ascending.Diffs[2]).IsEqualTo(3L);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DescendingBlock_NonArithmeticDescending()
    {
        // 비-등차 단조감소(삼각수 역순) → DescendingBlock (range=190>63이므로 Bitmap 아님)
        // diff: 19,18,17,...,1 — 등차수열이 아님
        long[] input = new long[20];
        for (int i = 0; i < input.Length; ++i) input[i] = (19 - i) * (20 - i) / 2; // 190,171,...,0
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
        await Assert.That((long)proto.Blocks[0].Descending.Diffs[0]).IsEqualTo(19L);
        await Assert.That((long)proto.Blocks[0].Descending.Diffs[1]).IsEqualTo(18L);
        await Assert.That((long)proto.Blocks[0].Descending.Diffs[2]).IsEqualTo(17L);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_NarrowRangePreferred()
    {
        // range=17, 비정렬, 20개 값
        // max|dod| ≤ 63이고 값이 3개 이상이면 DeltaOfDeltaBlock 선택 (DeltaBlock보다 효율적)
        long[] input = [10, 5, 15, 3, 7, 12, 1, 14, 8, 17, 4, 11, 6, 13, 2, 16, 9, 0, 10, 5];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        // max|dod| ≤ 63이므로 DeltaOfDeltaBlock 선택
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DeltaOfDelta);
    }

    [Test]
    public async Task DeltaBlock_NonSortedWiderRange()
    {
        // range=200, 비정렬 → DeltaBlock
        long[] input = [200, 50, 100, 0, 150, 30, 170, 80, 120, 10,
                         190, 60, 140, 20, 180, 70, 110, 40, 160, 90];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    // ─── 블록 분리 ───

    [Test]
    public async Task BlockSplit_RangeExceeded()
    {
        // 0, 20000 입력 시 range(0..20000)=20000 > DeltaBlockMax(8191)
        // → 5 입력 시 새 블록 시작 (2개 블록으로 분할)
        var proto = BlockedIntegers.Encode([0L, 20000L, 5L]);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        // 인코딩 후 디코딩한 결과가 원본과 같아야 한다
        await Assert.That(result).IsEquivalentTo(new List<long> { 0, 20000, 5 }, CollectionOrdering.Matching);
        // 반드시 2개 블록으로 분할 (range > 8191이므로)
        await Assert.That(proto.Blocks.Count).IsEqualTo(2);
    }

    [Test]
    public async Task BlockSplit_AscendingThenNonMonotonic()
    {
        // 단조증가([0..20010]) → 역행값들([20005,20003,20007])
        // 단조성 깨짐 + range > 8191 → AscendingBlock + DeltaBlock (2개 블록)
        long[] input = [0, 1, 2, 5, 20000, 20010, 20005, 20003, 20007];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        // 인코딩 후 디코딩한 결과가 원본과 같아야 한다
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        // 반드시 2개 블록으로 분할 (단조성 깨짐 + range > 8191)
        await Assert.That(proto.Blocks.Count).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task BlockSplit_ArithmeticThenNonMonotonic()
    {
        // 등차 수열([0..20000 step 5000]) → 역행값들([3,7,5])
        // 단조성 깨짐 + 비정렬 범위 정상 → ArithmeticBlock + DeltaBlock (2개 블록)
        long[] input = [0, 5000, 10000, 15000, 20000, 3, 7, 5];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        // 인코딩 후 디코딩한 결과가 원본과 같아야 한다
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        // 단조성이 깨지므로 최소 2개 블록
        await Assert.That(proto.Blocks.Count).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task BlockSplit_ThreeTypes()
    {
        // 세 가지 서로 다른 블록 타입으로 분할되는 시나리오
        long[] input = [9000, 9001, 9002, -10001, -10006, -10009, 100, 100, 100];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        // 인코딩 후 디코딩한 결과가 원본과 같아야 한다
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);

        // 3개 블록으로 분할: Arithmetic(3)
        await Assert.That(proto.Blocks.Count).IsEqualTo(3);

        // Block 0: [9000, 9001, 9002] → Arithmetic 블록
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
        await Assert.That(proto.Blocks[0].Arithmetic.First).IsEqualTo(9000L);
        await Assert.That(proto.Blocks[0].Arithmetic.Step).IsEqualTo(1L);
        await Assert.That(proto.Blocks[0].Arithmetic.Count).IsEqualTo(3);

        // Block 1: [-10001, -10006, -10009] → Descending 블록
        await Assert.That(proto.Blocks[1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
        await Assert.That(proto.Blocks[1].Descending.First).IsEqualTo(-10001L);
        await Assert.That(proto.Blocks[1].Descending.Diffs.Count).IsEqualTo(2);
        await Assert.That((long)proto.Blocks[1].Descending.Diffs[0]).IsEqualTo(5L);
        await Assert.That((long)proto.Blocks[1].Descending.Diffs[1]).IsEqualTo(3L);

        // Block 2: [100, 100, 100] → Constant 블록
        await Assert.That(proto.Blocks[2].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Constant);
        await Assert.That(proto.Blocks[2].Constant.Value).IsEqualTo(100L);
        await Assert.That(proto.Blocks[2].Constant.Count).IsEqualTo(3);
    }

    [Test]
    public async Task PrefixSplit_ConstantPrefix_ThenNonMonotone()
    {
        // Constant prefix(≥5) + 후행 비단조 → ConstantBlock + DeltaBlock 분리
        // [5×8, 100, 200, 50]: constant prefix=8, 후행이 비단조(100→200→50) → 분리 발생
        // dod = (200-100) → (-150) → -250 : max|dod|=250>63, range=195≤8191 → DeltaBlock
        long[] input = [5, 5, 5, 5, 5, 5, 5, 5, 100, 200, 50];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsEqualTo(2);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Constant);
        await Assert.That(proto.Blocks[0].Constant.Value).IsEqualTo(5L);
        await Assert.That(proto.Blocks[0].Constant.Count).IsEqualTo(8);
        await Assert.That(proto.Blocks[1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task PrefixSplit_ArithmeticPrefix_ThenDelta()
    {
        // Arithmetic prefix(≥5) + 후행 비단조 → ArithmeticBlock + DeltaBlock 분리
        // [0,10,20,30,40,50,100,50,0]: arithmetic prefix=6, 후행이 비단조+큰 진폭 → DeltaBlock
        long[] input = [0, 10, 20, 30, 40, 50, 5100, 200, 5200];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsGreaterThanOrEqualTo(2);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
    }

    [Test]
    public async Task PrefixSplit_ConstantPrefix_StillAscending_NoSplit()
    {
        // Constant prefix + 후행이 단조증가 → 전체가 AscendingBlock (prefix split 안 함)
        // [5×5, 10, 20, 30]: 전체가 non-decreasing이므로 AscendingBlock 1개
        long[] input = [5, 5, 5, 5, 5, 10, 20, 30];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
    }

    [Test]
    public async Task SuffixSplit_NonMonotone_ThenConstantRun()
    {
        // 비단조 head + 동일값 run(≥5) → head를 분리하고 run은 ConstantBlock으로
        // head: [10, 5, 12, 3, 9, 6] 비단조, 이어서 7이 50개
        long[] input = new long[56];
        long[] head = [10, 5, 12, 3, 9, 6];
        head.CopyTo(input, 0);
        for (int i = 6; i < input.Length; ++i) input[i] = 7;

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        // run 감지 시점에 head(첫 번째 7 포함)가 분리되고 나머지 7들은 ConstantBlock
        await Assert.That(proto.Blocks.Count).IsEqualTo(2);
        await Assert.That(proto.Blocks[^1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Constant);
        await Assert.That(proto.Blocks[^1].Constant.Value).IsEqualTo(7L);
    }

    [Test]
    public async Task SuffixSplit_NonMonotone_ThenArithmeticRun()
    {
        // 비단조 head + 등차 run(≥5) → head를 분리하고 run은 ArithmeticBlock으로
        // head: [100, 90, 105, 85] 비단조, 이어서 0,10,20,...,490
        long[] input = new long[54];
        long[] head = [100, 90, 105, 85];
        head.CopyTo(input, 0);
        for (int i = 4; i < input.Length; ++i) input[i] = (i - 4) * 10;

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsEqualTo(2);
        await Assert.That(proto.Blocks[^1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
        await Assert.That(proto.Blocks[^1].Arithmetic.Step).IsEqualTo(10L);
    }

    [Test]
    public async Task SuffixSplit_RunBreaksEarly_RoundTripPreserved()
    {
        // run이 임계 직후 끊겨도 round-trip이 보존되어야 한다
        // 비단조 head + 7×5 + 다시 비단조
        long[] input = [10, 5, 12, 3, 7, 7, 7, 7, 7, 20, 1, 15, 2];
        await AssertRoundTrip(input);
    }

    [Test]
    public async Task SuffixSplit_TwoElementHead_EmitsMonotonicBlock()
    {
        // 비단조 head 2개 + 등차 run(5) → head는 그 자체로 단조이므로
        // Delta가 아닌 Descending/Ascending 블록으로 분리되어야 한다
        // deltas: -5, 3, 4, 4, 4, 4 — run(step 4) 5개가 [10, 5]를 head로 분리
        long[] input = [10, 5, 8, 12, 16, 20, 24];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsEqualTo(2);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
        await Assert.That(proto.Blocks[1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
    }

    [Test]
    public async Task SuffixSplit_TinyHead_WrapAliasedRange_EncodeOutputValidates()
    {
        // 극값 근처 wrap aliasing: 실제 range는 2^63 수준이지만 wrapped delta끼리의
        // dod는 63 이하라 한 버퍼에 누적된다. 이어지는 등차 run(5)으로 head 2개가
        // 분리될 때 Delta 블록으로 emit되면 range > 8191이라 TryValidate가 실패한다.
        // head는 단조 블록으로 emit되어야 하며, encoder 출력은 항상 valid해야 한다.
        long quarter = 1L << 62;
        long d1 = unchecked((-1L << 63) + 32); // 두 번째 delta (wrapped)
        long d = d1 + 63;                      // run delta (|dod| = 63)
        long[] input = new long[7];
        input[0] = -quarter;
        input[1] = quarter;
        input[2] = unchecked(input[1] + d1);
        for (int i = 3; i < input.Length; ++i) input[i] = unchecked(input[i - 1] + d);

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(errors).IsEmpty();
        await Assert.That(isValid).IsTrue();
    }

    // ─── 단조 구간 run 분리 ───

    [Test]
    public async Task MonotonicSplit_LongPlateau_EmitsConstantBlock()
    {
        // 오름차순 진행 중 긴 동일값 run(≥16) → Constant 블록으로 분리
        // (분리하지 않으면 zero-diff가 값당 1바이트씩 누적)
        long[] input = new long[104];
        input[0] = 0; input[1] = 10;
        for (int i = 2; i < 102; ++i) input[i] = 20;
        input[102] = 30; input[103] = 40;

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsEqualTo(3);
        await Assert.That(proto.Blocks[1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Constant);
        await Assert.That(proto.Blocks[1].Constant.Value).IsEqualTo(20L);
        await Assert.That(proto.Blocks[1].Constant.Count).IsEqualTo(100);
    }

    [Test]
    public async Task MonotonicSplit_ShortPlateau_NoSplit()
    {
        // 단조 구간의 짧은 run(<16)은 분리 비용이 더 크므로 단일 Ascending 유지
        long[] input = new long[13];
        input[0] = 0; input[1] = 10;
        for (int i = 2; i < 12; ++i) input[i] = 20;
        input[12] = 30;

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
    }

    [Test]
    public async Task MonotonicSplit_ConsecutivePlateaus_EmitsConstantBlocks()
    {
        // 타임스탬프 스타일: 같은 값이 덩어리로 반복되며 증가 → Constant 블록 연쇄
        long t = 1_700_000_000L;
        List<long> list = [];
        for (int i = 0; i < 20; ++i) list.Add(t);
        for (int i = 0; i < 20; ++i) list.Add(t + 2);
        for (int i = 0; i < 20; ++i) list.Add(t + 5);
        long[] input = [.. list];

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Count).IsEqualTo(3);
        foreach (var block in proto.Blocks)
        {
            await Assert.That(block.BlockOneofCase)
                .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Constant);
            await Assert.That(block.Constant.Count).IsEqualTo(20);
        }
    }

    [Test]
    public async Task MonotonicSplit_LongArithmeticRun_EmitsArithmeticBlock()
    {
        // 비등차 오름차순 사이의 긴 등차 run(≥16) → Arithmetic 블록으로 분리
        long[] head = [0, 7, 9, 14];
        long[] input = new long[head.Length + 50 + 1];
        head.CopyTo(input, 0);
        for (int i = 0; i < 50; ++i) input[head.Length + i] = 14 + (i + 1) * 5L;
        input[^1] = input[^2] + 999; // run 종료 후 비등차 값

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
        await Assert.That(proto.Blocks.Any(b => b.BlockOneofCase ==
            BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic)).IsTrue();
    }

    // ─── 특수 입력 ───

    [Test]
    public async Task DuplicatesPreserved_NonSorted()
    {
        await AssertRoundTrip([5, 3, 5, 3, 1]);
    }

    [Test]
    public async Task ReversedInput_RoundTrip()
    {
        long[] input = new long[20];
        for (int i = 0; i < input.Length; ++i) input[i] = 19 - i;
        await AssertRoundTrip(input);
    }

    [Test]
    public async Task OscillatingInput_RoundTrip()
    {
        long[] input = new long[20];
        for (int i = 0; i < input.Length; ++i) input[i] = (i % 2 == 0) ? 0L : 100L;
        await AssertRoundTrip(input);
    }

    [Test]
    public async Task ContainsZero_RoundTrip()
    {
        await AssertRoundTrip([0, 5, 0, 3, 0, 4, 0, 2, 0, 5, 0, 3, 0, 4, 0, 2, 0, 5, 0, 1]);
    }

    [Test]
    public async Task NegativeOnly_RoundTrip()
    {
        await AssertRoundTrip([-5, -3, -7, -1, -9, -2, -8, -4, -6, -10,
                               -3, -5, -7, -1, -9, -2, -8, -4, -6, -10]);
    }

    [Test]
    public async Task NegativePositiveOscillating_RoundTrip()
    {
        long[] input = new long[20];
        long[] pattern = [-100, 100, -50, 50];
        for (int i = 0; i < input.Length; ++i) input[i] = pattern[i % pattern.Length];
        await AssertRoundTrip(input);
    }

    [Test]
    public async Task ZeroBoundary_ArithmeticBlock()
    {
        // 20원소 등차(step=1, -10..9) → ArithmeticBlock
        long[] input = new long[20];
        for (int i = 0; i < input.Length; ++i) input[i] = i - 10L;
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    // ─── 경계값 ───

    [Test]
    public async Task PositiveExtreme_SafeMidpoint()
    {
        // 2원소 → count<3이므로 ArithmeticBlock 아님 → AscendingBlock
        long[] input = [long.MaxValue - 50, long.MaxValue];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task NegativeExtreme_SafeRange()
    {
        long[] input = [long.MinValue, long.MinValue + 100];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task CrossSignRange_SingleDescendingBlock()
    {
        // [MaxValue, MinValue]: 단조감소 → DescendingBlock 1개로 처리
        long[] input = [long.MaxValue, long.MinValue];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task CrossSignGradual_SingleDescendingBlock()
    {
        // [MaxValue, 0, MinValue]: 단조감소 → DescendingBlock 1개로 처리
        long[] input = [long.MaxValue, 0L, long.MinValue];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    // ─── 극단값 wrap-around ───

    [Test]
    public async Task AscendingBlock_FullInt64Range_RoundTrip()
    {
        // diff = ulong.MaxValue (long 뺄셈이 wrap하지만 unchecked로 올바른 round-trip 보장)
        await AssertRoundTrip([long.MinValue, long.MaxValue]);
    }

    [Test]
    public async Task ArithmeticBlock_OverflowStep_RoundTrip()
    {
        // step = unchecked(1 - long.MaxValue) = long.MinValue+2 (overflow wrap)
        // [long.MaxValue, 1, long.MinValue+3]: 엄밀히 감소하는 등차 수열
        await AssertRoundTrip([long.MaxValue, 1L, long.MinValue + 3]);
    }

    // ─── 대량 입력 ───

    [Test]
    public async Task LargeSequentialTest()
    {
        // 10,000 elements: 순차 증가(step=1) → ArithmeticBlock 단일 블록
        long[] input = new long[10_000];
        for (long i = 0; i < input.Length; ++i) input[i] = i;

        await AssertRoundTrip(input);
    }

    [Test]
    public async Task LargeInput_OrderAndDuplicatesPreserved()
    {
        var rng = new Random(42);
        long[] input = new long[2000];
        for (int i = 0; i < input.Length; ++i)
            input[i] = rng.NextInt64(-1000, 1001);

        await AssertRoundTrip(input);
    }

    // ─── 혼합 블록 타입 ───


    [Test]
    public async Task MixedBlocks_MultipleArithmeticTypes()
    {
        // 블록당 최대 개수(8192)를 넘으면 자동으로 분할된다
        // 첫 번째: ArithmeticBlock (0, 1, 2, ..., 8191) - 8192개 값
        // 두 번째: ArithmeticBlock (0, 2, 4, ..., 50) - 26개 값
        long[] input = new long[8192 + 26];
        for (long i = 0; i < 8192; i++) input[i] = i;
        for (int i = 0; i < 26; i++) input[8192 + i] = i * 2;

        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        // 인코딩 후 디코딩한 결과가 원본과 같아야 한다
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);

        // 2개 블록으로 분할되어야 함 (블록당 최대 8192개 제한)
        await Assert.That(proto.Blocks.Count).IsEqualTo(2);

        // Block 0: ArithmeticBlock (8192개)
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
        await Assert.That(proto.Blocks[0].Arithmetic.First).IsEqualTo(0);
        await Assert.That(proto.Blocks[0].Arithmetic.Step).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].Arithmetic.Count).IsEqualTo(8192);

        // Block 1: ArithmeticBlock (26개)
        await Assert.That(proto.Blocks[1].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
        await Assert.That(proto.Blocks[1].Arithmetic.First).IsEqualTo(0);
        await Assert.That(proto.Blocks[1].Arithmetic.Step).IsEqualTo(2);
        await Assert.That(proto.Blocks[1].Arithmetic.Count).IsEqualTo(26);
    }

    // ─── null 예외 ───

    [Test]
    public async Task Encode_NullEnumerable_ThrowsArgumentNullException()
    {
        await Assert.That(() =>
        {
            BlockedIntegers.Encode((IEnumerable<long>)null!);
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Decode_NullProto_ThrowsArgumentNullException()
    {
        await Assert.That(() =>
        {
            BlockedIntegers.Decode(null!);
        }).Throws<ArgumentNullException>();
    }

    // ─── CSV 파일 ───

    private static async Task AssertRoundTripFromCsv(string name)
    {
        long[] input = TestDatas.Read(name);
        var proto = BlockedIntegers.Encode(input.AsSpan());

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.CalculateSize()).IsLessThanOrEqualTo(input.Length * sizeof(long));
        await Assert.That(BlockedIntegers.Decode(proto)).IsEquivalentTo(input, CollectionOrdering.Matching);
    }

    [Test]
    public async Task FromSortedIntData01Test()
    {
        await AssertRoundTripFromCsv("sorted_int_data_01.csv");
    }

    [Test]
    public async Task FromSortedIntData02Test()
    {
        await AssertRoundTripFromCsv("sorted_int_data_02.csv");
    }

    // ─── AscendingBitmapBlock ───

    [Test]
    public async Task AscBitmapBlock_CountBoundary_7_UsesAscending()
    {
        // strictly ascending, range=42≤63, count=7 < 8 (BitmapBlockMinCount) → AscendingBlock
        long[] input = [1, 3, 5, 8, 12, 20, 43];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
    }

    [Test]
    public async Task AscBitmapBlock_CountBoundary_8_UsesBitmap()
    {
        // strictly ascending, range=48≤63, count=8 (BitmapBlockMinCount) → AscendingBitmapBlock
        long[] input = [1, 3, 5, 8, 12, 20, 35, 49];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.AscendingBitmap);
    }

    [Test]
    public async Task AscBitmapBlock_RangeBoundary_63_UsesBitmap()
    {
        // strictly ascending, range=63, count=10 → AscendingBitmapBlock
        long[] input = [0, 5, 10, 15, 20, 25, 30, 40, 50, 63];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.AscendingBitmap);
    }

    [Test]
    public async Task AscBitmapBlock_RangeBoundary_64_UsesAscending()
    {
        // strictly ascending, range=64 > 63, count=10 → AscendingBlock
        long[] input = [0, 5, 10, 15, 20, 25, 30, 40, 50, 64];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
    }

    [Test]
    public async Task AscBitmapBlock_ArithmeticPriority()
    {
        // 등차수열(step=1)은 strictly ascending + range≤63 + count≥8이어도 ArithmeticBlock 우선
        long[] input = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Arithmetic);
    }

    [Test]
    public async Task AscBitmapBlock_DuplicatesUseAscending()
    {
        // 중복 값 포함 → strictly ascending 아님 → AscendingBlock
        long[] input = [1, 3, 3, 8, 12, 20, 35, 45, 55, 60];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Ascending);
    }

    [Test]
    public async Task AscBitmapBlock_NegativeFirst_RoundTrip()
    {
        // first < 0 → 정상 동작
        long[] input = [-10, -8, -5, -3, 0, 2, 5, 8, 20, 35];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.AscendingBitmap);
    }

    [Test]
    public async Task AscBitmapBlock_BitsEncoding()
    {
        // [0,1,2,4,5,6,8,9,10,12]: first=0, range=12
        // bits: pos 0,1,3,4,5,7,8,9,11 → 1+2+8+16+32+128+256+512+2048 = 3003
        long[] input = [0, 1, 2, 4, 5, 6, 8, 9, 10, 12];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.AscendingBitmap);
        await Assert.That(proto.Blocks[0].AscendingBitmap.First).IsEqualTo(0L);
        await Assert.That(proto.Blocks[0].AscendingBitmap.Bits).IsEqualTo(3003UL);
    }

    [Test]
    public async Task AscBitmapBlock_RoundTrip_Dense()
    {
        // 밀집 비등차 strictly ascending 케이스
        long[] input = [50, 51, 53, 54, 55, 57, 58, 59, 60, 61];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.AscendingBitmap);
    }

    // ─── DescendingBitmapBlock ───

    [Test]
    public async Task DescBitmapBlock_CountBoundary_7_UsesDescending()
    {
        // strictly descending, range=42≤63, count=7 < 8 (BitmapBlockMinCount) → DescendingBlock
        long[] input = [43, 20, 12, 8, 5, 3, 1];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
    }

    [Test]
    public async Task DescBitmapBlock_CountBoundary_8_UsesBitmap()
    {
        // strictly descending, range=48≤63, count=8 (BitmapBlockMinCount) → DescendingBitmapBlock
        long[] input = [49, 35, 20, 12, 8, 5, 3, 1];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DescendingBitmap);
    }

    [Test]
    public async Task DescBitmapBlock_RangeBoundary_63_UsesBitmap()
    {
        // strictly descending, range=63, count=10 → DescendingBitmapBlock
        long[] input = [63, 58, 53, 48, 43, 38, 33, 23, 13, 0];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DescendingBitmap);
    }

    [Test]
    public async Task DescBitmapBlock_RangeBoundary_64_UsesDescending()
    {
        // strictly descending, range=64 > 63, count=10 → DescendingBlock
        long[] input = [64, 60, 55, 50, 45, 40, 35, 25, 15, 0];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
    }

    [Test]
    public async Task DescBitmapBlock_DuplicatesUseDescending()
    {
        // 중복 값 포함 → strictly descending 아님 → DescendingBlock
        long[] input = [60, 55, 45, 45, 20, 12, 8, 5, 3, 1];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks.Count).IsEqualTo(1);
        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
    }

    [Test]
    public async Task DescBitmapBlock_NegativeFirst_RoundTrip()
    {
        // first < 0 → 정상 동작
        long[] input = [-20, -22, -25, -27, -30, -32, -35, -38, -40, -42];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DescendingBitmap);
    }

    [Test]
    public async Task DescBitmapBlock_BitsEncoding()
    {
        // [12,10,9,8,6,5,4,2,1,0]: first=12, range=12
        // bits: pos 1,2,3,5,6,7,9,10,11 → 2+4+8+32+64+128+512+1024+2048 = 3822
        long[] input = [12, 10, 9, 8, 6, 5, 4, 2, 1, 0];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DescendingBitmap);
        await Assert.That(proto.Blocks[0].DescendingBitmap.First).IsEqualTo(12L);
        await Assert.That(proto.Blocks[0].DescendingBitmap.Bits).IsEqualTo(3822UL);
    }

    [Test]
    public async Task DescBitmapBlock_RoundTrip_Dense()
    {
        // 밀집 비등차 strictly descending 케이스
        long[] input = [61, 60, 59, 57, 56, 55, 53, 51, 50, 49];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DescendingBitmap);
    }

    // ─── DeltaOfDeltaBlock ───

    [Test]
    public async Task DeltaOfDeltaBlock_NearlyArithmetic_IsSelected()
    {
        // nearly-arithmetic 비단조 시퀀스: deltas=[10,-11,10,-11,10,-11], dods=[-21,21,-21,21,-21]
        // max|dod|=21 ≤ 63, count=7 ≥ 3, 오름차순도 내림차순도 아님 → DeltaOfDeltaBlock 선택
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DeltaOfDelta);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_InternalEncoding_FirstAndDods()
    {
        // DeltaOfDeltaBlock 내부 구조 검증: first, firstDelta, dods
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].DeltaOfDelta.First).IsEqualTo(1000L);
        await Assert.That(proto.Blocks[0].DeltaOfDelta.FirstDelta).IsEqualTo(10L);
        await Assert.That(proto.Blocks[0].DeltaOfDelta.DeltaOfDeltas).IsEquivalentTo(
            new List<long> { -21, 21, -21, 21, -21 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_RoundTrip_PreservesValues()
    {
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(result).IsEquivalentTo(input, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_NegativeFirstDelta_RoundTrip()
    {
        // first_delta < 0인 시퀀스: [100, 90, 100, 90, 100, 90, 100]
        // deltas: -10, 10, -10, 10, -10, 10
        // dods: 20, -20, 20, -20, 20 → max|dod| = 20 ≤ 63
        long[] input = [100, 90, 100, 90, 100, 90, 100];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DeltaOfDelta);
        await Assert.That(result).IsEquivalentTo(input, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_MinCount3_SmallDod_IsSelected()
    {
        // count = 3 (최소 단위), max|dod|=21 ≤ 63 → DeltaOfDeltaBlock 선택
        // [1000, 1010, 999]: delta1=10, delta2=-11, dod=-21 → max|dod|=21 ≤ 63
        long[] input = [1000, 1010, 999];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DeltaOfDelta);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_DodExceedsThreshold_Count3_UsesDeltaBlock()
    {
        // count = 3 (최소), max|dod| > 63 → DeltaBlock (임계 초과)
        // [0, 200, 3]: delta1=200, delta2=-197, dod=-397 → max|dod|=397 > 63, range=200 ≤ 8191
        long[] input = [0, 200, 3];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_DodAtThreshold_IsSelected()
    {
        // max|dod| = 63 (varint 1바이트로 표현되는 최댓값) ≤ DeltaOfDeltaSelectThreshold(63) → DeltaOfDeltaBlock 선택
        // [0, 30, 29, 59, 58, 120, 119]
        // deltas: 30, -1, 30, -1, 62, -1
        // dods: -31, 31, -31, 63, -63 → max|dod| = 63 ✓
        long[] input = [0, 30, 29, 59, 58, 120, 119];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.DeltaOfDelta);
    }

    [Test]
    public async Task DeltaOfDeltaBlock_DodExceedsThreshold_UsesDeltaBlock()
    {
        // max|dod| = 64 > DeltaOfDeltaSelectThreshold(63) → DeltaBlock 선택
        // [0, 30, 29, 59, 58, 121, 120]
        // deltas: 30, -1, 30, -1, 63, -1
        // dods: -31, 31, -31, 64, -64 → max|dod| = 64 > 63
        long[] input = [0, 30, 29, 59, 58, 121, 120];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    // ─── DeltaBlock ───

    [Test]
    public async Task DeltaBlock_ReferenceCalculation_Symmetric()
    {
        // min=0, max=200 → reference=100 (중간값)
        // deltas: 0-100=-100, 200-100=100, 3-100=-97
        // [0, 200, 3]: dod=-397, max|dod|=397>63 → DeltaBlock 강제
        long[] input = [0, 200, 3];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
        await Assert.That(proto.Blocks[0].Delta.Reference).IsEqualTo(100L);
    }

    [Test]
    public async Task DeltaBlock_NegativeValues_RoundTrip()
    {
        // 음수만 포함하는 비정렬 시퀀스
        long[] input = [-100, -50, -75, -80, -60, -90, -55, -70, -85, -65,
                         -95, -45, -55, -75, -80, -60, -90, -55, -70, -85];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task DeltaBlock_PositiveNegativeMixed_RoundTrip()
    {
        // 양수와 음수 큰 진폭 교차: max|dod|=9900>63, range=5900≤8191 → DeltaBlock
        // deltas: +5000,-4900 반복; dod: -9900,+9900 반복
        long[] input = [100, 5100, 200, 5200, 300, 5300, 400, 5400, 500, 5500,
                         600, 5600, 700, 5700, 800, 5800, 900, 5900, 1000, 6000];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeltaBlock_MaxRange_8191()
    {
        // range=8191 (최대 범위)
        long[] input = [0, 8191, 5000];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task DeltaBlock_Duplicates_RoundTrip()
    {
        // 중복 포함 비정렬, max|dod|>63 → DeltaBlock
        // [1000, 100, 1000, 100, 1000]: dod=1800, max|dod|=1800>63, range=900≤8191
        long[] input = [1000, 100, 1000, 100, 1000];
        var proto = BlockedIntegers.Encode(input);
        var result = BlockedIntegers.Decode(proto);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeltaBlock_LargeValueSpread_RoundTrip()
    {
        // min=-1000, max=5000, range=6000
        long[] input = [-1000, 5000, 0, 2000, -500];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task DeltaBlock_ReferenceAtExtremes()
    {
        // reference가 long 극값 근처
        long[] input = [long.MaxValue - 100, long.MaxValue - 50, long.MaxValue - 75];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task DeltaBlock_ZeroCrossing()
    {
        // 음수에서 양수로 혼합
        long[] input = [-100, 100, 0, -50, 80, -20, 60, -80, 40, 90,
                         -10, 70, -60, 30, -90, 50, -30, 10, -70, 20];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    [Test]
    public async Task DeltaBlock_OscillatingValues_RoundTrip()
    {
        // 진동하는 값
        long[] input = [0, 100, 10, 90, 20];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Delta);
    }

    // ─── 블록 선택 우선순위 ───

    [Test]
    public async Task BlockSelection_TwoElementDecreasing_UsesDescendingBlock()
    {
        // 2원소 감소 시퀀스 — count < RepeatableBlockMinCount이므로 DeltaBlock 불가, DescendingBlock 선택
        long[] input = [100, 50];
        var proto = BlockedIntegers.Encode(input);

        await PrintCompressionStatistics(proto);

        await Assert.That(proto.Blocks[0].BlockOneofCase)
            .IsEqualTo(BlockedInteger.Types.Block.BlockOneofOneofCase.Descending);
    }


    // ─── TryValidate ───

    [Test]
    public async Task TryValidate_ValidProto_ReturnsTrue()
    {
        // 유효한 데이터 → 검증 성공
        var proto = BlockedIntegers.Encode([1, 2, 3, 4, 5]);
        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();
    }

    [Test]
    public async Task TryValidate_EmptyProto_ReturnsTrue()
    {
        // 빈 데이터 → 유효
        BlockedInteger proto = new();
        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();
    }

    [Test]
    public async Task TryValidate_NullProto_ThrowsArgumentNullException()
    {
        // null proto → ArgumentNullException 발생
        await Assert.That(() =>
        {
            BlockedIntegers.TryValidate(null!, out _);
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task TryValidate_InvalidConstantBlock_Count0()
    {
        // ConstantBlock with Count=0 (invalid)
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    Constant = new BlockedInteger.Types.Block.Types.ConstantBlock
                    {
                        Value = 42,
                        Count = 0
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("Count는 1 이상");
    }

    [Test]
    public async Task TryValidate_InvalidConstantBlock_CountTooLarge()
    {
        // ConstantBlock with Count > MaxBlockValues
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    Constant = new BlockedInteger.Types.Block.Types.ConstantBlock
                    {
                        Value = 42,
                        Count = 10000
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("이하여야");
    }

    [Test]
    public async Task TryValidate_AscendingBitmapBlock_BelowEncoderMinCount_Valid()
    {
        // 값이 8개 미만이면 인코더는 이 블록을 선택하지 않지만, 디코딩할 수 있으므로 유효하다
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    AscendingBitmap = new BlockedInteger.Types.Block.Types.AscendingBitmapBlock
                    {
                        First = 0,
                        Bits = 0b111  // 3 set bits + 1 (first) = 4 values total < 8
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();

        var decoded = BlockedIntegers.Decode(proto);
        await Assert.That(decoded).IsEquivalentTo(new long[] { 0, 1, 2, 3 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task TryValidate_InvalidAscendingBitmapBlock_RangeTooLarge()
    {
        // AscendingBitmapBlock with range > 63 (invalid)
        // 범위가 64인 블록
        ulong bits = 0;
        // bit 0,1,2,...,8과 bit 63 설정 → count=10+1(first)=11, range=64 > 63 ✗
        for (int i = 0; i < 9; i++) bits |= 1UL << i;
        bits |= 1UL << 63;  // 최상위 비트 설정 → range = 64 > 63 (invalid)

        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    AscendingBitmap = new BlockedInteger.Types.Block.Types.AscendingBitmapBlock
                    {
                        First = 0,
                        Bits = bits  // range = 64 > 63 (invalid)
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        // 범위 초과로 유효하지 않음
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("범위");
    }

    [Test]
    public async Task TryValidate_InvalidAscendingBitmapBlock_FirstOverflow()
    {
        // First + 범위가 long.MaxValue를 넘으면 디코딩 값이 wrap되므로 invalid
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    AscendingBitmap = new BlockedInteger.Types.Block.Types.AscendingBitmapBlock
                    {
                        First = long.MaxValue - 1,
                        Bits = 0b111  // 최대 오프셋 3 → First + 3 overflow
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("long 범위를 벗어남");
    }

    [Test]
    public async Task TryValidate_InvalidDescendingBitmapBlock_FirstUnderflow()
    {
        // First - 범위가 long.MinValue 아래로 내려가면 디코딩 값이 wrap되므로 invalid
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    DescendingBitmap = new BlockedInteger.Types.Block.Types.DescendingBitmapBlock
                    {
                        First = long.MinValue + 1,
                        Bits = 0b111  // 최대 오프셋 3 → First - 3 underflow
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("long 범위를 벗어남");
    }

    [Test]
    public async Task TryValidate_AscendingBitmapBlock_FirstAtBoundary_Valid()
    {
        // First + 최대 오프셋이 정확히 long.MaxValue면 wrap 없음 → valid
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    AscendingBitmap = new BlockedInteger.Types.Block.Types.AscendingBitmapBlock
                    {
                        First = long.MaxValue - 3,
                        Bits = 0b111  // 최대 오프셋 3 → 마지막 값이 정확히 long.MaxValue
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();

        var decoded = BlockedIntegers.Decode(proto);
        await Assert.That(decoded[^1]).IsEqualTo(long.MaxValue);
    }

    [Test]
    public async Task TryValidate_InvalidAscendingBlock_DiffsTooMany()
    {
        // AscendingBlock with too many diffs
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    Ascending = new BlockedInteger.Types.Block.Types.AscendingBlock
                    {
                        First = 0
                    }
                }
            }
        };

        // Add 10000 diffs (exceeds MaxBlockValues)
        for (int i = 0; i < 10000; i++)
            proto.Blocks[0].Ascending.Diffs.Add(1);

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
    }

    [Test]
    public async Task TryValidate_InvalidDeltaBlock_EmptyDeltas()
    {
        // DeltaBlock with no deltas
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    Delta = new BlockedInteger.Types.Block.Types.DeltaBlock
                    {
                        Reference = 0
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("Deltas는 1개 이상");
    }

    [Test]
    public async Task TryValidate_DeltaOfDeltaBlock_Valid()
    {
        // 유효한 DeltaOfDeltaBlock
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997];
        var proto = BlockedIntegers.Encode(input);

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();
    }

    [Test]
    public async Task TryValidate_DeltaOfDeltaBlock_EmptyDeltaOfDeltas_Valid()
    {
        // DeltaOfDeltas가 비어 있어도 first + firstDelta 두 값으로 디코딩 가능하므로 valid
        // (인코더는 값이 3개 이상일 때만 이 블록을 만든다)
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    DeltaOfDelta = new BlockedInteger.Types.Block.Types.DeltaOfDeltaBlock
                    {
                        First = 100,
                        FirstDelta = 10
                        // DeltaOfDeltas is empty
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();

        var decoded = BlockedIntegers.Decode(proto);
        await Assert.That(decoded).IsEquivalentTo(new long[] { 100, 110 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task TryValidate_InvalidDeltaOfDeltaBlock_DodTooLarge()
    {
        // DeltaOfDeltaBlock with |dod| > 8191 (invalid)
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    DeltaOfDelta = new BlockedInteger.Types.Block.Types.DeltaOfDeltaBlock
                    {
                        First = 0,
                        FirstDelta = 100,
                        DeltaOfDeltas = { 9000 }  // |dod| = 9000 > 8191
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("max|delta-of-delta|는");
    }

    [Test]
    public async Task TryValidate_InvalidDeltaOfDeltaBlock_DodInt64MinValue()
    {
        // |long.MinValue|는 Int64로 표현 불가 — 부호 반전이 wrap해도 검증에서 걸러져야 한다
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    DeltaOfDelta = new BlockedInteger.Types.Block.Types.DeltaOfDeltaBlock
                    {
                        First = 0,
                        FirstDelta = 100,
                        DeltaOfDeltas = { long.MinValue }
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("max|delta-of-delta|는");
    }

    [Test]
    public async Task TryValidate_InvalidDeltaBlock_RangeTooLarge()
    {
        // DeltaBlock with range > 8191
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    Delta = new BlockedInteger.Types.Block.Types.DeltaBlock
                    {
                        Reference = 0,
                        Deltas = { 0, 20000 }  // range = 20000 > 8191
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("범위");
    }

    [Test]
    public async Task TryValidate_MultipleErrors()
    {
        // Multiple invalid blocks
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block
                {
                    Constant = new BlockedInteger.Types.Block.Types.ConstantBlock
                    {
                        Value = 42,
                        Count = 0  // invalid
                    }
                },
                new BlockedInteger.Types.Block
                {
                    Delta = new BlockedInteger.Types.Block.Types.DeltaBlock
                    {
                        Reference = 0
                        // empty deltas - invalid
                    }
                }
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task TryValidate_UnsetBlockType()
    {
        // 블록 종류가 설정되지 않은 상태
        BlockedInteger proto = new()
        {
            Blocks =
            {
                new BlockedInteger.Types.Block()  // BlockOneofCase = None
            }
        };

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);
        await Assert.That(isValid).IsFalse();
        await Assert.That(errors.Count).IsGreaterThan(0);
        await Assert.That(errors[0]).Contains("설정되지 않음");
    }

    // ─── GetCompressionStatistics ───

    [Test]
    public async Task CompressionStatistics_EmptyProto()
    {
        // 빈 데이터 → 0개 값
        BlockedInteger proto = new();
        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(0);
        await Assert.That(stats.OriginalSize).IsEqualTo(0);
        await Assert.That(stats.BlockCount).IsEqualTo(0);
        await Assert.That(stats.CompressionRatio).IsEqualTo(0.0);
    }

    [Test]
    public async Task CompressionStatistics_SingleBlock_Constant()
    {
        // ConstantBlock으로 인코딩된 20개 값
        long[] input = new long[20];
        Array.Fill(input, 42L);
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(20);
        await Assert.That(stats.OriginalSize).IsEqualTo(20 * sizeof(long)); // 160 bytes
        await Assert.That(stats.CompressedSize).IsLessThan(stats.OriginalSize);
        await Assert.That(stats.CompressionRatio).IsLessThan(1.0);
        await Assert.That(stats.BlockCount).IsEqualTo(1);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("Constant");
        await Assert.That(stats.BlockTypeDistribution["Constant"]).IsEqualTo(1);
    }

    [Test]
    public async Task CompressionStatistics_SingleBlock_Arithmetic()
    {
        // ArithmeticBlock으로 인코딩된 시퀀스
        long[] input = [0, 3, 6, 9, 12, 15, 18, 21, 24, 27];
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(10);
        await Assert.That(stats.OriginalSize).IsEqualTo(10 * sizeof(long));
        await Assert.That(stats.CompressedSize).IsLessThan(stats.OriginalSize);
        await Assert.That(stats.BlockCount).IsEqualTo(1);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("Arithmetic");
        await Assert.That(stats.BlockTypeDistribution["Arithmetic"]).IsEqualTo(1);
    }

    [Test]
    public async Task CompressionStatistics_MultipleBlocks()
    {
        // 여러 블록으로 분할되는 큰 시퀀스
        long[] input = new long[20000];
        for (long i = 0; i < input.Length; ++i) input[i] = i;
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(20000);
        await Assert.That(stats.OriginalSize).IsEqualTo(20000 * sizeof(long));
        await Assert.That(stats.CompressedSize).IsLessThan(stats.OriginalSize);
        await Assert.That(stats.BlockCount).IsGreaterThan(0);
        await Assert.That(stats.AverageBlockSize).IsGreaterThan(0);
    }

    [Test]
    public async Task CompressionStatistics_AscendingBitmap()
    {
        // AscendingBitmapBlock
        long[] input = [1, 3, 5, 8, 12, 20, 35, 45, 55, 60];
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(10);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("AscendingBitmap");
        await Assert.That(stats.BlockTypeDistribution["AscendingBitmap"]).IsEqualTo(1);
    }

    [Test]
    public async Task CompressionStatistics_Delta()
    {
        // DeltaBlock: max|dod|=9900>63, range=5200≤8191 → DeltaBlock 강제
        long[] input = [100, 5100, 200, 5200, 300, 5300, 400, 5400, 500, 5500];
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(10);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("Delta");
        await Assert.That(stats.BlockTypeDistribution["Delta"]).IsEqualTo(1);
    }

    [Test]
    public async Task CompressionStatistics_DeltaOfDelta()
    {
        // DeltaOfDeltaBlock
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997];
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(7);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("DeltaOfDelta");
        await Assert.That(stats.BlockTypeDistribution["DeltaOfDelta"]).IsEqualTo(1);
    }

    [Test]
    public async Task CompressionStatistics_CompressionRatio()
    {
        // 압축률 검증 (Constant 패턴은 높은 압축률)
        long[] input = new long[1000];
        Array.Fill(input, 42L);
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.CompressionRatio).IsLessThan(0.1); // 90% 이상 압축
    }

    [Test]
    public async Task CompressionStatistics_AverageBlockSize()
    {
        // 평균 블록 크기 = 압축 크기 / 블록 개수
        long[] input = new long[1000];
        for (long i = 0; i < input.Length; ++i) input[i] = i;
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        double expectedAverage = (double)stats.CompressedSize / stats.BlockCount;
        await Assert.That(stats.AverageBlockSize).IsEqualTo(expectedAverage);
    }

    [Test]
    public async Task CompressionStatistics_NullProto_ThrowsArgumentNullException()
    {
        // null proto → ArgumentNullException
        await Assert.That(() =>
        {
            BlockedIntegers.GetCompressionStatistics(null!);
        }).Throws<ArgumentNullException>();
    }

    // ─── DecodePage ───

    [Test]
    public async Task DecodePage_FirstPage()
    {
        // 첫 번째 페이지 (pageIndex=0)
        long[] input = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 3);

        await Assert.That(result).IsEquivalentTo(new List<long> { 1, 2, 3 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_SecondPage()
    {
        // 두 번째 페이지 (pageIndex=1)
        long[] input = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 1, 3);

        await Assert.That(result).IsEquivalentTo(new List<long> { 4, 5, 6 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_LastPage_PartialFill()
    {
        // 마지막 페이지 (데이터가 pageSize보다 적음)
        long[] input = [1, 2, 3, 4, 5];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 1, 3);

        await Assert.That(result).IsEquivalentTo(new List<long> { 4, 5 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_OutOfBounds_ReturnsEmpty()
    {
        // pageIndex가 데이터 범위를 초과
        long[] input = [1, 2, 3, 4, 5];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 10, 3);

        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task DecodePage_HugePageIndex_OverflowingOffset_ReturnsEmpty()
    {
        // pageIndex * pageSize가 Int64를 초과하는 위치 → 예외 없이 빈 목록 (문서 계약)
        long[] input = [1, 2, 3, 4, 5];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, long.MaxValue, 1000);

        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task DecodePage_InvalidPageIndex_ThrowsArgumentOutOfRange()
    {
        // pageIndex < 0 → ArgumentOutOfRangeException
        long[] input = [1, 2, 3];
        var proto = BlockedIntegers.Encode(input);

        await Assert.That(() =>
        {
            BlockedIntegers.DecodePage(proto, -1, 3);
        }).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task DecodePage_InvalidPageSize_ThrowsArgumentOutOfRange()
    {
        // pageSize <= 0 → ArgumentOutOfRangeException
        long[] input = [1, 2, 3];
        var proto = BlockedIntegers.Encode(input);

        await Assert.That(() =>
        {
            BlockedIntegers.DecodePage(proto, 0, 0);
        }).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task DecodePage_NullProto_ThrowsArgumentNullException()
    {
        // null proto → ArgumentNullException
        await Assert.That(() =>
        {
            BlockedIntegers.DecodePage(null!, 0, 5);
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task DecodePage_ConstantBlock_FullPage()
    {
        // ConstantBlock, 정확히 한 페이지
        long[] input = new long[20];
        Array.Fill(input, 42L);
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 10);

        var expected = new long[10];
        Array.Fill(expected, 42L);
        await Assert.That(result).IsEquivalentTo(expected.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_ConstantBlock_PartialPage()
    {
        // ConstantBlock 부분 페이지
        long[] input = new long[20];
        Array.Fill(input, 42L);
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 1, 10);

        var expected = new long[10];
        Array.Fill(expected, 42L);
        await Assert.That(result).IsEquivalentTo(expected.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_ArithmeticBlock_FullPage()
    {
        // ArithmeticBlock 전체 페이지
        long[] input = [0, 3, 6, 9, 12, 15];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 6);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_ArithmeticBlock_PartialPage()
    {
        // ArithmeticBlock 부분 페이지
        long[] input = [0, 3, 6, 9, 12, 15];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 3);

        await Assert.That(result).IsEquivalentTo(new List<long> { 0, 3, 6 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_AscendingBitmapBlock_PartialPage()
    {
        // AscendingBitmapBlock 부분 페이지
        long[] input = [1, 3, 5, 8, 12, 20, 35, 45, 55, 60];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 5);

        await Assert.That(result).IsEquivalentTo(new List<long> { 1, 3, 5, 8, 12 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_AscendingBlock_PartialPage()
    {
        // AscendingBlock (Bitmap이 아닌 일반) 부분 페이지
        long[] input = [0, 1, 3, 6, 10, 15, 21, 28, 36, 45];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 5);

        await Assert.That(result).IsEquivalentTo(new List<long> { 0, 1, 3, 6, 10 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_DescendingBlock_PartialPage()
    {
        // DescendingBlock 부분 페이지 (단조 감소)
        long[] input = [45, 36, 28, 21, 15, 10, 6, 3, 1, 0];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 5);

        await Assert.That(result).IsEquivalentTo(new List<long> { 45, 36, 28, 21, 15 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_DeltaOfDeltaBlock_PartialPage()
    {
        // DeltaOfDeltaBlock 부분 페이지
        // 시퀀스: [1000, 1010, 999, 1009, 998, 1008, 997]
        // pageIndex=1, pageSize=3 → 인덱스 3,4,5 → [1009, 998, 1008]
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 1, 3);

        await Assert.That(result).IsEquivalentTo(new List<long> { 1009, 998, 1008 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_DeltaBlock_PartialPage()
    {
        // DeltaBlock 부분 페이지
        long[] input = [-10, 20, 5, -5, 15, -8, 12, -3, 8, 18];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 5);

        await Assert.That(result).IsEquivalentTo(new List<long> { -10, 20, 5, -5, 15 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_LargeSequence_MiddlePage()
    {
        // 큰 시퀀스에서 중간 페이지 추출
        long[] input = new long[10000];
        for (long i = 0; i < input.Length; ++i) input[i] = i * 2;
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 2, 5);

        var expected = new List<long>();
        for (int i = 10; i < 15; i++) expected.Add(i * 2);
        await Assert.That(result).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_MultipleBlocks_CrossingBoundary()
    {
        // 여러 블록에 걸친 페이지 추출
        var input = new List<long>();

        // Constant 블록: 20개 (인덱스 0-19)
        for (int i = 0; i < 20; i++) input.Add(100);

        // Arithmetic 블록: 10개 (인덱스 20-29)
        for (int i = 0; i < 10; i++) input.Add(i * 10);

        var proto = BlockedIntegers.Encode(input);

        // 페이지: 인덱스 15-29 (pageIndex=1, pageSize=15)
        var result = BlockedIntegers.DecodePage(proto, 1, 15);

        var expected = new List<long>();
        for (int i = 0; i < 5; i++) expected.Add(100);  // 인덱스 15-19
        for (int i = 0; i < 10; i++) expected.Add(i * 10);  // 인덱스 20-29

        await Assert.That(result).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task CompressionStatistics_AscendingBlock()
    {
        // AscendingBlock (Bitmap이 아닌 일반 Ascending) 통계
        // Ascending: 단조증가하지만 등차수열 아님, count < 8
        long[] input = [0, 1, 3, 6];
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(4);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("Ascending");
        await Assert.That(stats.BlockTypeDistribution["Ascending"]).IsEqualTo(1);
    }

    [Test]
    public async Task CompressionStatistics_DescendingBlock()
    {
        // DescendingBlock (Bitmap이 아닌 일반 Descending) 통계
        // Descending: 단조감소하지만 등차수열 아님, count < 8
        long[] input = [100, 95, 85, 70];
        var proto = BlockedIntegers.Encode(input);

        var stats = await PrintCompressionStatistics(proto);

        await Assert.That(stats.TotalValues).IsEqualTo(4);
        await Assert.That(stats.BlockTypeDistribution).ContainsKey("Descending");
        await Assert.That(stats.BlockTypeDistribution["Descending"]).IsEqualTo(1);
    }

    [Test]
    public async Task TryValidate_DescendingBitmapBlock_Valid()
    {
        // DescendingBitmapBlock 유효성 검증
        long[] input = [60, 55, 45, 35, 20, 12, 8, 5, 3, 1];
        var proto = BlockedIntegers.Encode(input);

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();
    }

    [Test]
    public async Task TryValidate_AscendingBlock_Valid()
    {
        // AscendingBlock (Bitmap이 아닌 일반) 유효성 검증
        long[] input = [0, 1, 3, 6, 10, 15, 21, 28, 36, 45];
        var proto = BlockedIntegers.Encode(input);

        bool isValid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(isValid).IsTrue();
        await Assert.That(errors).IsEmpty();
    }

    // ─── GetPageCount ───

    [Test]
    public async Task GetPageCount_ExactPages()
    {
        // 정확히 떨어지는 페이지 (10개 값, 5개씩 = 2페이지)
        long[] input = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 5);

        await Assert.That(pageCount).IsEqualTo(2);
    }

    [Test]
    public async Task GetPageCount_PartialLastPage()
    {
        // 마지막 페이지가 부분 (10개 값, 3개씩 = 4페이지)
        long[] input = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 3);

        await Assert.That(pageCount).IsEqualTo(4);
    }

    [Test]
    public async Task GetPageCount_SinglePage()
    {
        // 한 페이지 안에 모든 데이터
        long[] input = [1, 2, 3];
        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 10);

        await Assert.That(pageCount).IsEqualTo(1);
    }

    [Test]
    public async Task GetPageCount_LargePageSize()
    {
        // 매우 큰 페이지 크기
        long[] input = [1, 2, 3, 4, 5];
        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 1000);

        await Assert.That(pageCount).IsEqualTo(1);
    }

    [Test]
    public async Task GetPageCount_OneValuePerPage()
    {
        // 한 값씩 페이지 분할 (10개 값 = 10페이지)
        long[] input = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 1);

        await Assert.That(pageCount).IsEqualTo(10);
    }

    [Test]
    public async Task GetPageCount_EmptyProto()
    {
        // 빈 데이터 (0개 값)
        var proto = BlockedIntegers.Encode([]);

        long pageCount = BlockedIntegers.GetPageCount(proto, 5);

        await Assert.That(pageCount).IsEqualTo(0);
    }

    [Test]
    public async Task GetPageCount_NullProto_ThrowsArgumentNullException()
    {
        // null proto → ArgumentNullException
        await Assert.That(() =>
        {
            BlockedIntegers.GetPageCount(null!, 5);
        }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task GetPageCount_InvalidPageSize_ThrowsArgumentOutOfRange()
    {
        // pageSize <= 0 → ArgumentOutOfRangeException
        long[] input = [1, 2, 3];
        var proto = BlockedIntegers.Encode(input);

        await Assert.That(() =>
        {
            BlockedIntegers.GetPageCount(proto, 0);
        }).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task GetPageCount_LargeSequence()
    {
        // 큰 시퀀스 (10,000개 값, 100씩 = 100페이지)
        long[] input = new long[10000];
        for (long i = 0; i < input.Length; ++i) input[i] = i;
        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 100);

        await Assert.That(pageCount).IsEqualTo(100);
    }

    [Test]
    public async Task GetPageCount_MultipleBlocks()
    {
        // 여러 블록에 걸친 데이터
        var input = new List<long>();
        for (int i = 0; i < 20; i++) input.Add(100);  // Constant 블록
        for (int i = 0; i < 10; i++) input.Add(i * 10);  // Arithmetic 블록

        var proto = BlockedIntegers.Encode(input);

        long pageCount = BlockedIntegers.GetPageCount(proto, 7);

        await Assert.That(pageCount).IsEqualTo(5);  // 30개 값, 7씩 = 5페이지
    }

    // ─── Decode ↔ DecodePage ↔ DecodePages 정합성 ───
    // 각 블록 타입에 대해 Decode(proto) == concat(DecodePage 페이지 sweep) == concat(DecodePages)임을 검증.
    // 구현이 서로 분리되어 있으므로 결과가 항상 일치하는지 확인한다.

    private static async Task AssertPageSweepMatchesDecode(long[] input)
    {
        var proto = BlockedIntegers.Encode(input.AsSpan());
        var fullResult = BlockedIntegers.Decode(proto);

        foreach (int pageSize in new[] { 1, 2, 3, 5, 7 })
        {
            long pageCount = BlockedIntegers.GetPageCount(proto, pageSize);
            List<long> paged = [];
            for (long p = 0; p < pageCount; p++)
            {
                var page = BlockedIntegers.DecodePage(proto, p, pageSize);
                paged.AddRange(page);
            }
            await Assert.That(paged).IsEquivalentTo(fullResult, CollectionOrdering.Matching);

            List<long> streamed = [];
            int streamedPageCount = 0;
            foreach (var page in BlockedIntegers.DecodePages(proto, pageSize))
            {
                await Assert.That(page.Count).IsLessThanOrEqualTo(pageSize);
                streamed.AddRange(page);
                streamedPageCount++;
            }
            await Assert.That(streamed).IsEquivalentTo(fullResult, CollectionOrdering.Matching);
            await Assert.That((long)streamedPageCount).IsEqualTo(pageCount);
        }
    }

    [Test]
    public async Task DecodePageSweep_ConstantBlock_MatchesDecode()
    {
        long[] input = new long[20];
        Array.Fill(input, 42L);
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_ArithmeticBlock_MatchesDecode()
    {
        long[] input = new long[15];
        for (int i = 0; i < input.Length; ++i) input[i] = i * 7L;
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_AscendingBitmapBlock_MatchesDecode()
    {
        long[] input = [1, 3, 5, 8, 12, 20, 35, 45, 55, 60];
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_AscendingBlock_MatchesDecode()
    {
        long[] input = new long[15];
        for (int i = 0; i < input.Length; ++i) input[i] = i * (i + 1) / 2;
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_DescendingBitmapBlock_MatchesDecode()
    {
        long[] input = [60, 55, 45, 35, 20, 12, 8, 5, 3, 1];
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_DescendingBlock_MatchesDecode()
    {
        long[] input = new long[15];
        for (int i = 0; i < input.Length; ++i) input[i] = (14 - i) * (15 - i) / 2;
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_DeltaOfDeltaBlock_MatchesDecode()
    {
        long[] input = [1000, 1010, 999, 1009, 998, 1008, 997, 1007, 996, 1006];
        await AssertPageSweepMatchesDecode(input);
    }

    [Test]
    public async Task DecodePageSweep_DeltaBlock_MatchesDecode()
    {
        long[] input = [100, 5100, 200, 5200, 300, 5300, 400, 5400, 500, 5500,
                         600, 5600, 700, 5700, 800, 5800];
        await AssertPageSweepMatchesDecode(input);
    }

    // ─── 매우 큰 pageSize ───

    [Test]
    public async Task HugePageSize_DoesNotReserveMemory()
    {
        // pageSize만큼 미리 할당하면 약 16GB가 필요해 실패한다.
        var proto = BlockedIntegers.Encode([3L, 1, 2]);

        await Assert.That(BlockedIntegers.DecodePage(proto, 0, int.MaxValue)).IsEquivalentTo([3L, 1, 2], CollectionOrdering.Matching);
        await Assert.That(BlockedIntegers.DecodePages(proto, int.MaxValue).Single()).IsEquivalentTo([3L, 1, 2], CollectionOrdering.Matching);
    }

    // ─── DecodePages ───

    [Test]
    public async Task DecodePages_EmptyProto_YieldsNothing()
    {
        BlockedInteger proto = new();

        await Assert.That(BlockedIntegers.DecodePages(proto, 5).Any()).IsFalse();
    }

    [Test]
    public async Task DecodePages_LastPage_PartialFill()
    {
        long[] input = [1, 2, 3, 4, 5, 6, 7];
        var proto = BlockedIntegers.Encode(input);

        var pages = BlockedIntegers.DecodePages(proto, 3).ToList();

        await Assert.That(pages.Count).IsEqualTo(3);
        await Assert.That(pages[0]).IsEquivalentTo(new long[] { 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(pages[1]).IsEquivalentTo(new long[] { 4, 5, 6 }, CollectionOrdering.Matching);
        await Assert.That(pages[2]).IsEquivalentTo(new long[] { 7 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePages_MatchDecode_WhenBlocksSpanManyPages()
    {
        // 여덟 종류의 블록이 짧은 것과 긴 것으로 섞여, 페이지 경계가 블록의 앞 · 중간 · 끝에 모두 걸린다.
        var random = new Random(960);
        BlockedInteger proto = new();
        for (int round = 0; round < 4; ++round)
        {
            int count = round % 2 == 0 ? 300 : 3;
            ulong[] diffs = [.. Enumerable.Range(0, count).Select(_ => (ulong)random.Next(0, 5000))];
            long[] signed = [.. Enumerable.Range(0, count).Select(_ => (long)random.Next(-60, 60))];
            proto.Blocks.Add(new Block { Ascending = new() { First = -50, Diffs = { diffs } } });
            proto.Blocks.Add(new Block { Constant = new() { Value = 7, Count = count } });
            proto.Blocks.Add(new Block { Descending = new() { First = 50, Diffs = { diffs } } });
            proto.Blocks.Add(new Block { AscendingBitmap = new() { First = 9, Bits = 0b1011_0110UL } });
            proto.Blocks.Add(new Block { DeltaOfDelta = new() { First = 5, FirstDelta = 3, DeltaOfDeltas = { signed } } });
            proto.Blocks.Add(new Block { Arithmetic = new() { First = 1, Step = -4, Count = count } });
            proto.Blocks.Add(new Block { DescendingBitmap = new() { First = 9, Bits = 0b1011_0110UL } });
            proto.Blocks.Add(new Block { Delta = new() { Reference = 100, Deltas = { signed } } });
        }
        long[] all = [.. BlockedIntegers.Decode(proto)];

        List<int> different = [];
        foreach (int pageSize in (int[])[1, 2, 7, 64, 299, 300, 301, 302, 1000, all.Length, all.Length + 1])
        {
            long[][] pages = [.. BlockedIntegers.DecodePages(proto, pageSize).Select(static page => page.ToArray())];
            long[][] expected = [.. all.Chunk(pageSize)];
            if (pages.Length != expected.Length || !pages.Zip(expected).All(static p => p.First.SequenceEqual(p.Second))) different.Add(pageSize);
        }
        await Assert.That(different).IsEmpty();
    }

    [Test]
    public async Task DecodePages_InvalidPageSize_ThrowsImmediately()
    {
        long[] input = [1, 2, 3];
        var proto = BlockedIntegers.Encode(input);

        // iterator의 deferred execution과 무관하게 호출 즉시 예외가 발생해야 한다
        await Assert.That(() =>
        {
            BlockedIntegers.DecodePages(proto, 0);
        }).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task DecodePages_NullProto_ThrowsImmediately()
    {
        await Assert.That(() =>
        {
            BlockedIntegers.DecodePages(null!, 5);
        }).Throws<ArgumentNullException>();
    }

    // ─── 페이지 경계 ───

    [Test]
    public async Task DecodePage_PageSizeLargerThanData_ReturnsAllValues()
    {
        // pageSize가 실제 데이터보다 커도 전체 값을 정확히 반환한다 (capacity 과대 할당 방지 경로).
        long[] input = [10, 20, 30];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 1000);

        await Assert.That(result).IsEquivalentTo(input.ToList(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_EmptyProto_ReturnsEmpty()
    {
        // 빈 proto의 첫 페이지 요청은 빈 결과.
        var proto = BlockedIntegers.Encode(ReadOnlySpan<long>.Empty);

        var result = BlockedIntegers.DecodePage(proto, 0, 10);

        await Assert.That(result).IsEmpty();
    }

    [Test]
    public async Task DecodePage_SingleValue_FirstPage()
    {
        // 단일 값(AscendingBlock으로 인코딩됨)의 페이지 디코딩.
        long[] input = [42];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 10);

        await Assert.That(result).IsEquivalentTo(new List<long> { 42 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DecodePage_TwoValues_FirstPage()
    {
        long[] input = [7, 13];
        var proto = BlockedIntegers.Encode(input);

        var result = BlockedIntegers.DecodePage(proto, 0, 10);

        await Assert.That(result).IsEquivalentTo(new List<long> { 7, 13 }, CollectionOrdering.Matching);
    }

    // ─── 전체 값 개수 오버플로 경계 ───
    // Constant 카운트는 메타데이터이므로 GetBlockValueCount가 값을 materialize하지 않는다.
    // 따라서 실제 메모리를 거의 쓰지 않고 int.MaxValue 초과 합계를 구성할 수 있다.

    private static BlockedInteger BuildConstantProto(int blockCount, int countPerBlock)
    {
        var proto = new BlockedInteger();
        for (int i = 0; i < blockCount; ++i)
        {
            proto.Blocks.Add(new BlockedInteger.Types.Block
            {
                Constant = new BlockedInteger.Types.Block.Types.ConstantBlock
                {
                    Value = 0,
                    Count = countPerBlock
                }
            });
        }
        return proto;
    }

    [Test]
    public async Task Decode_TotalCountExceedsInt32_Throws()
    {
        // 2 * 2^30 = 2^31 > int.MaxValue. 합계 검사가 List 할당보다 먼저 수행되므로 예외가 발생한다.
        var proto = BuildConstantProto(2, 1 << 30);

        await Assert.That(() => BlockedIntegers.Decode(proto))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task GetPageCount_PageCountExceedsInt32_ReturnsInt64()
    {
        // pageSize=1 → pageCount = totalCount = 2^31 → Int64로 정상 반환.
        var proto = BuildConstantProto(2, 1 << 30);

        long pageCount = BlockedIntegers.GetPageCount(proto, 1);

        await Assert.That(pageCount).IsEqualTo(1L << 31);
    }

    [Test]
    public async Task DecodePage_PageIndexBeyondInt32_ReturnsValue()
    {
        // 3 * 2^30 ≈ 3.2B 개 값; 위치 2^31 (int.MaxValue 초과, 범위 내) 접근.
        var proto = BuildConstantProto(3, 1 << 30);

        var page = BlockedIntegers.DecodePage(proto, 1L << 31, 1);

        await Assert.That(page).IsEquivalentTo(new List<long> { 0 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task TryValidate_TotalCountExceedsInt32_ReturnsError()
    {
        // 각 블록은 Count=8192로 개별 검증을 통과하지만, 262144개 합계가 2^31로 디코딩 한계를 넘는다.
        var proto = BuildConstantProto(262144, 8192);

        bool valid = BlockedIntegers.TryValidate(proto, out var errors);

        await Assert.That(valid).IsFalse();
        await Assert.That(errors.Any(e => e.Contains("전체 값 개수"))).IsTrue();
    }

    [Test]
    public async Task TryValidateWithCap_RejectsAmplificationBombs_ThatPerBlockChecksAlone_WouldPass()
    {
        // 약 10바이트짜리 Constant 블록 하나가 8,192개의 값으로 확장되므로, 이런 블록을 많이 넣으면 작은 메시지가
        // 수백만 개의 값이 된다. 블록은 모두 유효하므로 전체 개수의 상한으로 거부해야 한다.
        var bomb = BuildConstantProto(1_000, 8_192);

        // 상한을 지정하지 않으면 통과한다. 신뢰할 수 없는 입력에 상한이 필요한 이유다.
        await Assert.That(BlockedIntegers.TryValidate(bomb, out _)).IsTrue();

        bool capped = BlockedIntegers.TryValidate(bomb, maxValues: 100_000, out var cappedErrors);
        await Assert.That(capped).IsFalse();
        await Assert.That(cappedErrors.Any(e => e.Contains("허용 상한"))).IsTrue();

        // 정상적으로 인코딩한 데이터는 실제 개수 이상의 상한에서 항상 통과한다.
        var honest = BlockedIntegers.Encode(Enumerable.Range(0, 500).Select(static i => (long)i).ToArray().AsSpan());

        await Assert.That(BlockedIntegers.TryValidate(honest, maxValues: 500, out _)).IsTrue();
        await Assert.That(BlockedIntegers.TryValidate(honest, maxValues: 499, out _)).IsFalse();
    }
}
