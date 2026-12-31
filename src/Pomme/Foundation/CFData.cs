// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static unsafe partial class CoreFoundation
{
    /// <summary>A Core Foundation data pointer. Copying it does not retain the data.</summary>
    public readonly partial record struct CFDataRef
    {
        /// <summary>Copy bytes into native storage. Balance a non-null result with one <see cref="CFRelease{T}(T)"/>.</summary>
        public static CFDataRef Create(ReadOnlySpan<byte> bytes)
        {
            byte empty = 0;
            fixed (byte* pointer = bytes)
                return CFDataCreate(default, pointer != null ? pointer : &empty, bytes.Length);
        }

        /// <summary>Borrow the bytes without copying. A null handle gives an empty span.</summary>
        /// <remarks>Keep the data alive and unmodified for the entire lifetime of the span.</remarks>
        /// <exception cref="OverflowException">The byte count does not fit in a managed span.</exception>
        public ReadOnlySpan<byte> AsSpan()
        {
            if (IsNull) return [];
            var length = checked((int)CFDataGetLength(this));
            return new ReadOnlySpan<byte>(CFDataGetBytePtr(this), length);
        }
    }

    /// <summary>A mutable data pointer. Synchronize all mutations with readers.</summary>
    public readonly partial record struct CFMutableDataRef
    {
        /// <summary>Borrow a read-only view. This does not copy, freeze or retain the data.</summary>
        public CFDataRef AsCFDataRef => new(Handle);
    }
}
