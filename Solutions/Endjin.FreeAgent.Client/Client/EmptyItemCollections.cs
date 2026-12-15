// <copyright file="EmptyItemCollections.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Collections.Immutable;
using System.Text.Json.Serialization.Metadata;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// A <see cref="JsonTypeInfo"/> modifier that leaves an empty nested item collection out of a request body.
/// </summary>
/// <remarks>
/// <para>
/// FreeAgent removes a nested item (a bill item, invoice item, credit note item or journal entry) when the
/// item is sent with <c>"_destroy": 1</c>. What it does with an empty item array on a create or update is
/// not documented, and it might remove every item. A record read from FreeAgent without its items, or
/// created in code without them, has an empty collection, so without this modifier a fetch-then-update would
/// send <c>"bill_items":[]</c>.
/// </para>
/// <para>
/// The modifier applies only to the properties in <see cref="Properties"/>. A collection with at least one
/// item is written as before, and <see langword="null"/> is left out as before.
/// </para>
/// </remarks>
internal static class EmptyItemCollections
{
    /// <summary>
    /// Gets the nested item collections that are left out of a request body when they are empty, as the
    /// declaring type and the JSON property name.
    /// </summary>
    internal static IReadOnlySet<(Type DeclaringType, string JsonName)> Properties { get; } = new HashSet<(Type, string)>
    {
        (typeof(Bill), "bill_items"),
        (typeof(CreditNote), "credit_note_items"),
        (typeof(Estimate), "estimate_items"),
        (typeof(Invoice), "invoice_items"),
        (typeof(JournalSet), "journal_entries"),
        (typeof(RecurringInvoice), "invoice_items"),
    };

    /// <summary>
    /// Sets <see cref="JsonPropertyInfo.ShouldSerialize"/> on each property in <see cref="Properties"/> so
    /// that it is written only when it has at least one item.
    /// </summary>
    /// <param name="typeInfo">The contract to modify.</param>
    internal static void Omit(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (JsonPropertyInfo property in typeInfo.Properties)
        {
            if (Properties.Contains((typeInfo.Type, property.Name)))
            {
                property.ShouldSerialize = static (_, value) => HasItems(value);
            }
        }
    }

    /// <summary>
    /// Gets whether a collection value has at least one item.
    /// </summary>
    /// <param name="value">The property value.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> is a collection with at least one item.</returns>
    internal static bool HasItems(object? value) => value switch
    {
        ImmutableArray<BillItem> items => !items.IsDefaultOrEmpty,
        ImmutableArray<EstimateItem> items => !items.IsDefaultOrEmpty,
        ICollection items => items.Count > 0,
        _ => false,
    };
}
