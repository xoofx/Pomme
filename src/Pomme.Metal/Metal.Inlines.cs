// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Pomme.Metal.MTLTextureSwizzle;

namespace Pomme;

/// <summary>Metal bindings, including SDK constants and inline helpers with no dylib entry point.</summary>
public static unsafe partial class Metal
{
    /// <summary>A tightly packed three-component vector. The element view aliases x, y and z.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 12)]
    public struct MTLPackedFloat3
    {
        /// <summary>Three contiguous floats, without SIMD padding.</summary>
        [InlineArray(3)]
        public struct Elements { private float _element0; }

        /// <summary>The x coordinate.</summary>
        [FieldOffset(0)] public float x;
        /// <summary>The y coordinate.</summary>
        [FieldOffset(4)] public float y;
        /// <summary>The z coordinate.</summary>
        [FieldOffset(8)] public float z;
        /// <summary>Indexed view of the three overlapping coordinates.</summary>
        [FieldOffset(0)] public Elements elements;
    }

    /// <summary>Use the declared attribute stride.</summary>
    public static nuint MTLAttributeStrideStatic => nuint.MaxValue;
    /// <summary>Supply the stride dynamically when encoding.</summary>
    public static nuint MTLBufferLayoutStrideDynamic => nuint.MaxValue;
    /// <summary>Skip a counter sample at this point.</summary>
    public static nuint MTLCounterDontSample => nuint.MaxValue;
    /// <summary>Sentinel for a failed counter sample.</summary>
    public const ulong MTLCounterErrorValue = ulong.MaxValue;
    /// <summary>Maximum number of tensor dimensions.</summary>
    public const int MTL_TENSOR_MAX_RANK = 16;
    /// <summary>Bit offset of the CPUCache mode in resource options.</summary>
    public const int MTLResourceCPUCacheModeShift = 0;
    /// <summary>Bit offset of the Storage mode in resource options.</summary>
    public const int MTLResourceStorageModeShift = 4;
    /// <summary>Bit offset of the HazardTracking mode in resource options.</summary>
    public const int MTLResourceHazardTrackingModeShift = 8;
    /// <summary>Mask for the CPUCache mode in resource options.</summary>
    public const ulong MTLResourceCPUCacheModeMask = 15UL << MTLResourceCPUCacheModeShift;
    /// <summary>Mask for the Storage mode in resource options.</summary>
    public const ulong MTLResourceStorageModeMask = 15UL << MTLResourceStorageModeShift;
    /// <summary>Mask for the HazardTracking mode in resource options.</summary>
    public const ulong MTLResourceHazardTrackingModeMask = 3UL << MTLResourceHazardTrackingModeShift;

    /// <summary>Construct a pixel or texel origin.</summary>
    public static MTLOrigin MTLOriginMake(nuint x, nuint y, nuint z) => new() { x = x, y = y, z = z };

    /// <summary>Construct a grid or region extent.</summary>
    public static MTLSize MTLSizeMake(nuint width, nuint height, nuint depth) => new(width, height, depth);

    /// <summary>Construct a region with unit height and depth.</summary>
    public static MTLRegion MTLRegionMake1D(nuint x, nuint width) => MTLRegionMake3D(x, 0, 0, width, 1, 1);

    /// <summary>Construct a region with unit depth.</summary>
    public static MTLRegion MTLRegionMake2D(nuint x, nuint y, nuint width, nuint height) => MTLRegionMake3D(x, y, 0, width, height, 1);

    /// <summary>Construct a three-dimensional region.</summary>
    public static MTLRegion MTLRegionMake3D(nuint x, nuint y, nuint z, nuint width, nuint height, nuint depth) =>
        new() { origin = MTLOriginMake(x, y, z), size = new(width, height, depth) };

    /// <summary>Construct a subpixel sample position.</summary>
    public static MTLSamplePosition MTLSamplePositionMake(float x, float y) => new() { x = x, y = y };

    /// <summary>MTLCoordinate2D aliases MTLSamplePosition in the SDK.</summary>
    public static MTLSamplePosition MTLCoordinate2DMake(float x, float y) => MTLSamplePositionMake(x, y);

    /// <summary>Construct a render pass clear color.</summary>
    public static MTLClearColor MTLClearColorMake(double red, double green, double blue, double alpha) =>
        new() { red = red, green = green, blue = blue, alpha = alpha };

    /// <summary>Construct a packed three-component vector.</summary>
    public static MTLPackedFloat3 MTLPackedFloat3Make(float x, float y, float z) => new() { x = x, y = y, z = z };

    /// <summary>Construct a packed quaternion.</summary>
    public static MTLPackedFloatQuaternion MTLPackedFloatQuaternionMake(float x, float y, float z, float w) =>
        new() { x = x, y = y, z = z, w = w };

    /// <summary>Construct an indirect command range.</summary>
    public static MTLIndirectCommandBufferExecutionRange MTLIndirectCommandBufferExecutionRangeMake(uint location, uint length) =>
        new() { location = location, length = length };

    /// <summary>Construct a GPU address range measured in bytes.</summary>
    public static MTL4BufferRange MTL4BufferRangeMake(ulong bufferAddress, ulong length) =>
        new() { bufferAddress = bufferAddress, length = length };

    /// <summary>Identity channel mapping.</summary>
    public static MTLTextureSwizzleChannels MTLTextureSwizzleChannelsDefault =>
        MTLTextureSwizzleChannelsMake(MTLTextureSwizzleRed, MTLTextureSwizzleGreen, MTLTextureSwizzleBlue, MTLTextureSwizzleAlpha);

    /// <summary>Construct a texture channel mapping.</summary>
    public static MTLTextureSwizzleChannels MTLTextureSwizzleChannelsMake(MTLTextureSwizzle r, MTLTextureSwizzle g, MTLTextureSwizzle b, MTLTextureSwizzle a) =>
        new() { red = r, green = g, blue = b, alpha = a };
}
