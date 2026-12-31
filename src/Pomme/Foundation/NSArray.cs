// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace Pomme;

public static unsafe partial class Foundation
{
    /// <summary>Receives each enumerated array element, its index and a stop flag.</summary>
    /// <param name="obj">Borrowed element handle valid for the duration of the callback; retain if it must outlive the call.</param>
    /// <param name="index">Zero-based element index in the array.</param>
    /// <param name="stop">Set to <see langword="true"/> to request stopping further enumeration.</param>
    public delegate void NSArrayEnumerationCallback(ObjCRuntime.ObjCObject obj, nuint index, ref bool stop);

    /// <summary>A reusable native block for <see cref="NSArray"/> enumeration callbacks.</summary>
    /// <remarks>
    /// Callbacks must run synchronously and may execute concurrently on native threads when
    /// <see cref="NSEnumerationOptions.NSEnumerationConcurrent"/> is requested.
    /// Ordinary managed exceptions are recorded rather than unwound through native frames; the first
    /// failure is exposed by <see cref="Exception"/> and later invocations still execute.
    /// Dispose deterministically once no longer needed; active leases and native copies keep the
    /// callback alive until released.
    /// </remarks>
    public sealed class NSArrayEnumerationHandler : IDisposable
    {
        internal readonly ObjCBlock Block;

        /// <summary>Create one managed enumeration callback and its native block.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="callback"/> is null.</exception>
        public NSArrayEnumerationHandler(NSArrayEnumerationCallback callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Block = ObjCBlock.CreateObjectIndexStopHandler((nint obj, nuint index, ref bool stop) =>
                callback(new ObjCRuntime.ObjCObject(obj), index, ref stop));
        }

        /// <summary>The first managed callback failure, or null. Remains readable after disposal.</summary>
        public Exception? Exception => Block.Exception;

        /// <summary>Release this owner's native block reference; active leases and native copies remain valid.</summary>
        public void Dispose() => Block.Dispose();
    }

    /// <summary>A borrowed native array handle. Copying the handle does not retain the array.</summary>
    public readonly partial struct NSArray
    {
        /// <summary>Enumerate every element in order using a typed callback block.</summary>
        /// <remarks>
        /// Executes synchronously. Reusing <paramref name="handler"/> allocates no managed memory after warmup.
        /// Inspect <see cref="NSArrayEnumerationHandler.Exception"/> after return for callback failures.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is null.</exception>
        /// <exception cref="ObjectDisposedException"><paramref name="handler"/> has been disposed.</exception>
        public void EnumerateObjectsUsingBlock(NSArrayEnumerationHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            handler.Block.WithHandle(this, static (pointer, array) => array.EnumerateObjectsUsingBlock(pointer));
        }

        /// <summary>Enumerate elements using the specified options and a typed callback block.</summary>
        /// <remarks>
        /// Executes synchronously; when <see cref="NSEnumerationOptions.NSEnumerationConcurrent"/> is set,
        /// the callback may be invoked concurrently from native worker threads.
        /// Reusing <paramref name="handler"/> allocates no managed memory after warmup.
        /// Inspect <see cref="NSArrayEnumerationHandler.Exception"/> after return for callback failures.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is null.</exception>
        /// <exception cref="ObjectDisposedException"><paramref name="handler"/> has been disposed.</exception>
        public void EnumerateObjectsWithOptionsUsingBlock(NSEnumerationOptions opts, NSArrayEnumerationHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            handler.Block.WithHandle((Array: this, Options: opts), static (pointer, state) =>
                state.Array.EnumerateObjectsWithOptionsUsingBlock(state.Options, pointer));
        }

        /// <summary>Enumerate elements at the specified indexes using the given options and a typed callback block.</summary>
        /// <remarks>
        /// Executes synchronously. Out-of-bounds indexes raise <see cref="ObjCException"/> from Foundation.
        /// Reusing <paramref name="handler"/> allocates no managed memory after warmup.
        /// Inspect <see cref="NSArrayEnumerationHandler.Exception"/> after return for callback failures.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is null.</exception>
        /// <exception cref="ObjectDisposedException"><paramref name="handler"/> has been disposed.</exception>
        /// <exception cref="ObjCException">Foundation raised an exception, such as an out-of-bounds index.</exception>
        public void EnumerateObjectsAtIndexesOptionsUsingBlock(NSIndexSet indexes, NSEnumerationOptions opts, NSArrayEnumerationHandler handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            handler.Block.WithHandle((Array: this, Indexes: indexes, Options: opts), static (pointer, state) =>
                state.Array.EnumerateObjectsAtIndexesOptionsUsingBlock(state.Indexes, state.Options, pointer));
        }
    }
}
