// <copyright file="LinkHeaderParser.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Text;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Reads the links in one value of an HTTP <c>Link</c> header (RFC 8288).
/// </summary>
/// <remarks>
/// <para>
/// A value holds links separated by commas. Each link is a URI reference in <c>&lt;...&gt;</c> followed by
/// parameters, each introduced by <c>;</c>. A parameter value is a token, or a string quoted with <c>"</c>
/// (or, as FreeAgent's documentation shows, <c>'</c>). Commas and semicolons inside <c>&lt;...&gt;</c> or a
/// quoted string do not separate anything.
/// </para>
/// <para>
/// The parser does not throw. A link it cannot read is skipped up to the next comma that separates links.
/// </para>
/// </remarks>
internal static class LinkHeaderParser
{
    /// <summary>
    /// Reads the links in a <c>Link</c> header value.
    /// </summary>
    /// <param name="value">The header value.</param>
    /// <returns>
    /// Each link's URI reference, as written; its <c>rel</c> parameter's value, or <see langword="null"/>
    /// if it has none; and its <c>anchor</c> parameter's value, or <see langword="null"/> if it has none. Only
    /// the first <c>rel</c> parameter of a link is used, as RFC 8288 requires, and likewise the first <c>anchor</c>.
    /// </returns>
    public static IEnumerable<(string Target, string? Rel, string? Anchor)> Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        List<(string, string?, string?)> links = [];
        int position = 0;

        while (position < value.Length)
        {
            SkipWhitespaceAndCommas(value, ref position);
            if (position >= value.Length)
            {
                break;
            }

            if (value[position] != '<')
            {
                SkipToNextLink(value, ref position);
                continue;
            }

            int close = value.IndexOf('>', position + 1);
            if (close < 0)
            {
                break;
            }

            string target = value[(position + 1)..close].Trim();
            position = close + 1;

            string? rel = null;
            string? anchor = null;
            bool valid = ReadParameters(value, ref position, ref rel, ref anchor);

            if (valid && target.Length > 0)
            {
                links.Add((target, rel, anchor));
            }
            else
            {
                SkipToNextLink(value, ref position);
            }
        }

        return links;
    }

    private static bool ReadParameters(string value, ref int position, ref string? rel, ref string? anchor)
    {
        while (true)
        {
            SkipWhitespace(value, ref position);
            if (position >= value.Length || value[position] == ',')
            {
                return true;
            }

            if (value[position] != ';')
            {
                return false;
            }

            position++;
            SkipWhitespace(value, ref position);

            int nameStart = position;
            while (position < value.Length && value[position] is not ('=' or ';' or ',') && !char.IsWhiteSpace(value[position]))
            {
                position++;
            }

            string name = value[nameStart..position];
            SkipWhitespace(value, ref position);

            string? parameterValue = null;
            if (position < value.Length && value[position] == '=')
            {
                position++;
                SkipWhitespace(value, ref position);
                parameterValue = ReadParameterValue(value, ref position);
                if (parameterValue is null)
                {
                    return false;
                }
            }

            if (rel is null && parameterValue is not null && string.Equals(name, "rel", StringComparison.OrdinalIgnoreCase))
            {
                rel = parameterValue;
            }
            else if (anchor is null && parameterValue is not null && string.Equals(name, "anchor", StringComparison.OrdinalIgnoreCase))
            {
                anchor = parameterValue;
            }
        }
    }

    private static string? ReadParameterValue(string value, ref int position)
    {
        if (position >= value.Length)
        {
            return string.Empty;
        }

        char quote = value[position];
        if (quote is '"' or '\'')
        {
            StringBuilder builder = new();
            position++;
            while (position < value.Length)
            {
                char c = value[position++];
                if (c == quote)
                {
                    return builder.ToString();
                }

                if (c == '\\' && quote == '"' && position < value.Length)
                {
                    c = value[position++];
                }

                builder.Append(c);
            }

            // An unterminated quoted string.
            return null;
        }

        int start = position;
        while (position < value.Length && value[position] is not (';' or ','))
        {
            position++;
        }

        return value[start..position].Trim();
    }

    private static void SkipToNextLink(string value, ref int position)
    {
        bool inTarget = false;
        char quote = '\0';

        while (position < value.Length)
        {
            char c = value[position];

            if (quote != '\0')
            {
                if (c == '\\' && quote == '"')
                {
                    position++;
                }
                else if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (inTarget)
            {
                inTarget = c != '>';
            }
            else if (c == '<')
            {
                inTarget = true;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == ',')
            {
                return;
            }

            position++;
        }
    }

    private static void SkipWhitespace(string value, ref int position)
    {
        while (position < value.Length && char.IsWhiteSpace(value[position]))
        {
            position++;
        }
    }

    private static void SkipWhitespaceAndCommas(string value, ref int position)
    {
        while (position < value.Length && (char.IsWhiteSpace(value[position]) || value[position] == ','))
        {
            position++;
        }
    }
}
