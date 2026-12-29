// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.ExceptionServices;

namespace XenoAtom.Reactive;

/// <summary>Brings an <see langword="await"/> back to the thread of a dispatcher, as long as its host runs.</summary>
internal sealed class DispatcherSynchronizationContext(Dispatcher dispatcher) : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object? state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (dispatcher.Host is not { } host || !host.TryPost(new PostedAction(callback, state), dispatcher))
        {
            // The app has ended: its dispatcher does not reach the next one. The method goes on on another thread.
            base.Post(callback, state);
        }
    }

    public override void Send(SendOrPostCallback callback, object? state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (dispatcher.CheckAccess() || !dispatcher.IsRunning)
        {
            callback(state);
            return;
        }

        using var done = new ManualResetEventSlim();
        ExceptionDispatchInfo? exception = null;
        Post(_ =>
        {
            try
            {
                callback(state);
            }
            catch (Exception e)
            {
                exception = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                done.Set();
            }
        }, null);
        done.Wait();
        exception?.Throw();
    }

    public override SynchronizationContext CreateCopy() => this;
}
