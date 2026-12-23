// <copyright file="CacheScope.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Identifies the FreeAgent account whose data and tokens a client caches, so that clients for different accounts, or
/// for the sandbox and production, can use the same <see cref="IMemoryCache"/> without reading each other's entries.
/// </summary>
/// <remarks>
/// <para>
/// FreeAgent's tokens do not say which account they belong to, so a client cannot always tell that it uses the same
/// account as another. Two clients share a scope only if they certainly do: they were created with the same API address,
/// client ID and refresh token, or with the same authentication provider instance. Otherwise each has its own scope,
/// which costs a refetch but never returns another account's data.
/// </para>
/// <para>
/// The scope is fixed when the client is created, so it does not change when the refresh token is rotated.
/// </para>
/// </remarks>
internal sealed class CacheScope
{
    private static readonly ConditionalWeakTable<object, string> KeysByOwner = new();

    private CacheScope(string key, object? owner)
    {
        this.Key = key;
        this.Owner = owner;
    }

    /// <summary>
    /// Gets the text that starts the key of every cache entry in this scope. It contains no secrets.
    /// </summary>
    internal string Key { get; }

    /// <summary>
    /// Gets the object whose lifetime bounds this scope, or <see langword="null"/> if clients created later with the same
    /// credentials can join it.
    /// </summary>
    internal object? Owner { get; }

    /// <summary>
    /// Gets the scope for clients that authenticate with these credentials.
    /// </summary>
    /// <param name="serverUri">Any address on the FreeAgent server that the client uses.</param>
    /// <param name="clientId">The OAuth client ID.</param>
    /// <param name="refreshToken">The refresh token that the client was created with.</param>
    /// <returns>The scope. Equal arguments give equal keys.</returns>
    internal static CacheScope ForCredentials(Uri serverUri, string clientId, string refreshToken)
    {
        // Hashed, because cache keys can appear in logs and diagnostics.
        string identity = string.Join('\n', serverUri.GetLeftPart(UriPartial.Authority), clientId, refreshToken);
        return new CacheScope(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))), null);
    }

    /// <summary>
    /// Creates the scope for a client company that this account manager can access.
    /// </summary>
    /// <param name="subdomain">The subdomain of the company.</param>
    /// <returns>The scope, which lasts as long as this one.</returns>
    internal CacheScope ForClientCompany(string subdomain) => new($"{this.Key}/{subdomain}", this.Owner);

    /// <summary>
    /// Gets the scope for clients of a server that share an object, such as an authentication provider.
    /// </summary>
    /// <param name="serverUri">Any address on the FreeAgent server that the client uses.</param>
    /// <param name="owner">The object that identifies the account.</param>
    /// <returns>The scope. The same object and server give equal keys.</returns>
    internal static CacheScope ForOwner(Uri serverUri, object owner) =>
        new($"{KeysByOwner.GetValue(owner, static _ => Guid.NewGuid().ToString("N"))}@{serverUri.GetLeftPart(UriPartial.Authority)}", owner);
}
