// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return 1;

// Even the executable compiled against AppKit 0.2.0 must resolve these types in the new assembly.
if (typeof(QuartzCore.CAMetalLayer).Assembly.GetName().Name != "Pomme.QuartzCore" ||
    typeof(CoreVideo.CVBufferRef).Assembly != typeof(QuartzCore).Assembly ||
    typeof(IOSurface.IOSurfaceObject).Assembly != typeof(QuartzCore).Assembly)
    throw new Exception("Presentation types did not resolve in Pomme.QuartzCore.");

using var pool = new AutoreleasePool();
var layer = QuartzCore.CAMetalLayer.New();
if (layer.IsNull) throw new Exception("Could not create a Metal layer.");
try
{
    var size = new CoreFoundation.CGSize(32, 16);
    layer.SetDrawableSize(size);
    if (layer.DrawableSize() != size || !default(QuartzCore.CAMetalDrawableProtocol).IsNull)
        throw new Exception("Quartz Core dispatch failed.");
    if (CoreVideo.CVPixelBufferGetTypeID() == 0 || !default(CoreVideo.CVBufferRef).IsNull ||
        CoreFoundation.CFStringGetLength(CoreVideo.kCVImageBufferCleanApertureKey) == 0)
        throw new Exception("Core Video dispatch failed.");
    if (IOSurface.IOSurfaceGetTypeID() == 0 || !default(IOSurface.IOSurfaceObject).IsNull ||
        CoreFoundation.CFStringGetLength(IOSurface.kIOSurfaceWidth) == 0)
        throw new Exception("IOSurface dispatch failed.");
}
finally
{
    ObjCRuntime.objc_release(layer);
}

Console.WriteLine("Quartz Core, Core Video and IOSurface passed.");
return 0;
