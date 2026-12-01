# Changelog

Changes to the public package are recorded here.

## [Unreleased]

### Added for 0.1.0

- Compile exact supported UCUM pairs once and convert finite values singly or in ordered batches of up to 1,000.
- Convert ordinary ratios, powers of ten and the supported Celsius and Fahrenheit affine units using the pinned NIH 8.0.1 implementation.
- Report which input contains an unknown unit code and preserve existing plans. Reject zero unit factors and annotated expressions. Distinguish incompatible dimensions from conversions that require chemical context.
- Bound execution and session lifetime. Report slice-relative numeric errors and invalidate plans on in-flight cancellation.
- Ship .NET 8 and .NET Standard 2.0 library assets with offline unit data and third-party notices.
