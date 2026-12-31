// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using static Pomme.CoreFoundation;
using static Pomme.CoreGraphics;
using static Pomme.CoreVideo;

namespace Pomme.Tests;

[TestClass]
public sealed class CoreVideoTests
{
    [TestMethod]
    public void AttributedGlobalsHaveTheirExactReferenceTypes()
    {
        using var pool = new AutoreleasePool();
        ReadOnlySpan<CFStringRef> strings =
        [
            kCVImageBufferCleanApertureKey, kCVImageBufferYCbCrMatrixKey,
            kCVImageBufferColorPrimariesKey, kCVImageBufferTransferFunctionKey,
            kCVImageBufferChromaLocationTopFieldKey, kCVImageBufferMasteringDisplayColorVolumeKey,
            kCVImageBufferContentLightLevelInfoKey, kCVImageBufferTransferFunction_ITU_R_709_2,
            kCVImageBufferColorPrimaries_ITU_R_709_2, kCVPixelBufferWidthKey,
            kCFStreamPropertySOCKSProxy, VideoToolbox.kVTCompressionPropertyKey_RealTime
        ];
        foreach (var value in strings)
        {
            Assert.IsFalse(value.IsNull);
            Assert.IsGreaterThan(0L, CFStringGetLength(value));
        }

        // Disk Arbitration initializes these global values lazily, not at image load.
        var session = DiskArbitration.DASessionCreate(default);
        Assert.IsFalse(session.IsNull);
        try
        {
            CFArrayRef names = DiskArbitration.kDADiskDescriptionWatchVolumeName;
            CFDictionaryRef match = DiskArbitration.kDADiskDescriptionMatchVolumeMountable;
            Assert.IsFalse(names.IsNull);
            Assert.IsFalse(match.IsNull);
            Assert.IsGreaterThan(0L, CFArrayGetCount(names));
            Assert.IsGreaterThan(0L, CFDictionaryGetCount(match));
        }
        finally { CFRelease(session); }

        Assert.IsFalse(typeof(ICFTypeRef).IsAssignableFrom(typeof(CGPDFDictionaryRef)));
        Assert.IsFalse(typeof(ICFTypeRef).IsAssignableFrom(typeof(Security.SecRandomRef)));
    }

    [TestMethod]
    public unsafe void CoreVideoAttachmentsRoundTripThroughTypedKeysAndValues()
    {
        using var pool = new AutoreleasePool();
        CVBufferRef buffer = default;
        Assert.AreEqual(0, CVPixelBufferCreate(default, 16, 8, kCVPixelFormatType_32BGRA, default, &buffer));
        Assert.IsFalse(buffer.IsNull);
        try
        {
            CheckRetainedBuffer(buffer);
            var key = kCVImageBufferYCbCrMatrixKey;
            var expected = kCVImageBufferYCbCrMatrix_ITU_R_709_2;
            CVBufferSetAttachment(buffer, key, expected, CVAttachmentMode.kCVAttachmentMode_ShouldPropagate);
            CVAttachmentMode mode;
            var copy = (CFStringRef)CVBufferCopyAttachment(buffer, key, &mode);
            Assert.IsFalse(copy.IsNull);
            try
            {
                Assert.AreEqual(CVAttachmentMode.kCVAttachmentMode_ShouldPropagate, mode);
                Assert.AreEqual(expected, copy);
            }
            finally { CFRelease(copy); }
        }
        finally { CVPixelBufferRelease(buffer); }
    }

    // Intentionally outside an unsafe context; the pixel buffer itself needs no pointer cast.
    private static void CheckRetainedBuffer(CVBufferRef buffer)
    {
        CVBufferRef retained = CFRetain(buffer);
        try { Assert.AreEqual((nuint)16, CVPixelBufferGetWidth(retained)); }
        finally { CFRelease(retained); }
    }

    [TestMethod]
    public void TypedRetainAndReleasePreserveOwnershipWithoutBoxing()
    {
        using var pool = new AutoreleasePool();
        Assert.ThrowsExactly<ArgumentException>(() => CFRetain(default(CFStringRef)));
        Assert.ThrowsExactly<ArgumentException>(() => CFRelease(default(CGColorSpaceRef)));
        CGColorSpaceRelease(default(CGColorSpaceRef));

        var space = CGColorSpaceCreateDeviceRGB();
        Assert.IsFalse(space.IsNull);
        CGColorSpaceRef retained = CFRetain(space);
        CGColorSpaceRelease(space);
        try
        {
            Assert.AreEqual((nuint)3, CGColorSpaceGetNumberOfComponents(retained));
            Balance(retained);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Balance(retained);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0L, allocated);
        }
        finally { CFRelease(retained); }

        static void Balance(CGColorSpaceRef space)
        {
            for (var i = 0; i < 10_000; i++) CFRelease(CFRetain(space));
        }
    }
}
