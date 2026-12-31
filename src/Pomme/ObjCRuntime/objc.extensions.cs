// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace Pomme;

/// <summary>Raw Objective-C handles and runtime entry points. Handles are borrowed unless specified otherwise.</summary>
public static unsafe partial class ObjCRuntime
{
    /// <summary>A registered selector, not an implementation pointer.</summary>
    public readonly record struct ObjCSelector(nint Handle)
    {
        /// <summary>True when the native pointer is zero.</summary>
        public bool IsNull => Handle == 0;
    }

    /// <summary>An Objective-C object pointer. Copying it does not retain the object.</summary>
    public readonly record struct ObjCObject(nint Handle) : IObjCObject
    {
        /// <summary>True when the native pointer is zero.</summary>
        public bool IsNull => Handle == 0;
    }

    /// <summary>A class object.</summary>
    public readonly record struct ObjCClass(nint Handle) : IObjCObject
    {
        /// <summary>True when the native pointer is zero.</summary>
        public bool IsNull => Handle == 0;
    }

    /// <summary>A protocol descriptor, distinct from an object conforming to that protocol.</summary>
    public readonly record struct ObjCProtocol(nint Handle) : IObjCObject
    {
        /// <summary>True when the native pointer is zero.</summary>
        public bool IsNull => Handle == 0;
    }

    /// <summary>Common contract for constrained generic code. Avoid boxing handles into this interface.</summary>
    public interface IObjCObject
    {
        /// <summary>Native pointer, or zero for nil.</summary>
        nint Handle { get; }
    }

    internal static void RequireSupportedPlatform()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(26) || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new PlatformNotSupportedException("These bindings target the macOS 26 arm64 ABI.");
    }

    internal static nint LoadLibrary(string path)
    {
        RequireSupportedPlatform();
        // Objective-C classes and cached function pointers must remain valid for the process lifetime.
        return NativeLibrary.Load(path);
    }

    internal static nint Export(ref nint cache, nint library, string symbol)
    {
        var address = Volatile.Read(ref cache);
        if (address != 0) return address;
        address = NativeLibrary.GetExport(library, symbol);
        Volatile.Write(ref cache, address);
        return address;
    }

    // Evaluating Native.Library before lookup also loads categories from external frameworks.
    internal static nint Selector(ref nint cache, nint library, ReadOnlySpan<byte> name)
    {
        var selector = Volatile.Read(ref cache);
        if (selector != 0) return selector;
        selector = RegisterSelector(name);
        Volatile.Write(ref cache, selector);
        return selector;
    }

    // Only called with generated UTF-8 literals, which carry a trailing NUL.
    internal static nint RegisterSelector(ReadOnlySpan<byte> name)
    {
        fixed (byte* p = name) return sel_registerName((sbyte*)p).Handle;
    }

    internal static ObjCClass GetClass(ref nint cache, nint library, ReadOnlySpan<byte> name)
    {
        var handle = Volatile.Read(ref cache);
        if (handle != 0) return new(handle);
        fixed (byte* p = name) handle = objc_lookUpClass((sbyte*)p).Handle;
        if (handle == 0) throw new PlatformNotSupportedException($"Class {Encoding.UTF8.GetString(name)} is unavailable.");
        Volatile.Write(ref cache, handle);
        return new(handle);
    }

    internal static ObjCProtocol GetProtocol(ref nint cache, nint library, ReadOnlySpan<byte> name)
    {
        var handle = Volatile.Read(ref cache);
        if (handle != 0) return new(handle);
        fixed (byte* p = name) handle = objc_getProtocol((sbyte*)p).Handle;
        // A protocol absent from the current images can be registered by a later framework.
        if (handle != 0) Volatile.Write(ref cache, handle);
        return new(handle);
    }
}
