// <copyright file="ClientBaseRetryTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

using Corvus.Retry;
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
        // Arrange: the default strategy, which would wait about 25 seconds in all if it retried. Counting the
        // retries it raises, each of which waits out a backoff delay first, keeps the test independent of how
        // fast a loaded machine runs.
        Backoff strategy = new();
        int retries = 0;
        strategy.Retrying += (_, _) => Interlocked.Increment(ref retries);
        this.freeAgentClient.RetryStrategyFactory = () => strategy;
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.NotFound);

        // Act
        await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, CancellationToken.None));

        // Assert
        retries.ShouldBe(0, "A 404 should not wait for a retry.");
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
    public async Task PutAsync_BadGatewayThenOk_IsRetried()
    {
        // Arrange: a PUT on a resource is idempotent, so a 5xx is retried.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.BadGateway), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PutAsync(this.UsersUri, contentFactory: null, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task SendActionAsync_PutBadGateway_IsNotRetried()
    {
        // Arrange: an action endpoint may have acted before the proxy returned 502, so a retry could
        // fail ("already converted") or act twice.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.BadGateway), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.SendActionAsync(HttpMethod.Put, this.UsersUri, contentFactory: null, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task SendActionAsync_PutTooManyRequestsThenOk_IsRetried()
    {
        // Arrange: a 429 means the server did not process the request, so it is safe to send again.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.TooManyRequests), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.SendActionAsync(HttpMethod.Put, this.UsersUri, contentFactory: null, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.ServiceUnavailable)]
    [DataRow(HttpStatusCode.RequestTimeout)]
    public async Task SendActionAsync_GetFailureOtherThanTooManyRequests_IsNotRetried(HttpStatusCode statusCode)
    {
        // Arrange: Payroll.MarkPaymentAsUnpaidAsync changes state with a GET.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(statusCode), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.SendActionAsync(HttpMethod.Get, this.UsersUri, contentFactory: null, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(statusCode);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task SendActionAsync_GetTransportFailure_IsNotRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.OnRequest = _ => throw new HttpRequestException("Connection reset.");

        // Act
        await Should.ThrowAsync<HttpRequestException>(
            () => this.freeAgentClient.SendActionAsync(HttpMethod.Get, this.UsersUri, contentFactory: null, CancellationToken.None));

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task SendActionAsync_DeleteServiceUnavailable_IsNotRetried()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.SendActionAsync(HttpMethod.Delete, this.UsersUri, contentFactory: null, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task EstimatesConvertToInvoiceAsync_BadGateway_IsNotRetried()
    {
        // Arrange: the server may have created the invoice before the proxy returned 502.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(
            "v2/estimates/42/transitions/convert_to_invoice",
            new HttpResponseMessage(HttpStatusCode.BadGateway),
            new HttpResponseMessage(HttpStatusCode.UnprocessableEntity));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.Estimates.ConvertToInvoiceAsync("42"));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenPutRequest();
    }

    [TestMethod]
    public async Task PayrollMarkPaymentAsUnpaidAsync_TransportFailure_IsNotRetried()
    {
        // Arrange: this endpoint changes state with a GET, so a GET's retry rules do not apply.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.OnRequest = _ => throw new HttpRequestException("Connection reset.");

        // Act
        await Should.ThrowAsync<HttpRequestException>(
            () => this.freeAgentClient.Payroll.MarkPaymentAsUnpaidAsync(2026, "2026-04-30"));

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.ShouldHaveBeenGetRequest();
    }

    [TestMethod]
    public async Task DeleteAsync_NotFoundAfterServerError_ThrowsNotFound()
    {
        // Arrange: a 5xx then a 404. The client cannot tell whether the first attempt deleted the resource
        // or the id never existed, so it reports the 404 rather than inventing a success.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.BadGateway), new HttpResponseMessage(HttpStatusCode.NotFound));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.DeleteAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.Method.ShouldBe(HttpMethod.Delete);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    public async Task DeleteAsync_NotFoundOnFirstAttempt_Throws()
    {
        // Arrange
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponse(UsersPath, new HttpResponseMessage(HttpStatusCode.NotFound));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.DeleteAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task DeleteAsync_NotFoundAfterTooManyRequests_Throws()
    {
        // Arrange: a 429 means the first attempt was not processed, so it cannot have deleted anything.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.SetupResponseSequence(UsersPath, new HttpResponseMessage(HttpStatusCode.TooManyRequests), new HttpResponseMessage(HttpStatusCode.NotFound));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.DeleteAsync(this.UsersUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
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
        // Arrange: the server asks for a 30 second wait. The caller cancels once the retry has been
        // decided, so the cancellation lands during the wait. The strategy's Retrying event fires after
        // the decision and before the wait, so the ordering does not depend on timing.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () =>
        {
            Count strategy = new(3);
            strategy.Retrying += (_, _) => cts.CancelAfter(TimeSpan.FromMilliseconds(50));
            return strategy;
        };
        this.messageHandler.SetupResponseSequence(UsersPath, TooManyRequests(TimeSpan.FromSeconds(30)), UsersResponse("Never reached"));
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act
        OperationCanceledException exception = await CatchCancellationAsync(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert: well short of the 30 second wait, and the 429 the retry was for is kept.
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
        exception.CancellationToken.ShouldBe(cts.Token);
        FreeAgentApiException inner = exception.InnerException.ShouldBeOfType<FreeAgentApiException>();
        inner.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_CancelledAfterTheRetryDecision_ThrowsOperationCanceledWithTheFailure()
    {
        // Arrange: the token is cancelled at once when the retry is decided, before the wait starts.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () =>
        {
            Count strategy = new(3);
            strategy.Retrying += (_, _) => cts.Cancel();
            return strategy;
        };
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Never reached"));

        // Act
        OperationCanceledException exception = await CatchCancellationAsync(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert
        FreeAgentApiException inner = exception.InnerException.ShouldBeOfType<FreeAgentApiException>();
        inner.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_CancelledBeforeTheRetryDecision_ThrowsOperationCanceledWithTheFailure()
    {
        // Arrange: the token is cancelled while the request is in flight, so it is already cancelled
        // when the retryable 429 is processed. Before the fix, Corvus.Retry rethrew the 429 here, while
        // a cancellation a moment later threw OperationCanceledException.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.OnRequest = _ => cts.Cancel();
        this.messageHandler.SetupResponseSequence(UsersPath, TooManyRequests(TimeSpan.FromSeconds(30)), UsersResponse("Never reached"));

        // Act
        OperationCanceledException exception = await CatchCancellationAsync(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert
        exception.CancellationToken.ShouldBe(cts.Token);
        FreeAgentApiException inner = exception.InnerException.ShouldBeOfType<FreeAgentApiException>();
        inner.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_CancelledDuringANonRetryableFailure_ThrowsTheFailure()
    {
        // Arrange: a 404 would not have been retried, so cancellation did not change the outcome.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.OnRequest = _ => cts.Cancel();
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.NotFound);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_CancelledAfterTheRetriesAreUsedUp_ThrowsTheFailure()
    {
        // Arrange: Count(1) allows no retry, so cancellation did not change the outcome.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new Count(1);
        this.messageHandler.OnRequest = _ => cts.Cancel();
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_TimeoutThenCancelledBeforeTheRetryDecision_ThrowsOperationCanceledWithTheTimeout()
    {
        // Arrange: the request times out, which HttpClient reports as a TaskCanceledException wrapping a
        // TimeoutException, and which is retried for a GET. The strategy cancels the caller's token when it
        // is asked to prepare the retry, which Corvus.Retry does before it checks the token, so only the
        // cancellation stops a retry of the timeout.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new CancelOnPrepareStrategy(new Count(3), cts);
        this.messageHandler.OnRequest = _ => throw HttpClientTimeout();
        this.messageHandler.Response = UsersResponse("Never reached");

        // Act
        OperationCanceledException exception = await CatchCancellationAsync(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert: the cancellation is reported, with the timeout it stopped the retry of.
        exception.Message.ShouldStartWith("The request was cancelled before a retry");
        exception.CancellationToken.ShouldBe(cts.Token);
        TaskCanceledException timeout = exception.InnerException.ShouldBeOfType<TaskCanceledException>();
        timeout.InnerException.ShouldBeOfType<TimeoutException>();
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_TimeoutThenCancelledDuringTheRetryDelay_ThrowsOperationCanceledWithTheTimeout()
    {
        // Arrange: a 503 is retried, then the retry times out and is retried in turn. The token is cancelled
        // once the second retry has been decided, so the cancellation lands during its wait. The failure the
        // wait was for is the timeout, not the earlier 503.
        using CancellationTokenSource cts = new();
        int retries = 0;
        this.freeAgentClient.RetryStrategyFactory = () =>
        {
            Count strategy = new(5);
            strategy.Retrying += (_, _) =>
            {
                if (++retries == 2)
                {
                    cts.Cancel();
                }
            };
            return strategy;
        };
        int calls = 0;
        this.messageHandler.OnRequest = _ =>
        {
            if (++calls == 2)
            {
                throw HttpClientTimeout();
            }
        };
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Never reached"));

        // Act
        OperationCanceledException exception = await CatchCancellationAsync(
            () => this.freeAgentClient.GetAsync(this.UsersUri, cts.Token));

        // Assert
        exception.CancellationToken.ShouldBe(cts.Token);
        TaskCanceledException timeout = exception.InnerException.ShouldBeOfType<TaskCanceledException>();
        timeout.InnerException.ShouldBeOfType<TimeoutException>();
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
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
    public async Task CancelledToken_StopsRetryingAndReportsTheCancellationWithTheFailure()
    {
        // Arrange: the token is cancelled while the first request is in flight, so the failure
        // that request produces must not be retried even though the strategy has tries left.
        // Because only the cancellation stopped the retry, the cancellation is reported, with the
        // failure as the inner exception.
        using CancellationTokenSource cts = new();
        this.freeAgentClient.RetryStrategyFactory = () => new Count(5);
        this.messageHandler.OnRequest = _ => cts.Cancel();
        this.messageHandler.SetupResponseSequence(
            UsersPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            UsersResponse("Never reached"));

        // Act
        OperationCanceledException exception = await CatchCancellationAsync(async () =>
        {
            await foreach (UsersRoot _ in this.freeAgentClient.ExecuteRequestAndFollowLinksAsyncEnumerable<UsersRoot>(this.UsersUri, cts.Token))
            {
            }
        });

        // Assert
        HttpRequestException inner = exception.InnerException.ShouldBeAssignableTo<HttpRequestException>()!;
        inner.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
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

    /// <summary>
    /// Runs an action that must throw <see cref="OperationCanceledException"/>, and returns that exception itself.
    /// </summary>
    /// <remarks>
    /// Shouldly's <c>ThrowAsync</c> cannot be used to inspect the exception here: for a cancelled task it
    /// returns a new <see cref="TaskCanceledException"/> and drops the original, inner exception included.
    /// </remarks>
    private static async Task<OperationCanceledException> CatchCancellationAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException ex)
        {
            return ex;
        }

        throw new ShouldAssertException("Expected an OperationCanceledException, but none was thrown.");
    }

    /// <summary>
    /// A strategy that cancels a token when it is asked to prepare a retry, which Corvus.Retry does after a
    /// failure and before it checks the token.
    /// </summary>
    private sealed class CancelOnPrepareStrategy(IRetryStrategy inner, CancellationTokenSource cancellation) : IRetryStrategy
    {
        public event EventHandler<RetryEventArgs> Retrying
        {
            add => inner.Retrying += value;
            remove => inner.Retrying -= value;
        }

        public AggregateException Exception => inner.Exception;

        public bool CanRetry => inner.CanRetry;

        public TimeSpan PrepareToRetry(Exception lastException)
        {
            cancellation.Cancel();
            return inner.PrepareToRetry(lastException);
        }

        public void OnRetrying(RetryEventArgs eventArgs) => inner.OnRetrying(eventArgs);
    }

    /// <summary>
    /// Creates the exception that <see cref="HttpClient"/> throws when <see cref="HttpClient.Timeout"/> elapses.
    /// </summary>
    private static TaskCanceledException HttpClientTimeout() =>
        new("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing.", new TimeoutException("The operation was canceled."));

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