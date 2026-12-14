// <copyright file="CacheGeneration.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Microsoft.Extensions.Primitives;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Invalidates, in one step, every cache entry a resource class has added, without tracking their keys.
/// </summary>
/// <remarks>
/// <para>
/// Each entry is added with an expiration token for the current generation. <see cref="Invalidate"/>
/// cancels that generation, which expires every entry added under it, and starts a new one. The class
/// holds no state per key, so the number of distinct queries cached over a process's life does not grow
/// anything here; <see cref="IMemoryCache"/> drops expired entries and their token registrations itself.
/// </para>
/// <para>
/// A read captures the generation with <see cref="Capture"/> before it sends its request, and passes that
/// token to <see cref="Set{T}"/> when it caches the result. If a write invalidated the cache while the read
/// was in flight, the captured generation is already cancelled and the result, which may predate the
/// write, is not cached.
/// </para>
/// </remarks>
internal sealed class CacheGeneration
{
    private readonly IMemoryCache cache;
    private CancellationTokenSource source = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheGeneration"/> class.
    /// </summary>
    /// <param name="cache">The cache the entries are added to.</param>
    internal CacheGeneration(IMemoryCache cache)
    {
        this.cache = cache;
    }

    /// <summary>
    /// Gets a token for the current generation. Call this before sending the request whose result will be cached.
    /// </summary>
    /// <returns>A token that is cancelled when the cache is next invalidated.</returns>
    internal CancellationToken Capture()
    {
        while (true)
        {
            CancellationTokenSource current = Volatile.Read(ref this.source);
            try
            {
                return current.Token;
            }
            catch (ObjectDisposedException)
            {
                // Invalidate replaced this source, then cancelled and disposed it, after it was read.
                // The field already holds the new source, so read it again.
            }
        }
    }

    /// <summary>
    /// Adds a value to the cache under the generation captured before it was fetched.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value.</param>
    /// <param name="generation">The token <see cref="Capture"/> returned before the value was fetched.</param>
    /// <param name="slidingExpiration">How long the entry may go unread before it expires.</param>
    /// <param name="absoluteExpirationRelativeToNow">How long the entry may live, however often it is read.</param>
    /// <remarks>
    /// Nothing is cached if <paramref name="generation"/> has been cancelled. If it is cancelled after this
    /// check, the cache expires the entry as soon as it is added.
    /// </remarks>
    internal void Set<T>(
        string key,
        T value,
        CancellationToken generation,
        TimeSpan? slidingExpiration = null,
        TimeSpan? absoluteExpirationRelativeToNow = null)
    {
        if (generation.IsCancellationRequested)
        {
            return;
        }

        MemoryCacheEntryOptions options = new()
        {
            SlidingExpiration = slidingExpiration,
            AbsoluteExpirationRelativeToNow = absoluteExpirationRelativeToNow,
        };
        options.AddExpirationToken(new CancellationChangeToken(generation));

        this.cache.Set(key, value, options);
    }

    /// <summary>
    /// Expires every entry added under the current generation, and starts a new one.
    /// </summary>
    internal void Invalidate()
    {
        CancellationTokenSource previous = Interlocked.Exchange(ref this.source, new CancellationTokenSource());

        // Cancel before disposing: a token read from the old source before the swap then reports
        // cancellation, and registering on it runs the callback at once instead of failing.
        previous.Cancel();
        previous.Dispose();
    }
}
