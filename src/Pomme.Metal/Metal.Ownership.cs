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

        internal Ownership(nint handle) => this = handle == 0 ? default : new Ownership(new Slot(), handle);

        private Ownership(Slot slot, nint handle)
        {
            _slot = slot;
            _generation = slot.Generation;
            Volatile.Write(ref slot.Handle, handle);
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

        // Metal encodes one child at a time. Keep the last one: its own disposal closes it
        // here too, through any copy, so there is no second state to keep in step.
        internal Ownership RetainExclusiveChild(nint borrowed)
        {
            var child = RetainChild(borrowed);
            _slot!.OpenChild = child;
            return child;
        }

        internal bool HasOpenChild => _slot is not null && _slot.OpenChild.Handle != 0;

        internal void RequireLive()
        {
            if (_slot is null) throw new InvalidOperationException("The Metal handle is null.");
            if (Handle == 0) throw new ObjectDisposedException("Metal owner");
        }

        // A record struct would print every public property, and some of them call Metal.
        internal string Describe(string type) => $"{type} {{ Handle = 0x{Handle:x} }}";

        internal void Dispose() => Release(Detach());

        // Atomically consume the single release obligation. Caller owns the returned
        // pointer even if the slot has already been reused by another command.
        internal nint Detach()
        {
            if (_slot is null) return 0;
            var next = unchecked(_generation + 1);
            if (Interlocked.CompareExchange(ref _slot.Generation, next, _generation) != _generation) return 0;

            var handle = Volatile.Read(ref _slot.Handle);
            Volatile.Write(ref _slot.Handle, 0);
            var parent = _slot.Parent;
            _slot.Parent = null;
            _slot.OpenChild = default;
            if (parent is null)
                Volatile.Write(ref _slot.Spare, null);
            else if (next > 0 && Volatile.Read(ref parent.Handle) != 0)
                Interlocked.CompareExchange(ref parent.Spare, _slot, null);
            return handle;
        }

        private sealed class Slot
        {
            internal nint Handle;
            internal long Generation = 1;
            internal Slot? Parent;
            internal Slot? Spare;
            internal Ownership OpenChild;
        }
    }
}
