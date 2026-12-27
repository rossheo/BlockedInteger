namespace Blocked.Integers;

public static partial class BlockedIntegers
{
    /// <summary>
    /// 압축 통계.
    /// </summary>
    public sealed class CompressionStatistics
    {
        /// <summary>값의 개수.</summary>
        public long TotalValues { get; init; }

        /// <summary>원본 크기 (바이트). 값 하나를 8바이트로 계산합니다.</summary>
        public long OriginalSize { get; init; }

        /// <summary>인코딩된 크기 (바이트).</summary>
        public long CompressedSize { get; init; }

        /// <summary>
        /// 원본 대비 인코딩된 크기의 비율. 작을수록 압축이 잘된 것입니다.
        /// 값이 적으면 블록 오버헤드 때문에 1.0을 넘을 수 있습니다.
        /// </summary>
        public double CompressionRatio =>
            OriginalSize > 0 ? (double)CompressedSize / OriginalSize : 0.0;

        /// <summary>블록 개수.</summary>
        public int BlockCount { get; init; }

        /// <summary>평균 블록 크기 (바이트).</summary>
        public double AverageBlockSize =>
            BlockCount > 0 ? (double)CompressedSize / BlockCount : 0.0;

        /// <summary>블록 종류별 개수.</summary>
        public IReadOnlyDictionary<string, int> BlockTypeDistribution { get; init; } = new Dictionary<string, int>();
    }
}
