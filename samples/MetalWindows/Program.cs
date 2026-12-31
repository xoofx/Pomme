// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using MetalWindows;
using Pomme;

if (args is not ([] or ["--check"]))
{
    Console.Error.WriteLine("Usage: MetalWindows [--check]");
    return 2;
}

using var pool = new AutoreleasePool();
using var device = Metal.CreateSystemDefaultDevice();
if (device.IsNull)
{
    Console.Error.WriteLine("MetalWindows requires a Metal device.");
    return 77;
}

using var renderer = new Renderer(device);
Workspace.Run(renderer, check: args.Length > 0);
return 0;
