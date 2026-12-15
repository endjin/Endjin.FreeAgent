// <copyright file="TestCulture.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Globalization;

namespace Endjin.FreeAgent.Domain.Tests;

/// <summary>
/// Runs the whole test assembly under the culture named by the <c>FREEAGENT_TEST_CULTURE</c> environment
/// variable, if it is set.
/// </summary>
/// <remarks>
/// For example, <c>FREEAGENT_TEST_CULTURE=th-TH</c> runs every test with the Thai Buddhist calendar as the
/// current culture, which shows any date written with the current culture's calendar. When the variable is
/// not set, the tests run under the machine's culture.
/// </remarks>
[TestClass]
public static class TestCulture
{
    /// <summary>
    /// The name of the environment variable that holds the culture name.
    /// </summary>
    public const string VariableName = "FREEAGENT_TEST_CULTURE";

    /// <summary>
    /// Sets the default culture and UI culture of every thread to the culture in <see cref="VariableName"/>.
    /// </summary>
    /// <param name="context">The test context.</param>
    [AssemblyInitialize]
    public static void SetCulture(TestContext context)
    {
        string? name = Environment.GetEnvironmentVariable(VariableName);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        CultureInfo culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
