// <copyright file="BankFeedsTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class BankFeedsTests
{
    private MemoryCache cache = null!;
    private HttpClient httpClient = null!;
    private TestHttpMessageHandler messageHandler = null!;
    private BankFeeds bankFeeds = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.messageHandler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);

        FreeAgentClient freeAgentClient = new(
            new FreeAgentOptionsBuilder().Build(),
            this.cache,
            httpClientFactory,
            Substitute.For<ILoggerFactory>());

        await TestHelper.SetupForTestingAsync(freeAgentClient, httpClientFactory);
        this.bankFeeds = new BankFeeds(freeAgentClient, this.cache);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache?.Dispose();
        this.httpClient?.Dispose();
        this.messageHandler?.Dispose();
    }

    [TestMethod]
    public async Task GetByIdAsync_ValidResponse_ReturnsTheBankFeed()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"bank_feed\":{\"url\":\"https://api.freeagent.com/v2/bank_feeds/7\"," +
                "\"bank_account\":\"https://api.freeagent.com/v2/bank_accounts/1\",\"state\":\"enabled\"}}",
                Encoding.UTF8,
                "application/json"),
        };

        // Act
        BankFeed result = await this.bankFeeds.GetByIdAsync("7");

        // Assert
        result.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/bank_feeds/7"));
        result.BankAccount.ShouldBe(new Uri("https://api.freeagent.com/v2/bank_accounts/1"));
        result.State.ShouldBe("enabled");
        this.messageHandler.ShouldHaveBeenCalledWithUri("/v2/bank_feeds/7");
    }


    [TestMethod]
    public async Task GetByIdAsync_ResponseWithoutBankFeed_ThrowsAndDoesNotCacheTheMissingBankFeed()
    {
        // Arrange
        this.messageHandler.Response = Json("{}");

        // Act & Assert: a response without a bank feed throws.
        await Should.ThrowAsync<InvalidOperationException>(() => this.bankFeeds.GetByIdAsync("7"));

        // The next call makes a new request, and a valid result is returned.
        this.messageHandler.Response = Json("{\"bank_feed\":{\"url\":\"https://api.freeagent.com/v2/bank_feeds/7\",\"state\":\"enabled\"}}");
        BankFeed bankFeed = await this.bankFeeds.GetByIdAsync("7");
        bankFeed.State.ShouldBe("enabled");
        this.messageHandler.ShouldHaveBeenCalledTimes(2);

        // The valid result is cached.
        (await this.bankFeeds.GetByIdAsync("7")).State.ShouldBe("enabled");
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}
