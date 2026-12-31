// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Runtime.InteropServices;
using static Pomme.Metal;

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
