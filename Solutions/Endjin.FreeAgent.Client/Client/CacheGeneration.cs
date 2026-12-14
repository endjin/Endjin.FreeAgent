// <copyright file="CacheGeneration.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Primitives;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Invalidates, in one step, every cache entry a resource class has added, without tracking their keys.
/// Every cache read and write in a resource class goes through this class.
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
/// token to <see cref="Set{T}(string, T, CancellationToken, TimeSpan?, TimeSpan?)"/> when it caches the
/// result. If a write invalidated the cache while the read was in flight, the captured generation is
/// already cancelled and the result, which may predate the write, is not cached.
/// </para>
/// <para>
/// The generation is stored with the value, and <see cref="TryGet{T}"/> treats an entry whose generation
/// has been cancelled as a miss. <see cref="MemoryCache"/> can still return such an entry for a moment
/// after its expiration token fires (for example while a concurrent set is replacing it), so relying on
/// the expiration token alone can return data older than a write that has already completed.
/// </para>
/// <para>
/// A write sends its request through <see cref="InvalidateAfterAsync{T}(Task{T})"/>, which invalidates
/// whether the request succeeds or fails. A failed write may still have been carried out (a 5xx, a
/// timeout or a lost connection after the request was sent), so it is treated as a change.
/// </para>
/// <para>
/// Instances are shared: <see cref="For"/> returns one per resource class and cache, whichever
/// client asks, so a write through any instance of a class, in any client that shares the cache,
/// invalidates what every instance has cached. Invalidating a generation also invalidates its dependents, the generations of the
/// other classes whose cached data the class's writes change, as listed in <see cref="CacheDependencies"/>;
/// it does not go on to their own dependents.
/// </para>
/// </remarks>
internal sealed class CacheGeneration
{
    /// <summary>
    /// The generations of each cache, by resource class. A weak table, so a cache and its generations are
    /// collected together; it is not an entry in the cache, so eviction or compaction cannot drop it.
    /// </summary>
    private static readonly ConditionalWeakTable<IMemoryCache, ConcurrentDictionary<Type, CacheGeneration>> GenerationsByCache = new();

    private readonly IMemoryCache cache;
    private readonly Lock invalidating = new();
    private readonly Func<IEnumerable<CacheGeneration>> resolveDependents;
    private CacheGeneration[]? dependents;
    private CancellationTokenSource source = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheGeneration"/> class.
    /// </summary>
    /// <param name="cache">The cache the entries are added to.</param>
    /// <param name="dependents">
    /// Returns the generations of the other classes whose cached data a write in this class changes. It
    /// is called the first time this generation is invalidated, so generations can depend on each other.
    /// </param>
    internal CacheGeneration(IMemoryCache cache, Func<IEnumerable<CacheGeneration>>? dependents = null)
    {
        this.cache = cache;
        this.resolveDependents = dependents ?? (static () => []);
    }
    /// <summary>
    /// Gets the generation of a resource class in a cache, shared by every client and every instance of
    /// the class that uses that cache.
    /// </summary>
    /// <param name="resource">The resource class.</param>
    /// <param name="cache">The cache the resource class adds its entries to.</param>
    /// <returns>The generation. The same instance is returned for the same class and cache.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cache"/> is null.</exception>
    /// <remarks>
    /// The cache keys are the same for every client, so the generations must be too: if two clients that
    /// share a cache had their own generations, a write through one would not expire what the other cached
    /// under the same key, and the writer would read the other client's stale entry. Separate caches keep
    /// separate generations.
    /// </remarks>
    internal static CacheGeneration For(Type resource, IMemoryCache cache)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(cache);

        ConcurrentDictionary<Type, CacheGeneration> generations = GenerationsByCache.GetValue(cache, static _ => new());
        return generations.GetOrAdd(
            resource,
            static (type, cache) => new CacheGeneration(
                cache,
                () => CacheDependencies.AlsoInvalidatedBy(type).Select(other => For(other, cache))),
            cache);
    }


    /// <summary>
    /// Waits for a write, then invalidates this generation and its dependents, whether the write
    /// succeeded or failed.
    /// </summary>
    /// <typeparam name="T">The type of the write's result.</typeparam>
    /// <param name="write">The write request, already started.</param>
    /// <returns>The write's result.</returns>
    /// <remarks>
    /// The generation is invalidated once the response has arrived, before the caller reads its body. A
    /// write that fails is treated as one that may have been carried out: after a 5xx, a timeout or a lost
    /// connection the server may have acted, and even a 4xx costs no more than a refetch. Invalidating on
    /// every outcome is simpler than deciding which failures prove that nothing changed.
    /// </remarks>
    internal async Task<T> InvalidateAfterAsync<T>(Task<T> write)
    {
        try
        {
            return await write.ConfigureAwait(false);
        }
        finally
        {
            this.Invalidate();
        }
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
    /// Gets a value cached by <see cref="Set{T}(string, T, CancellationToken, TimeSpan?, TimeSpan?)"/>,
    /// if it is still current.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The cached value, or the default value on a miss.</param>
    /// <returns>
    /// <see langword="true"/> if the key holds a value of type <typeparamref name="T"/> whose generation has
    /// not been invalidated; otherwise <see langword="false"/>.
    /// </returns>
    internal bool TryGet<T>(string key, out T? value)
    {
        if (this.cache.TryGetValue(key, out object? stored)
            && stored is Entry<T> entry
            && !entry.Generation.IsCancellationRequested)
        {
            value = entry.Value;
            return true;
        }

        value = default;
        return false;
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
    /// check, the cache expires the entry, and <see cref="TryGet{T}"/> ignores it until then.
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

        this.cache.Set(key, new Entry<T>(value, generation), options);
    }

    /// <summary>
    /// Adds a value to the cache under the generation captured before it was fetched, with the expiration
    /// of a resource class's shared entry options.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value.</param>
    /// <param name="generation">The token <see cref="Capture"/> returned before the value was fetched.</param>
    /// <param name="expiration">
    /// Options whose <see cref="MemoryCacheEntryOptions.SlidingExpiration"/> and
    /// <see cref="MemoryCacheEntryOptions.AbsoluteExpirationRelativeToNow"/> are copied to the entry.
    /// The options themselves are not changed.
    /// </param>
    internal void Set<T>(string key, T value, CancellationToken generation, MemoryCacheEntryOptions expiration)
        => this.Set(key, value, generation, expiration.SlidingExpiration, expiration.AbsoluteExpirationRelativeToNow);

    /// <summary>
    /// Expires every entry added under the current generation, and starts a new one. Does the same for
    /// each dependent generation, but not for the dependents' own dependents: a dependent's data has
    /// changed, but nothing has been written through its class.
    /// </summary>
    internal void Invalidate()
    {
        this.InvalidateOwnEntries();

        // Resolved on first use, so generations that depend on each other can be created in any order.
        // A race resolves the same list twice, which is harmless.
        CacheGeneration[] resolved = Volatile.Read(ref this.dependents) ?? [.. this.resolveDependents()];
        Volatile.Write(ref this.dependents, resolved);

        foreach (CacheGeneration dependent in resolved)
        {
            dependent.InvalidateOwnEntries();
        }
    }

    private void InvalidateOwnEntries()
    {
        // Two writes can invalidate at once. Without the lock, the second could return while the first
        // had swapped in a new source but not yet cancelled the old one, so an entry cached before both
        // writes would still be served after the second write had completed.
        lock (this.invalidating)
        {
            CancellationTokenSource previous = Interlocked.Exchange(ref this.source, new CancellationTokenSource());

            // Cancel before disposing: a token read from the old source before the swap then reports
            // cancellation, and registering on it runs the callback at once instead of failing.
            previous.Cancel();
            previous.Dispose();
        }
    }

    /// <summary>
    /// A cached value, with the generation it was cached under.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="Value">The value.</param>
    /// <param name="Generation">The generation token captured before the value was fetched.</param>
    internal sealed record Entry<T>(T Value, CancellationToken Generation);
}
