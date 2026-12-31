// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

/// <summary>Core Graphics handles and native functions.</summary>
public static unsafe partial class CoreGraphics
{
    /// <summary>Release one owned color space reference. Unlike CFRelease, a null space is allowed.</summary>
    /// <remarks>Do not use borrowed views after the final release.</remarks>
    /// <exception cref="ObjCException">The native release raised an exception.</exception>
    public static void CGColorSpaceRelease(CGColorSpaceRef space) => CGColorSpaceRelease((void*)space.Handle);
}
