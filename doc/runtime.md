# Runtime decisions

Pomme targets plain .NET 11. The managed packages do not use Mono embedding APIs or the Apple .NET workload. They require a small Objective-C exception bridge, supplied in the base package.

## What .NET changes

- [.NET 10 runtime changes](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-10/runtime) improve NativeAOT type preinitialization. [Typed GC handles](https://devblogs.microsoft.com/dotnet/performance-improvements-in-net-10/) are useful for callback ownership, but cannot eliminate a native block's copy and disposal obligations.
- [.NET 11 runtime changes](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) include NativeAOT interface dispatch improvements, runtime async and crash diagnostics. None substitutes for matching a method's ABI. Concrete structs and non-generic calls avoid boxing and a family of generic dispatch instantiations.
- [CoreCLR on iOS and Mac Catalyst](https://github.com/dotnet/docs-maui/blob/main/docs/macios/interpreter.md) uses ReadyToRun and interpreter support. This differs from [NativeAOT publication](https://learn.microsoft.com/en-us/dotnet/maui/deployment/nativeaot), where reachability is settled ahead of time. Passing CoreCLR tests alone is insufficient.
- The .NET Apple workloads moved registration work out of runtime lookup. The [managed static registrar](https://github.com/dotnet/macios/blob/main/docs/managed-static-registrar.md) illustrates generating unmanaged entry points instead of relying on Mono metadata tokens. Pomme likewise uses explicit reverse calls, but does not implement a managed peer registrar.

## ABI and lifetime

[Apple's calling convention guidance](https://developer.apple.com/documentation/apple-silicon/addressing-architectural-differences-in-your-macos-code) requires the correct function type for each message. Pomme generates fixed native prototypes, not a variadic dispatcher. Pointer-sized Objective-C handles use a single native word at the managed boundary. Enums use their underlying integer type. Aggregate arguments and results keep their field structure; Clang checks size, alignment and offsets against the parser's SDK layout. It does not assume that Intel structure return rules or SIMD calling conventions match Apple silicon. Structured storage with the correct byte size is necessary, not sufficient, for a correct by-value call.

Each framework library is loaded on demand and remains loaded while its classes and function addresses can be used. Selector and export cache slots are isolated so the NativeAOT compiler can remove unused slots even on a reachable type. The test in `eng/check-aot.sh` checks representative dead selectors. The ABI checks in `eng/abi.m` verify selected record layouts with Apple Clang.

Pomme does not trace native retain graphs. It exposes explicit ownership and follows the [Clang block ABI](https://clang.llvm.org/docs/Block-ABI-Apple.html) for managed captures. Native code must copy an escaping block. The managed trampoline records an exception rather than unwinding into native code. A copied block can outlive its original managed owner.

## Exception boundary

[Cross-runtime unwinding](https://learn.microsoft.com/en-us/dotnet/ios/advanced-concepts/exception-marshaling) is not a supported CoreCLR recovery strategy. A managed catch around raw `objc_msgSend` is too late. Pomme does not register process-wide message callbacks. `ObjectiveCMarshal.SetMessageSendPendingException` concerns message-send P/Invokes, not indirect function-pointer calls and arbitrary C functions.

1. The generated C# method resolves the selector or C export lazily. It calls a typed P/Invoke shared by matching arm64 signatures. There is no runtime switch, callback into managed code for normal dispatch, or fallback to an unguarded send.
2. [Generated Objective-C](../src/generated/Dispatch.gen.m) invokes the function or `objc_msgSend` inside `@try`. Successful calls return a null error and write the result into caller-owned storage. Nil aggregate receivers get zeroed storage, including indirect returns.
3. On an Objective-C throw, [the native catch](../src/native/PommeException.m) holds one reference through catch cleanup. It copies UTF-16 diagnostics and balances the hold under a separate guard, so the final release does not run inside the unwinder. It preserves partial results if formatting fails. The snapshot belongs to one call: no shared last-error slot, thread-local state or Objective-C object escapes. A foreign throw (for example C++ through a native entry point) uses a separate catch-all and reports `ForeignException` without inspecting the foreign payload.
4. [ObjCException](../src/Pomme/ObjCRuntime/ObjCException.cs) copies diagnostics into managed strings and frees the snapshot in a finally block before throwing. Pomme block callbacks catch managed failures before returning to their native callers. Retain, release, autorelease, allocation and pool operations also use the protected C path.

A catch covers only synchronous Objective-C throws within that native frame. It is not a signal handler, an assertion handler, or a mechanism to unwind through managed callbacks. Native work that raises on a different thread needs its own boundary. Interop through user-supplied pointers, loading a library and the platform's own initialization are not general-purpose sandboxes. Code that terminates inside an exception runtime (for example a broken custom release implementation that throws during native unwinding) cannot be recovered by this boundary. A caught exception does not restore mutable native state.

## Cost and deployment

The 26.5 output shares 4,514 native signatures across generated Objective-C and C calls. The dylib contains the complete surface but does not eagerly load the target frameworks. The NuGet `buildTransitive` target links the archive with `DirectPInvoke` and dead stripping for macOS arm64 NativeAOT publication. `eng/check-aot.sh` inspects the actual executable's symbols in addition to the compiler map. `eng/check-package.sh` exercises both deployments and fails if a missing native bridge silently disables protection.

Use `sh eng/measure-dispatch.sh` for a local comparison. It alternates warmed `NSString.Length()` batches and a best-case raw function-pointer baseline with a pre-resolved selector, reporting the median of nine million-call samples per path. The guarded number includes the generated selector-cache lookup. This is a microbenchmark, not a latency guarantee. Only the benchmark calls the raw dispatcher; the packages do not expose an unchecked mode.

## Other native boundaries

- [ObjectiveCMarshal.Initialize](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.objectivec.objectivecmarshal.initialize): integrated GC tracking needs truly native callbacks. A managed method decorated with `UnmanagedCallersOnly` is still managed code. This is separate from callbacks during ordinary native execution.
- Varargs, special vectors and non-exported inline functions require explicit handling. Prefer tested managed equivalents for simple helpers, as in Metal. Use a compiler-built adapter only for an ABI that cannot otherwise be represented and verified. Do not silently substitute an integer for an unknown by-value type.
