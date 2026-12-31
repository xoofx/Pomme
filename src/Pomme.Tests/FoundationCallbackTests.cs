// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

namespace Pomme.Tests;

[TestClass]
public sealed unsafe class FoundationCallbackTests
{
    [TestMethod]
    public void ArrayEnumerationVisitsObjectsIndexesAndHonorsStop()
    {
        using var pool = new AutoreleasePool();
        var array = CreateStringArray("alpha", "beta", "gamma", "delta");
        var seen = new List<(nuint Index, string Value)>();

        using (var all = new NSArrayEnumerationHandler((ObjCObject obj, nuint index, ref bool _) =>
            seen.Add((index, new NSString(obj.Handle).ToString()))))
        {
            array.EnumerateObjectsUsingBlock(all);
            Assert.IsNull(all.Exception);
        }

        CollectionAssert.AreEqual(
            new[] { ((nuint)0, "alpha"), ((nuint)1, "beta"), ((nuint)2, "gamma"), ((nuint)3, "delta") },
            seen);

        seen.Clear();
        using (var stopEarly = new NSArrayEnumerationHandler((ObjCObject obj, nuint index, ref bool stop) =>
        {
            seen.Add((index, new NSString(obj.Handle).ToString()));
            if (index == 1) stop = true;
        }))
        {
            array.EnumerateObjectsUsingBlock(stopEarly);
            Assert.IsNull(stopEarly.Exception);
        }

        CollectionAssert.AreEqual(
            new[] { ((nuint)0, "alpha"), ((nuint)1, "beta") },
            seen);

        seen.Clear();
        using (var emptyHandler = new NSArrayEnumerationHandler((ObjCObject _, nuint _, ref bool _) => seen.Add((0, "unexpected"))))
        {
            var empty = NSArray.ArrayWithObjectsCount(null, 0);
            empty.EnumerateObjectsUsingBlock(emptyHandler);
            default(NSArray).EnumerateObjectsUsingBlock(emptyHandler);
            Assert.IsEmpty(seen);
            Assert.IsNull(emptyHandler.Exception);
        }
    }

    [TestMethod]
    public void ArrayEnumerationSupportsReverseIndexedAndConcurrentOptions()
    {
        using var pool = new AutoreleasePool();
        var array = CreateStringArray("zero", "one", "two", "three", "four");
        var seen = new List<(nuint Index, string Value)>();

        using (var reverse = new NSArrayEnumerationHandler((ObjCObject obj, nuint index, ref bool stop) =>
        {
            seen.Add((index, new NSString(obj.Handle).ToString()));
            if (index == 2) stop = true;
        }))
        {
            array.EnumerateObjectsWithOptionsUsingBlock(NSEnumerationOptions.NSEnumerationReverse, reverse);
            Assert.IsNull(reverse.Exception);
        }

        CollectionAssert.AreEqual(
            new[] { ((nuint)4, "four"), ((nuint)3, "three"), ((nuint)2, "two") },
            seen);

        seen.Clear();
        var indexes = NSIndexSet.IndexSetWithIndexesInRange(new NSRange(1, 3));
        using (var subset = new NSArrayEnumerationHandler((ObjCObject obj, nuint index, ref bool _) =>
            seen.Add((index, new NSString(obj.Handle).ToString()))))
        {
            array.EnumerateObjectsAtIndexesOptionsUsingBlock(indexes, default, subset);
            Assert.IsNull(subset.Exception);
        }

        CollectionAssert.AreEqual(
            new[] { ((nuint)1, "one"), ((nuint)2, "two"), ((nuint)3, "three") },
            seen);

        // Concurrent enumeration across native worker threads, verifying every element is visited once.
        const int count = 64;
        var items = new ObjCObject[count];
        for (var i = 0; i < count; i++)
            items[i] = NSString.FromString($"item-{i}");
        NSArray largeArray;
        fixed (ObjCObject* ptr = items)
            largeArray = NSArray.ArrayWithObjectsCount(ptr, (nuint)items.Length);

        var visits = new int[count];
        using (var concurrent = new NSArrayEnumerationHandler((ObjCObject obj, nuint index, ref bool _) =>
        {
            Assert.AreEqual(items[(int)index].Handle, obj.Handle);
            Interlocked.Increment(ref visits[(int)index]);
        }))
        {
            largeArray.EnumerateObjectsWithOptionsUsingBlock(NSEnumerationOptions.NSEnumerationConcurrent, concurrent);
            Assert.IsNull(concurrent.Exception);
        }

        for (var i = 0; i < count; i++)
            Assert.AreEqual(1, visits[i], $"Index {i} should be visited once.");

        // Concurrent early stop must not clobber another thread's stop signal.
        var stoppedCalls = 0;
        using (var concurrentStop = new NSArrayEnumerationHandler((ObjCObject _, nuint index, ref bool stop) =>
        {
            Interlocked.Increment(ref stoppedCalls);
            if (index == 0) stop = true;
        }))
        {
            largeArray.EnumerateObjectsWithOptionsUsingBlock(NSEnumerationOptions.NSEnumerationConcurrent, concurrentStop);
            Assert.IsNull(concurrentStop.Exception);
            Assert.IsGreaterThan(0, stoppedCalls);
        }
    }

    [TestMethod]
    public void ArrayEnumerationContainsFirstFailureAndHonorsStopBeforeThrow()
    {
        using var pool = new AutoreleasePool();
        var array = CreateStringArray("a", "b", "c");
        var first = new InvalidOperationException("first element failure");
        var calls = 0;

        using var failing = new NSArrayEnumerationHandler((ObjCObject _, nuint _, ref bool _) =>
        {
            var n = ++calls;
            throw n == 1 ? first : new Exception($"later-{n}");
        });

        array.EnumerateObjectsUsingBlock(failing);
        Assert.AreEqual(3, calls);
        Assert.AreSame(first, failing.Exception);

        // Exception remains readable after disposal.
        failing.Dispose();
        Assert.AreSame(first, failing.Exception);

        // Setting stop = true before throwing both stops further iterations and records the exception.
        var stoppedCalls = 0;
        var stopFailure = new InvalidOperationException("stop and fail");
        using var stopAndFail = new NSArrayEnumerationHandler((ObjCObject _, nuint index, ref bool stop) =>
        {
            stoppedCalls++;
            if (index == 1)
            {
                stop = true;
                throw stopFailure;
            }
        });

        array.EnumerateObjectsUsingBlock(stopAndFail);
        Assert.AreEqual(2, stoppedCalls);
        Assert.AreSame(stopFailure, stopAndFail.Exception);
    }

    [TestMethod]
    public void NotificationCenterSynchronousDeliveryAndFiltering()
    {
        using var pool = new AutoreleasePool();
        var center = NSNotificationCenter.New();
        try
        {
            var expectedName = NSString.FromString("Pomme.Tests.SyncNotification");
            var otherName = NSString.FromString("Pomme.Tests.OtherNotification");
            var sender = NSString.FromString("sender-A");
            var otherSender = NSString.FromString("sender-B");
            var key = NSString.FromString("payload");
            var value = NSString.FromString("hello");
            var userInfo = NSDictionary.DictionaryWithObjectForKey(value, key.AsNSCopyingProtocol);

            var received = new List<(string Name, nint Sender, string Payload)>();
            using var handler = new NSNotificationHandler(notification =>
            {
                var info = notification.UserInfo();
                var payload = info.IsNull ? string.Empty : new NSString(info.ObjectForKey(key).Handle).ToString();
                received.Add((notification.Name().ToString(), notification.Object().Handle, payload));
            });

            var filteredToken = center.AddObserverForNameObjectQueueUsingBlock(expectedName, sender, default, handler);
            Assert.IsFalse(filteredToken.IsNull);
            try
            {
                center.PostNotificationNameObject(otherName, sender);
                center.PostNotificationNameObject(expectedName, otherSender);
                center.PostNotificationNameObjectUserInfo(expectedName, sender, userInfo);
                Assert.HasCount(1, received);
                Assert.AreEqual(("Pomme.Tests.SyncNotification", sender.Handle, "hello"), received[0]);
            }
            finally
            {
                center.RemoveObserver(filteredToken);
            }

            // Reusing the same handler with wildcard filters receives any notification on this center.
            var wildcardToken = center.AddObserverForNameObjectQueueUsingBlock(default, default, default, handler);
            try
            {
                center.PostNotificationNameObject(otherName, otherSender);
                Assert.HasCount(2, received);
                Assert.AreEqual(("Pomme.Tests.OtherNotification", otherSender.Handle, string.Empty), received[1]);
                Assert.IsNull(handler.Exception);
            }
            finally
            {
                center.RemoveObserver(wildcardToken);
            }
        }
        finally
        {
            objc_release(center);
        }
    }

    [TestMethod]
    public void DisposalDuringEnumerationKeepsTheActiveLease()
    {
        using var pool = new AutoreleasePool();
        var array = CreateStringArray("a", "b", "c");
        var calls = 0;
        NSArrayEnumerationHandler? active = null;
        using var handler = new NSArrayEnumerationHandler((ObjCObject _, nuint _, ref bool _) =>
        {
            calls++;
            active!.Dispose();
        });
        active = handler;
        array.EnumerateObjectsUsingBlock(handler);
        Assert.IsNull(handler.Exception);
        Assert.AreEqual(3, calls);
        Assert.ThrowsExactly<ObjectDisposedException>(() => array.EnumerateObjectsUsingBlock(handler));
    }

    [TestMethod]
    public void QueuedObserverOutlivesHandlerUntilRemoved()
    {
        using var pool = new AutoreleasePool();
        var center = NSNotificationCenter.New();
        var queue = NSOperationQueue.New();
        try
        {
            var name = NSString.FromString("Pomme.Tests.Queued");
            var calls = 0;
            nint deliveryQueue = 0;
            using var handler = new NSNotificationHandler(_ =>
            {
                using var callbackPool = new AutoreleasePool();
                Interlocked.Exchange(ref deliveryQueue, NSOperationQueue.CurrentQueue().Handle);
                Interlocked.Increment(ref calls);
            });
            var token = center.AddObserverForNameObjectQueueUsingBlock(name, default, queue, handler);
            try
            {
                handler.Dispose();
                GC.Collect();
                center.PostNotificationNameObject(name, default);
                queue.WaitUntilAllOperationsAreFinished();
                Assert.IsNull(handler.Exception);
                Assert.AreEqual(queue.Handle, Volatile.Read(ref deliveryQueue));
                Assert.AreEqual(1, Volatile.Read(ref calls));
            }
            finally
            {
                center.RemoveObserver(token);
            }
            center.PostNotificationNameObject(name, default);
            queue.WaitUntilAllOperationsAreFinished();
            Assert.AreEqual(1, Volatile.Read(ref calls));
        }
        finally
        {
            objc_release(queue);
            objc_release(center);
        }
    }

    [TestMethod]
    public void NotificationCenterContainsFirstFailureAcrossDeliveries()
    {
        using var pool = new AutoreleasePool();
        var center = NSNotificationCenter.New();
        try
        {
            var name = NSString.FromString("Pomme.Tests.FirstFailure");
            var first = new InvalidOperationException("first notification failure");
            var calls = 0;

            using var handler = new NSNotificationHandler(_ =>
            {
                var n = ++calls;
                throw n == 1 ? first : new Exception($"later-{n}");
            });

            var token = center.AddObserverForNameObjectQueueUsingBlock(name, default, default, handler);
            try
            {
                center.PostNotificationNameObject(name, default);
                center.PostNotificationNameObject(name, default);
                Assert.AreEqual(2, calls);
                Assert.AreSame(first, handler.Exception);
            }
            finally
            {
                center.RemoveObserver(token);
            }

            handler.Dispose();
            Assert.AreSame(first, handler.Exception);
        }
        finally
        {
            objc_release(center);
        }
    }

    [TestMethod]
    public void NullDisposedAndNilReceiversAreValidated()
    {
        using var pool = new AutoreleasePool();
        Assert.ThrowsExactly<ArgumentNullException>(() => new NSArrayEnumerationHandler(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new NSNotificationHandler(null!));

        var array = CreateStringArray("only");
        var indexes = NSIndexSet.IndexSetWithIndexesInRange(new NSRange(0, 1));
        Assert.ThrowsExactly<ArgumentNullException>(() => array.EnumerateObjectsUsingBlock((NSArrayEnumerationHandler)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => array.EnumerateObjectsWithOptionsUsingBlock(default, (NSArrayEnumerationHandler)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => array.EnumerateObjectsAtIndexesOptionsUsingBlock(indexes, default, (NSArrayEnumerationHandler)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => default(NSArray).EnumerateObjectsUsingBlock((NSArrayEnumerationHandler)null!));

        var arrayHandler = new NSArrayEnumerationHandler((ObjCObject _, nuint _, ref bool _) => { });
        arrayHandler.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(() => array.EnumerateObjectsUsingBlock(arrayHandler));
        Assert.ThrowsExactly<ObjectDisposedException>(() => array.EnumerateObjectsWithOptionsUsingBlock(default, arrayHandler));
        Assert.ThrowsExactly<ObjectDisposedException>(() => array.EnumerateObjectsAtIndexesOptionsUsingBlock(indexes, default, arrayHandler));
        Assert.ThrowsExactly<ObjectDisposedException>(() => default(NSArray).EnumerateObjectsUsingBlock(arrayHandler));

        var center = NSNotificationCenter.New();
        try
        {
            var name = NSString.FromString("Pomme.Tests.Validation");
            Assert.ThrowsExactly<ArgumentNullException>(() => center.AddObserverForNameObjectQueueUsingBlock(name, default, default, (NSNotificationHandler)null!));
            Assert.ThrowsExactly<ArgumentNullException>(() => default(NSNotificationCenter).AddObserverForNameObjectQueueUsingBlock(name, default, default, (NSNotificationHandler)null!));

            using var liveNotification = new NSNotificationHandler(_ => { });
            Assert.IsTrue(default(NSNotificationCenter).AddObserverForNameObjectQueueUsingBlock(name, default, default, liveNotification).IsNull);

            liveNotification.Dispose();
            Assert.ThrowsExactly<ObjectDisposedException>(() => center.AddObserverForNameObjectQueueUsingBlock(name, default, default, liveNotification));
            Assert.ThrowsExactly<ObjectDisposedException>(() => default(NSNotificationCenter).AddObserverForNameObjectQueueUsingBlock(name, default, default, liveNotification));
        }
        finally
        {
            objc_release(center);
        }
    }

    [TestMethod]
    public void WarmedArrayEnumerationReuseAllocatesNoManagedMemory()
    {
        using var pool = new AutoreleasePool();
        var array = CreateStringArray("a", "b", "c", "d");
        var indexes = NSIndexSet.IndexSetWithIndexesInRange(new NSRange(1, 2));
        var counter = new ArrayCounter();
        using var handler = new NSArrayEnumerationHandler(counter.Invoke);

        // Warm up caches and selectors for all three entry points.
        array.EnumerateObjectsUsingBlock(handler);
        array.EnumerateObjectsWithOptionsUsingBlock(NSEnumerationOptions.NSEnumerationReverse, handler);
        array.EnumerateObjectsAtIndexesOptionsUsingBlock(indexes, default, handler);
        counter.Count = 0;

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1_000; i++)
        {
            array.EnumerateObjectsUsingBlock(handler);
            array.EnumerateObjectsWithOptionsUsingBlock(NSEnumerationOptions.NSEnumerationReverse, handler);
            array.EnumerateObjectsAtIndexesOptionsUsingBlock(indexes, default, handler);
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.AreEqual(10_000, counter.Count);
        Assert.AreEqual(0L, bytes);
        Assert.IsNull(handler.Exception);
    }

    [TestMethod]
    public void WarmedNotificationReuseAllocatesNoManagedMemory()
    {
        using var outer = new AutoreleasePool();
        var center = NSNotificationCenter.New();
        try
        {
            var name = NSString.FromString("Pomme.Tests.ZeroAlloc");
            var counter = new NotificationCounter();
            using var handler = new NSNotificationHandler(counter.Invoke);

            // Warm up registration, posting and removal.
            using (var warmupPool = new AutoreleasePool())
            {
                var warmupToken = center.AddObserverForNameObjectQueueUsingBlock(name, default, default, handler);
                center.PostNotificationNameObject(name, default);
                center.RemoveObserver(warmupToken);
            }
            counter.Count = 0;

            // 1. Repeated delivery on a registered observer allocates zero managed bytes.
            var persistentToken = center.AddObserverForNameObjectQueueUsingBlock(name, default, default, handler);
            long deliveryBytes;
            try
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 1_000; i++)
                {
                    center.PostNotificationNameObject(name, default);
                }
                deliveryBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            finally
            {
                center.RemoveObserver(persistentToken);
            }

            Assert.AreEqual(1_000, counter.Count);
            Assert.AreEqual(0L, deliveryBytes);

            // 2. Repeated registration + post + removal reusing the same handler allocates zero managed bytes.
            counter.Count = 0;
            var beforeReuse = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 500; i++)
            {
                using var iterationPool = new AutoreleasePool();
                var token = center.AddObserverForNameObjectQueueUsingBlock(name, default, default, handler);
                center.PostNotificationNameObject(name, default);
                center.RemoveObserver(token);
            }
            var reuseBytes = GC.GetAllocatedBytesForCurrentThread() - beforeReuse;

            Assert.AreEqual(500, counter.Count);
            Assert.AreEqual(0L, reuseBytes);
            Assert.IsNull(handler.Exception);
        }
        finally
        {
            objc_release(center);
        }
    }

    private static NSArray CreateStringArray(params string[] values)
    {
        var objects = new ObjCObject[values.Length];
        for (var i = 0; i < values.Length; i++)
            objects[i] = NSString.FromString(values[i]);
        fixed (ObjCObject* ptr = objects)
            return NSArray.ArrayWithObjectsCount(ptr, (nuint)objects.Length);
    }

    private sealed class ArrayCounter
    {
        internal int Count;

        internal void Invoke(ObjCObject obj, nuint index, ref bool stop)
        {
            if (!obj.IsNull) Count++;
        }
    }

    private sealed class NotificationCounter
    {
        internal int Count;

        internal void Invoke(NSNotification notification)
        {
            if (!notification.IsNull) Count++;
        }
    }
}
