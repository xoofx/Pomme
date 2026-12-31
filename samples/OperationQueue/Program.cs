// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;
using static Pomme.Foundation;
using static Pomme.ObjCRuntime;

using var pool = new AutoreleasePool();
// The default initializer is inherited from NSObject. Keep its result, not the allocation.
var allocated = new NSObject(objc_alloc(NSOperationQueue.ClassStatic).Handle);
var queue = new NSOperationQueue(allocated.Init().Handle);
if (queue.Handle == 0) throw new InvalidOperationException("Could not create an operation queue.");
try
{
    string? version = null;
    string? summary = null;
    using var read = new ObjCBlock(() =>
    {
        using var workerPool = new AutoreleasePool();
        version = NSProcessInfo.ProcessInfo().OperatingSystemVersionString().ToString();
    });
    using var format = new ObjCBlock(() =>
    {
        using var workerPool = new AutoreleasePool();
        if (string.IsNullOrEmpty(version)) throw new InvalidOperationException("Missing dependency result.");
        summary = $"{version} · {NSProcessInfo.ProcessInfo().ActiveProcessorCount()} active processors";
    });

    var first = Operation(read);
    var second = Operation(format);
    second.AddDependency(first);
    queue.AddOperation(second); // Submit in reverse order to demonstrate the dependency.
    queue.AddOperation(first);
    queue.WaitUntilAllOperationsAreFinished();

    if ((read.Exception ?? format.Exception) is { } failure)
        throw new InvalidOperationException("Native operation failed.", failure);
    if (!first.IsFinished() || !second.IsFinished() || summary == null)
        throw new InvalidOperationException("Queue finished without completing both operations.");
    Console.WriteLine(summary);
}
finally
{
    objc_release(queue);
}

static NSOperation Operation(ObjCBlock block)
{
    NSBlockOperation operation = default;
    block.WithHandle(pointer => operation = NSBlockOperation.BlockOperationWithBlock(pointer));
    if (operation.Handle == 0) throw new InvalidOperationException("Could not create a block operation.");
    return operation.AsNSOperation;
}
