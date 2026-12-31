// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;

if (!OperatingSystem.IsMacOSVersionAtLeast(26)) return 1;
if (args is ["missing"])
{
    try
    {
        using var missing = new AutoreleasePool();
        throw new Exception("Missing exception bridge did not fail closed.");
    }
    catch (DllNotFoundException e) when (e.Message.Contains("libPommeNative"))
    {
        Console.WriteLine("Missing native library rejected.");
        return 0;
    }
}

using var pool = new AutoreleasePool();
var text = Foundation.NSString.FromString("Pomme");
Span<char> buffer = stackalloc char[5];
if (text.IsNull || !text.TryCopyTo(buffer, out var written) || written != 5 || !buffer.SequenceEqual("Pomme"))
    throw new Exception("UTF-16 conversion failed.");
if (text.Length() != 5 || AppKit.NSPasteboardTypeString.Length() == 0 ||
    JavaScriptCore.JSValue.ClassStatic.Handle == 0 || Matter.MTRDevice.ClassStatic.Handle == 0 ||
    CoreGraphics.CGRectZero.size.width != 0)
    throw new Exception("Package dispatch check failed.");

var center = Foundation.NSNotificationCenter.DefaultCenter();
var delivered = false;
using var observer = new Foundation.NSNotificationHandler(_ => delivered = true);
var token = center.AddObserverForNameObjectQueueUsingBlock(text, default, default, observer);
try
{
    observer.Dispose(); // The center must own a native copy independent of the handler.
    center.PostNotificationNameObject(text, default);
    if (!delivered || observer.Exception != null) throw new Exception("Notification delivery failed.", observer.Exception);
}
finally
{
    center.RemoveObserver(token);
}

try
{
    text.CharacterAtIndex(100);
    throw new Exception("Out-of-range operation returned normally.");
}
catch (ObjCException e) when (e.Operation == "characterAtIndex:" && e.Reason.Length > 0)
{
    Console.WriteLine($"Caught {e.Name} from {e.Operation}");
}
return 0;
