# Pomme [![ci](https://github.com/xoofx/Pomme/actions/workflows/ci.yml/badge.svg)](https://github.com/xoofx/Pomme/actions/workflows/ci.yml) [![NuGet](https://img.shields.io/nuget/v/Pomme.svg)](https://www.nuget.org/packages/Pomme/)

<img align="right" width="160" height="160" alt="Pomme" src="https://raw.githubusercontent.com/xoofx/Pomme/main/img/Pomme.png">

Pomme provides **low-level bindings for high-performance native macOS applications in C#**. Open an AppKit window, run a Metal shader or call Foundation from a plain .NET 11 project.

Work directly with native value types, pointers and Objective-C handles. You decide when to retain, release and copy. Pomme does not mirror the Cocoa class hierarchy with managed objects.

**[User guide](https://github.com/xoofx/Pomme/blob/main/doc/readme.md)** · [Samples](https://github.com/xoofx/Pomme/blob/main/samples/readme.md) · [Versions](https://github.com/xoofx/Pomme/blob/main/doc/versioning.md) · [SDK coverage](https://github.com/xoofx/Pomme/blob/main/doc/coverage.md)

## ✨ Features

- **[AppKit](https://github.com/xoofx/Pomme/blob/main/samples/Solstice/Studio.cs)** — windows, menus, sliders and buttons with native actions that call back into C#.
- **[Metal](https://github.com/xoofx/Pomme/blob/main/samples/MetalCompute/Program.cs)** — compile Metal Shading Language source, build compute pipelines, share buffers through `Span<T>` and receive completion notifications.
- **[Metal presentation](https://github.com/xoofx/Pomme/tree/main/samples/MetalWindows)** — draw directly into two resizable AppKit windows with independent input, accessibility and presentation callbacks.
- **[Core Graphics and ImageIO](https://github.com/xoofx/Pomme/blob/main/samples/Solstice/Landscape.cs)** — turn GPU output into an AppKit image or encode it as a PNG.
- **[Foundation](https://github.com/xoofx/Pomme/blob/main/samples/FoundationJson/Program.cs)** — work with Unicode strings, native collections, JSON and `NSError` results.
- **[JavaScriptCore](https://github.com/xoofx/Pomme/blob/main/samples/ScriptHost/Program.cs)** — pass Foundation objects to a script and read its results in C#.
- **[Objective-C interop](https://github.com/xoofx/Pomme/blob/main/doc/readme.md#protocols-categories-and-callbacks)** — pointer-sized handles, explicit class and protocol views, category methods, optional selector checks and copied blocks.
- **[Exception containment](https://github.com/xoofx/Pomme/blob/main/doc/readme.md#native-exceptions)** — a native bridge translates synchronous Objective-C exceptions to `ObjCException` before they reach managed frames.
- **[CoreCLR and NativeAOT](https://github.com/xoofx/Pomme/blob/main/doc/runtime.md)** — the measured dispatch paths allocate no managed memory after warm-up. NativeAOT links the bridge statically and removes unused calls. Ship just the executable, without a Pomme dylib.

## 🖼️ Solstice

[![Solstice, an AppKit landscape editor with a sun-position slider and palette controls](https://raw.githubusercontent.com/xoofx/Pomme/main/img/Solstice.jpg)](https://github.com/xoofx/Pomme/tree/main/samples/Solstice)

For continuous rendering, run `dotnet run -c Release --project samples/MetalWindows`. In Solstice, drag the slider to move the sun. Press Return to switch between dawn and dusk. The same shader can render an image without opening a window:

```sh
dotnet run -c Release --project samples/Solstice
dotnet run -c Release --project samples/Solstice -- --render landscape.png
```

## 📐 Requirements

- Apple silicon, macOS 26 or later and .NET 11. The bindings are generated from the macOS 26.5 SDK.
- Apple Command Line Tools to build from source or publish with NativeAOT. No Apple .NET workload is required.
- A Metal device for GPU samples and a logged-in desktop for windows.

## 🚀 Quick start

Run `dotnet run -c Release --project samples/HelloPomme` from the repository root. In your own .NET 11 console project, reference `Pomme` for Foundation:

```csharp
using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return;
using var pool = new AutoreleasePool();
var fruit = Foundation.NSString.FromUtf8("Pomme 🍏"u8);
Console.WriteLine(fruit.Length());   // 8 UTF-16 code units
Console.WriteLine(fruit.ToString()); // Pomme 🍏
```

`FromUtf8` copies the input and returns an autoreleased string. Use it before the pool drains. **Copying a handle does not retain the object.** See [ownership and lifetimes](https://github.com/xoofx/Pomme/blob/main/doc/readme.md#calling-conventions-and-ownership) before storing a handle or passing it to another thread.

## 📦 Packages

Choose one package for the frameworks you need. For example, `dotnet add package Pomme.Metal` also brings in `Pomme`. Keep all Pomme packages at the same version. The samples use project references so you can also build from source.

| Package | What it provides | Use so far |
| :--- | :--- | :--- |
| `Pomme` | Objective-C runtime, Foundation and Core Foundation | Tests, samples and a UI framework |
| `Pomme.Metal` | Metal, Core Graphics and compute helpers | Tests, samples and a UI framework |
| `Pomme.QuartzCore` | Quartz Core, Core Video and IOSurface for Metal presentation without AppKit | Tests, samples and a UI framework |
| `Pomme.CoreServices` | Core Services and Security | A few tested calls |
| `Pomme.AppKit` | AppKit, ImageIO and related media frameworks. Brings in `Pomme.QuartzCore` and `Pomme.CoreServices` | Two sample applications use AppKit and ImageIO |
| `Pomme.Frameworks` | Additional frameworks including WebKit and JavaScriptCore | One sample uses JavaScriptCore, the rest has few tested calls |
| `Pomme.Matter` | Matter without the UI and graphics dependencies. Brings in `Pomme.CoreServices` | **Not tested with a device** |

All packages have the same generator, the same exception boundary and the same [promise for 1.x](https://github.com/xoofx/Pomme/blob/main/doc/versioning.md): the public API grows and does not break. The only exception is a wrong native signature, which is corrected. They differ in how much of them has run. Most generated calls have never been executed by a test, so test the ones that you use.

## 📖 Documentation

- [User guide](https://github.com/xoofx/Pomme/blob/main/doc/readme.md) — object ownership, callbacks, native errors and Metal compute.
- [Runnable examples](https://github.com/xoofx/Pomme/blob/main/samples/readme.md) — each sample checks its results against real macOS APIs.
- [SDK audit](https://github.com/xoofx/Pomme/blob/main/doc/coverage.md) — coverage and known limits. Not every SDK declaration is bound. Swift-only APIs are outside this surface. Check OS availability before using a selector. Do not retry on a failed receiver: exception containment cannot repair native state or catch a memory fault or abort.

## 🪪 License

[BSD-2-Clause](https://github.com/xoofx/Pomme/blob/main/license.txt)

## 🤗 Author

Alexandre Mutel ([@xoofx](https://github.com/xoofx))
