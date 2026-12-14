// <copyright file="FreeAgentApiExceptionTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers <see cref="FreeAgentApiException"/>: what it carries from a failed response, and that the
/// request pipeline and <see cref="HttpResponseMessageExtensions.ReadContentAsJsonAsync{T}"/> throw it.
/// </summary>
[TestClass]
public class FreeAgentApiExceptionTests
{
    private const string ContactsPath = "v2/contacts";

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

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    [DataRow("{\"errors\":[{\"message\":\"Name is required\"},{\"message\":\"Email is invalid\"}]}", new[] { "Name is required", "Email is invalid" })]
    [DataRow("{\"errors\":{\"error\":{\"message\":\"Profile is in use\"}}}", new[] { "Profile is in use" })]
    [DataRow("{\"errors\":{\"email\":[\"is invalid\",\"is taken\"],\"name\":[\"is required\"]}}", new[] { "email: is invalid", "email: is taken", "name: is required" })]
    [DataRow("{\"error\":\"Access denied\"}", new[] { "Access denied" })]
    public async Task PostJsonAsync_UnprocessableEntity_ParsesTheErrors(string body, string[] expectedErrors)
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.PostJsonAsync(this.ContactsUri, new ContactRoot(), CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        exception.Errors.ShouldBe(expectedErrors);
        exception.ResponseBody.ShouldBe(body);
        exception.Method.ShouldBe(HttpMethod.Post);
        exception.RequestUri.ShouldBe(this.ContactsUri);
        exception.Message.ShouldContain(string.Join("; ", expectedErrors));
    }

    [TestMethod]
    public async Task GetAsync_NonJsonBody_HasNoErrorsAndKeepsTheRawBody()
    {
        // Arrange
        const string body = "<html><body>Bad gateway</body></html>";
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/html"),
        };

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        exception.Errors.ShouldBeEmpty();
        exception.ResponseBody.ShouldBe(body);
    }

    [TestMethod]
    public async Task GetAsync_EmptyBody_HasNoErrorsAndNoBody()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.NotFound);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        exception.Errors.ShouldBeEmpty();
        exception.ResponseBody.ShouldBeNull();
    }

    [TestMethod]
    public async Task GetAsync_Failure_IsCaughtAsHttpRequestException()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("{\"errors\":[{\"message\":\"Bad\"}]}", Encoding.UTF8, "application/json"),
        };
        HttpRequestException? caught = null;

        // Act
        try
        {
            using HttpResponseMessage response = await this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None);
        }
        catch (HttpRequestException ex)
        {
            caught = ex;
        }

        // Assert
        caught.ShouldNotBeNull();
        caught.ShouldBeOfType<FreeAgentApiException>();
        caught.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [TestMethod]
    public async Task GetAsync_Failure_MessageHasMethodPathAndStatusButNoQueryString()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Forbidden);
        Uri uri = new(this.freeAgentClient.ApiBaseUrl, "v2/contacts?view=secret-value");

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(uri, CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("GET");
        exception.Message.ShouldContain("/v2/contacts");
        exception.Message.ShouldContain("403");
        exception.Message.ShouldNotContain("secret-value");
        exception.Message.ShouldNotContain("test-token");
    }

    [TestMethod]
    public async Task GetAsync_LargeBody_IsCappedAt64Kilobytes()
    {
        // Arrange
        string body = new('x', (64 * 1024) + 100);
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain"),
        };

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None));

        // Assert
        exception.ResponseBody!.Length.ShouldBe(64 * 1024);
    }

    [TestMethod]
    public async Task GetAsync_RetryAfterDate_SetsRetryAfter()
    {
        // Arrange
        HttpResponseMessage response = new(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(120));
        this.messageHandler.Response = response;

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None));

        // Assert
        exception.RetryAfter.ShouldNotBeNull();
        exception.RetryAfter.Value.ShouldBeGreaterThan(TimeSpan.FromSeconds(60));
        exception.RetryAfter.Value.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(120));
    }

    [TestMethod]
    public async Task GetAsync_NoRetryAfter_LeavesRetryAfterNull()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.freeAgentClient.GetAsync(this.ContactsUri, CancellationToken.None));

        // Assert
        exception.RetryAfter.ShouldBeNull();
    }

    [TestMethod]
    public async Task ReadContentAsJsonAsync_UnprocessableEntity_ThrowsFreeAgentApiExceptionWithErrors()
    {
        // Arrange
        using HttpResponseMessage response = new(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("{\"errors\":[{\"message\":\"Name is required\"}]}", Encoding.UTF8, "application/json"),
            RequestMessage = new HttpRequestMessage(HttpMethod.Put, this.ContactsUri),
        };

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => response.ReadContentAsJsonAsync<ContactRoot>());

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        exception.Errors.ShouldBe(["Name is required"]);
        exception.Method.ShouldBe(HttpMethod.Put);
        exception.RequestUri.ShouldBe(this.ContactsUri);
    }

    [TestMethod]
    public void Constructor_SetsTheBaseStatusCode()
    {
        // Act
        FreeAgentApiException exception = new(HttpStatusCode.Conflict, HttpMethod.Delete, null, ["In use"], "{}", null);

        // Assert
        ((HttpRequestException)exception).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        exception.Message.ShouldContain("DELETE");
        exception.Message.ShouldContain("409");
        exception.Message.ShouldContain("In use");
    }

    private Uri ContactsUri => new(this.freeAgentClient.ApiBaseUrl, ContactsPath);
}
