// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using static Pomme.ObjCRuntime;

namespace Pomme;

public static unsafe partial class Metal
{
    /// <summary>Returns an owned default device, or a null handle when no Metal device is available.</summary>
    /// <remarks>
    /// Available on macOS. Dispose each owned handle exactly once. Copying a handle does not retain
    /// its object; never dispose both copies or use any copy after disposal. Use an
    /// <see cref="AutoreleasePool"/> around Metal work. All interacting resources must belong to the same device.
    /// </remarks>
    public static MTLDevice CreateSystemDefaultDevice()
    {
        // Command-line applications must load CoreGraphics before requesting the GPU.
        _ = CoreGraphics.Native.Library;
        return new MTLDevice(MTLCreateSystemDefaultDevice().Handle);
    }

    /// <summary>An owned Metal device. Copies alias the same ownership; dispose only once.</summary>
    public readonly record struct MTLDevice(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>
        /// Compiles UTF-8 MSL synchronously using the system Metal compiler, without invoking Xcode tools.
        /// Returns an owned library and any diagnostics supplied by Metal.
        /// </summary>
        /// <exception cref="InvalidOperationException">Compilation failed; the message contains compiler diagnostics.</exception>
        public MTLLibrary CreateLibrary(ReadOnlySpan<byte> source, out string? diagnostics)
        {
            RequireHandle(Handle);
            using var pool = new AutoreleasePool();
            var text = Foundation.NSString.FromUtf8(source);
            if (text.Handle == 0) throw new ArgumentException("Expected valid UTF-8.", nameof(source));
            Foundation.NSError error = default;
            var library = new MTLDeviceProtocol(Handle).NewLibraryWithSourceOptionsError(text, default, &error);
            try
            {
                diagnostics = DescribeError(error);
            }
            catch
            {
                Release(library.Handle);
                throw;
            }
            if (library.Handle == 0)
                throw new InvalidOperationException(diagnostics ?? "Metal shader compilation failed without diagnostics.");
            return new MTLLibrary(library.Handle);
        }

        /// <summary>Creates an owned compute pipeline, reporting native pipeline errors in the exception message.</summary>
        public MTLComputePipelineState CreateComputePipelineState(MTLFunction function)
        {
            RequireHandle(Handle);
            RequireHandle(function.Handle);
            using var pool = new AutoreleasePool();
            Foundation.NSError error = default;
            var pipeline = new MTLDeviceProtocol(Handle).NewComputePipelineStateWithFunctionError(new(function.Handle), &error);
            if (pipeline.Handle == 0)
                throw new InvalidOperationException(DescribeError(error) ?? "Metal compute pipeline creation failed.");
            return new MTLComputePipelineState(pipeline.Handle);
        }

        /// <summary>Allocates an owned CPU/GPU shared buffer of the given byte length.</summary>
        public MTLBuffer CreateSharedBuffer(nuint length)
        {
            RequireHandle(Handle);
            if (length == 0)
                throw new ArgumentOutOfRangeException(nameof(length));
            // MTLResourceStorageModeShared and MTLCPUCacheModeDefaultCache both have value zero.
            var buffer = new MTLDeviceProtocol(Handle).NewBufferWithLengthOptions(length, 0);
            return new MTLBuffer(RequireCreated(buffer.Handle, "shared buffer"));
        }

        /// <summary>Creates an owned command queue.</summary>
        public MTLCommandQueue CreateCommandQueue()
        {
            RequireHandle(Handle);
            return new(RequireCreated(new MTLDeviceProtocol(Handle).NewCommandQueue().Handle, "command queue"));
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>An owned compiled library. Copies alias the same ownership; dispose only once.</summary>
    public readonly record struct MTLLibrary(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>Returns an owned function with the given UTF-8 name; throws if it is absent.</summary>
        public MTLFunction CreateFunction(ReadOnlySpan<byte> name)
        {
            RequireHandle(Handle);
            using var pool = new AutoreleasePool();
            var text = Foundation.NSString.FromUtf8(name);
            if (text.Handle == 0) throw new ArgumentException("Expected valid UTF-8.", nameof(name));
            var function = new MTLLibraryProtocol(Handle).NewFunctionWithName(text);
            return new MTLFunction(RequireCreated(function.Handle, "function (check the entry-point name)"));
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>An owned shader function. Copies alias the same ownership; dispose only once.</summary>
    public readonly record struct MTLFunction(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;
        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>An owned compute pipeline. Copies alias the same ownership; dispose only once.</summary>
    public readonly record struct MTLComputePipelineState(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;
        /// <summary>The largest threadgroup supported by this pipeline.</summary>
        public nuint MaxTotalThreadsPerThreadgroup
        {
            get
            {
                RequireHandle(Handle);
                return new MTLComputePipelineStateProtocol(Handle).MaxTotalThreadsPerThreadgroup();
            }
        }

        /// <summary>Number of threads executed together by the GPU.</summary>
        public nuint ThreadExecutionWidth
        {
            get
            {
                RequireHandle(Handle);
                return new MTLComputePipelineStateProtocol(Handle).ThreadExecutionWidth();
            }
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>An owned buffer. Copies alias the same ownership; dispose only once.</summary>
    public readonly record struct MTLBuffer(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;
        /// <summary>The byte length of this buffer.</summary>
        public nuint Length
        {
            get
            {
                RequireHandle(Handle);
                return new MTLBufferProtocol(Handle).Length();
            }
        }

        /// <summary>Returns a borrowed CPU view of the entire buffer, measured in elements of T.</summary>
        /// <remarks>
        /// Use only with shared buffers. The byte length must be a multiple of sizeof(T).
        /// The view is invalid after buffer disposal. Finish CPU writes before committing GPU work;
        /// wait for successful GPU completion before reading or writing this view again.
        /// </remarks>
        public Span<T> AsSpan<T>() where T : unmanaged
        {
            var length = Length;
            if (length % (nuint)sizeof(T) != 0)
                throw new ArgumentException("The buffer byte length is not a multiple of the element size.");
            var count = checked((int)(length / (nuint)sizeof(T)));
            var contents = new MTLBufferProtocol(Handle).Contents();
            if (contents == null)
                throw new InvalidOperationException("The Metal buffer is not CPU-accessible.");
            return new Span<T>(contents, count);
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>An owned command queue. Copies alias the same ownership; dispose only once.</summary>
    public readonly record struct MTLCommandQueue(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>Creates an owned command buffer, retaining the native autoreleased result.</summary>
        public MTLCommandBuffer CreateCommandBuffer()
        {
            RequireHandle(Handle);
            using var pool = new AutoreleasePool();
            var value = new MTLCommandQueueProtocol(Handle).CommandBuffer();
            return new(objc_retain(new ObjCObject(RequireCreated(value.Handle, "command buffer"))).Handle);
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>A reusable block for scheduled and completed command buffer notifications.</summary>
    /// <remarks>
    /// The callback receives a borrowed protocol view on a Metal thread. It must run synchronously.
    /// Dispose once registration is complete; Metal's native copies keep the callback alive.
    /// </remarks>
    public sealed class MTLCommandBufferHandler : IDisposable
    {
        internal readonly ObjCBlock Block;

        /// <summary>Create one managed callback and its native block.</summary>
        public MTLCommandBufferHandler(Action<MTLCommandBufferProtocol> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Block = ObjCBlock.CreateObjectHandler(handle => callback(new(handle)));
        }

        /// <summary>The first managed callback failure, if any. Inspect after completion.</summary>
        public Exception? Exception => Block.Exception;

        /// <summary>Release the caller's ownership without cancelling registered notifications.</summary>
        public void Dispose() => Block.Dispose();
    }

    /// <summary>An owned command buffer. Copies alias the same ownership; dispose only once.</summary>
    /// <remarks>End all encoders before committing, commit once, and wait before reading shared output.</remarks>
    public readonly record struct MTLCommandBuffer(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;
        /// <summary>The native submission and completion state of this command buffer.</summary>
        public MTLCommandBufferStatus Status
        {
            get
            {
                RequireHandle(Handle);
                return new MTLCommandBufferProtocol(Handle).Status();
            }
        }

        /// <summary>The native error description, or null when no error is present.</summary>
        public string? Error
        {
            get
            {
                RequireHandle(Handle);
                using var pool = new AutoreleasePool();
                return DescribeError(new MTLCommandBufferProtocol(Handle).Error());
            }
        }

        /// <summary>Creates an owned encoder, retaining the native autoreleased result.</summary>
        public MTLComputeCommandEncoder CreateComputeCommandEncoder()
        {
            RequireUncommitted();
            using var pool = new AutoreleasePool();
            var value = new MTLCommandBufferProtocol(Handle).ComputeCommandEncoder();
            return new(objc_retain(new ObjCObject(RequireCreated(value.Handle, "compute command encoder"))).Handle);
        }

        /// <summary>Register a scheduling notification before committing this buffer.</summary>
        public void AddScheduledHandler(MTLCommandBufferHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            RequireUncommitted();
            handler.Block.WithHandle(new MTLCommandBufferProtocol(Handle), static (pointer, command) => command.AddScheduledHandler(pointer));
        }

        /// <summary>Register a completion notification before committing this buffer.</summary>
        public void AddCompletedHandler(MTLCommandBufferHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            RequireUncommitted();
            handler.Block.WithHandle(new MTLCommandBufferProtocol(Handle), static (pointer, command) => command.AddCompletedHandler(pointer));
        }

        private void RequireUncommitted()
        {
            if (Status >= MTLCommandBufferStatus.MTLCommandBufferStatusCommitted)
                throw new InvalidOperationException("The command buffer has already been committed.");
        }

        /// <summary>Submit this buffer for execution once all encoders have ended.</summary>
        public void Commit()
        {
            RequireUncommitted();
            new MTLCommandBufferProtocol(Handle).Commit();
        }

        /// <summary>Blocks until previously committed work finishes; throws on GPU execution failure.</summary>
        public void WaitUntilCompleted()
        {
            if (Status < MTLCommandBufferStatus.MTLCommandBufferStatusCommitted)
                throw new InvalidOperationException("Commit the command buffer before waiting for completion.");
            new MTLCommandBufferProtocol(Handle).WaitUntilCompleted();
            if (Status != MTLCommandBufferStatus.MTLCommandBufferStatusCompleted)
                throw new InvalidOperationException(Error ?? "Metal command execution failed.");
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>An owned compute encoder. Copies alias the same ownership; dispose only once.</summary>
    /// <remarks>Call EndEncoding exactly once before committing. Dispose releases ownership; it does not end encoding.</remarks>
    public readonly record struct MTLComputeCommandEncoder(nint Handle) : IDisposable
    {
        /// <summary>Whether this handle is nil.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>Select the pipeline for subsequent dispatches. Use a pipeline from the same device.</summary>
        public void SetComputePipelineState(MTLComputePipelineState pipeline)
        {
            RequireHandle(Handle);
            RequireHandle(pipeline.Handle);
            new MTLComputeCommandEncoderProtocol(Handle).SetComputePipelineState(new(pipeline.Handle));
        }

        /// <summary>Binds a buffer at an argument index. Offset is in bytes and must meet the shader's alignment requirements.</summary>
        public void SetBuffer(MTLBuffer buffer, nuint offset, nuint index)
        {
            RequireHandle(Handle);
            if (offset >= buffer.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));
            new MTLComputeCommandEncoderProtocol(Handle).SetBufferOffsetAtIndex(new(buffer.Handle), offset, index);
        }

        /// <summary>Dispatches a uniform grid. The kernel must bounds-check any padded threads.</summary>
        /// <remarks>
        /// Bind a pipeline first. Threadgroup dimensions must satisfy both device limits and
        /// the pipeline's MaxTotalThreadsPerThreadgroup; argument layouts must match the shader.
        /// </remarks>
        public void DispatchThreadgroups(MTLSize threadgroupsPerGrid, MTLSize threadsPerThreadgroup)
        {
            RequireHandle(Handle);
            ValidateSize(threadgroupsPerGrid, nameof(threadgroupsPerGrid));
            ValidateSize(threadsPerThreadgroup, nameof(threadsPerThreadgroup));
            new MTLComputeCommandEncoderProtocol(Handle).DispatchThreadgroupsThreadsPerThreadgroup(threadgroupsPerGrid, threadsPerThreadgroup);
        }

        /// <summary>Finish encoding once, before committing the command buffer.</summary>
        public void EndEncoding()
        {
            RequireHandle(Handle);
            new MTLComputeCommandEncoderProtocol(Handle).AsMTLCommandEncoderProtocol.EndEncoding();
        }

        /// <summary>Release this ownership reference exactly once, including across copies.</summary>
        public void Dispose() => Release(Handle);
    }

    /// <summary>Native Metal texture or grid origin.</summary>
    public partial record struct MTLOrigin
    {
        /// <summary>Create an origin in texels or grid coordinates.</summary>
        public MTLOrigin(nuint x, nuint y, nuint z) => (this.x, this.y, this.z) = (x, y, z);
    }

    /// <summary>A Metal origin and extent.</summary>
    public partial record struct MTLRegion
    {
        /// <summary>Create a region with an explicit origin and extent.</summary>
        public MTLRegion(MTLOrigin origin, MTLSize size) => (this.origin, this.size) = (origin, size);
    }

    /// <summary>Native Metal grid dimensions, each represented by NSUInteger.</summary>
    public partial record struct MTLSize
    {
        /// <summary>Create grid or threadgroup dimensions.</summary>
        public MTLSize(nuint width, nuint height, nuint depth) =>
            (this.width, this.height, this.depth) = (width, height, depth);
    }

    private static void ValidateSize(MTLSize size, string name)
    {
        if (size.width == 0 || size.height == 0 || size.depth == 0)
            throw new ArgumentOutOfRangeException(name, "All grid dimensions must be positive.");
    }

    private static void RequireHandle(nint handle)
    {
        if (handle == 0)
            throw new InvalidOperationException("The Metal handle is null.");
    }

    private static nint RequireCreated(nint handle, string kind)
    {
        if (handle == 0)
            throw new InvalidOperationException($"Metal could not create the {kind}.");
        return handle;
    }

    private static string? DescribeError(Foundation.NSError error) =>
        error.Handle == 0 ? null : error.LocalizedDescription().ToString();

    private static void Release(nint handle)
    {
        if (handle != 0)
            objc_release(new ObjCObject(handle));
    }
}
