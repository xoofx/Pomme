// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using Pomme;
using static Pomme.Foundation;
using static Pomme.Metal;
using static Pomme.ObjCRuntime;
using static Pomme.QuartzCore;

namespace MetalWindows;

[StructLayout(LayoutKind.Sequential)]
internal struct FrameUniforms
{
    public float Time;
    public float Aspect;
    public float Param;
    public float Pulse;
    public float FocusX;
    public float FocusY;
    public uint Scene;
    public uint Palette;
}

internal readonly record struct PresentedFrameInfo(
    nuint TextureWidth,
    nuint TextureHeight,
    nuint DrawableId,
    bool FramebufferOnly);

// Shared Metal render pipeline and command queue used by all independent windows.
// Borrows the caller-owned MTLDevice; the caller must keep the device alive until Dispose completes.
internal sealed unsafe class Renderer : IDisposable
{
    internal const MTLPixelFormat ColorFormat = MTLPixelFormat.MTLPixelFormatBGRA8Unorm;

    private readonly MTLDeviceProtocol _device;
    private readonly MTLLibrary _library;
    private readonly MTLRenderPipelineStateProtocol _pipeline;
    private readonly MTLCommandQueue _queue;
    private bool _disposed;

    internal MTLDeviceProtocol DeviceProtocol => _device;

    internal Renderer(MTLDevice device)
    {
        if (device.IsNull) throw new ArgumentException("Expected a valid Metal device.", nameof(device));
        _device = device.AsProtocol;
        try
        {
            using var source = typeof(Renderer).Assembly.GetManifestResourceStream("Viewport.metal")
                ?? throw new InvalidOperationException("Missing embedded shader resource Viewport.metal.");
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            _library = device.CreateLibrary(bytes.ToArray(), out var diagnostics);
            if (!string.IsNullOrWhiteSpace(diagnostics))
                Console.WriteLine(diagnostics);

            using var vertexFunction = _library.CreateFunction("fullscreenVertex"u8);
            using var fragmentFunction = _library.CreateFunction("viewportFragment"u8);
            _pipeline = CreateRenderPipeline(device, vertexFunction, fragmentFunction);
            _queue = device.CreateCommandQueue();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static MTLRenderPipelineStateProtocol CreateRenderPipeline(
        MTLDevice device, MTLFunction vertexFunction, MTLFunction fragmentFunction)
    {
        using var pool = new AutoreleasePool();
        var descriptor = MTLRenderPipelineDescriptor.New();
        if (descriptor.IsNull)
            throw new InvalidOperationException("MTLRenderPipelineDescriptor initialization failed.");
        try
        {
            descriptor.SetLabel(NSString.FromUtf8("MetalWindowsRenderPipeline"u8));
            descriptor.SetVertexFunction(vertexFunction.AsProtocol);
            descriptor.SetFragmentFunction(fragmentFunction.AsProtocol);
            descriptor.ColorAttachments().ObjectAtIndexedSubscript(0).SetPixelFormat(ColorFormat);

            NSError error = default;
            var pipeline = device.AsProtocol
                .NewRenderPipelineStateWithDescriptorError(descriptor, &error);
            if (pipeline.Handle == 0)
            {
                var detail = error.Handle == 0 ? null : error.LocalizedDescription().ToString();
                throw new InvalidOperationException(detail ?? "Metal render pipeline creation failed.");
            }
            return pipeline;
        }
        finally
        {
            objc_release(descriptor);
        }
    }

    // Acquire a drawable directly from CAMetalLayer, encode a render pass and present it
    // asynchronously. Never blocks on GPU completion or reads pixels back to the CPU.
    internal void PresentFrame(
        CAMetalLayer layer,
        FrameUniforms uniforms,
        MTLCommandBufferHandler completedHandler,
        MTLDrawablePresentedHandler presentedHandler,
        out PresentedFrameInfo? submission)
    {
        submission = null;
        using var framePool = new AutoreleasePool();

        var drawable = layer.NextDrawable();
        if (drawable.Handle == 0)
            return;

        var texture = drawable.Texture();
        if (texture.Handle == 0)
            return;

        var width = texture.Width();
        var height = texture.Height();
        if (width == 0 || height == 0)
            return;

        var framebufferOnly = texture.IsFramebufferOnly();
        var drawableProtocol = drawable.AsMTLDrawableProtocol;
        var drawableId = drawableProtocol.DrawableID();

        var pass = MTLRenderPassDescriptor.RenderPassDescriptor();
        var colorAttachment = pass.ColorAttachments().ObjectAtIndexedSubscript(0);
        colorAttachment.SetClearColor(MTLClearColorMake(0.05, 0.06, 0.09, 1.0));
        var baseAttachment = colorAttachment.AsMTLRenderPassAttachmentDescriptor;
        baseAttachment.SetTexture(texture);
        baseAttachment.SetLoadAction(MTLLoadAction.MTLLoadActionClear);
        baseAttachment.SetStoreAction(MTLStoreAction.MTLStoreActionStore);

        using var command = _queue.CreateCommandBuffer();
        var commandProtocol = command.AsProtocol;
        var encoder = commandProtocol.RenderCommandEncoderWithDescriptor(pass);
        if (encoder.Handle == 0)
            throw new InvalidOperationException("Metal could not create a render command encoder.");

        try
        {
            encoder.SetRenderPipelineState(_pipeline);
            encoder.SetViewport(new MTLViewport { width = width, height = height, zfar = 1 });
            encoder.SetFragmentBytesLengthAtIndex(&uniforms, (nuint)sizeof(FrameUniforms), 0);
            encoder.DrawPrimitivesVertexStartVertexCount(MTLPrimitiveType.MTLPrimitiveTypeTriangle, 0, 3);
        }
        finally
        {
            encoder.AsMTLCommandEncoderProtocol.EndEncoding();
        }

        commandProtocol.AddCompletedHandler(completedHandler);
        drawableProtocol.AddPresentedHandler(presentedHandler);
        commandProtocol.PresentDrawable(drawableProtocol);
        command.Commit();
        // Transfer the permit to the GPU callback before disposing the command and
        // frame pool. Their cleanup can throw even though submission succeeded.
        submission = new PresentedFrameInfo(width, height, drawableId, framebufferOnly);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.Dispose();
        if (_pipeline.Handle != 0) objc_release(_pipeline);
        _library.Dispose();
    }
}
