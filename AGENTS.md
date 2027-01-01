# Pomme

Low-level macOS bindings for .NET 11. The first target is the public macOS 26.5 SDK on Apple silicon. Paths and commands start at the repository root.

## Orientation

- `src/Pomme/`: runtime and Foundation. `src/Pomme.CoreServices/`, `src/Pomme.Metal/`, `src/Pomme.QuartzCore/`, `src/Pomme.AppKit/`, `src/Pomme.Frameworks/` and `src/Pomme.Matter/` add separate packages. The runtime must not require Xcode or the generator.
- `src/Pomme.CodeGen/`: command-line SDK importer using CppAst and CppAst.CodeGen. `src/generated/` contains its managed and native output, not a place to fix bugs.
- `src/native/`: the Objective-C exception boundary. Apple Clang builds it from source; the runtime package carries the dylib and NativeAOT archive.
- `src/Pomme.Tests/`: MSTest integration and regression tests on macOS.
- `samples/`: independent consumers. Run `sh eng/check-samples.sh all` from the root with a Metal GPU and desktop; `cpu` builds the GPU examples without running them.
- `readme.md` goes into the package. Keep it and `doc/readme.md` in sync with what works, not what the SDK declares.

## Build & Test

```sh
cd src
dotnet build -c Release
dotnet test -c Release
dotnet pack -c Release --no-build
sh ../eng/check-aot.sh
sh ../eng/check-exceptions.sh
sh ../eng/check-package.sh
ruby ../eng/check-names.rb
```

Run native tests on a Mac. Report the architecture, SDK version, skipped tests and unavailable hardware. A skipped GPU test is not a successful Metal run. Test changes to interop on CoreCLR and in a published NativeAOT consumer.

## Contribution Rules (Do/Don't)

- Keep changes focused. Reuse existing helpers and avoid dependencies in the runtime.
- Add regression tests for fixes and tests for new behavior. Test the actual native call, not just generated text or compilation.
- Document public hand-written APIs with XML comments. Explain ownership, validity of borrowed data, thread requirements and exceptions.
- Never commit SDK files, machine-specific paths, credentials, build products or package feeds.

## C# Conventions (Project Defaults)

- Use file-scoped namespaces, `System` usings first and `var` when the type is obvious. Respect `.editorconfig` and nullable analysis.
- `PascalCase` public members and types, `camelCase` locals and parameters, `_camelCase` private fields and `s_camelCase` static fields. Preserve native spellings for C exports and fields.
- Keep unsafe code close to the ABI boundary. Prefer `ReadOnlySpan<T>` for input and `Span<T>` for caller-owned output. Do not retain a span or a pinned pointer beyond its valid lifetime.
- No `async void` except event handlers. Do not carry stack-backed data or an autorelease pool across an `await`.

## Generator

- Regenerate into a clean directory, compare the output and check repeatability against the same SDK. Keep output independent of absolute paths, current culture and timestamps.
- Keep Apple policies in Pomme. For general fixes follow the guidance in each sibling repository and run both CppAst and CppAst.CodeGen tests. Check C consumers such as XenoAtom.Interop before releasing either dependency.
- Track unsupported declarations with a reason. Do not emit throwing placeholders or count parsed declarations as working bindings. Verify the surface against an independent SDK inventory.
- A generated name keeps its selector, signature, framework class and package. After a change of the SDK or a naming rule, run `ruby eng/check-names.rb`. It compares the names with those of the last release and fails when one moved to another selector, which package validation does not see. Keep `TypeHomes` and the partition of the frameworks stable.
- Stop with an error when two declarations claim one name. Never choose silently.
- Preserve class vs instance methods, all selector components, category contributions, protocol inheritance, optional members and OS availability. Never assume a selector exists because it appeared in a header.

## Performance / AOT / Trimming

- Require zero managed allocations per warmed-up raw interop call. Measure with `GC.GetAllocatedBytesForCurrentThread` in Release, outside test assertions. Separate one-time setup, explicit string conversion and native allocations from dispatch.
- No boxing of value handles, reflection scans, runtime code generation, eager framework registration or assembly-wide selector tables. A consumer using one method should pay only for reachable code and data.
- Keep the runtime trim- and NativeAOT-compatible. Treat AOT and trim warnings as defects; verify unrelated framework code is absent from a small published consumer before introducing shared caches or splitting assemblies.

## API Design / Objective-C ABI

- Keep Pomme a low-level binding for high-performance native macOS applications, not a managed UI framework. Prefer small, unmanaged, pointer-sized handles and explicit views for protocol and class conversions. Copying a handle does not retain it. Document who balances every retain, copy and allocation.
- Never fall back to unprotected dispatch. Test intentional native failures in isolated processes, not the shared test host. Keep managed and native ABI changes in sync; version incompatible bridge exports.
- Use the exact native prototype for each message and reverse call. Verify widths, alignment, offsets, aggregate returns and calling conventions on each supported architecture. Never guess a by-value type, vector or variadic signature.
- Check nil behavior, optional selectors, errors and callback lifetimes (synchronous, copied, disposed and invoked from native threads). Never unwind managed exceptions through native frames. Isolate native exceptions before crossing into managed code.
- Follow [versions and compatibility](doc/versioning.md): in 1.x the public API may only grow. Prefer overloads over optional parameters for binary compatibility. Mark an API obsolete in 1.x; remove it only in the next major version. Keep ergonomic wrappers separate from raw bindings.

## Git / Pre-Submit

- Commit self-contained logical steps when authorized. Use imperative subjects under 72 characters and dotnet-releaser prefixes such as `Add`, `Fix`, `Refactor`, `Improve Perf`, `Update doc`, `Update ci` or `Update Dependencies`. Put issue references at the end.
- Review the diff, including generated changes. Build, run tests, check packaging and AOT, and update docs before submitting.
- A push to a version tag is a release operation. Do not tag, publish or push without authorization and passing coverage and consumer checks. Use dotnet-releaser and NuGet trusted publishing, never long-lived NuGet tokens.

## Local References

The generator uses published NuGet packages by default. From the repository root, run `sh eng/check-generated.sh` with the macOS 26.5 SDK. Only for upstream development, check out `../CppAst.NET` and `../CppAst.CodeGen` beside Pomme and pass `-p:UseLocalCppAst=true` to `dotnet build` or `dotnet run` for the generator. Keep paths relative to the project, not the user profile. The C consumer is in `../XenoAtom/XenoAtom.Interop` relative to the repository root. Verify the released dependency path again before shipping.
