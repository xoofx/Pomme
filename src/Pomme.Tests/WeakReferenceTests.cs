// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using static Pomme.ObjCRuntime;

namespace Pomme.Tests;

[TestClass]
public sealed class WeakReferenceTests
{
    [TestMethod]
    public unsafe void RawWeakSlotSupportsInitializationReplacementAndZeroing()
    {
        using var pool = new AutoreleasePool();
        ObjCObject slot;
        var target = NSObject.New();
        try
        {
            Assert.IsTrue(objc_initWeak(&slot, default).IsNull);
            try
            {
                Assert.IsTrue(objc_loadWeakRetained(&slot).IsNull);
                Assert.AreEqual(target.Handle, objc_storeWeak(&slot, target).Handle);
                var retained = objc_loadWeakRetained(&slot);
                try { Assert.AreEqual(target.Handle, retained.Handle); }
                finally { objc_release(retained); }
                Assert.IsTrue(objc_storeWeak(&slot, default).IsNull);
                Assert.IsTrue(objc_loadWeakRetained(&slot).IsNull);
            }
            finally { objc_destroyWeak(&slot); }

            var registered = objc_initWeak(&slot, target);
            try
            {
                Assert.AreEqual(target.Handle, registered.Handle);
                objc_release(target);
                target = default;
                Assert.IsTrue(objc_loadWeakRetained(&slot).IsNull);
            }
            finally { objc_destroyWeak(&slot); }
        }
        finally { objc_release(target); }
    }

    [TestMethod]
    public void RetainedLoadKeepsTargetAliveUntilItsOwnRelease()
    {
        using var pool = new AutoreleasePool();
        var original = NSObject.New();
        ObjCObject retained = default;
        try
        {
            using var weak = new ObjCWeakReference(original);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            using (var inner = new AutoreleasePool())
            {
                Assert.IsTrue(weak.TryGetRetained(out retained));
                Assert.AreEqual(original.Handle, retained.Handle);
                objc_release(original);
                original = default;
            }

            Assert.IsTrue(weak.TryGetRetained(out var second));
            try { Assert.AreEqual(retained, second); }
            finally { objc_release(second); }
            objc_release(retained);
            retained = default;
            // No pool drain here: a load implemented with objc_loadWeak would keep the target alive.
            Assert.IsFalse(weak.TryGetRetained(out var missing));
            Assert.IsTrue(missing.IsNull);
        }
        finally
        {
            objc_release(retained);
            objc_release(original);
        }
    }

    [TestMethod]
    public void DisposingWeakSlotDoesNotReleaseTargetOrOtherLoads()
    {
        using var pool = new AutoreleasePool();
        using var empty = new ObjCWeakReference(default);
        Assert.IsFalse(empty.TryGetRetained(out var nil));
        Assert.IsTrue(nil.IsNull);
        empty.Dispose();
        empty.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(() => empty.TryGetRetained(out _));

        var target = NSObject.New();
        try
        {
            using var weak = new ObjCWeakReference(target);
            Assert.IsTrue(weak.TryGetRetained(out var retained));
            try
            {
                weak.Dispose();
                weak.Dispose();
                Assert.IsTrue(new NSObjectProtocol(retained.Handle).IsEqual(target));
                Assert.ThrowsExactly<ObjectDisposedException>(() => weak.TryGetRetained(out _));
            }
            finally { objc_release(retained); }
        }
        finally { objc_release(target); }
    }

    [TestMethod]
    public void ConcurrentReadersCanRaceSlotDisposal()
    {
        using var pool = new AutoreleasePool();
        var target = NSObject.New();
        try
        {
            using var weak = new ObjCWeakReference(target);
            Parallel.For(0, 256, i =>
            {
                if (i == 128) weak.Dispose();
                ObjCObject value;
                try
                {
                    if (!weak.TryGetRetained(out value)) Assert.Fail("The object is still owned.");
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                try { Assert.AreEqual(target.Handle, value.Handle); }
                finally { objc_release(value); }
            });
            Assert.ThrowsExactly<ObjectDisposedException>(() => weak.TryGetRetained(out _));
        }
        finally { objc_release(target); }
    }

    [TestMethod]
    public void WarmedWeakLoadsAllocateNoManagedMemory()
    {
        using var pool = new AutoreleasePool();
        var target = NSObject.New();
        try
        {
            using var weak = new ObjCWeakReference(target);
            Assert.AreEqual(10_000, Load(weak));
            var before = GC.GetAllocatedBytesForCurrentThread();
            var count = Load(weak);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(10_000, count);
            Assert.AreEqual(0L, bytes);
        }
        finally { objc_release(target); }

        static int Load(ObjCWeakReference weak)
        {
            var count = 0;
            for (int i = 0; i < 10_000; i++)
            {
                if (!weak.TryGetRetained(out var value)) break;
                objc_release(value);
                count++;
            }
            return count;
        }
    }
}
