// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static partial class Metal
{
    /// <summary>A reusable block receiving a borrowed drawable on a Metal callback thread.</summary>
    /// <remarks>Do not retain the drawable past the synchronous callback. Synchronize shared state.
    /// Disposing the handler releases the caller's copy, not callbacks already registered with Metal.</remarks>
    public sealed class MTLDrawablePresentedHandler : IDisposable
    {
        private static readonly ObjCBlock.ObjectSignature s_signature = new("v16@?0@\"<MTLDrawable>\"8\0"u8);
        internal readonly ObjCBlock Block;

        /// <summary>Create one managed callback and its native block.</summary>
        public MTLDrawablePresentedHandler(Action<MTLDrawableProtocol> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Block = s_signature.Create(handle => callback(new(handle)));
        }

        /// <summary>The first managed callback failure, if any.</summary>
        public Exception? Exception => Block.Exception;

        /// <summary>Release the caller's reference without cancelling registered notifications.</summary>
        public void Dispose() => Block.Dispose();
    }

    /// <summary>A borrowed drawable. Present it once and release references promptly.</summary>
    public readonly partial struct MTLDrawableProtocol
    {
        /// <summary>Register before presentation. Metal copies the block and calls it asynchronously.</summary>
        public void AddPresentedHandler(MTLDrawablePresentedHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            RequireHandle(Handle);
            handler.Block.WithHandle(this, static (pointer, drawable) => drawable.AddPresentedHandler(pointer));
        }
    }
}
