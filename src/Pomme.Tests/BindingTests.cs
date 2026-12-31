// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

namespace Pomme.Tests;

[TestClass]
public sealed unsafe class BindingTests
{
    [TestMethod]
    public void StringsPreserveUnicodeAndEmbeddedNulls()
    {
        using var pool = new AutoreleasePool();
        const string expected = "Pômme\0🍏";
        var value = NSString.FromUtf8("Pômme\0🍏"u8);
        Assert.AreEqual((nuint)expected.Length, value.Length());
        Assert.AreEqual(expected, value.ToString());
        Assert.AreEqual(expected, NSString.StringWithString(value).ToString());
        Assert.AreEqual((ushort)'ô', value.CharacterAtIndex(1));
        var empty = NSString.FromUtf8([]);
        Assert.AreNotEqual((nint)0, empty.Handle);
        Assert.AreEqual((nuint)0, empty.Length());
        Assert.AreEqual(string.Empty, empty.ToString());
        Assert.AreEqual((nint)0, NSString.FromUtf8([0xff]).Handle);
        Assert.AreEqual((nuint)0, default(NSString).Length());
        Assert.AreEqual(string.Empty, default(NSString).ToString());
    }

    [TestMethod]
    public void Utf16SpanPreservesNullsAndDoesNotPartiallyWrite()
    {
        using var pool = new AutoreleasePool();
        const string input = "⌘\0Pomme 🍏";
        var value = NSString.FromUtf16(input.AsSpan());
        Assert.IsTrue(NSString.FromString(null).IsNull);
        Assert.IsFalse(NSString.FromString("").IsNull);
        Assert.AreEqual(input, value.ToString());
        Span<char> destination = stackalloc char[input.Length];
        destination.Fill('x');
        Assert.IsFalse(value.TryCopyTo(destination[..^1], out var written));
        Assert.AreEqual(0, written);
        Assert.IsFalse(destination.ContainsAnyExcept('x'));
        Assert.IsTrue(value.TryCopyTo(destination, out written));
        Assert.AreEqual(input.Length, written);
        Assert.IsTrue(destination.SequenceEqual(input));
        Assert.IsTrue(default(NSString).TryCopyTo([], out written));
        Assert.AreEqual(0, written);
    }

    [TestMethod]
    public void TypedConstructionAndEqualityUsePointerIdentity()
    {
        using var pool = new AutoreleasePool();
        var queue = NSOperationQueue.New();
        var second = NSOperationQueue.Alloc().Init();
        try
        {
            Assert.IsFalse(queue.IsNull);
            Assert.IsFalse(second.IsNull);
            Assert.IsTrue(queue != second);
            Assert.IsTrue(queue == new NSOperationQueue(queue.Handle));
            Assert.IsTrue(queue.AsNSObject.Equals(new NSObject(queue.Handle)));
            Assert.IsTrue(default(NSCopyingProtocol).IsNull);
            Assert.IsNull(typeof(Metal.MTLCaptureManager).GetMethod("New"));
            Assert.IsNull(typeof(Metal.MTLCaptureManager).GetMethod("Init"));
            Assert.IsNull(typeof(NSCopyingProtocol).GetMethod("Alloc"));
            Assert.IsNull(typeof(CoreBluetooth.CBManager).GetMethod("New"));
            Assert.IsNotNull(typeof(CoreBluetooth.CBCentralManager).GetMethod("New"));
            Assert.IsNotNull(typeof(CoreBluetooth.CBPeripheralManager).GetMethod("New"));
            Assert.IsNotNull(typeof(PencilKit.PKLassoTool).GetMethod("New"));
            Assert.IsTrue(queue.AsNSObjectProtocol.RespondsToSelector(NSSelectorFromString(NSString.FromString("operationCount"))));
        }
        finally
        {
            objc_release(second);
            objc_release(queue);
        }
    }

    [TestMethod]
    public void SpanCopyAndIdentityDoNotAllocateAfterWarmup()
    {
        using var pool = new AutoreleasePool();
        var original = NSString.FromString("sample");
        var alias = new NSString(original.Handle);
        Span<char> buffer = stackalloc char[6];
        original.TryCopyTo(buffer, out _);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var sum = 0;
        for (int i = 0; i < 10_000; i++)
            if (alias == original && original.Equals(alias) && !alias.IsNull && alias.TryCopyTo(buffer, out var length))
                sum += length;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(60_000, sum);
        Assert.AreEqual(0L, bytes);
    }

    [TestMethod]
    public void RectanglesRoundTripThroughNativeNSValue()
    {
        using var pool = new AutoreleasePool();
        var rect = new CoreFoundation.CGRect(2, 4, 8, 16);
        Assert.AreEqual(rect, NSValue.ValueWithRect(rect).RectValue());
        Assert.AreEqual(new CoreFoundation.CGPoint(2, 4), rect.origin);
        Assert.AreEqual(new CoreFoundation.CGSize(8, 16), rect.size);
        var range = new NSRange(3, 5);
        Assert.AreEqual(range, NSValue.ValueWithRange(range).RangeValue());
    }

    [TestMethod]
    public void CategoryMessagesPassAndReturnRanges()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("red apple"u8);
        var apple = NSString.FromUtf8("apple"u8);
        var range = value.RangeOfString(apple);
        Assert.AreEqual((nuint)4, range.location);
        Assert.AreEqual((nuint)5, range.length);
        Assert.IsTrue(value.SubstringWithRange(range).IsEqualToString(apple));
        Assert.IsFalse(value.HasPrefix(apple));
    }

    [TestMethod]
    public void ProtocolViewsPreserveIdentityAndOwnership()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("Pomme"u8);
        var obj = value.AsNSObject.AsNSObjectProtocol;
        Assert.AreEqual(value.Handle, obj.Handle);
        Assert.AreEqual(value.Handle, value.AsNSSecureCodingProtocol.AsNSCodingProtocol.Handle);
        Assert.IsTrue(obj.ConformsToProtocol(NSCopyingProtocol.Protocol));
        Assert.IsTrue(obj.CanInvoke_DebugDescription());
        Assert.IsFalse(default(NSObjectProtocol).CanInvoke_DebugDescription());
        Assert.IsTrue(obj.RespondsToSelector(NSSelectorFromString(NSString.FromUtf8("length"u8))));
        Assert.IsFalse(obj.RespondsToSelector(NSSelectorFromString(NSString.FromUtf8("pommeMissingMethod:"u8))));
        var copy = value.AsNSCopyingProtocol.CopyWithZone(null);
        try
        {
            Assert.IsTrue(obj.IsEqual(copy));
        }
        finally
        {
            objc_release(copy);
        }
    }

    [TestMethod]
    public void RetainedObjectOutlivesNestedPool()
    {
        using var outer = new AutoreleasePool();
        ObjCObject retained;
        using (var inner = new AutoreleasePool())
            retained = objc_retain(NSString.FromUtf8("An NSString longer than a tagged pointer."u8));
        try
        {
            Assert.AreEqual("An NSString longer than a tagged pointer.", new NSString(retained.Handle).ToString());
        }
        finally
        {
            objc_release(retained);
        }
    }

    [TestMethod]
    public void GlobalsAndExternalFunctionsUseNativeStorage()
    {
        using var pool = new AutoreleasePool();
        Assert.AreEqual("NSString", NSStringFromClass(NSString.ClassStatic).ToString());
        Assert.AreEqual(NSString.ClassStatic, NSClassFromString(NSString.FromUtf8("NSString"u8)));
        Assert.IsGreaterThan(0.0, NSFoundationVersionNumber);
        Assert.IsGreaterThan((nuint)0, NSDefaultRunLoopMode.Length());
        var rect = CoreGraphics.CGRectZero;
        rect.size = new() { width = 8, height = 13 };
        var moved = CoreGraphics.CGRectOffset(rect, 5, 7);
        Assert.AreEqual(5.0, moved.origin.x);
        Assert.AreEqual(7.0, moved.origin.y);
        Assert.AreEqual(13.0, moved.size.height);
        Assert.IsTrue(CoreGraphics.CGRectContainsPoint(moved, new() { x = 6, y = 8 }));
        Assert.IsFalse(CoreGraphics.CGRectContainsPoint(moved, default));
    }

    [TestMethod]
    public void Arm64LayoutsMatchHeaders()
    {
        Assert.AreEqual(sizeof(nint), sizeof(NSString));
        Assert.AreEqual(sizeof(nint), sizeof(NSCopyingProtocol));
        Assert.AreEqual(16, sizeof(NSRange));
        Assert.AreEqual((nint)8, Marshal.OffsetOf<NSRange>(nameof(NSRange.length)));
        Assert.AreEqual(32, sizeof(CoreFoundation.CGRect));
        Assert.AreEqual(48, sizeof(Metal.MTLRegion));
        Assert.AreEqual((nint)24, Marshal.OffsetOf<Metal.MTLRegion>(nameof(Metal.MTLRegion.size)));
    }

    [TestMethod]
    public void WarmedDispatchAllocatesNoManagedMemory()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("Pomme"u8);
        var selector = NSSelectorFromString(NSString.FromUtf8("length"u8));
        var target = value.AsNSObjectProtocol;
        _ = target.RespondsToSelector(selector);
        _ = value.Length();
        _ = value.CharacterAtIndex(0);
        _ = NSFoundationVersionNumber;
        var before = GC.GetAllocatedBytesForCurrentThread();
        nuint sum = 0;
        for (var i = 0; i < 10_000; i++)
            if (target.RespondsToSelector(selector) && NSFoundationVersionNumber > 0)
                sum += value.Length() + value.CharacterAtIndex(0);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual((nuint)850_000, sum);
        Assert.AreEqual(0L, bytes);
    }
}
