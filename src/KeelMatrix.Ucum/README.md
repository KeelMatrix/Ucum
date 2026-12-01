# KeelMatrix.Ucum

Validate supported UCUM unit pairs and convert bounded numeric batches locally using reusable conversion plans.

## Install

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

Create one session per job to amortize interpreter startup. Reuse its plan for finite doubles in slices of up to 1,000. Treat conversion failures as a whole-batch failure and inspect `Error.Code` and `Error.ValueIndex`. The index is relative to the slice. Concurrent calls to one session return `SessionBusy`. Cancellation before entry leaves the session usable. After entry, cancellation invalidates all plans. Create a new session and compile a new plan before retrying.

The pinned NIH 8.0.1 converter handles exact case-sensitive ratios and the qualified affine temperature units. Each code must resolve to a catalog or computed unit. An unknown code returns `InvalidCode` for that input and leaves existing plans usable. Unit factors must be positive. Either brace returns `UnsupportedAnnotations` even beyond the 256-character limit. Nonlinear handlers are unsupported. Chemical pairs that need molecular weight or charge return `ContextRequired`. Incompatible dimensions return `Incommensurable`. Binary64 conversion cannot establish clinical equivalence or decimal-exact results.

The package includes .NET 8 and .NET Standard 2.0 assemblies for use on qualified modern .NET hosts. It operates offline without telemetry. [Session limits and compatibility](https://github.com/KeelMatrix/Ucum#session-lifetime-and-failures) · [Privacy](https://github.com/KeelMatrix/Ucum/blob/main/PRIVACY.md)

## License

The adapter uses the MIT license. The bundled software and unit data carry separate terms. [Distribution notices](https://github.com/KeelMatrix/Ucum/blob/main/LICENSE.txt)

This material contains content from LOINC (http://loinc.org). LOINC is copyright © Regenstrief Institute, Inc. and the Logical Observation Identifiers Names and Codes (LOINC) Committee and is available at no cost under the license at http://loinc.org/license. LOINC® is a registered United States trademark of Regenstrief Institute, Inc.
