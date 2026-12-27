# BlockedInteger

`long` 목록을 Protobuf로 짧게 묶는 .NET 라이브러리입니다. 번호 목록을 저장하거나 네트워크로 보낼 때 씁니다.

```powershell
dotnet add package BlockedInteger
```

```csharp
using Blocked.Integers;

BlockedInteger packed = BlockedIntegers.EncodeSet([1001, 1002, 1003, 1007]);   // 순서에 뜻이 없는 번호
if (BlockedIntegers.TryDecode(received, maxValues: 5000, out IReadOnlyList<long> ids)) { /* … */ }
```

## 무엇을 쓸까

| 목록 | 쓸 것 |
|---|---|
| 순서와 중복에 뜻이 없는 번호(끝낸 일, 켜진 스위치) | `BlockedIntegers.EncodeSet` |
| 순서나 중복을 지켜야 하는 목록, 다른 목록과 짝을 이루는 목록 | `BlockedIntegers.Encode` |
| 보통 열 개가 안 되는 목록 | 묶지 않고 `repeated int64`. 묶으면 블록마다 6바이트 넘게 덧붙는다 |

어느 쪽이 짧은지는 숫자의 모양에 달렸습니다. 실제로 실릴 만한 목록을 여러 벌 뽑아 재고, 가장 짧은 것 하나를 그 자리에 정해 씁니다. 보낼 때마다 여러 방식으로 묶어 볼 필요는 없습니다.

```csharp
Console.WriteLine(IntegerSamples.Measure(lists, orderMatters: false));
// EncodeSet — 목록 30개 · 묶지 않음 18008 · Encode 9334 · EncodeSet 3992 (바이트)
```

목록 2,000개씩을 재어 본 평균 바이트입니다.

| 목록 | 묶지 않음 | `Encode` | `EncodeSet` |
|---|---|---|---|
| 이어진 번호 100개 | 200 | 11 | **11** |
| 이어진 번호 300개에서 10% 빠짐 | 540 | 148 | **82** |
| 번호 300개 가운데 절반 | 300 | 161 | **81** |
| 1,000 가운데 30개 | 55 | 37 | **37** |
| 10만 가운데 100개 | 283 | 198 | **198** |
| 900만 가운데 200개 | 753 | 549 | **549** |
| 1,000 가운데 5개 | **9** | 15 | 15 |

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
bool valid = BlockedIntegers.TryValidate(packed, maxValues: 5000, out List<string> errors);   // 틀린 까닭을 모두 모은다
BlockedIntegers.CompressionStatistics stats = BlockedIntegers.GetCompressionStatistics(packed);
```

**네트워크에서 받은 것은 `TryDecode`로 풉니다.** 약 10바이트짜리 블록 하나가 8,192개로 풀리므로, 작은 메시지가 수천만 개로 부풀 수 있습니다. `maxValues`에는 그 목록에서 기대하는 가장 긴 길이를 줍니다. `TryDecode`는 처음 틀린 곳에서 멈추고, 메시지에 필드가 없으면(`null`) 빈 목록으로 봅니다. 형식과 개수만 보므로, 오름차순이어야 하는 목록이면 받은 쪽에서 확인합니다.

`Encode`가 묶는 예입니다.

```csharp
BlockedIntegers.Encode([9000, 9001, 9002, -10001, -10006, -10009, 100, 100, 100]);
// Arithmetic(first 9000, step 1, count 3) · Descending(first -10001, diffs 5 3) · Constant(value 100, count 3)
```

### 여덟 가지 블록

위에서부터 맞는 것을 씁니다.

| 블록 | `Encode`가 고르는 때 | 담는 것 |
|---|---|---|
| Constant | 같은 값이 3개 이상 | 값, 개수 |
| Arithmetic | 간격이 같은 값이 3개 이상 | 첫 값, 간격, 개수 |
| AscendingBitmap | 겹치지 않고 커지는 값이 8개 이상, 폭 63까지 | 첫 값, 64비트 비트맵 |
| Ascending | 작아지지 않는 값 | 첫 값, 앞의 값과의 차이들 |
| DescendingBitmap | 겹치지 않고 작아지는 값이 8개 이상, 폭 63까지 | 첫 값, 64비트 비트맵 |
| Descending | 커지지 않는 값 | 첫 값, 앞의 값과의 차이들 |
| DeltaOfDelta | 오르내리지만 간격이 63까지만 바뀌는 값 | 첫 값, 첫 간격, 간격이 바뀐 양들 |
| Delta | 그 밖에 폭 8,191까지 | 기준값, 기준값과의 차이들 |

블록 하나에는 8,192개까지 담습니다.

### 블록을 나누는 법

`Encode`는 값을 하나씩 받으며 바로 정하고 되돌아가지 않습니다. 빠른 대신 가장 짧은 답이 아닐 때가 있습니다.

- 오르내리면서 폭이 8,191을 넘고 간격도 63보다 크게 바뀌면 새 블록을 시작합니다.
- 같은 값이나 간격이 같은 값이 5개 이상 이어지면(계속 커지거나 작아지는 구간에서는 16개) 그 부분을 따로 떼어 Constant나 Arithmetic으로 담습니다.

`EncodeSet`은 목록 전체를 정렬해 두고 뒤에서부터 크기를 재어, 어디서 나눌지 거의 가장 짧게 고릅니다. 형식은 같아서 푸는 쪽은 차이를 모릅니다.

### 받아들이는 범위

`TryDecode`와 `TryValidate`는 형식의 상한만 봅니다. `Encode`가 만들지 않는 블록(값이 하나뿐인 Constant 등)도 형식에 맞으면 받아들이므로, 다른 언어로 묶은 것도 풀 수 있습니다. 상한은 [BlockedInteger.proto](https://github.com/rossheo/BlockedInteger/blob/main/src/BlockedInteger/Proto/BlockedInteger.proto)에 적혀 있습니다.

## 형식

- 메시지는 [BlockedInteger.proto](https://github.com/rossheo/BlockedInteger/blob/main/src/BlockedInteger/Proto/BlockedInteger.proto)에 있습니다.
- **같은 목록은 늘 같은 바이트가 됩니다.** 블록을 고르는 법을 바꾸면 바이트가 달라지지만, 예전에 묶은 것은 그대로 풀립니다.
- 다른 언어로 푸는 코드를 만들 때는 [blocked_integer_vectors.json](https://github.com/rossheo/BlockedInteger/blob/main/tests/BlockedInteger.Tests/TestDatas/blocked_integer_vectors.json)으로 확인할 수 있습니다. 여덟 가지 블록이 모두 들어 있습니다.

## 내 메시지 안에 넣기

패키지에 `BlockedInteger.proto`가 들어 있습니다. `Grpc.Tools`로 메시지를 만드는 프로젝트에서는 경로를 적지 않아도 바로 `import` 됩니다.

```xml
<PackageReference Include="BlockedInteger" Version="1.*" />
<PackageReference Include="Grpc.Tools" Version="2.84.0" PrivateAssets="All" />
<Protobuf Include="Proto\Mailbox.proto" ProtoRoot="Proto" GrpcServices="None" />
```

```proto
import "BlockedInteger.proto";
message Mailbox { blocked.integers.BlockedInteger read_ids = 1; }  // 읽은 편지의 번호
```

```csharp
var mailbox = new Mailbox { ReadIds = BlockedIntegers.EncodeSet(ids) };
```

## 구성

```
src/BlockedInteger/
  BlockedIntegers.cs              공개 API · 상수
  BlockedIntegers.Accumulator.cs  Encode가 블록을 고르는 법
  BlockedIntegers.Sets.cs         EncodeSet이 블록을 고르는 법
  BlockedIntegers.Encoders.cs     블록 쓰기
  BlockedIntegers.Decoders.cs     블록 풀기
  BlockedIntegers.Validators.cs   블록 검사
  BlockedIntegers.Statistics.cs   통계
  IntegerSamples.cs               방식 고르기
  Proto/                          메시지 정의
  buildTransitive/                쓰는 쪽에서 메시지 정의를 찾게 하는 것
tests/BlockedInteger.Tests/       시험
```

## 빌드와 시험

.NET 10 SDK 이상이 필요합니다. 메시지의 C# 코드는 빌드할 때 `Grpc.Tools`가 만들므로 `protoc`를 따로 깔지 않아도 되고, 윈도와 리눅스에서 모두 됩니다.

```powershell
dotnet test
```

시험 클래스 하나만 돌릴 때:

```powershell
dotnet run --project tests/BlockedInteger.Tests -- --treenode-filter "/*/*/EncodeSetTests/*"
```

## 새 버전 내기

버전은 `version.json`의 `major`와 HEAD 커밋의 연·월(UTC), 그달의 커밋 수로 저절로 정해집니다. 2026년 12월의 8번째 커밋이면 `1.2612.8`입니다. 예전에 묶은 것을 풀 수 없게 되거나 쓰던 코드를 고쳐야 하면 `major`를 올립니다.

먼저 커밋하고 푸시한 뒤 Release로 빌드합니다. `src/BlockedInteger/bin/Release/`에 `.nupkg`와 `.snupkg`가 생깁니다.

```powershell
dotnet build -c Release
```

## 라이선스

[BSD 3-Clause](https://github.com/rossheo/BlockedInteger/blob/main/LICENSE)
