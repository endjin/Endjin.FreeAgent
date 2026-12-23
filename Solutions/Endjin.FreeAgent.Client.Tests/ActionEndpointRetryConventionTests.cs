// <copyright file="ActionEndpointRetryConventionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Reflection;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, by reading the client's IL, that every request to a FreeAgent action endpoint is sent through
/// <see cref="ClientBase.SendActionAsync"/> or <see cref="ClientBase.SendActionJsonAsync{TBody}"/>, which
/// send it with <see cref="RetryMode.NonIdempotent"/>, so it is retried only after a 429.
/// </summary>
/// <remarks>
/// <para>
/// Action endpoints (<c>/transitions/...</c>, <c>mark_as_...</c>, <c>send_email</c>, <c>duplicate</c>,
/// <c>direct_debit</c>, <c>convert_to_...</c> and the timeslip <c>timer</c>) change state each time they are
/// called. A PUT or GET to one of them must not get the retry rules for its method, because after a 5xx
/// or a transport failure the server may already have acted.
/// </para>
/// <para>
/// Resource classes cannot choose a <see cref="RetryMode"/>: the only <see cref="ClientBase"/> methods that
/// send with <see cref="RetryMode.NonIdempotent"/> are the two action helpers, and no other non-private
/// member takes a <see cref="RetryMode"/>. So the test only has to show that action paths go to the helpers.
/// </para>
/// <para>
/// For each public method of each resource class, the test follows everything the method runs (its async
/// state machine, lambdas, and the private and public methods it calls, transitively). It collects the
/// strings those methods use: literals, including the pieces of interpolated strings, and the values of
/// the string fields they read, whether static (as initialized) or instance (as assigned by a constructor).
/// If any string contains an action fragment anywhere, the method must send through an action helper and
/// through no other <see cref="ClientBase"/> send method, except inside a public <c>Get</c> method that it calls.
/// </para>
/// </remarks>
[TestClass]
public class ActionEndpointRetryConventionTests
{
    /// <summary>
    /// The number of public methods that call action endpoints. Update it when an action is added or removed.
    /// </summary>
    private const int ExpectedActionMethodCount = 40;

    /// <summary>
    /// Fragments that appear in action endpoint paths and in no resource path.
    /// </summary>
    private static readonly string[] ActionFragments =
        ["/transitions/", "/mark_as_", "convert_to_", "send_email", "/duplicate", "direct_debit", "/timer"];

    private static readonly string[] ActionHelperNames = [nameof(ClientBase.SendActionAsync), nameof(ClientBase.SendActionJsonAsync)];

    private static readonly string[] OtherSendNames = ["SendAsync", "GetAsync", "PostAsync", "PutAsync", "DeleteAsync", "PostJsonAsync", "PutJsonAsync"];

    [TestMethod]
    public void RequestsToActionEndpoints_AreSentThroughTheActionHelpers()
    {
        // Arrange
        List<ResourceMethod> methods = [.. ResourceMethods()];
        List<ResourceMethod> actionMethods = [.. methods.Where(m => m.ActionPaths.Count > 0)];

        // Act
        List<string> failures = [.. actionMethods
            .Where(m => m.ActionHelperCalls.Count == 0 || m.OtherSendCalls.Count > 0)
            .Select(m => $"{m.Name} sends {string.Join(", ", m.ActionPaths)} with {(m.OtherSendCalls.Count > 0 ? string.Join(", ", m.OtherSendCalls) : "no action helper")}")
            .Order()];

        // Assert
        failures.ShouldBeEmpty(
            $"These methods send requests to action endpoints without ClientBase.SendActionAsync or SendActionJsonAsync:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
        actionMethods.Count.ShouldBe(
            ExpectedActionMethodCount,
            $"Methods that call action endpoints:{Environment.NewLine}{string.Join(Environment.NewLine, actionMethods.Select(m => $"{m.Name}: {string.Join(", ", m.ActionPaths)}").Order())}");
    }

    [TestMethod]
    public void ActionHelpers_AreUsedOnlyForActionEndpoints()
    {
        // Act: the helpers turn off retries after a 5xx, so a resource request sent through them loses that protection.
        List<string> misuses = [.. ResourceMethods()
            .Where(m => m.ActionHelperCalls.Count > 0 && m.ActionPaths.Count == 0)
            .Select(m => m.Name)
            .Order()];

        // Assert
        misuses.ShouldBeEmpty($"These methods send through an action helper but use no action path:{Environment.NewLine}{string.Join(Environment.NewLine, misuses)}");
    }

    [TestMethod]
    public void ClientBase_NoNonPrivateMemberTakesARetryMode()
    {
        // Act: a RetryMode parameter would let a call site pass a stale or wrong mode.
        List<string> members = [.. typeof(ClientBase)
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsPrivate && m.GetParameters().Any(p => p.ParameterType == typeof(RetryMode)))
            .Select(m => m.ToString()!)];

        // Assert
        members.ShouldBeEmpty();
    }

    [TestMethod]
    [DataRow("/v2/invoices/1/transitions/mark_as_sent")]
    [DataRow("/v2/vat_returns/2024-03-31/mark_as_filed")]
    [DataRow("/payments/2024-04-30/mark_as_")]
    [DataRow("/v2/estimates/1/transitions/convert_to_invoice")]
    [DataRow("/v2/invoices/1/send_email")]
    [DataRow("/v2/estimates/1/duplicate")]
    [DataRow("/v2/invoices/1/direct_debit")]
    [DataRow("/v2/timeslips/1/timer")]
    public void ActionFragments_MatchActionPaths(string path)
    {
        // Assert: guards the fragments the convention test relies on.
        IsActionPath(path).ShouldBeTrue();
    }

    [TestMethod]
    [DataRow("v2/invoices")]
    [DataRow("/v2/invoices/1/pdf")]
    [DataRow("v2/invoices/timeline")]
    [DataRow("/v2/timeslips")]
    [DataRow("/v2/bank_transactions/statement")]
    public void ActionFragments_DoNotMatchResourcePaths(string path)
    {
        // Assert
        IsActionPath(path).ShouldBeFalse();
    }

    private static bool IsActionPath(string value) => ActionFragments.Any(fragment => value.Contains(fragment, StringComparison.Ordinal));

    private static IEnumerable<ResourceMethod> ResourceMethods()
    {
        foreach (Type type in ClientIl.ResourceTypes)
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                // ClientBase holds the pipeline and CacheGeneration the cache; neither builds paths.
                HashSet<MethodBase> reached = ClientIl.Reachable(method, typeof(ClientBase), typeof(CacheGeneration));

                List<string> actionPaths = [.. reached.SelectMany(ClientIl.Strings).Where(IsActionPath).Distinct().Order()];

                // An action whose response has no body reads the resource through a public Get method. That request
                // is not the action, so the retry rules for a GET are right for it.
                HashSet<MethodBase> reads = [.. reached
                    .Where(m => m != method && m.IsPublic && m.DeclaringType == type && m.Name.StartsWith("Get", StringComparison.Ordinal))
                    .SelectMany(m => ClientIl.Reachable(m, typeof(ClientBase), typeof(CacheGeneration)))];

                List<MethodBase> sends = [.. reached.Except(reads).SelectMany(ClientIl.Calls).Where(c => c.DeclaringType == typeof(ClientBase))];

                yield return new ResourceMethod(
                    $"{type.Name}.{method.Name}",
                    actionPaths,
                    [.. sends.Where(c => ActionHelperNames.Contains(c.Name)).Select(c => c.Name)],
                    [.. sends.Where(c => OtherSendNames.Contains(c.Name)).Select(c => c.Name).Distinct()]);
            }
        }
    }

    private sealed record ResourceMethod(string Name, List<string> ActionPaths, List<string> ActionHelperCalls, List<string> OtherSendCalls);
}
