using System.Numerics;

namespace Blocked.Integers;

using Block = BlockedInteger.Types.Block;

public static partial class BlockedIntegers
{
    private static class Validators
    {
        internal static void ValidateBlock(Block block, int blockIndex, List<string> errors)
        {
            switch (block.BlockOneofCase)
            {
                case Block.BlockOneofOneofCase.Constant:
                    ValidateConstantBlock(block.Constant, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.Arithmetic:
                    ValidateArithmeticBlock(block.Arithmetic, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.AscendingBitmap:
                    ValidateAscendingBitmapBlock(block.AscendingBitmap, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.Ascending:
                    ValidateAscendingBlock(block.Ascending, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.DescendingBitmap:
                    ValidateDescendingBitmapBlock(block.DescendingBitmap, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.Descending:
                    ValidateDescendingBlock(block.Descending, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.DeltaOfDelta:
                    ValidateDeltaOfDeltaBlock(block.DeltaOfDelta, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.Delta:
                    ValidateDeltaBlock(block.Delta, blockIndex, errors);
                    break;
                case Block.BlockOneofOneofCase.None:
                    errors.Add($"Block[{blockIndex}]: 블록 종류가 설정되지 않음");
                    break;
                default:
                    errors.Add($"Block[{blockIndex}]: 알 수 없는 블록 종류 {block.BlockOneofCase}");
                    break;
            }
        }

        // Ascending/DescendingBitmapBlock의 공통 검증 로직.
        // BitmapBlockMinCount(8)는 인코더가 블록을 선택하는 기준일 뿐이고 8개 미만도 디코딩할 수 있으므로
        // 검증하지 않는다. 범위(BitmapBlockRange)는 형식에 정해진 상한이므로 검증한다.
        // ascending: 디코딩 값이 first + offset, descending: first - offset (offset = 1..rangeSpan)
        private static void ValidateBitmapBlockCore(ulong bits, long first, bool ascending,
            int blockIndex, string label, List<string> errors)
        {
            if (bits > 0)
            {
                // highestBitPosition은 설정된 최상위 비트의 위치 (0-62)
                // rangeSpan = highestBitPosition + 1은 필요한 범위 (1-63)
                int highestBitPosition = 63 - BitOperations.LeadingZeroCount(bits);
                int rangeSpan = highestBitPosition + 1;

                if (rangeSpan > BitmapBlockRange)
                {
                    errors.Add($"Block[{blockIndex}] ({label}): 범위는 {BitmapBlockRange} 이하여야 함" +
                        $" (현재: {rangeSpan})");
                }
                // first ± rangeSpan이 long 범위를 벗어나면 디코딩 값이 wrap된다.
                // 인코더는 실제 long 값으로만 블록을 만들므로 이런 블록을 생성하지 않는다.
                else if (ascending
                    ? first > long.MaxValue - rangeSpan
                    : first < long.MinValue + rangeSpan)
                {
                    errors.Add($"Block[{blockIndex}] ({label}): First({first}) ± 범위({rangeSpan})가" +
                        $" long 범위를 벗어남");
                }
            }
        }

        // Ascending/DescendingBlock의 공통 검증 로직
        private static void ValidateMonotonicBlockCore(int diffsCount, int blockIndex, string label,
            List<string> errors)
        {
            int totalCount = diffsCount + 1;
            if (totalCount > MaxBlockValues)
            {
                errors.Add($"Block[{blockIndex}] ({label}): 값은 {MaxBlockValues}개 이하여야 함" +
                    $" (현재: {totalCount})");
            }
        }

        private static void ValidateConstantBlock(Block.Types.ConstantBlock block,
            int blockIndex, List<string> errors)
        {
            // 인코더는 값이 3개 이상일 때만 Constant 블록을 만들지만, 1~2개인 블록도 디코딩할 수 있으므로
            // 다른 구현이 만든 데이터를 위해 허용한다.
            if (block.Count < 1)
            {
                errors.Add($"Block[{blockIndex}] (Constant): Count는 1 이상이어야 함 (현재: {block.Count})");
            }

            if (block.Count > MaxBlockValues)
            {
                errors.Add($"Block[{blockIndex}] (Constant): Count는 {MaxBlockValues} 이하여야 함" +
                    $" (현재: {block.Count})");
            }
        }

        private static void ValidateArithmeticBlock(Block.Types.ArithmeticBlock block,
            int blockIndex, List<string> errors)
        {
            // 인코더는 값이 3개 이상일 때만 Arithmetic 블록을 만들지만, 1~2개인 블록도 디코딩할 수 있으므로
            // 다른 구현이 만든 데이터를 위해 허용한다.
            if (block.Count < 1)
            {
                errors.Add($"Block[{blockIndex}] (Arithmetic): Count는 1 이상이어야 함 (현재: {block.Count})");
            }

            if (block.Count > MaxBlockValues)
            {
                errors.Add(
                    $"Block[{blockIndex}] (Arithmetic): Count는 {MaxBlockValues} 이하여야 함" +
                    $" (현재: {block.Count})");
            }
        }

        private static void ValidateAscendingBitmapBlock(Block.Types.AscendingBitmapBlock block,
            int blockIndex, List<string> errors)
        {
            ValidateBitmapBlockCore(block.Bits, block.First, ascending: true,
                blockIndex, "AscendingBitmap", errors);
        }

        private static void ValidateAscendingBlock(Block.Types.AscendingBlock block,
            int blockIndex, List<string> errors)
        {
            ValidateMonotonicBlockCore(block.Diffs.Count, blockIndex, "Ascending", errors);
        }

        private static void ValidateDescendingBitmapBlock(Block.Types.DescendingBitmapBlock block,
            int blockIndex, List<string> errors)
        {
            ValidateBitmapBlockCore(block.Bits, block.First, ascending: false,
                blockIndex, "DescendingBitmap", errors);
        }

        private static void ValidateDescendingBlock(Block.Types.DescendingBlock block,
            int blockIndex, List<string> errors)
        {
            ValidateMonotonicBlockCore(block.Diffs.Count, blockIndex, "Descending", errors);
        }

        private static void ValidateDeltaOfDeltaBlock(Block.Types.DeltaOfDeltaBlock block,
            int blockIndex, List<string> errors)
        {
            // DeltaOfDeltas가 비어 있으면 값이 2개(first, first + first_delta)인 블록이다. 인코더는 3개 이상일 때만
            // 만들지만, 디코딩할 수 있으므로 다른 구현이 만든 데이터를 위해 허용한다.
            int totalCount = block.DeltaOfDeltas.Count + 2;
            if (totalCount > MaxBlockValues)
            {
                errors.Add($"Block[{blockIndex}] (DeltaOfDelta): 값은 {MaxBlockValues}개 이하여야 함" +
                    $" (현재: {totalCount})");
            }

            // 형식에 정해진 상한은 DeltaOfDeltaBlockMax(8191)이다. 인코더는 63까지만 만들지만,
            // 64~8191도 다른 구현이 만든 데이터를 위해 허용한다.
            foreach (long dod in block.DeltaOfDeltas)
            {
                // long.MinValue의 절댓값은 long으로 표현할 수 없으므로 ulong으로 변환해 비교한다.
                ulong absDod = unchecked(dod >= 0 ? (ulong)dod : (ulong)(-dod));
                if (absDod > (ulong)DeltaOfDeltaBlockMax)
                {
                    errors.Add($"Block[{blockIndex}] (DeltaOfDelta): max|delta-of-delta|는" +
                        $" {DeltaOfDeltaBlockMax} 이하여야 함" +
                        $" (현재: {absDod})");
                    break;
                }
            }
        }

        private static void ValidateDeltaBlock(Block.Types.DeltaBlock block, int blockIndex, List<string> errors)
        {
            if (block.Deltas.Count < 1)
            {
                errors.Add($"Block[{blockIndex}] (Delta): Deltas는 1개 이상이어야 함" +
                    $" (현재: {block.Deltas.Count})");
                return;
            }

            if (block.Deltas.Count > MaxBlockValues)
            {
                errors.Add($"Block[{blockIndex}] (Delta): Deltas는 {MaxBlockValues}개 이하여야 함" +
                    $" (현재: {block.Deltas.Count})");
            }

            long min = long.MaxValue;
            long max = long.MinValue;

            foreach (long delta in block.Deltas)
            {
                long value = unchecked(block.Reference + delta);
                if (value < min) min = value;
                if (value > max) max = value;
            }

            if (unchecked((ulong)(max - min)) > (ulong)DeltaBlockMax)
            {
                errors.Add($"Block[{blockIndex}] (Delta): 범위는 {DeltaBlockMax} 이하여야 함" +
                    $" (현재: {unchecked((ulong)(max - min))})");
            }
        }
    }
}
