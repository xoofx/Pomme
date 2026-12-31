// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static unsafe partial class ObjCRuntime
{
    // Retain/release may run Objective-C overrides. Pool pop can run arbitrary dealloc methods.
    private static nint s_retain, s_autorelease, s_release, s_push, s_pop, s_alloc;

    /// <summary>Acquire an ownership reference. Balance it with one release.</summary>
    public static ObjCObject objc_retain(ObjCObject value) =>
        new(PommeDispatch.call_nint_nint(Export(ref s_retain, Native.Library, nameof(objc_retain)), value.Handle, nameof(objc_retain)));

    /// <summary>Schedule one release on the current thread's autorelease pool.</summary>
    public static ObjCObject objc_autorelease(ObjCObject value) =>
        new(PommeDispatch.call_nint_nint(Export(ref s_autorelease, Native.Library, nameof(objc_autorelease)), value.Handle, nameof(objc_autorelease)));

    /// <summary>Relinquish an ownership reference. The pointer may become invalid immediately.</summary>
    public static void objc_release(ObjCObject value) =>
        PommeDispatch.call_nint_void(Export(ref s_release, Native.Library, nameof(objc_release)), value.Handle, nameof(objc_release));

    internal static nint objc_autoreleasePoolPush() =>
        PommeDispatch.call_nint(Export(ref s_push, Native.Library, nameof(objc_autoreleasePoolPush)), nameof(objc_autoreleasePoolPush));

    internal static void objc_autoreleasePoolPop(nint token) =>
        PommeDispatch.call_nint_void(Export(ref s_pop, Native.Library, nameof(objc_autoreleasePoolPop)), token, nameof(objc_autoreleasePoolPop));

    /// <summary>Allocate an uninitialized instance of <paramref name="type"/> with one ownership reference.</summary>
    /// <remarks>
    /// Immediately call the appropriate initializer through the intended type's handle.
    /// Use and eventually release only the initializer's result, which may be nil or replace
    /// the allocated instance. Observe the class's thread and initialization requirements.
    /// </remarks>
    /// <exception cref="ObjCException">The native allocation raised an exception.</exception>
    public static ObjCObject objc_alloc(ObjCClass type) =>
        new(PommeDispatch.call_nint_nint(Export(ref s_alloc, Native.Library, nameof(objc_alloc)), type.Handle, nameof(objc_alloc)));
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
