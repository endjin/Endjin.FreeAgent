// <copyright file="FreeAgentApiException.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// The exception thrown when the FreeAgent API returns a status code that does not indicate success.
/// </summary>
/// <remarks>
/// <para>
/// This type derives from <see cref="HttpRequestException"/>, so code that catches
/// <see cref="HttpRequestException"/> also catches it. <see cref="HttpRequestException.StatusCode"/>
/// is always set.
/// </para>
/// <para>
/// FreeAgent returns validation and other errors in the response body. This exception parses those
/// messages into <see cref="Errors"/> and keeps the raw body in <see cref="ResponseBody"/>.
/// </para>
/// </remarks>
public class FreeAgentApiException : HttpRequestException
{
    /// <summary>
    /// The maximum number of characters of the response body kept in <see cref="ResponseBody"/>.
    /// </summary>
    internal const int MaxResponseBodyLength = 64 * 1024;

    private const int ReadChunkLength = 4096;

    /// <summary>
    /// Initializes a new instance of the <see cref="FreeAgentApiException"/> class.
    /// </summary>
    /// <param name="statusCode">The HTTP status code of the response.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="requestUri">The URI of the request, if known.</param>
    /// <param name="errors">The error messages parsed from the response body.</param>
    /// <param name="responseBody">The raw response body, if any.</param>
    /// <param name="retryAfter">The delay the server asked for in its <c>Retry-After</c> header, if any.</param>
    public FreeAgentApiException(
        HttpStatusCode statusCode,
        HttpMethod method,
        Uri? requestUri,
        IReadOnlyList<string> errors,
        string? responseBody,
        TimeSpan? retryAfter)
        : base(BuildMessage(statusCode, method, requestUri, errors), inner: null, statusCode)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(errors);

        this.Method = method;
        this.RequestUri = requestUri;
        this.Errors = errors;
        this.ResponseBody = responseBody;
        this.RetryAfter = retryAfter;
    }

    /// <summary>
    /// Gets the error messages parsed from the response body.
    /// </summary>
    /// <value>The error messages, or an empty list if the body held none in a known format.</value>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>
    /// Gets the raw response body, truncated to 64 KB.
    /// </summary>
    /// <value>
    /// The response body, or <see langword="null"/> if the response had no content or the client could not
    /// read it: the read failed, was cancelled, or took longer than <see cref="HttpClient.Timeout"/>.
    /// </value>
    public string? ResponseBody { get; }

    /// <summary>
    /// Gets the HTTP method of the failed request.
    /// </summary>
    /// <value>The HTTP method.</value>
    public HttpMethod Method { get; }

    /// <summary>
    /// Gets the URI of the failed request.
    /// </summary>
    /// <value>The request URI, or <see langword="null"/> if it is not known.</value>
    public Uri? RequestUri { get; }

    /// <summary>
    /// Gets the delay the server asked for in its <c>Retry-After</c> header.
    /// </summary>
    /// <value>The delay, or <see langword="null"/> if the response had no <c>Retry-After</c> header.</value>
    public TimeSpan? RetryAfter { get; }

    /// <summary>
    /// Creates an exception from a response whose status code does not indicate success.
    /// </summary>
    /// <param name="response">The failed response.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <param name="cancellationToken">A token to cancel reading the response body.</param>
    /// <returns>The exception to throw.</returns>
    internal static async Task<FreeAgentApiException> CreateAsync(
        HttpResponseMessage response,
        HttpMethod method,
        Uri? requestUri,
        CancellationToken cancellationToken)
    {
        string? body = await ReadBodyAsync(response.Content, cancellationToken).ConfigureAwait(false);
        return Create(response, method, requestUri, body);
    }

    /// <summary>
    /// Creates an exception from a response whose status code does not indicate success, with a body that
    /// has already been read, or none.
    /// </summary>
    /// <param name="response">The failed response. Its content is not read.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="requestUri">The URI of the request.</param>
    /// <param name="body">The response body, or <see langword="null"/> if it is not known.</param>
    /// <returns>The exception to throw.</returns>
    internal static FreeAgentApiException Create(
        HttpResponseMessage response,
        HttpMethod method,
        Uri? requestUri,
        string? body)
    {
        IReadOnlyList<string> errors = ParseErrors(body);
        TimeSpan? retryAfter = ParseRetryAfter(response.Headers.RetryAfter);

        return new FreeAgentApiException(response.StatusCode, method, requestUri, errors, body, retryAfter);
    }

    /// <summary>
    /// Parses the error messages from a FreeAgent error response body.
    /// </summary>
    /// <param name="body">The response body.</param>
    /// <returns>The error messages, or an empty list if the body is not JSON in a known format.</returns>
    /// <remarks>
    /// Accepted shapes:
    /// <c>{"errors":[{"message":"x"}]}</c>,
    /// <c>{"errors":{"error":{"message":"x"}}}</c>,
    /// <c>{"errors":{"field":["x"]}}</c> (reported as <c>field: x</c>) and
    /// <c>{"error":"x"}</c>.
    /// </remarks>
    internal static IReadOnlyList<string> ParseErrors(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        List<string> errors = [];

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            if (root.TryGetProperty("errors", out JsonElement errorsElement))
            {
                AddErrors(errorsElement, fieldName: null, errors);
            }
            else if (root.TryGetProperty("error", out JsonElement errorElement))
            {
                AddErrors(errorElement, fieldName: null, errors);
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return errors;
    }

    /// <summary>
    /// Gets the delay from a <c>Retry-After</c> header, in either its delta or its date form.
    /// </summary>
    /// <param name="retryAfter">The header value.</param>
    /// <returns>The delay, never negative, or <see langword="null"/> if there is no header.</returns>
    internal static TimeSpan? ParseRetryAfter(RetryConditionHeaderValue? retryAfter)
    {
        if (retryAfter?.Delta is TimeSpan delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        if (retryAfter?.Date is DateTimeOffset date)
        {
            TimeSpan untilDate = date - DateTimeOffset.UtcNow;
            return untilDate < TimeSpan.Zero ? TimeSpan.Zero : untilDate;
        }

        return null;
    }

    private static void AddErrors(JsonElement element, string? fieldName, List<string> errors)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                string? text = element.GetString();
                if (!string.IsNullOrEmpty(text))
                {
                    errors.Add(fieldName is null ? text : $"{fieldName}: {text}");
                }

                break;

            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    AddErrors(item, fieldName, errors);
                }

                break;

            case JsonValueKind.Object:
                if (element.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String)
                {
                    AddErrors(message, fieldName, errors);
                    break;
                }

                foreach (JsonProperty property in element.EnumerateObject())
                {
                    // "error" is a wrapper, as in {"errors":{"error":{"message":"x"}}}; any other
                    // name is a field, as in {"errors":{"field":["x"]}}.
                    string? name = string.Equals(property.Name, "error", StringComparison.Ordinal) ? fieldName : property.Name;
                    AddErrors(property.Value, name, errors);
                }

                break;
        }
    }

    private static async Task<string?> ReadBodyAsync(HttpContent? content, CancellationToken cancellationToken)
    {
        if (content is null)
        {
            return null;
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            Encoding encoding = GetEncoding(content.Headers.ContentType?.CharSet);
            using StreamReader reader = new(stream, encoding, detectEncodingFromByteOrderMarks: true);

            // Read in small pooled chunks, so an empty or short body does not cost a 64K-character buffer.
            char[] chunk = ArrayPool<char>.Shared.Rent(ReadChunkLength);
            try
            {
                StringBuilder body = new();
                while (body.Length < MaxResponseBodyLength)
                {
                    int toRead = Math.Min(ReadChunkLength, MaxResponseBodyLength - body.Length);
                    int read = await reader.ReadAsync(chunk.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    body.Append(chunk, 0, read);
                }

                return body.Length == 0 ? null : body.ToString();
            }
            finally
            {
                ArrayPool<char>.Shared.Return(chunk);
            }
        }
    }

    private static Encoding GetEncoding(string? charSet)
    {
        if (!string.IsNullOrWhiteSpace(charSet))
        {
            try
            {
                return Encoding.GetEncoding(charSet.Trim('"'));
            }
            catch (ArgumentException)
            {
            }
        }

        return Encoding.UTF8;
    }

    private static string BuildMessage(HttpStatusCode statusCode, HttpMethod method, Uri? requestUri, IReadOnlyList<string>? errors)
    {
        // Only the path: the query string can hold caller data and is left out on purpose.
        string path = requestUri is null
            ? "(unknown path)"
            : requestUri.IsAbsoluteUri
                ? requestUri.AbsolutePath
                : requestUri.OriginalString.Split('?', '#')[0];

        StringBuilder message = new();
        message.Append($"FreeAgent API request {method?.Method} {path} failed with status {(int)statusCode} ({statusCode}).");

        if (errors is { Count: > 0 })
        {
            message.Append(' ');
            message.Append(string.Join("; ", errors));
        }

        return message.ToString();
    }
}
