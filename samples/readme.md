# Pomme samples

Run from the repository root on Apple silicon, macOS 26 or later, with .NET 11 and Apple Command Line Tools. The samples reference the source projects. The sample [build target](Directory.Build.targets) imports the static exception bridge for NativeAOT; NuGet consumers get it automatically.

## Solstice

```sh
dotnet run -c Release --project samples/Solstice
```

![Solstice window content rendered by AppKit and Metal](../img/Solstice.jpg)

Drag the **Sun position** slider, switch between dawn and dusk, or reset the scene. Return toggles the palette. Close the window or press Command-Q to exit.

- [Studio.cs](Solstice/Studio.cs) creates an AppKit application, window, menu and native controls on the main thread. A registered Objective-C action carries the sender back into .NET. It records the sender only; rendering happens after the callback returns.
- [Landscape.metal](Solstice/Landscape.metal) is a Metal Shading Language kernel embedded in the executable. It writes opaque RGBA pixels into a shared GPU buffer.
- [Landscape.cs](Solstice/Landscape.cs) compiles the shader once, submits work on changes, waits for completion and copies pixels into Core Foundation storage owned by the image provider. A Core Graphics image then feeds either AppKit or ImageIO.

This is a small, single-window editor, **not** a continuous rendering architecture. Synchronous readback and copying are intentional for clarity. For animation, use direct presentation through MetalKit or a Metal layer and do not block the UI thread waiting for each frame.

```sh
# Exercise real window creation, target/action, palette pixels, reset and close.
# Optionally save the window's content view, without capturing the desktop.
dotnet run -c Release --project samples/Solstice -- --check preview.png

# No window: render a 1536 × 768 image, encode as PNG and decode to verify the dimensions.
dotnet run -c Release --project samples/Solstice -- --render landscape.png
```

Both filenames are optional. Existing files are never overwritten. Both modes require a GPU; only the window needs a logged-in GUI session.

## MetalWindows

```sh
dotnet run -c Release --project samples/MetalWindows
dotnet run -c Release --project samples/MetalWindows -- --check
```

Open two independent, resizable windows. Click a viewport to send a pulse. Press **Space** to pause animation, **P** to change palette or **R** to reset. Close either window to keep the other running, or press Command-Q to quit.

- [Renderer.cs](MetalWindows/Renderer.cs) renders an embedded [shader](MetalWindows/Viewport.metal) directly into each layer's drawable. GPU completion returns an in-flight slot; presentation has its own callback. Neither needs pixel readback.
- [NativeBridge.cs](MetalWindows/NativeBridge.cs) connects AppKit delegates, controls and responder events to their windows. The event loop drains managed actions after the native callbacks return.
- [MetalWindow.cs](MetalWindows/MetalWindow.cs) updates backing-pixel sizes and accessibility values. `--check` exercises both windows, input, resizing, callbacks and independent close. It checks accessibility properties, not a VoiceOver session or a display-scale transition.

## Smaller examples

Each executable checks its native results and exits nonzero on failure.

| Project | Demonstrates |
| --- | --- |
| [HelloPomme](HelloPomme/Program.cs) | Autorelease scope, Unicode and NSString length. Minimal NativeAOT consumer. |
| [FoundationJson](FoundationJson/Program.cs) | NSData, JSON serialization, dictionary views, typed array enumeration and ordinary NSError handling. |
| [OperationQueue](OperationQueue/Program.cs) | NSBlockOperation, native execution dependencies, callback failures and worker pools. |
| [ScriptHost](ScriptHost/Program.cs) | Passing an NSString to JavaScriptCore, reading object properties and handling a JS exception. |
| [MetalCompute](MetalCompute/Program.cs) | Compiling a moving-average kernel, reading shared buffers, checking a completion handler and comparing 1,003 GPU results with the CPU. |

```sh
dotnet run -c Release --project samples/FoundationJson
dotnet run -c Release --project samples/OperationQueue
dotnet run -c Release --project samples/ScriptHost
dotnet run -c Release --project samples/MetalCompute
```

## Verification

```sh
sh eng/check-samples.sh cpu   # CPU samples on both runtimes; only build the three GPU samples
sh eng/check-samples.sh gpu   # Add GPU compute and offscreen PNG round trip
sh eng/check-samples.sh all   # Also exercise both window samples on both runtimes
```

The runner publishes each executed sample as a native arm64 executable and runs it separately from CoreCLR. A missing Metal device exits 77 in a requested GPU run, not success. Hosted CI uses CPU mode. Use the full check on a Mac with a GPU and a desktop before release.

See the [application readiness assessment](../doc/applications.md) and [ownership rules](../doc/readme.md).
