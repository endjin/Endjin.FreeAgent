// <copyright file="AuthenticationProviderReentryTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that an <see cref="IAuthenticationProvider"/> that calls back into its own client fails with
/// <see cref="InvalidOperationException"/> instead of waiting for ever on the client's locks.
/// </summary>
[TestClass]
public class AuthenticationProviderReentryTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private MemoryCache cache = null!;
    private TestHttpMessageHandler handler = null!;
    private HttpClient httpClient = null!;
    private IHttpClientFactory httpClientFactory = null!;

    [TestInitialize]
    public void Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.handler);
        this.httpClientFactory = Substitute.For<IHttpClientFactory>();
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.handler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    public async Task InitializeAndAuthorizeAsync_ProviderCallsTheClient_ThrowsInvalidOperationException()
    {
        // Arrange
        FreeAgentClient client = null!;
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await client.InitializeAndAuthorizeAsync().ConfigureAwait(false);
            return "token";
        });
        client = new FreeAgentClient(provider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());

        // Act & Assert: without the check, the inner call waits for the lock the outer call holds.
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            client.InitializeAndAuthorizeAsync().WaitAsync(Timeout)).ConfigureAwait(false);
        exception.Message.ShouldContain("IAuthenticationProvider");
        client.IsInitialized.ShouldBeFalse();
    }

    [TestMethod]
    public async Task ResourceCall_ProviderCallsAResourceDuringInitialization_ThrowsInvalidOperationException()
    {
        // Arrange
        FreeAgentClient client = null!;
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await client.Contacts.GetByIdAsync("2").ConfigureAwait(false);
            return "token";
        });
        client = new FreeAgentClient(provider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());

        // Act & Assert
        await Should.ThrowAsync<InvalidOperationException>(client.Contacts.GetByIdAsync("1").WaitAsync(Timeout)).ConfigureAwait(false);
        this.handler.CallCount.ShouldBe(0);
    }

    [TestMethod]
    public async Task ResourceCall_ProviderCallsTheClientWhileRefreshingAfter401_ThrowsInvalidOperationException()
    {
        // Arrange: the first token is accepted for initialization, then every request gets 401.
        FreeAgentClient client = null!;
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(false, Arg.Any<CancellationToken>()).Returns("token");
        provider.GetAccessTokenAsync(true, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await client.Contacts.GetByIdAsync("2").ConfigureAwait(false);
            return "refreshed";
        });
        client = new FreeAgentClient(provider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());
        this.handler.Response = new HttpResponseMessage(HttpStatusCode.Unauthorized);

        // Act & Assert: without the check, the inner call's own 401 waits for the refresh lock the outer call holds.
        await Should.ThrowAsync<InvalidOperationException>(client.Contacts.GetByIdAsync("1").WaitAsync(Timeout)).ConfigureAwait(false);
        this.handler.CallCount.ShouldBe(1);
    }

    [TestMethod]
    public async Task InitializeAndAuthorizeAsync_ProviderCallsADifferentClient_Succeeds()
    {
        // Arrange: the check applies only to the client that is asking for the token.
        IAuthenticationProvider otherProvider = Substitute.For<IAuthenticationProvider>();
        otherProvider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns("other");
        FreeAgentClient otherClient = new(otherProvider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());

        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await otherClient.InitializeAndAuthorizeAsync().ConfigureAwait(false);
            return "token";
        });
        FreeAgentClient client = new(provider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());

        // Act
        await client.InitializeAndAuthorizeAsync().WaitAsync(Timeout).ConfigureAwait(false);

        // Assert
        client.IsInitialized.ShouldBeTrue();
        otherClient.IsInitialized.ShouldBeTrue();
    }

    [TestMethod]
    public async Task ResourceCall_AfterTheProviderReturns_IsNotTreatedAsReentry()
    {
        // Arrange: the flag must not leak from the provider call into the caller's later calls.
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns("token");
        FreeAgentClient client = new(provider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());
        this.handler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"contact":{"url":"https://api.freeagent.com/v2/contacts/1"}}""", System.Text.Encoding.UTF8, "application/json"),
        };

        // Act
        await client.InitializeAndAuthorizeAsync().ConfigureAwait(false);
        await client.Contacts.GetByIdAsync("1").ConfigureAwait(false);
        await client.Contacts.GetByIdAsync("2").ConfigureAwait(false);

        // Assert
        this.handler.CallCount.ShouldBe(2);
    }
}
