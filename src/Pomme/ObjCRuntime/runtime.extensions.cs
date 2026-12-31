// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable CS8909 // Unmanaged function pointer comparison

namespace Pomme;


public static unsafe partial class ObjCRuntime
{
    [global::System.Runtime.InteropServices.LibraryImport(ObjCRuntimeLibraryName, EntryPoint = "objc_retain")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    public static partial ObjCRuntime.ObjCObject objc_retain(ObjCRuntime.ObjCObject anObject);
    
    [global::System.Runtime.InteropServices.LibraryImport(ObjCRuntimeLibraryName, EntryPoint = "objc_autorelease")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    public static partial ObjCRuntime.ObjCObject objc_autorelease(ObjCRuntime.ObjCObject anObject);
    
    [global::System.Runtime.InteropServices.LibraryImport(ObjCRuntimeLibraryName, EntryPoint = "objc_release")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    public static partial void objc_release(ObjCRuntime.ObjCClass arg0);

    public static ObjCRuntime.ObjCClass objc_lookUpClass(ReadOnlySpanUtf8 name) => objc_lookUpClass((byte*)name);
}
