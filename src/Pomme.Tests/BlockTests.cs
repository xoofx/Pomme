// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Pomme.Tests;

// These tests use Apple's actual Blocks runtime and libdispatch, not a compiled test shim.
[TestClass]
[SupportedOSPlatform("macos")]
public sealed unsafe class BlockTests
{
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";

    [TestInitialize]
    public void RequireMacOS()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("Native Blocks tests require macOS.");
        }
    }

    [TestMethod]
    public void DispatchSyncInvokesBlockWithClangLayout()
    {
        var calls = 0;
        using var block = new ObjCBlock(() => calls++);
        var queue = CreateQueue();
        try
        {
            block.WithHandle(pointer =>
            {
                // Independent checks of the documented 64-bit ABI offsets.
                var flags = Marshal.ReadInt32(pointer, 8);
                Assert.AreNotEqual(0, flags & (1 << 25));
                Assert.AreNotEqual(0, flags & (1 << 30));
                var descriptor = Marshal.ReadIntPtr(pointer, 24);
                Assert.AreEqual((nint)40, Marshal.ReadIntPtr(descriptor, 8));
                Assert.AreEqual("v8@?0", Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(descriptor, 32)));
                DispatchSync(queue, pointer);
                DispatchSync(queue, pointer);
            });
            Assert.AreEqual(2, calls);
            Assert.IsNull(block.Exception);
        }
        finally
        {
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void NativeCopiesKeepCaptureAliveUntilLastRelease()
    {
        var (block, capture) = CreateTrackedBlock();
        nint first = 0, second = 0;
        var queue = CreateQueue();
        try
        {
            block.WithHandle(pointer =>
            {
                first = BlockCopy(pointer);
                second = BlockCopy(first);
            });
            Assert.AreNotEqual((nint)0, first);
            Assert.AreNotEqual((nint)0, second);
            block.Dispose();
            Collect();
            Assert.IsTrue(IsAlive(capture));
            DispatchSync(queue, first);
            BlockRelease(first);
            first = 0;
            Collect();
            Assert.IsTrue(IsAlive(capture));
            DispatchSync(queue, second);
            Assert.AreEqual(2, Calls(capture));
            BlockRelease(second);
            second = 0;
            Collect();
            Assert.IsFalse(IsAlive(capture), "Final native dispose must release the managed capture.");
            GC.KeepAlive(block); // Disposed wrappers must not retain the callback.
        }
        finally
        {
            block.Dispose();
            if (first != 0) BlockRelease(first);
            if (second != 0) BlockRelease(second);
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void DispatchAsyncOwnsCopyAfterManagedDisposeAndCollection()
    {
        var queue = CreateQueue();
        var group = DispatchGroupCreate();
        var calls = new StrongBox<int>();
        var (block, capture) = CreateTrackedBlock(calls);
        var suspended = true;
        DispatchSuspend(queue);
        try
        {
            block.WithHandle(pointer => DispatchGroupAsync(group, queue, pointer));
            block.Dispose();
            Collect();
            Assert.IsTrue(IsAlive(capture));
            Assert.AreEqual(0, Calls(capture));
            DispatchResume(queue);
            suspended = false;
            Assert.AreEqual((nint)0, DispatchGroupWait(group, DispatchTime(0, 5_000_000_000)));
            // Queue drain also waits for the async continuation's Block_release.
            using var barrier = new ObjCBlock(static () => { });
            barrier.WithHandle(pointer => DispatchSync(queue, pointer));
            Assert.AreEqual(1, calls.Value);
            Collect();
            Assert.IsFalse(IsAlive(capture), "libdispatch must release its escaping copy.");
            Assert.IsNull(block.Exception);
        }
        finally
        {
            if (suspended) DispatchResume(queue);
            block.Dispose();
            DispatchRelease(group);
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void CallbackExceptionsDoNotUnwindAcrossDispatchAndFirstIsKept()
    {
        var first = new InvalidOperationException("first");
        var calls = 0;
        using var block = new ObjCBlock(() => throw (++calls == 1 ? first : new Exception("later")));
        var queue = CreateQueue();
        try
        {
            block.WithHandle(pointer =>
            {
                DispatchSync(queue, pointer);
                DispatchSync(queue, pointer);
            });
            Assert.AreSame(first, block.Exception);
            Assert.AreEqual(2, calls);
        }
        finally
        {
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void AsyncCallbackExceptionIsAvailableAfterOwnerDisposal()
    {
        var queue = CreateQueue();
        var group = DispatchGroupCreate();
        var failure = new InvalidOperationException("native worker");
        using var block = new ObjCBlock(() => throw failure);
        try
        {
            block.WithHandle(pointer => DispatchGroupAsync(group, queue, pointer));
            block.Dispose();
            Assert.AreEqual((nint)0, DispatchGroupWait(group, DispatchTime(0, 5_000_000_000)));
            Assert.AreSame(failure, block.Exception);
        }
        finally
        {
            DispatchRelease(group);
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void ReentrantDisposeDoesNotInvalidateActiveLease()
    {
        var calls = 0;
        using var block = new ObjCBlock(() => calls++);
        var queue = CreateQueue();
        try
        {
            block.WithHandle(pointer =>
            {
                block.Dispose();
                Collect();
                DispatchSync(queue, pointer);
            });
            Assert.AreEqual(1, calls);
            Assert.Throws<ObjectDisposedException>(() => block.WithHandle(static _ => { }));
            block.Dispose();
        }
        finally
        {
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void ConsumerExceptionStillReleasesDisposedLease()
    {
        var (block, capture) = CreateTrackedBlock();
        try
        {
            Assert.Throws<InvalidOperationException>(() => block.WithHandle(_ =>
            {
                block.Dispose();
                throw new InvalidOperationException("managed consumer");
            }));
            Collect();
            Assert.IsFalse(IsAlive(capture));
            Assert.IsNull(block.Exception);
        }
        finally
        {
            block.Dispose();
        }
    }

    [TestMethod]
    public void ConcurrentCopiesAndDisposalKeepActiveLeaseAlive()
    {
        var calls = new StrongBox<int>();
        var (block, capture) = CreateTrackedBlock(calls);
        var queue = CreateQueue();
        try
        {
            block.WithHandle(pointer =>
            {
                Task.Run(block.Dispose).GetAwaiter().GetResult();
                Parallel.For(0, 128, _ =>
                {
                    var copy = BlockCopy(pointer);
                    try
                    {
                        DispatchSync(queue, copy);
                    }
                    finally
                    {
                        BlockRelease(copy);
                    }
                });
            });
            Assert.AreEqual(128, calls.Value);
            Assert.IsNull(block.Exception);
            Collect();
            Assert.IsFalse(IsAlive(capture));
        }
        finally
        {
            block.Dispose();
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void FinalizerReleasesUnreferencedOwner()
    {
        var capture = AbandonBlock();
        Collect();
        Assert.IsFalse(IsAlive(capture));
    }

    [TestMethod]
    public void NullCallbacksAndConsumersAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new ObjCBlock(null!));
        using var block = new ObjCBlock(static () => { });
        Assert.Throws<ArgumentNullException>(() => block.WithHandle(null!));
        Assert.Throws<ArgumentNullException>(() => block.WithHandle(0, null!));
    }

    [TestMethod]
    public void WarmedWithHandleStateAndDispatchAllocateNoManagedMemory()
    {
        var calls = new StrongBox<int>();
        using var block = new ObjCBlock(new Capture(calls).Invoke);
        var queue = CreateQueue();
        try
        {
            Action<nint, nint> dispatch = static (pointer, q) => DispatchSync(q, pointer);
            block.WithHandle(queue, dispatch);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1_000; i++)
            {
                block.WithHandle(queue, dispatch);
            }
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(1_001, calls.Value);
            Assert.AreEqual(0L, bytes);
            Assert.IsNull(block.Exception);
        }
        finally
        {
            DispatchRelease(queue);
        }
    }

    [TestMethod]
    public void GeneratedFoundationOperationOwnsCopiedBlock()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(26) || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            Assert.Inconclusive("Generated Foundation bindings target macOS 26 arm64.");
        }

        var calls = new StrongBox<int>();
        var (block, capture) = CreateTrackedBlock(calls);
        try
        {
            using (var pool = new AutoreleasePool())
            {
                Foundation.NSBlockOperation operation = default;
                block.WithHandle(pointer => operation = Foundation.NSBlockOperation.BlockOperationWithBlock(pointer));
                Assert.AreNotEqual((nint)0, operation.Handle);
                block.Dispose();
                Collect();
                Assert.IsTrue(IsAlive(capture), "NSBlockOperation must retain its copied block after ObjCBlock disposal.");
                operation.AsNSOperation.Start();
                Assert.AreEqual(1, calls.Value);
            }

            Collect();
            Assert.IsFalse(IsAlive(capture), "Draining the pool must release NSBlockOperation and its block copy.");
            Assert.IsNull(block.Exception);
        }
        finally
        {
            block.Dispose();
        }
    }

    private sealed class Capture(StrongBox<int>? counter)
    {
        internal int Calls;
        internal void Invoke()
        {
            Interlocked.Increment(ref Calls);
            if (counter is not null)
            {
                Interlocked.Increment(ref counter.Value);
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (ObjCBlock Block, WeakReference<Capture> Capture) CreateTrackedBlock(StrongBox<int>? counter = null)
    {
        var capture = new Capture(counter);
        return (new ObjCBlock(capture.Invoke), new WeakReference<Capture>(capture));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Capture> AbandonBlock() => CreateTrackedBlock().Capture;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<Capture> capture) => capture.TryGetTarget(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Calls(WeakReference<Capture> capture) =>
        capture.TryGetTarget(out var target) ? Volatile.Read(ref target.Calls) : -1;

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static nint CreateQueue()
    {
        var queue = DispatchQueueCreate(null, 0);
        Assert.AreNotEqual((nint)0, queue);
        return queue;
    }

    [DllImport(SystemLibrary, EntryPoint = "_Block_copy")]
    private static extern nint BlockCopy(nint block);
    [DllImport(SystemLibrary, EntryPoint = "_Block_release")]
    private static extern void BlockRelease(nint block);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_queue_create")]
    private static extern nint DispatchQueueCreate(byte* label, nint attributes);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_sync")]
    private static extern void DispatchSync(nint queue, nint block);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_group_create")]
    private static extern nint DispatchGroupCreate();
    [DllImport(SystemLibrary, EntryPoint = "dispatch_group_async")]
    private static extern void DispatchGroupAsync(nint group, nint queue, nint block);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_group_wait")]
    private static extern nint DispatchGroupWait(nint group, ulong timeout);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_time")]
    private static extern ulong DispatchTime(ulong when, long delta);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_suspend")]
    private static extern void DispatchSuspend(nint dispatchObject);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_resume")]
    private static extern void DispatchResume(nint dispatchObject);
    [DllImport(SystemLibrary, EntryPoint = "dispatch_release")]
    private static extern void DispatchRelease(nint dispatchObject);
}
