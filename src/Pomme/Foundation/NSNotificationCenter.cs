// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static unsafe partial class Foundation
{
    /// <summary>A reusable native block for <see cref="NSNotificationCenter"/> notification delivery.</summary>
    /// <remarks>
    /// The callback receives a borrowed <see cref="NSNotification"/> handle on the posting thread
    /// or on the registered <see cref="NSOperationQueue"/>. Callbacks must run synchronously.
    /// Ordinary managed exceptions are recorded rather than unwound through native frames; the first
    /// failure is exposed by <see cref="Exception"/> and later deliveries still execute.
    /// Dispose once registration is complete; <see cref="NSNotificationCenter"/> retains its own
    /// native copy inside the returned observer token until that observer is removed and released.
    /// </remarks>
    public sealed class NSNotificationHandler : IDisposable
    {
        private static readonly ObjCBlock.ObjectSignature s_signature = new("v16@?0@\"NSNotification\"8\0"u8);
        internal readonly ObjCBlock Block;

        /// <summary>Create one managed notification callback and its native block.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="callback"/> is null.</exception>
        public NSNotificationHandler(Action<NSNotification> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Block = s_signature.Create(handle => callback(new NSNotification(handle)));
        }

        /// <summary>The first managed callback failure, or null. Remains readable after disposal.</summary>
        public Exception? Exception => Block.Exception;

        /// <summary>Release this owner's native block reference without removing registered observers.</summary>
        public void Dispose() => Block.Dispose();
    }

    /// <summary>A borrowed native notification center handle. Copying the handle does not retain it.</summary>
    public readonly partial struct NSNotificationCenter
    {
        /// <summary>Register a typed notification block and return the borrowed observer token.</summary>
        /// <remarks>
        /// Use an autorelease pool and pass the token to <see cref="RemoveObserver"/> when done.
        /// With a nil queue, delivery is synchronous on the posting thread. A specified queue can
        /// also block the poster until delivery finishes; never suspend it while posting.
        /// The center copies the block, so disposing the handler does not unregister the observer.
        /// Reusing <paramref name="handler"/> allocates no managed memory after warmup.
        /// Inspect <see cref="NSNotificationHandler.Exception"/> after delivery for callback failures.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is null.</exception>
        /// <exception cref="ObjectDisposedException"><paramref name="handler"/> has been disposed.</exception>
        public ObjCRuntime.NSObjectProtocol AddObserverForNameObjectQueueUsingBlock(
            NSString name,
            ObjCRuntime.ObjCObject obj,
            NSOperationQueue queue,
            NSNotificationHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            return handler.Block.WithHandle(
                (Center: this, Name: name, Object: obj, Queue: queue),
                static (pointer, state) => state.Center.AddObserverForNameObjectQueueUsingBlock(
                    state.Name, state.Object, state.Queue, pointer));
        }
    }
}
