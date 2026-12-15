// <copyright file="ClientBaseRequestPipelineTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Threading;

using Corvus.Retry.Strategies;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers the request pipeline in <see cref="ClientBase"/> that every request goes through:
/// initialization, the bearer token, the single refresh after a 401, the origin check and cancellation.
/// </summary>
[TestClass]
public class ClientBaseRequestPipelineTests
{
    private const string ContactsPath = "v2/contacts";
    private const string OldToken = "old-token";
    private const string NewToken = "new-token";

    private MemoryCache cache = null!;
    private IHttpClientFactory httpClientFactory = null!;
    private ILoggerFactory loggerFactory = null!;
    private IAuthenticationProvider authenticationProvider = null!;
    private FreeAgentClient freeAgentClient = null!;
    private TestHttpMessageHandler messageHandler = null!;

    [TestInitialize]
    public void Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler();
        this.httpClientFactory = Substitute.For<IHttpClientFactory>();
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(this.messageHandler, disposeHandler: false));
        this.loggerFactory = Substitute.For<ILoggerFactory>();

        this.authenticationProvider = Substitute.For<IAuthenticationProvider>();
        this.authenticationProvider.GetAccessTokenAsync(false, Arg.Any<CancellationToken>()).Returns(OldToken);
        this.authenticationProvider.GetAccessTokenAsync(true, Arg.Any<CancellationToken>()).Returns(NewToken);

        // Deliberately not initialized: the pipeline must initialize the client itself.
        this.freeAgentClient = new FreeAgentClient(this.authenticationProvider, this.cache, this.httpClientFactory, this.loggerFactory)
        {
            RetryStrategyFactory = () => new Count(1),
        };
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache.Dispose();
    }

    [TestMethod]
    public async Task GetAsync_NeverInitializedClient_SendsTheBearerToken()
    {
        // Arrange
        TestOAuth2Service testOAuth2Service = new("test-token");
        FreeAgentClient client = new(new OAuth2AuthenticationProvider(testOAuth2Service), this.cache, this.httpClientFactory, this.loggerFactory);
        client.IsInitialized.ShouldBeFalse();

        // Act
        using HttpResponseMessage response = await client.GetAsync(new Uri(client.ApiBaseUrl, ContactsPath), CancellationToken.None);

        // Assert
        client.IsInitialized.ShouldBeTrue();
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.LastRequest!.Headers.Authorization.ShouldNotBeNull();
        this.messageHandler.LastRequest.Headers.Authorization!.Scheme.ShouldBe("Bearer");
        this.messageHandler.LastRequest.Headers.Authorization.Parameter.ShouldBe("test-token");
    }

    [TestMethod]
    [DataRow("GET")]
    [DataRow("POST")]
    [DataRow("PUT")]
    [DataRow("DELETE")]
    public async Task SendAsync_UnauthorizedThenOk_RefreshesTheTokenOnceAndReplays(string method)
    {
        // Arrange
        this.messageHandler.SetupResponseSequence(
            ContactsPath,
            new HttpResponseMessage(HttpStatusCode.Unauthorized),
            new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.SendByMethodAsync(method, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        await this.authenticationProvider.Received(1).GetAccessTokenAsync(true, Arg.Any<CancellationToken>());
        this.messageHandler.GetRequest(0)!.Headers.Authorization!.Parameter.ShouldBe(OldToken);
        this.messageHandler.GetRequest(1)!.Headers.Authorization!.Parameter.ShouldBe(NewToken);
        this.messageHandler.GetRequest(1)!.Method.Method.ShouldBe(method);
    }

    [TestMethod]
    public async Task GetAsync_UnauthorizedTwice_ThrowsAfterExactlyTwoCalls()
    {
        // Arrange: a retry strategy with tries to spare, to show that 401 is not retried beyond the one refresh.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Unauthorized);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        await this.authenticationProvider.Received(1).GetAccessTokenAsync(true, Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task PostJsonAsync_UnauthorizedThenCreated_ReplaysTheSameBody()
    {
        // Arrange
        ContactRoot body = new() { Contact = new Contact { FirstName = "Ada", LastName = "Lovelace" } };
        this.messageHandler.SetupResponseSequence(
            ContactsPath,
            new HttpResponseMessage(HttpStatusCode.Unauthorized),
            new HttpResponseMessage(HttpStatusCode.Created));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PostJsonAsync(this.ContactsUri, body, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);

        string firstBody = await this.messageHandler.GetRequest(0)!.Content!.ReadAsStringAsync();
        string replayedBody = await this.messageHandler.GetRequest(1)!.Content!.ReadAsStringAsync();
        firstBody.ShouldContain("Lovelace");
        replayedBody.ShouldBe(firstBody);
    }

    [TestMethod]
    public async Task PutAsync_ServiceUnavailableThenOk_CallsTheContentFactoryForEachAttempt()
    {
        // Arrange: PUT retries 5xx, so the content must be built again for the second attempt.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        int contentFactoryCalls = 0;
        this.messageHandler.SetupResponseSequence(
            ContactsPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PutAsync(
            this.ContactsUri,
            () =>
            {
                contentFactoryCalls++;
                return new StringContent("{\"contact\":{}}");
            },
            CancellationToken.None);

        // Assert
        contentFactoryCalls.ShouldBe(2);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Unauthorized, DisplayName = "401 replay")]
    [DataRow(HttpStatusCode.TooManyRequests, DisplayName = "429 retry")]
    public async Task PostJsonAsync_OneShotEnumerableBodyRepeated_SendsIdenticalNonEmptyBodies(HttpStatusCode firstStatus)
    {
        // Arrange: the statement can be enumerated only once, as a streamed or LINQ-over-reader source can.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        OneShotEnumerable<BankTransactionUpload> statement = new(
            new BankTransactionUpload { DatedOn = new DateOnly(2025, 1, 2), Description = "Coffee", Amount = -3.5m });
        BankTransactionUploadRoot body = new() { Statement = statement };
        this.messageHandler.SetupResponseSequence(
            ContactsPath,
            new HttpResponseMessage(firstStatus),
            new HttpResponseMessage(HttpStatusCode.Created));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PostJsonAsync(this.ContactsUri, body, CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        statement.EnumerationCount.ShouldBe(1);

        byte[] firstBody = await this.messageHandler.GetRequest(0)!.Content!.ReadAsByteArrayAsync();
        byte[] repeatedBody = await this.messageHandler.GetRequest(1)!.Content!.ReadAsByteArrayAsync();
        System.Text.Encoding.UTF8.GetString(firstBody).ShouldContain("Coffee");
        repeatedBody.ShouldBe(firstBody);
    }

    [TestMethod]
    public async Task PutJsonAsync_BodyChangedAfterTheCallStarted_RetriesTheOriginalBytes()
    {
        // Arrange: PUT retries a 503. The caller's list is changed while the first attempt is in flight.
        this.freeAgentClient.RetryStrategyFactory = () => new Count(3);
        List<BankTransactionUpload> statement =
        [
            new BankTransactionUpload { DatedOn = new DateOnly(2025, 1, 2), Description = "Original", Amount = 10m },
        ];
        BankTransactionUploadRoot body = new() { Statement = statement };
        this.messageHandler.OnRequest = _ =>
        {
            statement.Clear();
            statement.Add(new BankTransactionUpload { DatedOn = new DateOnly(2030, 1, 1), Description = "Changed", Amount = 99m });
        };
        this.messageHandler.SetupResponseSequence(
            ContactsPath,
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.OK));

        // Act
        using HttpResponseMessage response = await this.freeAgentClient.PutJsonAsync(this.ContactsUri, body, CancellationToken.None);

        // Assert
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        string firstBody = await this.messageHandler.GetRequest(0)!.Content!.ReadAsStringAsync();
        string retriedBody = await this.messageHandler.GetRequest(1)!.Content!.ReadAsStringAsync();
        firstBody.ShouldContain("Original");
        retriedBody.ShouldBe(firstBody);
        retriedBody.ShouldNotContain("Changed");
    }

    [TestMethod]
    [DataRow("POST")]
    [DataRow("PUT")]
    public async Task JsonHelpers_Body_MatchesJsonContentBytesAndContentType(string method)
    {
        // Arrange: what the helpers sent before they serialized once.
        ContactRoot body = new() { Contact = new Contact { FirstName = "Ada", LastName = "Lovelace £ é" } };
        using System.Net.Http.Json.JsonContent expected = System.Net.Http.Json.JsonContent.Create(body, options: SharedJsonOptions.SourceGenOptions);
        byte[] expectedBytes = await expected.ReadAsByteArrayAsync();

        // Act
        using HttpResponseMessage response = method == "POST"
            ? await this.freeAgentClient.PostJsonAsync(this.ContactsUri, body, CancellationToken.None)
            : await this.freeAgentClient.PutJsonAsync(this.ContactsUri, body, CancellationToken.None);

        // Assert
        HttpContent sent = this.messageHandler.LastRequest!.Content!;
        (await sent.ReadAsByteArrayAsync()).ShouldBe(expectedBytes);
        sent.Headers.ContentType!.ToString().ShouldBe(expected.Headers.ContentType!.ToString());
        sent.Headers.ContentType.ToString().ShouldBe("application/json; charset=utf-8");
    }

    [TestMethod]
    public async Task GetAsync_ConcurrentUnauthorized_BothSucceed()
    {
        // Arrange: a server that accepts only the refreshed token.
        ConcurrentTokenCheckingHandler handler = new(NewToken);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler, disposeHandler: false));
        FreeAgentClient client = new(this.authenticationProvider, this.cache, factory, this.loggerFactory)
        {
            RetryStrategyFactory = () => new Count(1),
        };
        await client.InitializeAndAuthorizeAsync();
        Uri uri = new(client.ApiBaseUrl, ContactsPath);

        // Act
        HttpResponseMessage[] responses = await Task.WhenAll(
            client.GetAsync(uri, CancellationToken.None),
            client.GetAsync(uri, CancellationToken.None));

        // Assert
        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        handler.CallCount.ShouldBe(4);

        foreach (HttpResponseMessage response in responses)
        {
            response.Dispose();
        }
    }

    [TestMethod]
    public async Task GetAsync_UriOnAnotherHost_ThrowsAndSendsNothing()
    {
        // Act
        await Should.ThrowAsync<InvalidOperationException>(
            () => this.freeAgentClient.GetAsync(new Uri("https://evil.example/v2/contacts?token=x"), CancellationToken.None));

        // Assert
        this.messageHandler.ShouldNotHaveBeenCalled();
        await this.authenticationProvider.DidNotReceive().GetAccessTokenAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow("http://api.freeagent.com/v2/contacts")]
    [DataRow("https://api.freeagent.com:8443/v2/contacts")]
    [DataRow("https://api.freeagent.com.evil.example/v2/contacts")]
    [DataRow("https://api.sandbox.freeagent.com/v2/contacts")]
    public async Task GetAsync_UriWithAnotherSchemeHostOrPort_Throws(string uri)
    {
        // Act
        await Should.ThrowAsync<InvalidOperationException>(
            () => this.freeAgentClient.GetAsync(new Uri(uri), CancellationToken.None));

        // Assert
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task GetAsync_SameOriginWithExplicitDefaultPort_IsSent()
    {
        // Act
        using HttpResponseMessage response = await this.freeAgentClient.GetAsync(
            new Uri("https://API.freeagent.com:443/v2/contacts"), CancellationToken.None);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task GetAsync_PreCancelledToken_ThrowsWithoutSending()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        // Act
        await Should.ThrowAsync<OperationCanceledException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, cts.Token));

        // Assert
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_PreCancelledToken_ThrowsWithoutSending()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        // Act
        await Should.ThrowAsync<OperationCanceledException>(
            () => this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<ContactsRoot>(this.ContactsUri, cts.Token));

        // Assert
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_ProviderTokenChangedAfterInitialization_SendsTheCurrentToken()
    {
        // Arrange: the provider renews the token on its own (for example when its cached token expires)
        // after the client was initialized. Previously, requests kept sending the token fixed into
        // DefaultRequestHeaders at initialization.
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"contacts\":[]}", System.Text.Encoding.UTF8, "application/json"),
        };
        await this.freeAgentClient.InitializeAndAuthorizeAsync();
        this.authenticationProvider.GetAccessTokenAsync(false, Arg.Any<CancellationToken>()).Returns("renewed-token");

        // Act
        List<ContactsRoot> pages = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<ContactsRoot>(this.ContactsUri);

        // Assert
        pages.Count.ShouldBe(1);
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.LastRequest!.Headers.Authorization!.Parameter.ShouldBe("renewed-token");
    }

    [TestMethod]
    public async Task GetAsync_ManyConcurrentUnauthorized_RefreshTheTokenOnce()
    {
        // Arrange: a provider whose token changes on each forced refresh, and a strict server that
        // rejects the expired first token and accepts only the provider's newest one. All calls get a
        // 401 with the first token before any of them refreshes.
        const int callers = 10;
        RotatingAuthenticationProvider provider = new();
        StrictServerHandler handler = new(provider, holdUntil: callers);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler, disposeHandler: false));
        FreeAgentClient client = new(provider, this.cache, factory, this.loggerFactory)
        {
            RetryStrategyFactory = () => new Count(1),
        };
        await client.InitializeAndAuthorizeAsync();
        Uri uri = new(client.ApiBaseUrl, ContactsPath);

        // Act
        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, callers).Select(_ => client.GetAsync(uri, CancellationToken.None)));

        // Assert
        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        provider.ForcedRefreshCount.ShouldBe(1);
        handler.CallCount.ShouldBe(callers * 2);

        foreach (HttpResponseMessage response in responses)
        {
            response.Dispose();
        }
    }

    [TestMethod]
    public async Task GetAsync_LargeErrorBody_ReadsLittleMoreThanTheCappedBody()
    {
        // Arrange: an 8 MB error body. Only the first 64K characters are kept, so reading the rest wastes memory.
        const int BodyLength = 8 * 1024 * 1024;
        GeneratedStream body = new(BodyLength);
        FreeAgentClient client = this.CreateClient(new StreamingResponseHandler(HttpStatusCode.BadRequest, body));

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => client.GetAsync(new Uri(client.ApiBaseUrl, ContactsPath), CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        exception.ResponseBody!.Length.ShouldBe(FreeAgentApiException.MaxResponseBodyLength);
        body.BytesRead.ShouldBeLessThan(1024 * 1024, "The error body should be read only as far as the cap.");
    }

    [TestMethod]
    public async Task GetAsync_ErrorBodyLargerThanTheResponseBufferLimit_ThrowsTheApiException()
    {
        // Arrange: HttpClient refuses to buffer more than MaxResponseContentBufferSize. Buffering the whole
        // error body would fail with an HttpRequestException that has lost the status code.
        HttpClient httpClient = new(new StreamingResponseHandler(HttpStatusCode.BadRequest, new GeneratedStream(64 * 1024)))
        {
            MaxResponseContentBufferSize = 1024,
        };
        FreeAgentClient client = this.CreateClient(httpClient);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => client.GetAsync(new Uri(client.ApiBaseUrl, ContactsPath), CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        exception.ResponseBody.ShouldNotBeNullOrEmpty();
    }

    [TestMethod]
    public async Task GetAsync_ErrorBodyThatNeverEnds_ThrowsTheApiExceptionWithoutTheBody()
    {
        // Arrange: the headers arrive, then the body stalls until HttpClient.Timeout elapses. The status is
        // known, so the request fails with it rather than with a timeout.
        HttpClient httpClient = new(new StreamingResponseHandler(HttpStatusCode.NotFound, new StallingStream()))
        {
            Timeout = TimeSpan.FromMilliseconds(100),
        };
        FreeAgentClient client = this.CreateClient(httpClient);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => client.GetAsync(new Uri(client.ApiBaseUrl, ContactsPath), CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.ResponseBody.ShouldBeNull();
    }

    [TestMethod]
    public async Task GetAsync_SuccessBodyThatNeverEnds_TimesOutAsHttpClientDoes()
    {
        // Arrange: the headers arrive, then the body stalls. HttpClient.Timeout covers reading the body of a
        // successful response, and the timeout has the shape that the retry policy recognises.
        HttpClient httpClient = new(new StreamingResponseHandler(HttpStatusCode.OK, new StallingStream()))
        {
            Timeout = TimeSpan.FromMilliseconds(100),
        };
        FreeAgentClient client = this.CreateClient(httpClient);
        TaskCanceledException? timeout = null;

        // Act
        try
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri(client.ApiBaseUrl, ContactsPath), CancellationToken.None);
        }
        catch (TaskCanceledException ex)
        {
            timeout = ex;
        }

        // Assert
        timeout.ShouldNotBeNull();
        timeout.InnerException.ShouldBeOfType<TimeoutException>();
        new FreeAgentRetryPolicy().CanRetry(timeout).ShouldBeTrue();
    }

    [TestMethod]
    public async Task GetAsync_SuccessfulResponse_IsBufferedBeforeItIsReturned()
    {
        // Arrange
        GeneratedStream body = new(100_000);
        FreeAgentClient client = this.CreateClient(new StreamingResponseHandler(HttpStatusCode.OK, body));

        // Act
        using HttpResponseMessage response = await client.GetAsync(new Uri(client.ApiBaseUrl, ContactsPath), CancellationToken.None);

        // Assert: the whole body was read inside the pipeline, where timeouts and retries apply.
        body.BytesRead.ShouldBe(100_000);
        (await response.Content.ReadAsByteArrayAsync()).Length.ShouldBe(100_000);
    }

    private Uri ContactsUri => new(this.freeAgentClient.ApiBaseUrl, ContactsPath);

    private FreeAgentClient CreateClient(HttpMessageHandler handler) => this.CreateClient(new HttpClient(handler));

    private FreeAgentClient CreateClient(HttpClient httpClient)
    {
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(httpClient);

        return new FreeAgentClient(this.authenticationProvider, this.cache, factory, this.loggerFactory)
        {
            RetryStrategyFactory = () => new Count(1),
        };
    }

    private Task<HttpResponseMessage> SendByMethodAsync(string method, CancellationToken cancellationToken)
    {
        ContactRoot body = new() { Contact = new Contact { FirstName = "Ada" } };

        return method switch
        {
            "GET" => this.freeAgentClient.GetAsync(this.ContactsUri, cancellationToken),
            "POST" => this.freeAgentClient.PostJsonAsync(this.ContactsUri, body, cancellationToken),
            "PUT" => this.freeAgentClient.PutJsonAsync(this.ContactsUri, body, cancellationToken),
            "DELETE" => this.freeAgentClient.DeleteAsync(this.ContactsUri, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };
    }

    /// <summary>
    /// A transport that answers every request with the given status and a body read from the given stream,
    /// without buffering it, as a real connection does.
    /// </summary>
    private sealed class StreamingResponseHandler(HttpStatusCode statusCode, Stream body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StreamContent(body),
                RequestMessage = request,
            });
        }
    }

    /// <summary>
    /// A read-only stream of the given number of <c>a</c> bytes, which counts how many have been read.
    /// </summary>
    private sealed class GeneratedStream(long length) : Stream
    {
        private long position;

        public long BytesRead => Interlocked.Read(ref this.position);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = (int)Math.Min(count, length - this.position);
            buffer.AsSpan(offset, read).Fill((byte)'a');
            Interlocked.Add(ref this.position, read);
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// A stream whose reads never complete until they are cancelled.
    /// </summary>
    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Only asynchronous reads are supported.");

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// A provider that serializes refreshes and issues a new token on each forced refresh.
    /// </summary>
    private sealed class RotatingAuthenticationProvider : IAuthenticationProvider
    {
        public const string ExpiredToken = "token-0";

        private readonly SemaphoreSlim gate = new(1, 1);
        private int forcedRefreshCount;
        private string currentToken = ExpiredToken;

        public int ForcedRefreshCount => Volatile.Read(ref this.forcedRefreshCount);

        public string CurrentToken => Volatile.Read(ref this.currentToken);

        public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            await this.gate.WaitAsync(cancellationToken);
            try
            {
                if (forceRefresh)
                {
                    int refreshes = Interlocked.Increment(ref this.forcedRefreshCount);
                    await Task.Delay(10, cancellationToken);
                    Volatile.Write(ref this.currentToken, $"token-{refreshes}");
                }

                return this.CurrentToken;
            }
            finally
            {
                this.gate.Release();
            }
        }
    }

    /// <summary>
    /// A thread-safe server that accepts only the provider's newest token. The first
    /// <c>holdUntil</c> requests are held until all of them have arrived, so they all carry the same token.
    /// </summary>
    private sealed class StrictServerHandler(RotatingAuthenticationProvider provider, int holdUntil) : HttpMessageHandler
    {
        private readonly TaskCompletionSource allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int callCount;

        public int CallCount => Volatile.Read(ref this.callCount);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int call = Interlocked.Increment(ref this.callCount);
            if (call <= holdUntil)
            {
                if (call == holdUntil)
                {
                    this.allArrived.SetResult();
                }

                await this.allArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            // The provider's first token has expired; after that, only the newest token is valid.
            string? token = request.Headers.Authorization?.Parameter;
            return token != RotatingAuthenticationProvider.ExpiredToken && token == provider.CurrentToken
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }
    }

    /// <summary>
    /// A thread-safe handler that returns 200 for requests carrying the accepted token and 401 otherwise.
    /// </summary>
    private sealed class ConcurrentTokenCheckingHandler(string acceptedToken) : HttpMessageHandler
    {
        private int callCount;

        public int CallCount => Volatile.Read(ref this.callCount);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this.callCount);

            // Let both requests be in flight together.
            await Task.Yield();

            return request.Headers.Authorization?.Parameter == acceptedToken
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }
    }

    /// <summary>
    /// A sequence that yields its items on the first enumeration only, and nothing after that.
    /// </summary>
    private sealed class OneShotEnumerable<T>(params T[] items) : IEnumerable<T>
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            this.EnumerationCount++;
            return this.EnumerationCount == 1
                ? ((IEnumerable<T>)items).GetEnumerator()
                : Enumerable.Empty<T>().GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.GetEnumerator();
    }
}
