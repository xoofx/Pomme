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
/// raw native exceptions outside a protected call and arm64e pointer authentication are not supported.
/// </remarks>
public sealed unsafe partial class ObjCBlock : IDisposable
{
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private BlockHandle? _handle;
    private readonly State _state;

    /// <summary>Creates a native-owned block. Even synchronous use has a native allocation.</summary>
    public ObjCBlock(Action callback) : this(callback, (delegate* unmanaged[Cdecl]<Literal*, void>)&Invoke, EmptyAbi.Descriptor) { }

    // Only expose typed-argument blocks to typed wrappers. Their signatures are not
    // interchangeable with the parameterless block accepted by libdispatch.
    internal sealed class ObjectSignature
    {
        private readonly Descriptor* _descriptor;

        internal ObjectSignature(ReadOnlySpan<byte> signature) => _descriptor = CreateDescriptor(signature);

        internal ObjCBlock Create(Action<nint> callback) =>
            new(callback, (delegate* unmanaged[Cdecl]<Literal*, nint, void>)&InvokeObject, _descriptor);
    }

    internal delegate void ObjectIndexStopCallback(nint obj, nuint index, ref bool stop);

    internal static ObjCBlock CreateObjectIndexStopHandler(ObjectIndexStopCallback callback) =>
        new(callback, (delegate* unmanaged[Cdecl]<Literal*, nint, nuint, byte*, void>)&InvokeObjectIndexStop, ObjectIndexStopAbi.Descriptor);

    private ObjCBlock(Delegate callback, void* invoke, Descriptor* descriptor)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ObjCRuntime.RequireSupportedPlatform();

        if (typeof(ObjCBlock).Assembly.IsCollectible)
        {
            throw new NotSupportedException("Native blocks cannot outlive a collectible assembly.");
        }

        // Initialize ABI metadata and allocate the owner before acquiring a native/GC root.
        var stackClass = Abi.StackClass;
        _handle = new BlockHandle();
        _state = new State(callback);
        var context = GCHandle.ToIntPtr(GCHandle.Alloc(_state));
        var literal = new Literal
        {
            Isa = stackClass,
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
    /// <exception cref="ObjectDisposedException">This owner has already been disposed.</exception>
    public void WithHandle(Action<nint> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        WithHandle(use, static (pointer, action) => action(pointer));
    }

    // Typed wrappers pass explicit state to avoid allocating a closure per call.
    internal void WithHandle<TState>(TState state, Action<nint, TState> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        // SafeHandle can still accept AddRef after Dispose while another lease is active.
        // Detach the owner on disposal; each existing lease keeps its own reference.
        WithHandle((state, use), static (pointer, args) =>
        {
            args.use(pointer, args.state);
            return true;
        });
    }

    internal TResult WithHandle<TState, TResult>(TState state, Func<nint, TState, TResult> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        var handle = Volatile.Read(ref _handle) ?? throw new ObjectDisposedException(nameof(ObjCBlock));
        var added = false;
        try
        {
            handle.DangerousAddRef(ref added);
            return use(handle.DangerousGetHandle(), state);
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }

    /// <summary>Releases this owner's reference; existing leases and native copies remain valid.</summary>
    public void Dispose() => Interlocked.Exchange(ref _handle, null)?.Dispose();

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

        static Abi()
        {
            // Keep the system library loaded for the unmanaged entry points' lifetime.
            var library = NativeLibrary.Load(SystemLibrary);
            StackClass = NativeLibrary.GetExport(library, "_NSConcreteStackBlock");
        }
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

    // Isolate each shape's descriptor so NativeAOT retains only reachable block shapes.
    // The implicit block occupies the first pointer slot, followed by any arguments.
    private static class EmptyAbi
    {
        internal static readonly Descriptor* Descriptor = CreateDescriptor("v8@?0\0"u8);
    }

    private static class ObjectIndexStopAbi
    {
        internal static readonly Descriptor* Descriptor = CreateDescriptor("v32@?0@8Q16^B24\0"u8);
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

    private static (State State, Delegate Callback) GetInvocationTarget(Literal* block)
    {
        var state = GetState(block);
        var callback = Volatile.Read(ref state.Callback)
            ?? throw new InvalidOperationException("Managed block callback was already released.");
        return (state, callback);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Invoke(Literal* block)
    {
        try
        {
            var (state, callback) = GetInvocationTarget(block);
            try
            {
                ((Action)callback)();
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
    private static void InvokeObject(Literal* block, nint argument)
    {
        try
        {
            var (state, callback) = GetInvocationTarget(block);
            try
            {
                ((Action<nint>)callback)(argument);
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
    private static void InvokeObjectIndexStop(Literal* block, nint obj, nuint index, byte* stop)
    {
        try
        {
            var (state, callback) = GetInvocationTarget(block);
            var shouldStop = stop != null && *stop != 0;
            var initialStop = shouldStop;
            try
            {
                ((ObjectIndexStopCallback)callback)(obj, index, ref shouldStop);
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref state.Exception, exception, null);
            }
            finally
            {
                // Never clear a stop already requested by another enumerator.
                if (stop != null && shouldStop && !initialStop) *stop = 1;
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
