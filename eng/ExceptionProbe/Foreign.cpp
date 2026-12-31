// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

// Exercise the catch-all entry without taking a dependency on C++ in Pomme.
extern "C" void fixture_throw_foreign()
{
    throw 42;
}
