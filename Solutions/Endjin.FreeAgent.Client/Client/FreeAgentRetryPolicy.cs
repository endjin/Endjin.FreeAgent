// <copyright file="FreeAgentRetryPolicy.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;

using Corvus.Retry.Policies;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Decides which failed FreeAgent API requests may be retried.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="FreeAgentApiException"/> is retried by the method of its request:
/// <list type="bullet">
/// <item><description>GET and HEAD: 5xx, 429 and 408.</description></item>
/// <item><description>PUT and DELETE: 5xx and 429.</description></item>
/// <item><description>POST, and any other method: 429 only, because a POST that failed with 5xx may still have created something.</description></item>
/// </list>
/// </para>
/// <para>
/// Action endpoints, such as <c>/transitions/...</c>, <c>mark_as_...</c>, <c>send_email</c> and
/// <c>convert_...</c>, change state and are not idempotent, whatever their HTTP method. Their call sites
/// pass <see cref="RetryMode.NonIdempotent"/>, and <see cref="ForRequest"/> then retries them only
/// after a 429, as for POST.
/// </para>
/// <para>
/// A DELETE retried after a 5xx that then gets a 404 succeeds: the earlier attempt probably deleted
/// the resource before the 5xx was returned. A 404 on the first attempt is still an error.
/// </para>
/// <para>
/// Transport failures (an <see cref="HttpRequestException"/> with no status code, or a
/// <see cref="TaskCanceledException"/> caused by a <see cref="TimeoutException"/>) are retryable.
/// They carry no request method, so <see cref="ForRequest"/> restricts them to GET and HEAD requests
/// that are not to action endpoints.
/// </para>
/// <para>
/// A response whose <c>Retry-After</c> header asks for longer than <see cref="MaxRetryAfter"/>
/// (60 seconds by default) is not retried, whatever its status: the <see cref="FreeAgentApiException"/>
/// is thrown at once, with <see cref="FreeAgentApiException.RetryAfter"/> set, so the caller decides
/// when to try again instead of the call waiting, perhaps for an hour.
/// </para>
/// <para>
/// Every other exception, including any 4xx response other than 408 and 429, is not retried.
/// </para>
/// </remarks>
internal sealed class FreeAgentRetryPolicy : IRetryPolicy
{
    /// <summary>
    /// The default for <see cref="MaxRetryAfter"/>: 60 seconds.
    /// </summary>
    internal static readonly TimeSpan DefaultMaxRetryAfter = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets or sets the longest <c>Retry-After</c> delay the client waits out before retrying.
    /// </summary>
    /// <value>Defaults to <see cref="DefaultMaxRetryAfter"/>. A longer <c>Retry-After</c> is not retried.</value>
    internal TimeSpan MaxRetryAfter { get; set; } = DefaultMaxRetryAfter;

    /// <inheritdoc/>
    public bool CanRetry(Exception exception)
    {
        return exception switch
        {
            FreeAgentApiException { RetryAfter: TimeSpan retryAfter } when retryAfter > this.MaxRetryAfter => false,
            FreeAgentApiException apiException => IsRetryableStatus(apiException.Method, apiException.StatusCode),
            HttpRequestException { StatusCode: null } => true,
            TaskCanceledException { InnerException: TimeoutException } => true,
            _ => false,
        };
    }

    /// <summary>
    /// Gets the policy to use for a request with the given method and retry mode.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="retryMode">Whether the request is to an action endpoint that is not idempotent.</param>
    /// <param name="policy">The configured policy.</param>
    /// <returns>
    /// <list type="bullet">
    /// <item><description>
    /// For <see cref="RetryMode.NonIdempotent"/>, whatever the method: a policy that refuses anything
    /// other than a 429 <see cref="FreeAgentApiException"/> and otherwise defers to <paramref name="policy"/>.
    /// A 429 means the server did not process the request; after anything else it may have.
    /// </description></item>
    /// <item><description><paramref name="policy"/> itself for GET and HEAD.</description></item>
    /// <item><description>
    /// For any other method, a policy that refuses anything other than a <see cref="FreeAgentApiException"/>
    /// and otherwise defers to <paramref name="policy"/>, so a write is never retried after a transport
    /// failure, when it is not known whether the server acted on it.
    /// </description></item>
    /// </list>
    /// </returns>
    internal static IRetryPolicy ForRequest(HttpMethod method, RetryMode retryMode, IRetryPolicy policy)
    {
        if (retryMode == RetryMode.NonIdempotent)
        {
            return new NonIdempotentRequestPolicy(policy);
        }

        return IsReadMethod(method) ? policy : new WriteRequestPolicy(policy);
    }

    private static bool IsRetryableStatus(HttpMethod method, HttpStatusCode? statusCode)
    {
        if (statusCode is not HttpStatusCode status)
        {
            return false;
        }

        int code = (int)status;
        bool isServerError = code is >= 500 and <= 599;

        if (status == HttpStatusCode.TooManyRequests)
        {
            return true;
        }

        if (IsReadMethod(method))
        {
            return isServerError || status == HttpStatusCode.RequestTimeout;
        }

        if (method == HttpMethod.Put || method == HttpMethod.Delete)
        {
            return isServerError;
        }

        return false;
    }

    private static bool IsReadMethod(HttpMethod method) => method == HttpMethod.Get || method == HttpMethod.Head;

    private sealed class WriteRequestPolicy(IRetryPolicy inner) : IRetryPolicy
    {
        public bool CanRetry(Exception exception) => exception is FreeAgentApiException && inner.CanRetry(exception);
    }

    private sealed class NonIdempotentRequestPolicy(IRetryPolicy inner) : IRetryPolicy
    {
        public bool CanRetry(Exception exception) =>
            exception is FreeAgentApiException { StatusCode: HttpStatusCode.TooManyRequests } && inner.CanRetry(exception);
    }
}
