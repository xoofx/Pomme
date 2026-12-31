# Pomme user guide

## Calling conventions and ownership

Pomme targets plain `net11.0` with disabled runtime marshalling. Frameworks are static classes in the `Pomme` namespace. C names are retained; Objective-C selector components become PascalCase method names. For example, `substringWithRange:` becomes `SubstringWithRange`. Properties are represented by their native accessor methods. Class methods are static. A class method on a protocol receives the implementing class explicitly.

- **Raw objects are borrowed pointer values.** A zero handle is nil. A struct copy, protocol view or superclass view neither retains nor releases. Check a handle before use: nil is not a general substitute for a valid receiver, especially for aggregate returns.
- Follow the native API's ownership rules. Normally, `alloc`, `new`, `copy` and `mutableCopy` transfer a reference. Use the result of `init`, which can replace the receiver. Balance ownership with `ObjCRuntime.objc_release`. Retain borrowed objects before escaping their owner's lifetime. Explicit ownership annotations in Apple's API take precedence.
- Use `using var pool = new AutoreleasePool();` on each calling thread. Never copy a pool, dispose pools out of order or carry one across an `await`. `NSString.FromUtf8` copies the input and returns an autoreleased object, or nil for invalid UTF-8. `ToString` copies UTF-16 to a managed string, mapping nil to the empty string.
- The raw layer does not schedule work on the main thread. Respect AppKit's main-thread contract. An NSError out pointer and a thrown NSException are different: no catch boundary for NSException is provided. Validate arguments and state **before** calling native code.

## Protocols, categories and callbacks

Concrete value types expose direct superclass and protocol views, not a boxed interface hierarchy. Use `text.AsNSObject.AsNSObjectProtocol` for NSObject protocol messages. A category from another framework lives with that framework: `text.AsAppKit().AsNSPasteboardWritingProtocol` needs Pomme.AppKit. The view conversion is not a runtime conformance check.

```csharp
using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return;
using var pool = new AutoreleasePool();
var text = Foundation.NSString.FromUtf8("pomme"u8);
var receiver = text.AsNSObject.AsNSObjectProtocol;
if (receiver.CanInvoke_DebugDescription())
    Console.WriteLine(receiver.DebugDescription().ToString());
```

Check optional selectors with their generated `CanInvoke_` methods. Use `RespondsToSelector` and `ConformsToProtocol` for dynamic checks. A class can adopt multiple protocols. [FrameworkTests](../src/Pomme.Tests/FrameworkTests.cs) registers a native subclass with a managed `UnmanagedCallersOnly` implementation. Its native type encoding and function pointer signature must agree. Managed exceptions must never escape a native callback.

`ObjCBlock` owns one copied native block for **void (^)(void)** only. Use `WithHandle` for the duration of a call; the receiver must copy the block if it escapes. Dispose the managed owner even if the native receiver took a copy. Inspect `Exception` after completion. Do not pass an async lambda. Creating a block allocates managed and native state; reusing one with a static delegate and explicit state avoids a closure per call. For Metal scheduling and completion, create a reusable `Metal.MTLCommandBufferHandler` and register it with `AddScheduledHandler` or `AddCompletedHandler` before committing. Its argument is a borrowed command buffer protocol view. Inspect the handler's `Exception` after completion. Other block signatures remain raw pointers; never pass a parameterless block where an argument is required.

## Metal compute

```csharp
using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return;
using var pool = new AutoreleasePool();
using var device = Metal.CreateSystemDefaultDevice();
if (device.IsNull) return;
using var library = device.CreateLibrary("""
    #include <metal_stdlib>
    using namespace metal;
    kernel void fill(device uint* data [[buffer(0)]], uint i [[thread_position_in_grid]])
    {
        data[i] = i + 1;
    }
    """u8, out var diagnostics);
using var function = library.CreateFunction("fill"u8);
using var pipeline = device.CreateComputePipelineState(function);
using var buffer = device.CreateSharedBuffer(32 * sizeof(uint));
using var queue = device.CreateCommandQueue();
using var command = queue.CreateCommandBuffer();
using (var encoder = command.CreateComputeCommandEncoder())
{
    encoder.SetComputePipelineState(pipeline);
    encoder.SetBuffer(buffer, 0, 0);
    encoder.DispatchThreadgroups(new(1, 1, 1), new(32, 1, 1));
    encoder.EndEncoding();
}
command.Commit();
command.WaitUntilCompleted();
Console.WriteLine(buffer.AsSpan<uint>()[31]); // 32
```

Owned compute wrappers implement `IDisposable`. Dispose exactly once, not once per struct copy. Buffer spans borrow shared memory and must not outlive the buffer or race GPU access. Keep resources on the same device. Shader compilation here is Metal's runtime compilation of MSL, **not** a C# shader compiler or an offline metallib toolchain.

## Build and verify

From the repository root on Apple silicon:

```sh
(cd src && dotnet build -c Release && dotnet test -c Release --no-build && dotnet pack -c Release --no-build)
xcrun --sdk macosx clang -target arm64-apple-macos26.0 -fblocks -fsyntax-only eng/abi.m
sh eng/check-aot.sh
```

The ABI file is a compile-only reference, not a runtime dependency. The NativeAOT check executes a Foundation-only consumer and inspects its compiler map and strings for unrelated bindings. It is not a guarantee about every possible consumer. Tests measure **managed allocations on the calling thread after warm-up**, not native allocations, initial framework loading, block creation, exceptions or explicit string conversions. Metal integration tests require a GPU; an inconclusive test does not verify that path.

## Generation and coverage

The checked-in output uses local changes in the sibling repositories `../CppAst.NET` and `../CppAst.CodeGen` (ClangSharp 23.1.5, .NET 10). The solution builds from an ordinary checkout using published generator dependencies. Until those dependencies ship declaration metadata, the NuGet-only generator is preview-only: it cannot reproduce availability filtering or export symbol identities. **Regenerate in a clean temporary directory** and compare before replacing files.

```sh
export SDKROOT=/Library/Developer/CommandLineTools/SDKs/MacOSX26.5.sdk
mkdir -p tmp
(cd src && dotnet run -c Release --project Pomme.CodeGen -p:UseLocalCppAst=true -- ../tmp/generated ../tmp/bindings.tsv)
diff -qr src/generated tmp/generated
dotnet run -c Release --project eng/SdkInventory -- --sdk "$SDKROOT" \
    --target arm64-apple-macos26.0 --framework Metal --framework Foundation \
    --bindings tmp/bindings.tsv --output tmp/inventory.json
```

The comparison intentionally returns **2** for unmatched declarations. See [SDK inventory](../eng/SdkInventory/README.md) for the distinction between symbol matching, ABI correctness and runtime verification. `src/generated/unsupported.tsv` records skips from the imported headers, including target-unavailable declarations. It is not an exhaustive inventory.

The importer reads Objective-C runtime headers and same-name public framework umbrella headers, not every header. DriverKit requires C++, Kerberos conflicts with GSS, Tk needs X11 search paths, and CoreHaptics requires separate handling of unavailable AVAudioSession declarations. Nested frameworks are currently grouped under their outer framework. Swift-only interfaces, most macros, standalone Darwin headers, variadic calls, some inline functions, unions, bitfields and vector signatures remain incomplete. Some pointer types are opaque, protocol intersections lose specificity and lightweight generics are erased. Check availability and the framework exporting each symbol before depending on an untested call.

[SDK audit and outstanding release gates](coverage.md) · [Runtime design and primary sources](runtime.md)
