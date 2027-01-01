// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Runtime.InteropServices;
using static Pomme.Metal;
using static Pomme.ObjCRuntime;

namespace Pomme.Tests;

[TestClass]
public class MetalTests
{
    [TestMethod]
    public void CompilesAndExecutesComputeKernel()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var library = device.CreateLibrary("""
            #include <metal_stdlib>
            using namespace metal;
            kernel void transform(device const float* input [[buffer(0)]],
                                  device float* output [[buffer(1)]],
                                  uint index [[thread_position_in_grid]])
            {
                if (index < 257)
                    output[index] = input[index] * 3.0f + 7.0f;
            }
            """u8, out _);
        using var function = library.CreateFunction("transform"u8);
        using var pipeline = device.CreateComputePipelineState(function);
        using var input = device.CreateSharedBuffer(257 * sizeof(float));
        using var output = device.CreateSharedBuffer(257 * sizeof(float));
        using var queue = device.CreateCommandQueue();

        Assert.AreEqual((nuint)(257 * sizeof(float)), input.Length);
        Assert.IsGreaterThan((nuint)0, pipeline.MaxTotalThreadsPerThreadgroup);
        Assert.IsGreaterThan((nuint)0, pipeline.ThreadExecutionWidth);
        Assert.AreEqual(3 * IntPtr.Size, Marshal.SizeOf<MTLSize>());

        var inputValues = input.AsSpan<float>();
        for (var i = 0; i < inputValues.Length; i++)
            inputValues[i] = i - 128;
        output.AsSpan<float>().Fill(float.NaN);

        // Both factories must retain their autoreleased native results: use them after draining
        // the surrounding pool to exercise their documented owned lifetimes.
        MTLCommandBuffer command;
        using (var creationPool = new AutoreleasePool())
            command = queue.CreateCommandBuffer();
        using (command)
        {
            MTLComputeCommandEncoder encoder;
            using (var creationPool = new AutoreleasePool())
                encoder = command.CreateComputeCommandEncoder();
            using (encoder)
            {
                encoder.SetComputePipelineState(pipeline);
                encoder.SetBuffer(input, 0, 0);
                encoder.SetBuffer(output, 0, 1);
                var width = pipeline.ThreadExecutionWidth;
                var groups = ((nuint)257 + width - 1) / width;
                encoder.DispatchThreadgroups(new MTLSize(groups, 1, 1), new MTLSize(width, 1, 1));
                encoder.EndEncoding();
            }
            command.Commit();
            command.WaitUntilCompleted();
            Assert.AreEqual(MTLCommandBufferStatus.MTLCommandBufferStatusCompleted, command.Status, command.Error);
            Assert.IsNull(command.Error);
        }

        var results = output.AsSpan<float>();
        for (var i = 0; i < results.Length; i++)
            Assert.AreEqual((i - 128) * 3.0f + 7.0f, results[i], $"Element {i}");
    }

    [TestMethod]
    public void InvalidShaderReportsCompilerDiagnostics()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        string? diagnostics = null;
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            using var library = device.CreateLibrary("""
                #include <metal_stdlib>
                using namespace metal;
                kernel void broken(device float* output [[buffer(0)]])
                {
                    output[0] = pomme_undefined_shader_identifier;
                }
                """u8, out diagnostics);
        });
        Assert.IsFalse(string.IsNullOrWhiteSpace(diagnostics));
        Assert.AreEqual(diagnostics, exception.Message);
        StringAssert.Contains(exception.Message, "pomme_undefined_shader_identifier");
    }

    [TestMethod]
    public void MissingFunctionReportsFailure()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var library = device.CreateLibrary("""
            #include <metal_stdlib>
            using namespace metal;
            kernel void noop() {}
            """u8, out _);
        Assert.IsFalse(library.IsNull);
        using var function = library.CreateFunction("noop"u8);
        Assert.IsFalse(function.IsNull);
        Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            using var missing = library.CreateFunction("missing_entry_point"u8);
        });
    }

    [TestMethod]
    public void RejectsInvalidBufferViewsAndUncommittedWait()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => device.CreateSharedBuffer(0));
        using var buffer = device.CreateSharedBuffer(3);
        Assert.ThrowsExactly<ArgumentException>(() => { buffer.AsSpan<int>(); });
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        Assert.ThrowsExactly<InvalidOperationException>(() => command.WaitUntilCompleted());
    }

    [TestMethod]
    public void NullMetalHandlesAreRejected()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        using var encoder = command.CreateComputeCommandEncoder();
        try
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => default(MTLDevice).CreateCommandQueue());
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = default(MTLComputePipelineState).MaxTotalThreadsPerThreadgroup);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = default(MTLComputePipelineState).ThreadExecutionWidth);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = default(MTLBuffer).Length);
            Assert.ThrowsExactly<InvalidOperationException>(() => { default(MTLBuffer).AsSpan<float>(); });
            Assert.ThrowsExactly<InvalidOperationException>(() => default(MTLCommandQueue).CreateCommandBuffer());
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = default(MTLCommandBuffer).Status);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = default(MTLCommandBuffer).Error);
            Assert.ThrowsExactly<InvalidOperationException>(() => default(MTLCommandBuffer).CreateComputeCommandEncoder());
            Assert.ThrowsExactly<InvalidOperationException>(() => default(MTLCommandBuffer).Commit());
            Assert.ThrowsExactly<InvalidOperationException>(() => default(MTLCommandBuffer).WaitUntilCompleted());
            Assert.ThrowsExactly<InvalidOperationException>(() => default(MTLComputeCommandEncoder).EndEncoding());
            Assert.ThrowsExactly<InvalidOperationException>(() => encoder.SetBuffer(default, 0, 0));
        }
        finally
        {
            encoder.EndEncoding();
        }
    }

    [TestMethod]
    public void InvalidUtf8AndOutOfRangeArgumentsAreRejected()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        Assert.ThrowsExactly<ArgumentException>(() =>
        {
            using var invalid = device.CreateLibrary([0xff], out _);
        });
        using var library = device.CreateLibrary("""
            #include <metal_stdlib>
            using namespace metal;
            kernel void noop() {}
            """u8, out _);
        Assert.ThrowsExactly<ArgumentException>(() =>
        {
            using var invalid = library.CreateFunction([0xff]);
        });
        using var buffer = device.CreateSharedBuffer(16);
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        using var encoder = command.CreateComputeCommandEncoder();
        try
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => encoder.SetBuffer(buffer, buffer.Length, 0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => encoder.DispatchThreadgroups(new MTLSize(0, 1, 1), new MTLSize(1, 1, 1)));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => encoder.DispatchThreadgroups(new MTLSize(1, 1, 1), new MTLSize(1, 0, 1)));
        }
        finally
        {
            encoder.EndEncoding();
        }
    }

    [TestMethod]
    public void CommittedCommandBufferRejectsReuse()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        command.Commit();
        command.WaitUntilCompleted();
        Assert.ThrowsExactly<InvalidOperationException>(() => command.Commit());
        Assert.ThrowsExactly<InvalidOperationException>(() => command.CreateComputeCommandEncoder());
    }

    [TestMethod]
    public void MetalCopiesTypedHandlersAndContainsCallbackFailures()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        var reason = new InvalidOperationException("callback failure");
        nint scheduled = 0, completed = 0;
        using var onSchedule = new MTLCommandBufferHandler(value => Interlocked.Exchange(ref scheduled, value.Handle));
        using var onComplete = new MTLCommandBufferHandler(value =>
        {
            Interlocked.Exchange(ref completed, value.Handle);
            throw reason;
        });
        command.AddScheduledHandler(onSchedule);
        command.AddCompletedHandler(onComplete);
        onSchedule.Dispose();
        onComplete.Dispose();
        GC.Collect();
        command.Commit();
        command.WaitUntilCompleted();
        Assert.AreEqual(command.Handle, Volatile.Read(ref scheduled));
        Assert.AreEqual(command.Handle, Volatile.Read(ref completed));
        Assert.IsNull(onSchedule.Exception);
        Assert.AreSame(reason, onComplete.Exception);
        Assert.ThrowsExactly<InvalidOperationException>(() => command.AddCompletedHandler(onComplete));
    }

    [TestMethod]
    public void ProtocolRegistrationsReuseHandlersAndSurviveDisposalBeforeCommit()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        using var first = queue.CreateCommandBuffer();
        using var second = queue.CreateCommandBuffer();
        var firstView = first.AsProtocol;
        var secondView = second.AsProtocol;
        var scheduled = 0;
        var completed = 0;
        using var onSchedule = new MTLCommandBufferHandler(buffer =>
            Interlocked.Or(ref scheduled, buffer == firstView ? 1 : buffer == secondView ? 2 : 0));
        using var onComplete = new MTLCommandBufferHandler(buffer =>
            Interlocked.Or(ref completed, buffer == firstView ? 1 : buffer == secondView ? 2 : 0));

        firstView.AddScheduledHandler(onSchedule);
        firstView.AddCompletedHandler(onComplete);
        var before = GC.GetAllocatedBytesForCurrentThread();
        secondView.AddScheduledHandler(onSchedule);
        secondView.AddCompletedHandler(onComplete);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        onSchedule.Dispose();
        onComplete.Dispose();
        GC.Collect();
        Assert.ThrowsExactly<ObjectDisposedException>(() => secondView.AddScheduledHandler(onSchedule));
        Assert.ThrowsExactly<ObjectDisposedException>(() => secondView.AddCompletedHandler(onComplete));
        first.Commit();
        second.Commit();
        first.WaitUntilCompleted();
        second.WaitUntilCompleted();

        Assert.AreEqual(0L, bytes);
        Assert.IsNull(onSchedule.Exception);
        Assert.IsNull(onComplete.Exception);
        Assert.AreEqual(3, Volatile.Read(ref scheduled));
        Assert.AreEqual(3, Volatile.Read(ref completed));
        Assert.ThrowsExactly<InvalidOperationException>(() => firstView.AddCompletedHandler(onComplete));
    }

    [TestMethod]
    public unsafe void WarmedProtocolRegistrationAndBlockInvocationAllocateNoManagedMemory()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        // Metal normally runs callbacks on another thread. This test receiver invokes
        // the actual native block synchronously so the counter covers the full round trip.
        ObjCClass type;
        fixed (byte* name = "PommeTestImmediateCommandBuffer"u8)
            type = objc_allocateClassPair(NSObject.ClassStatic, (sbyte*)name, 0);
        Assert.IsFalse(type.IsNull);
        try
        {
            delegate* unmanaged<nint, nint, ulong> status = &UncommittedStatus;
            delegate* unmanaged<nint, nint, nint, void> invoke = &InvokeHandler;
            fixed (byte* statusTypes = "Q@:"u8, handlerTypes = "v@:@?"u8)
            {
                Assert.IsTrue(class_addMethod(type, Selector("status"), status, (sbyte*)statusTypes));
                Assert.IsTrue(class_addMethod(type, Selector("addScheduledHandler:"), invoke, (sbyte*)handlerTypes));
                Assert.IsTrue(class_addMethod(type, Selector("addCompletedHandler:"), invoke, (sbyte*)handlerTypes));
            }
            objc_registerClassPair(type);
            var receiver = new NSObject(objc_alloc(type).Handle).Init();
            try
            {
                var command = new MTLCommandBufferProtocol(receiver.Handle);
                var calls = 0;
                using var handler = new MTLCommandBufferHandler(value =>
                {
                    if (value == command) calls++;
                });
                Register(command, handler);
                var before = GC.GetAllocatedBytesForCurrentThread();
                Register(command, handler);
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.IsNull(handler.Exception);
                Assert.AreEqual(4_000, calls);
                Assert.AreEqual(0L, bytes);
            }
            finally { objc_release(receiver); }
        }
        finally { objc_disposeClassPair(type); }

        static ObjCSelector Selector(string name) => Foundation.NSSelectorFromString(Foundation.NSString.FromString(name));

        static void Register(MTLCommandBufferProtocol command, MTLCommandBufferHandler handler)
        {
            for (var i = 0; i < 1_000; i++)
            {
                command.AddScheduledHandler(handler);
                command.AddCompletedHandler(handler);
            }
        }
    }

    [UnmanagedCallersOnly]
    private static ulong UncommittedStatus(nint self, nint selector) => (ulong)MTLCommandBufferStatus.MTLCommandBufferStatusNotEnqueued;

    [UnmanagedCallersOnly]
    private static unsafe void InvokeHandler(nint self, nint selector, nint block)
    {
        // Apple arm64 block literal: isa, flags + reserved, then the invoke pointer.
        var invoke = (delegate* unmanaged[Cdecl]<nint, nint, void>)((nint*)block)[2];
        invoke(block, self);
    }

    [TestMethod]
    public void CopiesShareOneReleaseAndCannotDisposeLaterCommands()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var buffer = device.CreateSharedBuffer(16);
        Assert.AreEqual(buffer.Length, buffer.AsProtocol.Length());
        var alias = buffer;
        alias.Dispose();
        alias.Dispose();
        Assert.IsTrue(buffer.IsNull);
        Assert.IsTrue(buffer.AsProtocol.IsNull);
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = buffer.Length);

        using var queue = device.CreateCommandQueue();
        using var previous = queue.CreateCommandBuffer();
        using var oldEncoder = previous.CreateComputeCommandEncoder();
        oldEncoder.EndEncoding();
        oldEncoder.Dispose();
        previous.Dispose();

        using var current = queue.CreateCommandBuffer();
        using var overlapping = queue.CreateCommandBuffer();
        Assert.AreNotEqual(current.Handle, overlapping.Handle);
        using var encoder = current.CreateComputeCommandEncoder();
        previous.Dispose();
        oldEncoder.Dispose();
        Assert.IsTrue(previous.IsNull);
        Assert.IsTrue(oldEncoder.IsNull);
        Assert.ThrowsExactly<ObjectDisposedException>(() => previous.Commit());
        Assert.ThrowsExactly<ObjectDisposedException>(() => oldEncoder.EndEncoding());
        Assert.IsFalse(encoder.AsProtocol.IsNull);
        encoder.EndEncoding();
        current.Commit();
        overlapping.Commit();
        current.WaitUntilCompleted();
        overlapping.WaitUntilCompleted();
    }

    [TestMethod]
    public void AnOpenEncoderRejectsCommitAndASecondEncoder()
    {
        // Metal aborts the process for both, so the calls must not reach it.
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        var encoder = command.CreateComputeCommandEncoder();
        var copy = command;
        Assert.ThrowsExactly<InvalidOperationException>(() => command.Commit());
        Assert.ThrowsExactly<InvalidOperationException>(() => copy.Commit());
        Assert.ThrowsExactly<InvalidOperationException>(() => command.CreateComputeCommandEncoder());
        encoder.Dispose();

        using (command.CreateComputeCommandEncoder())
            Assert.ThrowsExactly<InvalidOperationException>(() => command.Commit());
        command.Commit();
        command.WaitUntilCompleted();
    }

    [TestMethod]
    public void AnEncoderThatOutlivesItsCommandDoesNotBlockTheNextOne()
    {
        // The next command reuses the state of the disposed one.
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        var abandoned = queue.CreateCommandBuffer();
        var old = abandoned.CreateComputeCommandEncoder();
        abandoned.Dispose();

        using var command = queue.CreateCommandBuffer();
        var encoder = command.CreateComputeCommandEncoder();
        old.Dispose();
        Assert.ThrowsExactly<InvalidOperationException>(() => command.Commit());
        encoder.Dispose();
        command.Commit();
        command.WaitUntilCompleted();
    }

    [TestMethod]
    public void FailedEncodingScopeLeavesTheCommandReadyForAnotherEncoder()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var queue = device.CreateCommandQueue();
        using var command = queue.CreateCommandBuffer();
        using var buffer = device.CreateSharedBuffer(16);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
        {
            using var interrupted = command.CreateComputeCommandEncoder();
            interrupted.SetBuffer(buffer, buffer.Length, 0);
        });

        using var encoder = command.CreateComputeCommandEncoder();
        var copy = encoder;
        copy.EndEncoding();
        Assert.IsTrue(encoder.IsNull);
        Assert.ThrowsExactly<ObjectDisposedException>(() => encoder.EndEncoding());
        command.Commit();
        command.WaitUntilCompleted();
    }

    [TestMethod]
    public void WarmedComputeDispatchAllocatesNoManagedMemory()
    {
        RequireMacOS();
        using var pool = new AutoreleasePool();
        using var device = GetDevice();
        using var library = device.CreateLibrary("""
            #include <metal_stdlib>
            using namespace metal;
            kernel void increment(device int* data [[buffer(0)]],
                                  uint index [[thread_position_in_grid]])
            {
                if (index < 64)
                    data[index] += 1;
            }
            """u8, out _);
        using var function = library.CreateFunction("increment"u8);
        using var pipeline = device.CreateComputePipelineState(function);
        using var buffer = device.CreateSharedBuffer(64 * sizeof(int));
        using var queue = device.CreateCommandQueue();
        buffer.AsSpan<int>().Clear();

        var width = Math.Min(pipeline.ThreadExecutionWidth, pipeline.MaxTotalThreadsPerThreadgroup);
        var grid = new MTLSize(((nuint)64 + width - 1) / width, 1, 1);
        var group = new MTLSize(width, 1, 1);

        // Warm up caches and selectors.
        DispatchOnce(queue, pipeline, buffer, grid, group);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 8; i++)
            DispatchOnce(queue, pipeline, buffer, grid, group);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.AreEqual(0L, bytes);
        var values = buffer.AsSpan<int>();
        for (var i = 0; i < values.Length; i++)
            Assert.AreEqual(9, values[i], $"Element {i}");

        static void DispatchOnce(MTLCommandQueue queue, MTLComputePipelineState pipeline, MTLBuffer buffer, MTLSize grid, MTLSize group)
        {
            using var command = queue.CreateCommandBuffer();
            using (var encoder = command.CreateComputeCommandEncoder())
            {
                encoder.SetComputePipelineState(pipeline);
                encoder.SetBuffer(buffer, 0, 0);
                encoder.DispatchThreadgroups(grid, group);
                encoder.EndEncoding();
            }
            command.Commit();
            command.WaitUntilCompleted();
        }
    }

    private static void RequireMacOS()
    {
        if (!OperatingSystem.IsMacOS())
            Assert.Inconclusive("Metal integration tests require macOS.");
    }

    private static MTLDevice GetDevice()
    {
        var device = CreateSystemDefaultDevice();
        if (device.IsNull)
            Assert.Inconclusive("No Metal-capable device is available.");
        return device;
    }
}
