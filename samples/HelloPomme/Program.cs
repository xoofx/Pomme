// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Pomme;

if (!System.OperatingSystem.IsMacOSVersionAtLeast(26)) return 1;
using var pool = new AutoreleasePool();
var text = Foundation.NSString.FromUtf8("Pomme 🍏"u8);
System.Console.WriteLine(text.ToString());
return text.Length() == 8 && text.ToString() == "Pomme 🍏" ? 0 : 1;
