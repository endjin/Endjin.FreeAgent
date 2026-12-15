// <copyright file="AuthenticationProviderReentryTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;

using Endjin.FreeAgent.Domain;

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
        // The inner call is allowed to send its request; it fails when it needs the lock.
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            client.Contacts.GetByIdAsync("1").WaitAsync(Timeout)).ConfigureAwait(false);
        exception.Message.ShouldContain("token-refresh");
        this.handler.CallCount.ShouldBe(2);
    }

    [TestMethod]
    public async Task ResourceCall_ProviderCallsItsOwnClientAfterInitialization_ThrowsInvalidOperationException()
    {
        // Arrange: the first token initializes the client; every later token request calls the client, so
        // without the check each call would make another, for ever.
        int calls = 0;
        FreeAgentClient client = null!;
        client = this.CreateClient(new DelegateProvider(async (_, _) =>
        {
            if (Interlocked.Increment(ref calls) > 1)
            {
                await client.Contacts.GetByIdAsync("2").ConfigureAwait(false);
            }

            return "token";
        }));
        await client.InitializeAndAuthorizeAsync().ConfigureAwait(false);

        // Act & Assert
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            client.Contacts.GetByIdAsync("1").WaitAsync(Timeout)).ConfigureAwait(false);
        exception.Message.ShouldContain("one level deep");
        this.handler.CallCount.ShouldBe(0);
    }

    [TestMethod]
    public async Task ResourceCall_ProviderCallsTheClientOnceWhileRefreshingAfter401_Succeeds()
    {
        // Arrange: a provider like OAuth2Service with an OnRefreshTokenRotated callback that calls the client.
        // The token request that the callback's call makes returns the current token without calling back, so
        // nothing recurses, and the inner request does not need the refresh lock the outer call holds.
        bool inCallback = false;
        string current = "token";
        FreeAgentClient client = null!;
        client = this.CreateClient(new DelegateProvider(async (forceRefresh, _) =>
        {
            if (!forceRefresh || inCallback)
            {
                return current;
            }

            current = "refreshed";
            inCallback = true;
            try
            {
                await client.Contacts.GetByIdAsync("2").ConfigureAwait(false);
            }
            finally
            {
                inCallback = false;
            }

            return current;
        }));
        this.handler.SetupResponseSequence("/contacts/1", new HttpResponseMessage(HttpStatusCode.Unauthorized), ContactResponse("1"));
        this.handler.SetupResponse("/contacts/2", ContactResponse("2"));

        // Act
        Contact contact = await client.Contacts.GetByIdAsync("1").WaitAsync(Timeout).ConfigureAwait(false);

        // Assert
        contact.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/1"));
        this.handler.ReceivedRequests.Select(r => r.RequestUri!.AbsolutePath + " " + r.Headers.Authorization!.Parameter)
            .ShouldBe(["/v2/contacts/1 token", "/v2/contacts/2 refreshed", "/v2/contacts/1 refreshed"]);
    }

    [TestMethod]
    public async Task ResourceCall_WorkTheProviderStartedRunsAfterItReturns_Succeeds()
    {
        // Arrange: the provider starts work that calls the client only after the provider has returned. The work
        // inherits the provider's ExecutionContext, but it is not inside the provider call.
        FreeAgentClient client = null!;
        Task? background = null;
        TaskCompletionSource providerReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client = this.CreateClient(new DelegateProvider((_, _) =>
        {
            background ??= Task.Run(async () =>
            {
                await providerReturned.Task.ConfigureAwait(false);
                await client.Contacts.GetByIdAsync("2").ConfigureAwait(false);
            });
            return Task.FromResult("token");
        }));
        this.handler.Response = ContactResponse("1");
        await client.Contacts.GetByIdAsync("1").WaitAsync(Timeout).ConfigureAwait(false);

        // Act
        providerReturned.SetResult();

        // Assert
        await background!.WaitAsync(Timeout).ConfigureAwait(false);
        this.handler.CallCount.ShouldBe(2);
    }

    [TestMethod]
    public async Task ResourceCall_UnderAnExecutionContextTheProviderCaptured_Succeeds()
    {
        // Arrange
        ExecutionContext? captured = null;
        FreeAgentClient client = this.CreateClient(new DelegateProvider((_, _) =>
        {
            captured ??= ExecutionContext.Capture();
            return Task.FromResult("token");
        }));
        this.handler.Response = ContactResponse("1");
        await client.Contacts.GetByIdAsync("1").WaitAsync(Timeout).ConfigureAwait(false);

        // Act
        Task<Contact>? later = null;
        ExecutionContext.Run(captured!, _ => later = client.Contacts.GetByIdAsync("2"), null);
        await later!.WaitAsync(Timeout).ConfigureAwait(false);

        // Assert
        this.handler.CallCount.ShouldBe(2);
    }

    [TestMethod]
    public async Task ResourceCall_ProviderCallsADifferentClient_Succeeds()
    {
        // Arrange
        FreeAgentClient otherClient = this.CreateClient(new DelegateProvider((_, _) => Task.FromResult("other")));
        FreeAgentClient client = this.CreateClient(new DelegateProvider(async (_, _) =>
        {
            await otherClient.Contacts.GetByIdAsync("2").ConfigureAwait(false);
            return "token";
        }));
        this.handler.Response = ContactResponse("1");
        await client.InitializeAndAuthorizeAsync().ConfigureAwait(false);

        // Act
        await client.Contacts.GetByIdAsync("1").WaitAsync(Timeout).ConfigureAwait(false);

        // Assert: the other client sent its own request, with its own token, before this one.
        this.handler.ReceivedRequests[0].Headers.Authorization!.Parameter.ShouldBe("other");
        this.handler.LastRequest!.Headers.Authorization!.Parameter.ShouldBe("token");
    }

    private static HttpResponseMessage ContactResponse(string id) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$$"""{"contact":{"url":"https://api.freeagent.com/v2/contacts/{{{id}}}"}}""", System.Text.Encoding.UTF8, "application/json"),
    };

    private FreeAgentClient CreateClient(IAuthenticationProvider provider) =>
        new(provider, this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());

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

    private sealed class DelegateProvider(Func<bool, CancellationToken, Task<string>> getToken) : IAuthenticationProvider
    {
        public Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
            getToken(forceRefresh, cancellationToken);
    }
}
