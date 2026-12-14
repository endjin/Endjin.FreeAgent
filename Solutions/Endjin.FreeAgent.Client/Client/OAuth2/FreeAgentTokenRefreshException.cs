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
    /// Gets the error code that the token endpoint returned, such as <c>invalid_grant</c>, or a description of
    /// the failure when the token endpoint did not return one.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Gets the error description that the token endpoint returned, if any.
    /// </summary>
    public string? ErrorDescription { get; }

    /// <summary>
    /// Gets the HTTP status code of the token endpoint's response, or <see langword="null"/> if no response was
    /// received, for example because of a network error.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Gets a value indicating whether the token endpoint rejected the refresh token.
    /// </summary>
    /// <value>
    /// <see langword="true"/> when the token endpoint answered with a 4xx status code other than
    /// 408 (Request Timeout) or 429 (Too Many Requests); otherwise <see langword="false"/>. When this is
    /// <see langword="true"/>, sending the same refresh token again will not succeed, and a new login is needed.
    /// </value>
    public bool IsRefreshTokenRejected =>
        this.StatusCode is HttpStatusCode statusCode
        && (int)statusCode >= 400
        && (int)statusCode < 500
        && statusCode != HttpStatusCode.RequestTimeout
        && statusCode != HttpStatusCode.TooManyRequests;
}
