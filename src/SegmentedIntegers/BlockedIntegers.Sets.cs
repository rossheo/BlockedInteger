using System.Numerics;

namespace SegmentedIntegers;

using Block = BlockedInteger.Types.Block;

public static partial class BlockedIntegers
{
    /// <summary>
    /// 오름차순이고 중복이 없는 목록을 거의 가장 짧은 블록들로 나눈다(블록의 머리 크기는 어림한다). 전체가 이미 있으므로 흘려 가며 고르는
    /// <see cref="BlockAccumulator"/>와 달리 뒤에서부터 크기를 재어 고를 수 있다. 형식은 같다.
    /// </summary>
    private static class SetEncoder
    {
        private enum Choice : byte { Ascending, Bitmap, Arithmetic }

        // 블록마다 드는 태그와 길이의 바이트 수(길이가 2바이트가 되는 긴 블록에서는 한두 바이트 더 든다).
        private const int AscendingOverhead = 7;
        private const int BitmapOverhead = 6;
        private const int ArithmeticOverhead = 7;

        public static void Encode(BlockedInteger proto, ReadOnlySpan<long> values)
        {
            int count = values.Length;

            // best[i]: i부터 끝까지를 새 블록에서 시작할 때의 크기. 열린 오름차순 블록에 i를 잇는 크기는 joined로 끌고 간다.
            var best = new long[count + 1];
            var choices = new Choice[count];
            var ends = new int[count];      // 고른 블록이 끝나는 자리(그 앞까지)
            var joinedEnds = new int[count + 1];
            long joined = 0;                // 열린 오름차순 블록이 i 바로 앞에서 끝나거나 이어지는 가장 짧은 크기
            joinedEnds[count] = count;
            int runEnd = count;             // i에서 시작하는 등차가 끝나는 자리

            for (int i = count - 1; i >= 0; --i)
            {
                if (i + 2 >= count || Gap(values, i) != Gap(values, i + 1))
                {
                    runEnd = Math.Min(i + 2, count);
                }

                int first = VarintSize(ZigZag(values[i]));

                best[i] = AscendingOverhead + first + joined;
                choices[i] = Choice.Ascending;
                ends[i] = joinedEnds[i + 1];

                // 끝나는 자리를 모두 견준다. 담을 수 있는 만큼 담으면 뒤의 등차 구간을 삼켜 더 길어질 때가 있다.
                for (int end = i + 2; end <= count && Distance(values[i], values[end - 1]) is var span and <= (ulong)BitmapBlockRange; ++end)
                {
                    Take(Choice.Bitmap, end, BitmapOverhead + first + VarintSize(1UL << (int)(span - 1)));
                }

                if (runEnd - i >= RepeatableBlockMinCount)
                {
                    int end = Math.Min(runEnd, i + MaxBlockValues);
                    Take(Choice.Arithmetic, end, ArithmeticOverhead + first + VarintSize(Gap(values, i) << 1) + VarintSize((ulong)(end - i)));
                }

                // 앞의 값이 i를 오름차순 블록에 잇는 크기.
                if (i > 0)
                {
                    long longer = VarintSize(Gap(values, i - 1)) + joined;
                    if (longer < best[i])
                    {
                        joined = longer;
                        joinedEnds[i] = joinedEnds[i + 1];
                    }
                    else
                    {
                        joined = best[i];
                        joinedEnds[i] = i;
                    }
                }

                void Take(Choice choice, int end, long size)
                {
                    if (size + best[end] < best[i])
                    {
                        (best[i], choices[i], ends[i]) = (size + best[end], choice, end);
                    }
                }
            }

            for (int i = 0; i < count;)
            {
                int end = Math.Min(ends[i], i + MaxBlockValues);
                ReadOnlySpan<long> part = values[i..end];
                proto.Blocks.Add(choices[i] switch
                {
                    Choice.Bitmap => Encoders.EncodeAscendingBitmap(part),
                    Choice.Arithmetic => Encoders.EncodeArithmetic(part),
                    _ => Encoders.EncodeAscending(part),
                });
                i = end;
            }
        }

        private static ulong Gap(ReadOnlySpan<long> values, int i) => Distance(values[i], values[i + 1]);

        // 오름차순이라 음수가 아니지만 long의 범위를 넘을 수 있다.
        private static ulong Distance(long from, long to) => unchecked((ulong)(to - from));

        private static ulong ZigZag(long value) => unchecked((ulong)((value << 1) ^ (value >> 63)));

        private static int VarintSize(ulong value) => (BitOperations.Log2(value | 1) / 7) + 1;
    }
}
