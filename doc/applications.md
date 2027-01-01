# Application readiness and iOS scope

## macOS: what the applications verify

[Solstice](../samples/Solstice) shows that the bindings compose into a working native application: AppKit handles a real window and controls, a managed action receives user input, Metal generates the image, Quartz Core clips the preview, and Core Graphics and ImageIO export it. The [smaller samples](../samples/readme.md) exercise other parts independently. These are native calls, not proof that all declarations work.

[MetalWindows](../samples/MetalWindows) renders into independent `CAMetalLayer` drawables without copying pixels back to the CPU. The sample uses native application and window delegates, a custom responder view, menus, accessibility properties and separate notifications for command completion and drawable presentation.

### Measured on this checkout

On an Apple M4 running macOS 27.3 with .NET SDK 11.0.101, all seven sample executables ran on CoreCLR and as published arm64 NativeAOT binaries. The window check sent control actions and verified the image changed, reset and closed. Both runs decoded a 1536 × 768 PNG and matched all 1,003 moving-average outputs against the CPU. On each runtime, MetalWindows submitted 26 and 20 frames in two windows, received 46 presentation callbacks, resized both layers and closed the windows independently. The Metal compute sample checks zero managed bytes on the calling thread across eight warmed submissions on each runtime. Hosted macOS 26.7.3 arm64 CI also ran the native test suite and the isolated exception probes. These checks do not substitute for manual usability, VoiceOver or testing on the minimum 26.0 release.

The NativeAOT bridge already uses [direct P/Invoke](../src/native/Pomme.targets#L12). A local A/B test of the same protected `NSString.Length()` code with and without that import measured 5.62 ns versus 6.84 ns respectively (median of five process medians, nine batches of one million calls each). Both measured zero managed bytes after warmup. This compares the complete static and dynamic binding paths, not just one instruction, and does not predict application frame rates. Image snapshots, JSON conversion and constructing callbacks are not allocation-free.

### An independent application

[XenoAtom.UI](https://github.com/XenoAtom/XenoAtom.UI) is a UI framework with its own renderer. On a Mac it draws its windows with Metal through `Pomme`, `Pomme.Metal` and `Pomme.QuartzCore` 0.3.0, on CoreCLR and as NativeAOT programs. It does not use `Pomme.AppKit`, `Pomme.Frameworks` or `Pomme.Matter`.

### What still matters for rich applications

- **UI lifecycle.** Test text editing, assistive technologies, changes between display scales and application bundles. The samples use an explicit event pump, not a reusable app framework.
- **Rendering.** Measure frame pacing, memory use and synchronization over long runs. The bounded window test checks for real callbacks, not deadlines or every frame reaching the display.
- **API safety.** Raw C pointers, erased generic arguments and untyped block parameters put lifetime and signature decisions on callers. Disposing an owned Metal wrapper invalidates all copies, but callers must stop using borrowed protocol views and spans themselves. The protected bridge cannot repair an invalid pointer.
- **Coverage and distribution.** The [export audit](coverage.md#c-and-data-exports) checks all generated C symbols. It does not validate Objective-C selector availability or ownership. The generator uses published CppAst packages. Test the calls that your application uses. See [SDK audit](coverage.md).

## iOS: port the binding system, not the macOS assemblies

**Recommendation:** begin with a small .NET 11 iOS host and an independently generated Foundation + Metal slice. Use UIKit for the host lifecycle first. Prove a signed device build before investing in broad UIKit generation. Mac Catalyst is a distinct target, not a replacement for iOS testing.

The local SDK directory inventory found 134 of Pomme's 195 generated framework names in the iPhoneOS 18.4 SDK and 129 in the simulator SDK. Foundation, Metal, QuartzCore, CoreGraphics and ImageIO occur on both platforms. UIKit replaces AppKit. These are top-level name comparisons to macOS 26.5, **not** percentages of portable methods: a framework may expose different declarations or only stubs. The installed iOS SDKs are older than the intended iOS 26 baseline, the active command-line toolchain does not resolve `iphoneos`, and the .NET iOS workload is not installed. No simulator or device build was verified.

| Workstream | Reuse | Required changes and proof |
| --- | --- | --- |
| SDK importer | CppAst model, selector handling, ABI generator | Replace the [fixed macOS triple](../src/Pomme.CodeGen/Program.cs) with explicit device/simulator profiles. Recompute availability, framework ownership, partition references and symbol inventory against the matching iOS SDK. Keep AppKit and desktop-only exports out. |
| Runtime | Borrowed handles, explicit ownership, pools, blocks and exception snapshots | Replace the [macOS guard](../src/Pomme/ObjCRuntime/objc.extensions.cs) and assembly attributes with target-specific checks. Verify error translation, ABI and callback lifetime in both environments. Do not remove the guard just to make a build pass. |
| Native packaging | Bridge source and ABI checks, not macOS object files | Build separate arm64 iPhoneOS and iPhoneSimulator archives with the appropriate SDK and deployment target. Integrate with the .NET iOS native linker, select the correct slice, verify dead stripping and eliminate reliance on the macOS dylib. |
| App model | Commands, shader code and much of the compute logic | Use a .NET iOS host, UIApplication/UIScene lifecycle, UIWindow, view controller, touch controls and a Metal-capable view. Handle suspension/resume, safe areas, orientation, memory pressure and display scale. |
| Device tests | Existing sample checks and failure modes | Install a compatible Xcode and .NET iOS workload separately, provision a test device, then test simulator and signed device builds. Check CoreCLR and NativeAOT independently. Verify image output and GPU completion on a physical device. |

A small feasibility milestone is one UIKit screen with a label, a native callback that changes the scene, and a Metal result checked against the CPU. A production port additionally needs platform-specific API coverage, packaging, versioning and hardware CI. A full UIKit binding and Swift-only interfaces are separate workstreams, not prerequisites for that milestone.

### Planning estimate

Allow roughly **2–4 engineer-weeks** for that first signed device and simulator milestone with an existing .NET iOS host, current toolchain and provisioning in place. Budget **another 2–4 months** for a supported, deliberately limited UIKit + Foundation + Metal subset, including lifecycle tests and packaging. These are engineering estimates, not measured delivery dates. Re-estimate after the first device run; full iOS framework coverage and Swift-only APIs are outside both estimates.

### Primary references

- [Apple: managing the app life cycle](https://developer.apple.com/documentation/uikit/managing-your-app-s-life-cycle)
- [Microsoft: .NET iOS native build items](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-items)
- [Microsoft: iOS and Mac Catalyst NativeAOT deployment](https://learn.microsoft.com/en-us/dotnet/maui/deployment/nativeaot)
- [Microsoft: NativeAOT direct P/Invoke and static linking](https://github.com/dotnet/docs/blob/main/docs/core/deploying/native-aot/interop.md)
