# Isolated Objective-C exception probes

Run these probes in separate processes. Most intentionally raise Objective-C
exceptions. An unprotected build can abort the process; these cases must not be
added to the shared MSTest host.

```sh
# All modes, once per CoreCLR child and once per published NativeAOT child:
sh eng/check-exceptions.sh

# Select an engine and optionally individual modes:
sh eng/check-exceptions.sh coreclr character-index callback-nesting
sh eng/check-exceptions.sh aot c-function thread-isolation
```

The console targets .NET 11, macOS 26+ and arm64, and references only Pomme.
The runner reports the host OS, architecture and active SDK. It preserves
individual logs under `eng/ExceptionProbe/bin/exception-check/`, continues after
a failed child, and requires both a zero exit code and its exact `PASS` marker.
Each child has a 90-second watchdog; timeout, native abort, signal exit and
missing success marker all fail the run. Build/publish failures stop the script.
Unsupported platforms fail rather than silently skip. There are no hardware
requirements beyond an Apple-silicon Mac and no optional/skipped test cases.

| Modes | Boundary exercised |
| --- | --- |
| `abi-returns` | Native throwing overrides, a foreign C++ throw and ordinary FP, homogeneous aggregate, indirect and nil returns |
| `stack-arguments` | Aggregate and out pointer beyond the arm64 argument register limit |
| `runtime-ownership` | Throwing overrides of retain, release and autorelease |
| `character-index` | Native string bounds failures, scalar return, end/max index |
| `substring-range` | Range argument and object result |
| `aggregate-range` | Range argument **and** range result |
| `buffer-range` | Void result with valid caller-owned output storage |
| `invalid-class-argument`, `invalid-instance-argument` | Nil array element, class/instance dispatch, `NSInvalidArgumentException` |
| `missing-instance-selector` | Absent selector through a generated scalar-returning binding |
| `missing-class-selector` | Absent class selector through `performSelector:` |
| `c-function` | `NSGetSizeAndAlignment` with an invalid encoding, then valid return/out parameters |
| `error-out` | Ordinary nil/`NSError*` I/O failure before/after an exception |
| `metadata-lifetime` | Unicode name/reason data, pool drain, GC and subsequent native exceptions |
| `repeat-stress` | 768 translated exceptions interleaved with successful calls |
| `thread-isolation` | Six concurrent threads, unique exception payloads, exception-free peers |
| `callback-nesting` | Native → managed → native → managed nested block operations and local catches |
| `callback-recorded` | Uncaught translated exception recorded by `ObjCBlock`, not unwound into native code |
| `callback-native-thread` | Exception/catch in a managed block invoked by a native operation queue |

String bounds checks accept `NSRangeException` or `NSInvalidArgumentException` according to the Foundation implementation. Other exceptions check the exact `Name` and protected-entry `Operation`, nonempty
`Reason`/managed message, and optional `NativeStackTrace`. Native stack addresses,
private Foundation class names and localized reason wording are not golden data.
For a missing selector invoked through `performSelector:`, `Operation` is
`performSelector:`; the requested absent selector is checked in `Reason`.
Successful calls after failure check scalar/aggregate/nil returns, valid C output
parameters, and allocation/retain/release/autorelease/pool lifetime paths.

## Limits

The test-only Fixture.m and Foreign.cpp provide throwing overrides. The runner also compiles
a separate native test for snapshot lifetime, throwing accessors and dealloc, embedded NUL
characters and non-NSException objects. No fixture is part of the packages.
The probes exercise successful pool and allocation calls; they do not force
failures from alloc or pool pop, or prove every generated ABI shape.
The tests do not promise recovery from signals, memory corruption or process
termination. A null native stack is allowed by `ObjCException`'s public contract.
Stress tests check correctness and isolation, not allocation counts or leaks.
The invalid-encoding case deliberately requires Foundation to throw
`NSInvalidArgumentException`; a changed OS behavior fails rather than becoming
a silent skip.
