using Google.Protobuf;

namespace Blocked.Integers;

/// <summary>
/// 정수 목록을 어떻게 실을지 <b>자리마다 한 번</b> 정할 때 쓴다: 그 자리에 실제로 실릴 만한 목록을 여러 벌 뽑아 넣고, 가장 짧은 것을 코드에 적는다.
/// 보낼 때마다 부르지 않는다 — 어느 쪽이 짧은지는 숫자의 모양에 달렸고, 한 자리의 모양은 좀처럼 바뀌지 않는다.
/// 고른 것은 시험으로 남겨, 데이터의 모양이 바뀌면 드러나게 한다.
/// </summary>
/// <param name="Lists">잰 목록의 수</param>
/// <param name="PlainBytes"><c>repeated int32/int64</c>로 실은 값의 바이트 합</param>
/// <param name="EncodeBytes"><see cref="BlockedIntegers.Encode(IEnumerable{long})"/>의 바이트 합</param>
/// <param name="EncodeSetBytes"><see cref="BlockedIntegers.EncodeSet"/>의 바이트 합. 순서나 중복을 잃으면 쓸 수 없으므로 <c>null</c></param>
public sealed record IntegerSamples(int Lists, long PlainBytes, long EncodeBytes, long? EncodeSetBytes)
{
    /// <summary>목록을 싣는 방식.</summary>
    public enum Way
    {
        /// <summary><c>repeated int32/int64</c></summary>
        Plain,

        /// <summary><see cref="BlockedIntegers.Encode(IEnumerable{long})"/></summary>
        Encode,

        /// <summary><see cref="BlockedIntegers.EncodeSet"/></summary>
        EncodeSet,
    }

    /// <summary>샘플 전체에서 가장 짧은 것. 같으면 단순한 쪽이다.</summary>
    public Way Best
    {
        get
        {
            Way best = EncodeBytes < PlainBytes ? Way.Encode : Way.Plain;
            return EncodeSetBytes < Math.Min(EncodeBytes, PlainBytes) ? Way.EncodeSet : best;
        }
    }

    /// <summary>목록들을 세 방식으로 묶어 바이트 합을 잰다.</summary>
    /// <param name="lists">그 자리에 실릴 만한 목록들</param>
    /// <param name="orderMatters">순서나 중복에 뜻이 있는가(다른 목록과 짝을 이루는 것도). 참이면 이미 중복 없는 오름차순일 때만 <see cref="EncodeSetBytes"/>를 잰다</param>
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

    /// <summary>고른 방식과 잰 값을 한 줄로 보인다. 시험이 실패했을 때 까닭으로 쓰기 좋다.</summary>
    public override string ToString()
        => $"{Best} — 목록 {Lists}개 · 묶지 않음 {PlainBytes} · Encode {EncodeBytes} · EncodeSet {EncodeSetBytes?.ToString() ?? "쓸 수 없음"} (바이트)";
}
