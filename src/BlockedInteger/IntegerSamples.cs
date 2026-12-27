using Google.Protobuf;

namespace Blocked.Integers;

/// <summary>
/// 정수 목록의 인코딩 방식을 정할 때 사용하는 측정 도구입니다. 실제 데이터와 비슷한 목록을 여러 개 넣어 크기를 비교하고,
/// 가장 작은 방식을 선택하세요.
/// 전송할 때마다 호출하지 말고, 메시지 필드마다 한 번만 측정해 방식을 고정하는 것을 권장합니다. 가장 작은 방식은 데이터의
/// 분포에 따라 달라지며, 한 필드의 분포는 잘 바뀌지 않기 때문입니다. 측정을 테스트로 남겨 두면 분포가 바뀌었을 때 알 수 있습니다.
/// </summary>
/// <param name="Lists">측정한 목록 개수</param>
/// <param name="PlainBytes"><c>repeated int32/int64</c>로 인코딩했을 때의 총 바이트 수</param>
/// <param name="EncodeBytes"><see cref="BlockedIntegers.Encode(IEnumerable{long})"/>로 인코딩했을 때의 총 바이트 수</param>
/// <param name="EncodeSetBytes"><see cref="BlockedIntegers.EncodeSet"/>으로 인코딩했을 때의 총 바이트 수. 순서나 중복을 보존해야 해서 사용할 수 없으면 <c>null</c></param>
public sealed record IntegerSamples(int Lists, long PlainBytes, long EncodeBytes, long? EncodeSetBytes)
{
    /// <summary>인코딩 방식.</summary>
    public enum Way
    {
        /// <summary><c>repeated int32/int64</c></summary>
        Plain,

        /// <summary><see cref="BlockedIntegers.Encode(IEnumerable{long})"/></summary>
        Encode,

        /// <summary><see cref="BlockedIntegers.EncodeSet"/></summary>
        EncodeSet,
    }

    /// <summary>총 바이트 수가 가장 작은 방식. 크기가 같으면 더 단순한 방식을 선택합니다.</summary>
    public Way Best
    {
        get
        {
            Way best = EncodeBytes < PlainBytes ? Way.Encode : Way.Plain;
            return EncodeSetBytes < Math.Min(EncodeBytes, PlainBytes) ? Way.EncodeSet : best;
        }
    }

    /// <summary>목록들을 세 가지 방식으로 인코딩해 총 바이트 수를 측정합니다.</summary>
    /// <param name="lists">실제 데이터와 비슷한 목록들</param>
    /// <param name="orderMatters">순서나 중복을 보존해야 하는지 여부(다른 목록과 인덱스로 대응하는 경우 포함). true이면 모든 목록이 이미 중복 없는 오름차순일 때만 <see cref="EncodeSetBytes"/>를 제공합니다</param>
    /// <exception cref="ArgumentNullException">lists가 null인 경우</exception>
    /// <exception cref="ArgumentException">목록이 하나도 없는 경우</exception>
    public static IntegerSamples Measure(IEnumerable<IReadOnlyList<long>> lists, bool orderMatters)
    {
        ArgumentNullException.ThrowIfNull(lists);
        int count = 0;
        long plain = 0, inOrder = 0, set = 0;
        bool setKeeps = true;
        foreach (var list in lists)
        {
            count++;
            plain += list.Sum(static v => (long)CodedOutputStream.ComputeInt64Size(v));
            inOrder += BlockedIntegers.Encode(list).CalculateSize();
            set += BlockedIntegers.EncodeSet(list).CalculateSize();
            setKeeps &= !orderMatters || list.Zip(list.Skip(1)).All(static p => p.First < p.Second);
        }

        if (count == 0)
        {
            throw new ArgumentException("목록이 하나 이상 있어야 함", nameof(lists));
        }

        return new IntegerSamples(count, plain, inOrder, setKeeps ? set : null);
    }

    /// <summary>선택된 방식과 측정값을 한 줄로 표시합니다. 테스트 실패 메시지로 활용할 수 있습니다.</summary>
    public override string ToString()
        => $"{Best} — 목록 {Lists}개 · 미압축 {PlainBytes} · Encode {EncodeBytes} · EncodeSet {EncodeSetBytes?.ToString() ?? "사용 불가"} (바이트)";
}
