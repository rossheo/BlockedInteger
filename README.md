# SegmentedInteger

`long` 목록을 Protobuf로 짧게 묶는 .NET 라이브러리입니다. 번호 목록을 저장하거나 네트워크로 보낼 때 씁니다.

```csharp
using SegmentedIntegers;

BlockedInteger packed = BlockedIntegers.EncodeSet([1001, 1002, 1003, 1007]);   // 순서에 뜻이 없는 번호
if (BlockedIntegers.TryDecode(received, maxValues: 5000, out IReadOnlyList<long> ids)) { /* … */ }
```

## 무엇을 쓸까

| 목록 | 쓸 것 |
|---|---|
| 순서와 중복에 뜻이 없는 번호(끝낸 일, 켜진 스위치) | `BlockedIntegers.EncodeSet` |
| 순서나 중복을 지켜야 하는 목록, 다른 목록과 짝을 이루는 목록 | `BlockedIntegers.Encode` |
| 보통 열 개가 안 되는 목록 | 묶지 않은 `repeated int64`(블록마다 6바이트 넘게 든다) |

어느 쪽이 짧은지는 숫자의 모양에 달렸습니다. 실제로 실릴 만한 목록을 여러 벌 뽑아 재고, 가장 짧은 것 하나를 그 자리에 정해 씁니다. 보낼 때마다 여러 방식으로 묶어 볼 필요는 없습니다.

```csharp
Console.WriteLine(IntegerSamples.Measure(lists, orderMatters: false));
// EncodeSet — 목록 30 · 그냥 18008 · Encode 9334 · EncodeSet 3992
```

목록 2,000개씩을 재어 본 평균 바이트입니다.

| 목록 | 묶지 않음 | `Encode` | `EncodeSet` | `SortedSetIntegers` |
|---|---|---|---|---|
| 이어진 번호 100개 | 200 | 11 | **11** | 23 |
| 이어진 번호 300개에서 10% 빠짐 | 540 | 148 | **82** | 83 |
| 번호 300개 가운데 절반 | 300 | 161 | **81** | 82 |
| 1,000 가운데 30개 | 55 | 37 | **37** | 146 |
| 10만 가운데 100개 | 283 | 198 | **198** | 314 |
| 900만 가운데 200개 | 753 | 549 | **549** | 647 |
| 1,000 가운데 5개 | **9** | 15 | 15 | 25 |

목록은 모두 오름차순입니다. 뒤섞인 번호는 `Encode`로 거의 줄지 않습니다.

## BlockedIntegers

```csharp
// 묶기
BlockedInteger packed = BlockedIntegers.Encode(values);      // ReadOnlySpan<long> · IEnumerable<long>. 순서와 중복을 지킨다
BlockedInteger set = BlockedIntegers.EncodeSet(ids);         // 정렬하고 중복을 뺀다. 풀면 오름차순이다

// 받은 것 풀기 — 검사와 풀기를 한 번에
bool ok = BlockedIntegers.TryDecode(received, maxValues: 5000, out IReadOnlyList<long> values);

// 믿을 수 있는 것 풀기
IReadOnlyList<long> all = BlockedIntegers.Decode(packed);
IReadOnlyList<long> page = BlockedIntegers.DecodePage(packed, pageIndex: 5, pageSize: 1000);
long pages = BlockedIntegers.GetPageCount(packed, pageSize: 1000);
foreach (var part in BlockedIntegers.DecodePages(packed, pageSize: 1000)) { }   // 처음부터 끝까지 볼 때는 이쪽이 빠르다

// 살펴보기
bool valid = BlockedIntegers.TryValidate(packed, maxTotalValues: 5000, out List<string> errors);   // 틀린 까닭을 모두 모은다
BlockedIntegers.CompressionStatistics stats = BlockedIntegers.GetCompressionStatistics(packed);
```

**네트워크에서 받은 것은 `TryDecode`로 풉니다.** 약 10바이트짜리 블록 하나가 8,192개로 풀리므로, 작은 메시지가 수천만 개로 부풀 수 있습니다. `maxValues`에는 그 목록에서 기대하는 가장 긴 길이를 줍니다. `TryDecode`는 처음 틀린 곳에서 멈추고, 메시지에 필드가 없으면(`null`) 빈 목록으로 봅니다.

`Encode`가 묶는 예입니다.

```csharp
BlockedIntegers.Encode([9000, 9001, 9002, -10001, -10006, -10009, 100, 100, 100]);
// Arithmetic(first 9000, step 1, count 3) · Descending(first -10001, diffs 5 3) · Constant(value 100, count 3)
```

### 8가지 블록 타입 (우선순위 순)

| 우선순위 | 블록 타입 | 선택 조건 | Wire Format | 압축 효율 |
|---|---|---|---|---|
| 1 | **ConstantBlock** | 모든 값 동일, count ≥ 3 | (value, count) | 극대 |
| 2 | **ArithmeticBlock** | 등차수열, count ≥ 3 | (first, step, count) | 극대 |
| 3 | **AscendingBitmapBlock** | strictly ascending ∧ range ≤ 63 ∧ count ≥ 8 | first + uint64 bits | 높음 |
| 4 | **AscendingBlock** | 단조증가 (비내림차순) | first + uint64 diffs[] | 중상 |
| 5 | **DescendingBitmapBlock** | strictly descending ∧ range ≤ 63 ∧ count ≥ 8 | first + uint64 bits | 높음 |
| 6 | **DescendingBlock** | 단조감소 (비오름차순) | first + uint64 diffs[] | 중상 |
| 7 | **DeltaOfDeltaBlock** | max\|dod\| ≤ 63 ∧ count ≥ 3 | first + first_delta + sint64 dods[] | 중상 |
| 8 | **DeltaBlock** | range ≤ 8,191 (기본값) | reference + sint64 deltas[] | 중하 |

### 설계 원칙

**Greedy 스트리밍 선택**: 
- 입력이 동일하면 항상 동일한 출력 (Deterministic)
- 값을 1개씩 수집하며 실시간 패턴 감지
- 블록 조건 만족 시 즉시 확정 (백트래킹 없음)
- 시간 효율성 우선, 최적 압축률 약간 포기 가능

**주요 제약조건**:
- **블록당 값 수**: 최대 8,192개 (proto spec 준수)
- **ConstantBlock·ArithmeticBlock**: count ≥ 3 (인코더 선택 조건)
- **BitmapBlock**: range ≤ 63 (포맷 스펙), count ≥ 8 (인코더 선택 조건), strictly ascending/descending 필수
- **DeltaOfDeltaBlock**: max|dod| ≤ 63만 인코더 선택 (proto limit ≤ 8,191), count ≥ 3
- **DeltaBlock**: range ≤ 8,191 (2-byte zigzag 저장)

> **검증 정책**: `TryValidate`는 "디코딩 가능 + proto 스펙 한계 내"를 기준으로 합니다.
> 인코더 선택 휴리스틱(최소 count 등)은 강제하지 않으므로 외부 도구가 만든
> count 1~2짜리 Constant/Arithmetic, DoD 0개(count 2) 블록 등도 유효합니다.

**블록 분리**:
- 단조성(ascending/descending)이 동시에 깨지고 range > 8,191 → 새 블록 시작
- 블록 값 수가 8,192 초과 → 자동 분리
- Constant/Arithmetic 접두부(≥5개)가 비단조 데이터 앞에 있으면 접두부를 먼저 분리하여 emit
- 비단조 구간 누적 중 등차/동일값 run(≥5개)이 형성되면 그 앞부분(head)을 먼저 분리하여 emit (suffix 분리)
  — run은 Constant/Arithmetic 블록 후보로 이어짐

`EncodeSet`은 다릅니다. 목록 전체가 이미 있으므로 뒤에서부터 크기를 재어, 블록을 어디서 나눌지 거의 가장 짧게 고릅니다. 형식은 같아서 푸는 쪽은 차이를 모릅니다.

## SortedSetIntegers

정렬된 0 이상의 번호만 묶는 예전 형식입니다. **새로 쓰는 곳에는 `BlockedIntegers.EncodeSet`을 권합니다.** 거의 늘 더 짧고, 음수도 되며, 받은 것을 검사할 수 있습니다. 이 형식에는 검사가 없으므로 믿을 수 있는 것만 풉니다.

```csharp
SortedSetIntegers.Encode(sortedSet, out SortedSetInteger packed);   // SortedSet<long> · 정렬된 ReadOnlySpan<long>
SortedSetIntegers.Decode(packed, out SortedSet<long> values);
```

### 청크 타입

| 타입 | 선택 조건 | 저장 방식 |
|---|---|---|
| **BitmapChunk** | 인접 값 간격 < 64 | 시작값 + 증분 비트맵 (최대 8바이트) |
| **IncrementChunk** | 인접 값 간격 < 2,000,000 | 시작값 + 절대 오프셋 리스트 |

간격이 두 조건을 모두 초과하면 값마다 개별 `IncrementChunk`를 생성합니다.  
`BitmapChunk`는 63개 값이 모두 채워지면 `Filled=true`로 비트맵을 생략합니다.

## 형식

- 메시지는 [BlockedInteger.proto](src/SegmentedIntegers/Proto/BlockedInteger.proto)와 [SortedSetInteger.proto](src/SegmentedIntegers/Proto/SortedSetInteger.proto)에 있습니다.
- **같은 목록은 늘 같은 바이트가 됩니다.** 블록을 고르는 법을 바꾸면 바이트가 달라지지만, 예전에 묶은 것은 그대로 풀립니다.
- 다른 언어로 푸는 코드를 만들 때는 [blocked_integer_vectors.json](tests/SegmentedIntegers.Tests/TestDatas/blocked_integer_vectors.json)으로 확인할 수 있습니다. 여덟 가지 블록이 모두 들어 있습니다.

## 내 프로젝트에서 쓰기

`src/SegmentedIntegers`를 폴더째 가져가 프로젝트로 참조합니다. **[LICENSE](LICENSE)도 함께 가져가고**, 배포하는 프로그램의 오픈소스 고지에 넣어 주세요. 내 메시지 안에 넣을 때는 다음과 같이 합니다.

```xml
<ProjectReference Include="..\SegmentedIntegers\SegmentedIntegers.csproj" />
<Protobuf Include="Proto\Quest.proto" ProtoRoot="Proto" AdditionalImportDirs="..\SegmentedIntegers\Proto" GrpcServices="None" />
```

```proto
import "BlockedInteger.proto";
message QuestLog { segmentedintegers.BlockedInteger done = 1; }
```

## 구성

```
src/SegmentedIntegers/
  BlockedIntegers.cs              공개 API · 상수
  BlockedIntegers.Accumulator.cs  Encode가 블록을 고르는 법
  BlockedIntegers.Sets.cs         EncodeSet이 블록을 고르는 법
  BlockedIntegers.Encoders.cs     블록 쓰기
  BlockedIntegers.Decoders.cs     블록 풀기
  BlockedIntegers.Validators.cs   블록 검사
  BlockedIntegers.Statistics.cs   통계
  IntegerSamples.cs               방식 고르기
  SortedSetIntegers.cs            예전 형식
  Proto/                          메시지 정의
tests/SegmentedIntegers.Tests/    시험
```

## 빌드와 시험

.NET 10 SDK 이상이 필요합니다. 메시지의 C# 코드는 빌드할 때 `Grpc.Tools`가 만들므로 `protoc`를 따로 깔지 않아도 되고, 윈도와 리눅스에서 모두 됩니다.

```powershell
dotnet test
```

시험 하나의 묶음만 돌릴 때:

```powershell
dotnet run --project tests/SegmentedIntegers.Tests -- --treenode-filter "/*/*/EncodeSetTests/*"
```

## 라이선스

[BSD 3-Clause](LICENSE)
