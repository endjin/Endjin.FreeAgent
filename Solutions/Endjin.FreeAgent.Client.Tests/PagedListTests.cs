// <copyright file="PagedListTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Corvus.Retry.Strategies;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers the page size that <see cref="ClientBase.ExecuteRequestAndFollowLinksAsync{T}"/> asks for, and the
/// single-page reads of <see cref="ClientBase.ExecutePageRequestAsync{TRoot, T}"/>.
/// </summary>
[TestClass]
public class PagedListTests
{
    private const string UsersPage1 = """{"users":[{"first_name":"Page1"}]}""";
    private const string UsersPage2 = """{"users":[{"first_name":"Page2"}]}""";

    private MemoryCache cache = null!;
    private TestHttpMessageHandler messageHandler = null!;
    private HttpClient httpClient = null!;
    private FreeAgentClient freeAgentClient = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.messageHandler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.messageHandler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);

        this.freeAgentClient = new FreeAgentClient(new FreeAgentOptionsBuilder().Build(), this.cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(this.freeAgentClient, httpClientFactory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.messageHandler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    public void MaximumPerPage_IsFreeAgentsLimit()
    {
        ClientBase.MaximumPerPage.ShouldBe(100);
    }

    [TestMethod]
    [DataRow("v2/users", "/v2/users?per_page=100")]
    [DataRow("v2/users?view=all", "/v2/users?view=all&per_page=100")]
    [DataRow("v2/users?view=all&page=3", "/v2/users?view=all&page=3&per_page=100")]
    public async Task ExecuteRequestAndFollowLinksAsync_FirstRequest_AsksForTheMaximumPageSize(string path, string expectedPathAndQuery)
    {
        // Arrange
        this.messageHandler.Response = Json(UsersPage1);

        // Act
        await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, path));

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.LastRequest!.RequestUri!.PathAndQuery.ShouldBe(expectedPathAndQuery);
    }

    [TestMethod]
    [DataRow("v2/users?per_page=25")]
    [DataRow("v2/users?view=all&per_page=50")]
    [DataRow("v2/users?per_page=100&view=all")]
    public async Task ExecuteRequestAndFollowLinksAsync_UriAlreadyHasPerPage_SendsItUnchanged(string path)
    {
        // Arrange
        this.messageHandler.Response = Json(UsersPage1);

        // Act
        await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, path));

        // Assert
        this.messageHandler.LastRequest!.RequestUri!.PathAndQuery.ShouldBe("/" + path);
    }

    [TestMethod]
    [DataRow("https://api.freeagent.com/v2/users?page=2&per_page=100")]
    [DataRow("https://api.freeagent.com/v2/users?page=2")]
    [DataRow("https://api.freeagent.com/v2/users?per_page=7&page=2&view=all")]
    public async Task ExecuteRequestAndFollowLinksAsync_NextLink_IsFollowedExactlyAsSent(string nextLink)
    {
        // Arrange
        HttpResponseMessage firstPage = Json(UsersPage1);
        firstPage.Headers.Add("Link", $"<{nextLink}>; rel=\"next\"");
        this.messageHandler.Response = firstPage;
        this.messageHandler.SetupResponse("page=2", Json(UsersPage2));

        // Act
        List<UsersRoot> pages = await this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, "v2/users?per_page=100"));

        // Assert
        pages.SelectMany(page => page.Users).Select(user => user.FirstName).ShouldBe(["Page1", "Page2"]);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        this.messageHandler.GetRequest(0)!.RequestUri!.AbsoluteUri.ShouldBe("https://api.freeagent.com/v2/users?per_page=100");
        this.messageHandler.GetRequest(1)!.RequestUri!.AbsoluteUri.ShouldBe(nextLink);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_ListMethod_AsksForTheMaximumPageSizeOnlyOnTheFirstPage()
    {
        // Arrange: FreeAgent's next link keeps the per_page of the request.
        HttpResponseMessage firstPage = Json("""{"expenses":[{"description":"Page1"}]}""");
        firstPage.Headers.Add("Link", "<https://api.freeagent.com/v2/expenses?view=recent&page=2&per_page=100>; rel=\"next\"");
        this.messageHandler.Response = firstPage;
        this.messageHandler.SetupResponse("page=2", Json("""{"expenses":[{"description":"Page2"}]}"""));

        // Act
        IEnumerable<Expense> expenses = await this.freeAgentClient.Expenses.GetAllAsync(view: "recent");

        // Assert
        expenses.Select(expense => expense.Description).ShouldBe(["Page1", "Page2"]);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        this.messageHandler.GetRequest(0)!.RequestUri!.PathAndQuery.ShouldBe("/v2/expenses?view=recent&per_page=100");
        this.messageHandler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe("/v2/expenses?view=recent&page=2&per_page=100");
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_NextLinkBackToTheUriAsGiven_Throws()
    {
        // Arrange: the first request adds per_page, but a link back to the page as given is still a loop.
        HttpResponseMessage firstPage = Json(UsersPage1);
        firstPage.Headers.Add("Link", "<https://api.freeagent.com/v2/users>; rel=\"next\"");
        this.messageHandler.Response = firstPage;

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            () => this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, "v2/users")));

        // Assert
        exception.Message.ShouldContain("already requested");
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_NextLinkBackToTheUriAsSent_Throws()
    {
        // Arrange
        HttpResponseMessage firstPage = Json(UsersPage1);
        firstPage.Headers.Add("Link", "<https://api.freeagent.com/v2/users?per_page=100>; rel=\"next\"");
        this.messageHandler.Response = firstPage;

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            () => this.freeAgentClient.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri(this.freeAgentClient.ApiBaseUrl, "v2/users")));

        // Assert
        exception.Message.ShouldContain("already requested");
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    [DataRow("v2/users", "/v2/users?page=3&per_page=50")]
    [DataRow("v2/users?view=all", "/v2/users?view=all&page=3&per_page=50")]
    [DataRow("v2/users?page=9&view=all&per_page=7", "/v2/users?view=all&page=3&per_page=50")]
    [DataRow("v2/users?per_page=7&page=9&page=8", "/v2/users?page=3&per_page=50")]
    public async Task ExecutePageRequestAsync_SetsPageAndPerPage_ReplacingAnyInTheUri(string path, string expectedPathAndQuery)
    {
        // Arrange
        this.messageHandler.Response = Json(UsersPage1);

        // Act
        FreeAgentPage<User> page = await this.ReadUsersPageAsync(path, page: 3, perPage: 50);

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
        this.messageHandler.LastRequest!.RequestUri!.PathAndQuery.ShouldBe(expectedPathAndQuery);
        page.Page.ShouldBe(3);
        page.PerPage.ShouldBe(50);
        page.Items.Select(user => user.FirstName).ShouldBe(["Page1"]);
    }

    [TestMethod]
    public async Task ExecutePageRequestAsync_ResponseHasANextLink_SendsOneRequestAndReportsANextPage()
    {
        // Arrange
        HttpResponseMessage response = Json(UsersPage1);
        response.Headers.Add("Link", "<https://api.freeagent.com/v2/users?page=2&per_page=1>; rel=\"next\", <https://api.freeagent.com/v2/users?page=5&per_page=1>; rel=\"last\"");
        this.messageHandler.Response = response;
        this.messageHandler.SetupResponse("page=2", Json(UsersPage2));

        // Act
        FreeAgentPage<User> page = await this.ReadUsersPageAsync("v2/users", page: 1, perPage: 1);

        // Assert
        this.messageHandler.ShouldHaveBeenCalledOnce();
        page.HasNextPage.ShouldBeTrue();
        page.Items.Select(user => user.FirstName).ShouldBe(["Page1"]);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("<https://api.freeagent.com/v2/users?page=1&per_page=1>; rel=\"prev\", <https://api.freeagent.com/v2/users?page=1&per_page=1>; rel=\"first\"")]
    public async Task ExecutePageRequestAsync_ResponseHasNoNextLink_ReportsNoNextPage(string? link)
    {
        // Arrange
        HttpResponseMessage response = Json(UsersPage1);
        if (link is not null)
        {
            response.Headers.Add("Link", link);
        }

        this.messageHandler.Response = response;

        // Act
        FreeAgentPage<User> page = await this.ReadUsersPageAsync("v2/users", page: 2, perPage: 1);

        // Assert
        page.HasNextPage.ShouldBeFalse();
        this.messageHandler.ShouldHaveBeenCalledOnce();
    }

    [TestMethod]
    [DataRow("123", 123)]
    [DataRow("0", 0)]
    [DataRow(" 42 ", 42)]
    [DataRow(null, null)]
    [DataRow("abc", null)]
    [DataRow("-1", null)]
    [DataRow("1.5", null)]
    [DataRow("", null)]
    [DataRow("99999999999", null)]
    public async Task ExecutePageRequestAsync_TotalCountHeader_IsReadWhenItIsANonNegativeWholeNumber(string? header, int? expected)
    {
        // Arrange
        HttpResponseMessage response = Json(UsersPage1);
        if (header is not null)
        {
            response.Headers.TryAddWithoutValidation("X-Total-Count", header);
        }

        this.messageHandler.Response = response;

        // Act
        FreeAgentPage<User> page = await this.ReadUsersPageAsync("v2/users", page: 1, perPage: 25);

        // Assert
        page.TotalCount.ShouldBe(expected);
    }

    [TestMethod]
    public async Task ExecutePageRequestAsync_SelectorReturnsNull_ReturnsNoItems()
    {
        // Arrange
        this.messageHandler.Response = Json("""{"expenses":null}""");

        // Act
        FreeAgentPage<Expense> page = await this.freeAgentClient.ExecutePageRequestAsync<ExpensesRoot, Expense>(
            new Uri(this.freeAgentClient.ApiBaseUrl, "v2/expenses"), 1, 10, root => root.Expenses);

        // Assert
        page.Items.ShouldBeEmpty();
    }

    [TestMethod]
    [DataRow(0, 1, "page")]
    [DataRow(-1, 1, "page")]
    [DataRow(1, 0, "perPage")]
    [DataRow(1, -5, "perPage")]
    [DataRow(1, ClientBase.MaximumPerPage + 1, "perPage")]
    public async Task ExecutePageRequestAsync_PageOrPerPageOutOfRange_ThrowsAndSendsNothing(int page, int perPage, string parameterName)
    {
        // Act
        ArgumentOutOfRangeException exception = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => this.ReadUsersPageAsync("v2/users", page, perPage));

        // Assert
        exception.ParamName.ShouldBe(parameterName);
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(1000, ClientBase.MaximumPerPage)]
    public async Task ExecutePageRequestAsync_PageAndPerPageAtTheirLimits_AreSent(int page, int perPage)
    {
        // Arrange
        this.messageHandler.Response = Json(UsersPage1);

        // Act
        await this.ReadUsersPageAsync("v2/users", page, perPage);

        // Assert
        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe($"?page={page}&per_page={perPage}");
    }

    [TestMethod]
    public async Task ExecutePageRequestAsync_SendsTheBearerToken()
    {
        // Arrange
        this.messageHandler.Response = Json(UsersPage1);

        // Act
        await this.ReadUsersPageAsync("v2/users", page: 1, perPage: 10);

        // Assert
        this.messageHandler.LastRequest!.Headers.Authorization!.Scheme.ShouldBe("Bearer");
        this.messageHandler.LastRequest.Headers.Authorization.Parameter.ShouldBe("test-token");
    }

    [TestMethod]
    public async Task ExecutePageRequestAsync_UnauthorizedThenOk_RefreshesTheTokenOnceAndReplaysTheSamePage()
    {
        // Arrange
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        provider.GetAccessTokenAsync(false, Arg.Any<CancellationToken>()).Returns("old-token");
        provider.GetAccessTokenAsync(true, Arg.Any<CancellationToken>()).Returns("new-token");
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(this.messageHandler, disposeHandler: false));
        FreeAgentClient client = new(provider, this.cache, httpClientFactory, Substitute.For<ILoggerFactory>())
        {
            RetryStrategyFactory = () => new Count(1),
        };
        this.messageHandler.SetupResponseSequence("v2/users", new HttpResponseMessage(HttpStatusCode.Unauthorized), Json(UsersPage1));

        // Act
        FreeAgentPage<User> page = await client.ExecutePageRequestAsync<UsersRoot, User>(
            new Uri(client.ApiBaseUrl, "v2/users"), 2, 10, root => root.Users);

        // Assert
        page.Items.Select(user => user.FirstName).ShouldBe(["Page1"]);
        this.messageHandler.ShouldHaveBeenCalledTimes(2);
        await provider.Received(1).GetAccessTokenAsync(true, Arg.Any<CancellationToken>());
        this.messageHandler.GetRequest(0)!.Headers.Authorization!.Parameter.ShouldBe("old-token");
        this.messageHandler.GetRequest(1)!.Headers.Authorization!.Parameter.ShouldBe("new-token");
        this.messageHandler.GetRequest(1)!.RequestUri!.PathAndQuery.ShouldBe("/v2/users?page=2&per_page=10");
    }

    [TestMethod]
    public async Task ExecutePageRequestAsync_ErrorResponse_ThrowsTheApiException()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.NotFound);

        // Act
        FreeAgentApiException exception = await Should.ThrowAsync<FreeAgentApiException>(
            () => this.ReadUsersPageAsync("v2/users", page: 1, perPage: 10));

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task ExecutePageRequestAsync_UriOnAnotherHost_ThrowsAndSendsNothing()
    {
        // Act
        await Should.ThrowAsync<InvalidOperationException>(
            () => this.freeAgentClient.ExecutePageRequestAsync<UsersRoot, User>(new Uri("https://evil.example/v2/users"), 1, 10, root => root.Users));

        // Assert
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    private Task<FreeAgentPage<User>> ReadUsersPageAsync(string path, int page, int perPage) =>
        this.freeAgentClient.ExecutePageRequestAsync<UsersRoot, User>(
            new Uri(this.freeAgentClient.ApiBaseUrl, path), page, perPage, root => root.Users);

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}
