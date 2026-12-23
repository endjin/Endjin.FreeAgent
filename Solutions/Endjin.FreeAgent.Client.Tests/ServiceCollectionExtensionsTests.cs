// <copyright file="ServiceCollectionExtensionsTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class ServiceCollectionExtensionsTests
{
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["FreeAgent:ClientId"] = "client-id",
        ["FreeAgent:ClientSecret"] = "client-secret",
        ["FreeAgent:RefreshToken"] = "refresh-token",
        ["FreeAgent:UseSandbox"] = "true",
    };

    [TestMethod]
    public void AddFreeAgentClientServices_WithConfiguration_ResolvesASingletonClient()
    {
        // Arrange: nothing else is registered, as in the README sample.
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(Settings).Build();

        // Act
        using ServiceProvider provider = new ServiceCollection().AddFreeAgentClientServices(configuration).BuildServiceProvider(validateScopes: true);
        FreeAgentClient client = provider.GetRequiredService<FreeAgentClient>();

        // Assert
        client.ShouldBeSameAs(provider.GetRequiredService<FreeAgentClient>());
        client.ApiBaseUrl.ShouldBe(FreeAgentOptions.SandboxApiBaseUrl);
    }

    [TestMethod]
    public void AddFreeAgentClientServices_WithAction_ResolvesAClient()
    {
        // Act
        using ServiceProvider provider = new ServiceCollection().AddFreeAgentClientServices(Configure).BuildServiceProvider(validateScopes: true);

        // Assert
        provider.GetRequiredService<FreeAgentClient>().ShouldNotBeNull();
    }

    [TestMethod]
    public void AddFreeAgentClientServices_KeepsTheApplicationsMemoryCache()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());

        // Act
        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IMemoryCache>(cache)
            .AddFreeAgentClientServices(Configure)
            .BuildServiceProvider();

        // Assert
        provider.GetRequiredService<IMemoryCache>().ShouldBeSameAs(cache);
    }

    [TestMethod]
    public void AddFreeAgentClientServices_WithMissingSettings_FailsAtStartup()
    {
        // Arrange: a host runs the startup validators before it starts any hosted service.
        using ServiceProvider provider = new ServiceCollection()
            .AddFreeAgentClientServices(options => options.ClientId = "client-id")
            .BuildServiceProvider();

        // Act and assert
        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());
    }

    private static void Configure(FreeAgentOptions options)
    {
        options.ClientId = "client-id";
        options.ClientSecret = "client-secret";
        options.RefreshToken = "refresh-token";
    }
}
