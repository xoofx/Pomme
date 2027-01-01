# Binding audit: macOS 26.5 SDK, arm64

This page says what Pomme 1.0 covers, what was tested and what is missing. **A generated binding is not a tested binding.** The target is `arm64-apple-macos26.0`. Testing used macOS 27.3 on Apple silicon, .NET SDK 11.0.101, CppAst 0.27.0 and CppAst.CodeGen 0.30.0 from NuGet with ClangSharp 23.1.5, and Apple Clang 21 for independent symbol extraction. This does not establish compatibility on a Mac running 26.0.

## What was measured

The generator imported 214 framework umbrella headers and the Objective-C runtime. It emitted 69,739 message methods, 14,709 C function bindings and 13,331 data symbol accessors into seven assemblies. That is a count of **code emitted**, not methods tested. The [skip log](../src/generated/unsupported.tsv) records 8,184 target-unavailable entries and 3,223 other skips. Those include 324 export exclusions, 1,318 declarations without an external entry point, 728 record layouts, 637 signatures, 120 variadic or invalid names and 96 globals. Rows may repeat for redeclarations.

The generator also projects 309 public `Ref` typedefs pointing at incomplete C structs as pointer-sized handles, without guessing the layout of their pointees. Some cross-package signatures still use `void*` to avoid a dependency cycle. An opaque handle is not an implementation of the underlying struct.

The independent scan found 340 public framework bundles (including nested bundles) and 9,865 header candidates. Of those files, 3,335 under `usr/include` were counted but not symbol-extracted.

| Result from Clang | Bundles |
| --- | ---: |
| Public symbols extracted | 219 |
| Clang failed on the header set | 15 |
| No owned public symbols returned | 25 |
| No public headers found | 81 |

Among those 81 bundles, 66 contained Swift modules. Neither an empty graph nor missing public headers means that a framework has no API. Failures included frameworks requiring module imports or particular include order, incompatible header variants and C++ headers.

For the 219 successful extractions, 133,249 of 171,960 per-framework symbol identities matched a managed projection. These counts deduplicate within a framework, not across the whole SDK. The remaining 38,711 entries include macros, fields, aliases, unavailable APIs and real gaps. The skip log and the unmatched list overlap and must not be added together.

| Framework | USRs matched | USRs extracted | Unmatched |
| --- | ---: | ---: | ---: |
| Metal | 3,328 | 3,401 | 73 |
| Foundation | 6,763 | 7,304 | 541 |
| AppKit | 11,381 | 11,971 | 590 |

The 73 Metal differences are 27 type aliases, 15 macros, 25 enum values, two unavailable initializers and four fields of the manually bound packed vector. The type aliases include callback signatures, some of which still require manual binding. The manifest does not infer a match for a macro just because a similar constant exists. Conversely a matching selector says nothing about ABI, availability at runtime or memory ownership.

## C and data exports

```sh
mkdir -p tmp
ruby eng/check-exports.rb "$SDKROOT" src/generated tmp/exports.tsv
```

Set `SDKROOT` to the 26.5 SDK as described below. The check compares the actual linker names in generated calls with arm64 macOS text stubs, follows re-exported libraries and looks up each name in the running OS. The TSV records the original declaration, linker spelling, SDK classification, live result and provider. A lookup never invokes the symbol.

On macOS 27.3 all 28,040 emitted exports resolved: 18,168 direct and 9,872 through re-exports. Of 333 previously unresolved names, 11 had explicit assembly labels and 322 were excluded. We also excluded two OpenDirectory globals that resolved locally but were absent from the SDK stubs. The skip log distinguishes missing stub exports from the ParavirtualizedGraphics version global that the SDK advertises but this host lacks.

A successful lookup does not prove a signature. The two macOS Security certificate functions use `$LEGACYMAC` labels; the undecorated names also exist with different prototypes. [ExportTests](../src/Pomme.Tests/ExportTests.cs) calls the labeled functions and verifies their output with an ephemeral certificate.

## Reproduce

First [regenerate into a clean directory](readme.md#generation-and-coverage) and compare the files. Then, with the same `SDKROOT`:

```sh
dotnet run -c Release --project eng/SdkInventory -- --sdk "$SDKROOT" \
    --target arm64-apple-macos26.0 --all --bindings tmp/bindings.tsv \
    --output tmp/all-inventory.json
```

The current all-framework check exits 1 because some bundles are unmeasurable. The JSON contains extraction diagnostics. `tmp/all-inventory.json.unmatched.tsv` contains differences for successful extractions only. Run with individual `--framework` selectors instead of `--all` for focused checks.

## Known gaps in 1.0

These gaps are part of 1.0. To close one adds to the API.

- **Not bound:** Swift APIs, most macros, variadic calls, vectors, unions, bitfields, and the frameworks and headers whose extraction fails. The unmatched symbols above have not been sorted one by one into aliases, unavailable declarations and real gaps.
- **Bound, but mostly not executed:** the tests and samples call a small part of the methods. The importer takes their signatures from the headers, and a wrong one is possible. Shortly before 1.0, a review found two wrong parameter lists and ten wrong array types, which are corrected. Ownership, nullability and the system version that a method needs are not checked and not marked.
- **Blocks with other signatures** than the ones in the [guide](readme.md#choosing-a-block) are raw pointers.
- **Systems:** the tests ran on macOS 27.3 and on hosted macOS 26.7.3. Nothing ran on 26.0, the oldest version that the packages accept. Intel Macs are not supported.

| Package | Tested | Not tested |
| --- | --- | --- |
| `Pomme` | Strings, arrays, JSON, notifications, operation queues, blocks, weak references, exceptions, Core Foundation data | Most of Foundation |
| `Pomme.Metal` | Compute, rendering and presentation, Core Graphics images. [XenoAtom.UI](applications.md#an-independent-application) renders with it | Ray tracing, Metal 4, machine learning and most of Core Graphics |
| `Pomme.QuartzCore` | `CAMetalLayer`, drawables, Core Video keys, IOSurface | Animations and most layers |
| `Pomme.CoreServices` | Certificates, keys and trust objects | Launch Services, Keychain, Apple events and the rest |
| `Pomme.AppKit` | Windows, menus, sliders, buttons, images and accessibility properties, PNG files with ImageIO, coordinates of Core Location | Text editing, drag and drop, printing, and the other media frameworks such as AVFoundation and CloudKit |
| `Pomme.Frameworks` | JavaScriptCore | Nearly everything else, also WebKit |
| `Pomme.Matter` | That it compiles, its exports resolve and a class loads | Every method. No device was used |

`Pomme`, `Pomme.Metal` and `Pomme.QuartzCore` have been used by an application outside of this repository. The other packages have the same version number because all packages are pinned to each other, not because they have had the same use.
