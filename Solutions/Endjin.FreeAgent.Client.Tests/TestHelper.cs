// <copyright file="TestHelper.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

namespace Endjin.FreeAgent.Client.Tests;

internal static class TestHelper
{
    public static async Task SetupForTestingAsync(FreeAgentClient freeAgentClient, IHttpClientFactory httpClientFactory)
    {
        // Set up a test OAuth2Service
        TestOAuth2Service testOAuth2Service = new("test-token");
        OAuth2AuthenticationProvider authProvider = new(testOAuth2Service);
        freeAgentClient.AuthenticationProvider = authProvider;

        // One try per request, so a test that sets up a failing response sees it at once instead of
        // waiting out the default back-off. Tests that exercise retries set their own factory.
        freeAgentClient.RetryStrategyFactory = () => new Corvus.Retry.Strategies.Count(1);

        // Now we can call the real initialization which will use the factory
        await freeAgentClient.InitializeAndAuthorizeAsync();
    }
}
