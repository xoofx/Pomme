// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;
using static Pomme.Metal;
using static Pomme.CoreGraphics;
using static Pomme.CoreFoundation;
using static Pomme.ImageIO;

namespace Solstice;

// The shader and buffers are reused when a control changes; there is no idle render loop.
internal sealed unsafe class Landscape : IDisposable
{
    internal const int Width = 1536, Height = 768;
    private readonly MTLComputePipelineState _pipeline;
    private readonly MTLCommandQueue _queue;
    private readonly MTLBuffer _pixels;
    private readonly MTLBuffer _settings;

    // Sample the top-left sky pixel for the automated palette check.
    internal uint SkyPixel => _pixels.AsSpan<uint>()[0];

    internal Landscape(MTLDevice device)
    {
        using var source = typeof(Landscape).Assembly.GetManifestResourceStream("Landscape.metal")!;
        using var stream = new MemoryStream();
        source.CopyTo(stream);
        using var library = device.CreateLibrary(stream.ToArray(), out var diagnostics);
        if (diagnostics != null) Console.WriteLine(diagnostics);
        using var kernel = library.CreateFunction("landscape"u8);
        try
        {
            _pipeline = device.CreateComputePipelineState(kernel);
            _queue = device.CreateCommandQueue();
            _pixels = device.CreateSharedBuffer(Width * Height * 4);
            _settings = device.CreateSharedBuffer(2 * sizeof(float));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Render(float position, bool night)
    {
        var settings = _settings.AsSpan<float>();
        settings[0] = position;
        settings[1] = night ? 1 : 0;
        using var command = _queue.CreateCommandBuffer();
        using (var encoder = command.CreateComputeCommandEncoder())
        {
            encoder.SetComputePipelineState(_pipeline);
            encoder.SetBuffer(_pixels, 0, 0);
            encoder.SetBuffer(_settings, 0, 1);
            // Both dimensions divide evenly by eight. The shader uses the actual grid size.
            encoder.DispatchThreadgroups(new(Width / 8, Height / 8, 1), new(8, 8, 1));
            encoder.EndEncoding();
        }
        command.Commit();
        command.WaitUntilCompleted();
    }

    // Copy into native-owned storage: AppKit may still display the previous render when
    // Metal starts writing the next one. Do not retain a pinned span or a borrowed pointer.
    private void* CopyImage()
    {
        var bytes = _pixels.AsSpan<byte>();
        if (bytes[3] != 255 || bytes[^1] != 255 || bytes[..4].SequenceEqual(bytes[^4..]))
            throw new InvalidDataException("Unexpected GPU output.");
        void* data;
        fixed (byte* pointer = bytes) data = CFDataCreate(null, pointer, bytes.Length);
        if (data == null) throw new InvalidOperationException("CFDataCreate failed.");
        void* provider = null;
        void* space = null;
        try
        {
            provider = CGDataProviderCreateWithCFData(data);
            space = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
            if (provider == null || space == null) throw new InvalidOperationException("Cannot create image resources.");
            var format = CGBitmapInfo.kCGBitmapByteOrder32Big | (CGBitmapInfo)CGImageAlphaInfo.kCGImageAlphaPremultipliedLast;
            var image = CGImageCreate(Width, Height, 8, 32, Width * 4, space, format, provider, null, true, 0);
            if (image == null) throw new InvalidOperationException("CGImageCreate failed.");
            return image;
        }
        finally
        {
            if (space != null) CGColorSpaceRelease(space);
            if (provider != null) CGDataProviderRelease(provider);
            CFRelease(data);
        }
    }

    internal AppKit.NSImage Preview()
    {
        var image = CopyImage();
        try
        {
            var allocated = new AppKit.NSImage(ObjCRuntime.objc_alloc(AppKit.NSImage.ClassStatic).Handle);
            var preview = allocated.InitWithCGImageSize(image, new CGSize { width = Width / 2, height = Height / 2 });
            if (preview.Handle == 0) throw new InvalidOperationException("NSImage initialization failed.");
            ObjCRuntime.objc_autorelease(preview);
            return preview;
        }
        finally
        {
            CGImageRelease(image);
        }
    }

    internal void Export(string? path)
    {
        var image = CopyImage();
        void* data = null;
        void* destination = null;
        void* source = null;
        void* decoded = null;
        try
        {
            data = CFDataCreateMutable(null, 0);
            if (data == null) throw new InvalidOperationException("Cannot create PNG storage.");
            var png = Foundation.NSString.FromUtf8("public.png"u8);
            destination = CGImageDestinationCreateWithData(data, (void*)png.Handle, 1, null);
            if (destination == null) throw new InvalidOperationException("Cannot create a PNG encoder.");
            CGImageDestinationAddImage(destination, image, null);
            if (!CGImageDestinationFinalize(destination)) throw new InvalidDataException("ImageIO encoding failed.");

            source = CGImageSourceCreateWithData(data, null);
            if (source == null || CGImageSourceGetCount(source) != 1) throw new InvalidDataException("Invalid PNG.");
            decoded = CGImageSourceCreateImageAtIndex(source, 0, null);
            if (decoded == null || CGImageGetWidth(decoded) != Width || CGImageGetHeight(decoded) != Height)
                throw new InvalidDataException("ImageIO decoded the wrong dimensions.");

            var length = checked((int)CFDataGetLength(data));
            if (path != null)
            {
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                output.Write(new ReadOnlySpan<byte>(CFDataGetBytePtr(data), length));
            }
            Console.WriteLine($"Verified PNG: {Width} × {Height}, {length:N0} bytes.");
        }
        finally
        {
            if (decoded != null) CGImageRelease(decoded);
            if (source != null) CFRelease(source);
            if (destination != null) CFRelease(destination);
            if (data != null) CFRelease(data);
            CGImageRelease(image);
        }
    }

    public void Dispose()
    {
        _settings.Dispose();
        _pixels.Dispose();
        _queue.Dispose();
        _pipeline.Dispose();
    }
}
