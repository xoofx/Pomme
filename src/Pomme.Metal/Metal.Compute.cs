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
    /// Dispose each owner when done. Copies share one release; disposal invalidates every copy.
    /// Do not race disposal with native calls, borrowed protocol views or spans. Use an
    /// <see cref="AutoreleasePool"/> around Metal work. All interacting resources must belong to the same device.
    /// </remarks>
    public static MTLDevice CreateSystemDefaultDevice()
    {
        // Command-line applications must load CoreGraphics before requesting the GPU.
        _ = CoreGraphics.Native.Library;
        return new MTLDevice(MTLCreateSystemDefaultDevice().Handle);
    }

    /// <summary>An owned Metal device. Copies share one lifetime; disposal invalidates all copies.</summary>
    public readonly record struct MTLDevice : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLDevice(nint handle) => _ownership = new(handle);

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLDeviceProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLDevice));

        /// <summary>
        /// Compiles UTF-8 MSL synchronously using the system Metal compiler, without invoking Xcode tools.
        /// Returns an owned library and any diagnostics supplied by Metal.
        /// </summary>
        /// <exception cref="InvalidOperationException">Compilation failed; the message contains compiler diagnostics.</exception>
        /// <exception cref="ArgumentException">The source is not valid UTF-8.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLLibrary CreateLibrary(ReadOnlySpan<byte> source, out string? diagnostics)
        {
            _ownership.RequireLive();
            using var pool = new AutoreleasePool();
            var text = Foundation.NSString.FromUtf8(source);
            if (text.Handle == 0) throw new ArgumentException("Expected valid UTF-8.", nameof(source));
            Foundation.NSError error = default;
            var library = AsProtocol.NewLibraryWithSourceOptionsError(text, default, &error);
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
        /// <exception cref="InvalidOperationException">The function is null, or Metal could not create the pipeline.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLComputePipelineState CreateComputePipelineState(MTLFunction function)
        {
            _ownership.RequireLive();
            RequireHandle(function.Handle);
            using var pool = new AutoreleasePool();
            Foundation.NSError error = default;
            var pipeline = AsProtocol.NewComputePipelineStateWithFunctionError(function.AsProtocol, &error);
            if (pipeline.Handle == 0)
                throw new InvalidOperationException(DescribeError(error) ?? "Metal compute pipeline creation failed.");
            return new MTLComputePipelineState(pipeline.Handle);
        }

        /// <summary>Allocates an owned CPU/GPU shared buffer of the given byte length.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The length is zero.</exception>
        /// <exception cref="InvalidOperationException">Metal could not create the buffer.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLBuffer CreateSharedBuffer(nuint length)
        {
            _ownership.RequireLive();
            if (length == 0)
                throw new ArgumentOutOfRangeException(nameof(length));
            // MTLResourceStorageModeShared and MTLCPUCacheModeDefaultCache both have value zero.
            var buffer = AsProtocol.NewBufferWithLengthOptions(length, 0);
            return new MTLBuffer(RequireCreated(buffer.Handle, "shared buffer"));
        }

        /// <summary>Creates an owned command queue.</summary>
        /// <exception cref="InvalidOperationException">Metal could not create the queue.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLCommandQueue CreateCommandQueue()
        {
            _ownership.RequireLive();
            return new(RequireCreated(AsProtocol.NewCommandQueue().Handle, "command queue"));
        }

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>An owned compiled library. Copies share one lifetime; disposal invalidates all copies.</summary>
    public readonly record struct MTLLibrary : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLLibrary(nint handle) => _ownership = new(handle);

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLLibraryProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLLibrary));

        /// <summary>Returns an owned function with the given UTF-8 name; throws if it is absent.</summary>
        /// <exception cref="ArgumentException">The name is not valid UTF-8.</exception>
        /// <exception cref="InvalidOperationException">The library has no function with this name.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLFunction CreateFunction(ReadOnlySpan<byte> name)
        {
            _ownership.RequireLive();
            using var pool = new AutoreleasePool();
            var text = Foundation.NSString.FromUtf8(name);
            if (text.Handle == 0) throw new ArgumentException("Expected valid UTF-8.", nameof(name));
            var function = AsProtocol.NewFunctionWithName(text);
            return new MTLFunction(RequireCreated(function.Handle, "function (check the entry-point name)"));
        }

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>An owned shader function. Copies share one lifetime; disposal invalidates all copies.</summary>
    public readonly record struct MTLFunction : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLFunction(nint handle) => _ownership = new(handle);

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLFunctionProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLFunction));

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>An owned compute pipeline. Copies share one lifetime; disposal invalidates all copies.</summary>
    public readonly record struct MTLComputePipelineState : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLComputePipelineState(nint handle) => _ownership = new(handle);

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLComputePipelineStateProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLComputePipelineState));

        /// <summary>The largest threadgroup supported by this pipeline.</summary>
        public nuint MaxTotalThreadsPerThreadgroup
        {
            get
            {
                _ownership.RequireLive();
                return AsProtocol.MaxTotalThreadsPerThreadgroup();
            }
        }

        /// <summary>Number of threads executed together by the GPU.</summary>
        public nuint ThreadExecutionWidth
        {
            get
            {
                _ownership.RequireLive();
                return AsProtocol.ThreadExecutionWidth();
            }
        }

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>An owned buffer. Copies share one lifetime; disposal invalidates all copies.</summary>
    public readonly record struct MTLBuffer : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLBuffer(nint handle) => _ownership = new(handle);

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLBufferProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLBuffer));

        /// <summary>The byte length of this buffer.</summary>
        public nuint Length
        {
            get
            {
                _ownership.RequireLive();
                return AsProtocol.Length();
            }
        }

        /// <summary>Returns a borrowed CPU view of the entire buffer, measured in elements of T.</summary>
        /// <remarks>
        /// Use only with shared buffers. The byte length must be a multiple of sizeof(T).
        /// The view is invalid after buffer disposal. Finish CPU writes before committing GPU work;
        /// wait for successful GPU completion before reading or writing this view again.
        /// </remarks>
        /// <exception cref="ArgumentException">The byte length is not a multiple of the size of T.</exception>
        /// <exception cref="InvalidOperationException">The CPU cannot access the buffer.</exception>
        /// <exception cref="OverflowException">The number of elements does not fit in a managed span.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public Span<T> AsSpan<T>() where T : unmanaged
        {
            var length = Length;
            if (length % (nuint)sizeof(T) != 0)
                throw new ArgumentException("The buffer byte length is not a multiple of the element size.");
            var count = checked((int)(length / (nuint)sizeof(T)));
            var contents = AsProtocol.Contents();
            if (contents == null)
                throw new InvalidOperationException("The Metal buffer is not CPU-accessible.");
            return new Span<T>(contents, count);
        }

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>An owned command queue. Copies share one lifetime; disposal invalidates all copies.</summary>
    public readonly record struct MTLCommandQueue : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLCommandQueue(nint handle) => _ownership = new(handle);

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLCommandQueueProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLCommandQueue));

        /// <summary>Creates an owned command buffer, retaining the native autoreleased result.</summary>
        /// <exception cref="InvalidOperationException">Metal could not create the command buffer.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLCommandBuffer CreateCommandBuffer()
        {
            _ownership.RequireLive();
            using var pool = new AutoreleasePool();
            var value = AsProtocol.CommandBuffer();
            return new(_ownership.RetainChild(RequireCreated(value.Handle, "command buffer")));
        }

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>A reusable block for scheduled and completed command buffer notifications.</summary>
    /// <remarks>
    /// The callback receives a borrowed protocol view on a Metal thread. It must run synchronously.
    /// Reuse across buffers; synchronize shared state if callbacks can overlap. Registration and dispatch
    /// allocate no managed memory after warm-up, excluding the callback's own work.
    /// Dispose once registration is complete; Metal's native copies keep the callback alive.
    /// </remarks>
    public sealed class MTLCommandBufferHandler : IDisposable
    {
        private static readonly ObjCBlock.ObjectSignature s_signature = new("v16@?0@\"<MTLCommandBuffer>\"8\0"u8);
        internal readonly ObjCBlock Block;

        /// <summary>Create one managed callback and its native block.</summary>
        public MTLCommandBufferHandler(Action<MTLCommandBufferProtocol> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Block = s_signature.Create(handle => callback(new(handle)));
        }

        /// <summary>The first managed callback failure, if any. Inspect after completion.</summary>
        public Exception? Exception => Block.Exception;

        /// <summary>Release the caller's ownership without cancelling registered notifications.</summary>
        public void Dispose() => Block.Dispose();
    }

    /// <summary>A borrowed command buffer. Keep it alive until registration returns.</summary>
    public readonly partial struct MTLCommandBufferProtocol
    {
        /// <summary>Register a reusable callback before committing. Metal copies the block.</summary>
        /// <remarks>Disposing the handler after registration does not cancel the scheduling notification.</remarks>
        /// <exception cref="ArgumentNullException">The handler is null.</exception>
        /// <exception cref="InvalidOperationException">The buffer is nil or already committed.</exception>
        /// <exception cref="ObjectDisposedException">The handler has been disposed.</exception>
        public void AddScheduledHandler(MTLCommandBufferHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            RequireUncommitted();
            handler.Block.WithHandle(this, static (pointer, command) => command.AddScheduledHandler(pointer));
        }

        /// <summary>Register a reusable callback before committing. Metal copies the block.</summary>
        /// <remarks>Disposing the handler after registration does not cancel the completion notification.</remarks>
        /// <exception cref="ArgumentNullException">The handler is null.</exception>
        /// <exception cref="InvalidOperationException">The buffer is nil or already committed.</exception>
        /// <exception cref="ObjectDisposedException">The handler has been disposed.</exception>
        public void AddCompletedHandler(MTLCommandBufferHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            RequireUncommitted();
            handler.Block.WithHandle(this, static (pointer, command) => command.AddCompletedHandler(pointer));
        }

        internal void RequireUncommitted()
        {
            RequireHandle(Handle);
            if (Status() >= MTLCommandBufferStatus.MTLCommandBufferStatusCommitted)
                throw new InvalidOperationException("The command buffer has already been committed.");
        }
    }

    /// <summary>An owned command buffer. Copies share one lifetime; disposal invalidates all copies.</summary>
    /// <remarks>End all encoders before committing, commit once, and wait before reading shared output.</remarks>
    public readonly record struct MTLCommandBuffer : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLCommandBuffer(Ownership ownership) => _ownership = ownership;

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLCommandBufferProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLCommandBuffer));

        /// <summary>The native submission and completion state of this command buffer.</summary>
        public MTLCommandBufferStatus Status
        {
            get
            {
                _ownership.RequireLive();
                return AsProtocol.Status();
            }
        }

        /// <summary>The native error description, or null when no error is present.</summary>
        public string? Error
        {
            get
            {
                _ownership.RequireLive();
                using var pool = new AutoreleasePool();
                return DescribeError(AsProtocol.Error());
            }
        }

        /// <summary>Creates an owned encoder, retaining the native autoreleased result.</summary>
        /// <remarks>End this encoder before creating another one. An encoder made through the raw protocol view is not checked.</remarks>
        /// <exception cref="InvalidOperationException">The command buffer has been committed, its last encoder has not ended, or Metal could not create the encoder.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public MTLComputeCommandEncoder CreateComputeCommandEncoder()
        {
            RequireNotEncoding();
            using var pool = new AutoreleasePool();
            var value = AsProtocol.ComputeCommandEncoder();
            return new(_ownership.RetainExclusiveChild(RequireCreated(value.Handle, "compute command encoder")));
        }

        /// <summary>Register a scheduling notification before committing this buffer.</summary>
        public void AddScheduledHandler(MTLCommandBufferHandler handler)
        {
            _ownership.RequireLive();
            AsProtocol.AddScheduledHandler(handler);
        }

        /// <summary>Register a completion notification before committing this buffer.</summary>
        public void AddCompletedHandler(MTLCommandBufferHandler handler)
        {
            _ownership.RequireLive();
            AsProtocol.AddCompletedHandler(handler);
        }

        // Metal aborts the process in these states. That is no exception, so nothing could catch it.
        private void RequireNotEncoding()
        {
            _ownership.RequireLive();
            AsProtocol.RequireUncommitted();
            if (_ownership.HasOpenChild)
                throw new InvalidOperationException("End the compute encoder of this command buffer first.");
        }

        /// <summary>Submit this buffer for execution once all encoders have ended.</summary>
        /// <remarks>An encoder made through the raw protocol view is not checked.</remarks>
        /// <exception cref="InvalidOperationException">The command buffer has already been committed, or its encoder has not ended.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public void Commit()
        {
            RequireNotEncoding();
            AsProtocol.Commit();
        }

        /// <summary>Blocks until previously committed work finishes; throws on GPU execution failure.</summary>
        /// <exception cref="InvalidOperationException">The buffer has not been committed, or its execution failed.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public void WaitUntilCompleted()
        {
            if (Status < MTLCommandBufferStatus.MTLCommandBufferStatusCommitted)
                throw new InvalidOperationException("Commit the command buffer before waiting for completion.");
            AsProtocol.WaitUntilCompleted();
            if (Status != MTLCommandBufferStatus.MTLCommandBufferStatusCompleted)
                throw new InvalidOperationException(Error ?? "Metal command execution failed.");
        }

        /// <summary>Release the shared reference once, even if another copy is disposed.</summary>
        public void Dispose() => _ownership.Dispose();
    }

    /// <summary>An owned compute encoder. Copies share one lifetime; disposal invalidates all copies.</summary>
    /// <remarks>End encoding before committing. EndEncoding and Dispose both consume this owner.
    /// Use the borrowed view for encoding only; do not end encoding through the view.</remarks>
    public readonly record struct MTLComputeCommandEncoder : IDisposable
    {
        private readonly Ownership _ownership;

        internal MTLComputeCommandEncoder(Ownership ownership) => _ownership = ownership;

        /// <summary>Borrow the native pointer until disposal. Zero for nil or disposed owners.</summary>
        public nint Handle => _ownership.Handle;

        /// <summary>Borrow the raw protocol view until disposal. This does not retain the object.</summary>
        public MTLComputeCommandEncoderProtocol AsProtocol => new(Handle);

        /// <summary>Whether this owner is nil or disposed.</summary>
        public bool IsNull => Handle == 0;

        /// <summary>The type name and the pointer. Does not call Metal, and never throws.</summary>
        public override string ToString() => _ownership.Describe(nameof(MTLComputeCommandEncoder));

        /// <summary>Select the pipeline for subsequent dispatches. Use a pipeline from the same device.</summary>
        /// <exception cref="InvalidOperationException">The pipeline is null.</exception>
        /// <exception cref="ObjectDisposedException">This owner has been disposed.</exception>
        public void SetComputePipelineState(MTLComputePipelineState pipeline)
        {
            _ownership.RequireLive();
            RequireHandle(pipeline.Handle);
            AsProtocol.SetComputePipelineState(pipeline.AsProtocol);
        }

        /// <summary>Binds a buffer at an argument index. Offset is in bytes and must meet the shader's alignment requirements.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The offset is not inside the buffer.</exception>
        /// <exception cref="InvalidOperationException">The buffer is null.</exception>
        /// <exception cref="ObjectDisposedException">This encoder has ended, or the buffer has been disposed.</exception>
        public void SetBuffer(MTLBuffer buffer, nuint offset, nuint index)
        {
            _ownership.RequireLive();
            if (offset >= buffer.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));
            AsProtocol.SetBufferOffsetAtIndex(buffer.AsProtocol, offset, index);
        }

        /// <summary>Dispatches a uniform grid. The kernel must bounds-check any padded threads.</summary>
        /// <remarks>
        /// Bind a pipeline first. Threadgroup dimensions must satisfy both device limits and
        /// the pipeline's MaxTotalThreadsPerThreadgroup; argument layouts must match the shader.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">A dimension is zero.</exception>
        /// <exception cref="ObjectDisposedException">This encoder has ended.</exception>
        public void DispatchThreadgroups(MTLSize threadgroupsPerGrid, MTLSize threadsPerThreadgroup)
        {
            _ownership.RequireLive();
            ValidateSize(threadgroupsPerGrid, nameof(threadgroupsPerGrid));
            ValidateSize(threadsPerThreadgroup, nameof(threadsPerThreadgroup));
            AsProtocol.DispatchThreadgroupsThreadsPerThreadgroup(threadgroupsPerGrid, threadsPerThreadgroup);
        }

        /// <summary>Finish encoding and invalidate all copies before committing the command buffer.</summary>
        /// <exception cref="ObjectDisposedException">This encoder has already ended.</exception>
        public void EndEncoding()
        {
            _ownership.RequireLive();
            Dispose();
        }

        /// <summary>End encoding if necessary, then release the encoder exactly once.</summary>
        public void Dispose()
        {
            var handle = _ownership.Detach();
            if (handle == 0) return;
            try
            {
                new MTLCommandEncoderProtocol(handle).EndEncoding();
            }
            finally
            {
                Release(handle);
            }
        }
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
