# Third-party notices

| Component | Baseline and role | License |
| --- | --- | --- |
| NIH ucum-lhc | 8.0.1, unchanged browser distribution with bundled unit data | NIH terms, UCUM and LOINC content terms |
| is-finite | 1.1.0, included in the NIH browser distribution | MIT (licenses/is-finite.txt) |
| is-integer | 1.0.7, included in the NIH browser distribution | WTFPL OR ISC (licenses/is-integer.txt) |
| Jint | 4.18.2, managed JavaScript interpreter | BSD-2-Clause |
| Acornima | 1.9.2, JavaScript parser | BSD-3-Clause |
| .NET Standard and System packages | NETStandard.Library 2.0.3, Microsoft.NETCore.Platforms 1.1.0, System.Buffers 4.5.1, System.Memory 4.5.5, System.Numerics.Vectors 4.4.0, System.Runtime.CompilerServices.Unsafe 6.0.0 | Respective licenses and notices in licenses/DotNet-dependencies.txt |

The embedded browser distribution has SHA-256 `1481f1892b4bbd403923d0c7e620eca9d6e54ae9340eddb7431bd0a2caa702fc`. Its catalog identity is the NIH content revision. The assembly embeds the distribution without edits. [NIH 8.0.1](https://github.com/LHNCBC/ucum-lhc/tree/bdaece5d9bc0c2b624c305a6b22e21edce8dc5b6)

The NIH source map identifies is-finite and is-integer as the npm modules compiled into the bundle. The remaining upstream build and test tools are outside the distributed assembly. [NIH distribution](https://registry.npmjs.org/@lhncbc/ucum-lhc/-/ucum-lhc-8.0.1.tgz)

Source builds require Jint 4.18.2 and Acornima 1.9.2. The package dependency ranges are `[4.18.2,5.0.0)` and `[1.9.2,2.0.0)`. The repository lock files record the exact versions used for qualification. [Jint](https://github.com/sebastienros/jint/tree/3670c1bdad156f150bee7f1b397c6e02a1927e70) · [Acornima](https://github.com/adams85/acornima/tree/34ec81b8a992b4c8669cbc0bf5f619c99f6bced1)

The distribution license reproduces the notices and disclaimers, with individual texts under `licenses/`. UCUM Version 1.1 (June 2024) and the LOINC license (August 6, 2026) apply to their respective content. [UCUM license](https://ucum.org/license) · [LOINC license](https://loinc.org/license)

The non-shipping functional test file retains its upstream authorship and Eclipse Public License 1.0 notice. [Functional tests](https://github.com/LHNCBC/ucum-lhc/blob/8.0.1/test/UcumFunctionalTests.xml)
