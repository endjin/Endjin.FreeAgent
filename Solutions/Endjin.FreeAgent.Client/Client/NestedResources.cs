// <copyright file="NestedResources.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Text.Json;
using System.Text.Json.Nodes;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client;

/// <summary>
/// Reads list responses requested with <c>nested=true</c>, in which FreeAgent replaces the URLs of related resources with
/// the resources themselves.
/// </summary>
/// <remarks>
/// The domain types hold a related resource's URL in one property and the resource in another, for example
/// <see cref="Project.Contact"/> and <see cref="Project.ContactEntry"/>. These methods fill both.
/// </remarks>
internal static class NestedResources
{
    /// <summary>
    /// Reads the projects in a page, with their contacts.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <returns>The projects.</returns>
    internal static IEnumerable<Project> Projects(JsonObject page) => Items(page, "projects").Select(ReadProject);

    /// <summary>
    /// Reads the timeslips in a page, with their users, projects and tasks.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <returns>The timeslips.</returns>
    internal static IEnumerable<Timeslip> Timeslips(JsonObject page) => Items(page, "timeslips").Select(ReadTimeslip);

    private static IEnumerable<JsonObject> Items(JsonObject page, string name) => (page[name] as JsonArray)?.OfType<JsonObject>() ?? [];

    private static Project ReadProject(JsonObject json)
    {
        Contact? contact = Detach(json, "contact", Read<Contact>);
        return Read<Project>(json) with { ContactEntry = contact };
    }

    private static Timeslip ReadTimeslip(JsonObject json)
    {
        User? user = Detach(json, "user", Read<User>);
        Project? project = Detach(json, "project", ReadProject);
        TaskItem? task = Detach(json, "task", Read<TaskItem>);
        return Read<Timeslip>(json) with { UserEntry = user, ProjectEntry = project, TaskEntry = task };
    }

    /// <summary>
    /// Replaces a nested resource with its URL, which is what the property in the domain type holds.
    /// </summary>
    private static T? Detach<T>(JsonObject parent, string name, Func<JsonObject, T> read)
        where T : class
    {
        if (parent[name] is not JsonObject nested)
        {
            return null;
        }

        parent[name] = nested["url"]?.DeepClone();
        return read(nested);
    }

    private static T Read<T>(JsonObject json) =>
        json.Deserialize<T>(SharedJsonOptions.SourceGenOptions) ?? throw new JsonException($"Expected a {typeof(T).Name}.");
}
