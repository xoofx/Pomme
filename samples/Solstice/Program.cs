// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;
using Solstice;

if (args is not ([] or ["--check"] or ["--check", _] or ["--render"] or ["--render", _]))
{
    Console.Error.WriteLine("Usage: Solstice [--check [new-preview.png] | --render [new-file.png]]");
    return 2;
}

using var pool = new AutoreleasePool();
using var device = Metal.CreateSystemDefaultDevice();
if (device.IsNull)
{
    Console.Error.WriteLine("Solstice requires a Metal device.");
    return 77;
}

using var landscape = new Landscape(device);
landscape.Render(0.66f, false);
if (args is ["--render", _] or ["--render"])
{
    landscape.Export(args.Length == 2 ? args[1] : null);
    return 0;
}
Studio.Run(landscape, args.Length > 0, args.Length == 2 ? args[1] : null);
return 0;
