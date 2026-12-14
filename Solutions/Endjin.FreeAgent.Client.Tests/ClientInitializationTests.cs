// <copyright file="ClientInitializationTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class ClientInitializationTests
{
    private MemoryCache cache = null!;
    private IHttpClientFactory httpClientFactory = null!;
    private ILoggerFactory loggerFactory = null!;

    [TestInitialize]
    public void Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.httpClientFactory = Substitute.For<IHttpClientFactory>();
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(new HttpClient());
        this.loggerFactory = Substitute.For<ILoggerFactory>();
    }

    [TestMethod]
    public void FreeAgentClient_WhenInitialized_IsInitializedPropertyShouldBeFalse()
    {
        // Arrange & Act
        FreeAgentClient client = new(new FreeAgentOptionsBuilder(), this.cache, this.httpClientFactory, this.loggerFactory);

        // Assert
        client.IsInitialized.ShouldBeFalse();
    }




    [TestMethod]
    public void FreeAgentClient_InitializesAllServiceEndpoints()
    {
        // Arrange & Act
        FreeAgentClient client = new(new FreeAgentOptionsBuilder(), this.cache, this.httpClientFactory, this.loggerFactory);

        // Assert - All service endpoints should be initialized
        client.Contacts.ShouldNotBeNull();
        client.Estimates.ShouldNotBeNull();
        client.Expenses.ShouldNotBeNull();
        client.JournalSets.ShouldNotBeNull();
        client.Projects.ShouldNotBeNull();
        client.Tasks.ShouldNotBeNull();
        client.Timeslips.ShouldNotBeNull();
        client.Users.ShouldNotBeNull();
        client.Notes.ShouldNotBeNull();
    }

    [TestMethod]
    public void FreeAgentClient_WithNSubstituteCache_WorksCorrectly()
    {
        // Arrange
        IMemoryCache mockCache = Substitute.For<IMemoryCache>();
        ICacheEntry cacheEntry = Substitute.For<ICacheEntry>();

        mockCache.CreateEntry(Arg.Any<object>()).Returns(cacheEntry);

        // Act
        FreeAgentClient client = new(new FreeAgentOptionsBuilder(), mockCache, this.httpClientFactory, this.loggerFactory);

        // Assert
        client.ShouldNotBeNull();
        client.Contacts.ShouldNotBeNull();
    }

    [TestMethod]
    public void FreeAgentClient_WithDefaultOptions_UsesProductionApiBaseUrl()
    {
        // Arrange
        FreeAgentOptions options = new FreeAgentOptionsBuilder().Build();

        // Act
        FreeAgentClient client = new(options, this.cache, this.httpClientFactory, this.loggerFactory);

        // Assert
        client.ApiBaseUrl.ShouldBe(FreeAgentOptions.ProductionApiBaseUrl);
    }

    [TestMethod]
    public void FreeAgentClient_WithUseSandboxTrue_UsesSandboxApiBaseUrl()
    {
        // Arrange
        FreeAgentOptions options = new FreeAgentOptionsBuilder()
            .WithUseSandbox(true)
            .Build();

        // Act
        FreeAgentClient client = new(options, this.cache, this.httpClientFactory, this.loggerFactory);

        // Assert
        client.ApiBaseUrl.ShouldBe(FreeAgentOptions.SandboxApiBaseUrl);
    }

    [TestMethod]
    public void FreeAgentClient_WithExplicitCredentialsAndUseSandboxTrue_UsesSandboxApiBaseUrl()
    {
        // Arrange & Act
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client_id",
            "client_secret",
            useSandbox: true,
            this.cache,
            this.httpClientFactory,
            this.loggerFactory,
            "refresh_token");

        // Assert
        client.ApiBaseUrl.ShouldBe(FreeAgentOptions.SandboxApiBaseUrl);
    }

    [TestMethod]
    public void FreeAgentClient_WithExplicitCredentialsDefaultUseSandbox_UsesProductionApiBaseUrl()
    {
        // Arrange & Act
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client_id",
            "client_secret",
            useSandbox: false,
            this.cache,
            this.httpClientFactory,
            this.loggerFactory,
            "refresh_token");

        // Assert
        client.ApiBaseUrl.ShouldBe(FreeAgentOptions.ProductionApiBaseUrl);
    }

    [TestMethod]
    public void FreeAgentClient_ResourcesAddedToTheClient_AreExposedAndStable()
    {
        // Arrange
        FreeAgentClient client = new(new FreeAgentOptionsBuilder(), this.cache, this.httpClientFactory, this.loggerFactory);

        // Act
        CisBands cisBands = client.CisBands;
        EstimateItems estimateItems = client.EstimateItems;
        EstimateSettings estimateSettings = client.EstimateSettings;
        PayrollProfiles payrollProfiles = client.PayrollProfiles;

        // Assert
        cisBands.ShouldNotBeNull();
        estimateItems.ShouldNotBeNull();
        estimateSettings.ShouldNotBeNull();
        payrollProfiles.ShouldNotBeNull();
        client.CisBands.ShouldBeSameAs(cisBands);
        client.EstimateItems.ShouldBeSameAs(estimateItems);
        client.EstimateSettings.ShouldBeSameAs(estimateSettings);
        client.PayrollProfiles.ShouldBeSameAs(payrollProfiles);
    }

    [TestMethod]
    public void FreeAgentClient_EveryConstructor_ExposesTheAddedResources()
    {
        // Arrange
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        FreeAgentClient[] clients =
        [
            new(new FreeAgentOptionsBuilder().Build(), this.cache, this.httpClientFactory, this.loggerFactory),
            new(Microsoft.Extensions.Options.Options.Create(new FreeAgentOptionsBuilder().Build()), this.cache, this.httpClientFactory, this.loggerFactory),
            new(provider, this.cache, this.httpClientFactory, this.loggerFactory),
            FreeAgentClient.CreateInteractive("client_id", "client_secret", useSandbox: true, this.cache, this.httpClientFactory, this.loggerFactory),
        ];

        // Assert
        foreach (FreeAgentClient client in clients)
        {
            client.CisBands.ShouldNotBeNull();
            client.EstimateItems.ShouldNotBeNull();
            client.EstimateSettings.ShouldNotBeNull();
            client.PayrollProfiles.ShouldNotBeNull();
        }
    }

    [TestMethod]
    public async Task InitializeAndAuthorizeAsync_TwentyConcurrentFirstCalls_InitializesOnce()
    {
        // Arrange: the token request is held until every caller has started.
        TaskCompletionSource<string> token = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => token.Task);
        FreeAgentClient client = new(provider, this.cache, this.httpClientFactory, this.loggerFactory);

        // Act
        Task[] calls = [.. Enumerable.Range(0, 20).Select(_ => Task.Run(() => client.InitializeAndAuthorizeAsync()))];
        await Task.Delay(100);
        token.SetResult("token");
        await Task.WhenAll(calls);

        // Assert
        client.IsInitialized.ShouldBeTrue();
        this.httpClientFactory.Received(1).CreateClient("FreeAgent");
        await provider.Received(1).GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task InitializeAndAuthorizeAsync_FirstAttemptFails_NextCallInitializes()
    {
        // Arrange
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<string>(new HttpRequestException("token endpoint unavailable")),
                _ => Task.FromResult("token"));
        FreeAgentClient client = new(provider, this.cache, this.httpClientFactory, this.loggerFactory);

        // Act
        await Should.ThrowAsync<HttpRequestException>(() => client.InitializeAndAuthorizeAsync());
        bool initializedAfterFailure = client.IsInitialized;
        await client.InitializeAndAuthorizeAsync();

        // Assert
        initializedAfterFailure.ShouldBeFalse();
        client.IsInitialized.ShouldBeTrue();
        this.httpClientFactory.Received(1).CreateClient("FreeAgent");
        await provider.Received(2).GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task InitializeAndAuthorizeAsync_FirstCallerCancelled_OtherCallerInitializes()
    {
        // Arrange: the first caller's token request waits until that caller is cancelled; later requests succeed.
        using CancellationTokenSource firstCallerCancellation = new();
        TaskCompletionSource firstRequestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (Interlocked.Increment(ref requests) == 1)
            {
                firstRequestStarted.SetResult();
                await Task.Delay(Timeout.Infinite, call.ArgAt<CancellationToken>(1)).ConfigureAwait(false);
            }

            return "token";
        });
        FreeAgentClient client = new(provider, this.cache, this.httpClientFactory, this.loggerFactory);

        Task first = client.InitializeAndAuthorizeAsync(firstCallerCancellation.Token);
        await firstRequestStarted.Task;
        Task second = client.InitializeAndAuthorizeAsync();

        // Act
        await firstCallerCancellation.CancelAsync();

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => first);
        await second;
        client.IsInitialized.ShouldBeTrue();
        this.httpClientFactory.Received(1).CreateClient("FreeAgent");
        requests.ShouldBe(2);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache?.Dispose();
    }
}
