# Independent SDK inventory

A dependency-free .NET 11 console tool, deliberately separate from Pomme's generator,
generated source and tests. It produces a deterministic JSON inventory, **not binding
coverage**. Optionally compare its symbol identities with a generator manifest. No runtime coverage percentage is calculated.

## Run

Requires an already-installed .NET 11 SDK and, for declarations, Apple Clang with
`-extract-api` support. It does not install tools or accept licenses. Run from the
repository root; the project's SDK/dependency settings are independent of `src/`.

```sh
dotnet run --project eng/SdkInventory -- \
  --sdk /Library/Developer/CommandLineTools/SDKs/MacOSX26.5.sdk \
  --output /tmp/sdk-inventory.json \
  --framework Metal
```

Use the **26.5 SDK explicitly**: `xcrun --show-sdk-path` may point to a newer SDK.
The report records `SDKSettings.json` version and canonical name; other SDKs can be
scanned, but the real-SDK self-test requires 26.5. The default target is
`arm64-apple-macos26.5`; use `--target x86_64-apple-macos26.5` for another architecture.
Clang defaults to `/usr/bin/clang`; `--clang /absolute/path/to/clang` overrides it.

- Omit both `--framework` and `--all` to list files without invoking Clang.
- Use `--all` to attempt each top-level and nested bundle in order. Expect a large report and failures where headers need special handling. This does not scan Swift declarations.
- Repeat `--framework` to extract several frameworks independently. Use either an
  exact bundle name (`Metal`) or its SDK-relative path. Ambiguous names and unknown
  selectors fail rather than silently selecting something else.
- Default language: `objective-c-header`, with blocks and ARC. `--language` also
  accepts `objective-c++-header`, `c-header`, and `c++-header`. Language and target
  are inventory dimensions, not interchangeable configurations.
- `--timeout-seconds` limits each compiler process (default 120).
- Exit 1 means invalid input, discovery failure, compiler/graph failure, or an
  unexpectedly empty selected-framework extraction. Compiler failures are included
  in the JSON with diagnostics and exit status; other selected frameworks still
  run. Fatal discovery/configuration errors go to stderr; no new report is written.
  `no-public-headers` is an explicit non-error state, not measured Swift coverage.

## Scope and reproducibility

Discovery starts at `System/Library/Frameworks`, recurses through public nested
`Frameworks` directories, and includes bundles with no headers, including Swift-only
bundles. Only public `Headers`, `Modules`, and `usr/include` are inspected.
`PrivateFrameworks`, `PrivateHeaders`, Catalyst overlays, and toolchain resource
headers are outside this inventory. Swift module/interface files are listed as
evidence; Swift declarations are **not** extracted.

Public header files are `.h`, `.hh`, `.hpp`, `.hxx`, `.inc`, or extensionless files
(the latter includes C++ standard-library headers). This is a filesystem heuristic,
not module-map visibility analysis. Bundle public aliases are preferred, falling
back to `Versions/Current`; historical versions are not counted. Directory/file
symlink aliases are deduplicated within each header tree; cycles are skipped and
links escaping the SDK fail. Counts are per public tree, not global inode counts.

Each selected framework passes **all** its discovered headers to one Clang
`-extract-api` invocation, not just its umbrella header: an umbrella-only input can
produce a successful but empty symbol graph. Only graph symbols marked public and
located in that framework's enumerated headers survive; imported dependency
symbols are excluded and counted separately. Clang warnings are retained.
Headers requiring special include order, macros, a different language, or a module
build context can fail; this tool does not guess workarounds or silently drop them.
`usr/include` is counted/listed only, not declaration-extracted.

Schema version 1 records SDK identity, target, language, compiler version, logical
SDK-relative header paths, extraction status, and symbols sorted/deduplicated by
USR. Each symbol includes name, kind, language, declaration spelling and a one-based
source location. Repeated USRs retain their lexically first header/source location.
There are no timestamps or temporary paths in normal output; diagnostics normalize
SDK and work-directory paths. Ordering is ordinal. Repeated runs with identical SDK
content, toolchain and options should be byte-identical. An explicitly chosen compiler
and its own installation/version metadata still form part of provenance.

Clang's symbol graph is not an exhaustive model of the SDK: preprocessing,
availability, architecture, extraction support and language affect which records
exist. This tool neither asserts completeness for macros/members/overloads nor
inventories runtime-only or Swift-only APIs. Zero reported records is not zero APIs.
## Match generated declarations

Pass `--bindings tmp/bindings.tsv --target arm64-apple-macos26.0` with the selected
frameworks to compare by Clang USR. See [generation instructions](../../doc/readme.md#generation-and-coverage).
The first TSV row records the SDK canonical name and target; both must match. Each
remaining row associates one USR with a managed name. A property is mapped to
its getter only if the parser's known accessors were emitted. The same USR can
have several projections; it counts only once per extracted framework.

The JSON inventory stays independent. The comparison writes a sorted-by-inventory
list of unmatched symbols to `<output>.unmatched.tsv`, with header, line, kind and USR.
Exit 2 means symbols remain unmatched; exit 1 takes precedence for invalid input,
a failed extraction or a selected bundle without extractable headers. A match
does not check signature, ownership, runtime availability or ABI. The Clang
symbol graph uses ARC while the raw parser does not, and compiler versions can
differ. An unmatched USR may denote a macro, unavailable declaration, alias,
manual equivalent or a genuine gap. Review it rather than adjusting the denominator.

## Test

No test packages or external .NET dependencies are used. The synthetic fixture uses
the installed Clang, temporary files and symlinks; run on macOS:

```sh
dotnet run --project eng/SdkInventory -- --self-test
dotnet run --project eng/SdkInventory -- --self-test \
  --sdk /Library/Developer/CommandLineTools/SDKs/MacOSX26.5.sdk
```

Tests check nested and Swift-only discovery, private/historical exclusion, header
counts, alias/cycle handling, C and Objective-C symbols, USRs, source ownership,
deduplication, ordering, deterministic successful/failed reruns, missing Clang,
bad headers, unknown selectors, broken roots and escaping symlinks. The optional real-SDK test
checks 26.5 breadth, nested/Swift-only bundles, Metal including `MTLDevice`, and
byte-identical repeated output. Temporary fixtures and Clang graphs are removed.
