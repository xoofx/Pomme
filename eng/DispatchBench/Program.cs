// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Pomme;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("macos26.0")]

internal static unsafe class Program
{
    private const int Iterations = 1_000_000;
    private const int Samples = 9;

    private static void Main()
    {
        using var pool = new AutoreleasePool();
        var value = Foundation.NSString.FromUtf8("Dispatch benchmark"u8);
        var selector = Foundation.NSSelectorFromString(Foundation.NSString.FromUtf8("length"u8));
        var library = NativeLibrary.Load("/usr/lib/libobjc.A.dylib");
        var send = (delegate* unmanaged<nint, nint, nuint>)NativeLibrary.GetExport(library, "objc_msgSend");

        // A best-case raw baseline: exact, known-safe signature and pre-resolved selector.
        // No unprotected calls in the shipped bindings. Never pass an arbitrary object here.
        nuint Raw()
        {
            nuint sum = 0;
            for (int i = 0; i < Iterations; i++) sum += send(value.Handle, selector.Handle);
            return sum;
        }

        nuint Protected()
        {
            nuint sum = 0;
            for (int i = 0; i < Iterations; i++) sum += value.Length();
            return sum;
        }

        var raw = new double[Samples];
        var guarded = new double[Samples];
        Func<nuint> baseline = Raw, binding = Protected;
        _ = baseline();
        _ = binding();
        for (int i = 0; i < Samples; i++)
        {
            if ((i & 1) == 0) raw[i] = Measure(baseline);
            guarded[i] = Measure(binding);
            if ((i & 1) != 0) raw[i] = Measure(baseline);
        }
        Array.Sort(raw);
        Array.Sort(guarded);
        Console.WriteLine($"{(RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT")} NSString.length, median of {Samples} x {Iterations}: " +
            $"raw {raw[Samples / 2]:F2} ns, protected {guarded[Samples / 2]:F2} ns, 0 managed bytes");
    }

    private static double Measure(Func<nuint> run)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var sum = run();
        var elapsed = Stopwatch.GetTimestamp() - start;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (sum != Iterations * 18 || allocated != 0)
            throw new InvalidOperationException($"Unexpected sum {sum} or allocated bytes {allocated}.");
        return elapsed * 1e9 / Stopwatch.Frequency / Iterations;
    }
}
