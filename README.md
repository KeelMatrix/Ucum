# KeelMatrix.Ucum

![Status: Unreleased](https://img.shields.io/badge/Status-Unreleased-yellow)

Validate supported UCUM unit pairs and convert bounded numeric batches locally using reusable conversion plans.

Use it when an ingestion job receives different unit expressions and can reuse a converter across many values. One session loads the embedded NIH ucum-lhc 8.0.1 catalog into a managed JavaScript interpreter. This has a startup and memory cost. Conversions subsequently run in-process, offline, with binary64 rounding.

> [!IMPORTANT]
> This project is currently under active development and has not yet
> been released. The NuGet package is not available at this time.
> Installation instructions are provided in anticipation of the first
> public release.

## Installation (Coming Soon)

```shell
dotnet add package KeelMatrix.Ucum --version 0.1.0
```

## Quick Start

```csharp
using KeelMatrix.Ucum;

using var session = UcumSession.Create();
var compiled = session.Compile("Cel", "K");
if (!compiled.IsSuccess)
    throw new InvalidOperationException(compiled.Error!.Code.ToString());

var converted = compiled.Value.ConvertBatch(new[] { 37d, 0d });
Console.WriteLine(converted.Value[0]); // 310.15
Console.WriteLine(converted.Value[1]); // 273.15
```

For a longer input array, reuse the plan across slices. Keep the input stable during each call.

```csharp
for (int offset = 0; offset < values.Length;)
{
    int count = Math.Min(1000, values.Length - offset);
    var batch = compiled.Value.ConvertBatch(values, offset, count, cancellationToken);
    if (!batch.IsSuccess)
        throw new InvalidOperationException(batch.Error!.Code.ToString());
    foreach (double number in batch.Value)
        Consume(number); // your application's output
    offset += count;
}
```

## Admission and numeric behavior

Codes are case-sensitive and must resolve exactly to a catalog or computed unit. If lookup fails, `Compile` returns `InvalidCode` for the source or target. Existing plans remain usable. Ordinary ratios, grouped expressions such as `mmol/(8.h.kg)` to `mol/(s.g)`, and powers of ten such as `10*3/uL` to `1/L` use the retained NIH conversion. The supported special functions belong to the exact codes `Cel` and `[degF]`. Annotations, arbitrary units, corrected display names, prefixed affine units and logarithmic functions are outside this profile. Metres to moles returns `Incommensurable`. Millimoles per litre to milligrams per litre returns `ContextRequired` because molecular weight could reconcile the dimensions.

Each code can contain 1–256 printable non-space ASCII characters. Either brace returns `UnsupportedAnnotations` even in a longer code. Integer factors must be positive, so `m/0` returns `InvalidCode`. Zero exponents are allowed. Group depth is at most 10 and numeric suffix exponents range from −30 to 30 outside bracketed identifiers. A session permits 64 new pairs to enter the NIH validator over its lifetime. Failed admissions count. Host syntax rejections and exact successful cache hits consume no attempt. Create a new session after `PlanLimitExceeded`.

Single-value and batch conversion accept finite doubles, including zero and negative values. A batch accepts 0–1,000 values. All inputs are checked before conversion. A failure returns no values. `Error.ValueIndex` is relative to the supplied slice. Successful results are immutable and independent of the input. Overflow fails, underflow to zero succeeds, and zero results have positive sign. The application supplies the observation's meaning and decides whether this precision is appropriate.

## Session lifetime and failures

One session admits one operation at a time. Contention returns `SessionBusy`. Disposing an active session throws `InvalidOperationException` with reason `SessionBusy`. Use separate sessions for parallel jobs and cap their total number in the host. Disposal releases all retained pairs and invalidates their plans. Repeated disposal is safe.

The cooperative deadline is 10 seconds for creation and 2 seconds for compilation or conversion. Jint caps interpreter allocations at 128,000,000 bytes per execution entry, recursion at 100, and each regex match at 100 ms. Host allocation, process RSS, native calls and scheduling can extend the observed cost. A deadline is checked again after materializing the result.

Cancellation throws `OperationCanceledException` with the supplied token. Cancellation before entry leaves an existing session usable. Cancellation after entry, timeout, resource failure or unexpected interpreter failure releases the engine. Create a new session and compile fresh plans after a fault. Later calls on the faulted session return `SessionFaulted` until disposal, after which calls throw `ObjectDisposedException`. Initialization failures throw `UcumInitializationException` with a typed code. Null arguments and invalid slices throw argument exceptions. Read `Value` only after checking `IsSuccess`.

## Compatibility and privacy

The package ships `net8.0` and `netstandard2.0` assemblies. The qualification targets are .NET 10 and 11 on Windows x64, Linux x64 and macOS arm64. The support scope excludes legacy .NET Framework, NativeAOT, trimming, mobile and browser hosts. The library has no telemetry or remote catalog dependency. [Privacy](https://github.com/KeelMatrix/Ucum/blob/main/PRIVACY.md) · [Security](https://github.com/KeelMatrix/Ucum/blob/main/SECURITY.md)

## License

The adapter uses the MIT license. The embedded NIH software, its content and the interpreter dependencies carry separate licenses and notices. [Distribution license](https://github.com/KeelMatrix/Ucum/blob/main/LICENSE.txt) · [Third-party inventory](https://github.com/KeelMatrix/Ucum/blob/main/THIRD-PARTY-NOTICES.md)

This material contains content from LOINC (http://loinc.org). LOINC is copyright © Regenstrief Institute, Inc. and the Logical Observation Identifiers Names and Codes (LOINC) Committee and is available at no cost under the license at http://loinc.org/license. LOINC® is a registered United States trademark of Regenstrief Institute, Inc.
