// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using static Pomme.Metal;

namespace Pomme.Tests;

[TestClass]
public sealed unsafe class MetalLayoutTests
{
    [TestMethod]
    public void PackedVectorsAndEmbeddedArraysMatchClang()
    {
        Assert.AreEqual(12, sizeof(MTLPackedFloat3));
        Assert.AreEqual(48, sizeof(MTLPackedFloat4x3));
        Assert.AreEqual(64, sizeof(MTLComponentTransform));
        Assert.AreEqual(64, sizeof(MTLAccelerationStructureInstanceDescriptor));
        Assert.AreEqual((nint)48, Marshal.OffsetOf<MTLAccelerationStructureInstanceDescriptor>("options"));
        Assert.AreEqual(24, sizeof(MTLDispatchThreadsIndirectArguments));
        Assert.AreEqual(64, sizeof(Foundation.NSFastEnumerationState));

        MTLPackedFloat4x3 matrix = default;
        matrix.columns[3] = MTLPackedFloat3Make(1, 2, 3);
        matrix.columns[3].elements[1] = 9;
        Assert.AreEqual(9f, matrix.columns[3].y);
        Assert.AreEqual(3f, ((float*)&matrix)[11]);

        MTLDispatchThreadsIndirectArguments dispatch = default;
        dispatch.threadsPerGrid[2] = 10;
        dispatch.threadsPerThreadgroup[0] = 16;
        Assert.AreEqual(10u, ((uint*)&dispatch)[2]);
        Assert.AreEqual(16u, ((uint*)&dispatch)[3]);
    }

    [TestMethod]
    public void InlineRegionHelpersSetUnusedDimensions()
    {
        var line = MTLRegionMake1D(2, 5);
        Assert.AreEqual((nuint)1, line.size.height);
        Assert.AreEqual((nuint)1, line.size.depth);
        var rect = MTLRegionMake2D(3, 4, 5, 6);
        Assert.AreEqual((nuint)4, rect.origin.y);
        Assert.AreEqual((nuint)0, rect.origin.z);
        Assert.AreEqual((nuint)6, rect.size.height);
        Assert.AreEqual((nuint)1, rect.size.depth);
        Assert.AreEqual(MTLTextureSwizzle.MTLTextureSwizzleAlpha, MTLTextureSwizzleChannelsDefault.alpha);
    }
}
