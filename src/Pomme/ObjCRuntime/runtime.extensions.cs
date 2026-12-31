// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace Pomme;

public static unsafe partial class ObjCRuntime
{
    /// <summary>Acquire an ownership reference. Balance it with one release.</summary>
    [LibraryImport(ObjCRuntimeLibraryName)]
    public static partial ObjCObject objc_retain(ObjCObject value);

    /// <summary>Schedule one release on the current thread's autorelease pool.</summary>
    [LibraryImport(ObjCRuntimeLibraryName)]
    public static partial ObjCObject objc_autorelease(ObjCObject value);

    /// <summary>Relinquish an ownership reference. The pointer may become invalid immediately.</summary>
    [LibraryImport(ObjCRuntimeLibraryName)]
    public static partial void objc_release(ObjCObject value);

    [LibraryImport(ObjCRuntimeLibraryName)]
    internal static partial nint objc_autoreleasePoolPush();

    [LibraryImport(ObjCRuntimeLibraryName)]
    internal static partial void objc_autoreleasePoolPop(nint token);

    [LibraryImport(ObjCRuntimeLibraryName)]
    internal static partial ObjCObject objc_alloc(ObjCClass type);
}

/// <summary>A thread-local pool. Use with <c>using var</c>; never copy or dispose out of stack order.</summary>
public ref struct AutoreleasePool
{
    private nint _token;

    /// <summary>Push a pool on the current thread.</summary>
    public AutoreleasePool()
    {
        ObjCRuntime.RequireSupportedPlatform();
        _token = ObjCRuntime.objc_autoreleasePoolPush();
    }

    /// <summary>Drain the pool on its creating thread, releasing autoreleased objects.</summary>
    public void Dispose()
    {
        var token = _token;
        _token = 0;
        if (token != 0) ObjCRuntime.objc_autoreleasePoolPop(token);
    }
}
