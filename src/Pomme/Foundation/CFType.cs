// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static unsafe partial class CoreFoundation
{
    /// <summary>A native handle that supports Core Foundation retain and release.</summary>
    /// <remarks>Use as a generic constraint. Copying a handle does not retain its object.</remarks>
    public interface ICFTypeRef
    {
        /// <summary>The native pointer. A zero pointer is not a valid CF object.</summary>
        nint Handle { get; }
    }

    /// <summary>Acquire one ownership reference and return the same typed handle without boxing.</summary>
    /// <remarks>Keep the object alive during the call. Balance each retain with one release on a thread allowed by the object.</remarks>
    /// <exception cref="ArgumentException">The handle is null.</exception>
    /// <exception cref="ObjCException">The native retain raised an exception.</exception>
    public static T CFRetain<T>(T cf) where T : unmanaged, ICFTypeRef
    {
        var handle = cf.Handle;
        if (handle == 0) throw new ArgumentException("Cannot retain a null CF object.", nameof(cf));
        CFRetain((void*)handle);
        return cf;
    }

    /// <summary>Balance one owned reference. Do not release a borrowed object.</summary>
    /// <remarks>Follow the object's thread requirements. The final release invalidates every borrowed view.</remarks>
    /// <exception cref="ArgumentException">The handle is null.</exception>
    /// <exception cref="ObjCException">The native release raised an exception.</exception>
    public static void CFRelease<T>(T cf) where T : unmanaged, ICFTypeRef
    {
        var handle = cf.Handle;
        if (handle == 0) throw new ArgumentException("Cannot release a null CF object.", nameof(cf));
        CFRelease((void*)handle);
    }
}
