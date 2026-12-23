// <copyright file="OAuth2ServiceTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;
using System.Text.Json;

using Endjin.FreeAgent.Client.OAuth2;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class OAuth2ServiceTests
{
    private const string TokenEndpointPath = "/v2/token_endpoint";

    private MemoryCache cache = null!;
    private TestHttpMessageHandler handler = null!;
    private List<string> rotatedTokens = null!;

    [TestInitialize]
    public void Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new TestHttpMessageHandler();
        this.rotatedTokens = [];
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache.Dispose();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_ResponseHasNewRefreshToken_InvokesCallbackOnceWithNewToken()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        OAuth2Service service = this.CreateService("refresh-1", this.RecordRotation);

        // Act
        string accessToken = await service.RefreshAccessTokenAsync();

        // Assert
        accessToken.ShouldBe("access-1");
        this.rotatedTokens.ShouldBe(["refresh-2"]);
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_ResponseHasSameRefreshToken_DoesNotInvokeCallback()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-1"));
        OAuth2Service service = this.CreateService("refresh-1", this.RecordRotation);

        // Act
        await service.RefreshAccessTokenAsync();

        // Assert
        this.rotatedTokens.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_ResponseHasNoRefreshToken_DoesNotInvokeCallback()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", null));
        OAuth2Service service = this.CreateService("refresh-1", this.RecordRotation);

        // Act
        await service.RefreshAccessTokenAsync();

        // Assert
        this.rotatedTokens.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_TokenPassedExplicitlyAndRotated_InvokesCallback()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        OAuth2Service service = this.CreateService(null, this.RecordRotation);

        // Act
        await service.RefreshAccessTokenAsync("refresh-1");

        // Assert
        this.rotatedTokens.ShouldBe(["refresh-2"]);
        (await this.GetRequestBodyAsync(0)).ShouldContain("refresh_token=refresh-1");
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_AfterRotation_NextRefreshSendsRotatedToken()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        OAuth2Service service = this.CreateService("refresh-1", this.RecordRotation);

        // Act
        await service.RefreshAccessTokenAsync();
        service.ClearTokenCache();
        string secondAccessToken = await service.RefreshAccessTokenAsync();

        // Assert
        secondAccessToken.ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(0)).ShouldContain("refresh_token=refresh-1");
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
        this.rotatedTokens.ShouldBe(["refresh-2", "refresh-3"]);
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_CallbackThrows_ExceptionPropagatesAndNewTokenIsCached()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        InvalidOperationException callbackException = new("Could not store the refresh token");
        OAuth2Service service = this.CreateService("refresh-1", (_, _) => throw callbackException);

        // Act
        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() => service.RefreshAccessTokenAsync());
        string cachedAccessToken = await service.GetAccessTokenAsync();

        // Assert
        thrown.ShouldBeSameAs(callbackException);
        cachedAccessToken.ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_CallbackSuppliesRotatedToken_DoesNotRotateAgain()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        OAuth2Service service = null!;
        string? tokenFromCallback = null;
        service = this.CreateService(
            "refresh-1",
            async (newRefreshToken, cancellationToken) =>
            {
                if (newRefreshToken == "refresh-2")
                {
                    tokenFromCallback = await service.RefreshAccessTokenAsync(newRefreshToken, cancellationToken);
                    await Should.ThrowAsync<InvalidOperationException>(
                        () => service.RefreshAccessTokenAsync("different-token", cancellationToken));
                }

                await this.RecordRotation(newRefreshToken, cancellationToken);
            });

        // Act
        Task<string> refresh = service.RefreshAccessTokenAsync();
        Task completed = await Task.WhenAny(refresh, Task.Delay(TimeSpan.FromSeconds(10)));

        // Assert
        completed.ShouldBeSameAs(refresh, "The refresh did not complete; the refresh from the callback probably waited for the lock that the callback's refresh holds");
        (await refresh).ShouldBe("access-1");
        tokenFromCallback.ShouldBe("access-1");
        this.rotatedTokens.ShouldBe(["refresh-2"]);
        this.handler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task OAuth2AuthenticationProvider_ForcedRefreshWhileACallbackIsStoringTheLastRotation_ReportsTheTokensInOrder()
    {
        // Arrange: the first refresh rotates to refresh-2, and its callback is slow to store it. A second forced
        // refresh starts meanwhile. If it rotated to refresh-3 and its callback stored that first, the first callback
        // would then overwrite storage with refresh-2, which the server no longer accepts.
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        TaskCompletionSource firstCallbackStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondCallbackFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondRefreshWaiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string? stored = null;
        OAuth2AuthenticationProvider provider = new(this.CreateService(
            "refresh-1",
            async (newRefreshToken, cancellationToken) =>
            {
                if (newRefreshToken == "refresh-2")
                {
                    firstCallbackStarted.SetResult();

                    // Finish storing only once the second refresh has either finished storing its own token, or is
                    // waiting without having asked the token endpoint for one.
                    await Task.WhenAny(secondCallbackFinished.Task, secondRefreshWaiting.Task).WaitAsync(cancellationToken);
                }

                await this.RecordRotation(newRefreshToken, cancellationToken);
                stored = newRefreshToken;

                if (newRefreshToken == "refresh-3")
                {
                    secondCallbackFinished.SetResult();
                }
            }));
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        Task<string> first = provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        await firstCallbackStarted.Task.WaitAsync(cancellation.Token);
        Task<string> second = provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        if (this.handler.CallCount == 1 && !second.IsCompleted)
        {
            secondRefreshWaiting.SetResult();
        }

        string[] accessTokens = await Task.WhenAll(first, second);

        // Assert
        accessTokens.ShouldBe(["access-1", "access-2"]);
        this.rotatedTokens.ShouldBe(["refresh-2", "refresh-3"]);
        stored.ShouldBe("refresh-3");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
    }

    [TestMethod]
    public async Task OAuth2AuthenticationProvider_ForcedRefreshWithUnexpiredCachedToken_RefreshesAndReturnsNewToken()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-1"),
            CreateTokenResponse("access-2", "refresh-1"));
        OAuth2AuthenticationProvider provider = new(this.CreateService("refresh-1", null));
        string firstAccessToken = await provider.GetAccessTokenAsync();

        // Act: the server rejected access-1, which has not expired
        string secondAccessToken = await provider.GetAccessTokenAsync(forceRefresh: true);

        // Assert
        firstAccessToken.ShouldBe("access-1");
        secondAccessToken.ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await provider.GetAccessTokenAsync()).ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task OAuth2AuthenticationProvider_ConcurrentForcedRefreshesForSameToken_MakeOneRequest()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-1"),
            CreateTokenResponse("access-2", "refresh-1"),
            CreateTokenResponse("access-3", "refresh-1"));
        OAuth2AuthenticationProvider provider = new(this.CreateService("refresh-1", null));
        await provider.GetAccessTokenAsync();
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));
        using ManualResetEventSlim forcedRequestStarted = new();
        using ManualResetEventSlim releaseForcedRequest = new();
        this.handler.OnRequest = _ =>
        {
            forcedRequestStarted.Set();
            releaseForcedRequest.Wait(TimeSpan.FromSeconds(10));
        };

        // Act: the second forced refresh for access-1 starts while the first one's request is in flight
        Task<string> first = Task.Run(() => provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token));
        forcedRequestStarted.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        Task<string> second = provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        releaseForcedRequest.Set();
        string[] accessTokens = await Task.WhenAll(first, second);

        // Assert
        accessTokens.ShouldBe(["access-2", "access-2"]);
        this.handler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_InvalidGrant_ThrowsTokenRefreshExceptionWithDetailsAndNoToken()
    {
        // Arrange
        this.handler.SetupResponse(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(
                    """{"error":"invalid_grant","error_description":"The refresh token is invalid"}""",
                    Encoding.UTF8,
                    "application/json"),
            });
        OAuth2Service service = this.CreateService("refresh-secret-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.ShouldBeAssignableTo<InvalidOperationException>();
        exception.Message.ShouldBe("Failed to refresh token: invalid_grant - The refresh token is invalid");
        exception.Message.ShouldNotContain("refresh-secret-1");
        exception.Error.ShouldBe("invalid_grant");
        exception.ErrorDescription.ShouldBe("The refresh token is invalid");
        exception.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        exception.IsRefreshTokenRejected.ShouldBeTrue();
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest, true)]
    [DataRow(HttpStatusCode.Unauthorized, true)]
    [DataRow(HttpStatusCode.Forbidden, true)]
    [DataRow(HttpStatusCode.NotFound, true)]
    [DataRow(HttpStatusCode.RequestTimeout, false)]
    [DataRow(HttpStatusCode.TooManyRequests, false)]
    [DataRow(HttpStatusCode.InternalServerError, false)]
    [DataRow(HttpStatusCode.BadGateway, false)]
    [DataRow(HttpStatusCode.ServiceUnavailable, false)]
    public async Task RefreshAccessTokenAsync_ErrorStatus_SetsIsRefreshTokenRejectedOnlyForPermanentClientErrors(HttpStatusCode statusCode, bool expectedRejected)
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, new HttpResponseMessage(statusCode));
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.StatusCode.ShouldBe(statusCode);
        exception.IsRefreshTokenRejected.ShouldBe(expectedRejected);
    }

    [TestMethod]
    [DataRow("invalid_client", HttpStatusCode.Unauthorized)]
    [DataRow("invalid_client", HttpStatusCode.BadRequest)]
    [DataRow("unauthorized_client", HttpStatusCode.BadRequest)]
    [DataRow("unsupported_grant_type", HttpStatusCode.BadRequest)]
    public async Task RefreshAccessTokenAsync_ClientConfigurationError_IsNotRefreshTokenRejected(string error, HttpStatusCode statusCode)
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateErrorResponse(statusCode, error));
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.Error.ShouldBe(error);
        exception.StatusCode.ShouldBe(statusCode);
        exception.IsRefreshTokenRejected.ShouldBeFalse();
    }

    [TestMethod]
    [DataRow("invalid_grant", HttpStatusCode.BadRequest)]
    [DataRow("invalid_scope", HttpStatusCode.BadRequest)]
    [DataRow("some_unknown_error", HttpStatusCode.BadRequest)]
    [DataRow("invalid_grant", HttpStatusCode.Unauthorized)]
    public async Task RefreshAccessTokenAsync_OtherClientErrorCode_IsRefreshTokenRejected(string error, HttpStatusCode statusCode)
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateErrorResponse(statusCode, error));
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.Error.ShouldBe(error);
        exception.IsRefreshTokenRejected.ShouldBeTrue();
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest, """["invalid_grant"]""", "Array")]
    [DataRow(HttpStatusCode.BadRequest, "\"invalid_grant\"", "String")]
    [DataRow(HttpStatusCode.BadRequest, "42", "Number")]
    [DataRow(HttpStatusCode.Unauthorized, """["invalid_client"]""", "Array")]
    [DataRow(HttpStatusCode.Unauthorized, "\"unauthorized\"", "String")]
    [DataRow(HttpStatusCode.Unauthorized, "401", "Number")]
    [DataRow(HttpStatusCode.OK, "[]", "Array")]
    public async Task RefreshAccessTokenAsync_JsonBodyIsNotObject_ThrowsTokenRefreshExceptionWithoutStatusCode(HttpStatusCode statusCode, string body, string valueKind)
    {
        // Arrange
        this.handler.SetupResponse(
            TokenEndpointPath,
            new HttpResponseMessage(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        OAuth2Service service = this.CreateService("refresh-1", this.RecordRotation);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.StatusCode.ShouldBeNull();
        exception.IsRefreshTokenRejected.ShouldBeFalse();
        exception.Error.ShouldBe($"The token endpoint returned a JSON {valueKind} instead of an object");
        exception.Message.ShouldNotContain("refresh-1");
        this.rotatedTokens.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_BadRequestWithHtmlBody_HasNoStatusCodeAndIsNotRefreshTokenRejected()
    {
        // Arrange: a 400 body that is not JSON cannot be read as an OAuth response at all, so the failure is
        // treated like a transport failure, not a rejected token.
        this.handler.SetupResponse(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("<html><body>Bad request</body></html>", Encoding.UTF8, "text/html"),
            });
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.StatusCode.ShouldBeNull();
        exception.IsRefreshTokenRejected.ShouldBeFalse();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_ForbiddenWithHtmlBody_KeepsStatusCodeAndIsRefreshTokenRejected()
    {
        // Arrange: a 403 HTML page has no OAuth error code, so only its status counts, and any 4xx other than
        // 408 or 429 is a rejection.
        this.handler.SetupResponse(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("<html><body>Forbidden</body></html>", Encoding.UTF8, "text/html"),
            });
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        exception.IsRefreshTokenRejected.ShouldBeTrue();
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_ResponseHasRefreshTokenButNoAccessToken_ThrowsAndDoesNotAdoptRefreshToken()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"refresh_token":"refresh-2","token_type":"bearer","expires_in":3600}""",
                    Encoding.UTF8,
                    "application/json"),
            },
            CreateTokenResponse("access-2", "refresh-3"));
        OAuth2Service service = this.CreateService("refresh-1", this.RecordRotation);

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(() => service.RefreshAccessTokenAsync());
        string accessToken = await service.RefreshAccessTokenAsync();

        // Assert
        exception.Message.ShouldBe("No access token in response");
        accessToken.ShouldBe("access-2");
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-1");
        this.rotatedTokens.ShouldBe(["refresh-3"]);
    }

    [TestMethod]
    public async Task ExchangeAuthorizationCodeAsync_ResponseHasRefreshTokenButNoAccessToken_ThrowsAndDoesNotAdoptRefreshToken()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"refresh_token":"refresh-2","token_type":"bearer","expires_in":3600}""",
                    Encoding.UTF8,
                    "application/json"),
            },
            CreateTokenResponse("access-2", null));
        OAuth2Options options = new OAuth2OptionsBuilder()
            .WithRefreshToken("refresh-1")
            .WithRedirectUri("http://localhost:5000/callback")
            .Build();
        OAuth2Service service = new(options, new HttpClient(this.handler, false), this.cache, Substitute.For<ILogger<OAuth2Service>>());

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            () => service.ExchangeAuthorizationCodeAsync("test-code"));
        string accessToken = await service.RefreshAccessTokenAsync();

        // Assert
        exception.Message.ShouldBe("No access token in response");
        accessToken.ShouldBe("access-2");
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-1");
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_HttpClientTimesOut_ThrowsTokenRefreshExceptionWithInnerException()
    {
        // Arrange: the token endpoint never answers, so the HttpClient's own timeout ends the request
        CancellingHttpMessageHandler neverResponding = new(() => { });
        HttpClient httpClient = new(neverResponding, true) { Timeout = TimeSpan.FromMilliseconds(200) };
        OAuth2Options options = new OAuth2OptionsBuilder().WithRefreshToken("refresh-1").Build();
        OAuth2Service service = new(options, httpClient, this.cache, Substitute.For<ILogger<OAuth2Service>>());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync(cancellationToken: cancellation.Token));

        // Assert
        cancellation.IsCancellationRequested.ShouldBeFalse();
        exception.StatusCode.ShouldBeNull();
        exception.IsRefreshTokenRejected.ShouldBeFalse();
        OperationCanceledException inner = exception.InnerException.ShouldBeAssignableTo<OperationCanceledException>()!;
        inner.InnerException.ShouldBeOfType<TimeoutException>();
        exception.Message.ShouldNotContain("refresh-1");
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_CallerCancels_ThrowsOperationCanceled()
    {
        // Arrange: the caller cancels while the token endpoint request is in flight
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));
        CancellingHttpMessageHandler cancellingHandler = new(cancellation.Cancel);
        OAuth2Options options = new OAuth2OptionsBuilder().WithRefreshToken("refresh-1").Build();
        OAuth2Service service = new(options, new HttpClient(cancellingHandler, true), this.cache, Substitute.For<ILogger<OAuth2Service>>());

        // Act
        Exception exception = await Should.ThrowAsync<Exception>(
            () => service.RefreshAccessTokenAsync(cancellationToken: cancellation.Token));

        // Assert
        exception.ShouldBeAssignableTo<OperationCanceledException>();
        exception.ShouldNotBeAssignableTo<FreeAgentTokenRefreshException>();
        cancellingHandler.CallCount.ShouldBe(1);
    }

    [TestMethod]
    public async Task RefreshAccessTokenAsync_TransportFails_ThrowsTokenRefreshExceptionWithoutStatusCode()
    {
        // Arrange
        HttpRequestException transportException = new("Simulated network failure");
        this.handler.OnRequest = _ => throw transportException;
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        FreeAgentTokenRefreshException exception = await Should.ThrowAsync<FreeAgentTokenRefreshException>(
            () => service.RefreshAccessTokenAsync());

        // Assert
        exception.StatusCode.ShouldBeNull();
        exception.IsRefreshTokenRejected.ShouldBeFalse();
        exception.InnerException.ShouldBeSameAs(transportException);
        exception.Message.ShouldStartWith("Failed to refresh token: ");
    }

    [TestMethod]
    public async Task GetAccessTokenAsync_UnexpiredCachedToken_ReturnsItWithoutRefreshing()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-1"),
            CreateTokenResponse("access-2", "refresh-1"));
        OAuth2Service service = this.CreateService("refresh-1", null);

        // Act
        string first = await service.GetAccessTokenAsync();
        string second = await service.GetAccessTokenAsync();

        // Assert
        first.ShouldBe("access-1");
        second.ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task FreeAgentClient_OptionsWithCallback_CallbackReceivesRotatedRefreshToken()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        FreeAgentOptions options = new FreeAgentOptionsBuilder().Build();
        options.RefreshToken = "refresh-1";
        options.OnRefreshTokenRotated = this.RecordRotation;
        FreeAgentClient client = new(options, this.cache, this.CreateHttpClientFactory(), Substitute.For<ILoggerFactory>());

        // Act
        await client.InitializeAndAuthorizeAsync();

        // Assert
        this.rotatedTokens.ShouldBe(["refresh-2"]);
        (await this.GetRequestBodyAsync(0)).ShouldContain("refresh_token=refresh-1");
    }

    [TestMethod]
    public async Task FreeAgentClient_GetAfter401_RotationSaveFailureIsNotRetried()
    {
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-1"),
            CreateTokenResponse("access-2", "refresh-2"));
        this.handler.SetupResponseSequence("/v2/users", new HttpResponseMessage(HttpStatusCode.Unauthorized), new HttpResponseMessage(HttpStatusCode.OK));
        HttpRequestException failure = new("Could not save the rotated token");
        FreeAgentOptions options = new FreeAgentOptionsBuilder().Build();
        options.RefreshToken = "refresh-1";
        options.OnRefreshTokenRotated = (_, _) => throw failure;
        FreeAgentClient client = new(options, this.cache, this.CreateHttpClientFactory(), Substitute.For<ILoggerFactory>())
        {
            RetryStrategyFactory = () => new Corvus.Retry.Strategies.Count(3),
        };

        HttpRequestException thrown = await Should.ThrowAsync<HttpRequestException>(
            () => client.GetAsync(new Uri(options.ApiBaseUrl, "/v2/users"), CancellationToken.None));

        thrown.ShouldBeSameAs(failure);
        this.handler.ReceivedRequests.Count(request => request.Method == HttpMethod.Get).ShouldBe(1);
    }

    [TestMethod]
    public async Task FreeAgentClient_CallbackRequestsTokens_GetsRefreshedTokenWithoutAnotherTokenRequest()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        FreeAgentClient client = null!;
        string? forcedFromCallback = null;
        string? unforcedFromCallback = null;
        FreeAgentOptions options = new FreeAgentOptionsBuilder().Build();
        options.RefreshToken = "refresh-1";
        options.OnRefreshTokenRotated = async (newRefreshToken, cancellationToken) =>
        {
            await this.RecordRotation(newRefreshToken, cancellationToken);
            forcedFromCallback = await client.AuthenticationProvider!.GetAccessTokenAsync(forceRefresh: true, cancellationToken);
            unforcedFromCallback = await client.AuthenticationProvider!.GetAccessTokenAsync(cancellationToken: cancellationToken);
        };
        client = new FreeAgentClient(options, this.cache, this.CreateHttpClientFactory(), Substitute.For<ILoggerFactory>());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        string accessToken = await client.AuthenticationProvider!.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);

        // Assert
        accessToken.ShouldBe("access-1");
        forcedFromCallback.ShouldBe("access-1");
        unforcedFromCallback.ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledOnce();
        this.rotatedTokens.ShouldBe(["refresh-2"]);
    }

    [TestMethod]
    public async Task FreeAgentClient_WorkStartedByCallbackForcesRefreshAfterCallbackReturned_Refreshes()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        FreeAgentClient client = null!;
        TaskCompletionSource callbackReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string>? backgroundWork = null;
        FreeAgentOptions options = new FreeAgentOptionsBuilder().Build();
        options.RefreshToken = "refresh-1";
        options.OnRefreshTokenRotated = async (newRefreshToken, cancellationToken) =>
        {
            await this.RecordRotation(newRefreshToken, cancellationToken);

            // This work inherits the callback's execution context, but asks for a token only after the callback has returned
            backgroundWork ??= Task.Run(async () =>
            {
                await callbackReturned.Task;
                return await client.AuthenticationProvider!.GetAccessTokenAsync(forceRefresh: true, CancellationToken.None);
            });
        };
        client = new FreeAgentClient(options, this.cache, this.CreateHttpClientFactory(), Substitute.For<ILoggerFactory>());
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        string firstAccessToken = await client.AuthenticationProvider!.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        callbackReturned.SetResult();
        Task<string> started = backgroundWork ?? throw new InvalidOperationException("The callback did not start the background work");
        string backgroundAccessToken = await started.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        firstAccessToken.ShouldBe("access-1");
        backgroundAccessToken.ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
        this.rotatedTokens.ShouldBe(["refresh-2", "refresh-3"]);
    }

    [TestMethod]
    public async Task CreateInteractive_RefreshTokenRotated_CallbackReceivesTokenAndNextRefreshSendsIt()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            this.RecordRotation);
        InteractiveAuthenticationProvider provider = GetProviderWithoutBrowser(client);
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        string firstAccessToken = await provider.GetAccessTokenAsync(cancellationToken: cancellation.Token);
        string secondAccessToken = await provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);

        // Assert
        firstAccessToken.ShouldBe("access-1");
        secondAccessToken.ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(0)).ShouldContain("refresh_token=refresh-1");
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
        this.rotatedTokens.ShouldBe(["refresh-2", "refresh-3"]);
    }

    [TestMethod]
    public async Task CreateInteractive_WithoutCallbackAndRefreshTokenRotated_NextRefreshSendsRotatedToken()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1");
        InteractiveAuthenticationProvider provider = GetProviderWithoutBrowser(client);
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        await provider.GetAccessTokenAsync(cancellationToken: cancellation.Token);
        await provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);

        // Assert
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
    }

    [TestMethod]
    public async Task CreateInteractive_CallbackThrows_ExceptionPropagatesWithoutInteractiveLogin()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        InvalidOperationException callbackException = new("Could not store the refresh token");
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            (_, _) => throw callbackException);
        InteractiveAuthenticationProvider provider = GetProviderWithoutBrowser(client);
        bool browserLaunched = false;
        provider.LoginHelper.BrowserLauncher = _ =>
        {
            browserLaunched = true;
            throw new InvalidOperationException("Tests must not open a browser");
        };
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => provider.GetAccessTokenAsync(cancellationToken: cancellation.Token));

        // Assert
        thrown.ShouldBeSameAs(callbackException);
        browserLaunched.ShouldBeFalse();
    }

    [TestMethod]
    public async Task CreateInteractive_ConcurrentForcedRefreshes_RefreshOnceAndReportTokensInOrder()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            this.RecordRotation);
        InteractiveAuthenticationProvider provider = GetProviderWithoutBrowser(client);
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));
        using ManualResetEventSlim firstRequestStarted = new();
        using ManualResetEventSlim releaseFirstRequest = new();
        this.handler.OnRequest = _ =>
        {
            firstRequestStarted.Set();
            releaseFirstRequest.Wait(TimeSpan.FromSeconds(10));
        };

        // Act: the second forced refresh starts while the first one's request is in flight
        Task<string> first = Task.Run(() => provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token));
        firstRequestStarted.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        Task<string> second = provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        releaseFirstRequest.Set();
        string[] accessTokens = await Task.WhenAll(first, second);

        // A later forced refresh must send the latest refresh token
        string thirdAccessToken = await provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);

        // Assert
        accessTokens.ShouldBe(["access-1", "access-1"]);
        thirdAccessToken.ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(0)).ShouldContain("refresh_token=refresh-1");
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
        this.rotatedTokens.ShouldBe(["refresh-2", "refresh-3"]);
    }

    [TestMethod]
    public async Task CreateInteractive_CallbackForcesAnotherRefresh_DoesNotDeadlock()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        InteractiveAuthenticationProvider provider = null!;
        string? tokenFromCallback = null;
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            async (newRefreshToken, cancellationToken) =>
            {
                await this.RecordRotation(newRefreshToken, cancellationToken);
                tokenFromCallback = await provider.GetAccessTokenAsync(forceRefresh: true, cancellationToken);
            });
        provider = GetProviderWithoutBrowser(client);
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        Task<string> refresh = provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        Task completed = await Task.WhenAny(refresh, Task.Delay(TimeSpan.FromSeconds(10)));

        // Assert
        completed.ShouldBeSameAs(refresh, "The refresh did not complete; the callback probably waited for the provider's refresh lock");
        (await refresh).ShouldBe("access-1");
        tokenFromCallback.ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledOnce();
        this.rotatedTokens.ShouldBe(["refresh-2"]);
    }

    [TestMethod]
    public async Task CreateInteractive_WorkStartedByCallbackForcesRefreshAfterCallbackReturned_Refreshes()
    {
        // Arrange
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-3"));
        InteractiveAuthenticationProvider provider = null!;
        TaskCompletionSource callbackReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string>? backgroundWork = null;
        int callbackCount = 0;
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            async (newRefreshToken, cancellationToken) =>
            {
                await this.RecordRotation(newRefreshToken, cancellationToken);
                if (Interlocked.Increment(ref callbackCount) == 1)
                {
                    // This work inherits the callback's execution context, but asks for a token only after the callback has returned
                    backgroundWork = Task.Run(async () =>
                    {
                        await callbackReturned.Task;
                        return await provider.GetAccessTokenAsync(forceRefresh: true, CancellationToken.None);
                    });
                }
            });
        provider = GetProviderWithoutBrowser(client);
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(10));

        // Act
        string firstAccessToken = await provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token);
        callbackReturned.SetResult();
        Task<string> started = backgroundWork ?? throw new InvalidOperationException("The callback did not start the background work");
        string backgroundAccessToken = await started.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        firstAccessToken.ShouldBe("access-1");
        backgroundAccessToken.ShouldBe("access-2");
        this.handler.ShouldHaveBeenCalledTimes(2);
        (await this.GetRequestBodyAsync(1)).ShouldContain("refresh_token=refresh-2");
        this.rotatedTokens.ShouldBe(["refresh-2", "refresh-3"]);
    }

    [TestMethod]
    public async Task CreateInteractive_RefreshCancelled_ThrowsOperationCanceledWithoutOpeningBrowser()
    {
        // Arrange: the token endpoint request is cancelled while it is in flight
        using CancellationTokenSource cancellation = new();
        CancellingHttpMessageHandler cancellingHandler = new(cancellation.Cancel);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(cancellingHandler, false));
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            factory,
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            this.RecordRotation);
        InteractiveAuthenticationProvider provider = client.AuthenticationProvider.ShouldBeOfType<InteractiveAuthenticationProvider>();
        int browserLaunches = 0;
        provider.LoginHelper.BrowserLauncher = _ => Interlocked.Increment(ref browserLaunches);

        // Act & Assert
        Exception exception = await Should.ThrowAsync<Exception>(
            () => provider.GetAccessTokenAsync(forceRefresh: true, cancellation.Token));
        exception.ShouldBeAssignableTo<OperationCanceledException>();
        cancellingHandler.CallCount.ShouldBe(1);
        browserLaunches.ShouldBe(0);
        this.rotatedTokens.ShouldBeEmpty();
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task CreateInteractive_InteractiveLoginCompletes_CallbackReceivesRefreshTokenFromLogin()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-login", "refresh-login"));
        FreeAgentClient client = FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            null,
            this.RecordRotation);
        InteractiveAuthenticationProvider provider = client.AuthenticationProvider.ShouldBeOfType<InteractiveAuthenticationProvider>();
        using LoopbackBrowser browser = new(CallbackState.Matching);
        provider.LoginHelper.BrowserLauncher = browser.Launch;
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));

        // Act
        string accessToken = await LoopbackLogin.RunOnFreePortAsync(port =>
        {
            provider.RedirectPort = port;
            return provider.GetAccessTokenAsync(cancellationToken: cancellation.Token);
        });
        await browser.WaitForCallbackAsync();

        // Assert
        accessToken.ShouldBe("access-login");
        browser.AuthorizationUrls.ShouldHaveSingleItem();
        this.handler.ShouldHaveBeenCalledOnce();
        (await this.GetRequestBodyAsync(0)).ShouldContain("code=test-code");
        this.rotatedTokens.ShouldBe(["refresh-login"]);
    }

    [TestMethod]
    public void CreateInteractive_NullCallback_ThrowsArgumentNullException()
    {
        // Act & Assert
        Should.Throw<ArgumentNullException>(() => FreeAgentClient.CreateInteractive(
            "client-id",
            "client-secret",
            false,
            this.cache,
            this.CreateHttpClientFactory(),
            Substitute.For<ILoggerFactory>(),
            "refresh-1",
            null!));
    }

    private static InteractiveAuthenticationProvider GetProviderWithoutBrowser(FreeAgentClient client)
    {
        InteractiveAuthenticationProvider provider = client.AuthenticationProvider.ShouldBeOfType<InteractiveAuthenticationProvider>();

        // If the authorization server rejects the refresh token, or there is none, the provider falls back to an
        // interactive login; make sure that cannot open a browser.
        provider.LoginHelper.BrowserLauncher = _ => throw new InvalidOperationException("Tests must not open a browser");
        return provider;
    }

    private static HttpResponseMessage CreateTokenResponse(string accessToken, string? refreshToken)
    {
        Dictionary<string, object> body = new()
        {
            ["access_token"] = accessToken,
            ["token_type"] = "bearer",
            ["expires_in"] = 3600,
        };

        if (refreshToken != null)
        {
            body["refresh_token"] = refreshToken;
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
    }

    private static HttpResponseMessage CreateErrorResponse(HttpStatusCode statusCode, string error)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { error }), Encoding.UTF8, "application/json"),
        };
    }

    private Task RecordRotation(string refreshToken, CancellationToken cancellationToken)
    {
        lock (this.rotatedTokens)
        {
            this.rotatedTokens.Add(refreshToken);
        }

        return Task.CompletedTask;
    }

    private OAuth2Service CreateService(string? refreshToken, Func<string, CancellationToken, Task>? onRefreshTokenRotated)
    {
        OAuth2Options options = new OAuth2OptionsBuilder()
            .WithRefreshToken(refreshToken)
            .Build() with
        {
            OnRefreshTokenRotated = onRefreshTokenRotated,
        };

        return new OAuth2Service(options, new HttpClient(this.handler, false), this.cache, Substitute.For<ILogger<OAuth2Service>>());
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
    /// A transport that cancels the caller's token when a request arrives, then waits, as a real transport
    /// does, until the cancellation reaches it.
    /// </summary>
    private sealed class CancellingHttpMessageHandler(Action cancel) : HttpMessageHandler
    {
        private int callCount;

        public int CallCount => Volatile.Read(ref this.callCount);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this.callCount);
            cancel();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable: the delay ends only by cancellation");
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RotatedRefreshToken_CallerCancelsDuringTheCallback_IsStillStored(bool interactive)
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        TaskCompletionSource callbackStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseCallback = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<bool, CancellationToken, Task<string>> getToken = this.CreateTokenSource(interactive, async (newRefreshToken, cancellationToken) =>
        {
            callbackStarted.SetResult();
            await releaseCallback.Task.WaitAsync(cancellationToken);
            stored.SetResult(newRefreshToken);
        });
        using CancellationTokenSource caller = new();

        // Act: the caller stops waiting at once, although the callback has not finished.
        Task<string> request = getToken(true, caller.Token);
        await callbackStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await caller.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => request.WaitAsync(TimeSpan.FromSeconds(10)));
        releaseCallback.SetResult();

        // Assert
        (await stored.Task.WaitAsync(TimeSpan.FromSeconds(10))).ShouldBe("refresh-2");
        (await getToken(false, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10))).ShouldBe("access-1");
        this.handler.ShouldHaveBeenCalledTimes(1);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RotatedRefreshToken_CallbackFails_IsReportedAgainAfterTheNextRefresh(bool interactive)
    {
        // Arrange: the second refresh does not rotate the token.
        this.handler.SetupResponseSequence(
            TokenEndpointPath,
            CreateTokenResponse("access-1", "refresh-2"),
            CreateTokenResponse("access-2", "refresh-2"),
            CreateTokenResponse("access-3", "refresh-2"));
        List<string> reported = [];
        Func<bool, CancellationToken, Task<string>> getToken = this.CreateTokenSource(interactive, (newRefreshToken, _) =>
        {
            reported.Add(newRefreshToken);
            return reported.Count == 1 ? throw new IOException("The store is not available.") : Task.CompletedTask;
        });

        // Act
        await Should.ThrowAsync<IOException>(() => getToken(true, CancellationToken.None));
        await getToken(true, CancellationToken.None);
        await getToken(true, CancellationToken.None);

        // Assert: reported again once, and not after it has been handled.
        reported.ShouldBe(["refresh-2", "refresh-2"]);
    }

    [TestMethod]
    public async Task RefreshTokenCallback_ExceedsTheTimeLimit_ThrowsTimeoutNotCancellation()
    {
        // Act and assert
        await Should.ThrowAsync<TimeoutException>(() => RefreshTokenCallback.InvokeAsync(
            (_, cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken), "refresh-2", TimeSpan.FromMilliseconds(20)));
    }

    private Func<bool, CancellationToken, Task<string>> CreateTokenSource(bool interactive, Func<string, CancellationToken, Task> callback)
    {
        if (!interactive)
        {
            return new OAuth2AuthenticationProvider(this.CreateService("refresh-1", callback)).GetAccessTokenAsync;
        }

        InteractiveAuthenticationProvider? provider = null;
        OAuth2Service service = this.CreateService("refresh-1", (token, cancellationToken) => provider!.HandleRefreshTokenRotatedAsync(token, cancellationToken));
        InteractiveLoginHelper loginHelper = new(new OAuth2OptionsBuilder().Build(), new HttpClient(), Substitute.For<ILogger<InteractiveLoginHelper>>());
        provider = new(loginHelper, service, Substitute.For<ILogger<InteractiveAuthenticationProvider>>(), "refresh-1") { OnRefreshTokenChanged = callback };
        return provider.GetAccessTokenAsync;
    }

    [TestMethod]
    public async Task ExchangeAuthorizationCodeAsync_SendsTheVerifierAndReportsTheRefreshToken()
    {
        // Arrange
        this.handler.SetupResponseSequence(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"), CreateTokenResponse("access-2", null));
        OAuth2Options options = new OAuth2OptionsBuilder().WithRefreshToken("refresh-1").WithRedirectUri("http://localhost:5000/callback").Build();
        options = options with { OnRefreshTokenRotated = this.RecordRotation };
        OAuth2Service service = new(options, new HttpClient(this.handler, false), this.cache, Substitute.For<ILogger<OAuth2Service>>());

        // Act
        await service.ExchangeAuthorizationCodeAsync("test-code", "the-verifier");
        string cached = await service.GetAccessTokenAsync();
        await service.RefreshAccessTokenAsync("refresh-2");

        // Assert
        cached.ShouldBe("access-1");
        this.rotatedTokens.ShouldBe(["refresh-2"]);
        string body = await this.GetRequestBodyAsync(0);
        body.ShouldContain("code=test-code");
        body.ShouldContain("code_verifier=the-verifier");
        body.ShouldContain("redirect_uri=http%3A%2F%2Flocalhost%3A5000%2Fcallback");
    }

    [TestMethod]
    public async Task ExchangeAuthorizationCodeAsync_InsideTheRotationCallback_ThrowsInsteadOfWaitingForever()
    {
        // Arrange
        this.handler.SetupResponse(TokenEndpointPath, CreateTokenResponse("access-1", "refresh-2"));
        OAuth2Options options = new OAuth2OptionsBuilder().WithRefreshToken("refresh-1").Build();
        OAuth2Service? service = null;
        options = options with { OnRefreshTokenRotated = (_, _) => service!.ExchangeAuthorizationCodeAsync("test-code") };
        service = new(options, new HttpClient(this.handler, false), this.cache, Substitute.For<ILogger<OAuth2Service>>());

        // Act and assert
        await Should.ThrowAsync<InvalidOperationException>(() => service.RefreshAccessTokenAsync());
    }
}