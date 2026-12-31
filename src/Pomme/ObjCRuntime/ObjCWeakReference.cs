// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using static Pomme.ObjCRuntime;

namespace Pomme;

public static unsafe partial class ObjCRuntime
{
    // ARC compiler entry points exported by libobjc but absent from objc/runtime.h.
    // These use the protected prototypes of objc_storeWeak, objc_loadWeak and a void pointer call.
    private static nint s_initWeak, s_initWeakOrNil, s_destroyWeak, s_loadWeakRetained;

    /// <summary>Register a fresh, stable weak slot without retaining the target. Returns the stored object.</summary>
    /// <remarks>Keep the target alive during initialization. It must support weak references or the runtime can abort.
    /// Do not move or copy the slot. Exclude concurrent access until initialized and call <see cref="objc_destroyWeak"/>
    /// before freeing its storage. Prefer <see cref="ObjCWeakReference"/> for managed callers.</remarks>
    public static ObjCObject objc_initWeak(ObjCObject* location, ObjCObject value) =>
        new(PommeDispatch.call_ptr_nint_nint(Export(ref s_initWeak, Native.Library, nameof(objc_initWeak)),
            location, value.Handle, nameof(objc_initWeak)));

    // Unlike objc_initWeak, this stores nil rather than aborting for a class that rejects weak references.
    internal static ObjCObject objc_initWeakOrNil(ObjCObject* location, ObjCObject value) =>
        new(PommeDispatch.call_ptr_nint_nint(Export(ref s_initWeakOrNil, Native.Library, nameof(objc_initWeakOrNil)),
            location, value.Handle, nameof(objc_initWeakOrNil)));

    /// <summary>Unregister an initialized weak slot. Its contents are unspecified afterwards.</summary>
    /// <remarks>Exclude concurrent access. This neither frees the storage nor releases the target.</remarks>
    public static void objc_destroyWeak(ObjCObject* location) =>
        PommeDispatch.call_ptr_void(Export(ref s_destroyWeak, Native.Library, nameof(objc_destroyWeak)),
            location, nameof(objc_destroyWeak));

    /// <summary>Load and retain the target of an initialized weak slot, or return nil. No autorelease is scheduled.</summary>
    /// <remarks>Keep the slot registered throughout this call. Balance a non-nil result with one
    /// <see cref="objc_release"/> and observe the target's threading requirements.</remarks>
    public static ObjCObject objc_loadWeakRetained(ObjCObject* location) =>
        new(PommeDispatch.call_ptr_nint(Export(ref s_loadWeakRetained, Native.Library, nameof(objc_loadWeakRetained)),
            location, nameof(objc_loadWeakRetained)));
}

/// <summary>Owns a stable, zeroing Objective-C weak slot, not the object it references.</summary>
/// <remarks>Loads may overlap each other and disposal. Respect the target's thread requirements for
/// retaining, using and releasing it. Dispose the slot when done; it does not own any successful load.</remarks>
public sealed unsafe class ObjCWeakReference : IDisposable
{
    private WeakSlot? _slot;

    /// <summary>Register a borrowed live object or nil. Keep the object alive until this call returns.</summary>
    /// <exception cref="ArgumentException">The non-nil target rejected weak registration.</exception>
    /// <exception cref="ObjCException">Registration raised an Objective-C exception.</exception>
    public ObjCWeakReference(ObjCObject target)
    {
        RequireSupportedPlatform();
        _slot = new WeakSlot(target);
    }

    /// <summary>Acquire an owned reference without autoreleasing it. Returns false and nil if the target is gone.</summary>
    /// <param name="value">On success, release this reference exactly once with <see cref="ObjCRuntime.objc_release"/>.</param>
    /// <exception cref="ObjectDisposedException">The slot has been disposed.</exception>
    /// <exception cref="ObjCException">Loading the native reference raised an Objective-C exception.</exception>
    public bool TryGetRetained(out ObjCObject value)
    {
        var slot = Volatile.Read(ref _slot) ?? throw new ObjectDisposedException(nameof(ObjCWeakReference));
        var added = false;
        try
        {
            slot.DangerousAddRef(ref added);
            value = objc_loadWeakRetained((ObjCObject*)slot.DangerousGetHandle());
            return !value.IsNull;
        }
        finally
        {
            if (added) slot.DangerousRelease();
        }
    }

    /// <summary>Prevent new loads and unregister the slot after any active loads finish. Safe to repeat.</summary>
    public void Dispose() => Interlocked.Exchange(ref _slot, null)?.Dispose();

    private sealed class WeakSlot : SafeHandle
    {
        internal WeakSlot(ObjCObject target) : base(0, ownsHandle: true)
        {
            SetHandle((nint)NativeMemory.AllocZeroed((nuint)sizeof(ObjCObject)));
            try
            {
                if (objc_initWeakOrNil((ObjCObject*)handle, target).IsNull && !target.IsNull)
                    throw new ArgumentException("The object does not support weak references.", nameof(target));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public override bool IsInvalid => handle == 0;

        protected override bool ReleaseHandle()
        {
            try
            {
                objc_destroyWeak((ObjCObject*)handle);
                NativeMemory.Free((void*)handle);
                return true;
            }
            catch (Exception)
            {
                // A failed unregister must not free storage that libobjc may still zero.
                // SafeHandle cleanup can also run on the finalizer thread.
                return false;
            }
        }
    }
}
