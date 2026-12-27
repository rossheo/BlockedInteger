using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Google.Protobuf;

namespace Blocked.Integers;

using Block = BlockedInteger.Types.Block;

/// <summary>
/// 정수(long) 목록을 여러 블록으로 나누고, 블록마다 값의 패턴에 맞는 형식을 골라 작게 인코딩합니다.
/// </summary>
/// <remarks>
/// 블록 형식은 여덟 가지이며, 위에서부터 조건을 확인해 처음으로 일치하는 형식을 선택합니다.
/// "범위"는 최댓값과 최솟값의 차이입니다.
/// <list type="number">
/// <item><description>Constant: 같은 값이 3개 이상</description></item>
/// <item><description>Arithmetic: 등차수열을 이루는 값이 3개 이상</description></item>
/// <item><description>AscendingBitmap: 중복 없는 오름차순 8개 이상, 범위 63 이하</description></item>
/// <item><description>Ascending: 오름차순</description></item>
/// <item><description>DescendingBitmap: 중복 없는 내림차순 8개 이상, 범위 63 이하</description></item>
/// <item><description>Descending: 내림차순</description></item>
/// <item><description>DeltaOfDelta: 증분의 변화량이 63 이하</description></item>
/// <item><description>Delta: 범위 8,191 이하</description></item>
/// </list>
/// <para>
/// 같은 입력은 항상 같은 바이트로 인코딩됩니다. <see cref="Encode(IEnumerable{long})"/>는 값을 하나씩 처리하면서 블록을
/// 즉시 결정하므로 빠르지만, 항상 최소 크기를 보장하지는 않습니다. <see cref="EncodeSet"/>은 전체 목록을 보고 블록을 나눕니다.
/// </para>
/// <para>
/// 모든 메서드는 상태를 공유하지 않으므로 여러 스레드에서 동시에 호출할 수 있습니다. 단, 사용 중인
/// <see cref="BlockedInteger"/>를 다른 스레드에서 수정하면 안 됩니다.
/// </para>
/// </remarks>
public static partial class BlockedIntegers
{
    private const long DeltaBlockMax = 8191; // .proto에 명시된 상한
    private const long DeltaOfDeltaBlockMax = 8191; // .proto에 명시된 상한
    // 선택 조건: max|dod| ≤ 63 (varint 1바이트 범위), 아니면 DeltaBlock 사용
    private const long DeltaOfDeltaSelectThreshold = 63;
    // 블록당 최대 값 개수(.proto에 명시된 상한)
    private const int MaxBlockValues = 8192;
    private const int RepeatableBlockMinCount = 3;
    private const int DeltaOfDeltaBlockMinCount = 3; // first, first_delta와 변화량 1개
    private const int PrefixSplitMinCount = 5; // 별도 블록으로 분리하는 것이 유리한 최소 길이 (블록 오버헤드 고려)
    // 오름차순·내림차순 구간에서 별도 블록으로 분리하는 최소 길이. 이런 구간은 분리하지 않아도 값당 1~2바이트로
    // 인코딩되므로, 블록 오버헤드(약 10바이트)보다 확실히 이득인 길이부터 분리한다.
    private const int MonotonicRunSplitMinCount = 16;
    private const int BitmapBlockMinCount = 8;
    private const long BitmapBlockRange = 63;
    private const int UInt64BitWidth = 64;

    /// <summary>
    /// 정수 목록을 인코딩합니다. 순서와 중복을 보존합니다.
    /// </summary>
    /// <returns>인코딩 결과</returns>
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
    /// 정수 목록을 인코딩합니다. 순서와 중복을 보존합니다.
    /// </summary>
    /// <returns>인코딩 결과</returns>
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
    /// <returns>인코딩 결과. 디코딩하면 중복 없는 오름차순 목록이 됩니다.</returns>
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
    /// 직렬화된 <see cref="BlockedInteger"/> 메시지를 읽어 검증하고 디코딩합니다. 바이트가 손상되어 메시지로 읽을 수 없어도
    /// 예외를 던지지 않고 <c>false</c>를 반환합니다.
    /// </summary>
    /// <param name="data">수신한 바이트. 비어 있으면 빈 목록으로 처리합니다. <c>ByteString</c>은 <c>Span</c> 속성으로 전달하세요.</param>
    /// <param name="maxValues">허용할 최대 값 개수(1 이상)</param>
    /// <param name="values">디코딩된 값. 유효하지 않으면 빈 목록입니다.</param>
    /// <remarks>
    /// 검증 기준은 <see cref="TryDecode(BlockedInteger, int, out IReadOnlyList{long})"/>와 같습니다.
    /// </remarks>
    /// <returns>유효하면 true</returns>
    /// <exception cref="ArgumentOutOfRangeException">maxValues가 1 미만인 경우</exception>
    // null 리터럴은 두 오버로드에 모두 맞으므로, 우선순위를 낮춰 기존처럼 메시지를 받는 쪽이 선택되게 한다.
    [OverloadResolutionPriority(-1)]
    public static bool TryDecode(ReadOnlySpan<byte> data, int maxValues, out IReadOnlyList<long> values)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxValues);
        BlockedInteger proto;
        try
        {
            proto = BlockedInteger.Parser.ParseFrom(data);
        }
        catch (InvalidProtocolBufferException)
        {
            values = [];
            return false;
        }
        return TryDecode(proto, maxValues, out values);
    }

    /// <summary>
    /// 인코딩된 정수 목록을 디코딩합니다.
    /// </summary>
    /// <remarks>
    /// 신뢰할 수 있는 데이터에만 사용하세요. 블록의 유효성을 검증하지 않습니다.
    /// 네트워크로 받은 데이터처럼 신뢰할 수 없는 입력은 <see cref="TryDecode(BlockedInteger, int, out IReadOnlyList{long})"/>로 디코딩하세요.
    /// </remarks>
    /// <returns>디코딩된 값 목록</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    public static IReadOnlyList<long> Decode(BlockedInteger proto)
    {
        ArgumentNullException.ThrowIfNull(proto);

        // 블록을 두 번 순회한다. 먼저 전체 개수를 계산해 필요한 만큼 메모리를 할당한 뒤 디코딩한다.
        long totalCount = Decoders.GetTotalValueCount(proto);
        if (totalCount > int.MaxValue)
            throw new InvalidOperationException(
                $"전체 값 개수({totalCount})가 List<long>의 최대 크기({int.MaxValue})를 초과함");

        List<long> result = new((int)totalCount);

        foreach (Block block in proto.Blocks)
        {
            Decoders.DecodeBlock(block, result);
        }
        return result;
    }

    /// <summary>
    /// 전체 데이터를 pageSize 단위로 나눴을 때의 페이지 수를 반환합니다.
    /// </summary>
    /// <param name="proto">인코딩된 정수 목록</param>
    /// <param name="pageSize">한 페이지에 들어갈 값의 개수</param>
    /// <returns>페이지 수 (데이터가 없으면 0)</returns>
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
    /// <param name="proto">인코딩된 정수 목록</param>
    /// <param name="pageIndex">페이지 번호 (0부터 시작)</param>
    /// <param name="pageSize">한 페이지에 들어갈 값의 개수</param>
    /// <returns>해당 페이지의 값 목록 (범위를 벗어나면 빈 목록)</returns>
    /// <remarks>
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

        // 위치가 long 범위를 넘으면 데이터가 존재할 수 없으므로, 범위를 벗어난 페이지와 같이 빈 목록을 반환한다.
        if (pageIndex > (long.MaxValue - pageSize) / pageSize)
            return [];

        long startIndex = pageIndex * pageSize;
        long endIndex = startIndex + pageSize;

        // pageSize가 매우 커도 초기 용량은 블록 하나 크기로 제한하고, 부족하면 자동으로 늘어나게 둔다.
        // 정확한 크기를 구하려면 전체 블록을 순회해야 하므로 아래 루프의 조기 종료 이점이 사라진다.
        List<long> result = new(Math.Min(pageSize, MaxBlockValues));
        // 전체 목록에서의 누적 위치이므로 int 범위를 넘을 수 있어 long을 사용한다.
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
    /// 전체 데이터를 처음부터 pageSize 단위로 나눠 디코딩합니다. 각 페이지는 열거할 때 디코딩됩니다.
    /// 마지막 페이지는 pageSize보다 작을 수 있습니다.
    /// </summary>
    /// <param name="proto">인코딩된 정수 목록</param>
    /// <param name="pageSize">한 페이지에 들어갈 값의 개수</param>
    /// <returns>페이지별 값 목록 (데이터가 없으면 비어 있음)</returns>
    /// <remarks>
    /// <see cref="DecodePage"/>는 호출할 때마다 블록을 처음부터 탐색하지만, 이 메서드는 블록을 한 번만 순회합니다.
    /// 전체 데이터를 순서대로 읽을 때는 이 메서드가 더 효율적입니다.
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

    // 반복자(iterator)는 열거를 시작해야 실행되므로, 인수 검증이 호출 즉시 수행되도록 본문을 분리한다.
    private static IEnumerable<IReadOnlyList<long>> DecodePagesCore(BlockedInteger proto,
        int pageSize)
    {
        List<long> page = new(Math.Min(pageSize, MaxBlockValues));
        List<long> decoded = [];

        foreach (Block block in proto.Blocks)
        {
            int blockValueCount = Decoders.GetBlockValueCount(block);
            int offset = 0;

            // 이전 값에 차이를 더해 가는 블록은 중간부터 디코딩할 수 없다. 여러 페이지에 걸치면 페이지마다 처음부터
            // 다시 계산하지 않도록 한 번에 디코딩해 두고 나눠 담는다.
            bool decodeOnce = blockValueCount > pageSize - page.Count && Decoders.IsSequential(block);
            if (decodeOnce)
            {
                decoded.Clear();
                Decoders.DecodeBlock(block, decoded);
            }

            while (offset < blockValueCount)
            {
                int take = Math.Min(pageSize - page.Count, blockValueCount - offset);
                if (decodeOnce)
                {
                    page.AddRange(CollectionsMarshal.AsSpan(decoded).Slice(offset, take));
                }
                else
                {
                    Decoders.DecodeBlockPage(block, offset, offset + take, page);
                }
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
    /// 모든 블록이 형식에 맞는지 검증합니다.
    /// </summary>
    /// <remarks>
    /// 전체 값 개수는 <see cref="int.MaxValue"/>까지 허용합니다. 신뢰할 수 없는 입력에는 상한을 지정하는
    /// <see cref="TryValidate(BlockedInteger, int, out List{string})"/>를 사용하세요. 블록별 검증만으로는
    /// 블록 <b>개수</b>가 제한되지 않아, 작은 메시지가 수천만 개의 값으로 확장될 수 있습니다.
    /// </remarks>
    /// <param name="proto">검증할 정수 목록</param>
    /// <param name="errors">발견된 오류 메시지 목록</param>
    /// <returns>유효하면 true, 그렇지 않으면 false</returns>
    /// <exception cref="ArgumentNullException">proto가 null인 경우</exception>
    public static bool TryValidate(BlockedInteger proto, out List<string> errors)
        => TryValidate(proto, int.MaxValue, out errors);

    /// <summary>
    /// <see cref="TryValidate(BlockedInteger, out List{string})"/>과 같지만
    /// 전체 값 개수가 상한을 넘지 않는지도 검증합니다.
    /// </summary>
    /// <remarks>
    /// 신뢰할 수 없는 입력에는 반드시 이 오버로드를 사용하세요. 약 10바이트짜리 블록 하나가 8,192개의 값으로
    /// 확장되므로, 64KB 메시지 하나가 상한 없는 검증을 통과해 수천만 개(수백 MB)의 값이 될 수 있습니다.
    /// 메시지 크기를 제한하는 것만으로는 막을 수 없습니다. 해당 목록에서 예상되는 최대 길이를 상한으로 지정하세요.
    /// </remarks>
    /// <param name="proto">검증할 정수 목록</param>
    /// <param name="maxValues">허용할 최대 값 개수(1 이상)</param>
    /// <param name="errors">발견된 오류 메시지 목록</param>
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

        // 블록이 모두 유효해도 전체 개수는 상한을 넘을 수 있다. 상한을 지정하지 않은 오버로드도
        // Decode가 처리할 수 있는 최대 개수(int.MaxValue)까지만 허용한다.
        long totalCount = Decoders.GetTotalValueCount(proto);
        if (totalCount > maxValues)
        {
            errors.Add($"전체 값 개수({totalCount})가 허용 상한({maxValues})을 초과함");
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// 원본 크기, 압축률 등 압축 통계를 계산합니다.
    /// </summary>
    /// <param name="proto">인코딩된 정수 목록</param>
    /// <returns>압축 통계</returns>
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
