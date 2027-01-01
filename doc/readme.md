# Pomme user guide

Start with the [runnable samples](../samples/readme.md), including the Solstice AppKit and Metal application. See [application readiness and iOS requirements](applications.md) for what is and is not validated, and [versions and compatibility](versioning.md) for what 1.x keeps and how to upgrade from 0.3.

## Choosing a package

Use `Pomme.Metal` for Metal and Core Graphics alone. Add `Pomme.QuartzCore` for `QuartzCore.CAMetalLayer`, `QuartzCore.CAMetalDrawableProtocol`, Core Video and IOSurface without AppKit. It brings in only `Pomme.Metal` and `Pomme`. The handle `CoreGraphics.IOSurfaceRef` stays in `Pomme.Metal`; the functions and property keys are on `IOSurface`.

For windows or controls, use `Pomme.AppKit`. It brings in `Pomme.QuartzCore` and `Pomme.CoreServices`.

Use `Pomme.CoreServices` for Core Services and Security. `Pomme` itself keeps the six types of these two frameworks that its own methods need: `SecTrustRef`, `SecIdentityRef`, `SSLProtocol`, `tls_protocol_version_t` and `AEDesc` are in `Foundation`, and `FSRef` is in `CoreFoundation`.

The package table in the [readme](../readme.md#-packages) says how much use each package has had. Keep all packages at the same version.

## Calling conventions and ownership

Pomme targets plain `net11.0` with disabled runtime marshalling. Frameworks are static classes in the `Pomme` namespace. C names are retained; Objective-C selector components become PascalCase method names. For example, `substringWithRange:` becomes `SubstringWithRange`. Properties are represented by their native accessor methods. Class methods are static. A class method on a protocol receives the implementing class explicitly.

**The names are Apple's**, so you can search for them in Apple's documentation. Enum values keep their full name, as in `MTLCommandBufferStatus.MTLCommandBufferStatusError`. A `using static` of the enum makes them short to write. Four rules complete this:

- A protocol has the suffix `Protocol`. `Metal.MTLTextureProtocol` is the protocol `MTLTexture`.
- Selectors that differ only in their colons are overloads: `setVertexBuffer:offset:atIndex:` and `setVertexBufferOffset:atIndex:` are both `SetVertexBufferOffsetAtIndex`.
- Where an overload is not possible, the second method has the prefix `Instance` or `Class`, such as `NSThread.InstanceThreadPriority()` beside the static `NSThread.ThreadPriority()`.
- `CanInvoke_` and the name of an optional method check whether an object has it.

In `Metal`, eight names without the suffix `Protocol` are not raw handles but owners that you dispose, such as `MTLDevice` and `MTLBuffer`. See [Metal compute](#metal-compute).

- **Raw objects are borrowed pointer values.** `IsNull` tests for nil. `==` compares pointer identity, not contents; use `IsEqualToString` for native string equality. A struct copy, protocol view or superclass view neither retains nor releases. Check a handle before use: nil is not a general substitute for a valid receiver, especially for aggregate returns.
- Follow the native API's ownership rules. Normally, `alloc`, `new`, `copy` and `mutableCopy` transfer a reference. Use the result of `init`, which can replace the receiver. Balance ownership with `ObjCRuntime.objc_release`. Retain borrowed objects before escaping their owner's lifetime. Explicit ownership annotations in Apple's API take precedence.
- Use `using var pool = new AutoreleasePool();` on each calling thread. Never copy a pool, dispose pools out of order or carry one across an `await`. `NSString.FromUtf8`, `FromUtf16` and `FromString` copy into autoreleased storage. Invalid UTF-8 or a null managed string gives nil. `TryCopyTo` writes UTF-16 into your span without allocating. `ToString` creates a managed string, mapping nil to the empty string.
- The raw layer does not schedule work on the main thread. Respect AppKit's main-thread contract. Validate arguments and state **before** calling native code.

Use `NSOperationQueue.New()` for an owned, default-initialized queue. For classes that require a designated initializer, use `NSWindow.Alloc().InitWithContentRectStyleMaskBackingDefer(...)` as in [Solstice](../samples/Solstice/Studio.cs). A factory's presence does not mean the default initializer is appropriate.

### Opaque C pointers

A typed C reference such as `CFDataRef` stores a pointer, not the contents of the private struct. For handles implementing `CoreFoundation.ICFTypeRef`, `CFRetain` returns the same handle type and `CFRelease` balances one owned reference. Neither needs an unsafe context. Both reject a null handle. `CoreGraphics.CGColorSpaceRelease` also accepts a null color space.

```csharp
using static Pomme.CoreFoundation;

var data = CFDataRef.Create("Pomme"u8); // Copies the input; caller owns the result.
if (data.IsNull) throw new InvalidOperationException();
try { Console.WriteLine(data.AsSpan().Length); } // Borrowed, no copy.
finally { CFRelease(data); }
```

A span over mutable data becomes invalid on mutation or release. A cast from `void*` does not validate the pointer. See [Landscape](../samples/Solstice/Landscape.cs) for a full Core Graphics and ImageIO round trip.

Core Video keys and string values such as `CoreVideo.kCVImageBufferYCbCrMatrixKey` and `CoreVideo.kCVImageBufferYCbCrMatrix_ITU_R_709_2` are borrowed `CFStringRef` values. Do not release them.

### Objective-C weak references

Use `ObjCWeakReference` to observe a live object without retaining it. Keep the target alive until the constructor returns. Each successful load gives you a **separate owned reference**, even if another thread immediately disposes the weak slot:

```csharp
using var weak = new ObjCWeakReference(target);
// Later, on a thread where you may use the target:
if (weak.TryGetRetained(out var value))
{
    try { Console.WriteLine(new ObjCRuntime.NSObjectProtocol(value.Handle).Class()); }
    finally { ObjCRuntime.objc_release(value); }
}
```

A deallocated target returns false and nil. Loading after disposal throws `ObjectDisposedException`. The helper owns stable native storage and unregisters it before freeing it. For caller-owned storage, pair `objc_initWeak` with `objc_destroyWeak` at the same address. Never copy or relocate the slot. Unlike `objc_loadWeak`, `objc_loadWeakRetained` does not autorelease its result.

## Native exceptions

Generated Objective-C messages and C function calls pass through the packaged native boundary. An ordinary failure reported through an `NSError**` remains an ordinary return value and out parameter. If a call raises an Objective-C exception instead, Pomme throws a managed `ObjCException` after the native catch has completed:

```csharp
try
{
    var character = text.CharacterAtIndex(index);
    Console.WriteLine((char)character);
}
catch (ObjCException ex)
{
    Console.Error.WriteLine($"{ex.Operation} raised {ex.Name}: {ex.Reason}");
    Console.Error.WriteLine(ex.NativeStackTrace);
    throw;
}
```

The diagnostic strings remain valid after the autorelease pool drains. `Operation` identifies the entry selector or C export, not necessarily the nested operation that failed. The native stack is optional. Do not rely on exact reason text or assume different implementations raise the same exception name.

**Containment protects the managed stack, not native state.** Do not reuse a failed receiver or assume output buffers were untouched. Native code can abort, access invalid memory or raise on another thread outside the call. A managed exception must never leave a reverse callback; `ObjCBlock` records it, including a translated exception from a nested call. See [runtime design](runtime.md) for limits.

## Protocols, categories and callbacks

Concrete value types expose direct superclass and protocol views, not a boxed interface hierarchy. `NSObject` subclasses also expose `AsNSObject` and `AsNSObjectProtocol` directly. A category from another framework lives with that framework: `text.AsAppKit().AsNSPasteboardWritingProtocol` needs Pomme.AppKit. The view conversion is not a runtime conformance check.

```csharp
using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return;
using var pool = new AutoreleasePool();
var text = Foundation.NSString.FromUtf8("pomme"u8);
var receiver = text.AsNSObjectProtocol;
if (receiver.CanInvoke_DebugDescription())
    Console.WriteLine(receiver.DebugDescription().ToString());
```

Check optional selectors with their generated `CanInvoke_` methods. Use `RespondsToSelector` and `ConformsToProtocol` for dynamic checks. A class can adopt multiple protocols. [FrameworkTests](../src/Pomme.Tests/FrameworkTests.cs) registers a native subclass with a managed `UnmanagedCallersOnly` implementation. Its native type encoding and function pointer signature must agree. Managed exceptions must never escape a native callback.

### Choosing a block

Use the exact native signature. Creating a handler allocates managed and native state. Reuse it for repeated calls. Arguments are borrowed during the callback; callbacks must be synchronous, never async lambdas. Inspect `Exception` after completion: the first failure is recorded instead of unwinding through native code.

| Native operation | Handler and lifetime |
| --- | --- |
| `void (^)(void)` | `ObjCBlock.WithHandle` lends a pointer for one call. The receiver must copy it if it escapes. |
| [Array enumeration](../samples/FoundationJson/Program.cs) | `NSArrayEnumerationHandler` receives the object, index and `ref bool stop`. Set it to true to stop. Concurrent enumeration may already have other callbacks in flight. |
| Notification delivery | `NSNotificationHandler` receives a notification. A nil queue runs on the posting thread. Posting to another queue can block; don't suspend it or hold a lock the callback needs. |
| Command scheduling or completion | Both `MTLCommandBufferProtocol` and `MTLCommandBuffer` accept `MTLCommandBufferHandler` in `AddScheduledHandler` and `AddCompletedHandler`. The callback receives a borrowed protocol view on a Metal thread. |
| [Drawable presentation](../samples/MetalWindows/Renderer.cs) | Register `MTLDrawablePresentedHandler` before presenting. GPU completion is not a presentation notification. |

Create one handler per renderer and reuse it across frames. Register it before `Commit()`; Metal holds a copy even if you dispose the handler before committing. Reusing the handler and invoking its block allocate no managed memory after warm-up, apart from work your callback does. Synchronize shared state and keep it valid through the last callback. See [MetalCompute](../samples/MetalCompute/Program.cs).

Disposal releases the caller's block, not the receiver's native copies. Remove observers explicitly:

```csharp
var center = Foundation.NSNotificationCenter.DefaultCenter();
var name = Foundation.NSString.FromString("Example.Changed");
using var handler = new Foundation.NSNotificationHandler(note => Console.WriteLine(note.Name()));
var token = center.AddObserverForNameObjectQueueUsingBlock(name, default, default, handler);
try
{
    center.PostNotificationNameObject(name, default);
    if (handler.Exception != null) throw new InvalidOperationException("Observer failed", handler.Exception);
}
finally { center.RemoveObserver(token); }
```

Other block signatures remain raw pointers. Never substitute a parameterless block for a callback that takes arguments.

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
} // Dispose ends encoding. Do not separately end the raw protocol view.
command.Commit();
command.WaitUntilCompleted();
Console.WriteLine(buffer.AsSpan<uint>()[31]); // 32
```

Owned compute wrappers implement `IDisposable`. Copies share one release: disposing any copy clears every copy's `Handle`. Do not race disposal with use. Metal aborts the process when a command buffer is committed, or gets a second encoder, while an encoder is open. The command owner throws `InvalidOperationException` instead, but it does not see an encoder made through a raw view. Use `device.AsProtocol.Name()` to call the raw API without transferring ownership. A previously borrowed view stays a pointer after disposal, not a live object.

Owners allocate shared state at creation. Sequential command and encoder creation reuses that state after warmup; overlapping lifetimes may allocate. Raw protocol handles never allocate ownership state. Buffer spans borrow shared memory and must not outlive the buffer or race GPU access. Keep resources on the same device. Shader compilation here is Metal's runtime compilation of MSL, **not** a C# shader compiler or an offline metallib toolchain.

## Build and verify

Building from source requires Apple Clang and the macOS SDK (Command Line Tools or Xcode). NuGet includes `libPommeNative.dylib` for CoreCLR and links a static archive for `dotnet publish -r osx-arm64 -p:PublishAot=true`. No runtime compilation or fallback to raw dispatch occurs. Keep all Pomme packages at the same version. Direct project references copy the dylib; to statically link a source checkout, explicitly import [Pomme.targets](../src/native/Pomme.targets) as in [the samples](../samples/Directory.Build.targets).

From the repository root on Apple silicon:

```sh
(cd src && dotnet build -c Release && dotnet test -c Release --no-build && dotnet pack -c Release --no-build)
xcrun --sdk macosx clang -target arm64-apple-macos26.0 -fblocks -fsyntax-only eng/abi.m
sh eng/check-aot.sh
sh eng/check-exceptions.sh
sh eng/check-package.sh
ruby eng/check-names.rb
sh eng/measure-dispatch.sh
sh eng/check-samples.sh all
```

The ABI file is a compile-only reference, not a runtime dependency. [Exception probes](../eng/ExceptionProbe/README.md) run intentionally failing operations in child processes. The package probe rejects mixed runtime dependencies, runs a local feed consumer on both runtimes and checks that a missing bridge fails closed. The NativeAOT check executes a Foundation-only consumer and inspects its compiler map and strings for unrelated bindings. It is not a guarantee about every possible consumer. The name check compares the generated bindings with those of the last release tag and fails when a name calls something else. Tests measure **managed allocations on the calling thread after warm-up**, not native allocations, initial framework loading, block creation, exceptions or explicit string conversions. Metal integration tests require a GPU; an inconclusive test does not verify that path.

## Generation and coverage

The generator restores CppAst.CodeGen 0.30.0, CppAst 0.27.0 and ClangSharp 23.1.5 from NuGet. No sibling checkout is required. Run `sh eng/check-generated.sh` to compare two clean generations and their manifests against the shipped bindings, or use these steps to keep an inventory. Regeneration uses Ruby's standard YAML library to read the SDK's text stubs. Neither CppAst nor Ruby is a runtime dependency. **Regenerate in a clean temporary directory** and compare before replacing files.

```sh
export SDKROOT="$(xcrun --sdk macosx26.5 --show-sdk-path)"
mkdir -p tmp
(cd src && dotnet run -c Release --project Pomme.CodeGen -- ../tmp/generated ../tmp/bindings.tsv)
diff -qr src/generated tmp/generated
dotnet run -c Release --project eng/SdkInventory -- --sdk "$SDKROOT" \
    --target arm64-apple-macos26.0 --framework Metal --framework Foundation \
    --bindings tmp/bindings.tsv --output tmp/inventory.json
```

The comparison intentionally returns **2** for unmatched declarations. See [SDK inventory](../eng/SdkInventory/README.md) for the distinction between symbol matching, ABI correctness and runtime verification. `src/generated/unsupported.tsv` records skips from the imported headers, including target-unavailable declarations. It is not an exhaustive inventory.

The importer reads Objective-C runtime headers and same-name public framework umbrella headers, not every header. DriverKit requires C++, Kerberos conflicts with GSS, Tk needs X11 search paths, and CoreHaptics requires separate handling of unavailable AVAudioSession declarations. Nested frameworks are currently grouped under their outer framework. Swift-only interfaces, most macros, standalone Darwin headers, variadic calls, some inline functions, unions, bitfields and vector signatures remain incomplete. Some pointer types are opaque, protocol intersections lose specificity and lightweight generics are erased. Check availability and the framework exporting each symbol before depending on an untested call.

[SDK audit and known gaps](coverage.md) · [Versions and compatibility](versioning.md) · [Runtime design and primary sources](runtime.md)
