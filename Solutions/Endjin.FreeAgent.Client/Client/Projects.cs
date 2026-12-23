// <copyright file="Projects.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Endjin.FreeAgent.Domain;

using NodaTime;
using NodaTime.Calendars;

using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Provides methods for managing projects via the FreeAgent API.
/// </summary>
/// <remarks>
/// <para>
/// This service class provides access to FreeAgent projects, which represent client work, internal initiatives,
/// or other trackable activities. Projects are associated with contacts, can contain tasks and timeslips, and
/// are used to organize billable and non-billable work.
/// </para>
/// <para>
/// Results are cached for 5 minutes to improve performance while maintaining reasonable data freshness,
/// as project information may change during active usage.
/// </para>
/// </remarks>
/// <seealso cref="Project"/>
/// <seealso cref="Contact"/>
/// <seealso cref="TaskItem"/>
/// <seealso cref="Timeslip"/>
public class Projects
{
    private const string ProjectEndPoint = "v2/projects";
    private const decimal DefaultHoursPerDay = 8m;
    private readonly FreeAgentClient freeAgentClient;
    private readonly CacheGeneration cacheGeneration;
    private readonly MemoryCacheEntryOptions cacheEntryOptions = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Projects"/> class.
    /// </summary>
    /// <param name="freeAgentClient">The FreeAgent HTTP client for making API requests.</param>
    /// <param name="cache">The memory cache for storing project data.</param>
    public Projects(FreeAgentClient freeAgentClient, IMemoryCache cache)
    {
        this.freeAgentClient = freeAgentClient;
        this.cacheGeneration = this.freeAgentClient.GetCacheGeneration<Projects>(cache);
        this.cacheEntryOptions.SetAbsoluteExpiration(TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// Creates a new project in FreeAgent.
    /// </summary>
    /// <param name="project">The <see cref="Project"/> object containing the project details to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// created <see cref="Project"/> object with server-assigned values (e.g., ID, URL).
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls POST /v2/projects to create a new project.
    /// Whether it succeeds or fails, the write expires all cached resource data that writes can change.
    /// </remarks>
    public async Task<Project> CreateAsync(Project project, CancellationToken cancellationToken = default)
    {
        ProjectRoot root = new() { Project = project };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PostJsonAsync(new Uri(freeAgentClient.ApiBaseUrl, ProjectEndPoint), root, cancellationToken)).ConfigureAwait(false);

        ProjectRoot? result = await response.Content.ReadFromJsonAsync<ProjectRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

        return result?.Project ?? throw new InvalidOperationException("Failed to deserialize project response.");
    }

    /// <summary>
    /// Updates an existing project in FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the project to update.</param>
    /// <param name="project">The <see cref="Project"/> object containing the updated project details.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// updated <see cref="Project"/> object with server-assigned values.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the API response cannot be deserialized.</exception>
    /// <remarks>
    /// This method calls PUT /v2/projects/{id} to update an existing project.
    /// To change some values of a fetched project, or to clear a value, use
    /// <see cref="UpdateAsync(string, Project, Project, CancellationToken)"/>. This overload sends every value that is not null.
    /// </remarks>
    public async Task<Project> UpdateAsync(string id, Project project, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        ProjectRoot root = new() { Project = project };

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(freeAgentClient.ApiBaseUrl, $"{ProjectEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        ProjectRoot? result = await response.Content.ReadOptionalJsonAsync<ProjectRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Project ?? throw new InvalidOperationException("Failed to deserialize project response.");
    }

    /// <summary>
    /// Changes only the values that differ between two versions of a project.
    /// </summary>
    /// <param name="id">The unique identifier of the project.</param>
    /// <param name="original">The project as FreeAgent returned it.</param>
    /// <param name="updated">The same project with the changes, usually made with a <c>with</c> expression.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated project. If nothing differs, no update is sent.</returns>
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
    public async Task<Project> UpdateAsync(string id, Project original, Project updated, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (ResourceChanges.Create("project", original, updated) is not JsonObject root)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.PutJsonAsync(
            new Uri(freeAgentClient.ApiBaseUrl, $"{ProjectEndPoint}/{Uri.EscapeDataString(id)}"), root, cancellationToken)).ConfigureAwait(false);

        ProjectRoot? result = await response.Content.ReadOptionalJsonAsync<ProjectRoot>(cancellationToken).ConfigureAwait(false);

        if (result is null)
        {
            return await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return result?.Project ?? throw new InvalidOperationException("Failed to deserialize project response.");
    }

    /// <summary>
    /// Deletes a project from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the project to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls DELETE /v2/projects/{id} to delete a project. The project must be deletable
    /// (check <see cref="Project.IsDeletable"/>) before calling this method.
    /// </remarks>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using HttpResponseMessage response = await this.cacheGeneration.InvalidateAfterAsync(this.freeAgentClient.DeleteAsync(
            new Uri(freeAgentClient.ApiBaseUrl, $"{ProjectEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all projects associated with a specific contact from FreeAgent.
    /// </summary>
    /// <param name="contactUri">The URI of the contact whose projects to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// <see cref="Project"/> objects associated with the specified contact.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?contact={contactUri} and handles pagination automatically.
    /// Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetByContactAsync(Uri contactUri, CancellationToken cancellationToken = default)
    {
        string urlSegment = $"{ProjectEndPoint}?contact={QueryValue.AbsoluteUri(contactUri)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out List<Project>? results))
        {
            List<ProjectsRoot> response = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<ProjectsRoot>(new Uri(freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken).ConfigureAwait(false);

            results = [.. response.SelectMany(x => x.Projects)];

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all active projects from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// active <see cref="Project"/> objects with their associated <see cref="Contact"/> entries populated.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=active, handles pagination automatically, and enriches each
    /// project with its associated contact information. Both projects and contacts are retrieved concurrently
    /// for optimal performance. Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllActiveAsync(CancellationToken cancellationToken = default)
    {
        return await GetAllActiveAsync(sort: null, nested: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all active projects from FreeAgent with optional sorting and nested contact expansion.
    /// </summary>
    /// <param name="sort">
    /// Optional sorting parameter. Valid values are "name" (default), "contact_name", "contact_display_name",
    /// "created_at", or "updated_at". Prefix with "-" for descending order (e.g., "-updated_at").
    /// </param>
    /// <param name="nested">
    /// When true, returns full contact objects inline instead of just references.
    /// When false, returns only contact URIs and ContactEntry will be populated via separate query.
    /// When null, defaults to false and ContactEntry will be populated for backward compatibility.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// active <see cref="Project"/> objects with their associated <see cref="Contact"/> entries populated.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=active with optional parameters, handles pagination automatically,
    /// and enriches each project with contact information. When nested is false or null, contacts are retrieved
    /// separately for backward compatibility. Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllActiveAsync(string? sort, bool? nested, CancellationToken cancellationToken = default)
    {
        List<string> queryParams = ["view=active"];
        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }
        if (nested.HasValue)
        {
            queryParams.Add($"nested={nested.Value.ToString().ToLowerInvariant()}");
        }

        string urlSegment = $"{ProjectEndPoint}?{string.Join("&", queryParams)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out List<Project>? results))
        {
            // If nested is not true, fetch contacts separately for backward compatibility
            if (!nested.GetValueOrDefault(false))
            {
                Task<IEnumerable<Contact>> contactsTask = this.freeAgentClient.Contacts?.GetAllWithActiveProjectsAsync(cancellationToken) ?? Task.FromResult(Enumerable.Empty<Contact>());
                Task<List<ProjectsRoot>> projectsTask = this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<ProjectsRoot>(new Uri(freeAgentClient.ApiBaseUrl, urlSegment), cancellationToken);

                await Task.WhenAll(contactsTask, projectsTask).ConfigureAwait(false);

                List<Contact> contacts = [.. (contactsTask.Result)];
                results = [.. (projectsTask.Result).SelectMany(x => x.Projects)];

                // Update projects with their contact entries using immutable pattern
                results = [.. results.Select(project => project with { ContactEntry = contacts.FirstOrDefault(x => x.Url == project.Contact) })];
            }
            else
            {
                results = await this.ReadProjectsAsync(urlSegment, nested, cancellationToken).ConfigureAwait(false);
            }

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all completed projects from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// completed <see cref="Project"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=completed and handles pagination automatically.
    /// Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllCompletedAsync(CancellationToken cancellationToken = default)
    {
        return await GetAllCompletedAsync(sort: null, nested: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all completed projects from FreeAgent with optional sorting and nested contact expansion.
    /// </summary>
    /// <param name="sort">
    /// Optional sorting parameter. Valid values are "name" (default), "contact_name", "contact_display_name",
    /// "created_at", or "updated_at". Prefix with "-" for descending order (e.g., "-updated_at").
    /// </param>
    /// <param name="nested">
    /// When true, returns full contact objects inline instead of just references.
    /// When false or null, returns only contact URIs.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// completed <see cref="Project"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=completed with optional parameters and handles
    /// pagination automatically. Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllCompletedAsync(string? sort, bool? nested, CancellationToken cancellationToken = default)
    {
        List<string> queryParams = ["view=completed"];
        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }
        if (nested.HasValue)
        {
            queryParams.Add($"nested={nested.Value.ToString().ToLowerInvariant()}");
        }

        string urlSegment = $"{ProjectEndPoint}?{string.Join("&", queryParams)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out List<Project>? results))
        {
            results = await this.ReadProjectsAsync(urlSegment, nested, cancellationToken).ConfigureAwait(false);

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all cancelled projects from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// cancelled <see cref="Project"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=cancelled and handles pagination automatically.
    /// Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllCancelledAsync(CancellationToken cancellationToken = default)
    {
        return await GetAllCancelledAsync(sort: null, nested: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all cancelled projects from FreeAgent with optional sorting and nested contact expansion.
    /// </summary>
    /// <param name="sort">
    /// Optional sorting parameter. Valid values are "name" (default), "contact_name", "contact_display_name",
    /// "created_at", or "updated_at". Prefix with "-" for descending order (e.g., "-updated_at").
    /// </param>
    /// <param name="nested">
    /// When true, returns full contact objects inline instead of just references.
    /// When false or null, returns only contact URIs.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// cancelled <see cref="Project"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=cancelled with optional parameters and handles
    /// pagination automatically. Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllCancelledAsync(string? sort, bool? nested, CancellationToken cancellationToken = default)
    {
        List<string> queryParams = ["view=cancelled"];
        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }
        if (nested.HasValue)
        {
            queryParams.Add($"nested={nested.Value.ToString().ToLowerInvariant()}");
        }

        string urlSegment = $"{ProjectEndPoint}?{string.Join("&", queryParams)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out List<Project>? results))
        {
            results = await this.ReadProjectsAsync(urlSegment, nested, cancellationToken).ConfigureAwait(false);

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all hidden projects from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// hidden <see cref="Project"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=hidden and handles pagination automatically.
    /// Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllHiddenAsync(CancellationToken cancellationToken = default)
    {
        return await GetAllHiddenAsync(sort: null, nested: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all hidden projects from FreeAgent with optional sorting and nested contact expansion.
    /// </summary>
    /// <param name="sort">
    /// Optional sorting parameter. Valid values are "name" (default), "contact_name", "contact_display_name",
    /// "created_at", or "updated_at". Prefix with "-" for descending order (e.g., "-updated_at").
    /// </param>
    /// <param name="nested">
    /// When true, returns full contact objects inline instead of just references.
    /// When false or null, returns only contact URIs.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// hidden <see cref="Project"/> objects.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects?view=hidden with optional parameters and handles
    /// pagination automatically. Results are cached for 5 minutes.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllHiddenAsync(string? sort, bool? nested, CancellationToken cancellationToken = default)
    {
        List<string> queryParams = ["view=hidden"];
        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }
        if (nested.HasValue)
        {
            queryParams.Add($"nested={nested.Value.ToString().ToLowerInvariant()}");
        }

        string urlSegment = $"{ProjectEndPoint}?{string.Join("&", queryParams)}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out List<Project>? results))
        {
            results = await this.ReadProjectsAsync(urlSegment, nested, cancellationToken).ConfigureAwait(false);

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves all projects from FreeAgent.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="Project"/> objects in the FreeAgent account.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects, handles pagination automatically, and caches the result for
    /// 5 minutes. All projects are included regardless of status.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await GetAllAsync(sort: null, nested: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves all projects from FreeAgent with optional sorting and nested contact expansion.
    /// </summary>
    /// <param name="sort">
    /// Optional sorting parameter. Valid values are "name" (default), "contact_name", "contact_display_name",
    /// "created_at", or "updated_at". Prefix with "-" for descending order (e.g., "-updated_at").
    /// </param>
    /// <param name="nested">
    /// When true, returns full contact objects inline instead of just references.
    /// When false or null, returns only contact URIs.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a collection of
    /// all <see cref="Project"/> objects in the FreeAgent account.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects with optional query parameters, handles pagination automatically,
    /// and caches the result for 5 minutes. All projects are included regardless of status.
    /// </remarks>
    public async Task<IEnumerable<Project>> GetAllAsync(string? sort, bool? nested, CancellationToken cancellationToken = default)
    {
        List<string> queryParams = [];
        if (!string.IsNullOrEmpty(sort))
        {
            queryParams.Add($"sort={Uri.EscapeDataString(sort)}");
        }
        if (nested.HasValue)
        {
            queryParams.Add($"nested={nested.Value.ToString().ToLowerInvariant()}");
        }

        string queryString = queryParams.Count > 0 ? $"?{string.Join("&", queryParams)}" : string.Empty;
        string urlSegment = $"{ProjectEndPoint}{queryString}";
        string cacheKey = urlSegment;

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out List<Project>? results))
        {
            results = await this.ReadProjectsAsync(urlSegment, nested, cancellationToken).ConfigureAwait(false);

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? [];
    }

    /// <summary>
    /// Retrieves a specific project by its ID from FreeAgent.
    /// </summary>
    /// <param name="id">The unique identifier of the project to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Project"/> object with the specified ID.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="id"/> is null or whitespace.</exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no project with the specified ID is found.</exception>
    /// <remarks>
    /// This method calls GET /v2/projects/{id} and caches the result for 5 minutes.
    /// </remarks>
    public async Task<Project> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        string cacheKey = $"{ProjectEndPoint}/{id}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Project? results))
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(new Uri(freeAgentClient.ApiBaseUrl, $"{ProjectEndPoint}/{Uri.EscapeDataString(id)}"), cancellationToken).ConfigureAwait(false);

            ProjectRoot? root = await response.Content.ReadFromJsonAsync<ProjectRoot>(SharedJsonOptions.SourceGenOptions, cancellationToken).ConfigureAwait(false);

            results = root?.Project;
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Project with ID {id} not found.");
    }

    /// <summary>
    /// Retrieves a specific project by its name from FreeAgent.
    /// </summary>
    /// <param name="name">The name of the project to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing the
    /// <see cref="Project"/> object with the specified name.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no project with the specified name is found.</exception>
    /// <remarks>
    /// This method retrieves all projects (using <see cref="GetAllAsync(CancellationToken)"/>) and performs a case-insensitive
    /// search by project name. Results are cached for 5 minutes once found.
    /// </remarks>
    public async Task<Project> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        // Not "projects/{name}", which is the key GetByIdAsync uses for a project whose id is that name.
        string cacheKey = $"{ProjectEndPoint}:name:{name}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Project? results))
        {
            IEnumerable<Project> projects = await this.GetAllAsync(cancellationToken).ConfigureAwait(false);

            results = projects.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.InvariantCultureIgnoreCase)) ?? throw new InvalidOperationException($"Project with name '{name}' not found.");
            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        return results ?? throw new InvalidOperationException($"Project with name '{name}' not found.");
    }

    /// <summary>
    /// Retrieves detailed timeslip information for all active projects within a specified date range.
    /// </summary>
    /// <param name="range">The date range to filter timeslips by.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation, containing a dictionary where
    /// each key is a <see cref="Project"/> and the value is a list of tuples containing detailed timeslip
    /// information including customer, project, user, date, effort, rates, and costs.
    /// </returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success.</exception>
    /// <remarks>
    /// <para>
    /// This method retrieves active projects and their associated timeslips within the specified date range.
    /// It then calculates detailed metrics including weekly effort tracking, billing rates, and costs.
    /// </para>
    /// <para>
    /// A task's billing rate is per hour or per day, as its billing period says. The other rate is calculated with the
    /// project's hours per day, or 8 if the project has none. Time on a task that is not billable costs 0.
    /// </para>
    /// <para>
    /// The customer is the contact's organisation name or, if there is none, the contact's own name. Amounts are in
    /// the currency of the project.
    /// </para>
    /// <para>
    /// The method enriches projects with contact information, tasks with their details, and timeslips with
    /// user and task information. The year and the week number both follow ISO 8601,
    /// so 30 December 2024 is in week 1 of 2025. Results are cached for
    /// 5 minutes with a cache key based on the date range.
    /// </para>
    /// <para>
    /// Only projects with non-zero costs in the date range are included in the result.
    /// </para>
    /// </remarks>
    public async Task<Dictionary<Project, List<(string Customer, string Project, string User, DateTimeOffset Date, int Year, int WeekNumber, decimal Effort, decimal? DayRate, decimal? HourlyRate, string Level, decimal? Cost, string Comment)>>> GetActiveProjectsDetailsByDateRangeAsync(DateInterval range, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"{ProjectEndPoint}/active/date/{range.Start.ToFreeAgentDateString()}/{range.End.ToFreeAgentDateString()}";

        CancellationToken generation = this.cacheGeneration.Capture();

        if (!this.cacheGeneration.TryGet(cacheKey, out Dictionary<Project, List<(string Customer, string Project, string User, DateTimeOffset Date, int Year, int WeekNumber, decimal Effort, decimal? DayRate, decimal? HourlyRate, string Level, decimal? Cost, string Comment)>>? results))
        {
            results = [];

            // One request for each kind of resource, whatever the number of projects: FreeAgent limits requests per minute.
            Task<IEnumerable<Contact>> contactsTask = this.freeAgentClient.Contacts.GetAllWithActiveProjectsAsync(cancellationToken);
            Task<IEnumerable<Project>> projectsTask = this.freeAgentClient.Projects.GetAllActiveAsync(cancellationToken);
            Task<IEnumerable<User>> usersTask = this.freeAgentClient.Users.GetAllUsersAsync(cancellationToken: cancellationToken);
            Task<IEnumerable<TaskItem>> tasksTask = this.freeAgentClient.Tasks.GetAllAsync(cancellationToken: cancellationToken);
            Task<IEnumerable<Timeslip>> timeslipsTask = this.freeAgentClient.Timeslips.GetAllAsync(
                range.Start.ToFreeAgentDateString(), range.End.ToFreeAgentDateString(), cancellationToken: cancellationToken);

            await Task.WhenAll(contactsTask, projectsTask, usersTask, tasksTask, timeslipsTask).ConfigureAwait(false);

            ILookup<Uri?, Contact> contacts = contactsTask.Result.ToLookup(x => x.Url);
            ILookup<Uri?, User> users = usersTask.Result.ToLookup(x => x.Url);
            ILookup<Uri?, TaskItem> tasks = tasksTask.Result.ToLookup(x => x.Url);
            ILookup<Uri?, Timeslip> timeslips = timeslipsTask.Result
                .Where(x => x.DatedOn is DateOnly datedOn && range.Contains(LocalDate.FromDateOnly(datedOn)))
                .Select(x => x with { TaskEntry = tasks[x.Task].FirstOrDefault(), UserEntry = users[x.User].FirstOrDefault() })
                .ToLookup(x => x.Project);

            foreach (Project activeProject in projectsTask.Result.Where(x => x.Url is not null))
            {
                Project project = activeProject with
                {
                    ContactEntry = contacts[activeProject.Contact].FirstOrDefault() ?? activeProject.ContactEntry,
                    TimeslipEntries = [.. timeslips[activeProject.Url]],
                };

                List<(string Customer, string Project, string User, DateTimeOffset Date, int Year, int WeekNumber, decimal Effort, decimal? DayRate, decimal? HourlyRate, string Level, decimal? Cost, string Comment)> entries = [];

                foreach (Timeslip timeslip in project.TimeslipEntries)
                {
                    DateOnly datedOn = timeslip.DatedOn!.Value;
                    LocalDate localDate = LocalDate.FromDateOnly(datedOn);
                    decimal effort = timeslip.Hours ?? 0m;
                    (decimal? dayRate, decimal? hourlyRate) = GetBillingRates(project, timeslip.TaskEntry);

                    entries.Add((
                        Customer: GetContactName(project.ContactEntry),
                        Project: project.Name ?? string.Empty,
                        User: timeslip.UserEntry?.FullName ?? "Unknown",
                        Date: new DateTimeOffset(datedOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                        Year: WeekYearRules.Iso.GetWeekYear(localDate),
                        WeekNumber: WeekYearRules.Iso.GetWeekOfWeekYear(localDate),
                        Effort: effort,
                        DayRate: dayRate,
                        HourlyRate: hourlyRate,
                        Level: timeslip.TaskEntry?.Name ?? string.Empty,
                        Cost: timeslip.TaskEntry is { IsBillable: false } ? 0m : hourlyRate * effort,
                        Comment: timeslip.Comment ?? string.Empty));
                }

                if (entries.Sum(x => x.Cost) != 0)
                {
                    results.Add(project, entries);
                }
            }

            this.cacheGeneration.Set(cacheKey, results, generation, this.cacheEntryOptions);
        }

        // A copy, so that a caller that changes it does not change what is cached.
        return results?.ToDictionary(x => x.Key, x => x.Value.ToList()) ?? [];
    }

    private static (decimal? DayRate, decimal? HourlyRate) GetBillingRates(Project project, TaskItem? task)
    {
        decimal hoursPerDay = project.HoursPerDay is > 0 and decimal hours ? hours : DefaultHoursPerDay;
        decimal? rate = task?.BillingRate;
        string? period = task?.BillingPeriod ?? project.BillingPeriod;

        return string.Equals(period, "day", StringComparison.OrdinalIgnoreCase)
            ? (rate, rate / hoursPerDay)
            : (rate * hoursPerDay, rate);
    }

    private static string GetContactName(Contact? contact) =>
        string.IsNullOrWhiteSpace(contact?.OrganisationName)
            ? $"{contact?.FirstName} {contact?.LastName}".Trim()
            : contact.OrganisationName;

    private async Task<List<Project>> ReadProjectsAsync(string urlSegment, bool? nested, CancellationToken cancellationToken)
    {
        Uri uri = new(this.freeAgentClient.ApiBaseUrl, urlSegment);

        return nested == true
            ? [.. (await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<JsonObject>(uri, cancellationToken).ConfigureAwait(false)).SelectMany(NestedResources.Projects)]
            : [.. (await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<ProjectsRoot>(uri, cancellationToken).ConfigureAwait(false)).SelectMany(x => x.Projects)];
    }
}