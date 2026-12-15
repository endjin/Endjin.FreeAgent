// <copyright file="InteractiveAuthenticationProviderTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;
using System.Text.Json;

using Endjin.FreeAgent.Client.OAuth2;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

// Some of these tests run an interactive login on a loopback port. Running them one at a time stops them racing
// each other for a port.
[TestClass]
[DoNotParallelize]
public class InteractiveAuthenticationProviderTests
{
    private const string TokenEndpointPath = "/v2/token_endpoint";

    private MemoryCache cache = null!;
    private TestHttpMessageHandler handler = null!;
    private int browserLaunches;

    [TestInitialize]
    public void Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new TestHttpMessageHandler();
        this.browserLaunches = 0;
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache.Dispose();
    }

    [TestMethod]
    [DataRow(HttpStatusCode.ServiceUnavailable)]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.RequestTimeout)]
    [DataRow(HttpStatusCode.TooManyRequests)]
    public async Task GetAccessTokenAsync_RefreshFailsWithTransientStatus_PropagatesWithoutOpeningBrowser(HttpStatusCode statusCode)
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, new HttpResponseMessage(statusCode));
        InteractiveAuthenticationProvider provider = this.CreateProvider(this.CreateHttpClientFactory());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token));

        // Assert
        exception.StatusCode.ShouldBe(statusCode);
        exception.IsRefreshTokenRejected.ShouldBeFalse();
        this.browserLaunches.ShouldBe(0);
        this.handler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Unauthorized, "invalid_client")]
    [DataRow(HttpStatusCode.BadRequest, "unauthorized_client")]
    [DataRow(HttpStatusCode.BadRequest, "unsupported_grant_type")]
    public async Task GetAccessTokenAsync_ClientConfigurationError_PropagatesWithoutOpeningBrowser(HttpStatusCode statusCode, string error)
    {
        // Arrange: the client ID or secret is wrong, so a login would fail its code exchange in the same way
        this.handler.SetupResponse(
            TokenEndpointPath,
            new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { error }), Encoding.UTF8, "application/json"),
            });
        InteractiveAuthenticationProvider provider = this.CreateProvider(this.CreateHttpClientFactory());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token));

        // Assert
        exception.Error.ShouldBe(error);
        exception.IsRefreshTokenRejected.ShouldBeFalse();
        this.browserLaunches.ShouldBe(0);
    }

    [TestMethod]
    public async Task GetAccessTokenAsync_RefreshFailsWithTransportException_PropagatesWithoutOpeningBrowser()
    {
        // Arrange
        HttpRequestException transportException = new("Simulated network failure");
        this.handler.OnRequest = _ => throw transportException;
        InteractiveAuthenticationProvider provider = this.CreateProvider(this.CreateHttpClientFactory());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token));

        // Assert
        exception.StatusCode.ShouldBeNull();
        exception.IsRefreshTokenRejected.ShouldBeFalse();
        exception.InnerException.ShouldBeSameAs(transportException);
        this.browserLaunches.ShouldBe(0);
    }

    [TestMethod]
    public async Task GetAccessTokenAsync_RefreshTimesOut_PropagatesWithoutOpeningBrowser()
    {
        // Arrange: the token endpoint never answers, so the HttpClient's own timeout ends the request
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new NeverRespondingHttpMessageHandler(), true)
        {
            Timeout = TimeSpan.FromMilliseconds(200),
        });
        InteractiveAuthenticationProvider provider = this.CreateProvider(factory);
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        Exception exception = await Should.ThrowAsync<Exception>(
            () => this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token));

        // Assert
        cancellation.IsCancellationRequested.ShouldBeFalse();
        (exception is FreeAgentTokenRefreshException { IsRefreshTokenRejected: true }).ShouldBeFalse();
        this.browserLaunches.ShouldBe(0);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"The refresh token is invalid"}""")]
    [DataRow(HttpStatusCode.Unauthorized, "")]
    public async Task GetAccessTokenAsync_RefreshTokenRejected_FallsBackToInteractiveLogin(HttpStatusCode statusCode, string body)
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            new HttpResponseMessage(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") },
            CreateTokenResponse("access-login", "refresh-login"));
        InteractiveAuthenticationProvider provider = this.CreateProvider(this.CreateHttpClientFactory());
        using LoopbackBrowser browser = new(CallbackState.Matching);
        provider.LoginHelper.BrowserLauncher = browser.Launch;
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        string accessToken = await this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token);
        await browser.WaitForCallbackAsync();

        // Assert
        accessToken.ShouldBe("access-login");
        browser.AuthorizationUrls.ShouldHaveSingleItem();
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(0)).ShouldContain("refresh_token=refresh-1");
        (await this.GetRequestBodyAsync(1)).ShouldContain("code=test-code");
    }

    [TestMethod]
    public async Task GetAccessTokenAsync_RefreshCancelled_ThrowsOperationCanceledWithoutOpeningBrowser()
    {
        // Arrange: the caller cancels while the token endpoint request is in flight
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new NeverRespondingHttpMessageHandler(cancellation.Cancel), true));
        InteractiveAuthenticationProvider provider = this.CreateProvider(factory);

        // Act
        Exception exception = await Should.ThrowAsync<Exception>(
            () => this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token));

        // Assert
        exception.ShouldBeAssignableTo<OperationCanceledException>();
        this.browserLaunches.ShouldBe(0);
    }

    [TestMethod]
    public async Task GetAccessTokenAsync_AfterPropagatedRefreshFailure_NextCallRefreshes()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            CreateTokenResponse("access-1", "refresh-2"));
        InteractiveAuthenticationProvider provider = this.CreateProvider(this.CreateHttpClientFactory());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        await Should.ThrowAsync<FreeAgentTokenRefreshException>(() => this.GetAccessTokenOnFreePortAsync(provider, cancellation.Token));
        Task<string> retry = provider.GetAccessTokenAsync(cancellationToken: cancellation.Token);
        Task completed = await Task.WhenAny(retry, Task.Delay(TimeSpan.FromSeconds(10)));

        // Assert
        completed.ShouldBeSameAs(retry, "The second call did not complete; the refresh lock was probably not released");
        (await retry).ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-1");
        this.browserLaunches.ShouldBe(0);
    }

    [TestMethod]
    public async Task GetAccessTokenAsync_CallbackRequestsTokens_GetsRefreshedTokenWithoutAnotherTokenRequest()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        InteractiveAuthenticationProvider provider = null!;
        string? forcedFromCallback = null;
        string? unforcedFromCallback = null;
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            async (_, cancellationToken) =>
            {
                forcedFromCallback = await provider.GetAccessTokenAsync(forceRefresh: true, cancellationToken);
                unforcedFromCallback = await provider.GetAccessTokenAsync(cancellationToken: cancellationToken);
            });
        provider = client.AuthenticationProvider.ShouldBeOfType<InteractiveAuthenticationProvider>();
        provider.LoginHelper.BrowserLauncher = _ =>
        {
            Interlocked.Increment(ref this.browserLaunches);
            throw new InvalidOperationException("Tests must not open a browser");
        };
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        string accessToken = await provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);

        // Assert
        accessToken.ShouldBe("access-1");
        forcedFromCallback.ShouldBe("access-1");
        unforcedFromCallback.ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledOnce();
        this.browserLaunches.ShouldBe(0);
    }

    private static HttpResponseMessage CreateTokenResponse(string accessToken, string refreshToken)
    {
        Dictionary<string, object> body = new()
        {
            ["access_token"] = accessToken,
            ["refresh_token"] = refreshToken,
            ["token_type"] = "bearer",
            ["expires_in"] = 3600,
        };

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
    }

    // Runs the request on a free port, so that if the provider wrongly starts an interactive login, its listener
    // starts and the browser launcher is called, rather than the login failing because port 5000 is in use.
    private Task<string> GetAccessTokenOnFreePortAsync(InteractiveAuthenticationProvider provider, CancellationToken cancellationToken)
    {
        return LoopbackLogin.RunOnFreePortAsync(port =>
        {
            provider.RedirectPort = port;
            return provider.GetAccessTokenAsync(cancellationToken: cancellationToken);
        });
    }

    private InteractiveAuthenticationProvider CreateProvider(IHttpClientFactory httpClientFactory)
    {
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            httpClientFactory,
            Substitute.For<ILoggerFactory>(),
            "refresh-1");
        InteractiveAuthenticationProvider provider = client.AuthenticationProvider.ShouldBeOfType<InteractiveAuthenticationProvider>();

        // Record any attempt to open a browser. The launcher throws, so a login that was started by mistake
        // waits for a callback that never comes, until the test's cancellation ends it.
        provider.LoginHelper.BrowserLauncher = _ =>
        {
            Interlocked.Increment(ref this.browserLaunches);
            throw new InvalidOperationException("Tests must not open a browser");
        };

        return provider;
    }

    private IHttpClientFactory CreateHttpClientFactory()
    {
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(this.handler, false));
        return factory;
    }

    private async Task<string> GetRequestBodyAsync(int index)
    {
        HttpRequestMessage request = this.handler.ReceivedRequests[index];
        request.Content.ShouldNotBeNull();
        return await request.Content!.ReadAsStringAsync();
    }

    /// <summary>
    /// A transport that never answers: each request waits until it is cancelled, by the caller or by the
    /// HttpClient's timeout. It calls an optional action when a request arrives.
    /// </summary>
    private sealed class NeverRespondingHttpMessageHandler(Action? onRequest = null) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onRequest?.Invoke();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable: the delay ends only by cancellation");
        }
    }
}
