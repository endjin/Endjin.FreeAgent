// <copyright file="ClientBase.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Threading;

using Corvus.Retry;
using Corvus.Retry.Policies;
using Corvus.Retry.Strategies;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Abstract base class providing core HTTP and OAuth2 functionality for FreeAgent API clients.
/// </summary>
/// <remarks>
/// <para>
/// This class handles the foundational concerns for communicating with the FreeAgent API:
/// <list type="bullet">
/// <item><description>HTTP client initialization and configuration</description></item>
/// <item><description>OAuth2 authentication and token refresh</description></item>
/// <item><description>Request retry logic with exponential backoff</description></item>
/// <item><description>Pagination support via link headers</description></item>
/// <item><description>Thread-safe authorization header management</description></item>
/// </list>
/// </para>
/// <para>
/// The class uses dependency injection for HTTP client factory, memory cache, and logging,
/// ensuring proper resource management and testability. HTTP clients are created through
/// <see cref="IHttpClientFactory"/> to support connection pooling and socket exhaustion prevention.
/// </para>
/// <para>
/// OAuth2 token management is automatic. When a 401 Unauthorized response is received, the class
/// attempts to refresh the access token once before retrying the request. Access tokens are cached
/// to minimize token refresh requests.
/// </para>
/// </remarks>
public abstract class ClientBase
{
    internal const string JsonMediaType = "application/json";
    private readonly Lock syncRoot = new();
    private readonly SemaphoreSlim tokenRefreshLock = new(1, 1);

    // Serializes InitializeAndAuthorizeAsync, so that concurrent first calls run one initialization.
    private readonly SemaphoreSlim initializationLock = new(1, 1);

    // The innermost call to the IAuthenticationProvider that this client is awaiting in the current async flow.
    // Each scope is ended when its provider call returns, so work that the provider started, and that runs after
    // it has returned, sees an ended scope and is not treated as a call from inside the provider.
    private readonly AsyncLocal<ProviderCallScope?> providerCallScope = new();

    private const string ProviderDeadlockMessage =
        "A call to the FreeAgentClient was made while the client was waiting for its IAuthenticationProvider to return a "
        + "token, and the call needs the {0} lock, which the client holds until that token request returns. If the "
        + "provider waited for this call, neither would ever finish, so the call is refused. Make the call after the "
        + "token request has returned, or get the token without calling this client.";

    private const string ProviderRecursionMessage =
        "A call to the FreeAgentClient was made from inside a token request that was itself made from inside the "
        + "client's IAuthenticationProvider. A provider can call the client only one level deep, because a provider "
        + "that called it again on every token request would never stop, so the call is refused. Get the token "
        + "without calling this client again.";

    /// <summary>
    /// The most pages that <see cref="ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> and
    /// <see cref="ExecuteRequestAndFollowLinksAsync{T}"/> request for one list.
    /// </summary>
    /// <remarks>
    /// FreeAgent pages hold up to 100 items, so this allows up to a million items in one list. A response
    /// whose next link would make the list longer is treated as a server fault, and the request throws
    /// <see cref="InvalidOperationException"/> instead of requesting pages for ever.
    /// </remarks>
    public static int MaximumPageCount { get; } = 10_000;

    /// <summary>
    /// The most items that FreeAgent returns on one page of a list: the largest <c>per_page</c> value it accepts.
    /// </summary>
    /// <remarks>
    /// FreeAgent returns 25 items per page unless a request sends <c>per_page</c>.
    /// <see cref="ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/> asks for this many on the first page of a
    /// list, so a list needs a quarter of the requests, and
    /// <see cref="ExecutePageRequestAsync{TRoot, T}(Uri, int, int, Func{TRoot, IEnumerable{T}?}, CancellationToken)"/>
    /// accepts no more than this.
    /// </remarks>
    public const int MaximumPerPage = 100;

    private const string PageParameter = "page";
    private const string PerPageParameter = "per_page";
    private const string TotalCountHeader = "X-Total-Count";

    private const string RetryCancelledMessage =
        "The request was cancelled before a retry after a transient failure. The failure is the inner exception.";

    /// <summary>
    /// Gets or sets the base URL for the FreeAgent API.
    /// </summary>
    /// <value>
    /// The API base URL. Defaults to the production URL (https://api.freeagent.com).
    /// Set to the sandbox URL (https://api.sandbox.freeagent.com) for testing.
    /// </value>
    internal Uri ApiBaseUrl { get; set; } = FreeAgentOptions.ProductionApiBaseUrl;

    /// <summary>
    /// Gets or sets the scope of the client's cache entries, which keeps them apart from those of other accounts.
    /// </summary>
    internal CacheScope CacheScope
    {
        get => field ??= CacheScope.ForOwner(this.ApiBaseUrl, this);
        set;
    }

    /// <summary>
    /// Gets or sets the subdomain of the client company whose data to use, or null for the company that authorized the
    /// client. Set it before the client is initialized.
    /// </summary>
    internal string? Subdomain { get; set; }

    /// <summary>
    /// Gets the HTTP client factory.
    /// </summary>
    internal IHttpClientFactory? HttpClientFactory => this.httpClientFactory;

    /// <summary>
    /// Gets the memory cache.
    /// </summary>
    internal IMemoryCache? MemoryCache => this.memoryCache;

    /// <summary>
    /// Gets the logger factory.
    /// </summary>
    internal ILoggerFactory? LoggerFactory => this.loggerFactory;

    // HTTP clients - will be initialized in InitializeAndAuthorizeAsync
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor
    /// <summary>
    /// Gets or sets the HTTP client configured with OAuth2 authorization headers.
    /// </summary>
    /// <value>The authenticated HTTP client for API requests.</value>
    private HttpClient HttpClient { get; set; }
#pragma warning restore CS8618

    // Services
    private IHttpClientFactory? httpClientFactory;
    private IMemoryCache? memoryCache;
    private ILoggerFactory? loggerFactory;

    /// <summary>
    /// Gets or sets the factory that creates the retry strategy for each request.
    /// </summary>
    /// <remarks>
    /// Corvus.Retry strategies are stateful: they count the tries they have seen and never reset.
    /// Sharing one instance across requests would carry that count over, so after enough transient
    /// failures over the client's lifetime no request would be retried at all. Each request therefore
    /// gets its own instance from this factory.
    /// </remarks>
    internal Func<IRetryStrategy> RetryStrategyFactory { get; set; } = () => new Backoff();

    /// <summary>
    /// Gets or sets the policy that decides whether a failed request may be retried.
    /// </summary>
    /// <remarks>
    /// Defaults to <see cref="FreeAgentRetryPolicy"/>. Whatever policy is set, a request other than
    /// GET or HEAD is retried only after a <see cref="FreeAgentApiException"/>, never after a
    /// transport failure, and a request sent with <see cref="RetryMode.NonIdempotent"/> is retried only
    /// after a 429 (see <see cref="FreeAgentRetryPolicy.ForRequest"/>).
    /// </remarks>
    internal IRetryPolicy RetryPolicy { get; set; } = new FreeAgentRetryPolicy();

    /// <summary>
    /// Gets or sets the authentication provider.
    /// </summary>
    internal IAuthenticationProvider? AuthenticationProvider { get; set; }

    private volatile bool isInitialized;

    /// <summary>
    /// Gets or sets a value indicating whether the client has been initialized with HTTP clients and OAuth2 services.
    /// </summary>
    /// <value><c>true</c> if the client is initialized and ready to make API calls; otherwise, <c>false</c>.</value>
    [MemberNotNullWhen(true, nameof(HttpClient))]
    public bool IsInitialized
    {
        get => this.isInitialized;
        set => this.isInitialized = value;
    }

    /// <summary>
    /// Sets the HTTP client factory for creating managed HTTP client instances.
    /// </summary>
    /// <param name="factory">The HTTP client factory to use for creating HTTP clients.</param>
    /// <remarks>
    /// This method is used internally to inject the HTTP client factory dependency.
    /// The factory is required to create both authenticated and unauthenticated HTTP clients.
    /// </remarks>
    internal void SetHttpClientFactory(IHttpClientFactory factory) => this.httpClientFactory = factory;

    /// <summary>
    /// Initializes the HTTP clients and obtains an OAuth2 access token for API authorization.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous initialization operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the HTTP client factory is not configured.</exception>
    /// <remarks>
    /// <para>
    /// This method is called automatically before the first API request and is thread-safe.
    /// It performs the following operations:
    /// <list type="number">
    /// <item><description>Creates HTTP clients through the factory (authenticated and unauthenticated)</description></item>
    /// <item><description>Configures HTTP client default headers (User-Agent, Accept)</description></item>
    /// <item><description>Initializes the OAuth2 service</description></item>
    /// <item><description>Obtains an access token (either from cache or by refreshing)</description></item>
    /// <item><description>Sets the Authorization header with the bearer token</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Subsequent calls to this method after initialization complete have no effect.
    /// The initialization state is tracked by the <see cref="IsInitialized"/> property.
    /// </para>
    /// <para>
    /// Only one initialization runs at a time. Concurrent callers wait for it, and if it succeeds they
    /// return without creating a client or fetching a token of their own. An initialization that fails or
    /// is cancelled leaves the client uninitialized, so the next caller, or one already waiting, tries
    /// again. Each caller's <paramref name="cancellationToken"/> cancels only that caller's wait or that
    /// caller's own attempt; it does not fail the other callers.
    /// </para>
    /// </remarks>
    [MemberNotNull(nameof(HttpClient))]
    public async Task InitializeAndAuthorizeAsync(CancellationToken cancellationToken = default)
    {
        this.ThrowIfCalledFromAuthenticationProvider();

        if (this.IsInitialized)
        {
            return;
        }

        this.ThrowIfLockHeldByEnclosingProviderCall(HeldLocks.Initialization);

        // The compiler checks [MemberNotNull] at each await, where the caller receives an incomplete task.
        // HttpClient is set before that task completes successfully, which is all a caller that awaits it
        // can observe. Assigning it earlier would mean creating a client before the single initialization
        // holds the lock, or before it has succeeded.
#pragma warning disable CS8774 // Member must have a non-null value when exiting.
        await this.initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore CS8774
        try
        {
            // Another caller may have initialized the client while this one waited.
            if (this.IsInitialized)
            {
                return;
            }

            if (this.httpClientFactory == null)
            {
                throw new InvalidOperationException(
                    "HttpClientFactory is not configured. Please ensure IHttpClientFactory is registered in the dependency injection container " +
                    "or provide it when creating the FreeAgentClient instance. This is required for proper HTTP connection management.");
            }

            if (this.AuthenticationProvider == null)
            {
                throw new InvalidOperationException("AuthenticationProvider is not initialized.");
            }

#pragma warning disable CS8774 // Member must have a non-null value when exiting. See above.
            string accessToken = await this.GetAccessTokenAsync(this.AuthenticationProvider, false, HeldLocks.Initialization, cancellationToken).ConfigureAwait(false);
#pragma warning restore CS8774

            // Create and configure the client only once the token has arrived, so that a failed or
            // cancelled attempt leaves nothing behind for the next attempt to replace.
            HttpClient httpClient = this.httpClientFactory.CreateClient("FreeAgent");
            InitializeHttpClient(httpClient);

            if (this.Subdomain is not null)
            {
                httpClient.DefaultRequestHeaders.Add("X-Subdomain", this.Subdomain);
            }

            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            lock (this.syncRoot)
            {
                this.HttpClient = httpClient;
                this.IsInitialized = true;
            }
        }
        finally
        {
            this.initializationLock.Release();
        }
    }

    /// <summary>
    /// Initializes the default request headers for an HTTP client.
    /// </summary>
    /// <param name="httpClient">The HTTP client to configure.</param>
    /// <remarks>
    /// This method sets the User-Agent header to identify the client library
    /// and configures the Accept header to request JSON responses from the API.
    /// </remarks>
    internal static void InitializeHttpClient(HttpClient httpClient)
    {
        httpClient.DefaultRequestHeaders.Accept.Clear();
        httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "endjin-freeagent-client/1.0");

        if (!httpClient.DefaultRequestHeaders.Accept.Contains(new MediaTypeWithQualityHeaderValue(JsonMediaType)))
        {
            httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));
        }
    }

    /// <summary>
    /// Sets the memory cache for OAuth2 token storage.
    /// </summary>
    /// <param name="cache">The memory cache instance to use for caching tokens.</param>
    /// <remarks>
    /// This method is used internally to inject the memory cache dependency used
    /// for storing and retrieving OAuth2 access tokens.
    /// </remarks>
    internal void SetMemoryCache(IMemoryCache cache) => this.memoryCache = cache;

    /// <summary>
    /// Sets the logger factory for creating logger instances.
    /// </summary>
    /// <param name="factory">The logger factory to use for creating loggers.</param>
    /// <remarks>
    /// This method is used internally to inject the logger factory dependency.
    /// </remarks>
    internal void SetLoggerFactory(ILoggerFactory factory) => this.loggerFactory = factory;

    /// <summary>
    /// Creates a logger whose category is the given type, using the configured logger factory.
    /// </summary>
    /// <typeparam name="T">The type whose name becomes the logger category.</typeparam>
    /// <returns>A logger, or a no-op logger if no logger factory has been configured.</returns>
    internal ILogger<T> CreateLogger<T>() => (this.loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<T>();

    /// <summary>
    /// Sends a request to the FreeAgent API through the request pipeline.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="uri">The absolute request URI. It must have the same scheme, host and port as the API base URL.</param>
    /// <param name="contentFactory">
    /// Creates the request content, or <see langword="null"/> for a request with no body. It is called
    /// once for each attempt, because content cannot be sent twice; it must return new content each time.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation, including any delay between retries.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="uri"/> is not absolute or has a different scheme, host or port than
    /// the API base URL. Nothing is sent.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success, after any retries.</exception>
    /// <exception cref="HttpRequestException">Thrown when the request fails at the transport level, after any retries.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
    /// <remarks>
    /// <para>
    /// The pipeline:
    /// <list type="number">
    /// <item><description>Initializes the client with <see cref="InitializeAndAuthorizeAsync"/> if needed.</description></item>
    /// <item><description>Refuses a URI with a different origin from the API base URL, so the access token is never sent elsewhere.</description></item>
    /// <item><description>For each attempt, builds a new request and content, and sets the bearer token from <see cref="IAuthenticationProvider.GetAccessTokenAsync"/>.</description></item>
    /// <item><description>
    /// After the first 401 in a call, sends the request once more with a fresh token. If another call has
    /// already refreshed the token since this one fetched it, that token is used; only if the token is
    /// unchanged is a refresh forced. Refreshes are serialized, so concurrent 401s cause one refresh, not one each.
    /// </description></item>
    /// <item><description>Throws <see cref="FreeAgentApiException"/> for any other status that does not indicate success.</description></item>
    /// <item><description>Retries as <see cref="RetryPolicy"/> and <see cref="RetryStrategyFactory"/> allow, waiting at least as long as any <c>Retry-After</c> header asks. If <c>Retry-After</c> asks for more than <see cref="FreeAgentRetryPolicy.MaxRetryAfter"/> (60 seconds by default), the <see cref="FreeAgentApiException"/> is thrown at once, with <see cref="FreeAgentApiException.RetryAfter"/> set.</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Retries by method: GET retries 5xx, 429, 408 and transport failures; PUT and DELETE retry 5xx and 429;
    /// POST retries only 429. A request to an action endpoint, sent with <see cref="SendActionAsync"/>,
    /// retries only 429, whatever its method. A status that is not retried, such as a 404, is thrown as a
    /// <see cref="FreeAgentApiException"/> whichever attempt receives it, including a DELETE retried after a 5xx.
    /// </para>
    /// <para>
    /// Cancellation: once <paramref name="cancellationToken"/> is cancelled, no further attempt is made.
    /// If a failure would otherwise have been retried, the exception is always an
    /// <see cref="OperationCanceledException"/>. When the client has already received the failure (it
    /// arrived before the cancellation was seen, or the token was cancelled during the wait before a
    /// retry), the failure is its <see cref="Exception.InnerException"/>. A cancellation while a request
    /// is in flight stops that request, so no failure is received and the exception may have no inner
    /// exception. A failure that would not have been retried, such as a 404, or one received after the
    /// retries are used up, is thrown as itself even if the token has been cancelled. A timeout of
    /// <see cref="HttpClient.Timeout"/> is a failure here, not a cancellation, although HttpClient reports
    /// it as a <see cref="TaskCanceledException"/>.
    /// </para>
    /// </remarks>
    internal Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, Func<HttpContent?>? contentFactory, CancellationToken cancellationToken)
        => this.SendAsync(method, uri, contentFactory, RetryMode.Default, cancellationToken);

    /// <summary>
    /// Sends a request to the FreeAgent API through the request pipeline, with the given retry mode.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="uri">The absolute request URI. It must have the same scheme, host and port as the API base URL.</param>
    /// <param name="contentFactory">
    /// Creates the request content, or <see langword="null"/> for a request with no body. It is called
    /// once for each attempt, because content cannot be sent twice; it must return new content each time.
    /// </param>
    /// <param name="retryMode">
    /// <see cref="RetryMode.NonIdempotent"/> for an action endpoint, which is then retried only after a 429.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation, including any delay between retries.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, Func<HttpContent?>? contentFactory, RetryMode retryMode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(uri);

        cancellationToken.ThrowIfCancellationRequested();

        // Check the origin before anything else, so a foreign URI causes no work at all.
        this.EnsureSameOriginAsApi(uri);
        this.ThrowIfCalledFromAuthenticationProvider();

        if (!this.IsInitialized)
        {
            await this.InitializeAndAuthorizeAsync(cancellationToken).ConfigureAwait(false);
        }

        IAuthenticationProvider authenticationProvider = this.AuthenticationProvider
            ?? throw new InvalidOperationException("AuthenticationProvider is not initialized.");
        HttpClient httpClient = this.HttpClient;

        CancellableDelayStrategy strategy = new(new RetryAfterAwareStrategy(this.RetryStrategyFactory()));
        ApiAttemptPolicy policy = new(FreeAgentRetryPolicy.ForRequest(method, retryMode, this.RetryPolicy));

        try
        {
            return await this.SendWithRetriesAsync(method, uri, contentFactory, authenticationProvider, httpClient, strategy, policy, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsFailure(ex)
            && cancellationToken.IsCancellationRequested
            && strategy.CanRetry
            && policy.CanRetry(ex))
        {
            // The failure would have been retried, and only the caller's cancellation stopped it
            // (Corvus.Retry rethrows the last failure when the token is cancelled). Report the
            // cancellation, as the caller asked for it, with the failure kept as the inner exception.
            // Without this, whether the caller saw the failure or OperationCanceledException would
            // depend on whether the token was cancelled just before or just after the retry decision.
            throw new OperationCanceledException(
                RetryCancelledMessage,
                ex,
                cancellationToken);
        }
    }

    /// <summary>
    /// Gets whether an exception is a failure of the request, as opposed to a cancellation.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>
    /// <see langword="false"/> for an <see cref="OperationCanceledException"/>, except one that reports
    /// <see cref="HttpClient.Timeout"/> elapsing: a <see cref="TaskCanceledException"/> caused by a
    /// <see cref="TimeoutException"/>. That is a failure, and one that a GET retries.
    /// </returns>
    private static bool IsFailure(Exception exception)
        => exception is not OperationCanceledException or TaskCanceledException { InnerException: TimeoutException };

    private async Task<HttpResponseMessage> SendWithRetriesAsync(
        HttpMethod method,
        Uri uri,
        Func<HttpContent?>? contentFactory,
        IAuthenticationProvider authenticationProvider,
        HttpClient httpClient,
        CancellableDelayStrategy strategy,
        ApiAttemptPolicy policy,
        CancellationToken cancellationToken)
    {
        bool haveTriedRefreshingToken = false;

        return await Retriable.RetryAsync(
            async () =>
            {
                policy.Sending = false;
                await strategy.WaitForPendingDelayAsync(cancellationToken).ConfigureAwait(false);

                string accessToken = await this.GetAccessTokenAsync(authenticationProvider, false, HeldLocks.None, cancellationToken).ConfigureAwait(false);
                policy.Sending = true;
                HttpResponseMessage response = await SendOnceAsync(httpClient, method, uri, contentFactory, accessToken, cancellationToken).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.Unauthorized && !haveTriedRefreshingToken)
                {
                    policy.Sending = false;
                    haveTriedRefreshingToken = true;
                    response.Dispose();

                    accessToken = await this.GetTokenAfterUnauthorizedAsync(authenticationProvider, accessToken, cancellationToken).ConfigureAwait(false);
                    policy.Sending = true;
                    response = await SendOnceAsync(httpClient, method, uri, contentFactory, accessToken, cancellationToken).ConfigureAwait(false);
                }

                if (!response.IsSuccessStatusCode)
                {
                    using (response)
                    {
                        // SendAsync decides whether to report this or the caller's cancellation.
                        throw await CreateApiExceptionAsync(response, method, uri, httpClient.Timeout, cancellationToken).ConfigureAwait(false);
                    }
                }

                return response;
            },
            cancellationToken,
            strategy,
            policy).ConfigureAwait(false);
    }

    // A provider or rotation callback can throw the same HTTP exceptions as the API transport.
    // Only the latter should participate in retries and retry cancellation.
    private sealed class ApiAttemptPolicy(IRetryPolicy inner) : IRetryPolicy
    {
        public bool Sending { get; set; }

        public bool CanRetry(Exception exception) => this.Sending && inner.CanRetry(exception);
    }

    /// <summary>
    /// Sends a GET request through the request pipeline.
    /// </summary>
    /// <param name="uri">The absolute request URI. It must not be an action endpoint; use <see
    /// cref="SendActionAsync"/> for those.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    internal Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken cancellationToken)
        => this.SendAsync(HttpMethod.Get, uri, contentFactory: null, RetryMode.Default, cancellationToken);

    /// <summary>
    /// Sends a POST request through the request pipeline.
    /// </summary>
    /// <param name="uri">The absolute request URI. It must not be an action endpoint; use <see
    /// cref="SendActionAsync"/> for those.</param>
    /// <param name="contentFactory">Creates new request content for each attempt, or <see langword="null"/> for no body.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    internal Task<HttpResponseMessage> PostAsync(Uri uri, Func<HttpContent?>? contentFactory, CancellationToken cancellationToken)
        => this.SendAsync(HttpMethod.Post, uri, contentFactory, RetryMode.Default, cancellationToken);

    /// <summary>
    /// Sends a PUT request through the request pipeline.
    /// </summary>
    /// <param name="uri">The absolute request URI. It must not be an action endpoint; use <see
    /// cref="SendActionAsync"/> for those.</param>
    /// <param name="contentFactory">Creates new request content for each attempt, or <see langword="null"/> for no body.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    internal Task<HttpResponseMessage> PutAsync(Uri uri, Func<HttpContent?>? contentFactory, CancellationToken cancellationToken)
        => this.SendAsync(HttpMethod.Put, uri, contentFactory, RetryMode.Default, cancellationToken);

    /// <summary>
    /// Sends a DELETE request through the request pipeline.
    /// </summary>
    /// <param name="uri">The absolute request URI. It must not be an action endpoint; use <see
    /// cref="SendActionAsync"/> for those.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    internal Task<HttpResponseMessage> DeleteAsync(Uri uri, CancellationToken cancellationToken)
        => this.SendAsync(HttpMethod.Delete, uri, contentFactory: null, RetryMode.Default, cancellationToken);

    /// <summary>
    /// Sends a POST request with a JSON body through the request pipeline.
    /// </summary>
    /// <typeparam name="TBody">The type of the body.</typeparam>
    /// <param name="uri">The absolute request URI. It must not be an action endpoint; use <see
    /// cref="SendActionJsonAsync"/> for those.</param>
    /// <param name="body">
    /// The body. It is serialized with <see cref="SharedJsonOptions.SourceGenOptions"/> once, before the first
    /// attempt, and every attempt sends those same bytes.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    internal async Task<HttpResponseMessage> PostJsonAsync<TBody>(Uri uri, TBody body, CancellationToken cancellationToken)
    {
        Func<HttpContent?> contentFactory = CreateJsonContentFactory(body);
        return await this.SendAsync(HttpMethod.Post, uri, contentFactory, RetryMode.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a PUT request with a JSON body through the request pipeline.
    /// </summary>
    /// <typeparam name="TBody">The type of the body.</typeparam>
    /// <param name="uri">The absolute request URI. It must not be an action endpoint; use <see
    /// cref="SendActionJsonAsync"/> for those.</param>
    /// <param name="body">
    /// The body. It is serialized with <see cref="SharedJsonOptions.SourceGenOptions"/> once, before the first
    /// attempt, and every attempt sends those same bytes.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendAsync(HttpMethod, Uri, Func{HttpContent?}?, CancellationToken)"/>
    internal async Task<HttpResponseMessage> PutJsonAsync<TBody>(Uri uri, TBody body, CancellationToken cancellationToken)
    {
        Func<HttpContent?> contentFactory = CreateJsonContentFactory(body);
        return await this.SendAsync(HttpMethod.Put, uri, contentFactory, RetryMode.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a request to an action endpoint through the request pipeline. It is retried only after a 429.
    /// </summary>
    /// <param name="method">The HTTP method the endpoint takes.</param>
    /// <param name="uri">
    /// The absolute URI of an action endpoint, such as <c>/transitions/...</c>, <c>mark_as_...</c>,
    /// <c>send_email</c>, <c>duplicate</c>, <c>direct_debit</c>, <c>convert_...</c> or a timeslip
    /// <c>timer</c>.
    /// </param>
    /// <param name="contentFactory">Creates new request content for each attempt, or <see langword="null"/> for no body.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <remarks>
    /// Action endpoints change state each time they are called, so after a 5xx or a transport failure the
    /// server may already have acted, whatever the HTTP method. Every request to one goes through this
    /// method or <see cref="SendActionJsonAsync"/>, and never through <see cref="GetAsync"/>,
    /// <see cref="PostAsync"/>, <see cref="PutAsync"/>, <see cref="DeleteAsync"/> or the JSON helpers,
    /// which retry by the rules for the method.
    /// </remarks>
    /// <seealso cref="RetryMode.NonIdempotent"/>
    internal Task<HttpResponseMessage> SendActionAsync(HttpMethod method, Uri uri, Func<HttpContent?>? contentFactory, CancellationToken cancellationToken)
        => this.SendAsync(method, uri, contentFactory, RetryMode.NonIdempotent, cancellationToken);

    /// <summary>
    /// Sends a request with a JSON body to an action endpoint through the request pipeline. It is
    /// retried only after a 429.
    /// </summary>
    /// <typeparam name="TBody">The type of the body.</typeparam>
    /// <param name="method">The HTTP method the endpoint takes.</param>
    /// <param name="uri">The absolute URI of an action endpoint.</param>
    /// <param name="body">The body, serialized with <see cref="SharedJsonOptions.SourceGenOptions"/> once, before the first attempt.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The successful response. The caller owns it and must dispose it.</returns>
    /// <seealso cref="SendActionAsync"/>
    internal async Task<HttpResponseMessage> SendActionJsonAsync<TBody>(HttpMethod method, Uri uri, TBody body, CancellationToken cancellationToken)
    {
        Func<HttpContent?> contentFactory = CreateJsonContentFactory(body);
        return await this.SendAsync(method, uri, contentFactory, RetryMode.NonIdempotent, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the cache generation a resource class caches under in the given cache.
    /// </summary>
    /// <typeparam name="TResource">The resource class whose cached data the generation covers.</typeparam>
    /// <param name="cache">The cache the resource class adds its entries to.</param>
    /// <returns>The generation. The same instance is returned for the same class and cache.</returns>
    /// <remarks>
    /// Every class whose data a write can change shares one generation per cache and <see cref="CacheScope"/>, so any
    /// write through any client for the account that uses the cache invalidates what all of them have cached. Only reference data, listed in
    /// <see cref="CacheGeneration.ReferenceData"/>, has a generation of its own.
    /// </remarks>
    internal CacheGeneration GetCacheGeneration<TResource>(IMemoryCache cache)
        => this.GetCacheGeneration(typeof(TResource), cache);

    /// <summary>
    /// Gets the cache generation of a resource class that caches nothing itself but whose writes change
    /// other classes' cached data, using the client's own cache.
    /// </summary>
    /// <typeparam name="TResource">The resource class.</typeparam>
    /// <returns>The generation shared by the classes whose data writes change.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the client has no memory cache.</exception>
    internal CacheGeneration GetCacheGeneration<TResource>()
        => this.GetCacheGeneration(typeof(TResource), this.memoryCache ?? throw new InvalidOperationException("The client has no memory cache."));

    /// <summary>
    /// Gets the cache generation a resource class caches under in the given cache.
    /// </summary>
    /// <param name="resource">The resource class.</param>
    /// <param name="cache">The cache the resource class adds its entries to.</param>
    /// <returns>The generation. See <see cref="CacheGeneration.For"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cache"/> is null.</exception>
    internal CacheGeneration GetCacheGeneration(Type resource, IMemoryCache cache) => CacheGeneration.For(resource, cache, this.CacheScope);

    /// <summary>
    /// Serializes a JSON body once, and returns a factory that wraps those bytes in new content for each attempt.
    /// </summary>
    /// <typeparam name="TBody">The declared type of the body, which selects the serialization contract.</typeparam>
    /// <param name="body">The body.</param>
    /// <returns>A factory that returns new content holding the same bytes each time it is called.</returns>
    /// <remarks>
    /// <para>
    /// <see cref="JsonContent"/> serializes while the request is sent, so content built per attempt would
    /// serialize the body again for each retry and 401 replay. A body that holds a one-shot
    /// <see cref="IEnumerable{T}"/> would then be sent empty on the replay, and a body that the caller changed
    /// after the call started would be sent changed. Serializing once prevents both.
    /// </para>
    /// <para>
    /// The bytes and the <c>Content-Type</c> header (<c>application/json; charset=utf-8</c>) are the same as
    /// those of <c>JsonContent.Create(body, options: SharedJsonOptions.SourceGenOptions)</c>. Unlike
    /// <see cref="JsonContent"/>, this content has a known length, so it is sent with <c>Content-Length</c>.
    /// </para>
    /// </remarks>
    private static Func<HttpContent?> CreateJsonContentFactory<TBody>(TBody body)
    {
        byte[] utf8Json = JsonSerializer.SerializeToUtf8Bytes(body, typeof(TBody), SharedJsonOptions.SourceGenOptions);

        return () =>
        {
            ByteArrayContent content = new(utf8Json);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            return content;
        };
    }

    /// <summary>
    /// Gets the token to replay a request with after it was rejected with 401.
    /// </summary>
    /// <param name="authenticationProvider">The authentication provider.</param>
    /// <param name="rejectedToken">The token the server rejected.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The token to replay with.</returns>
    /// <remarks>
    /// Without this, N concurrent calls that all get a 401 would force N refreshes. With refresh-token
    /// rotation, or a server that accepts only the newest access token, each refresh would invalidate the
    /// token another call had just obtained. Under the lock, a call first asks for the current token; if
    /// another call has already refreshed it, that token is used, and a refresh is forced only when the
    /// token is still the one that was rejected.
    /// </remarks>
    private async Task<string> GetTokenAfterUnauthorizedAsync(
        IAuthenticationProvider authenticationProvider,
        string rejectedToken,
        CancellationToken cancellationToken)
    {
        this.ThrowIfLockHeldByEnclosingProviderCall(HeldLocks.TokenRefresh);

        await this.tokenRefreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string currentToken = await this.GetAccessTokenAsync(authenticationProvider, false, HeldLocks.TokenRefresh, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(currentToken, rejectedToken, StringComparison.Ordinal))
            {
                return currentToken;
            }

            return await this.GetAccessTokenAsync(authenticationProvider, forceRefresh: true, HeldLocks.TokenRefresh, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.tokenRefreshLock.Release();
        }
    }

    /// <summary>
    /// Gets a token from the authentication provider, inside a scope that lets this client recognise a call
    /// that the provider makes back into it.
    /// </summary>
    /// <param name="authenticationProvider">The authentication provider.</param>
    /// <param name="forceRefresh">Whether to force a token refresh.</param>
    /// <param name="heldLocks">The locks this client holds while it waits for the provider.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The access token.</returns>
    private async Task<string> GetAccessTokenAsync(
        IAuthenticationProvider authenticationProvider,
        bool forceRefresh,
        HeldLocks heldLocks,
        CancellationToken cancellationToken)
    {
        // An async method restores its caller's ExecutionContext when it returns, so the scope is seen only by
        // the provider and whatever it calls. Ending the scope covers what the provider leaves behind: work
        // it started, or an ExecutionContext it captured, that runs after it has returned.
        ProviderCallScope scope = new(this.providerCallScope.Value, heldLocks);
        this.providerCallScope.Value = scope;
        try
        {
            return await authenticationProvider.GetAccessTokenAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.End();
        }
    }

    /// <summary>
    /// Throws if this client is being called from inside a token request that was itself made from inside one
    /// of this client's token requests.
    /// </summary>
    /// <remarks>
    /// One level of re-entry is allowed: a provider may call the client, for example from a refresh-token
    /// rotation callback, provided the token request that call makes returns without calling the client again.
    /// A provider that always calls the client would otherwise recurse for ever.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The call would recurse without end.</exception>
    private void ThrowIfCalledFromAuthenticationProvider()
    {
        if (ProviderCallScope.ActiveDepth(this.providerCallScope.Value) >= 2)
        {
            throw new InvalidOperationException(ProviderRecursionMessage);
        }
    }

    /// <summary>
    /// Throws if a provider call that this client is awaiting in the current async flow was made while the
    /// client held a lock that the current call now needs.
    /// </summary>
    /// <param name="lockNeeded">The lock that the current call is about to wait for.</param>
    /// <exception cref="InvalidOperationException">An enclosing provider call holds the lock.</exception>
    private void ThrowIfLockHeldByEnclosingProviderCall(HeldLocks lockNeeded)
    {
        if ((ProviderCallScope.ActiveLocks(this.providerCallScope.Value) & lockNeeded) != 0)
        {
            throw new InvalidOperationException(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                ProviderDeadlockMessage,
                lockNeeded == HeldLocks.Initialization ? "initialization" : "token-refresh"));
        }
    }

    /// <summary>
    /// Sends one attempt of a request.
    /// </summary>
    /// <param name="httpClient">The HTTP client.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="uri">The request URI.</param>
    /// <param name="contentFactory">Creates the request content, or <see langword="null"/> for no body.</param>
    /// <param name="accessToken">The bearer token.</param>
    /// <param name="cancellationToken">A token to cancel the attempt.</param>
    /// <returns>
    /// The response. If its status indicates success, its body has been read into memory; otherwise its body
    /// has not been read.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The response is returned once its headers arrive, so that an error body is never read beyond the
    /// part that <see cref="FreeAgentApiException.ResponseBody"/> keeps (see <see cref="CreateApiExceptionAsync"/>).
    /// </para>
    /// <para>
    /// The body of a successful response is read here, as <see cref="HttpCompletionOption.ResponseContentRead"/>
    /// would read it: up to <see cref="HttpClient.MaxResponseContentBufferSize"/>, and within
    /// <see cref="HttpClient.Timeout"/> counted from the start of the attempt. A timeout is reported as
    /// HttpClient reports one, a <see cref="TaskCanceledException"/> caused by a <see cref="TimeoutException"/>,
    /// and a failure to read the body as an <see cref="HttpRequestException"/>, so both are retried as before.
    /// </para>
    /// </remarks>
    private static async Task<HttpResponseMessage> SendOnceAsync(
        HttpClient httpClient,
        HttpMethod method,
        Uri uri,
        Func<HttpContent?>? contentFactory,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(method, uri);
        request.Content = contentFactory?.Invoke();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        TimeSpan timeout = httpClient.Timeout;
        using CancellationTokenSource timeoutSource = CreateTimeoutSource(timeout, cancellationToken);
        HttpResponseMessage? response = null;
        bool returned = false;
        try
        {
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                await response.Content.LoadIntoBufferAsync(httpClient.MaxResponseContentBufferSize, timeoutSource.Token).ConfigureAwait(false);
            }

            returned = true;
            return response;
        }
        catch (OperationCanceledException ex) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw CreateTimeoutException(timeout, ex);
        }
        finally
        {
            if (!returned)
            {
                response?.Dispose();
            }
        }
    }

    /// <summary>
    /// Creates the exception for a response whose status does not indicate success, reading no more of its
    /// body than the exception keeps.
    /// </summary>
    /// <param name="response">The response, whose body has not been read.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="uri">The request URI.</param>
    /// <param name="timeout">How long reading the body may take: the client's <see cref="HttpClient.Timeout"/>.</param>
    /// <param name="cancellationToken">A token to stop reading the body.</param>
    /// <returns>The exception. It always has the status code.</returns>
    /// <remarks>
    /// If the body cannot be read within <paramref name="timeout"/>, the read fails, or
    /// <paramref name="cancellationToken"/> is cancelled, the exception has no body. The caller then decides
    /// whether to report it or the cancellation.
    /// </remarks>
    private static async Task<FreeAgentApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        HttpMethod method,
        Uri uri,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeoutSource = CreateTimeoutSource(timeout, cancellationToken);
        try
        {
            return await FreeAgentApiException.CreateAsync(response, method, uri, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or System.IO.IOException)
        {
            return FreeAgentApiException.Create(response, method, uri, body: null);
        }
    }

    private static CancellationTokenSource CreateTimeoutSource(TimeSpan timeout, CancellationToken cancellationToken)
    {
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout != Timeout.InfiniteTimeSpan)
        {
            source.CancelAfter(timeout);
        }

        return source;
    }

    private static TaskCanceledException CreateTimeoutException(TimeSpan timeout, Exception innerException)
    {
        string message = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "The request was canceled due to the configured HttpClient.Timeout of {0} seconds elapsing.",
            timeout.TotalSeconds);

        return new TaskCanceledException(message, new TimeoutException(innerException.Message, innerException));
    }

    private void EnsureSameOriginAsApi(Uri uri)
    {
        const UriComponents Origin = UriComponents.Scheme | UriComponents.Host | UriComponents.StrongPort;

        if (!uri.IsAbsoluteUri)
        {
            throw new InvalidOperationException("Refusing to send a request to a relative URI; FreeAgent API requests need an absolute URI.");
        }

        if (Uri.Compare(uri, this.ApiBaseUrl, Origin, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            // Name only the origins: the path and query string can hold caller data.
            throw new InvalidOperationException(
                $"Refusing to send a request to {uri.GetComponents(Origin, UriFormat.Unescaped)}, which is not the FreeAgent API at {this.ApiBaseUrl.GetComponents(Origin, UriFormat.Unescaped)}.");
        }
    }

    /// <summary>
    /// Executes an HTTP GET request and automatically follows pagination links to retrieve all results as an asynchronous stream.
    /// </summary>
    /// <typeparam name="T">The type of the response content.</typeparam>
    /// <param name="uri">The initial URI to request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An asynchronous stream of response objects from the current page and all subsequent pages.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success, after any retries.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails after retries.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the response cannot be deserialized; when a <c>Link: next</c> header points to a
    /// different scheme, host or port than the API base URL; when a next link points to a page already
    /// requested for this list, whatever its fragment; or when the list would need more than
    /// <see cref="MaximumPageCount"/> pages.
    /// </exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
    /// <remarks>
    /// <para>
    /// Each page is requested through the same pipeline as every other request: authorization, a single
    /// token refresh after a 401, retries of transient failures, and <see cref="FreeAgentApiException"/>
    /// on failure. A next-page link is followed only if it has the same scheme, host and port as the
    /// API base URL, so the access token is never sent anywhere else. A relative next link is resolved
    /// against the URI of the page it came from.
    /// </para>
    /// <para>
    /// The first request asks for <see cref="MaximumPerPage"/> items per page by adding
    /// <c>per_page=100</c> to the query string of <paramref name="uri"/>, unless that query string already
    /// has a <c>per_page</c> parameter, which is then sent unchanged. FreeAgent's next links keep the
    /// <c>per_page</c> value of the request, and are followed exactly as FreeAgent sends them. Without
    /// <c>per_page</c>, FreeAgent returns 25 items per page, so a long list would need four times as many
    /// requests and could reach FreeAgent's rate limit.
    /// </para>
    /// <para>
    /// The pages already yielded stay yielded when a later page throws.
    /// </para>
    /// <para>
    /// Changed in 2.1.0: the first request now sends <c>per_page=100</c> when <paramref name="uri"/> has no
    /// <c>per_page</c> parameter. Before, it was sent as given, and FreeAgent returned 25 items per page.
    /// </para>
    /// </remarks>
    public async IAsyncEnumerable<T> ExecuteRequestAndFollowLinksAsyncEnumerable<T>(Uri uri, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);

        Uri? currentUri = HasQueryParameter(uri, PerPageParameter)
            ? uri
            : WithQueryParameters(uri, (PerPageParameter, MaximumPerPage));
        // Both the URI as given and as sent count as requested, so a next link back to either is a loop.
        HashSet<string> requested = new(StringComparer.Ordinal) { PageKey(uri), PageKey(currentUri) };
        int pageCount = 0;

        while (currentUri != null)
        {
            pageCount++;

            T content;
            Uri? nextUri;

            using (HttpResponseMessage response = await this.GetAsync(currentUri, cancellationToken).ConfigureAwait(false))
            {
                string jsonContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                content = JsonSerializer.Deserialize<T>(jsonContent, SharedJsonOptions.Instance) ?? throw new InvalidOperationException("Failed to deserialize response content.");

                IEnumerable<Link> links = ExtractLinksFromHeader(response.Headers, currentUri);
                Link? nextPage = links.FirstOrDefault(x => string.Equals(x.Rel, "next", StringComparison.OrdinalIgnoreCase));
                nextUri = nextPage?.Uri;
            }

            yield return content;

            if (nextUri is not null)
            {
                // Name neither URI: the path and query string can hold caller data.
                if (!requested.Add(PageKey(nextUri)))
                {
                    throw new InvalidOperationException(
                        $"The FreeAgent API's next-page link after page {pageCount} points to a page already requested for this list, so following it would never end.");
                }

                if (pageCount >= MaximumPageCount)
                {
                    throw new InvalidOperationException(
                        $"The FreeAgent API returned a next-page link after {MaximumPageCount} pages, the most the client requests for one list.");
                }
            }

            currentUri = nextUri;
        }
    }

    /// <summary>
    /// Gets the key that identifies the page a URI requests: the URI without its fragment, which is never sent.
    /// </summary>
    /// <param name="uri">An absolute URI.</param>
    /// <returns>The key.</returns>
    private static string PageKey(Uri uri) => uri.GetLeftPart(UriPartial.Query);

    /// <summary>
    /// Executes an HTTP GET request and automatically follows pagination links to retrieve all results.
    /// </summary>
    /// <typeparam name="T">The type of the response content.</typeparam>
    /// <param name="uri">The initial URI to request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains a list of all response objects from the current page and all subsequent pages.</returns>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success, after any retries.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails after retries.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the response cannot be deserialized; when a <c>Link: next</c> header points to a
    /// different scheme, host or port than the API base URL; when a next link points to a page already
    /// requested for this list, whatever its fragment; or when the list would need more than
    /// <see cref="MaximumPageCount"/> pages.
    /// </exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
    /// <remarks>
    /// <para>
    /// This method handles FreeAgent's pagination by:
    /// <list type="number">
    /// <item><description>Making the initial request to the provided URI, with <c>per_page=100</c> added unless it already has a <c>per_page</c> parameter</description></item>
    /// <item><description>Parsing the Link header to find the "next" page URI</description></item>
    /// <item><description>Recursively fetching all subsequent pages</description></item>
    /// <item><description>Combining all results into a single list</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// The method automatically handles OAuth2 token refresh if a 401 Unauthorized response
    /// is received. It uses exponential backoff retry logic with the Corvus.Retry library
    /// to handle transient failures.
    /// </para>
    /// </remarks>
    /// <seealso cref="ExtractLinksFromHeader(HttpResponseHeaders, Uri?)"/>
    public async Task<List<T>> ExecuteRequestAndFollowLinksAsync<T>(Uri uri, CancellationToken cancellationToken = default)
    {
        List<T> results = [];
        await foreach (T item in this.ExecuteRequestAndFollowLinksAsyncEnumerable<T>(uri, cancellationToken).ConfigureAwait(false))
        {
            results.Add(item);
        }
        return results;
    }

    /// <summary>
    /// Requests a list and yields its items one at a time, requesting each page only when the caller asks for an item on it.
    /// </summary>
    /// <typeparam name="TRoot">The type of the response body, such as <c>ExpensesRoot</c>.</typeparam>
    /// <typeparam name="T">The type of the items in the list.</typeparam>
    /// <param name="uri">The absolute URI of the list, with any filter parameters in its query string.</param>
    /// <param name="selectItems">
    /// Gets the items from the response body, such as <c>root =&gt; root.Expenses</c>. If it returns
    /// <see langword="null"/>, the page has no items.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the enumeration.</param>
    /// <returns>An asynchronous stream of the items on every page.</returns>
    /// <remarks>
    /// The pages come from <see cref="ExecuteRequestAndFollowLinksAsyncEnumerable{T}"/>, which describes how
    /// they are requested and what is thrown.
    /// </remarks>
    internal async IAsyncEnumerable<T> ExecuteListRequestAsyncEnumerable<TRoot, T>(
        Uri uri,
        Func<TRoot, IEnumerable<T>?> selectItems,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (TRoot page in this.ExecuteRequestAndFollowLinksAsyncEnumerable<TRoot>(uri, cancellationToken).ConfigureAwait(false))
        {
            foreach (T item in selectItems(page) ?? [])
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// Executes one HTTP GET request for a single page of a list, without following pagination links.
    /// </summary>
    /// <typeparam name="TRoot">The type of the response body, such as <c>ExpensesRoot</c>.</typeparam>
    /// <typeparam name="T">The type of the items in the list.</typeparam>
    /// <param name="uri">
    /// The absolute URI of the list, with any filter parameters in its query string. Any <c>page</c> or
    /// <c>per_page</c> parameter it has is replaced.
    /// </param>
    /// <param name="page">The one-based number of the page to get.</param>
    /// <param name="perPage">The number of items per page, from 1 to <see cref="MaximumPerPage"/>.</param>
    /// <param name="selectItems">
    /// Gets the items from the response body, such as <c>root =&gt; root.Expenses</c>. If it returns
    /// <see langword="null"/>, the page has no items.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The page: its items, the page number and page size requested, the total number of items in the list
    /// if the response says, and whether a later page exists.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> or <paramref name="selectItems"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="page"/> is less than 1, or <paramref name="perPage"/> is less than 1 or more than
    /// <see cref="MaximumPerPage"/>.
    /// </exception>
    /// <exception cref="FreeAgentApiException">Thrown when the API returns a status code that does not indicate success, after any retries.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails after retries.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the response cannot be deserialized, or when <paramref name="uri"/> is relative or has a
    /// different scheme, host or port than the API base URL.
    /// </exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
    /// <remarks>
    /// <para>
    /// The request sets the <c>page</c> and <c>per_page</c> query parameters, replacing any that
    /// <paramref name="uri"/> has, and goes through the same pipeline as every other request:
    /// authorization, a single token refresh after a 401, retries of transient failures, and
    /// <see cref="FreeAgentApiException"/> on failure. Exactly one page is requested: a <c>rel="next"</c>
    /// link in the response only sets <see cref="FreeAgentPage{T}.HasNextPage"/>, and is never followed.
    /// </para>
    /// <para>
    /// <see cref="FreeAgentPage{T}.TotalCount"/> comes from the response's <c>X-Total-Count</c> header, and is
    /// <see langword="null"/> when the header is missing or is not a non-negative whole number.
    /// </para>
    /// <para>
    /// Use this method to read a long list a page at a time, for example to show it to a user, or to stay
    /// within FreeAgent's limit of 120 requests a minute, instead of reading every page at once with
    /// <see cref="ExecuteRequestAndFollowLinksAsync{T}"/>.
    /// </para>
    /// </remarks>
    public async Task<FreeAgentPage<T>> ExecutePageRequestAsync<TRoot, T>(
        Uri uri,
        int page,
        int perPage,
        Func<TRoot, IEnumerable<T>?> selectItems,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perPage, MaximumPerPage);
        ArgumentNullException.ThrowIfNull(selectItems);

        Uri pageUri = WithQueryParameters(uri, (PageParameter, page), (PerPageParameter, perPage));

        using HttpResponseMessage response = await this.GetAsync(pageUri, cancellationToken).ConfigureAwait(false);

        string jsonContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        TRoot root = JsonSerializer.Deserialize<TRoot>(jsonContent, SharedJsonOptions.Instance) ?? throw new InvalidOperationException("Failed to deserialize response content.");

        List<T> items = [.. selectItems(root) ?? []];
        bool hasNextPage = ExtractLinksFromHeader(response.Headers, pageUri)
            .Any(link => string.Equals(link.Rel, "next", StringComparison.OrdinalIgnoreCase));

        return new FreeAgentPage<T>(items.AsReadOnly(), page, perPage, ReadTotalCount(response), hasNextPage);
    }

    /// <summary>
    /// Reads the <c>X-Total-Count</c> header of a response.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <returns>The header's value, or <see langword="null"/> if it is missing or not a non-negative whole number.</returns>
    private static int? ReadTotalCount(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues(TotalCountHeader, out IEnumerable<string>? values)
            && values.FirstOrDefault() is string value
            && int.TryParse(value.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int totalCount))
        {
            return totalCount;
        }

        return null;
    }

    /// <summary>
    /// Gets whether a URI's query string has a parameter with the given name.
    /// </summary>
    /// <param name="uri">An absolute URI.</param>
    /// <param name="name">The parameter name, compared ordinally.</param>
    /// <returns><see langword="true"/> if the query string has the parameter, with or without a value.</returns>
    private static bool HasQueryParameter(Uri uri, string name) =>
        QueryParameters(uri).Any(parameter => IsParameter(parameter, name));

    /// <summary>
    /// Gets a URI whose query string has the given parameters, each replacing every parameter of the same
    /// name that the URI has. The other parameters, their order, and the fragment are kept; the new
    /// parameters are added at the end in the order given.
    /// </summary>
    /// <param name="uri">An absolute URI.</param>
    /// <param name="parameters">The parameters to set.</param>
    /// <returns>The new URI.</returns>
    private static Uri WithQueryParameters(Uri uri, params (string Name, int Value)[] parameters)
    {
        IEnumerable<string> kept = QueryParameters(uri)
            .Where(parameter => !parameters.Any(p => IsParameter(parameter, p.Name)));
        IEnumerable<string> added = parameters
            .Select(p => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.Name}={p.Value}"));

        return new Uri(uri.GetLeftPart(UriPartial.Path) + "?" + string.Join("&", kept.Concat(added)) + uri.Fragment);
    }

    private static IEnumerable<string> QueryParameters(Uri uri) =>
        uri.GetComponents(UriComponents.Query, UriFormat.UriEscaped).Split('&', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsParameter(string parameter, string name)
    {
        int equals = parameter.IndexOf('=', StringComparison.Ordinal);
        ReadOnlySpan<char> parameterName = equals < 0 ? parameter : parameter.AsSpan(0, equals);
        return parameterName.Equals(name, StringComparison.Ordinal);
    }

    /// <summary>
    /// Extracts pagination link information from HTTP Link headers.
    /// </summary>
    /// <param name="headers">The HTTP response headers containing Link header information.</param>
    /// <returns>A collection of <see cref="Link"/> objects representing pagination relationships.</returns>
    /// <remarks>
    /// <para>
    /// The same as <see cref="ExtractLinksFromHeader(HttpResponseHeaders, Uri?)"/> with no base URI, so a
    /// relative link is left out.
    /// </para>
    /// <para>
    /// Changed in 2.0.0. Before, this method read only the first <c>Link</c> header, split it at every comma
    /// and semicolon, returned a multi-value <c>rel</c> such as <c>rel="next last"</c> as one relation type,
    /// and threw <see cref="UriFormatException"/> for a relative or malformed link. It now reads every
    /// <c>Link</c> header, returns a link for each relation type in a multi-value <c>rel</c>, and leaves out a
    /// link that is relative, that cannot be read, or that is not an <c>http</c> or <c>https</c> URI, instead
    /// of throwing.
    /// </para>
    /// </remarks>
    public static IEnumerable<Link> ExtractLinksFromHeader(HttpResponseHeaders headers) => ExtractLinksFromHeader(headers, null);

    /// <summary>
    /// Extracts pagination link information from HTTP Link headers.
    /// </summary>
    /// <param name="headers">The HTTP response headers containing Link header information.</param>
    /// <param name="baseUri">
    /// The URI of the request the response answers, against which a relative link is resolved. If it is
    /// <see langword="null"/>, a relative link is left out.
    /// </param>
    /// <returns>
    /// A collection of <see cref="Link"/> objects representing pagination relationships, one for each
    /// relation type of each link.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The FreeAgent API uses Link headers (RFC 8288) to communicate pagination information.
    /// A typical Link header looks like:
    /// <code>
    /// Link: &lt;https://api.freeagent.com/v2/contacts?page=2&gt;; rel='next',
    ///       &lt;https://api.freeagent.com/v2/contacts?page=5&gt;; rel='last'
    /// </code>
    /// </para>
    /// <para>
    /// Every <c>Link</c> header is read, and each may hold several links separated by commas. A comma inside
    /// <c>&lt;...&gt;</c> or inside a quoted parameter value is part of that URI or value. The <c>rel</c>
    /// parameter may come after other parameters, may be quoted with <c>"</c> or <c>'</c> or not quoted, and
    /// may hold several relation types separated by spaces, such as <c>rel="next last"</c>; a link is
    /// returned for each. A link without a <c>rel</c>, whose URI cannot be read, or whose URI is absolute but
    /// not <c>http</c> or <c>https</c>, is left out.
    /// </para>
    /// <para>
    /// A link with an <c>anchor</c> parameter describes the resource that the anchor names, not the requested
    /// page. It is left out unless the anchor is empty or resolves against <paramref name="baseUri"/> to the
    /// requested page, ignoring any fragment. With no <paramref name="baseUri"/>, a link with a non-empty
    /// anchor is left out.
    /// </para>
    /// <para>
    /// This method does not check where a link points. The request pipeline refuses to send a request to
    /// any origin other than the API's.
    /// </para>
    /// <para>
    /// Common relationship types include:
    /// <list type="bullet">
    /// <item><description>next - The next page in the result set</description></item>
    /// <item><description>prev - The previous page in the result set</description></item>
    /// <item><description>first - The first page in the result set</description></item>
    /// <item><description>last - The last page in the result set</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    public static IEnumerable<Link> ExtractLinksFromHeader(HttpResponseHeaders headers, Uri? baseUri)
    {
        ArgumentNullException.ThrowIfNull(headers);

        List<Link> result = [];

        if (!headers.TryGetValues("Link", out IEnumerable<string>? values))
        {
            return result;
        }

        foreach (string value in values)
        {
            foreach ((string target, string? rel, string? anchor) in LinkHeaderParser.Parse(value))
            {
                if (rel is null || !IsAboutTheRequestedPage(anchor, baseUri) || !TryResolve(target, baseUri, out Uri? linkUri))
                {
                    continue;
                }

                foreach (string relationType in rel.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
                {
                    result.Add(new Link { Rel = relationType, Uri = linkUri });
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Gets whether a link describes the page that was requested, judged by its <c>anchor</c> parameter.
    /// </summary>
    /// <param name="anchor">The link's <c>anchor</c> parameter, or <see langword="null"/> if it has none.</param>
    /// <param name="baseUri">The URI of the request the response answers, or <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> if the link has no anchor, an empty one, or one that resolves against
    /// <paramref name="baseUri"/> to the same page, ignoring any fragment; otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// A link's context is the requested page unless its <c>anchor</c> names another. RFC 8288 requires a
    /// link whose anchor cannot be applied to be ignored as a whole, so a <c>next</c> link about another list,
    /// or another page of this one, is never followed as the next page of this one.
    /// </remarks>
    private static bool IsAboutTheRequestedPage(string? anchor, Uri? baseUri)
    {
        if (string.IsNullOrEmpty(anchor))
        {
            return true;
        }

        return baseUri is { IsAbsoluteUri: true }
            && Uri.TryCreate(baseUri, anchor, out Uri? context)
            && string.Equals(PageKey(context), PageKey(baseUri), StringComparison.Ordinal);
    }

    private static bool TryResolve(string target, Uri? baseUri, [NotNullWhen(true)] out Uri? uri)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out uri) && uri.Scheme is "http" or "https")
        {
            return true;
        }

        if (baseUri is { IsAbsoluteUri: true } && Uri.TryCreate(target, UriKind.Relative, out _))
        {
            return Uri.TryCreate(baseUri, target, out uri);
        }

        uri = null;
        return false;
    }

    /// <summary>
    /// Wraps a retry strategy so that the delay before a retry can be cancelled.
    /// </summary>
    /// <remarks>
    /// Corvus.Retry waits between tries with a <see cref="Task.Delay(TimeSpan)"/> that takes no
    /// cancellation token, so a cancelled request could otherwise sit out a long back-off or
    /// <c>Retry-After</c> delay. This wrapper tells Corvus.Retry not to wait at all, and keeps the
    /// delay for the next attempt to wait out with the request's cancellation token.
    /// </remarks>
    private sealed class CancellableDelayStrategy(IRetryStrategy inner) : IRetryStrategy
    {
        private TimeSpan pendingDelay = TimeSpan.Zero;
        private Exception? lastFailure;

        public event EventHandler<RetryEventArgs> Retrying
        {
            add => inner.Retrying += value;
            remove => inner.Retrying -= value;
        }

        public AggregateException Exception => inner.Exception;

        public bool CanRetry => inner.CanRetry;

        public TimeSpan PrepareToRetry(Exception lastException)
        {
            // Keep the failure that led to the retry, so a cancellation during the wait can report it.
            // Corvus.Retry also calls this with the cancellation itself; that is not a failure to keep.
            if (IsFailure(lastException))
            {
                this.lastFailure = lastException;
            }

            this.pendingDelay = inner.PrepareToRetry(lastException);
            return TimeSpan.Zero;
        }

        public void OnRetrying(RetryEventArgs eventArgs) => inner.OnRetrying(new RetryEventArgs(eventArgs.LastException, this.pendingDelay));

        public async Task WaitForPendingDelayAsync(CancellationToken cancellationToken)
        {
            TimeSpan delay = this.pendingDelay;
            this.pendingDelay = TimeSpan.Zero;

            try
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (this.lastFailure is not null && cancellationToken.IsCancellationRequested)
            {
                // Cancelled while waiting to retry: report the failure that the retry was for.
                throw new OperationCanceledException(RetryCancelledMessage, this.lastFailure, cancellationToken);
            }
        }
    }

    /// <summary>
    /// The locks that this client can hold while it waits for its authentication provider.
    /// </summary>
    [Flags]
    private enum HeldLocks
    {
        None = 0,
        Initialization = 1,
        TokenRefresh = 2,
    }

    /// <summary>
    /// One call to the authentication provider that this client is awaiting.
    /// </summary>
    /// <param name="outer">The provider call inside which this one was made, if any.</param>
    /// <param name="heldLocks">The locks the client holds while it waits for this call.</param>
    private sealed class ProviderCallScope(ProviderCallScope? outer, HeldLocks heldLocks)
    {
        private readonly ProviderCallScope? outer = outer;
        private readonly HeldLocks heldLocks = heldLocks;
        private volatile bool active = true;

        /// <summary>
        /// Gets the number of provider calls in the chain that have not yet returned.
        /// </summary>
        /// <param name="scope">The innermost scope, or <see langword="null"/>.</param>
        /// <returns>The number of active scopes.</returns>
        public static int ActiveDepth(ProviderCallScope? scope)
        {
            int depth = 0;
            for (; scope is not null; scope = scope.outer)
            {
                if (scope.active)
                {
                    depth++;
                }
            }

            return depth;
        }

        /// <summary>
        /// Gets the locks held for provider calls in the chain that have not yet returned.
        /// </summary>
        /// <param name="scope">The innermost scope, or <see langword="null"/>.</param>
        /// <returns>The locks held.</returns>
        public static HeldLocks ActiveLocks(ProviderCallScope? scope)
        {
            HeldLocks locks = HeldLocks.None;
            for (; scope is not null; scope = scope.outer)
            {
                if (scope.active)
                {
                    locks |= scope.heldLocks;
                }
            }

            return locks;
        }

        /// <summary>
        /// Marks the provider call as returned.
        /// </summary>
        public void End() => this.active = false;
    }
}
