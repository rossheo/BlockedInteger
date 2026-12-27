# BlockedInteger

정수(`long`) 목록을 Protobuf로 압축해 인코딩하는 .NET 라이브러리입니다. ID 목록 등을 저장하거나 네트워크로 전송할 때 크기를 줄여 줍니다.

```powershell
dotnet add package BlockedInteger
```

```csharp
using Blocked.Integers;

// 인코딩
BlockedInteger encoded = BlockedIntegers.EncodeSet([1001, 1002, 1003, 1007]);

// 디코딩
if (BlockedIntegers.TryDecode(encoded, maxValues: 5000, out IReadOnlyList<long> ids))
{
    // ids = [1001, 1002, 1003, 1007]
}
```

## 어떤 방식을 사용할까

| 데이터 | 권장 방식 |
|---|---|
| 순서와 중복이 중요하지 않은 ID 목록 (예: 완료한 작업, 활성화된 항목) | `BlockedIntegers.EncodeSet` |
| 순서나 중복을 보존해야 하는 목록, 다른 목록과 인덱스로 대응하는 목록 | `BlockedIntegers.Encode` |
| 값이 10개 이하인 짧은 목록 | `repeated int64` (블록마다 6바이트 이상의 오버헤드가 있어 인코딩하면 오히려 커질 수 있습니다) |

압축 효과는 데이터의 분포에 따라 달라집니다. `IntegerSamples`에 실제 데이터와 비슷한 목록을 여러 개 넣으면 방식별 크기를 비교할 수 있습니다. 전송할 때마다 측정하지 말고, 메시지 필드마다 한 번만 측정해 방식을 고정하는 것을 권장합니다.

```csharp
Console.WriteLine(IntegerSamples.Measure(lists, orderMatters: false));
// EncodeSet — 목록 30개 · 미압축 18008 · Encode 9334 · EncodeSet 3992 (바이트)
```

다음은 데이터 유형별로 목록 2,000개를 측정한 평균 크기(바이트)입니다. 입력은 모두 오름차순입니다.

| 데이터 | `repeated int64` | `Encode` | `EncodeSet` |
|---|---|---|---|
| 연속된 정수 100개 | 200 | 11 | **11** |
| 연속된 정수 300개 중 10% 누락 | 540 | 148 | **82** |
| 연속된 정수 300개 중 50% 누락 | 300 | 161 | **81** |
| 1 ~ 1,000 중 임의의 30개 | 55 | 37 | **37** |
| 1 ~ 10만 중 임의의 100개 | 283 | 198 | **198** |
| 1 ~ 900만 중 임의의 200개 | 753 | 549 | **549** |
| 1 ~ 1,000 중 임의의 5개 | **9** | 15 | 15 |

정렬되지 않은 목록은 `Encode`로 거의 압축되지 않습니다. 순서와 중복이 중요하지 않다면 `EncodeSet`을 사용하세요.

## 사용법

```csharp
// 인코딩
BlockedInteger list = BlockedIntegers.Encode(values);     // 순서와 중복을 보존
BlockedInteger set = BlockedIntegers.EncodeSet(ids);      // 정렬하고 중복을 제거

// 검증과 디코딩을 한 번에 (신뢰할 수 없는 데이터)
bool ok = BlockedIntegers.TryDecode(received, maxValues: 5000, out IReadOnlyList<long> decoded);
bool okBytes = BlockedIntegers.TryDecode(bytes, maxValues: 5000, out decoded);   // 직렬화된 바이트를 바로 디코딩

// 디코딩 (신뢰할 수 있는 데이터)
IReadOnlyList<long> all = BlockedIntegers.Decode(list);

// 페이지 단위 디코딩
long pageCount = BlockedIntegers.GetPageCount(list, pageSize: 1000);
IReadOnlyList<long> page = BlockedIntegers.DecodePage(list, pageIndex: 5, pageSize: 1000);
foreach (IReadOnlyList<long> each in BlockedIntegers.DecodePages(list, pageSize: 1000)) { }   // 전체를 순회할 때 더 빠름

// 검증 오류 확인, 압축 통계
bool valid = BlockedIntegers.TryValidate(list, maxValues: 5000, out List<string> errors);
BlockedIntegers.CompressionStatistics stats = BlockedIntegers.GetCompressionStatistics(list);
```

### 신뢰할 수 없는 데이터

**네트워크로 받은 데이터는 반드시 `TryDecode`로 디코딩하세요.** 약 10바이트짜리 블록 하나가 최대 8,192개의 값으로 확장되므로, 악의적으로 만든 작은 메시지가 수천만 개의 값이 될 수 있습니다. `maxValues`에는 해당 목록에서 예상되는 최대 길이를 지정합니다.

- 첫 오류에서 즉시 중단하고 `false`를 반환합니다.
- 메시지에 필드가 없으면(`null`) 빈 목록으로 처리합니다.
- 직렬화된 바이트(`byte[]`, `ReadOnlySpan<byte>`, `ByteString.Span`)도 바로 받습니다. 바이트가 손상되어 메시지로 읽을 수 없으면 예외 없이 `false`를 반환합니다.
- 형식과 개수만 검증합니다. 정렬 여부나 중복은 검증하지 않으므로 필요하면 직접 확인하세요.

## 내 메시지에 필드로 넣기

C#에서 인코딩과 디코딩만 한다면 이 설정은 필요 없습니다. 직접 만든 `.proto` 메시지에 `BlockedInteger`를 필드로 넣을 때만 필요합니다.

**1. 메시지를 작성합니다.** 여기서는 읽은 메일의 ID를 저장하는 `Proto/Mailbox.proto`를 예로 듭니다. `BlockedInteger.proto`는 패키지에 포함되어 있어 경로 설정 없이 `import`할 수 있습니다.

```proto
syntax = "proto3";

option csharp_namespace = "MyApp";

import "BlockedInteger.proto";

message Mailbox {
  blocked.integers.BlockedInteger read_ids = 1;
}
```

**2. 작성한 파일을 프로젝트 파일(.csproj)에 등록합니다.** `Grpc.Tools`가 빌드할 때 이 파일로 C# 클래스를 생성합니다.

```xml
<ItemGroup>
  <PackageReference Include="BlockedInteger" Version="1.*" />
  <PackageReference Include="Grpc.Tools" Version="2.84.0" PrivateAssets="All" />
</ItemGroup>

<ItemGroup>
  <Protobuf Include="Proto\Mailbox.proto" ProtoRoot="Proto" GrpcServices="None" />
</ItemGroup>
```

**3. 생성된 클래스를 사용합니다.**

```csharp
var mailbox = new MyApp.Mailbox { ReadIds = BlockedIntegers.EncodeSet(ids) };
```

## 동작 방식

목록을 여러 블록으로 나누고, 블록마다 값의 패턴에 맞는 형식으로 저장합니다.

```csharp
BlockedIntegers.Encode([9000, 9001, 9002, -10001, -10006, -10009, 100, 100, 100]);
// 블록 1: Arithmetic (first 9000, step 1, count 3)
// 블록 2: Descending (first -10001, diffs 5 3)
// 블록 3: Constant   (value 100, count 3)
```

### 블록 종류

`Encode`는 다음 표의 위에서부터 조건을 확인해 처음으로 일치하는 블록을 선택합니다. 블록 하나에는 최대 8,192개의 값이 들어갑니다. "범위"는 블록에 들어가는 최댓값과 최솟값의 차이입니다.

| 블록 | 선택 조건 | 저장 내용 |
|---|---|---|
| Constant | 같은 값이 3개 이상 | 값, 개수 |
| Arithmetic | 등차수열을 이루는 값이 3개 이상 | 첫 값, 증분, 개수 |
| AscendingBitmap | 중복 없는 오름차순 8개 이상, 범위 63 이하 | 첫 값, 64비트 비트맵 |
| Ascending | 오름차순 | 첫 값, 이전 값과의 차이 |
| DescendingBitmap | 중복 없는 내림차순 8개 이상, 범위 63 이하 | 첫 값, 64비트 비트맵 |
| Descending | 내림차순 | 첫 값, 이전 값과의 차이 |
| DeltaOfDelta | 증분의 변화량이 63 이하 | 첫 값, 첫 증분, 증분의 변화량 |
| Delta | 범위 8,191 이하 | 기준값, 기준값과의 차이 |

### 블록 분할

`Encode`는 값을 하나씩 처리하면서 블록을 즉시 결정합니다. 빠르지만 항상 최소 크기를 보장하지는 않습니다.

- 오름차순도 내림차순도 아니면서 범위가 8,191을 넘고 증분의 변화량도 63을 넘으면 새 블록을 시작합니다.
- 같은 값이나 등차수열을 이루는 값이 5개 이상 연속되면 별도의 Constant 또는 Arithmetic 블록으로 분리합니다. 오름차순이나 내림차순 구간에서는 16개부터 분리합니다.

`EncodeSet`은 전체 목록을 정렬한 뒤 분할 방법별 크기를 비교하므로 최소 크기에 가깝습니다. 두 방식의 출력 형식은 같아서 디코딩 방법도 같습니다.

## 호환성

- 메시지 형식은 [BlockedInteger.proto](https://github.com/rossheo/BlockedInteger/blob/main/src/BlockedInteger/Proto/BlockedInteger.proto)에 정의되어 있습니다.
- **같은 입력은 항상 같은 바이트로 인코딩됩니다.** 이후 버전에서 블록 선택 방식이 바뀌면 바이트가 달라질 수 있지만, 이전에 인코딩한 데이터는 그대로 디코딩할 수 있습니다.
- 인코더가 생성하지 않는 블록(예: 값이 하나뿐인 Constant)도 형식에 맞으면 유효한 것으로 처리합니다. 따라서 다른 언어로 구현한 인코더의 출력도 디코딩할 수 있습니다.
- 다른 언어로 디코더를 구현할 때는 [blocked_integer_vectors.json](https://github.com/rossheo/BlockedInteger/blob/main/tests/BlockedInteger.Tests/TestDatas/blocked_integer_vectors.json)으로 결과를 검증할 수 있습니다. 여덟 종류의 블록이 모두 포함되어 있습니다.

## 프로젝트 구조

```
src/BlockedInteger/
  BlockedIntegers.cs              공개 API · 상수
  BlockedIntegers.Accumulator.cs  Encode의 블록 선택
  BlockedIntegers.Sets.cs         EncodeSet의 블록 선택
  BlockedIntegers.Encoders.cs     블록 인코딩
  BlockedIntegers.Decoders.cs     블록 디코딩
  BlockedIntegers.Validators.cs   블록 검증
  BlockedIntegers.Statistics.cs   압축 통계
  IntegerSamples.cs               방식별 크기 측정
  Proto/                          메시지 정의
  buildTransitive/                .proto 경로를 추가하는 MSBuild 설정
tests/BlockedInteger.Tests/       테스트
```

## 빌드와 테스트

.NET 10 SDK 이상이 필요합니다. `.proto`는 빌드할 때 자동으로 컴파일되므로 `protoc`를 따로 설치하지 않아도 됩니다.

```powershell
dotnet test
```

특정 테스트 클래스만 실행하려면 다음과 같이 합니다.

```powershell
dotnet run --project tests/BlockedInteger.Tests -- --treenode-filter "/*/*/EncodeSetTests/*"
```

## 배포

버전은 `version.json`의 `major`, HEAD 커밋의 연월(UTC), 해당 월의 커밋 수로 자동 결정됩니다. 예를 들어 2026년 12월의 여덟 번째 커밋은 `1.2612.8`입니다. 이전 데이터를 디코딩할 수 없거나 기존 코드를 수정해야 하는 변경이 있으면 `major`를 올립니다.

변경 사항을 커밋하고 푸시한 뒤 Release로 빌드하면 `src/BlockedInteger/bin/Release/`에 `.nupkg`와 `.snupkg`가 생성됩니다.

```powershell
dotnet build -c Release
```

## 라이선스

[BSD 3-Clause](https://github.com/rossheo/BlockedInteger/blob/main/LICENSE)
