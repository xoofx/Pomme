# Pomme [![ci](https://github.com/xoofx/Pomme/actions/workflows/ci.yml/badge.svg)](https://github.com/xoofx/Pomme/actions/workflows/ci.yml)

<img align="right" width="144" height="144" alt="Pomme" src="https://raw.githubusercontent.com/xoofx/Pomme/main/img/Pomme.png">

Pomme is an **experimental .NET 11 binding for macOS 26+ on Apple silicon**. It generates C# bindings from the macOS 26.5 SDK. A small Objective-C bridge catches native exceptions before they can unwind through .NET. The package supplies the bridge for both CoreCLR and NativeAOT. Using the compiled libraries does not require the Apple .NET workload or Xcode.

```csharp
using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return;
using var pool = new AutoreleasePool();
var fruit = Foundation.NSString.FromUtf8("Pomme 🍏"u8);
Console.WriteLine(fruit.Length()); // 8 UTF-16 code units
Console.WriteLine(fruit.ToString());
```

## Choose a library

| Project | Contains |
| --- | --- |
| `Pomme` | Objective-C runtime, Foundation, Core Foundation, Core Services and Security |
| `Pomme.Metal` | Metal, Core Graphics, shader compilation and compute helpers |
| `Pomme.AppKit` | AppKit, Quartz Core and related media frameworks |
| `Pomme.Frameworks` | Additional frameworks including WebKit and JavaScriptCore |
| `Pomme.Matter` | Matter, independently of the UI and graphics packages |

Reference the project you need from `src/`. The [samples](https://github.com/xoofx/Pomme/blob/main/samples/readme.md) range from a minimal NSString consumer to **Solstice**, an interactive AppKit window with a Metal-generated landscape and PNG export.

```sh
dotnet run -c Release --project samples/Solstice
```

![Solstice, rendered with Pomme](https://raw.githubusercontent.com/xoofx/Pomme/main/img/Solstice.jpg)

**These are low-level bindings, not a complete or memory-safe wrapper.** Value handles do not retain on copy. Generated messages and C calls translate synchronous Objective-C exceptions to `Pomme.ObjCException`. Containment does not make a failed native operation safe to retry. Memory faults, native assertions and aborts can still terminate your process. A generated declaration is not proof of runtime availability or ABI correctness. Intel and Swift-only APIs are not supported.

See the [user guide](https://github.com/xoofx/Pomme/blob/main/doc/readme.md) for ownership, optional protocols, blocks, NativeAOT checks, SDK coverage and regeneration.

## License

[BSD-2-Clause](https://github.com/xoofx/Pomme/blob/main/license.txt) · Alexandre Mutel (xoofx)
