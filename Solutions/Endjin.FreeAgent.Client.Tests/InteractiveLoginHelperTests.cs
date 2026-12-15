// <copyright file="InteractiveLoginHelperTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Specialized;
using System.Net;
using System.Text;

using Endjin.FreeAgent.Client.OAuth2;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

// The login tests listen on loopback ports. Running them one at a time stops them racing each other for a port.
[TestClass]
[DoNotParallelize]
public class InteractiveLoginHelperTests
{
    private const string TokenEndpointPath = "/v2/token_endpoint";

    private ILogger<InteractiveLoginHelper> logger = null!;
    private TestHttpMessageHandler tokenHandler = null!;

    [TestInitialize]
    public void Setup()
    {
        this.logger = Substitute.For<ILogger<InteractiveLoginHelper>>();
        this.tokenHandler = new TestHttpMessageHandler();
        this.tokenHandler.SetupResponse(
            TokenEndpointPath,
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"access_token":"access-1","refresh_token":"refresh-1","token_type":"bearer","expires_in":3600}""",
                    Encoding.UTF8,
                    "application/json"),
            });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task LoginAsync_AuthorizationUrl_ContainsNonEmptyState(bool usePkce)
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder().WithUsePkce(usePkce));
        using LoopbackBrowser browser = new(CallbackState.Matching);
        helper.BrowserLauncher = browser.Launch;

        // Act
        await LoginAsync(helper);
        await browser.WaitForCallbackAsync();

        // Assert
        NameValueCollection query = ParseQuery(browser.AuthorizationUrls.ShouldHaveSingleItem());
        query["state"].ShouldNotBeNullOrWhiteSpace();
        (query["code_challenge"] != null).ShouldBe(usePkce);
    }

    [TestMethod]
    public async Task LoginAsync_TwoLogins_UseDifferentStateValues()
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using LoopbackBrowser browser = new(CallbackState.Matching);
        helper.BrowserLauncher = browser.Launch;

        // Act
        await LoginAsync(helper);
        await browser.WaitForCallbackAsync();
        await LoginAsync(helper);
        await browser.WaitForCallbackAsync();

        // Assert
        browser.AuthorizationUrls.Count.ShouldBe(2);
        string? firstState = ParseQuery(browser.AuthorizationUrls[0])["state"];
        string? secondState = ParseQuery(browser.AuthorizationUrls[1])["state"];
        firstState.ShouldNotBe(secondState);
    }

    [TestMethod]
    public async Task LoginAsync_CallbackWithMatchingState_ExchangesCodeForTokens()
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using LoopbackBrowser browser = new(CallbackState.Matching);
        helper.BrowserLauncher = browser.Launch;

        // Act
        InteractiveLoginResult result = await LoginAsync(helper);
        HttpResponseMessage callbackResponse = await browser.WaitForCallbackAsync();

        // Assert
        result.AccessToken.ShouldBe("access-1");
        result.RefreshToken.ShouldBe("refresh-1");
        this.tokenHandler.ShouldHaveBeenCalledOnce();
        (await this.tokenHandler.LastRequest!.Content!.ReadAsStringAsync()).ShouldContain("code=test-code");
        (await callbackResponse.Content.ReadAsStringAsync()).ShouldContain("Authorization Successful");
    }

    [TestMethod]
    [DataRow(CallbackState.Matching)]
    [DataRow(CallbackState.Wrong)]
    public async Task LoginAsync_CallbackResponse_AsksBrowserToCloseConnection(CallbackState callbackState)
    {
        // Arrange: the listener is disposed soon after the callback, so the connection must not be kept alive
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using LoopbackBrowser browser = new(callbackState);
        helper.BrowserLauncher = browser.Launch;

        // Act
        try
        {
            await LoginAsync(helper);
        }
        catch (InvalidOperationException) when (callbackState != CallbackState.Matching)
        {
            // A wrong state fails the login; the browser still gets a response.
        }

        HttpResponseMessage callbackResponse = await browser.WaitForCallbackAsync();

        // Assert
        callbackResponse.Headers.ConnectionClose.ShouldBe(true);
    }

    [TestMethod]
    [DataRow(CallbackState.Wrong)]
    [DataRow(CallbackState.Missing)]
    [DataRow(CallbackState.Empty)]
    public async Task LoginAsync_CallbackWithoutMatchingState_ThrowsWithoutTokenExchange(CallbackState callbackState)
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using LoopbackBrowser browser = new(callbackState);
        helper.BrowserLauncher = browser.Launch;

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(() => LoginAsync(helper));
        HttpResponseMessage callbackResponse = await browser.WaitForCallbackAsync();

        // Assert
        exception.Message.ShouldContain("state");
        this.tokenHandler.ShouldNotHaveBeenCalled();
        (await callbackResponse.Content.ReadAsStringAsync()).ShouldContain("Authorization Failed");
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task LoginAsync_WithoutUserMessage_WritesNothingToConsole()
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());

        // The launcher fails, as on a machine with no browser: the old code wrote the URL to the console then
        using LoopbackBrowser browser = new(CallbackState.Matching) { FailAfterLaunch = true };
        helper.BrowserLauncher = browser.Launch;

        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        using StringWriter capturedOut = new();
        using StringWriter capturedError = new();

        // Act
        try
        {
            Console.SetOut(capturedOut);
            Console.SetError(capturedError);

            await LoginAsync(helper);
            await browser.WaitForCallbackAsync();
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        // Assert
        capturedOut.ToString().ShouldBeEmpty();
        capturedError.ToString().ShouldBeEmpty();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LoginAsync_WithUserMessage_ReceivesAuthorizationUrl(bool browserFails)
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        List<string> messages = [];
        helper.UserMessage = message =>
        {
            lock (messages)
            {
                messages.Add(message);
            }
        };
        using LoopbackBrowser browser = new(CallbackState.Matching) { FailAfterLaunch = browserFails };
        helper.BrowserLauncher = browser.Launch;

        // Act
        await LoginAsync(helper);
        await browser.WaitForCallbackAsync();

        // Assert
        string authorizationUrl = browser.AuthorizationUrls.ShouldHaveSingleItem();
        messages.ShouldContain(message => message.Contains(authorizationUrl));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LoginAsync_LogsAuthorizationUrl_WithStateRedactedButUserMessageGetsFullUrl(bool browserFails)
    {
        // Arrange
        CapturingLogger<InteractiveLoginHelper> capturingLogger = new();
        InteractiveLoginHelper helper = new(new OAuth2OptionsBuilder(), new HttpClient(this.tokenHandler, false), capturingLogger);
        List<string> messages = [];
        helper.UserMessage = message =>
        {
            lock (messages)
            {
                messages.Add(message);
            }
        };
        using LoopbackBrowser browser = new(CallbackState.Matching) { FailAfterLaunch = browserFails };
        helper.BrowserLauncher = browser.Launch;

        // Act
        await LoginAsync(helper);
        await browser.WaitForCallbackAsync();

        // Assert
        string authorizationUrl = browser.AuthorizationUrls.ShouldHaveSingleItem();
        string state = ParseQuery(authorizationUrl)["state"].ShouldNotBeNull();
        IReadOnlyList<string> logMessages = capturingLogger.Messages;
        logMessages.ShouldContain(message => message.Contains("state=REDACTED"));
        logMessages.ShouldNotContain(message => message.Contains(state));
        messages.ShouldContain(message => message.Contains(authorizationUrl));
    }

    [TestMethod]
    public async Task LoginAsync_AlreadyCancelled_ThrowsWithoutOpeningBrowser()
    {
        // Arrange
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        int browserLaunches = 0;
        helper.BrowserLauncher = _ => Interlocked.Increment(ref browserLaunches);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        // Act & Assert
        Exception exception = await Should.ThrowAsync<Exception>(() => helper.LoginAsync(cancellationToken: cancellation.Token));
        exception.ShouldBeAssignableTo<OperationCanceledException>();
        browserLaunches.ShouldBe(0);
    }

    [TestMethod]
    public async Task LoginAsync_UserMessageThrows_IsNotReportedAsBrowserFailure()
    {
        // Arrange
        CapturingLogger<InteractiveLoginHelper> capturingLogger = new();
        InteractiveLoginHelper helper = new(new OAuth2OptionsBuilder(), new HttpClient(this.tokenHandler, false), capturingLogger);
        int messageCount = 0;
        InvalidOperationException messageException = new("The message sink failed");
        helper.UserMessage = _ =>
        {
            Interlocked.Increment(ref messageCount);
            throw messageException;
        };
        using LoopbackBrowser browser = new(CallbackState.Matching);
        helper.BrowserLauncher = browser.Launch;

        // Act
        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() => LoginAsync(helper));

        // The login stopped before it read the callback, so the simulated browser's request may fail; ignore it.
        try
        {
            await browser.WaitForCallbackAsync();
        }
        catch (Exception)
        {
        }

        // Assert
        thrown.ShouldBeSameAs(messageException);
        messageCount.ShouldBe(1);
        capturingLogger.Messages.ShouldNotContain(message => message.Contains("Failed to open browser"));
    }

    [TestMethod]
    [DataRow("/callbackX")]
    [DataRow("/callback/")]
    [DataRow("//callback")]
    public async Task LoginAsync_RequestForPathThatIsNotExactlyCallback_RespondsNotFoundAndKeepsWaiting(string path)
    {
        // Arrange: the earlier request carries a valid code and state, so only its path tells it apart
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using EarlyRequestBrowser browser = new(HttpMethod.Get, path);
        helper.BrowserLauncher = browser.Launch;

        // Act
        InteractiveLoginResult result = await LoginAsync(helper);
        HttpResponseMessage callbackResponse = await browser.WaitForCallbackAsync();

        // Assert
        browser.EarlyRequestPath.ShouldBe(path);
        browser.EarlyRequestStatus.ShouldBe(HttpStatusCode.NotFound);
        browser.EarlyRequestConnectionClose.ShouldBe(true);
        result.AccessToken.ShouldBe("access-1");
        this.tokenHandler.ShouldHaveBeenCalledOnce();
        (await callbackResponse.Content.ReadAsStringAsync()).ShouldContain("Authorization Successful");
    }

    [TestMethod]
    [DataRow("HEAD")]
    [DataRow("POST")]
    public async Task LoginAsync_CallbackWithMethodOtherThanGet_RespondsMethodNotAllowedAndKeepsWaiting(string method)
    {
        // Arrange: the earlier request carries a valid code and state, so only its method tells it apart
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using EarlyRequestBrowser browser = new(new HttpMethod(method), "/callback");
        helper.BrowserLauncher = browser.Launch;

        // Act
        InteractiveLoginResult result = await LoginAsync(helper);
        HttpResponseMessage callbackResponse = await browser.WaitForCallbackAsync();

        // Assert
        browser.EarlyRequestStatus.ShouldBe(HttpStatusCode.MethodNotAllowed);
        browser.EarlyRequestAllow.ShouldBe(["GET"]);
        browser.EarlyRequestConnectionClose.ShouldBe(true);
        result.AccessToken.ShouldBe("access-1");
        this.tokenHandler.ShouldHaveBeenCalledOnce();
        (await callbackResponse.Content.ReadAsStringAsync()).ShouldContain("Authorization Successful");
    }

    [TestMethod]
    public async Task LoginAsync_FaviconRequestBeforeCallback_RespondsNotFoundAndCompletesLogin()
    {
        // Arrange: the browser asks for /favicon.ico before it follows the redirect to the callback
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using HttpClient browserClient = new(new SocketsHttpHandler { UseProxy = false });
        HttpStatusCode? faviconStatus = null;
        Task<HttpResponseMessage>? callback = null;
        helper.BrowserLauncher = authorizationUrl =>
        {
            NameValueCollection query = ParseQuery(authorizationUrl);
            Uri redirectUri = new(query["redirect_uri"].ShouldNotBeNull());
            string state = query["state"].ShouldNotBeNull();
            callback = Task.Run(async () =>
            {
                using HttpResponseMessage favicon = await browserClient.GetAsync(new Uri(redirectUri, "/favicon.ico"));
                faviconStatus = favicon.StatusCode;
                return await browserClient.GetAsync($"{redirectUri}?code=test-code&state={Uri.EscapeDataString(state)}");
            });
        };

        // Act
        InteractiveLoginResult result = await LoginAsync(helper);
        HttpResponseMessage callbackResponse = await (callback ?? throw new InvalidOperationException("The browser launcher was not called"))
            .WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        result.AccessToken.ShouldBe("access-1");
        faviconStatus.ShouldBe(HttpStatusCode.NotFound);
        this.tokenHandler.ShouldHaveBeenCalledOnce();
        (await callbackResponse.Content.ReadAsStringAsync()).ShouldContain("Authorization Successful");
    }

    [TestMethod]
    public async Task LoginAsync_CancelledWhileWaitingAfterOtherRequest_ThrowsOperationCanceled()
    {
        // Arrange: the browser asks for /favicon.ico, then the login is cancelled before any callback arrives
        InteractiveLoginHelper helper = this.CreateHelper(new OAuth2OptionsBuilder());
        using HttpClient browserClient = new(new SocketsHttpHandler { UseProxy = false });
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));
        HttpStatusCode? faviconStatus = null;
        Task? browserWork = null;
        helper.BrowserLauncher = authorizationUrl =>
        {
            Uri redirectUri = new(ParseQuery(authorizationUrl)["redirect_uri"].ShouldNotBeNull());
            browserWork = Task.Run(async () =>
            {
                using HttpResponseMessage favicon = await browserClient.GetAsync(new Uri(redirectUri, "/favicon.ico"));
                faviconStatus = favicon.StatusCode;
                cancellation.Cancel();
            });
        };

        // Act
        Exception exception = await Should.ThrowAsync<Exception>(
            () => LoopbackLogin.RunOnFreePortAsync(port => helper.LoginAsync(port, cancellation.Token)));
        await (browserWork ?? throw new InvalidOperationException("The browser launcher was not called")).WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        exception.ShouldBeAssignableTo<OperationCanceledException>();
        faviconStatus.ShouldBe(HttpStatusCode.NotFound);
        this.tokenHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public void Constructor_WithValidOptions_CreatesInstance()
    {
        // Arrange
        OAuth2OptionsBuilder optionsBuilder = new();
        HttpClient httpClient = new();

        // Act
        InteractiveLoginHelper helper = new(optionsBuilder, httpClient, this.logger);

        // Assert
        helper.ShouldNotBeNull();
    }

    [TestMethod]
    public void Constructor_WithNullOptions_ThrowsArgumentNullException()
    {
        // Arrange
        OAuth2Options? options = null;
        HttpClient httpClient = new();

        // Act & Assert
        Should.Throw<ArgumentNullException>(() => new InteractiveLoginHelper(options!, httpClient, this.logger));
    }

    [TestMethod]
    public void Constructor_WithNullHttpClient_ThrowsArgumentNullException()
    {
        // Arrange
        OAuth2OptionsBuilder optionsBuilder = new();
        HttpClient? httpClient = null;

        // Act & Assert
        Should.Throw<ArgumentNullException>(() => new InteractiveLoginHelper(optionsBuilder, httpClient!, this.logger));
    }

    [TestMethod]
    public void Constructor_WithNullLogger_ThrowsArgumentNullException()
    {
        // Arrange
        OAuth2OptionsBuilder optionsBuilder = new();
        HttpClient httpClient = new();
        ILogger<InteractiveLoginHelper>? logger = null;

        // Act & Assert
        Should.Throw<ArgumentNullException>(() => new InteractiveLoginHelper(optionsBuilder, httpClient, logger!));
    }

    [TestMethod]
    public void Constructor_WithMissingClientId_ThrowsArgumentException()
    {
        // Arrange
        OAuth2OptionsBuilder optionsBuilder = new OAuth2OptionsBuilder()
            .WithEmptyClientId();
        HttpClient httpClient = new();

        // Act & Assert
        ArgumentException exception = Should.Throw<ArgumentException>(() => new InteractiveLoginHelper(optionsBuilder, httpClient, this.logger));
        exception.Message.ShouldContain("ClientId is required");
    }

    [TestMethod]
    public void Constructor_WithMissingClientSecret_ThrowsArgumentException()
    {
        // Arrange
        OAuth2OptionsBuilder optionsBuilder = new OAuth2OptionsBuilder()
            .WithEmptyClientSecret();
        HttpClient httpClient = new();

        // Act & Assert
        ArgumentException exception = Should.Throw<ArgumentException>(() => new InteractiveLoginHelper(optionsBuilder, httpClient, this.logger));
        exception.Message.ShouldContain("ClientSecret is required");
    }

    [TestMethod]
    public void InteractiveLoginResult_WithValidData_CreatesInstance()
    {
        // Arrange & Act
        InteractiveLoginResult result = new()
        {
            AccessToken = "test_access_token",
            RefreshToken = "test_refresh_token",
            ExpiresAt = DateTime.UtcNow.AddHours(1),
            ExpiresInSeconds = 3600,
            TokenType = "Bearer"
        };

        // Assert
        result.AccessToken.ShouldBe("test_access_token");
        result.RefreshToken.ShouldBe("test_refresh_token");
        result.ExpiresInSeconds.ShouldBe(3600);
        result.TokenType.ShouldBe("Bearer");
        result.ExpiresAt.ShouldBeGreaterThan(DateTime.UtcNow);
    }

    [TestMethod]
    public void InteractiveLoginResult_RequiredProperties_EnforcedByCompiler()
    {
        // This test verifies that the InteractiveLoginResult uses 'required' properties
        // by attempting to create an instance without specifying all required properties.
        // Note: This is more of a compile-time check, but we can verify runtime behavior.

        // Act & Assert - Should compile because all required properties are provided
        Should.NotThrow(() =>
        {
            _ = new InteractiveLoginResult
            {
                AccessToken = "token",
                RefreshToken = "refresh",
                ExpiresAt = DateTime.UtcNow,
                ExpiresInSeconds = 3600,
                TokenType = "Bearer"
            };
        });
    }

    private static async Task<InteractiveLoginResult> LoginAsync(InteractiveLoginHelper helper)
    {
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(30));
        return await LoopbackLogin.RunOnFreePortAsync(port => helper.LoginAsync(port, cancellation.Token));
    }

    private static NameValueCollection ParseQuery(string url) => LoopbackLogin.ParseQuery(url);

    private InteractiveLoginHelper CreateHelper(OAuth2Options options)
    {
        return new InteractiveLoginHelper(options, new HttpClient(this.tokenHandler, false), this.logger);
    }

    /// <summary>
    /// Stands in for a browser that sends one other request, with the callback's valid code and state, before
    /// it sends the real callback: a GET to the redirect URI with the same query.
    /// </summary>
    private sealed class EarlyRequestBrowser(HttpMethod earlyMethod, string earlyPath) : IDisposable
    {
        private readonly HttpClient httpClient = new(new SocketsHttpHandler { UseProxy = false });
        private Task<HttpResponseMessage>? callback;

        public string? EarlyRequestPath { get; private set; }

        public HttpStatusCode? EarlyRequestStatus { get; private set; }

        public bool? EarlyRequestConnectionClose { get; private set; }

        public IReadOnlyList<string> EarlyRequestAllow { get; private set; } = [];

        public void Launch(string authorizationUrl)
        {
            NameValueCollection query = ParseQuery(authorizationUrl);
            Uri redirectUri = new(query["redirect_uri"].ShouldNotBeNull());
            string callbackQuery = $"?code=test-code&state={Uri.EscapeDataString(query["state"].ShouldNotBeNull())}";
            Uri earlyUri = new($"{redirectUri.GetLeftPart(UriPartial.Authority)}{earlyPath}{callbackQuery}");

            this.callback = Task.Run(async () =>
            {
                using HttpRequestMessage earlyRequest = new(earlyMethod, earlyUri);
                using HttpResponseMessage earlyResponse = await this.httpClient.SendAsync(earlyRequest);
                this.EarlyRequestPath = earlyRequest.RequestUri!.AbsolutePath;
                this.EarlyRequestStatus = earlyResponse.StatusCode;
                this.EarlyRequestConnectionClose = earlyResponse.Headers.ConnectionClose;
                this.EarlyRequestAllow = [.. earlyResponse.Content.Headers.Allow];
                return await this.httpClient.GetAsync($"{redirectUri}{callbackQuery}");
            });
        }

        public async Task<HttpResponseMessage> WaitForCallbackAsync()
        {
            Task<HttpResponseMessage> request = this.callback ?? throw new InvalidOperationException("The browser launcher was not called");
            return await request.WaitAsync(TimeSpan.FromSeconds(30));
        }

        public void Dispose() => this.httpClient.Dispose();
    }
}
