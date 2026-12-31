# Runtime decisions

Pomme targets plain .NET 11. No Mono embedding API, Objective-C companion library or macOS workload is required for the currently tested calls.

## What .NET changes

- [.NET 10 runtime changes](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-10/runtime) improve NativeAOT type preinitialization. [Typed GC handles](https://devblogs.microsoft.com/dotnet/performance-improvements-in-net-10/) are useful for callback ownership, but cannot eliminate a native block's copy and disposal obligations.
- [.NET 11 runtime changes](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) include NativeAOT interface dispatch improvements, runtime async and crash diagnostics. None substitutes for matching a method's ABI. Concrete structs and non-generic calls avoid boxing and a family of generic dispatch instantiations.
- [CoreCLR on iOS and Mac Catalyst](https://github.com/dotnet/docs-maui/blob/main/docs/macios/interpreter.md) uses ReadyToRun and interpreter support. This differs from [NativeAOT publication](https://learn.microsoft.com/en-us/dotnet/maui/deployment/nativeaot), where reachability is settled ahead of time. Passing CoreCLR tests alone is insufficient.
- Apple's .NET workloads moved registration work out of runtime lookup. The [managed static registrar](https://github.com/dotnet/macios/blob/main/docs/managed-static-registrar.md) illustrates generating unmanaged entry points instead of relying on Mono metadata tokens. Pomme likewise uses explicit reverse calls, but does not implement a managed peer registrar.

## ABI and lifetime

[Apple's calling convention guidance](https://developer.apple.com/documentation/apple-silicon/addressing-architectural-differences-in-your-macos-code) requires the correct function type for each message. Pomme emits a fixed function pointer signature per selector, not a single variadic dispatcher. It does not assume that Intel structure return rules or SIMD calling conventions match Apple silicon. Structured storage with the correct byte size is necessary, not sufficient, for a correct by-value call.

Each framework library is loaded on demand and remains loaded while its classes and function addresses can be used. The runtime shares the message sender. Selector and export cache slots are isolated so the NativeAOT compiler can remove unused slots even on a reachable type. The test in `eng/check-aot.sh` checks representative dead selectors. The ABI checks in `eng/abi.m` verify selected record layouts with Apple Clang.

Pomme does not trace native retain graphs. It exposes explicit ownership and follows the [Clang block ABI](https://clang.llvm.org/docs/Block-ABI-Apple.html) for managed captures. Native code must copy an escaping block. The managed trampoline records an exception rather than unwinding into native code. A copied block can outlive its original managed owner.

## Where a shim may be necessary

- [Exception marshalling](https://learn.microsoft.com/en-us/dotnet/ios/advanced-concepts/exception-marshaling): CoreCLR cannot safely use Mono's cross-runtime unwinding modes. Translating an Objective-C exception needs an Objective-C catch boundary around the native call. A C# catch around a raw message send is not a replacement.
- [ObjectiveCMarshal.Initialize](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.objectivec.objectivecmarshal.initialize): integrated GC tracking needs truly native callbacks. A managed method decorated with `UnmanagedCallersOnly` is still managed code. This is separate from callbacks during ordinary native execution.
- Varargs, special vectors and non-exported inline functions require explicit handling. Prefer tested managed equivalents for simple helpers, as in Metal. Use a compiler-built adapter only for an ABI that cannot otherwise be represented and verified. Do not silently substitute an integer for an unknown by-value type.
