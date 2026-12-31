// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Pomme;

/// <summary>Owns a native Objective-C block with signature <c>void (^)(void)</c>.</summary>
/// <remarks>
/// Use <see cref="WithHandle(Action{nint})"/> for synchronous calls or APIs that copy escaping blocks.
/// Disposal releases only this owner's reference; native copies keep the callback alive until
/// their final release. Always dispose deterministically, especially if the callback captures
/// this owner: a native root cannot break such a reference cycle.
/// Callbacks may run concurrently on native threads; synchronize captured state as needed.
/// Ordinary callback exceptions are recorded, not propagated through native frames. Fatal runtime
/// errors and broken lifetime invariants terminate the process rather than unwind into native code.
/// Callbacks must be synchronous: async-void callbacks are unsupported, and exceptions after
/// their first suspension cannot be intercepted.
/// Only macOS arm64 and non-collectible assemblies are supported; arbitrary signatures,
/// Objective-C exception handling, and arm64e pointer authentication are not implemented.
/// </remarks>
public sealed unsafe partial class ObjCBlock : IDisposable
{
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private readonly BlockHandle _handle;
    private readonly State _state;

    /// <summary>Creates a native-owned block. Even synchronous use has a native allocation.</summary>
    public ObjCBlock(Action callback) : this(callback, (delegate* unmanaged[Cdecl]<Literal*, void>)&Invoke, false) { }

    // Only expose object-argument blocks to typed wrappers. Their signature is not
    // interchangeable with the parameterless block accepted by libdispatch.
    internal static ObjCBlock CreateObjectHandler(Action<nint> callback) =>
        new(callback, (delegate* unmanaged[Cdecl]<Literal*, nint, void>)&InvokeObject, true);

    private ObjCBlock(Delegate callback, void* invoke, bool hasObject)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ObjCRuntime.RequireSupportedPlatform();

        if (typeof(ObjCBlock).Assembly.IsCollectible)
        {
            throw new NotSupportedException("Native blocks cannot outlive a collectible assembly.");
        }

        // Initialize ABI metadata and allocate the owner before acquiring a native/GC root.
        var descriptor = hasObject ? Abi.ObjectDescriptor : Abi.EmptyDescriptor;
        _handle = new BlockHandle();
        _state = new State(callback);
        var context = GCHandle.ToIntPtr(GCHandle.Alloc(_state));
        var literal = new Literal
        {
            Isa = Abi.StackClass,
            Flags = (1 << 25) | (1 << 30), // BLOCK_HAS_COPY_DISPOSE | BLOCK_HAS_SIGNATURE
            Invoke = invoke,
            Descriptor = descriptor,
            Context = context,
        };
        try
        {
            var copy = BlockCopy((nint)(&literal));
            if (copy == 0)
            {
                throw new OutOfMemoryException("The Blocks runtime could not copy the block.");
            }

            _handle.Initialize(copy);
        }
        catch
        {
            _handle.Dispose();
            throw;
        }
        finally
        {
            // Drop the temporary stack literal's root, not the native copy's root.
            _state.Release(context);
        }
    }

    /// <summary>The first callback exception, or null. Reading does not clear it or rethrow it.</summary>
    /// <remarks>Remains readable after disposal. Later invocations still execute the callback.</remarks>
    public Exception? Exception => Volatile.Read(ref _state.Exception);

    /// <summary>Calls <paramref name="use"/> with a borrowed native block pointer.</summary>
    /// <remarks>
    /// The pointer remains valid until <paramref name="use"/> returns, even if this owner is
    /// concurrently or reentrantly disposed. Do not release it or retain the raw pointer.
    /// A native API that uses it after returning must make its own Block_copy and eventually
    /// Block_release it. Do not pass an async delegate: the lease ends at its first suspension.
    /// Exceptions from <paramref name="use"/> propagate normally on the managed caller's stack.
    /// </remarks>
    public void WithHandle(Action<nint> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        WithHandle(use, static (pointer, action) => action(pointer));
    }

    /// <summary>Calls <paramref name="use"/> with a borrowed native block pointer and caller state without closure allocations.</summary>
    /// <remarks>
    /// The pointer remains valid until <paramref name="use"/> returns, even if this owner is
    /// concurrently or reentrantly disposed. Do not release it or retain the raw pointer.
    /// A native API that uses it after returning must make its own Block_copy and eventually
    /// Block_release it. Do not pass an async delegate: the lease ends at its first suspension.
    /// Exceptions from <paramref name="use"/> propagate normally on the managed caller's stack.
    /// </remarks>
    public void WithHandle<TState>(TState state, Action<nint, TState> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        var added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            use(_handle.DangerousGetHandle(), state);
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    /// <summary>Releases this owner's reference; existing leases and native copies remain valid.</summary>
    public void Dispose() => _handle.Dispose();

    // Clang's Apple Blocks ABI, "High Level" and "Imported const copy of Block reference":
    // https://clang.llvm.org/docs/Block-ABI-Apple.html
    // Context is an opaque managed capture, NOT an Objective-C object or a __block byref.
    [StructLayout(LayoutKind.Sequential)]
    private struct Literal
    {
        public nint Isa;
        public int Flags;
        public int Reserved;
        public void* Invoke;
        public Descriptor* Descriptor;
        public nint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        public nuint Reserved;
        public nuint Size;
        public delegate* unmanaged[Cdecl]<Literal*, Literal*, void> Copy;
        public delegate* unmanaged[Cdecl]<Literal*, void> Dispose;
        public byte* Signature;
    }

    private static class Abi
    {
        internal static readonly nint StackClass;
        internal static readonly Descriptor* EmptyDescriptor;
        internal static readonly Descriptor* ObjectDescriptor;

        static Abi()
        {
            // Keep the system library loaded for the unmanaged entry points' lifetime.
            var library = NativeLibrary.Load(SystemLibrary);
            StackClass = NativeLibrary.GetExport(library, "_NSConcreteStackBlock");
            // The implicit block occupies the first pointer slot, followed by any argument.
            EmptyDescriptor = CreateDescriptor("v8@?0\0"u8);
            ObjectDescriptor = CreateDescriptor("v16@?0@8\0"u8);
        }

        private static Descriptor* CreateDescriptor(ReadOnlySpan<byte> signature)
        {
            // Type-lifetime storage: a native copy must never reference movable/temporary metadata.
            var descriptor = (Descriptor*)RuntimeHelpers.AllocateTypeAssociatedMemory(
                typeof(ObjCBlock), sizeof(Descriptor) + signature.Length);
            *descriptor = new Descriptor
            {
                Size = (nuint)sizeof(Literal),
                Copy = &Copy,
                Dispose = &Destroy,
                Signature = (byte*)(descriptor + 1),
            };
            signature.CopyTo(new Span<byte>(descriptor->Signature, signature.Length));
            return descriptor;
        }
    }

    private sealed class State(Delegate callback)
    {
        internal Delegate? Callback = callback;
        internal Exception? Exception;
        // One for the temporary literal, one added by the stack-to-heap copy helper.
        // Further heap copies use the runtime's refcount, not this count.
        internal int References = 1;

        internal void Release(nint context)
        {
            var remaining = Interlocked.Decrement(ref References);
            if (remaining < 0)
            {
                Environment.FailFast("Managed block reference count underflowed.");
            }

            if (remaining == 0)
            {
                Volatile.Write(ref Callback, null);
                GCHandle.FromIntPtr(context).Free();
            }
        }
    }

    private static State GetState(Literal* block) =>
        (State)GCHandle.FromIntPtr(block->Context).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Invoke(Literal* block) => InvokeCore(block, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void InvokeObject(Literal* block, nint argument) => InvokeCore(block, argument);

    private static void InvokeCore(Literal* block, nint argument)
    {
        try
        {
            var state = GetState(block);
            var callback = Volatile.Read(ref state.Callback)
                ?? throw new InvalidOperationException("Managed block callback was already released.");
            try
            {
                if (callback is Action action) action();
                else ((Action<nint>)callback)(argument);
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref state.Exception, exception, null);
            }
        }
        catch (Exception exception)
        {
            Environment.FailFast("Invalid managed block context during invocation.", exception);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Copy(Literal* destination, Literal* source)
    {
        try
        {
            var state = GetState(source);
            Interlocked.Increment(ref state.References);
            destination->Context = source->Context;
        }
        catch (Exception exception)
        {
            // The ABI has no copy-failure return channel. Never publish a dangling capture.
            Environment.FailFast("Unable to retain a managed block context.", exception);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Destroy(Literal* block)
    {
        try
        {
            GetState(block).Release(block->Context);
        }
        catch (Exception exception)
        {
            Environment.FailFast("Unable to release a managed block context.", exception);
        }
    }

    private sealed class BlockHandle() : SafeHandle(0, ownsHandle: true)
    {
        public override bool IsInvalid => handle == 0;

        internal void Initialize(nint value) => SetHandle(value);

        protected override bool ReleaseHandle()
        {
            try
            {
                BlockRelease(handle);
                return true;
            }
            catch (Exception exception)
            {
                Environment.FailFast("Unable to release a native block.", exception);
                return false;
            }
        }
    }

    [LibraryImport(SystemLibrary, EntryPoint = "_Block_copy")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial nint BlockCopy(nint block);

    [LibraryImport(SystemLibrary, EntryPoint = "_Block_release")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void BlockRelease(nint block);
}
