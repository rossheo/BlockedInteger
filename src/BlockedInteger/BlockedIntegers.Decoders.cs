using System.Numerics;
using System.Runtime.InteropServices;
using Google.Protobuf.Collections;

namespace Blocked.Integers;

using Block = BlockedInteger.Types.Block;

public static partial class BlockedIntegers
{
    internal static class Decoders
    {
        // 모든 블록의 값 개수 합계. 블록 합이 int 범위를 넘을 수 있으므로 long으로 누적한다.
        public static long GetTotalValueCount(BlockedInteger proto)
        {
            long total = 0;
            foreach (Block block in proto.Blocks)
            {
                total += GetBlockValueCount(block);
            }
            return total;
        }

        public static int GetBlockValueCount(Block block)
        {
            switch (block.BlockOneofCase)
            {
                case Block.BlockOneofOneofCase.Constant:
                    return block.Constant.Count;

                case Block.BlockOneofOneofCase.Arithmetic:
                    return block.Arithmetic.Count;

                case Block.BlockOneofOneofCase.AscendingBitmap:
                    return BitOperations.PopCount(block.AscendingBitmap.Bits) + 1;

                case Block.BlockOneofOneofCase.Ascending:
                    return block.Ascending.Diffs.Count + 1;

                case Block.BlockOneofOneofCase.DescendingBitmap:
                    return BitOperations.PopCount(block.DescendingBitmap.Bits) + 1;

                case Block.BlockOneofOneofCase.Descending:
                    return block.Descending.Diffs.Count + 1;

                case Block.BlockOneofOneofCase.DeltaOfDelta:
                    return block.DeltaOfDelta.DeltaOfDeltas.Count + 2;

                case Block.BlockOneofOneofCase.Delta:
                    return block.Delta.Deltas.Count;

                default:
                    return 0;
            }
        }

        // 중간 값을 구하려면 앞의 값을 모두 계산해야 하는 블록인지 여부. 비트맵도 해당하지만 값이 64개 이하라 제외한다.
        // 값의 개수가 실제로 받은 데이터의 길이로 정해지는 블록뿐이므로, 통째로 디코딩해도 메모리가 부풀지 않는다.
        public static bool IsSequential(Block block) => block.BlockOneofCase is
            Block.BlockOneofOneofCase.Ascending
            or Block.BlockOneofOneofCase.Descending
            or Block.BlockOneofOneofCase.DeltaOfDelta;

        // 블록 전체는 [0, count) 구간을 디코딩하는 것과 같으므로 DecodeBlockPage를 그대로 사용한다.
        public static void DecodeBlock(Block block, List<long> output) =>
            DecodeBlockPage(block, 0, GetBlockValueCount(block), output);

        public static void DecodeBlockPage(Block block,
            int startOffset, int endOffset, List<long> output)
        {
            switch (block.BlockOneofCase)
            {
                case Block.BlockOneofOneofCase.Constant:
                    DecodeConstantPage(block.Constant, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.Arithmetic:
                    DecodeArithmeticPage(block.Arithmetic, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.AscendingBitmap:
                    DecodeBitmapCorePage(block.AscendingBitmap.First, block.AscendingBitmap.Bits,
                        1L, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.Ascending:
                    DecodeMonotonicCorePage(block.Ascending.First, block.Ascending.Diffs,
                        1L, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.DescendingBitmap:
                    DecodeBitmapCorePage(block.DescendingBitmap.First, block.DescendingBitmap.Bits,
                        -1L, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.Descending:
                    DecodeMonotonicCorePage(block.Descending.First, block.Descending.Diffs,
                        -1L, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.DeltaOfDelta:
                    DecodeDeltaOfDeltaPage(block.DeltaOfDelta, startOffset, endOffset, output);
                    break;

                case Block.BlockOneofOneofCase.Delta:
                    DecodeDeltaPage(block.Delta, startOffset, endOffset, output);
                    break;

                default:
                    throw new InvalidOperationException($"알 수 없는 블록 종류: {block.BlockOneofCase}");
            }
        }

        private static void DecodeConstantPage(Block.Types.ConstantBlock block,
            int startOffset, int endOffset, List<long> output)
        {
            int actualEnd = Math.Min(endOffset, block.Count);
            int written = actualEnd - startOffset;
            if (written <= 0) return;

            int start = output.Count;
            CollectionsMarshal.SetCount(output, start + written);
            CollectionsMarshal.AsSpan(output).Slice(start, written).Fill(block.Value);
        }

        private static void DecodeArithmeticPage(Block.Types.ArithmeticBlock block,
            int startOffset, int endOffset, List<long> output)
        {
            int actualEnd = Math.Min(endOffset, block.Count);
            int written = actualEnd - startOffset;
            if (written <= 0) return;

            long firstInPage = unchecked(block.First + (long)startOffset * block.Step);
            int start = output.Count;
            CollectionsMarshal.SetCount(output, start + written);
            Span<long> dest = CollectionsMarshal.AsSpan(output).Slice(start, written);

            FillArithmetic(dest, firstInPage, block.Step);
        }

        // sign = 1L: ascending (+bitIndex), sign = -1L: descending (-bitIndex)
        private static void DecodeBitmapCorePage(long first, ulong bits, long sign,
            int startOffset, int endOffset, List<long> output)
        {
            int totalCount = BitOperations.PopCount(bits) + 1;
            if (startOffset >= totalCount) return;

            int currentPos = 0;

            if (startOffset == 0 && endOffset > 0)
            {
                output.Add(first);
                currentPos = 1;
            }
            else if (startOffset > 0)
            {
                currentPos = 1;
            }

            int bitIndex = 0;

            while (bits != 0 && currentPos < endOffset)
            {
                int trailingZeros = BitOperations.TrailingZeroCount(bits);
                int shift = trailingZeros + 1;
                bitIndex += shift;

                if (currentPos >= startOffset)
                {
                    output.Add(unchecked(first + sign * bitIndex));
                }

                currentPos++;
                if (shift >= UInt64BitWidth) break;
                bits >>= shift;
            }
        }

        // sign = 1L: ascending (+diff), sign = -1L: descending (-diff)
        // diffs는 인터페이스 대신 RepeatedField 구체 타입으로 받아 루프 내 가상 호출을 피한다.
        private static void DecodeMonotonicCorePage(long first, RepeatedField<ulong> diffs, long sign,
            int startOffset, int endOffset, List<long> output)
        {
            int totalCount = diffs.Count + 1;
            int actualEnd = Math.Min(endOffset, totalCount);
            int written = actualEnd - startOffset;
            if (written <= 0) return;

            int start = output.Count;
            CollectionsMarshal.SetCount(output, start + written);
            Span<long> dest = CollectionsMarshal.AsSpan(output).Slice(start, written);

            int destIndex = 0;
            if (startOffset == 0)
            {
                dest[destIndex++] = first;
            }

            long current = first;
            int skipCount = Math.Max(0, startOffset - 1);
            for (int i = 0; i < skipCount; ++i)
            {
                current = unchecked(current + sign * (long)diffs[i]);
            }

            // written > 0이면 startOffset < totalCount이므로 i는 diffs.Count를 넘지 않는다
            // (최대 i = actualEnd - 2 ≤ diffs.Count - 1).
            for (int i = skipCount; destIndex < written; ++i)
            {
                current = unchecked(current + sign * (long)diffs[i]);
                dest[destIndex++] = current;
            }
        }

        private static void DecodeDeltaOfDeltaPage(Block.Types.DeltaOfDeltaBlock block,
            int startOffset, int endOffset, List<long> output)
        {
            int totalCount = block.DeltaOfDeltas.Count + 2;
            int actualEnd = Math.Min(endOffset, totalCount);
            int written = actualEnd - startOffset;
            if (written <= 0) return;

            int start = output.Count;
            CollectionsMarshal.SetCount(output, start + written);
            Span<long> dest = CollectionsMarshal.AsSpan(output).Slice(start, written);

            int destIndex = 0;
            if (startOffset == 0)
            {
                dest[destIndex++] = block.First;
            }

            long current = unchecked(block.First + block.FirstDelta);
            if (startOffset <= 1 && destIndex < written)
            {
                dest[destIndex++] = current;
            }

            long prevDelta = block.FirstDelta;

            int skipCount = Math.Max(0, startOffset - 2);
            for (int i = 0; i < skipCount; ++i)
            {
                long dod = block.DeltaOfDeltas[i];
                prevDelta = unchecked(prevDelta + dod);
                current = unchecked(current + prevDelta);
            }

            // DeltaOfDeltas[i]가 만드는 값의 출력 위치는 i+2 (인덱스 0,1은 first, first+firstDelta).
            // written > 0이면 startOffset < totalCount이므로 i는 DeltaOfDeltas.Count를 넘지 않는다
            // (최대 i = actualEnd - 3 ≤ DeltaOfDeltas.Count - 1).
            for (int i = skipCount; destIndex < written; ++i)
            {
                long dod = block.DeltaOfDeltas[i];
                prevDelta = unchecked(prevDelta + dod);
                current = unchecked(current + prevDelta);
                dest[destIndex++] = current;
            }
        }

        private static void DecodeDeltaPage(Block.Types.DeltaBlock block,
            int startOffset, int endOffset, List<long> output)
        {
            // Constant/Arithmetic Page와 동일하게 [startOffset, actualEnd) 범위를 클램프한다.
            // Delta는 각 값이 reference+delta[i]로 인덱스가 곧 위치이므로 first 별도 처리가 없다.
            int actualEnd = Math.Min(endOffset, block.Deltas.Count);
            int written = actualEnd - startOffset;
            if (written <= 0) return;

            int start = output.Count;
            CollectionsMarshal.SetCount(output, start + written);
            Span<long> dest = CollectionsMarshal.AsSpan(output).Slice(start, written);

            long reference = block.Reference;
            for (int i = 0; i < written; ++i)
            {
                dest[i] = unchecked(reference + block.Deltas[startOffset + i]);
            }
        }

        private static void FillArithmetic(Span<long> dest, long first, long step)
        {
            int count = dest.Length;
            int vIdx = 0;

            if (Vector.IsHardwareAccelerated && count >= Vector<long>.Count)
            {
                int width = Vector<long>.Count;
                Span<long> offsetTmp = stackalloc long[width];
                for (int k = 0; k < width; ++k)
                {
                    offsetTmp[k] = unchecked(k * step);
                }

                Vector<long> laneOffsets = new(offsetTmp);
                Vector<long> strideVec = new(unchecked((long)width * step));
                Vector<long> baseVec = new(first);
                unchecked { baseVec += laneOffsets; }

                int limit = count - width;
                for (; vIdx <= limit; vIdx += width)
                {
                    baseVec.CopyTo(dest.Slice(vIdx, width));
                    unchecked { baseVec += strideVec; }
                }
            }

            long current = unchecked(first + (long)vIdx * step);
            for (int i = vIdx; i < count; ++i)
            {
                dest[i] = current;
                current = unchecked(current + step);
            }
        }
    }
}
