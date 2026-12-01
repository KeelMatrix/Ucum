# Security Policy

## Reporting a Vulnerability

Report vulnerabilities privately to keelmatrix@gmail.com. Include the package version, runtime, expected behavior and a small synthetic example. Keep personal and clinical data out of reports.

## Supported Versions

Security reports are assessed against the current 0.1.x code. Ordinary feature requests and bugs can use GitHub issues. Vulnerability details belong in the private reporting channel.

## Interpreter boundary

The public API accepts unit text and finite numeric arrays. Only fixed embedded scripts execute. The adapter passes strings and numeric values as data. It exposes no script, CLR interop, file, network, module-loading or callback API. The adapter verifies the unit type returned by lookup before it classifies a pair or retains it for conversion. NIH console messages are discarded. Errors contain a category and optional input role or position.

The host checks for annotation delimiters across the supplied string. Only codes of at most 256 characters can proceed to the grammar checks and interpreter. The 100 ms per-match regex limit and cooperative operation deadline serve different purposes. A native match can continue until its own timeout. Allocation accounting excludes host resources. Hosts that accept untrusted workloads should limit aggregate sessions and apply their own process isolation where required.

The dependency-owned bounded regex adaptation cache may survive a session. Disposal or a fault releases the session's interpreter and every retained plan target. The host owns application logging, worker concurrency and diagnostics. See the [session contract](https://github.com/KeelMatrix/Ucum#session-lifetime-and-failures).
