// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

namespace Pomme.Tests;

[TestClass]
public sealed unsafe class FrameworkTests
{
    [TestMethod]
    public void QualifiedObjectTypesPreserveNativePointerDepth()
    {
        // MXLaunchTaskID is a const NSString *const, whereas the error is NSError **.
        delegate* managed<NSString, NSError*, bool> extend = &MetricKit.MXMetricManager.ExtendLaunchMeasurementForTaskIDError;
        Assert.IsTrue(extend != null);
        var type = NSObject.ClassStatic;
        var header = new objc_object { isa = type };
        Assert.AreEqual(type, header.isa);
        Assert.IsGreaterThan(0, objc_getClassList(null, 0));
        using var pool = new AutoreleasePool();
        Assert.AreEqual(NSProtocolFromString(NSString.FromUtf8("NSCopying"u8)), NSCopyingProtocol.Protocol);
    }

    [TestMethod]
    public void AppKitCategoryKeepsFoundationReceiver()
    {
        using var pool = new AutoreleasePool();
        var value = NSString.FromUtf8("Pomme"u8);
        var category = value.AsAppKit();
        Assert.AreEqual(value.Handle, category.Receiver.Handle);
        Assert.AreEqual(value.Handle, category.AsNSPasteboardWritingProtocol.Handle);
        Assert.AreEqual("public.utf8-plain-text", AppKit.NSPasteboardTypeString.ToString());
        Assert.IsTrue(value.AsNSObject.AsNSObjectProtocol.ConformsToProtocol(AppKit.NSPasteboardWritingProtocol.Protocol));
    }

    [TestMethod]
    public void SecondaryFrameworkUsesItsOwnExportTable()
    {
        fixed (byte* bytes = "Pômme 🍏"u8)
        {
            var value = JavaScriptCore.JSStringCreateWithUTF8CString((sbyte*)bytes);
            Assert.IsTrue(value != null);
            try
            {
                Assert.AreEqual((nuint)8, JavaScriptCore.JSStringGetLength(value));
            }
            finally
            {
                JavaScriptCore.JSStringRelease(value);
            }
        }
    }

    [TestMethod]
    public void MatterClassResolvesWithoutCreatingDevices()
    {
        using var pool = new AutoreleasePool();
        Assert.AreEqual("MTRDevice", NSStringFromClass(Matter.MTRDevice.ClassStatic).ToString());
    }

    [TestMethod]
    public void NativeSubclassCallsManagedProtocolImplementation()
    {
        using var pool = new AutoreleasePool();
        ObjCClass type;
        fixed (byte* name = "PommeTestCopyingObject"u8)
            type = objc_allocateClassPair(NSObject.ClassStatic, (sbyte*)name, 0);
        Assert.AreNotEqual((nint)0, type.Handle);
        try
        {
            var selector = NSSelectorFromString(NSString.FromUtf8("copyWithZone:"u8));
            delegate* unmanaged<nint, nint, void*, nint> implementation = &Copy;
            fixed (byte* encoding = "@@:^v"u8)
                Assert.IsTrue(class_addMethod(type, selector, implementation, (sbyte*)encoding));
            Assert.IsTrue(class_addProtocol(type, NSCopyingProtocol.Protocol));
            objc_registerClassPair(type);
            Assert.IsTrue(class_conformsToProtocol(type, NSCopyingProtocol.Protocol));
            Assert.IsTrue(class_respondsToSelector(type, selector));
            var instance = new NSObject(class_createInstance(type, 0).Handle).Init();
            try
            {
                Assert.AreNotEqual((nint)0, instance.Handle);
                var copy = new NSCopyingProtocol(instance.Handle).CopyWithZone(null);
                try
                {
                    Assert.AreEqual(instance.Handle, copy.Handle);
                }
                finally
                {
                    objc_release(copy);
                }
            }
            finally
            {
                objc_release(instance);
            }
        }
        finally
        {
            objc_disposeClassPair(type);
        }
    }

    // An immutable instance may return itself, but copy must transfer an ownership reference.
    [UnmanagedCallersOnly]
    private static nint Copy(nint self, nint selector, void* zone)
    {
        try
        {
            return objc_retain(new ObjCObject(self)).Handle;
        }
        catch
        {
            return 0;
        }
    }
}
