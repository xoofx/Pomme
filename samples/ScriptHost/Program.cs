// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;
using static Pomme.Foundation;
using static Pomme.JavaScriptCore;
using static Pomme.ObjCRuntime;

using var pool = new AutoreleasePool();
var context = new JSContext(objc_alloc(JSContext.ClassStatic).Handle).Init();
if (context.Handle == 0) throw new InvalidOperationException("Could not initialize JavaScriptCore.");

try
{
    // Bridge a Foundation value to a JavaScript global, not an interpolated script.
    context.SetObjectForKeyedSubscript(NSString.FromUtf8("Pomme 🍏"u8), NSString.FromUtf8("title"u8).AsNSObject);
    var result = context.EvaluateScript(NSString.FromUtf8("""
        ({ label: title.toUpperCase(), characters: Array.from(title).length })
        """u8));
    var failure = context.Exception();
    if (failure.Handle != 0) throw new InvalidOperationException(failure.InstanceToString().ToString());

    var label = result.ValueForProperty(NSString.FromUtf8("label"u8)).InstanceToString().ToString();
    var count = result.ValueForProperty(NSString.FromUtf8("characters"u8)).ToInt32();
    if (label != "POMME 🍏" || count != 7) throw new InvalidOperationException("JavaScript value conversion failed.");
    Console.WriteLine($"{label} has {count} Unicode code points.");

    context.EvaluateScript(NSString.FromUtf8("throw new Error('test error')"u8));
    var message = context.Exception().InstanceToString().ToString();
    if (!message.Contains("test error", StringComparison.Ordinal))
        throw new InvalidOperationException("Expected a JavaScript error.");
    Console.WriteLine($"JSContext.exception: {message}");
}
finally
{
    objc_release(context);
}
