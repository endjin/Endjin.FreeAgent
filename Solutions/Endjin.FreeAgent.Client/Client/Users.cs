// <copyright file="Users.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for accessing user information via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent users, including employees, directors, and other
/// roles. Users represent individuals who have access to the FreeAgent account and can be assigned
/// various permissions and roles.
/// </para>
/// <para>
/// Results are cached for 5 minutes to balance performance with data freshness, as user information
/// may change during active usage (e.g., adding new employees, updating roles).
/// </para>
/// </remarks>
/// <seealso cref="User"/>
/// <seealso cref="Role"/>
public class Users
{
    private const string UsersEndPoint = "v2/users";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Users"/> class.
    /// </summary>
    /// <param name="client">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing user data.</param>
    public Users(FreeAgentClient client, IMemoryCache cache)
    {
        this.freeAgentClient = client;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Users>(cache);
    }

    /// <summary>
    /// Retrieves all active employees from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a list of
    /// <see cref="User"/> objects with role <see cref="Role.Employee"/> that are not
    /// hidden, ordered by last name.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/users?view=active_staff, handles pagination automatically, filters for active employees,
    /// and caches the result for 5 minutes. Only non-hidden users with the Employee role are included.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// </remarks>
    public async Task<IList<User>> GetAllActiveEmployeesAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{UsersEndPoint}/employees/active";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IList<User>? results))
        {
            List<UsersRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}?view=active_staff"), cancellationToken).ConfigureAwait(false);
            IEnumerable<User> users = response.SelectMany(x => x.Users);

            results = [.. users.Where(x => x is { Hidden: not true, Role: Role.Employee }).OrderBy(x => x.LastName)];
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        // A copy, so that a caller that changes it does not change what is cached.
        return [.. results ?? []];
    }

    /// <summary>
    /// Retrieves all active directors from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="User"/> objects with role <see cref="Role.Director"/> that are not hidden.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/users?view=active_staff, handles pagination automatically, filters for active directors,
    /// and caches the result for 5 minutes. Only non-hidden users with the Director role are included.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<User>> GetAllDirectorsAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{UsersEndPoint}/directors/active";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<User>? results))
        {
            List<UsersRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}?view=active_staff"), cancellationToken).ConfigureAwait(false);
            IEnumerable<User> users = response.SelectMany(x => x.Users);

            results = [.. users.Where(x => x is { Hidden: not true, Role: Role.Director })];
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all users from FreeAgent.
    /// </summary>
    /// <param name="view">
    /// Optional view filter to apply. Valid values are:
    /// "all" (all users, default), "staff" (all staff), "active_staff" (active staff only),
    /// "advisors" (all advisors), "active_advisors" (active advisors only).
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="User"/> objects in the FreeAgent account matching the specified view.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/users with an optional view query parameter, handles pagination automatically,
    /// and caches the result for 5 minutes. If no view is specified, all users are returned.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// </remarks>
    public async Task<IEnumerable<User>> GetAllUsersAsync(string? view = null, CancellationToken cancellationToken = default)
    {
        string queryString = string.IsNullOrEmpty(view) ? string.Empty : $"?view={Uri.EscapeDataString(view)}";
        string cacheKey = $"{UsersEndPoint}{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<User>? results))
        {
            List<UsersRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}{queryString}"), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Users)];
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific user by their ID from FreeAgent.
    /// </summary>
    /// <param name="userId">The unique identifier of the user to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="User"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/users/{userId} and caches the result for 5 minutes.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// </remarks>
    public async Task<User> GetByIdAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        string cacheKey = $"{UsersEndPoint}/{userId}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out User? results) || results is null)
        {
            List<UserRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UserRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}/{Uri.EscapeDataString(userId)}"), cancellationToken).ConfigureAwait(false);

            // Throw before caching, so a response without a user is not served from the cache.
            results = response.FirstOrDefault()?.User ?? throw new InvalidOperationException($"User with ID {userId} not found.");
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results;
    }

    /// <summary>
    /// Retrieves the currently authenticated user's profile from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="User"/> object for the authenticated user.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls GET /v2/users/me and caches the result for 5 minutes.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time (level 1).
    /// </para>
    /// </remarks>
    public async Task<User> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{UsersEndPoint}/me";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out User? results) || results is null)
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}/me"), cancellationToken).ConfigureAwait(false);

            UserRoot? root = await response.Content.ReadFromJsonAsync<UserRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            // Throw before caching, so a response without a user is not served from the cache.
            results = root?.User ?? throw new InvalidOperationException("Failed to retrieve current user.");
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results;
    }

    /// <summary>
    /// Creates a new user in FreeAgent.
    /// </summary>
    /// <param name="user">The <see cref="User"/> object containing the user details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="User"/> object with server-assigned values (e.g., URL, timestamps).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls POST /v2/users to create a new user. If <see cref="User.SendInvitation"/> is set to true,
    /// the new user will receive an email with instructions to set up their password.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// </remarks>
    public async Task<User> CreateAsync(User user, CancellationToken cancellationToken = default)
    {
        UserRoot root = new() { User = user };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, UsersEndPoint),
            root,
            cancellationToken)).ConfigureAwait(false);

        UserRoot? result = await response.Content.ReadFromJsonAsync<UserRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.User ?? throw new InvalidOperationException("Failed to deserialize user response.");
    }

    /// <summary>
    /// Updates an existing user in FreeAgent.
    /// </summary>
    /// <param name="userId">The unique identifier of the user to update.</param>
    /// <param name="user">The <see cref="User"/> object containing the updated user details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="User"/> object with the latest server values.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/users/{userId} to update the user.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// To change some values of a fetched user, or to clear a value, use
    /// <see cref="UpdateAsync(string, User, User, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<User> UpdateAsync(string userId, User user, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        UserRoot root = new() { User = user };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}/{Uri.EscapeDataString(userId)}"),
            root,
            cancellationToken)).ConfigureAwait(false);

        UserRoot? result = await response.Content.ReadOptionalJsonAsync<UserRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        return result?.User ?? throw new InvalidOperationException("Failed to deserialize user response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a user.
    /// </summary>
    /// <param name="userId">The unique identifier of the user.</param>
    /// <param name="original">The user as FreeAgent returned it.</param>
    /// <param name="updated">The same user with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated user. If nothing differs, no update is sent.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="userId"/> is null or whitespace, or when <paramref name="updated"/> has no list where
    /// <paramref name="original"/> has one.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when a version is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// A value that is null only in <paramref name="updated"/> is cleared in FreeAgent. Values that did not change are not
    /// sent, so FreeAgent recalculates the ones that depend on a change.
    /// </remarks>
    public async Task<User> UpdateAsync(string userId, User original, User updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        if (ResourceChanges.Create("user", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}/{Uri.EscapeDataString(userId)}"),
            root,
            cancellationToken)).ConfigureAwait(false);

        UserRoot? result = await response.Content.ReadOptionalJsonAsync<UserRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        return result?.User ?? throw new InvalidOperationException("Failed to deserialize user response.");
    }

    /// <summary>
    /// Updates the currently authenticated user's profile in FreeAgent.
    /// </summary>
    /// <param name="user">The <see cref="User"/> object containing the updated profile details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="User"/> object with the latest server values.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// <para>
    /// This method calls PUT /v2/users/me to update the current user's own profile.
    /// </para>
    /// <para>
    /// Minimum Access Level: Time (level 1).
    /// </para>
    /// </remarks>
    public async Task<User> UpdateCurrentUserAsync(User user, CancellationToken cancellationToken = default)
    {
        UserRoot root = new() { User = user };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}/me"),
            root,
            cancellationToken)).ConfigureAwait(false);

        UserRoot? result = await response.Content.ReadOptionalJsonAsync<UserRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false);
        }

        return result?.User ?? throw new InvalidOperationException("Failed to deserialize user response.");
    }

    /// <summary>
    /// Deletes a user from FreeAgent.
    /// </summary>
    /// <param name="userId">The unique identifier of the user to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method calls DELETE /v2/users/{userId} to delete the user.
    /// </para>
    /// <para>
    /// Minimum Access Level: Tax, Accounting &amp; Users (level 7).
    /// </para>
    /// </remarks>
    public async Task DeleteAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{UsersEndPoint}/{Uri.EscapeDataString(userId)}"), cancellationToken)).ConfigureAwait(false);
    }
}
