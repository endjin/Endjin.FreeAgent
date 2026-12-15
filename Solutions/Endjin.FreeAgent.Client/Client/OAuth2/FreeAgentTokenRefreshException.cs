// <copyright file="FreeAgentTokenRefreshException.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;

namespace Endjin.FreeAgent.Client.OAuth2;

/// <summary>
/// The exception that is thrown when a request to the token endpoint to refresh an access token fails.
/// </summary>
/// <remarks>
/// <para>
/// Use <see cref="IsRefreshTokenRejected"/> to tell a refresh token that the authorization server rejected,
/// which only a new login can replace, from a failure that may succeed if the refresh is tried again, such as
/// a network error or a server error.
/// </para>
/// <para>
/// The message and properties of this exception never contain an access token or a refresh token.
/// </para>
/// </remarks>
public class FreeAgentTokenRefreshException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FreeAgentTokenRefreshException"/> class.
    /// </summary>
    public FreeAgentTokenRefreshException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FreeAgentTokenRefreshException"/> class with a message.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    public FreeAgentTokenRefreshException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FreeAgentTokenRefreshException"/> class with a message and
    /// the exception that caused it.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    /// <param name="innerException">The exception that caused this failure, or <see langword="null"/>.</param>
    public FreeAgentTokenRefreshException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FreeAgentTokenRefreshException"/> class with the details of
    /// the failed refresh.
    /// </summary>
    /// <param name="message">The message that describes the failure. It must not contain a token.</param>
    /// <param name="error">The error code that the token endpoint returned, or a description of the failure.</param>
    /// <param name="errorDescription">The error description that the token endpoint returned, if any.</param>
    /// <param name="statusCode">
    /// The HTTP status code of the token endpoint's response, or <see langword="null"/> if no response was received.
    /// </param>
    /// <param name="innerException">The exception that caused this failure, or <see langword="null"/>.</param>
    public FreeAgentTokenRefreshException(
        string? message,
        string? error,
        string? errorDescription,
        HttpStatusCode? statusCode,
        Exception? innerException = null)
        : base(message, innerException)
    {
        this.Error = error;
        this.ErrorDescription = errorDescription;
        this.StatusCode = statusCode;
    }

    /// <summary>
    /// Gets the OAuth error code that the token endpoint returned, such as <c>invalid_grant</c>, or, when the
    /// response has no OAuth error code, the HTTP reason phrase or a description of the failure.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Gets the error description that the token endpoint returned, if any.
    /// </summary>
    public string? ErrorDescription { get; }

    /// <summary>
    /// Gets the HTTP status code of the token endpoint's response, or <see langword="null"/> if no usable response
    /// was received: for example because of a network error, a timeout, or a 400 response whose body is not JSON.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Gets a value indicating whether the token endpoint rejected the refresh token.
    /// </summary>
    /// <value>
    /// <para>
    /// <see langword="true"/> when the token endpoint answered with a 4xx status code other than
    /// 408 (Request Timeout) or 429 (Too Many Requests), and the OAuth error code does not show that the client
    /// itself is misconfigured; otherwise <see langword="false"/>. When this is <see langword="true"/>, sending the
    /// same refresh token again will not succeed, and a new login is needed.
    /// </para>
    /// <para>
    /// The error codes <c>invalid_client</c>, <c>unauthorized_client</c> and <c>unsupported_grant_type</c> mean
    /// that the client ID, the client secret or the client's permissions are wrong. A new login would fail in the
    /// same way, so for these codes this property is <see langword="false"/>, whatever the status code.
    /// </para>
    /// <para>
    /// A response whose body is not JSON, such as an HTML error page from a proxy, has no OAuth error code, so
    /// only its status code counts. The one exception is a 400 response whose body is not JSON: it cannot be read
    /// as an OAuth response at all, so it has no <see cref="StatusCode"/> and this property is
    /// <see langword="false"/> for it. Any other 4xx HTML page, such as a 403, counts as a rejection.
    /// </para>
    /// </value>
    public bool IsRefreshTokenRejected =>
        !IsClientConfigurationError(this.Error)
        && this.StatusCode is HttpStatusCode statusCode
        && (int)statusCode >= 400
        && (int)statusCode < 500
        && statusCode != HttpStatusCode.RequestTimeout
        && statusCode != HttpStatusCode.TooManyRequests;

    private static bool IsClientConfigurationError(string? error)
    {
        return string.Equals(error, "invalid_client", StringComparison.Ordinal)
            || string.Equals(error, "unauthorized_client", StringComparison.Ordinal)
            || string.Equals(error, "unsupported_grant_type", StringComparison.Ordinal);
    }
}
