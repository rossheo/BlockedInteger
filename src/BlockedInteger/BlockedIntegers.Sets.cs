using System.Numerics;

namespace Blocked.Integers;

using Block = BlockedInteger.Types.Block;

public static partial class BlockedIntegers
{
    /// <summary>
    /// 중복 없는 오름차순 목록을 거의 최소 크기가 되도록 블록으로 나눈다(블록 오버헤드는 근삿값으로 계산한다).
    /// 값을 하나씩 받아 처리하는 <see cref="BlockAccumulator"/>와 달리 전체 목록을 알고 있으므로, 뒤에서부터
    /// 크기를 계산해 최적의 분할을 찾는다. 출력 형식은 같다.
    /// </summary>
    private static class SetEncoder
    {
        private enum Choice : byte { Ascending, Bitmap, Arithmetic }

        // 블록마다 필요한 태그와 길이 필드의 바이트 수(길이 필드가 2바이트인 긴 블록에서는 1~2바이트 더 필요하다).
        private const int AscendingOverhead = 7;
        private const int BitmapOverhead = 6;
        private const int ArithmeticOverhead = 7;

        public static void Encode(BlockedInteger proto, ReadOnlySpan<long> values)
        {
            int count = values.Length;

            // best[i]: i번째 값에서 새 블록을 시작할 때 끝까지의 최소 크기.
            // 앞 블록(Ascending)에 i번째 값을 이어 붙이는 경우의 크기는 joined로 관리한다.
            var best = new long[count + 1];
            var choices = new Choice[count];
            var ends = new int[count];      // 선택한 블록의 끝 인덱스(미포함)
            var joinedEnds = new int[count + 1];
            long joined = 0;                // 진행 중인 Ascending 블록을 i에서 끝내거나 이어 갈 때의 최소 크기
            joinedEnds[count] = count;
            int runEnd = count;             // i에서 시작하는 등차 구간의 끝 인덱스(미포함)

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

                // 가능한 끝 위치를 모두 비교한다. 최대한 길게 잡으면 뒤의 등차 구간까지 포함해 오히려 커질 수 있다.
                for (int end = i + 2; end <= count && Distance(values[i], values[end - 1]) is var span and <= (ulong)BitmapBlockRange; ++end)
                {
                    Take(Choice.Bitmap, end, BitmapOverhead + first + VarintSize(1UL << (int)(span - 1)));
                }

                if (runEnd - i >= RepeatableBlockMinCount)
                {
                    int end = Math.Min(runEnd, i + MaxBlockValues);
                    Take(Choice.Arithmetic, end, ArithmeticOverhead + first + VarintSize(Gap(values, i) << 1) + VarintSize((ulong)(end - i)));
                }

                // 앞의 값에서 i번째 값까지 같은 Ascending 블록으로 이어 갈 때의 크기.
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

        // 오름차순이므로 음수는 아니지만 long 범위를 넘을 수 있다.
        private static ulong Distance(long from, long to) => unchecked((ulong)(to - from));

        private static ulong ZigZag(long value) => unchecked((ulong)((value << 1) ^ (value >> 63)));

        private static int VarintSize(ulong value) => (BitOperations.Log2(value | 1) / 7) + 1;
    }
}
