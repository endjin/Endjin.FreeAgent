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
/// Transport failures (an <see cref="HttpRequestException"/> with no status code, or a
/// <see cref="TaskCanceledException"/> caused by a <see cref="TimeoutException"/>) are retryable.
/// They carry no request method, so <see cref="ForMethod"/> restricts them to GET and HEAD.
/// </para>
/// <para>
/// Every other exception, including any 4xx response other than 408 and 429, is not retried.
/// </para>
/// </remarks>
internal sealed class FreeAgentRetryPolicy : IRetryPolicy
{
    /// <inheritdoc/>
    public bool CanRetry(Exception exception)
    {
        return exception switch
        {
            FreeAgentApiException apiException => IsRetryableStatus(apiException.Method, apiException.StatusCode),
            HttpRequestException { StatusCode: null } => true,
            TaskCanceledException { InnerException: TimeoutException } => true,
            _ => false,
        };
    }

    /// <summary>
    /// Gets the policy to use for a request with the given method.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="policy">The configured policy.</param>
    /// <returns>
    /// <paramref name="policy"/> itself for GET and HEAD. For any other method, a policy that refuses
    /// anything other than a <see cref="FreeAgentApiException"/> and otherwise defers to
    /// <paramref name="policy"/>, so a write is never retried after a transport failure, when it is
    /// not known whether the server acted on it.
    /// </returns>
    internal static IRetryPolicy ForMethod(HttpMethod method, IRetryPolicy policy)
    {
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
}
