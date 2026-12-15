// <copyright file="FreeAgentPage.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Client;

/// <summary>
/// One page of a FreeAgent list, as returned by a single request.
/// </summary>
/// <typeparam name="T">The type of the items in the list.</typeparam>
/// <param name="Items">
/// The items on this page, in the order FreeAgent returned them. Empty, never <see langword="null"/>, when the
/// page has no items or the response has no list.
/// </param>
/// <param name="Page">The one-based number of the page that was requested.</param>
/// <param name="PerPage">The number of items per page that was requested.</param>
/// <param name="TotalCount">
/// The total number of items in the whole list, across every page, from the response's <c>X-Total-Count</c>
/// header; or <see langword="null"/> when the header is missing or is not a non-negative whole number.
/// </param>
/// <param name="HasNextPage">
/// <see langword="true"/> if the response's <c>Link</c> header has a <c>rel="next"</c> link, so a later page
/// exists; otherwise <see langword="false"/>.
/// </param>
/// <remarks>
/// <para>
/// FreeAgent pages are numbered from 1, and hold at most <see cref="ClientBase.MaximumPerPage"/> items. To read
/// the next page, request <c>Page + 1</c> with the same <c>PerPage</c> while <see cref="HasNextPage"/> is
/// <see langword="true"/>.
/// </para>
/// <para>
/// The list can change between requests, so items can move between pages: a page read later can repeat or
/// skip an item that a page read earlier showed.
/// </para>
/// </remarks>
/// <seealso cref="ClientBase.ExecutePageRequestAsync{TRoot, T}(Uri, int, int, Func{TRoot, IEnumerable{T}?}, CancellationToken)"/>
public sealed record FreeAgentPage<T>(IReadOnlyList<T> Items, int Page, int PerPage, int? TotalCount, bool HasNextPage);
