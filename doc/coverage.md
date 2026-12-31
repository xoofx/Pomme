# Binding audit: macOS 26.5 SDK, arm64

This is a development snapshot, **not a release certification**. The target is `arm64-apple-macos26.0`. Testing used macOS 27.3 on Apple silicon, .NET SDK 11.0.101, the local CppAst stack with ClangSharp 23.1.5, and Apple Clang 21 for independent symbol extraction. This does not establish compatibility on a Mac running 26.0.

## What was measured

The generator imported 214 framework umbrella headers and the Objective-C runtime. It emitted 69,739 message methods, 14,982 C function bindings and 13,383 data symbol accessors into five assemblies. That is a count of **code emitted**, not methods tested. The [skip log](../src/generated/unsupported.tsv) records 8,184 target-unavailable entries and 2,898 other skips. Those include 1,318 declarations without an external entry point, 728 record layouts, 636 signatures, 120 variadic or invalid names and 96 globals. Rows may repeat for redeclarations.

The independent scan found 340 public framework bundles (including nested bundles) and 9,865 header candidates. Of those files, 3,335 under `usr/include` were counted but not symbol-extracted.

| Result from Clang | Bundles |
| --- | ---: |
| Public symbols extracted | 219 |
| Clang failed on the header set | 15 |
| No owned public symbols returned | 25 |
| No public headers found | 81 |

Among those 81 bundles, 66 contained Swift modules. Neither an empty graph nor missing public headers means that a framework has no API. Failures included frameworks requiring module imports or particular include order, incompatible header variants and C++ headers.

For the 219 successful extractions, 133,385 of 171,960 per-framework symbol identities matched a managed projection. These counts deduplicate within a framework, not across the whole SDK. The remaining 38,575 entries include macros, fields, aliases, unavailable APIs and real gaps. The skip log and the unmatched list overlap and must not be added together.

| Framework | USRs matched | USRs extracted | Unmatched |
| --- | ---: | ---: | ---: |
| Metal | 3,328 | 3,401 | 73 |
| Foundation | 6,763 | 7,304 | 541 |
| AppKit | 11,381 | 11,971 | 590 |

For example, the Metal differences include type aliases, preprocessor macros, platform-specific enum values, unavailable initializers and manually represented packed vector components. The manifest does not infer a match for a macro just because a similar constant exists. Conversely a matching selector says nothing about ABI, availability at runtime or memory ownership.

## Reproduce

First [regenerate into a clean directory](readme.md#generation-and-coverage) and compare the files. Then, with the same `SDKROOT`:

```sh
dotnet run -c Release --project eng/SdkInventory -- --sdk "$SDKROOT" \
    --target arm64-apple-macos26.0 --all --bindings tmp/bindings.tsv \
    --output tmp/all-inventory.json
```

The current all-framework check exits 1 because some bundles are unmeasurable. The JSON contains extraction diagnostics. `tmp/all-inventory.json.unmatched.tsv` contains differences for successful extractions only. Run with individual `--framework` selectors instead of `--all` for focused checks.

## Release gates still open

- Resolve extraction failures, inventory omitted public headers, Swift APIs and Darwin declarations, and account for every unmatched symbol. Distinguish aliases and unavailable declarations from missing bindings.
- Verify export locations, optional protocols, ownership attributes, callback signatures, ABI layouts and exception boundaries beyond the tested subset. Do not treat compile success as native execution.
- Test supported OS versions and actual hardware; do not enable Intel dispatch until its ABI is implemented and verified.
- Validate other C generators and their regenerated bindings. Release CppAst first, then update and release CppAst.CodeGen. Update Pomme and XenoAtom.Interop to those published versions and reproduce the generation and package checks before pushing Pomme.
