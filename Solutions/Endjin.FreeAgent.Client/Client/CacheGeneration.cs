// <copyright file="CacheGeneration.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Primitives;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Invalidates, in one step, every cache entry under a generation, without tracking their keys. Every
/// cache read and write in a resource class goes through this class.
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
/// Every resource class whose data any write through this client can change shares one generation per
/// cache, so any write expires everything those classes have cached. FreeAgent's resources are joined in
/// too many ways (an invoice changes a contact's balance, which a project embeds; renaming a contact
/// changes every invoice's contact name; an invoice marks timeslips, expenses and bills as billed) for a
/// list of which writes change which classes to stay complete. The cost is a refetch of the other
/// classes' data after each write. Only <see cref="ReferenceData"/>, which no write can change, keeps a
/// generation per class. See <see cref="For"/>.
/// </para>
/// <para>
/// Generations and cache keys belong to a <see cref="CacheScope"/>, so clients for different accounts that use the same
/// cache neither read nor expire each other's entries.
/// </para>
/// </remarks>
internal sealed class CacheGeneration
{
    /// <summary>
    /// The resource classes whose data no write through this client can change, each of which keeps its
    /// own generation, so writes do not expire it. Every other resource class shares one generation.
    /// </summary>
    /// <remarks>
    /// When it is unclear whether a write can change a class's data, the class shares the generation: a
    /// needless refetch is cheaper than a stale read. Considered and left shared: SalesTaxRates (a
    /// non-UK company's sales tax rates come from its sales tax periods, which SalesTaxPeriods writes),
    /// BankFeeds (deleting a bank account removes its feed), EmailAddresses (the verified sender addresses
    /// include users' email addresses, which Users writes change), and Company, DepreciationProfiles and
    /// PayrollProfiles (settings and payroll that other writes can affect).
    /// </remarks>
    internal static readonly IReadOnlySet<Type> ReferenceData = new HashSet<Type>
    {
        // The Construction Industry Scheme deduction bands chosen in the company's CIS settings, which no
        // write through this client changes.
        typeof(CisBands),

        // The EU member states' published VAT rates by country and date, set by each state.
        typeof(EcMossSalesTaxRates),
    };

    /// <summary>
    /// The generations of each cache. A weak table, so a cache and its generations are collected together;
    /// it is not an entry in the cache, so eviction or compaction cannot drop it.
    /// </summary>
    private static readonly ConditionalWeakTable<IMemoryCache, CacheGenerations> GenerationsByCache = new();

    private readonly IMemoryCache cache;
    private readonly string keyPrefix;
    private readonly Lock invalidating = new();
    private CancellationTokenSource source = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheGeneration"/> class.
    /// </summary>
    /// <param name="cache">The cache the entries are added to.</param>
    /// <param name="keyPrefix">Text added to the start of every cache key.</param>
    internal CacheGeneration(IMemoryCache cache, string keyPrefix = "")
    {
        this.cache = cache;
        this.keyPrefix = keyPrefix;
    }

    /// <summary>
    /// Gets the generation a resource class caches under in a cache: the cache's shared generation, or,
    /// for a class in <see cref="ReferenceData"/>, the class's own.
    /// </summary>
    /// <param name="resource">The resource class.</param>
    /// <param name="cache">The cache the resource class adds its entries to.</param>
    /// <param name="scope">The account whose data is cached.</param>
    /// <returns>The generation. The same instance is returned for the same class, cache and scope.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <remarks>
    /// The cache keys are the same for every client in a scope, so the generations must be too: if two clients for one
    /// account that share a cache had their own generations, a write through one would not expire what the other cached
    /// under the same key, and the writer would read the other client's stale entry. Separate caches keep
    /// separate generations.
    /// </remarks>
    internal static CacheGeneration For(Type resource, IMemoryCache cache, CacheScope scope)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(scope);

        Generations generations = GenerationsByCache.GetValue(cache, static c => new CacheGenerations(c)).For(scope);
        return ReferenceData.Contains(resource)
            ? generations.Reference.GetOrAdd(resource, static (_, g) => g.Create(), generations)
            : generations.Shared;
    }

    /// <summary>
    /// Waits for a write, then invalidates this generation, whether the write succeeded or failed.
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
        if (this.cache.TryGetValue(this.keyPrefix + key, out object? stored)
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
    /// <param name="value">The value. Nothing is cached if it is <see langword="null"/>.</param>
    /// <param name="generation">The token <see cref="Capture"/> returned before the value was fetched.</param>
    /// <param name="slidingExpiration">How long the entry may go unread before it expires.</param>
    /// <param name="absoluteExpirationRelativeToNow">How long the entry may live, however often it is read.</param>
    /// <remarks>
    /// <para>
    /// Nothing is cached if <paramref name="value"/> is <see langword="null"/>. A null value means the
    /// response held no result, which the caller reports as an error; caching it would serve that error
    /// again, without a request, until the entry expired. Any entry already under
    /// <paramref name="key"/> is left as it is.
    /// </para>
    /// <para>
    /// Nothing is cached if <paramref name="generation"/> has been cancelled. If it is cancelled after this
    /// check, the cache expires the entry, and <see cref="TryGet{T}"/> ignores it until then.
    /// </para>
    /// </remarks>
    internal void Set<T>(
        string key,
        T value,
        CancellationToken generation,
        TimeSpan? slidingExpiration = null,
        TimeSpan? absoluteExpirationRelativeToNow = null)
    {
        if (value is null || generation.IsCancellationRequested)
        {
            return;
        }

        MemoryCacheEntryOptions options = new()
        {
            SlidingExpiration = slidingExpiration,
            AbsoluteExpirationRelativeToNow = absoluteExpirationRelativeToNow,
        };
        options.AddExpirationToken(new CancellationChangeToken(generation));

        this.cache.Set(this.keyPrefix + key, new Entry<T>(value, generation), options);
    }

    /// <summary>
    /// Adds a value to the cache under the generation captured before it was fetched, with the expiration
    /// of a resource class's shared entry options.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value. Nothing is cached if it is <see langword="null"/>.</param>
    /// <param name="generation">The token <see cref="Capture"/> returned before the value was fetched.</param>
    /// <param name="expiration">
    /// Options whose <see cref="MemoryCacheEntryOptions.SlidingExpiration"/> and
    /// <see cref="MemoryCacheEntryOptions.AbsoluteExpirationRelativeToNow"/> are copied to the entry.
    /// The options themselves are not changed.
    /// </param>
    internal void Set<T>(string key, T value, CancellationToken generation, MemoryCacheEntryOptions expiration)
        => this.Set(key, value, generation, expiration.SlidingExpiration, expiration.AbsoluteExpirationRelativeToNow);

    /// <summary>
    /// Expires every entry added under the current generation, and starts a new one.
    /// </summary>
    internal void Invalidate()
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

    /// <summary>
    /// The generations of one cache, by scope.
    /// </summary>
    /// <param name="cache">The cache.</param>
    private sealed class CacheGenerations(IMemoryCache cache)
    {
        // A client created later with the same credentials can read entries that are still cached, so these must last
        // as long as the cache: with a new generation, a write would not expire the older entries.
        private readonly ConcurrentDictionary<string, Generations> byCredentials = new();

        // Nothing can join these scopes once their owner has gone, so they are collected with it.
        private readonly ConditionalWeakTable<object, ConcurrentDictionary<string, Generations>> byOwner = new();

        public Generations For(CacheScope scope) =>
            (scope.Owner is null ? this.byCredentials : this.byOwner.GetValue(scope.Owner, static _ => new()))
                .GetOrAdd(scope.Key, static (key, c) => new Generations(c, $"FreeAgent:{key}:"), cache);
    }

    /// <summary>
    /// The generations of one scope in one cache: the one shared by every class whose data writes can change, and one
    /// for each class in <see cref="ReferenceData"/>.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="keyPrefix">The text that starts the key of every entry in the scope.</param>
    private sealed class Generations(IMemoryCache cache, string keyPrefix)
    {
        /// <summary>
        /// Gets the generation shared by every class whose data writes can change.
        /// </summary>
        public CacheGeneration Shared { get; } = new(cache, keyPrefix);

        /// <summary>
        /// Gets the generation of each reference data class.
        /// </summary>
        public ConcurrentDictionary<Type, CacheGeneration> Reference { get; } = new();

        /// <summary>
        /// Creates a generation for a reference data class.
        /// </summary>
        /// <returns>The new generation.</returns>
        public CacheGeneration Create() => new(cache, keyPrefix);
    }
}
