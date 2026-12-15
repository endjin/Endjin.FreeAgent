// <copyright file="PageLimitTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that following next-page links ends: a link back to a page already requested, or a list longer
/// than <see cref="ClientBase.MaximumPageCount"/> pages, throws instead of requesting pages for ever.
/// </summary>
[TestClass]
public class PageLimitTests
{
    private MemoryCache cache = null!;
    private PagingHandler handler = null!;
    private HttpClient httpClient = null!;
    private FreeAgentClient client = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new PagingHandler();
        this.httpClient = new HttpClient(this.handler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
        this.client = new FreeAgentClient(new FreeAgentOptionsBuilder().Build(), this.cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(this.client, httpClientFactory).ConfigureAwait(false);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.handler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_NextLinkPointsToTheSamePage_Throws()
    {
        // Arrange
        this.handler.NextLink = page => "<https://api.freeagent.com/v2/users?page=1>; rel=\"next\"";

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1"))).ConfigureAwait(false);

        // Assert
        exception.Message.ShouldContain("already requested");
        exception.Message.ShouldNotContain("page=1");
        this.handler.Requests.ShouldBe(1);
    }

    [TestMethod]
    [DataRow("<https://api.freeagent.com/v2/users?page=1#two>; rel=\"next\"")]
    [DataRow("<#two>; rel=\"next\"")]
    public async Task ExecuteRequestAndFollowLinksAsync_NextLinkDiffersFromTheSamePageOnlyByAFragment_Throws(string link)
    {
        // Arrange: a fragment is not sent, so the link requests page 1 again.
        this.handler.NextLink = page => link;

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1"))).ConfigureAwait(false);

        // Assert
        exception.Message.ShouldContain("already requested");
        this.handler.Requests.ShouldBe(1);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_NextLinkAnchoredToAnotherList_IsNotFollowed()
    {
        // Arrange: the only next link describes the contacts list, not the users page that was requested.
        this.handler.NextLink = page => "<?page=2>; anchor=\"/v2/contacts\"; rel=\"next\"";

        // Act
        List<UsersRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1")).ConfigureAwait(false);

        // Assert
        pages.Count.ShouldBe(1);
        this.handler.Requests.ShouldBe(1);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_FirstUriHasAFragmentAndTheNextLinkDoesNot_Throws()
    {
        // Arrange
        this.handler.NextLink = page => "<https://api.freeagent.com/v2/users?page=1>; rel=\"next\"";

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1#top"))).ConfigureAwait(false);

        // Assert
        exception.Message.ShouldContain("already requested");
        this.handler.Requests.ShouldBe(1);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsyncEnumerable_NextLinksFormACycle_YieldsEachPageOnceThenThrows()
    {
        // Arrange: page 1 -> 2 -> 3 -> 2.
        this.handler.NextLink = page => $"<https://api.freeagent.com/v2/users?page={(page == 3 ? 2 : page + 1)}>; rel=\"next\"";
        List<UsersRoot> pages = [];

        // Act
        await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await foreach (UsersRoot page in this.client.ExecuteRequestAndFollowLinksAsyncEnumerable<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1")))
            {
                pages.Add(page);
            }
        }).ConfigureAwait(false);

        // Assert
        pages.Count.ShouldBe(3);
        this.handler.Requests.ShouldBe(3);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_MoreThanTheMaximumPageCount_ThrowsAfterTheMaximum()
    {
        // Arrange: every page links to a new next page.
        this.handler.NextLink = page => $"<https://api.freeagent.com/v2/users?page={page + 1}>; rel=\"next\"";

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1"))).ConfigureAwait(false);

        // Assert
        exception.Message.ShouldContain(ClientBase.MaximumPageCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        this.handler.Requests.ShouldBe(ClientBase.MaximumPageCount);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_ExactlyTheMaximumPageCount_ReturnsEveryPage()
    {
        // Arrange: the last allowed page has no next link.
        this.handler.NextLink = page => page < ClientBase.MaximumPageCount ? $"<https://api.freeagent.com/v2/users?page={page + 1}>; rel=\"next\"" : null;

        // Act
        List<UsersRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1")).ConfigureAwait(false);

        // Assert
        pages.Count.ShouldBe(ClientBase.MaximumPageCount);
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_RelativeNextLink_IsFollowedOnTheApiOrigin()
    {
        // Arrange
        this.handler.NextLink = page => page == 1 ? "</v2/users?page=2>; rel=\"next\"" : null;

        // Act
        List<UsersRoot> pages = await this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1")).ConfigureAwait(false);

        // Assert
        pages.Count.ShouldBe(2);
        this.handler.LastUri!.AbsoluteUri.ShouldBe("https://api.freeagent.com/v2/users?page=2");
    }

    [TestMethod]
    public async Task ExecuteRequestAndFollowLinksAsync_RelativeNextLinkToAnotherHost_ThrowsWithoutFollowingIt()
    {
        // Arrange: a network-path reference resolves to another host.
        this.handler.NextLink = page => "<//evil.example/v2/users?page=2>; rel=\"next\"";

        // Act
        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(
            this.client.ExecuteRequestAndFollowLinksAsync<UsersRoot>(new Uri("https://api.freeagent.com/v2/users?page=1"))).ConfigureAwait(false);

        // Assert
        exception.Message.ShouldContain("evil.example");
        this.handler.Requests.ShouldBe(1);
    }

    /// <summary>
    /// Answers every request with an empty users page and a next link chosen by <see cref="NextLink"/>
    /// from the requested page number.
    /// </summary>
    private sealed class PagingHandler : HttpMessageHandler
    {
        private int requests;

        public Func<int, string?> NextLink { get; set; } = _ => null;

        public int Requests => this.requests;

        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this.requests);
            this.LastUri = request.RequestUri;

            // The first request also carries per_page=100, so read the page parameter by name.
            int page = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["page"]!, System.Globalization.CultureInfo.InvariantCulture);

            HttpResponseMessage response = new(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"users\":[]}", Encoding.UTF8, "application/json"),
            };

            if (this.NextLink(page) is string link)
            {
                response.Headers.TryAddWithoutValidation("Link", link);
            }

            return Task.FromResult(response);
        }
    }
}
