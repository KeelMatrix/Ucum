# Changelog

Changes to the public package are recorded here.

## [Unreleased]

## [0.1.0] - 2026-12-13

### Added

- Compile a supported pair of case-sensitive UCUM codes once per session and reuse the conversion plan offline.
- Work with ratios (`mg` to `g`), powers of ten (`10*3/uL` to `1/L`) and temperature offsets (`Cel` to `K`).
- Convert finite `double` values individually or in ordered batches of up to 1,000, with no partial results if a batch fails.
- Identify unknown source or target codes and distinguish incompatible dimensions from conversions that require chemical context.
