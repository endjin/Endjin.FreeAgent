// <copyright file="ClientBaseRetryTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

using Corvus.Retry.Policies;
using Corvus.Retry.Strategies;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers the retry behaviour that <see cref="ClientBase"/> wraps around every request:
/// transient failures are retried, the strategy's limit is honoured, the policy can veto a retry,
/// cancellation stops retrying, and every request starts from a fresh strategy.
/// </summary>
[TestClass]
public class ClientBaseRetryTests
{
    private const string UsersPath = "v2/users";

    private MemoryCache cache = null!;
    private IHttpClientFactory httpClientFactory = null!;
    private ILoggerFactory loggerFactory = null!;
    private FreeAgentClient freeAgentClient = null!;
    private HttpClient httpClient = null!;
    private TestHttpMessageHandler messageHandler = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.messageHandler);
        this.httpClientFactory = Substitute.For<IHttpClientFactory>();
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
        this.loggerFactory = Substitute.For<ILoggerFactory>();

        this.freeAgentClient = new FreeAgentClient(
            new FreeAgentOptionsBuilder().Build(),
            this.cache,
            this.httpClientFactory,
            this.loggerFactory);

        await TestHelper.SetupForTestingAsync(this.freeAgentClient, this.httpClientFactory);
    }

    [TestMethod]
    public void Defaults_AreExponentialBackoffAndFreeAgentRetryPolicy()
    {
        // Arrange: a client built without TestHelper, which replaces the strategy factory.
        FreeAgentClient client = new(
            new FreeAgentOptionsBuilder().Build(),
            this.cache,
            this.httpClientFactory,
            this.loggerFactory);

        // Assert
        client.RetryStrategyFactory().ShouldBeOfType<Backoff>();
        client.RetryPolicy.ShouldBeOfType<FreeAgentRetryPolicy>();

        // Strategies are stateful, so each request must get its own instance.
        client.RetryStrategyFactory().ShouldNotBeSameAs(client.RetryStrategyFactory());
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest)]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.NotFound)]
    [DataRow(HttpStatusCode.UnprocessableEntity)]
    public async Task GetAsync_ClientError_IsNotRetried(HttpStatusCode statusCode)
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(statusCode), UsersResponse("Never reached"));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(statusCode);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_NotFoundWithDefaultBackoff_FailsWithoutWaiting()
    {
        // Arrange: the default strategy, which would wait about 25 seconds in all if it retried.
        this.freeAgentClient.RetryStrategyFactory = () => new Backoff();
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.NotFound);
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act
        await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None));

        // Assert
        // A retry under the default Backoff would add at least 3 seconds; 5 seconds leaves room for a loaded CI agent.
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_ServiceUnavailableThenOk_IsRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), UsersResponse("Recovered"));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task GetAsync_RequestTimeoutThenOk_IsRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.RequestTimeout), UsersResponse("Recovered"));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task GetAsync_TransportFailureThenOk_IsRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        int calls = 0;
        this.messageHandler.OnRequest = _ =>
        {
            if (calls++ == 0)
            {
                throw new HttpRequestException("Connection reset.");
            }
        };
        this.messageHandler.Response = UsersResponse("Recovered");

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task PutAsync_ServiceUnavailableThenOk_IsRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PutJsonAsync(this.UsersUri, new ContactRoot(), CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task DeleteAsync_ServiceUnavailableThenOk_IsRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.DeleteAsync(this.UsersUri, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task PostAsync_ServiceUnavailable_IsNotRetried()
    {
        // Arrange: a POST that failed with 5xx may still have created something on the server.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), new HttpResponseMessage(HttpStatusCode.Created));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.PostJsonAsync(this.UsersUri, new ContactRoot(), CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task PostAsync_TooManyRequestsThenCreated_IsRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.TooManyRequests), new HttpResponseMessage(HttpStatusCode.Created));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PostJsonAsync(this.UsersUri, new ContactRoot(), CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task PostAsync_TransportFailure_IsNotRetried()
    {
        // Arrange: after a transport failure it is not known whether the server acted on the POST.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.OnRequest = _ => throw new HttpRequestException("Connection reset.");

        // Act
        await Should.ThrowAsync<HttpRequestException>(
            () => this.freeAgentClient.PostJsonAsync(this.UsersUri, new ContactRoot(), CancellationToken.None));

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task PutAsync_RequestTimeout_IsNotRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.RequestTimeout), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.PutJsonAsync(this.UsersUri, new ContactRoot(), CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.RequestTimeout);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public void RetryAfterAwareStrategy_TooManyRequestsWithRetryAfter_DelaysAtLeastThatLong()
    {
        // Arrange: Count never waits, so any delay comes from Retry-After.
        RetryAfterAwareStrategy strategy = new(new Count(3));
        FreeAgentApiException exception = new(
            HttpStatusCode.TooManyRequests, HttpMethod.Get, this.UsersUri, [], null, TimeSpan.FromSeconds(1));

        // Act
        TimeSpan delay = strategy.PrepareToRetry(exception);

        // Assert
        delay.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1));
        strategy.CanRetry.ShouldBeTrue();
    }

    [TestMethod]
    public void RetryAfterAwareStrategy_InnerDelayLongerThanRetryAfter_KeepsTheInnerDelay()
    {
        // Arrange
        IRetryStrategy inner = Substitute.For<IRetryStrategy>();
        inner.PrepareToRetry(Arg.Any<Exception>()).Returns(TimeSpan.FromSeconds(5));
        RetryAfterAwareStrategy strategy = new(inner);
        FreeAgentApiException exception = new(
            HttpStatusCode.TooManyRequests, HttpMethod.Get, this.UsersUri, [], null, TimeSpan.FromSeconds(1));

        // Act
        TimeSpan delay = strategy.PrepareToRetry(exception);

        // Assert
        delay.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task GetAsync_TooManyRequestsWithRetryAfter_ExposesTheDelayOnTheException()
    {
        // Arrange
        HttpResponseMessage tooManyRequests = new(HttpStatusCode.TooManyRequests);
        tooManyRequests.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        this.messageHandler.Response = tooManyRequests;

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.RetryAfter.ShouldBe(TimeSpan.FromSeconds(1));
    }

    [TestMethod]
    public async Task GetAsync_RetryAfterOverTheLimit_ThrowsWithoutRetrying()
    {
        // Arrange: 61 seconds is just over the default 60 second limit.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, TooManyRequests(TimeSpan.FromSeconds(61)), UsersResponse("Never reached"));
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        exception.RetryAfter.ShouldBe(TimeSpan.FromSeconds(61));
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_RetryAfterWithinTheLimit_WaitsAndRetries()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, TooManyRequests(TimeSpan.FromSeconds(1)), UsersResponse("Recovered"));
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        stopwatch.Elapsed.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(900));
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task GetAsync_RetryAfterOverAConfiguredLimit_ThrowsWithoutRetrying()
    {
        // Arrange: the limit can be lowered, here below a 2 second Retry-After.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.freeAgentClient.RetryPolicy = new FreeAgentRetryPolicy { MaxRetryAfter = TimeSpan.FromSeconds(1) };
        this.messageHandler.SetupResponseSequence(UsersPath, TooManyRequests(TimeSpan.FromSeconds(2)), UsersResponse("Never reached"));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.RetryAfter.ShouldBe(TimeSpan.FromSeconds(2));
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public void FreeAgentRetryPolicy_Default_LimitsRetryAfterToSixtySeconds()
    {
        new FreeAgentRetryPolicy().MaxRetryAfter.ShouldBe(TimeSpan.FromSeconds(60));
    }

    [TestMethod]
    public async Task GetAsync_CancelledDuringRetryDelay_StopsWaiting()
    {
        // Arrange: the server asks for a 30 second wait, and the caller cancels soon after.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        HttpResponseMessage tooManyRequests = new(HttpStatusCode.TooManyRequests);
        tooManyRequests.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
        this.messageHandler.SetupResponseSequence(UsersPath, tooManyRequests, UsersResponse("Never reached"));
        this.messageHandler.OnRequest = _ => cts.CancelAfter(TimeSpan.FromMilliseconds(100));
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act
        await Should.ThrowAsync<OperationCanceledException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task TransientFailure_IsRetriedUntilTheRequestSucceeds()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Recovered"));

        // Act
        List<UsersRoot> pages = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(this.UsersUri);

        // Assert
        pages.Single().Users.Single().FirstName.ShouldBe("Recovered");
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task RepeatedFailures_PropagateOnceTheStrategyGivesUp()
    {
        // Arrange: Count(3) allows three tries in total.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Never reached"));

        // Act
        HttpRequestException exception = await Should.ThrowAsync<HttpRequestException>(
            () => this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(this.UsersUri));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        this.messageHandler.ShouldHaveBeenCalledTimes(3);
    }

    [TestMethod]
    public async Task PolicyThatRefuses_PreventsAnyRetry()
    {
        // Arrange: the strategy would allow retries, but the policy vetoes them.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.freeAgentClient.RetryPolicy = new DoNotRetryPolicy();
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Never reached"));

        // Act
        await Should.ThrowAsync<HttpRequestException>(
            () => this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(this.UsersUri));

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task CancelledToken_StopsRetryingAndPropagatesTheFailure()
    {
        // Arrange: the token is cancelled while the first request is in flight, so the failure
        // that request produces must not be retried even though the strategy has tries left.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new Count(5);
        this.messageHandler.OnRequest = _ => cts.Cancel();
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Never reached"));

        // Act
        await Should.ThrowAsync<HttpRequestException>(async () =>
        {
            await foreach (UsersRoot _ in this.freeAgentClient.ExecuteRequestAndFollowLinksAsyncEnumerable<UsersRoot>(this.UsersUri, cts.Token))
            {
            }
        });

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task EachRequest_StartsFromAFreshStrategy()
    {
        // Arrange: Count(2) allows one retry per request. A strategy shared across requests would
        // carry its try count over, so the second request's single failure would be fatal.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(2);
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("First"),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Second"));

        // Act
        List<UsersRoot> first = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(this.UsersUri);
        List<UsersRoot> second = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(this.UsersUri);

        // Assert
        first.Single().Users.Single().FirstName.ShouldBe("First");
        second.Single().Users.Single().FirstName.ShouldBe("Second");
        this.messageHandler.ShouldHaveBeenCalledTimes(4);
    }

    private Uri UsersUri => new(this.freeAgentClient.ApiBaseUrl, UsersPath);

    private static HttpResponseMessage TooManyRequests(TimeSpan retryAfter)
    {
        HttpResponseMessage response = new(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retryAfter);
        return response;
    }

    private static HttpResponseMessage UsersResponse(string firstName)
    {
        UsersRoot body = new()
        {
            Users = ImmutableList.Create(new User { FirstName = firstName, LastName = "User", Role = Role.Employee })
        };

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, SharedJsonOptions.Instance), Encoding.UTF8, "application/json")
        };
    }
}