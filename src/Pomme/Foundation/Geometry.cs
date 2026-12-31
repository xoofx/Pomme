// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

/// <summary>Core Foundation exports and shared geometry value types.</summary>
public static unsafe partial class CoreFoundation
{
    /// <summary>A range of signed Core Foundation indices.</summary>
    public partial record struct CFRange
    {
        /// <summary>Create a range at a start index with a count of elements.</summary>
        public CFRange(long location, long length) => (this.location, this.length) = (location, length);
    }

    /// <summary>A point in the caller's coordinate space.</summary>
    public partial record struct CGPoint
    {
        /// <summary>Create a point without changing the coordinate system.</summary>
        public CGPoint(double x, double y) => (this.x, this.y) = (x, y);
    }

    /// <summary>Width and height in the caller's coordinate space.</summary>
    public partial record struct CGSize
    {
        /// <summary>Create a size without rounding.</summary>
        public CGSize(double width, double height) => (this.width, this.height) = (width, height);
    }

    /// <summary>A two-dimensional displacement.</summary>
    public partial record struct CGVector
    {
        /// <summary>Create a vector from its horizontal and vertical components.</summary>
        public CGVector(double dx, double dy) => (this.dx, this.dy) = (dx, dy);
    }

    /// <summary>A rectangle with native origin and size fields.</summary>
    public partial record struct CGRect
    {
        /// <summary>Create a rectangle without normalizing its dimensions.</summary>
        public CGRect(double x, double y, double width, double height) : this(new(x, y), new(width, height)) { }

        /// <summary>Create a rectangle from an origin and a size.</summary>
        public CGRect(CGPoint origin, CGSize size) => (this.origin, this.size) = (origin, size);
    }

    /// <summary>A two-dimensional affine transformation in Core Graphics field order.</summary>
    public partial record struct CGAffineTransform
    {
        /// <summary>Create a transform from its linear components and translation.</summary>
        public CGAffineTransform(double a, double b, double c, double d, double tx, double ty) =>
            (this.a, this.b, this.c, this.d, this.tx, this.ty) = (a, b, c, d, tx, ty);
    }
}
