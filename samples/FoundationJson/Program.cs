// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;
using Pomme;
using static Pomme.Foundation;

using var pool = new AutoreleasePool();
var data = Copy("""{"fruit":"Pêche","quantities":[5,8,13]}"""u8);
unsafe
{
    NSError error = default;
    var root = NSJSONSerialization.JSONObjectWithDataOptionsError(data, 0, &error);
    if (root.Handle == 0) throw new InvalidDataException(error.LocalizedDescription().ToString());

    // This sample knows the input schema. A view changes the C# type, not the native object.
    var dictionary = new NSDictionary(root.Handle);
    var fruit = new NSString(dictionary.ObjectForKey(NSString.FromUtf8("fruit"u8)).Handle);
    var quantities = new NSArray(dictionary.ObjectForKey(NSString.FromUtf8("quantities"u8)).Handle);
    var total = 0;
    using var sum = new NSArrayEnumerationHandler((ObjCRuntime.ObjCObject item, nuint _, ref bool _) =>
        total += new NSNumber(item.Handle).IntValue());
    quantities.EnumerateObjectsUsingBlock(sum);
    if (sum.Exception != null) throw new InvalidDataException("Invalid quantity.", sum.Exception);
    if (fruit.ToString() != "Pêche" || total != 26) throw new InvalidDataException("Unexpected JSON values.");

    var json = NSJSONSerialization.DataWithJSONObjectOptionsError(root, NSJSONWritingOptions.NSJSONWritingSortedKeys, &error);
    if (json.Handle == 0) throw new InvalidDataException(error.LocalizedDescription().ToString());
    Console.WriteLine(Encoding.UTF8.GetString((byte*)json.Bytes(), checked((int)json.Length())));
    Console.WriteLine($"Total: {total}");

    // Malformed input is a normal NSError result, not a thrown Objective-C exception.
    error = default;
    var invalid = NSJSONSerialization.JSONObjectWithDataOptionsError(Copy("{"u8), 0, &error);
    if (invalid.Handle != 0 || error.Handle == 0) throw new InvalidOperationException("Expected an NSError.");
    Console.WriteLine($"Malformed JSON: {error.Domain()} ({error.Code()})");
}

static unsafe NSData Copy(ReadOnlySpan<byte> bytes)
{
    fixed (byte* pointer = bytes)
        return NSData.DataWithBytesLength(pointer, (nuint)bytes.Length);
}
