// <copyright file="Contacts.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing contacts via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent contacts, which represent customers, suppliers,
/// and other business relationships. Contacts are used to associate invoices, bills, projects, and
/// other transactions with specific organizations or individuals.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance while maintaining reasonable data freshness,
/// as contact information may change during active usage.
/// </para>
/// </remarks>
/// <seealso cref="Contact"/>
public class Contacts
{
    private const string ContactsEndPoint = "v2/contacts";
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="Contacts"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing contact data.</param>
    public Contacts(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Contacts>(cache);
    }

    /// <summary>
    /// Creates a new contact in FreeAgent.
    /// </summary>
    /// <param name="contact">The <see cref="Contact"/> object containing the contact details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Contact"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/contacts to create a new contact.
    /// </remarks>
    public async Task<Contact> CreateAsync(Contact contact, CancellationToken cancellationToken = default)
    {
        ContactRoot root = new() { Contact = contact };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, ContactsEndPoint),
            root,
            cancellationToken)).ConfigureAwait(false);

        ContactRoot? result = await response.Content.ReadFromJsonAsync<ContactRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Contact ?? throw new InvalidOperationException("Failed to deserialize contact response.");
    }

    /// <summary>
    /// Retrieves all contacts that have active projects associated with them.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Contact"/> objects that have at least one active project.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method uses the 'active_projects' view (GET /v2/contacts?view=active_projects) which returns
    /// contacts with active projects. Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Contact>> GetAllWithActiveProjectsAsync(CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{ContactsEndPoint}/active/projects";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Contact>? results))
        {
            results = await this.GetAllAsync("active_projects", cancellationToken: cancellationToken).ConfigureAwait(false);
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all active contacts from FreeAgent.
    /// </summary>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// active <see cref="Contact"/> objects in the FreeAgent account.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/contacts?view=active, handles pagination automatically, and caches the
    /// result for 5 minutes. Only active contacts are included by default. To retrieve all contacts including
    /// hidden ones, use GetAllAsync("all").
    /// </remarks>
    public async Task<IEnumerable<Contact>> GetAllAsync()
    {
        return await this.GetAllAsync("active").ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves contacts from FreeAgent with filtering and sorting options.
    /// </summary>
    /// <param name="view">
    /// The view filter to apply. Valid values are:
    /// "all" (all contacts including hidden), "active" (active contacts only, default),
    /// "clients" (all clients), "suppliers" (active suppliers only),
    /// "active_projects" (contacts with active projects),
    /// "completed_projects" (contacts with completed invoices),
    /// "open_clients" (clients with open invoices), "open_suppliers" (suppliers with open bills),
    /// "hidden" (hidden contacts only).
    /// </param>
    /// <param name="sort">
    /// Optional sort parameter. Valid values are:
    /// "name" (by concatenated name, default), "created_at" (by creation date),
    /// "updated_at" (by modification date).
    /// Prefix with '-' for descending order (e.g., "-updated_at").
    /// </param>
    /// <param name="updatedSince">
    /// Optional filter to retrieve only contacts updated after this timestamp.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Contact"/> objects matching the specified criteria.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="view"/> is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/contacts with the specified query parameters, handles pagination automatically,
    /// and caches the result for 5 minutes using a cache key that includes all parameters.
    /// </remarks>
    public async Task<IEnumerable<Contact>> GetAllAsync(
        string view = "active",
        string? sort = null,
        DateTimeOffset? updatedSince = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);

        List<string> queryParams = [$"view={Uri.EscapeDataString(view)}"];

        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }

        if (updatedSince.HasValue)
        {
            queryParams.Add($"updated_since={QueryValue.Timestamp(updatedSince.Value)}");
        }

        string queryString = string.Join("&", queryParams);
        string cacheKey = $"{ContactsEndPoint}?{queryString}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out IEnumerable<Contact>? results))
        {
            List<ContactsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<ContactsRoot>(
                new Uri(this.freeAgentClient.ApiBaseUrl, $"{ContactsEndPoint}?{queryString}"),
                cancellationToken)
                .ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Contacts)];
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific contact by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the contact to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Contact"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no contact with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/contacts/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Contact> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{ContactsEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Contact? results) || results is null)
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{ContactsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            ContactRoot? root = await response.Content.ReadFromJsonAsync<ContactRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            // Throw before caching, so a response without a contact is not served from the cache.
            results = root?.Contact ?? throw new InvalidOperationException($"Contact with ID {id} not found.");
            this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
        }

        return results;
    }

    /// <summary>
    /// Retrieves a specific contact by its organization name from FreeAgent.
    /// </summary>
    /// <param name="organisationName">The organization name of the contact to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Contact"/> object with the specified organization name.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="organisationName"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no contact with the specified organization name is found.</exception>
    /// <remarks>
    /// This method retrieves the active contacts and performs a case-insensitive search by organization name. It does not
    /// find a hidden contact. Results are cached for 5 minutes once found.
    /// </remarks>
    public async Task<Contact> GetByOrganisationNameAsync(string organisationName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organisationName);

        // Not "contacts/{name}", which is the key GetByIdAsync uses for a contact whose id is that name.
        string cacheKey = $"{ContactsEndPoint}:organisation-name:{organisationName}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Contact? results))
        {
            IEnumerable<Contact> contacts = await this.GetAllAsync("active", cancellationToken: cancellationToken).ConfigureAwait(false);
            results = contacts.FirstOrDefault(x => string.Equals(x.OrganisationName, organisationName, StringComparison.InvariantCultureIgnoreCase));

            if (results != null)
            {
                this.cacheGeneration.Set(cacheKey, results, generation, absoluteExpirationRelativeToNow: TimeSpan.FromMinutes(5));
            }
        }

        return results ?? throw new InvalidOperationException($"Contact with organisation name '{organisationName}' not found.");
    }

    /// <summary>
    /// Updates an existing contact in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the contact to update.</param>
    /// <param name="contact">The <see cref="Contact"/> object containing the updated contact details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Contact"/> object with the latest server values.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/contacts/{id} to update the contact.
    /// To change some values of a fetched contact, or to clear a value, use
    /// <see cref="UpdateAsync(string, Contact, Contact, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Contact> UpdateAsync(string id, Contact contact, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        ContactRoot root = new() { Contact = contact };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{ContactsEndPoint}/{Uri.EscapeDataString(id)}"),
            root,
            cancellationToken)).ConfigureAwait(false);

        ContactRoot? result = await response.Content.ReadOptionalJsonAsync<ContactRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Contact ?? throw new InvalidOperationException("Failed to deserialize contact response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a contact.
    /// </summary>
    /// <param name="id">The unique identifier of the contact.</param>
    /// <param name="original">The contact as FreeAgent returned it.</param>
    /// <param name="updated">The same contact with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated contact. If nothing differs, no update is sent.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="id"/> is null or whitespace, or when <paramref name="updated"/> has no list where
    /// <paramref name="original"/> has one.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when a version is null.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// A value that is null only in <paramref name="updated"/> is cleared in FreeAgent. Values that did not change are not
    /// sent, so FreeAgent recalculates the ones that depend on a change.
    /// </remarks>
    public async Task<Contact> UpdateAsync(string id, Contact original, Contact updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("contact", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(this.freeAgentClient.ApiBaseUrl, $"{ContactsEndPoint}/{Uri.EscapeDataString(id)}"),
            root,
            cancellationToken)).ConfigureAwait(false);

        ContactRoot? result = await response.Content.ReadOptionalJsonAsync<ContactRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Contact ?? throw new InvalidOperationException("Failed to deserialize contact response.");
    }

    /// <summary>
    /// Deletes a contact from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the contact to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/contacts/{id} to delete the contact. Note that contacts with
    /// associated projects, invoices, or
    /// bills cannot be deleted and should instead be marked as hidden.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(new Uri(this.freeAgentClient.ApiBaseUrl, $"{ContactsEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }
}
