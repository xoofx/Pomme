// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

/// <summary>Foundation objects, protocols, functions and constants.</summary>
public static unsafe partial class Foundation
{
    /// <summary>A native range. NSString measures both fields in UTF-16 code units.</summary>
    public partial record struct NSRange
    {
        /// <summary>Create a range without checking it against any particular collection.</summary>
        public NSRange(nuint location, nuint length) => (this.location, this.length) = (location, length);
    }

    /// <summary>A borrowed native string. Copying the handle does not extend its lifetime.</summary>
    public readonly partial struct NSString
    {
        /// <summary>
        /// Copy UTF-8 bytes, including embedded NULs, into an autoreleased string.
        /// Requires an active <see cref="AutoreleasePool"/> on the current thread. Invalid UTF-8 produces nil.
        /// </summary>
        public static NSString FromUtf8(ReadOnlySpan<byte> bytes)
        {
            var instance = Alloc();
            byte empty = 0;
            fixed (byte* data = bytes)
            {
                var value = instance.InitWithBytesLengthEncoding(data != null ? data : &empty, (nuint)bytes.Length, (nuint)NSUTF8StringEncoding);
                return new(ObjCRuntime.objc_autorelease(value).Handle);
            }
        }

        /// <summary>Copy UTF-16 code units into an autoreleased NSString. Requires a pool on the current thread.</summary>
        /// <remarks>The input is borrowed only during this call. Embedded NULs are preserved.</remarks>
        public static NSString FromUtf16(ReadOnlySpan<char> characters)
        {
            char empty = default;
            fixed (char* data = characters)
            {
                var value = Alloc().InitWithCharactersLength((ushort*)(data != null ? data : &empty), (nuint)characters.Length);
                return new(ObjCRuntime.objc_autorelease(value).Handle);
            }
        }

        /// <summary>Copy a managed string without transcoding. The result is autoreleased; null produces nil.</summary>
        public static NSString FromString(string? value) => value is null ? default : FromUtf16(value);

        /// <summary>Copy UTF-16 code units into caller storage without a trailing NUL. Nil copies zero characters.</summary>
        /// <returns>False if the buffer is too short. In that case nothing is written and written is zero.</returns>
        public bool TryCopyTo(Span<char> destination, out int written)
        {
            written = 0;
            var length = Length();
            if (length > (nuint)destination.Length) return false;
            if (length == 0) return true;
            fixed (char* buffer = destination) GetCharactersRange((ushort*)buffer, new NSRange(0, length));
            written = (int)length;
            return true;
        }

        /// <summary>Copy the UTF-16 contents into a managed string. Nil maps to the empty string.</summary>
        public override string ToString()
        {
            if (Handle == 0)
                return string.Empty;
            return string.Create(checked((int)Length()), this, static (span, value) =>
            {
                fixed (char* buffer = span)
                    value.GetCharactersRange((ushort*)buffer, new NSRange { length = (nuint)span.Length });
            });
        }
    }
}
