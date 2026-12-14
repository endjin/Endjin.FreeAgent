// <copyright file="InteractiveLoginHelperTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web;

using Endjin.FreeAgent.Client.OAuth2;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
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
        return await helper.LoginAsync(GetFreeLoopbackPort(), cancellation.Token);
    }

    private static int GetFreeLoopbackPort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static NameValueCollection ParseQuery(string url) => HttpUtility.ParseQueryString(new Uri(url).Query);

    private InteractiveLoginHelper CreateHelper(OAuth2Options options)
    {
        return new InteractiveLoginHelper(options, new HttpClient(this.tokenHandler, false), this.logger);
    }

    /// <summary>
    /// The state value that the simulated browser sends back in the callback.
    /// </summary>
    public enum CallbackState
    {
        Matching,
        Wrong,
        Missing,
        Empty,
    }

    /// <summary>
    /// Stands in for the browser: instead of opening the authorization URL, it requests the callback URL on the
    /// loopback listener, as FreeAgent would redirect the browser to after the user approved the app.
    /// </summary>
    private sealed class LoopbackBrowser(CallbackState callbackState) : IDisposable
    {
        private readonly HttpClient httpClient = new(new SocketsHttpHandler { UseProxy = false });
        private Task<HttpResponseMessage>? callback;

        public List<string> AuthorizationUrls { get; } = [];

        public bool FailAfterLaunch { get; init; }

        public void Launch(string authorizationUrl)
        {
            this.AuthorizationUrls.Add(authorizationUrl);

            NameValueCollection query = ParseQuery(authorizationUrl);
            string redirectUri = query["redirect_uri"].ShouldNotBeNull();
            string state = query["state"] ?? string.Empty;

            string callbackUrl = callbackState switch
            {
                CallbackState.Matching => $"{redirectUri}?code=test-code&state={Uri.EscapeDataString(state)}",
                CallbackState.Wrong => $"{redirectUri}?code=test-code&state={Uri.EscapeDataString(state + "x")}",
                CallbackState.Missing => $"{redirectUri}?code=test-code",
                CallbackState.Empty => $"{redirectUri}?code=test-code&state=",
                _ => throw new ArgumentOutOfRangeException(nameof(callbackState)),
            };

            this.callback = Task.Run(() => this.httpClient.GetAsync(callbackUrl));

            if (this.FailAfterLaunch)
            {
                throw new InvalidOperationException("Simulated failure to open a browser");
            }
        }

        public async Task<HttpResponseMessage> WaitForCallbackAsync()
        {
            Task<HttpResponseMessage> request = this.callback ?? throw new InvalidOperationException("The browser launcher was not called");
            return await request.WaitAsync(TimeSpan.FromSeconds(30));
        }

        public void Dispose() => this.httpClient.Dispose();
    }
}
