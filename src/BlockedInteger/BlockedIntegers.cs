namespace Blocked.Integers;

using Block = BlockedInteger.Types.Block;

/// <summary>
/// 임의의 long 시퀀스를 패턴 감지 블록 방식으로 압축 (8 block types):
/// - ConstantBlock:         모든 값 동일 (count ≥ 3) → (value, count)
/// - ArithmeticBlock:       등차 수열 (count ≥ 3) → (first, step, count)
/// - AscendingBitmapBlock:  strictly ascending, range ≤ 63, count ≥ 8 → first + uint64 bits
/// - AscendingBlock:        단조증가(비내림차순) → first + repeated uint64 diffs (≤8191개)
/// - DescendingBitmapBlock: strictly descending, range ≤ 63, count ≥ 8 → first + uint64 bits
/// - DescendingBlock:       단조감소(비오름차순) → first + repeated uint64 diffs (≤8191개)
/// - DeltaOfDeltaBlock:     nearly-arithmetic (encoder: max|dod| ≤ 63, proto limit: ≤ 8,191, count ≥ 3)
///                          → first + first_delta + sint64 dods
/// - DeltaBlock:            range ≤ 8,191 → reference + sint64 deltas (≤2-byte zigzag)
/// <para>
/// 인코딩은 deterministic(입력 동일 → 출력 동일)이며 greedy 방식으로 동작합니다(EncodeSet은 전체 목록을 보고 블록을 선택합니다).
/// BlockAccumulator는 스트리밍 방식으로 최적 블록 타입을 선택하되 백트래킹을 하지 않으므로,
/// 약간의 조정으로 더 나은 압축률을 얻을 수 있는 경우도 있습니다.
/// Constant/Arithmetic 접두부는 임계 길이 이상이면 먼저 분리하여 emit하며(prefix 분리),
/// 누적 중 등차/동일값 run이 임계 길이에 도달하면 그 앞부분을 분리하여 emit합니다(suffix 분리).
/// 임계 길이는 비단조 구간 5개, 단조 구간 16개입니다(단조 구간은 diff 인코딩이 이미 저렴하므로
/// 블록 고정 비용을 상회하는 길이부터 분리).
/// </para>
/// <para>
/// 모든 public 메서드는 호출별로 상태를 갖지 않으므로(Encode는 호출마다 새 BlockAccumulator를 생성),
/// 동일 proto를 동시에 변경하지 않는 한 스레드로부터 안전하게 호출할 수 있습니다.
/// </para>
/// <para>
/// 구현은 역할별 partial 파일로 나뉩니다: Encoders / Decoders / Validators /
/// Accumulator(BlockAccumulator) / Sets(EncodeSet의 블록 선택) / Statistics(CompressionStatistics).
/// </para>
/// </summary>
public static partial class BlockedIntegers
{
    private const long DeltaBlockMax = 8191; // .proto에 명시된 상한
    private const long DeltaOfDeltaBlockMax = 8191; // .proto에 명시된 상한
    // 선택 조건: max|dod| ≤ 63 (varint 1바이트 범위), 아니면 DeltaBlock 사용
    private const long DeltaOfDeltaSelectThreshold = 63;
    // 블록당 최대 값 개수(.proto에 명시된 상한)
    private const int MaxBlockValues = 8192;
    private const int RepeatableBlockMinCount = 3;
    private const int DeltaOfDeltaBlockMinCount = 3; // first + first_delta + 1개 dod 최소 (validator 최소 단위)
    private const int PrefixSplitMinCount = 5; // prefix 분리가 이득인 최소 길이 (블록 태그 오버헤드 고려)
    // 단조 버퍼에서 trailing run 분리 임계. 단조 구간의 run은 분리하지 않아도
    // diff당 1~2바이트로 인코딩되므로, Constant/Arithmetic 블록 고정 비용(~10바이트)과
    // 블록 경계 오버헤드를 확실히 상회하는 길이부터 분리한다.
    private const int MonotonicRunSplitMinCount = 16;
    private const int BitmapBlockMinCount = 8;
    private const long BitmapBlockRange = 63;
    private const int UInt64BitWidth = 64;

    /// <summary>
    /// 임의의 long 시퀀스를 블록 구조로 인코딩합니다.
    /// </summary>
    /// <returns>인코딩된 블록 구조</returns>
    public static BlockedInteger Encode(ReadOnlySpan<long> values)
    {
        BlockedInteger proto = new();
        if (values.Length == 0) return proto;

        using BlockAccumulator acc = new();
        foreach (long value in values)
        {
            acc.Feed(proto, value);
        }
        acc.Flush(proto);
        return proto;
    }

    /// <summary>
    /// 임의의 long 시퀀스를 블록 구조로 인코딩합니다.
    /// </summary>
    /// <returns>인코딩된 블록 구조</returns>
    /// <exception cref="ArgumentNullException">values가 null인 경우</exception>
    public static BlockedInteger Encode(IEnumerable<long> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        BlockedInteger proto = new();

        using BlockAccumulator acc = new();
        foreach (long value in values)
        {
            acc.Feed(proto, value);
        }
        acc.Flush(proto);
        return proto;
    }

    /// <summary>
    /// 순서와 중복이 중요하지 않은 정수 집합(예: 완료한 작업의 ID, 활성화된 항목의 ID)을 인코딩합니다.
    /// 정렬하고 중복을 제거해 연속된 값이 한 블록에 모이므로, 정렬되지 않은 입력에서는
    /// <see cref="Encode(IEnumerable{long})"/>보다 훨씬 작습니다.
    /// </summary>
    /// <returns>인코딩된 블록 구조. 디코딩하면 중복 없는 오름차순 목록이 됩니다.</returns>
    /// <exception cref="ArgumentNullException">values가 null인 경우</exception>
    public static BlockedInteger EncodeSet(IEnumerable<long> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        long[] sorted = [.. values];
        Array.Sort(sorted);

        int count = 0;
        foreach (long value in sorted)
        {
            if (count == 0 || sorted[count - 1] != value)
            {
                sorted[count++] = value;
            }
        }
        BlockedInteger proto = new();
        SetEncoder.Encode(proto, sorted.AsSpan(0, count));
        return proto;
    }

    /// <summary>
    /// 신뢰할 수 없는 데이터를 검증하고 디코딩합니다. 네트워크로 받은 데이터에는 이 메서드를 사용하세요.
    /// 작은 메시지가 수천만 개의 값으로 확장될 수 있으므로 <paramref name="maxValues"/>를 반드시 지정해야 합니다.
    /// </summary>
    /// <param name="proto">수신한 메시지. 필드가 없어 <c>null</c>이면 빈 목록으로 처리합니다.</param>
    /// <param name="maxValues">허용할 최대 값 개수(1 이상)</param>
    /// <param name="values">디코딩된 값. 유효하지 않으면 빈 목록입니다.</param>
    /// <remarks>
    /// 형식과 개수만 검증하고 값의 순서나 중복은 검증하지 않습니다. <see cref="EncodeSet"/>으로 인코딩한 데이터를
    /// 받기로 했더라도 정렬되지 않았거나 중복된 값이 들어올 수 있으므로, 필요하면 호출자가 확인하세요.
    /// <para>
    /// 첫 오류에서 즉시 중단합니다. <see cref="TryValidate(BlockedInteger, int, out List{string})"/>는 모든 오류를 수집하느라
    /// 잘못된 블록이 많은 메시지에서 메모리를 많이 쓰므로, 오류 내용이 필요할 때만 사용하세요.
    /// </para>
    /// </remarks>
    /// <returns>유효하면 true</returns>
    /// <exception cref="ArgumentOutOfRangeException">maxValues가 1 미만인 경우</exception>
    public static bool TryDecode(BlockedInteger? proto, int maxValues, out IReadOnlyList<long> values)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxValues);
        values = [];
        if (proto is null) return true;

        List<string> errors = [];
        long total = 0;
        for (int i = 0; i < proto.Blocks.Count; ++i)
        {
            Validators.ValidateBlock(proto.Blocks[i], i, errors);
            total += Decoders.GetBlockValueCount(proto.Blocks[i]);
            if (errors.Count > 0 || total > maxValues) return false;
        }
        values = Decode(proto);
        return true;
    }

    /// <summary>
    /// 블록 구조를 long 시퀀스로 디코딩합니다. 순서와 중복을 보존합니다.
    /// </summary>
    /// <remarks>
    /// 신뢰할 수 있는 데이터에만 사용하세요. 블록의 유효성을 검증하지 않습니다.
    /// 네트워크로 받은 데이터처럼 신뢰할 수 없는 입력은 <see cref="TryDecode"/>로 디코딩하세요.
    /// </remarks>
    /// <returns>디코딩된 long 시퀀스</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    public static IReadOnlyList<long> Decode(BlockedInteger proto)
    {
        ArgumentNullException.ThrowIfNull(proto);

        // 2-pass: 첫 순회에서 totalCount를 계산해 List를 정확히 pre-allocate하고,
        // 두 번째 순회에서 디코딩한다.
        long totalCount = Decoders.GetTotalValueCount(proto);
        if (totalCount > int.MaxValue)
            throw new InvalidOperationException(
                $"총 값 개수({totalCount})가 List<long> 한계({int.MaxValue})를 초과");

        List<long> result = new((int)totalCount);

        foreach (Block block in proto.Blocks)
        {
            Decoders.DecodeBlock(block, result);
        }
        return result;
    }

    /// <summary>
    /// 주어진 페이지 크기로 전체 데이터를 나눌 때 필요한 페이지 개수를 반환합니다.
    /// </summary>
    /// <param name="proto">분석할 프로토콜 버퍼</param>
    /// <param name="pageSize">페이지 크기 (값의 개수)</param>
    /// <returns>필요한 페이지 개수 (데이터가 없으면 0)</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    /// <exception cref="ArgumentOutOfRangeException">pageSize &lt;= 0인 경우</exception>
    public static long GetPageCount(BlockedInteger proto, int pageSize)
    {
        ArgumentNullException.ThrowIfNull(proto);
        if (pageSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageSize),
                $"pageSize({pageSize})는 0보다 커야 함");

        long totalValueCount = Decoders.GetTotalValueCount(proto);

        if (totalValueCount == 0)
            return 0;

        long pageCount = (totalValueCount + pageSize - 1) / pageSize;
        return pageCount;
    }

    /// <summary>
    /// 지정된 페이지의 값들을 디코딩합니다.
    /// </summary>
    /// <param name="proto">디코딩할 프로토콜 버퍼</param>
    /// <param name="pageIndex">0-based 페이지 번호</param>
    /// <param name="pageSize">페이지 크기 (값의 개수)</param>
    /// <returns>해당 페이지의 디코딩된 값 목록 (범위를 벗어나면 빈 목록)</returns>
    /// <remarks>
    /// pageIndex 범위를 벗어난 경우 빈 결과를 반환합니다.
    /// 신뢰할 수 있는 데이터에만 사용하세요. 블록의 유효성을 검증하지 않습니다.
    /// 신뢰할 수 없는 입력은 먼저 <see cref="TryValidate(BlockedInteger, int, out List{string})"/>로
    /// 개수 상한을 지정해 검증하세요.
    /// </remarks>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    /// <exception cref="ArgumentOutOfRangeException">pageIndex &lt; 0 또는 pageSize &lt;= 0인 경우</exception>
    public static IReadOnlyList<long> DecodePage(BlockedInteger proto,
        long pageIndex, int pageSize)
    {
        ArgumentNullException.ThrowIfNull(proto);
        if (pageIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(pageIndex),
                $"pageIndex({pageIndex})는 0 이상이어야 함");
        if (pageSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageSize),
                $"pageSize({pageSize})는 0보다 커야 함");

        // pageIndex * pageSize + pageSize가 long 범위를 넘는 위치에는 어떤 데이터도
        // 도달할 수 없으므로, 문서화된 계약(범위 밖 → 빈 목록)에 따라 빈 결과를 반환한다.
        if (pageIndex > (long.MaxValue - pageSize) / pageSize)
            return [];

        long startIndex = pageIndex * pageSize;
        long endIndex = startIndex + pageSize;

        // pageSize가 매우 커도 초기 용량은 블록 하나 크기로 제한하고, 부족하면 자동으로 늘어나게 둔다.
        // 정확한 크기를 구하려면 전체 블록을 순회해야 하므로 아래 루프의 조기 종료 이점이 사라진다.
        List<long> result = new(Math.Min(pageSize, MaxBlockValues));
        // currentIndex/blockEndIndex는 전체 시퀀스 누적 위치이므로 int wrap을 막기 위해 long으로 누적한다.
        long currentIndex = 0;

        foreach (Block block in proto.Blocks)
        {
            int blockValueCount = Decoders.GetBlockValueCount(block);
            long blockEndIndex = currentIndex + blockValueCount;

            if (blockEndIndex > startIndex && currentIndex < endIndex)
            {
                // 오프셋은 0..blockValueCount 범위이므로 int 캐스트가 안전하다.
                int blockStartOffset = (int)Math.Max(0L, startIndex - currentIndex);
                int blockEndOffset = (int)Math.Min(blockValueCount, endIndex - currentIndex);

                Decoders.DecodeBlockPage(block, blockStartOffset, blockEndOffset, result);
            }

            currentIndex = blockEndIndex;

            if (currentIndex >= endIndex)
                break;
        }

        return result;
    }

    /// <summary>
    /// 전체 데이터를 pageSize 단위로 순차 디코딩하는 지연 열거를 반환합니다.
    /// 마지막 페이지는 pageSize보다 작을 수 있습니다.
    /// </summary>
    /// <param name="proto">디코딩할 프로토콜 버퍼</param>
    /// <param name="pageSize">페이지 크기 (값의 개수)</param>
    /// <returns>페이지 단위의 디코딩된 값 목록 열거 (데이터가 없으면 빈 열거)</returns>
    /// <remarks>
    /// <see cref="DecodePage"/>를 페이지 번호로 반복 호출하면 호출마다 블록 목록을 처음부터
    /// 스캔하지만, 이 메서드는 블록을 한 번만 순회하므로 전체 순차 소비에 효율적입니다.
    /// 신뢰할 수 있는 데이터에만 사용하세요. 블록의 유효성을 검증하지 않습니다.
    /// 신뢰할 수 없는 입력은 먼저 <see cref="TryValidate(BlockedInteger, int, out List{string})"/>로
    /// 개수 상한을 지정해 검증하세요.
    /// </remarks>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    /// <exception cref="ArgumentOutOfRangeException">pageSize &lt;= 0인 경우</exception>
    public static IEnumerable<IReadOnlyList<long>> DecodePages(BlockedInteger proto, int pageSize)
    {
        ArgumentNullException.ThrowIfNull(proto);
        if (pageSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageSize),
                $"pageSize({pageSize})는 0보다 커야 함");

        return DecodePagesCore(proto, pageSize);
    }

    // 인수 검증을 즉시 수행하기 위해 iterator 본문을 분리한다 (deferred execution 함정 방지).
    private static IEnumerable<IReadOnlyList<long>> DecodePagesCore(BlockedInteger proto,
        int pageSize)
    {
        List<long> page = new(Math.Min(pageSize, MaxBlockValues));

        foreach (Block block in proto.Blocks)
        {
            int blockValueCount = Decoders.GetBlockValueCount(block);
            int offset = 0;

            while (offset < blockValueCount)
            {
                int take = Math.Min(pageSize - page.Count, blockValueCount - offset);
                Decoders.DecodeBlockPage(block, offset, offset + take, page);
                offset += take;

                if (page.Count == pageSize)
                {
                    yield return page;
                    page = new(Math.Min(pageSize, MaxBlockValues));
                }
            }
        }

        if (page.Count > 0)
        {
            yield return page;
        }
    }

    /// <summary>
    /// 블록 구조의 무결성을 검증합니다.
    /// </summary>
    /// <remarks>
    /// 전체 값 개수는 <see cref="int.MaxValue"/>까지 허용합니다. 신뢰할 수 없는 입력에는 상한을 지정하는
    /// <see cref="TryValidate(BlockedInteger, int, out List{string})"/>를 사용하세요. 블록별 검증만으로는
    /// 블록 <b>개수</b>가 제한되지 않아, 작은 메시지가 수천만 개의 값으로 확장될 수 있습니다.
    /// </remarks>
    /// <param name="proto">검증할 프로토콜 버퍼</param>
    /// <param name="errors">발견된 에러 메시지 목록</param>
    /// <returns>유효하면 true, 그렇지 않으면 false</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    public static bool TryValidate(BlockedInteger proto, out List<string> errors)
        => TryValidate(proto, int.MaxValue, out errors);

    /// <summary>
    /// <see cref="TryValidate(BlockedInteger, out List{string})"/>과 같지만 전체
    /// 디코딩 값 개수에 호출자가 정한 상한을 함께 강제합니다.
    /// </summary>
    /// <remarks>
    /// 신뢰할 수 없는 입력에는 반드시 이 오버로드를 사용하세요. 약 10바이트짜리 블록 하나가 8,192개의 값으로
    /// 확장되므로, 64KB 메시지 하나가 상한 없는 검증을 통과해 수천만 개(수백 MB)의 값이 될 수 있습니다.
    /// 메시지 크기를 제한하는 것만으로는 막을 수 없습니다. 해당 목록에서 예상되는 최대 길이를 상한으로 지정하세요.
    /// </remarks>
    /// <param name="proto">검증할 프로토콜 버퍼</param>
    /// <param name="maxValues">허용할 전체 디코딩 값 개수의 상한(1 이상)</param>
    /// <param name="errors">발견된 에러 메시지 목록</param>
    /// <returns>유효하면 true, 그렇지 않으면 false</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    /// <exception cref="ArgumentOutOfRangeException">maxValues가 1 미만인 경우</exception>
    public static bool TryValidate(BlockedInteger proto, int maxValues, out List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(proto);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxValues);
        errors = [];

        for (int blockIndex = 0; blockIndex < proto.Blocks.Count; ++blockIndex)
        {
            Block block = proto.Blocks[blockIndex];
            Validators.ValidateBlock(block, blockIndex, errors);
        }

        // 전체 값 개수 상한을 집행한다. 상한을 명시하지 않은 오버로드에서도
        // List<long> 물리 한계(int.MaxValue)를 넘으면 Decode가 예외를 던지므로
        // 여기서 미리 보고한다. (개별 블록은 유효해도 합계가 초과할 수 있다)
        long totalCount = Decoders.GetTotalValueCount(proto);
        if (totalCount > maxValues)
        {
            errors.Add($"전체 값 개수({totalCount})가 허용 상한({maxValues})을 초과");
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// 압축된 데이터의 통계 정보를 계산합니다.
    /// </summary>
    /// <param name="proto">분석할 프로토콜 버퍼</param>
    /// <returns>압축 통계 정보</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    public static CompressionStatistics GetCompressionStatistics(BlockedInteger proto)
    {
        ArgumentNullException.ThrowIfNull(proto);

        long totalValues = Decoders.GetTotalValueCount(proto);
        return new()
        {
            TotalValues = totalValues,
            OriginalSize = totalValues * sizeof(long),
            CompressedSize = proto.CalculateSize(),
            BlockCount = proto.Blocks.Count,
            BlockTypeDistribution = proto.Blocks.CountBy(static b => b.BlockOneofCase.ToString()).ToDictionary(),
        };
    }
}
