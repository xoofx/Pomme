# Versions and compatibility

Pomme follows [semantic versioning](https://semver.org). This page says what 1.x keeps and what can change.

## What 1.x keeps

- **No public type or member is removed or renamed, and no signature changes.** This holds for the written API and for the generated bindings. The one exception is below.
- **A name keeps its native call.** A generated method never moves to another selector or C function.
- **The requirements stay:** `net11.0`, macOS 26 and Apple silicon.

**The exception:** a generated signature that does not match the native one can corrupt memory. Such a member is corrected in a minor version, and the release notes name it.

## When Apple brings a new SDK

The bindings of 1.0 come from the macOS 26.5 SDK. A minor version can use a newer one.

| Change in the SDK | What Pomme does |
| --- | --- |
| A new declaration | Adds it. |
| A removed declaration | Keeps the member. A call fails at runtime when the system no longer has it, as described below. |
| A changed declaration | Keeps the member as it is. The new form gets another name, or an overload with another number of parameters. |
| A deprecated declaration | Keeps the member. It can get an `[Obsolete]` attribute. |

## What can change in a minor version

- New types, members, overloads, enum values and packages.
- New attributes, such as `[Obsolete]` and `[SupportedOSPlatform]`. They can give a new compiler warning.
- Names of parameters in generated methods. They come from Apple's headers, so **do not use named arguments** with generated methods.
- The text of exceptions, and everything that is not public. This includes the exports of `libPommeNative.dylib`.

A new overload can make an untyped `default` or `null` argument ambiguous in source code. Programs that are already compiled are not affected.

## Keep all packages at one version

The packages share internal calls and one native library. Each package accepts exactly its own version of the others. NuGet reports an error or a warning (`NU1107`, `NU1608`) for a mix. Reference each Pomme package that you use at the same version, also when a library brings in some of them.

## When a system does not have a declaration

The SDK contains declarations that are newer than macOS 26.0. **Pomme does not mark them.** Check the availability in Apple's documentation, and check `CanInvoke_` or `RespondsToSelector` where you can.

| Missing on the running system | Result |
| --- | --- |
| A class | `PlatformNotSupportedException` |
| A C function or a global | `EntryPointNotFoundException` |
| A selector | `ObjCException` |
| A protocol | A null handle |
| A whole framework | `TypeInitializationException` with a `DllNotFoundException` inside |

On another operating system, on an Intel Mac or before macOS 26, `AutoreleasePool`, `ObjCBlock` and `ObjCWeakReference` throw `PlatformNotSupportedException`. A generated call can wrap it in a `TypeInitializationException`. Guard your code with `OperatingSystem.IsMacOSVersionAtLeast(26)` and a check of the processor.

## Upgrade from 0.3

Rebuild everything that uses Pomme. Most programs need no change in their source.

- **Core Services and Security are in a new package, `Pomme.CoreServices`.** Add it if you use one of them with `Pomme`, `Pomme.Metal` or `Pomme.QuartzCore`. `Pomme.AppKit`, `Pomme.Frameworks` and `Pomme.Matter` bring it in.
- **Six types moved to the framework class that needs them.** `SecTrustRef`, `SecIdentityRef`, `SSLProtocol`, `tls_protocol_version_t` and `AEDesc` are now in `Foundation`, and `FSRef` is in `CoreFoundation`. They stay in the package `Pomme`.
- **About 30 methods lost the prefix `Instance`.** Nearly all of them are now overloads. `InstanceSetVertexBufferOffsetAtIndex(offset, index)` is `SetVertexBufferOffsetAtIndex(offset, index)`, and `WKWebView.InstanceGoBack(sender)` is `WKWebView.GoBack(sender)`.
- **Structs and enums have the name of the typedef where the header also has a tag for them.** `_AVBeatRange` is `AVBeatRange`, `Security.__CE_GeneralName` is `Security.CE_GeneralName`, and `Security.cssm_key` is `Security.CSSM_KEY`.
- **More pointers have a type.** Where a method took or returned `void*` for a known handle, it now has the handle. `NSColor.CGColor()` returns a `CGColorRef`, and `SecCertificateCopyKey` returns a `SecKeyRef`. Remove the cast, or replace a `void*` variable.
- **Wrong signatures are corrected.** `NSError.UserInfoValueProviderForDomain` takes only the domain. Arrays of arrays, as in `vImageGetPerspectiveWarp`, are one pointer to contiguous elements. `ruby_posix_signal` is not bound any more.
- **`_LocationEssentials` is part of `CoreLocation`,** for example `CoreLocation.CLLocationCoordinate2D`.
