// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Pomme;

/// <summary>An Objective-C exception caught before returning to managed code.</summary>
/// <remarks>
/// Diagnostics are independent of the throwing thread and its autorelease pool.
/// Containment protects the managed stack, not the state of native objects. Do not retry
/// a failed operation or assume its receiver, out parameters or side effects are valid.
/// This does not translate NSError, memory faults, assertions or process termination.
/// </remarks>
public sealed unsafe class ObjCException : Exception
{
    internal const string Library = "libPommeNative.dylib";

    /// <summary>The native exception name, or a fallback if diagnostics were unavailable.</summary>
    public string Name { get; }

    /// <summary>The native reason, if available.</summary>
    public string Reason { get; }

    /// <summary>The native selector or C symbol being called.</summary>
    public string Operation { get; }

    /// <summary>The native throw stack if supplied by the exception. Separate from the managed stack.</summary>
    public string? NativeStackTrace { get; }

    private ObjCException(string operation, string name, string reason, string? stack)
        : base($"{operation}: {name}: {reason}")
    {
        Operation = operation;
        Name = name;
        Reason = reason;
        NativeStackTrace = stack;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeString
    {
        public char* Characters;
        public nuint Length;

        public readonly string? Copy() => Length == 0 ? null : new string(Characters, 0, checked((int)Length));
    }

    // Mirrors PommeException.h. Only the exceptional path allocates a snapshot.
    [StructLayout(LayoutKind.Sequential)]
    private struct Snapshot
    {
        public NativeString Name;
        public NativeString Reason;
        public NativeString Stack;
    }

    [DllImport(Library, EntryPoint = "pomme_v1_free", ExactSpelling = true)]
    private static extern void Free(nint error);

    [DoesNotReturn]
    internal static void ThrowMessage(nint error, nint selector) => Throw(error, null, selector);

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Throw(nint error, string? operation, nint selector = 0)
    {
        ObjCException exception;
        try
        {
            // Resolve the selector spelling only on failure, inside the snapshot's lifetime.
            operation ??= Marshal.PtrToStringUTF8((nint)ObjCRuntime.sel_getName(new(selector))) ?? "objc_msgSend";
            var snapshot = (Snapshot*)error;
            exception = new ObjCException(operation, snapshot->Name.Copy() ?? "NSException",
                snapshot->Reason.Copy() ?? "Native exception details unavailable.", snapshot->Stack.Copy());
        }
        finally
        {
            Free(error);
        }
        throw exception;
    }
}
