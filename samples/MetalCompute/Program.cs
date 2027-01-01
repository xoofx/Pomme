// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;
using static Pomme.Metal;

using var pool = new AutoreleasePool();
using var device = CreateSystemDefaultDevice();
if (device.IsNull)
{
    Console.Error.WriteLine("No Metal device available.");
    return 77;
}

// A moving average illustrates neighboring reads and a partially filled final threadgroup.
const int count = 1003;
using var library = device.CreateLibrary("""
    #include <metal_stdlib>
    using namespace metal;
    kernel void smooth(device const float* samples [[buffer(0)]],
                       device float* result [[buffer(1)]],
                       constant uint& count [[buffer(2)]],
                       uint i [[thread_position_in_grid]])
    {
        if (i >= count) return;
        float left = samples[i == 0 ? 0 : i - 1];
        float right = samples[min(i + 1, count - 1)];
        result[i] = (left + 2.0f * samples[i] + right) * 0.25f;
    }
    """u8, out var diagnostics);
if (diagnostics != null) Console.WriteLine(diagnostics);
using var function = library.CreateFunction("smooth"u8);
using var pipeline = device.CreateComputePipelineState(function);
using var input = device.CreateSharedBuffer(count * sizeof(float));
using var output = device.CreateSharedBuffer(count * sizeof(float));
using var size = device.CreateSharedBuffer(sizeof(uint));
var samples = input.AsSpan<float>();
for (int i = 0; i < count; i++) samples[i] = (i * 13) % 31;
size.AsSpan<uint>()[0] = count;
output.AsSpan<float>().Fill(float.NaN);

using var queue = device.CreateCommandQueue();
nint scheduled = 0, completed = 0;
using var onSchedule = new MTLCommandBufferHandler(buffer => Interlocked.Exchange(ref scheduled, buffer.Handle));
using var onComplete = new MTLCommandBufferHandler(buffer => Interlocked.Exchange(ref completed, buffer.Handle));
Dispatch();
var before = GC.GetAllocatedBytesForCurrentThread();
for (var i = 0; i < 8; i++) Dispatch();
var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
if (allocated != 0) throw new InvalidOperationException($"Warmed dispatch allocated {allocated} managed bytes.");

void Dispatch()
{
    using var command = queue.CreateCommandBuffer();
    using (var encoder = command.CreateComputeCommandEncoder())
    {
        encoder.SetComputePipelineState(pipeline);
        encoder.SetBuffer(input, 0, 0);
        encoder.SetBuffer(output, 0, 1);
        encoder.SetBuffer(size, 0, 2);
        var width = pipeline.ThreadExecutionWidth;
        encoder.DispatchThreadgroups(new((count + width - 1) / width, 1, 1), new(width, 1, 1));
    } // Dispose ends encoding, including on an early exit.

    Interlocked.Exchange(ref scheduled, 0);
    Interlocked.Exchange(ref completed, 0);
    var protocol = command.AsProtocol;
    protocol.AddScheduledHandler(onSchedule);
    protocol.AddCompletedHandler(onComplete);
    command.Commit();
    command.WaitUntilCompleted();
    var error = onSchedule.Exception ?? onComplete.Exception;
    if (error != null || Volatile.Read(ref scheduled) != command.Handle || Volatile.Read(ref completed) != command.Handle)
        throw new InvalidOperationException("Metal command notification failed.", error);
}

var results = output.AsSpan<float>();
for (int i = 0; i < count; i++)
{
    float expected = (samples[Math.Max(i - 1, 0)] + 2 * samples[i] + samples[Math.Min(i + 1, count - 1)]) / 4;
    if (results[i] != expected) throw new InvalidOperationException($"Mismatch at {i}: {results[i]} != {expected}.");
}
Console.WriteLine($"{device.AsProtocol.Name()}: {count} GPU results match the CPU.");
return 0;
