// <copyright file="RefreshTokenCallback.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Client.OAuth2;

/// <summary>
/// Calls the application's callback for a new refresh token.
/// </summary>
/// <remarks>
/// The authorization server may stop accepting the old refresh token as soon as it has issued a new one, so the
/// application must be able to store the new one even if the request that caused the refresh is cancelled. The callback
/// therefore gets a cancellation token that has only a time limit, not the caller's.
/// </remarks>
internal static class RefreshTokenCallback
{
    /// <summary>
    /// The time the callback has before its cancellation token is cancelled.
    /// </summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Calls the callback.
    /// </summary>
    /// <param name="callback">The application's callback.</param>
    /// <param name="refreshToken">The new refresh token.</param>
    /// <param name="timeout">The time limit.</param>
    /// <returns>A task that completes when the callback does.</returns>
    /// <exception cref="TimeoutException">Thrown when the callback stops because of the time limit.</exception>
    internal static async Task InvokeAsync(Func<string, CancellationToken, Task> callback, string refreshToken, TimeSpan timeout)
    {
        using CancellationTokenSource limit = new(timeout);
        try
        {
            await callback(refreshToken, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (limit.IsCancellationRequested)
        {
            // The caller did not cancel, so this must not look like a cancellation.
            throw new TimeoutException($"The callback for a new refresh token did not finish within {timeout}.", ex);
        }
    }

    /// <summary>
    /// Waits for work that must finish even if the caller stops waiting.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="work">The work, which does not observe <paramref name="cancellationToken"/>.</param>
    /// <param name="cancellationToken">A token to stop waiting.</param>
    /// <returns>The result of the work.</returns>
    /// <exception cref="OperationCanceledException">Thrown when the caller stops waiting. The work continues.</exception>
    internal static async Task<T> WaitForAsync<T>(Task<T> work, CancellationToken cancellationToken)
    {
        try
        {
            return await work.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!work.IsCompleted)
        {
            // Nobody awaits the work now. The code that does it logs failures; this marks the exception as observed.
            _ = work.ContinueWith(static t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }
}
