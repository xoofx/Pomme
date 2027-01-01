// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using Pomme;

// These framework containers and their public nested types shipped in Pomme.AppKit 0.2.0.
[assembly: TypeForwardedTo(typeof(QuartzCore))]
[assembly: TypeForwardedTo(typeof(CoreVideo))]
[assembly: TypeForwardedTo(typeof(IOSurface))]
