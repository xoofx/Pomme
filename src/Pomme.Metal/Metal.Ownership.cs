// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using static Pomme.ObjCRuntime;

namespace Pomme;

public static partial class Metal
{
    // A copy must invalidate together with its owner, including copies in readonly fields.
    // Only the convenience wrappers use this state. Generated protocol views remain raw pointers.
    internal readonly record struct Ownership
    {
        private readonly Slot? _slot;
        private readonly long _generation;

        internal Ownership(nint handle) : this(new Slot(), handle) { }

        private Ownership(Slot slot, nint handle)
        {
            _slot = slot;
            _generation = slot.Generation;
            slot.Handle = handle;
        }

        internal nint Handle
        {
            get
            {
                if (_slot is null) return 0;
                var handle = Volatile.Read(ref _slot.Handle);
                return Volatile.Read(ref _slot.Generation) == _generation ? handle : 0;
            }
        }

        // Reuse one command slot per queue and one encoder slot per command. No global
        // roots, locks or allocations in sequential dispatch after warmup. Overlapping
        // lifetimes get independent slots. A stale copy can never release a later occupant.
        internal Ownership RetainChild(nint borrowed)
        {
            var parent = _slot!;
            var slot = Interlocked.Exchange(ref parent.Spare, null) ?? new Slot();
            slot.Parent = parent;
            return new Ownership(slot, objc_retain(new ObjCObject(borrowed)).Handle);
        }

        internal void Dispose()
        {
            if (_slot is null) return;
            var next = unchecked(_generation + 1);
            if (Interlocked.CompareExchange(ref _slot.Generation, next, _generation) != _generation) return;

            var handle = _slot.Handle;
            _slot.Handle = 0;
            var parent = _slot.Parent;
            _slot.Parent = null;
            Release(handle);
            if (parent != null && next > 0) Interlocked.CompareExchange(ref parent.Spare, _slot, null);
        }

        private sealed class Slot
        {
            internal nint Handle;
            internal long Generation = 1;
            internal Slot? Parent;
            internal Slot? Spare;
        }
    }
}
