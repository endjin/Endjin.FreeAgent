// <copyright file="QueryValue.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Globalization;
using System.Runtime.CompilerServices;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Formats values for FreeAgent query strings and cache keys, independent of the current culture.
/// </summary>
internal static class QueryValue
{
    /// <summary>
    /// Formats a date as <c>yyyy-MM-dd</c> using the invariant culture.
    /// </summary>
    /// <param name="value">The date to format.</param>
    /// <returns>The formatted date.</returns>
    public static string Date(DateOnly value)
    {
        return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats the date part of a <see cref="DateTime"/> as <c>yyyy-MM-dd</c> using the invariant culture.
    /// </summary>
    /// <param name="value">The date to format. Its time part and kind are ignored.</param>
    /// <returns>The formatted date.</returns>
    public static string Date(DateTime value)
    {
        return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a timestamp in UTC as <c>yyyy-MM-ddTHH:mm:ss.fffZ</c> using the invariant culture, escaped for use in a query string.
    /// </summary>
    /// <param name="value">The timestamp to format. It is converted to UTC first.</param>
    /// <returns>The escaped, formatted timestamp, for example <c>2025-03-15T09%3A00%3A00.000Z</c>.</returns>
    public static string Timestamp(DateTimeOffset value)
    {
        return Uri.EscapeDataString(
            value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Escapes an absolute URI for use as a query-string value.
    /// </summary>
    /// <param name="value">
    /// The URI to escape. It must be absolute and have no query string or fragment: FreeAgent resource URLs
    /// never have either, so one is a mistake that would change what the filter matches.
    /// </param>
    /// <param name="paramName">The name of the caller's parameter, used in exception messages.</param>
    /// <returns>The escaped absolute URI.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is a relative URI, or has a query string or fragment.</exception>
    public static string AbsoluteUri(Uri value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        ArgumentNullException.ThrowIfNull(value, paramName);

        if (!value.IsAbsoluteUri)
        {
            throw new ArgumentException("The URI must be absolute.", paramName);
        }

        if (value.Query.Length > 0 || value.Fragment.Length > 0)
        {
            throw new ArgumentException("The URI must not have a query string or fragment; FreeAgent resource URLs have neither.", paramName);
        }

        return Uri.EscapeDataString(value.AbsoluteUri);
    }
}
