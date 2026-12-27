namespace Blocked.Integers;

public static partial class BlockedIntegers
{
    /// <summary>
    /// long 시퀀스 압축의 통계 정보.
    /// </summary>
    public sealed class CompressionStatistics
    {
        /// <summary>원본 값의 개수.</summary>
        public long TotalValues { get; init; }

        /// <summary>묶기 전의 크기 (바이트). 값 하나를 8바이트로 셉니다.</summary>
        public long OriginalSize { get; init; }

        /// <summary>압축 크기 (바이트).</summary>
        public long CompressedSize { get; init; }

        /// <summary>
        /// 압축률 (이론상 0.0 이상, 1.0은 무압축, 0.0에 가까울수록 높은 압축률).
        /// 소규모 입력에서 Protobuf 오버헤드로 인해 1.0을 초과할 수 있습니다.
        /// </summary>
        public double CompressionRatio =>
            OriginalSize > 0 ? (double)CompressedSize / OriginalSize : 0.0;

        /// <summary>블록 개수.</summary>
        public int BlockCount { get; init; }

        /// <summary>평균 블록 크기 (바이트).</summary>
        public double AverageBlockSize =>
            BlockCount > 0 ? (double)CompressedSize / BlockCount : 0.0;

        /// <summary>블록 타입의 이름과 그 개수.</summary>
        public IReadOnlyDictionary<string, int> BlockTypeDistribution { get; init; } = new Dictionary<string, int>();
    }
}
