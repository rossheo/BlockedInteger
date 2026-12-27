using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SegmentedIntegers;

using Block = BlockedInteger.Types.Block;

public static partial class BlockedIntegers
{
    private static class Encoders
    {
        internal static Block EncodeConstant(ReadOnlySpan<long> buffer) =>
            new()
            {
                Constant = new Block.Types.ConstantBlock
                {
                    Value = buffer[0],
                    Count = buffer.Length
                }
            };

        internal static Block EncodeArithmetic(ReadOnlySpan<long> buffer) =>
            new()
            {
                Arithmetic = new Block.Types.ArithmeticBlock
                {
                    First = buffer[0],
                    Step = unchecked(buffer[1] - buffer[0]),
                    Count = buffer.Length
                }
            };

        internal static Block EncodeAscendingBitmap(ReadOnlySpan<long> buffer)
        {
            long first = buffer[0];
            return new()
            {
                AscendingBitmap = new Block.Types.AscendingBitmapBlock
                {
                    First = first,
                    Bits = BuildBitmapBitsCore(buffer, first, ascending: true)
                }
            };
        }

        internal static Block EncodeAscending(ReadOnlySpan<long> buffer)
        {
            Block.Types.AscendingBlock block = new() { First = buffer[0] };
            block.Diffs.Capacity = buffer.Length - 1; // diff 개수를 미리 알 수 있어 내부 재할당을 피한다.
            for (int i = 1; i < buffer.Length; ++i)
            {
                block.Diffs.Add(unchecked((ulong)(buffer[i] - buffer[i - 1])));
            }
            return new() { Ascending = block };
        }

        internal static Block EncodeDescendingBitmap(ReadOnlySpan<long> buffer)
        {
            long first = buffer[0];
            return new()
            {
                DescendingBitmap = new Block.Types.DescendingBitmapBlock
                {
                    First = first,
                    Bits = BuildBitmapBitsCore(buffer, first, ascending: false)
                }
            };
        }

        internal static Block EncodeDescending(ReadOnlySpan<long> buffer)
        {
            Block.Types.DescendingBlock block = new() { First = buffer[0] };
            block.Diffs.Capacity = buffer.Length - 1; // diff 개수를 미리 알 수 있어 내부 재할당을 피한다.
            for (int i = 1; i < buffer.Length; ++i)
            {
                block.Diffs.Add(unchecked((ulong)(buffer[i - 1] - buffer[i])));
            }
            return new() { Descending = block };
        }

        internal static Block EncodeDeltaOfDelta(ReadOnlySpan<long> buffer)
        {
            Block.Types.DeltaOfDeltaBlock block = new() { First = buffer[0] };
            if (buffer.Length >= 2)
            {
                block.FirstDelta = unchecked(buffer[1] - buffer[0]);
                long prevDelta = block.FirstDelta;
                for (int i = 2; i < buffer.Length; i++)
                {
                    long delta = unchecked(buffer[i] - buffer[i - 1]);
                    block.DeltaOfDeltas.Add(unchecked(delta - prevDelta));
                    prevDelta = delta;
                }
            }
            return new() { DeltaOfDelta = block };
        }

        internal static Block EncodeDelta(ReadOnlySpan<long> buffer, long min, long max)
        {
            // 호출 전제: max - min ≤ DeltaBlockMax(8191) — TryAdd가 보장.
            // 따라서 아래 연산들은 overflow가 불가능하다 (delta ∈ [-4096, 4095]).
            long reference = min + (max - min) / 2;
            Block.Types.DeltaBlock block = new() { Reference = reference };
            foreach (long value in buffer)
            {
                block.Deltas.Add(value - reference);
            }
            return new() { Delta = block };
        }

        // buffer[1..n]의 각 값에 대해 비트 위치를 계산한다.
        // ascending: bitPos = value - first - 1 (예: [0,5,10] → bits 4, 9)
        // descending: bitPos = first - value - 1 (예: [12,10,8] → bits 1, 3)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong BuildBitmapBitsCore(ReadOnlySpan<long> buffer, long first, bool ascending)
        {
            ulong bits = 0UL;
            for (int i = 1; i < buffer.Length; ++i)
            {
                int bitPos = ascending
                    ? (int)(buffer[i] - first - 1)
                    : (int)(first - buffer[i] - 1);
                Debug.Assert((uint)bitPos < BitmapBlockRange,
                    $"bitPos {bitPos}가 BitmapBlockRange({BitmapBlockRange})를 초과 — 호출자 선택 조건 위반");
                bits |= 1UL << bitPos;
            }
            return bits;
        }
    }
}
