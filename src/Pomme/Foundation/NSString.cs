// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

/// <summary>Foundation objects, protocols, functions and constants.</summary>
public static unsafe partial class Foundation
{
    /// <summary>A borrowed native string. Copying the handle does not extend its lifetime.</summary>
    public readonly partial struct NSString
    {
        /// <summary>
        /// Copy UTF-8 bytes, including embedded NULs, into an autoreleased string.
        /// Requires an active <see cref="AutoreleasePool"/> on the current thread. Invalid UTF-8 produces nil.
        /// </summary>
        public static NSString FromUtf8(ReadOnlySpan<byte> bytes)
        {
            var instance = new NSString(ObjCRuntime.objc_alloc(ClassStatic).Handle);
            byte empty = 0;
            fixed (byte* data = bytes)
            {
                var value = instance.InitWithBytesLengthEncoding(data != null ? data : &empty, (nuint)bytes.Length, (nuint)NSUTF8StringEncoding);
                return new(ObjCRuntime.objc_autorelease(value).Handle);
            }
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
