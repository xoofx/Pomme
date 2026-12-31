// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static unsafe partial class Foundation
{
    public readonly partial struct NSString
    {
        /// <summary>Copy UTF-8 bytes, including embedded NULs, into an autoreleased string. Invalid UTF-8 produces nil.</summary>
        public static NSString FromUtf8(ReadOnlySpan<byte> bytes)
        {
            const nuint NSUTF8StringEncoding = 4;
            var instance = new NSString(ObjCRuntime.objc_alloc(ClassStatic).Handle);
            fixed (byte* data = bytes)
            {
                var value = instance.InitWithBytesLengthEncoding(data, (nuint)bytes.Length, NSUTF8StringEncoding);
                return new(ObjCRuntime.objc_autorelease(value).Handle);
            }
        }

        /// <summary>Copy the UTF-16 contents into a managed string. Nil maps to the empty string.</summary>
        public override string ToString() => string.Create(checked((int)Length()), this, static (span, value) =>
        {
            fixed (char* buffer = span)
                value.GetCharactersRange((ushort*)buffer, new NSRange { length = (nuint)span.Length });
        });
    }
}
