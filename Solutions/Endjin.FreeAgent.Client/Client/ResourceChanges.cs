// <copyright file="ResourceChanges.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Finds what changed between two versions of a resource, so that an update sends only that.
/// </summary>
internal static class ResourceChanges
{
    /// <summary>
    /// Creates the body of an update request with the attributes that differ.
    /// </summary>
    /// <typeparam name="T">The type of the resource.</typeparam>
    /// <param name="root">The name of the root element of the request.</param>
    /// <param name="original">The resource as FreeAgent returned it.</param>
    /// <param name="updated">The resource with the changes.</param>
    /// <returns>The body, or <see langword="null"/> if nothing changed. It contains a null for each value that was removed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a version is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="updated"/> has no list where <paramref name="original"/> has one.</exception>
    internal static JsonObject? Create<T>(string root, T original, T updated)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(updated);

        JsonTypeInfo<T> typeInfo = (JsonTypeInfo<T>)SharedJsonOptions.SourceGenOptions.GetTypeInfo(typeof(T));
        JsonObject before = JsonSerializer.SerializeToNode(original, typeInfo)!.AsObject();
        JsonObject after = JsonSerializer.SerializeToNode(updated, typeInfo)!.AsObject();
        JsonObject changes = [];

        foreach ((string name, JsonNode? value) in after)
        {
            if (!before.TryGetPropertyValue(name, out JsonNode? previous) || !JsonNode.DeepEquals(previous, value))
            {
                changes[name] = value?.DeepClone();
            }
        }

        foreach ((string name, JsonNode? previous) in before)
        {
            if (previous is null || after.ContainsKey(name))
            {
                continue;
            }

            if (previous is JsonArray)
            {
                // FreeAgent keeps the items that a request leaves out, so sending nothing would do nothing.
                throw new ArgumentException($"The updated resource has no '{name}'. To delete items, keep them in the list and set Destroy to true on each.", nameof(updated));
            }

            changes[name] = null;
        }

        return changes.Count == 0 ? null : new JsonObject { [root] = changes };
    }
}
