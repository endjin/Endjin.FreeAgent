// <copyright file="TimeslipsTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class TimeslipsTests
{
    private MemoryCache cache = null!;
    private IHttpClientFactory httpClientFactory = null!;
    private ILoggerFactory loggerFactory = null!;
    private FreeAgentClient freeAgentClient = null!;
    private Timeslips timeslips = null!;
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

        // Use proper initialization with TestOAuth2Service
        await TestHelper.SetupForTestingAsync(this.freeAgentClient, this.httpClientFactory);

        this.timeslips = new Timeslips(this.freeAgentClient, this.cache);
    }

    [TestMethod]
    public async Task CreateAsync_ReturnsCreatedTimeslip()
    {
        // Arrange
        Timeslip newTimeslip = new()
        {
            DatedOn = DateOnly.Parse("2024-01-15", CultureInfo.InvariantCulture),
            Hours = 7.5m,
            Comment = "Worked on feature implementation",
            User = new Uri("https://api.freeagent.com/v2/users/123"),
            Project = new Uri("https://api.freeagent.com/v2/projects/456"),
            Task = new Uri("https://api.freeagent.com/v2/tasks/789")
        };

        Timeslip createdTimeslip = newTimeslip with
        {
            Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        TimeslipRoot responseRoot = new() { Timeslip = createdTimeslip };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Timeslip result = await this.timeslips.CreateAsync(newTimeslip);

        // Assert
        result.Url.ShouldNotBeNull();
        result.Hours.ShouldBe(7.5m);
        result.Comment.ShouldBe("Worked on feature implementation");
        this.messageHandler.LastRequest?.Method.ShouldBe(HttpMethod.Post);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("v2/timeslips");
    }

    [TestMethod]
    public async Task CreateBatchAsync_ReturnsCreatedTimeslips()
    {
        // Arrange
        List<Timeslip> newTimeslips =
        [
            new()
            {
                DatedOn = DateOnly.Parse("2024-01-15", CultureInfo.InvariantCulture),
                Hours = 4m,
                User = new Uri("https://api.freeagent.com/v2/users/123"),
                Project = new Uri("https://api.freeagent.com/v2/projects/456"),
                Task = new Uri("https://api.freeagent.com/v2/tasks/789")
            },
            new()
            {
                DatedOn = DateOnly.Parse("2024-01-16", CultureInfo.InvariantCulture),
                Hours = 8m,
                User = new Uri("https://api.freeagent.com/v2/users/123"),
                Project = new Uri("https://api.freeagent.com/v2/projects/456"),
                Task = new Uri("https://api.freeagent.com/v2/tasks/790")
            }
        ];

        ImmutableList<Timeslip> createdTimeslips = ImmutableList.Create(
            newTimeslips[0] with { Url = new Uri("https://api.freeagent.com/v2/timeslips/1001") },
            newTimeslips[1] with { Url = new Uri("https://api.freeagent.com/v2/timeslips/1002") }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = createdTimeslips };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.CreateBatchAsync(newTimeslips);

        // Assert
        result.Count().ShouldBe(2);
        result.All(t => t.Url != null).ShouldBeTrue();
        this.messageHandler.LastRequest?.Method.ShouldBe(HttpMethod.Post);
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("{\"timeslips\":null}")]
    [DataRow("{\"timeslips\":[]}")]
    public async Task CreateBatchAsync_SentTimeslipsAndResponseHasNone_ThrowsInvalidOperationException(string responseJson)
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act & Assert
        await Should.ThrowAsync<InvalidOperationException>(() => this.timeslips.CreateBatchAsync([new Timeslip { Hours = 1m }]));
    }

    [TestMethod]
    public async Task CreateBatchAsync_SentNoTimeslipsAndResponseHasNone_ReturnsEmpty()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("{\"timeslips\":[]}", Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.CreateBatchAsync([]);

        // Assert
        result.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task GetByIdAsync_ReturnsTimeslip()
    {
        // Arrange
        string timeslipId = "1001";
        Timeslip expectedTimeslip = new()
        {
            Url = new Uri($"https://api.freeagent.com/v2/timeslips/{timeslipId}"),
            DatedOn = DateOnly.Parse("2024-01-15", CultureInfo.InvariantCulture),
            Hours = 7.5m,
            Comment = "Worked on feature implementation",
            User = new Uri("https://api.freeagent.com/v2/users/123"),
            Project = new Uri("https://api.freeagent.com/v2/projects/456"),
            Task = new Uri("https://api.freeagent.com/v2/tasks/789")
        };

        TimeslipRoot responseRoot = new() { Timeslip = expectedTimeslip };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Timeslip result = await this.timeslips.GetByIdAsync(timeslipId);

        // Assert
        result.Url?.ToString().ShouldContain(timeslipId);
        result.Hours.ShouldBe(7.5m);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain($"v2/timeslips/{timeslipId}");
    }

    [TestMethod]
    public async Task GetByIdAsync_WithCaching_UsesCachedResults()
    {
        // Arrange
        string timeslipId = "1001";
        Timeslip expectedTimeslip = new()
        {
            Url = new Uri($"https://api.freeagent.com/v2/timeslips/{timeslipId}"),
            Hours = 8m
        };

        TimeslipRoot responseRoot = new() { Timeslip = expectedTimeslip };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act - First call
        Timeslip result1 = await this.timeslips.GetByIdAsync(timeslipId);

        // Act - Second call (should use cache)
        Timeslip result2 = await this.timeslips.GetByIdAsync(timeslipId);

        // Assert
        result1.Hours.ShouldBe(8m);
        result2.Hours.ShouldBe(8m);
        result2.ShouldBe(result1);
        this.messageHandler.CallCount.ShouldBe(1);
    }

    [TestMethod]
    public async Task GetAllAsync_WithNoFilters_ReturnsAllTimeslips()
    {
        // Arrange
        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"), Hours = 7.5m },
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1002"), Hours = 6.0m }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllAsync();

        // Assert
        result.Count().ShouldBe(2);
    }

    [TestMethod]
    public async Task GetAllAsync_WithDateRange_UsesCorrectQueryParameters()
    {
        // Arrange
        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"), Hours = 7.5m }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllAsync(
            fromDate: "2024-01-01",
            toDate: "2024-01-31");

        // Assert
        result.Count().ShouldBe(1);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("from_date=2024-01-01");
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("to_date=2024-01-31");
    }

    [TestMethod]
    public async Task GetAllAsync_WithViewFilter_UsesCorrectQueryParameter()
    {
        // Arrange
        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"), Hours = 7.5m }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllAsync(view: "unbilled");

        // Assert
        result.Count().ShouldBe(1);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("view=unbilled");
    }

    [TestMethod]
    public async Task GetAllAsync_WithUserFilter_UsesCorrectQueryParameter()
    {
        // Arrange
        Uri userUri = new("https://api.freeagent.com/v2/users/123");
        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"), Hours = 7.5m }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllAsync(user: userUri);

        // Assert
        result.Count().ShouldBe(1);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("user=");
    }

    [TestMethod]
    public async Task GetByProjectUrlAsync_ReturnsTimeslipsForProject()
    {
        // Arrange
        string projectUrl = "https://api.freeagent.com/v2/projects/456";

        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip
            {
                DatedOn = DateOnly.Parse("2024-01-15", CultureInfo.InvariantCulture),
                Hours = 7.5m,
                Comment = "Worked on feature implementation",
                User = new Uri("https://api.freeagent.com/v2/users/123"),
                Project = new Uri(projectUrl),
                Task = new Uri("https://api.freeagent.com/v2/tasks/789"),
                Url = new Uri("https://api.freeagent.com/v2/timeslips/1001")
            },
            new Timeslip
            {
                DatedOn = DateOnly.Parse("2024-01-16", CultureInfo.InvariantCulture),
                Hours = 6.0m,
                Comment = "Code review and testing",
                User = new Uri("https://api.freeagent.com/v2/users/123"),
                Project = new Uri(projectUrl),
                Task = new Uri("https://api.freeagent.com/v2/tasks/790"),
                Url = new Uri("https://api.freeagent.com/v2/timeslips/1002")
            }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetByProjectUrlAsync(projectUrl);

        // Assert
        result.Count().ShouldBe(2);
        result.All(t => t.Project?.ToString() == projectUrl).ShouldBeTrue();
        result.Sum(t => t.Hours ?? 0).ShouldBe(13.5m);
    }

    [TestMethod]
    public async Task GetAllByUserIdAndDateRangeAsync_ReturnsFilteredTimeslips()
    {
        // Arrange
        string userId = "123";
        string fromDate = "2024-01-01";
        string toDate = "2024-01-31";
        string userUrl = $"https://api.freeagent.com/v2/users/{userId}";

        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip
            {
                DatedOn = DateOnly.Parse("2024-01-10", CultureInfo.InvariantCulture),
                Hours = 8m,
                Comment = "Day 1 work",
                User = new Uri(userUrl),
                Url = new Uri("https://api.freeagent.com/v2/timeslips/2001")
            },
            new Timeslip
            {
                DatedOn = DateOnly.Parse("2024-01-15", CultureInfo.InvariantCulture),
                Hours = 7.5m,
                Comment = "Day 2 work",
                User = new Uri(userUrl),
                Url = new Uri("https://api.freeagent.com/v2/timeslips/2002")
            }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllByUserIdAndDateRangeAsync(userId, fromDate, toDate);

        // Assert
        result.Count().ShouldBe(2);
        result.All(t => t.User?.ToString() == userUrl).ShouldBeTrue();
        result.Sum(t => t.Hours ?? 0).ShouldBe(15.5m);
    }

#pragma warning disable CS0618 // These tests cover the obsolete overload, which callers may still use.
    [TestMethod]
    public async Task UpdateAsync_SendsPutRequest()
    {
        // Arrange
        Timeslip timeslipToUpdate = new()
        {
            Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"),
            Hours = 8m,
            Comment = "Updated comment"
        };

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK);

        // Act
        await this.timeslips.UpdateAsync(timeslipToUpdate);

        // Assert
        this.messageHandler.LastRequest?.Method.ShouldBe(HttpMethod.Put);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("v2/timeslips/1001");
    }

    [TestMethod]
    public async Task UpdateAsync_WithNullUrl_ThrowsArgumentException()
    {
        // Arrange
        Timeslip timeslipToUpdate = new()
        {
            Url = null,
            Hours = 8m
        };

        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() => this.timeslips.UpdateAsync(timeslipToUpdate));
    }
#pragma warning restore CS0618

    [TestMethod]
    public async Task UpdateAsync_ById_PutsOnlyTheGivenFieldsAndReturnsTheUpdatedTimeslip()
    {
        // Arrange
        string? body = null;
        this.messageHandler.OnRequest = r => body = r.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
        this.messageHandler.Response = TimeslipJson("{\"timeslip\":{\"url\":\"https://api.freeagent.com/v2/timeslips/1001\",\"hours\":\"8.0\",\"comment\":\"Updated comment\"}}");

        // Act
        Timeslip result = await this.timeslips.UpdateAsync("1001", new Timeslip { Hours = 8m, Comment = "Updated comment" });

        // Assert
        this.messageHandler.ReceivedRequests.Count.ShouldBe(1);
        this.messageHandler.LastRequest.ShouldNotBeNull().Method.ShouldBe(HttpMethod.Put);
        this.messageHandler.LastRequest.RequestUri.ShouldBe(new Uri("https://api.freeagent.com/v2/timeslips/1001"));

        using JsonDocument sent = JsonDocument.Parse(body.ShouldNotBeNull());
        JsonElement timeslip = sent.RootElement.GetProperty("timeslip");
        timeslip.EnumerateObject().Select(p => p.Name).ShouldBe(["hours", "comment"], ignoreOrder: true);

        result.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/timeslips/1001"));
        result.Hours.ShouldBe(8m);
        result.Comment.ShouldBe("Updated comment");
    }

    [TestMethod]
    public async Task UpdateAsync_ById_EscapesTheId()
    {
        this.messageHandler.Response = TimeslipJson("{\"timeslip\":{\"hours\":\"1.0\"}}");

        await this.timeslips.UpdateAsync("a/b", new Timeslip { Hours = 1m });

        this.messageHandler.LastRequest.ShouldNotBeNull().RequestUri.ShouldNotBeNull().AbsolutePath.ShouldBe("/v2/timeslips/a%2Fb");
    }

    [TestMethod]
    public async Task UpdateAsync_ById_ResponseWithoutBody_ReadsTheTimeslipAgain()
    {
        // Arrange: FreeAgent's documentation shows no body for this response.
        this.messageHandler.SetupResponseSequence(
            "v2/timeslips/1001",
            new HttpResponseMessage(HttpStatusCode.OK),
            TimeslipJson("{\"timeslip\":{\"hours\":\"3.5\"}}"));

        // Act
        Timeslip result = await this.timeslips.UpdateAsync("1001", new Timeslip { Hours = 3.5m });

        // Assert
        this.messageHandler.ReceivedRequests.Select(r => r.Method).ShouldBe([HttpMethod.Put, HttpMethod.Get]);
        result.Hours.ShouldBe(3.5m);
    }

    [TestMethod]
    public async Task UpdateAsync_ById_ResponseWithUnexpectedBody_Throws()
    {
        this.messageHandler.Response = TimeslipJson("{\"other\":{}}");

        await Should.ThrowAsync<InvalidOperationException>(() => this.timeslips.UpdateAsync("1001", new Timeslip { Hours = 1m }));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    public async Task UpdateAsync_ById_MissingId_ThrowsWithoutSendingARequest(string? id)
    {
        await Should.ThrowAsync<ArgumentException>(() => this.timeslips.UpdateAsync(id!, new Timeslip { Hours = 1m }));

        this.messageHandler.ReceivedRequests.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task UpdateAsync_ById_NullTimeslip_ThrowsWithoutSendingARequest()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => this.timeslips.UpdateAsync("1001", null!));

        this.messageHandler.ReceivedRequests.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task DeleteAsync_SendsDeleteRequest()
    {
        // Arrange
        string timeslipId = "1001";

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK);

        // Act
        await this.timeslips.DeleteAsync(timeslipId);

        // Assert
        this.messageHandler.LastRequest?.Method.ShouldBe(HttpMethod.Delete);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain($"v2/timeslips/{timeslipId}");
    }

    [TestMethod]
    public async Task DeleteAsync_WithNullId_ThrowsArgumentException()
    {
        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() => this.timeslips.DeleteAsync(null!));
    }

    [TestMethod]
    public async Task StartTimerAsync_ReturnsTimeslipWithTimer()
    {
        // Arrange
        string timeslipId = "1001";
        Timeslip timeslipWithTimer = new()
        {
            Url = new Uri($"https://api.freeagent.com/v2/timeslips/{timeslipId}"),
            Hours = 2m,
            Timer = new Domain.Timer
            {
                Running = true,
                StartFrom = DateTimeOffset.UtcNow.AddHours(-2)
            }
        };

        TimeslipRoot responseRoot = new() { Timeslip = timeslipWithTimer };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Timeslip result = await this.timeslips.StartTimerAsync(timeslipId);

        // Assert
        result.Timer.ShouldNotBeNull();
        result.Timer.Running.ShouldBeTrue();
        result.Timer.StartFrom.ShouldNotBeNull();
        this.messageHandler.LastRequest?.Method.ShouldBe(HttpMethod.Post);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain($"v2/timeslips/{timeslipId}/timer");
    }

    [TestMethod]
    public async Task StartTimerAsync_WithNullId_ThrowsArgumentException()
    {
        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() => this.timeslips.StartTimerAsync(null!));
    }

    [TestMethod]
    public async Task StopTimerAsync_ReturnsTimeslipWithAccumulatedHours()
    {
        // Arrange
        string timeslipId = "1001";
        Timeslip timeslipWithoutTimer = new()
        {
            Url = new Uri($"https://api.freeagent.com/v2/timeslips/{timeslipId}"),
            Hours = 4.5m, // 2 hours previously + 2.5 hours from timer
            Timer = null
        };

        TimeslipRoot responseRoot = new() { Timeslip = timeslipWithoutTimer };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Timeslip result = await this.timeslips.StopTimerAsync(timeslipId);

        // Assert
        result.Timer.ShouldBeNull();
        result.Hours.ShouldBe(4.5m);
        this.messageHandler.LastRequest?.Method.ShouldBe(HttpMethod.Delete);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain($"v2/timeslips/{timeslipId}/timer");
    }

    [TestMethod]
    public async Task StopTimerAsync_WithNullId_ThrowsArgumentException()
    {
        // Act & Assert
        await Should.ThrowAsync<ArgumentException>(() => this.timeslips.StopTimerAsync(null!));
    }

    [TestMethod]
    public async Task GetByProjectUrlAsync_WithCaching_UsesCachedResults()
    {
        // Arrange
        string projectUrl = "https://api.freeagent.com/v2/projects/456";

        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip
            {
                DatedOn = DateOnly.Parse("2024-01-15", CultureInfo.InvariantCulture),
                Hours = 8m,
                Project = new Uri(projectUrl)
            }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act - First call
        IEnumerable<Timeslip> result1 = await this.timeslips.GetByProjectUrlAsync(projectUrl);

        // Act - Second call (should use cache)
        IEnumerable<Timeslip> result2 = await this.timeslips.GetByProjectUrlAsync(projectUrl);

        // Assert
        result1.Count().ShouldBe(1);
        result2.Count().ShouldBe(1);
        result2.ShouldBe(result1); // Should be same cached instance

        // Verify HTTP was called only once due to caching
        this.messageHandler.CallCount.ShouldBe(1);
    }

    [TestMethod]
    public async Task GetAllAsync_WithNestedParameter_UsesCorrectQueryParameter()
    {
        // Arrange
        ImmutableList<Timeslip> timeslipsList = ImmutableList.Create(
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1001"), Hours = 7.5m }
        );

        TimeslipsRoot responseRoot = new() { Timeslips = timeslipsList };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllAsync(nested: true);

        // Assert
        result.Count().ShouldBe(1);
        this.messageHandler.LastRequest?.RequestUri?.ToString().ShouldContain("nested=true");
    }

    [TestMethod]
    public async Task Timeslip_WithBilledOnInvoice_DeserializesCorrectly()
    {
        // Arrange
        string timeslipId = "1001";
        Timeslip expectedTimeslip = new()
        {
            Url = new Uri($"https://api.freeagent.com/v2/timeslips/{timeslipId}"),
            Hours = 7.5m,
            BilledOnInvoice = new Uri("https://api.freeagent.com/v2/invoices/5001")
        };

        TimeslipRoot responseRoot = new() { Timeslip = expectedTimeslip };
        string responseJson = JsonSerializer.Serialize(responseRoot, SharedJsonOptions.Instance);

        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        };

        // Act
        Timeslip result = await this.timeslips.GetByIdAsync(timeslipId);

        // Assert
        result.BilledOnInvoice.ShouldNotBeNull();
        result.BilledOnInvoice.ToString().ShouldContain("invoices/5001");
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.cache?.Dispose();
        this.httpClient?.Dispose();
        this.messageHandler?.Dispose();
    }

    [TestMethod]
    public async Task GetByIdAsync_CancelledToken_ThrowsWithoutSendingARequest()
    {
        // Arrange
        using CancellationTokenSource cancellationTokenSource = new();
        await cancellationTokenSource.CancelAsync();

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(
            () => this.timeslips.GetByIdAsync("12345", cancellationTokenSource.Token));
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    public async Task CreateAsync_CancelledToken_ThrowsWithoutSendingARequest()
    {
        // Arrange
        using CancellationTokenSource cancellationTokenSource = new();
        await cancellationTokenSource.CancelAsync();
        Timeslip timeslip = new() { Hours = 1.5m, DatedOn = new DateOnly(2024, 1, 15) };

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(
            () => this.timeslips.CreateAsync(timeslip, cancellationTokenSource.Token));
        this.messageHandler.ShouldNotHaveBeenCalled();
    }
    [TestMethod]
    public async Task GetAllByUserIdAndDateRangeAsync_SandboxClient_FiltersBySandboxUserUrl()
    {
        // Arrange
        FreeAgentClient sandboxClient = new(
            new FreeAgentOptionsBuilder().WithUseSandbox().Build(),
            this.cache,
            this.httpClientFactory,
            this.loggerFactory);
        await TestHelper.SetupForTestingAsync(sandboxClient, this.httpClientFactory);
        Timeslips sandboxTimeslips = new(sandboxClient, this.cache);
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"timeslips\":[]}", Encoding.UTF8, "application/json")
        };

        // Act
        await sandboxTimeslips.GetAllByUserIdAndDateRangeAsync("42", "2024-01-01", "2024-01-31");

        // Assert
        Uri requestUri = this.messageHandler.LastRequest!.RequestUri!;
        requestUri.Host.ShouldBe("api.sandbox.freeagent.com");
        System.Collections.Specialized.NameValueCollection query = System.Web.HttpUtility.ParseQueryString(requestUri.Query);
        query["user"].ShouldBe("https://api.sandbox.freeagent.com/v2/users/42");
        query["from_date"].ShouldBe("2024-01-01");
        query["to_date"].ShouldBe("2024-01-31");
        query["view"].ShouldBe("all");
    }

    [TestMethod]
    public async Task GetAllByUserIdAndDateRangeAsync_ProductionClient_FiltersByProductionUserUrl()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"timeslips\":[]}", Encoding.UTF8, "application/json")
        };

        // Act
        await this.timeslips.GetAllByUserIdAndDateRangeAsync("42", "2024-01-01", "2024-01-31");

        // Assert
        System.Collections.Specialized.NameValueCollection query = System.Web.HttpUtility.ParseQueryString(this.messageHandler.LastRequest!.RequestUri!.Query);
        query["user"].ShouldBe("https://api.freeagent.com/v2/users/42");
    }

    [TestMethod]
    public async Task CreateAsync_AfterListWasCached_NextListIsFetchedAgain()
    {
        await this.ListWriteListAsync(() => this.timeslips.CreateAsync(new Timeslip { Hours = 1m }));
    }

    [TestMethod]
    public async Task CreateBatchAsync_AfterListWasCached_NextListIsFetchedAgain()
    {
        this.messageHandler.Response = TimeslipJson("{\"timeslips\":[]}");
        await this.timeslips.GetAllAsync(view: "all");

        this.messageHandler.Response = TimeslipJson("{\"timeslips\":[{\"hours\":\"1.0\"}]}");
        await this.timeslips.CreateBatchAsync([new Timeslip { Hours = 1m }]);

        await this.timeslips.GetAllAsync(view: "all");

        this.messageHandler.ReceivedRequests.Count(x => x.Method == HttpMethod.Get).ShouldBe(2);
    }

#pragma warning disable CS0618 // The obsolete overload must still expire the cache.
    [TestMethod]
    public async Task UpdateAsync_AfterListWasCached_NextListIsFetchedAgain()
    {
        await this.ListWriteListAsync(() => this.timeslips.UpdateAsync(
            new Timeslip { Url = new Uri("https://api.freeagent.com/v2/timeslips/1"), Hours = 2m }));
    }
#pragma warning restore CS0618

    [TestMethod]
    public async Task DeleteAsync_AfterListWasCached_NextListIsFetchedAgain()
    {
        await this.ListWriteListAsync(() => this.timeslips.DeleteAsync("1"));
    }

    [TestMethod]
    public async Task StartTimerAsync_AfterListWasCached_NextListIsFetchedAgain()
    {
        await this.ListWriteListAsync(() => this.timeslips.StartTimerAsync("1"));
    }

    [TestMethod]
    public async Task StopTimerAsync_AfterListWasCached_NextListIsFetchedAgain()
    {
        await this.ListWriteListAsync(() => this.timeslips.StopTimerAsync("1"));
    }

    [TestMethod]
    public async Task UpdateAsync_AfterTimeslipWasCached_NextGetByIdIsFetchedAgain()
    {
        this.messageHandler.Response = TimeslipJson("{\"timeslip\":{\"hours\":\"1.0\"}}");
        await this.timeslips.GetByIdAsync("1");

        await this.timeslips.UpdateAsync("1", new Timeslip { Hours = 2m });

        this.messageHandler.Response = TimeslipJson("{\"timeslip\":{\"hours\":\"2.0\"}}");
        Timeslip result = await this.timeslips.GetByIdAsync("1");

        result.Hours.ShouldBe(2m);
        this.messageHandler.ReceivedRequests.Count(x => x.Method == HttpMethod.Get).ShouldBe(2);
    }

    /// <summary>
    /// Lists timeslips, runs a write, lists again, and checks that the second list was not served from the cache.
    /// </summary>
    private async Task ListWriteListAsync(Func<Task> write)
    {
        // Arrange
        this.messageHandler.Response = TimeslipJson("{\"timeslips\":[]}");
        await this.timeslips.GetAllAsync(view: "all");

        this.messageHandler.Response = TimeslipJson("{\"timeslip\":{\"hours\":\"1.0\"}}");
        await write();

        this.messageHandler.Response = TimeslipJson("{\"timeslips\":[{\"hours\":\"1.0\"}]}");

        // Act
        IEnumerable<Timeslip> result = await this.timeslips.GetAllAsync(view: "all");

        // Assert
        result.Count().ShouldBe(1);
        this.messageHandler.ReceivedRequests.Count(x => x.Method == HttpMethod.Get).ShouldBe(2);
    }

    private static HttpResponseMessage TimeslipJson(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    [TestMethod]
    public async Task CreateAsync_SuccessWithUnreadableBody_StillInvalidatesTheListCache()
    {
        // Arrange
        this.messageHandler.Response = TimeslipJson("{\"timeslips\":[]}");
        await this.timeslips.GetAllAsync(view: "all");
        this.messageHandler.Response = TimeslipJson("not json");

        // Act
        await Should.ThrowAsync<JsonException>(() => this.timeslips.CreateAsync(new Timeslip { Hours = 1m }));
        this.messageHandler.Response = TimeslipJson("{\"timeslips\":[]}");
        await this.timeslips.GetAllAsync(view: "all");

        // Assert
        this.messageHandler.ReceivedRequests.Count(x => x.Method == HttpMethod.Get).ShouldBe(2);
    }

    [TestMethod]
    public async Task GetAllAsync_UpdatedSinceWithOffsetUnderThaiCulture_SendsEscapedUtcTimestamp()
    {
        // Arrange
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        CultureInfo originalCulture = CultureInfo.CurrentCulture;

        // Act
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");
            await this.timeslips.GetAllAsync(updatedSince: new DateTimeOffset(2025, 3, 15, 10, 30, 0, TimeSpan.FromHours(1)));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }

        // Assert
        this.messageHandler.LastRequest!.RequestUri!.Query.ShouldBe("?updated_since=2025-03-15T09%3A30%3A00.000Z&per_page=100");
    }

    [TestMethod]
    public async Task GetAllAsync_RelativeUri_ThrowsArgumentExceptionAndSendsNothing()
    {
        // Arrange
        Uri relative = new("v2/resources/1", UriKind.Relative);

        // Act
        ArgumentException ex = await Should.ThrowAsync<ArgumentException>(() => this.timeslips.GetAllAsync(user: relative));

        // Assert
        ex.ShouldNotBeOfType<ArgumentNullException>();
        ex.ParamName.ShouldBe("user");
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    [DataRow(null, "2025-03-31", "fromDate", DisplayName = "null fromDate")]
    [DataRow(" ", "2025-03-31", "fromDate", DisplayName = "blank fromDate")]
    [DataRow("2025-03-01", null, "toDate", DisplayName = "null toDate")]
    [DataRow("2025-03-01", "", "toDate", DisplayName = "empty toDate")]
    public async Task GetAllByUserIdAndDateRangeAsync_NullOrBlankDate_ThrowsAndSendsNothing(string? fromDate, string? toDate, string expectedParamName)
    {
        // Act
        ArgumentException ex = await Should.ThrowAsync<ArgumentException>(
            () => this.timeslips.GetAllByUserIdAndDateRangeAsync("1", fromDate!, toDate!));

        // Assert
        ex.ParamName.ShouldBe(expectedParamName);
        this.messageHandler.ShouldNotHaveBeenCalled();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task TimeslipLists_WithNestedResources_FillTheResourcesAndTheirUrls(bool singlePage)
    {
        // Arrange: with nested=true, FreeAgent returns the related objects in place of their URLs.
        this.messageHandler.Response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {"timeslips":[{"url":"https://api.freeagent.com/v2/timeslips/1","dated_on":"2024-01-15","hours":"1.5",
                  "user":{"url":"https://api.freeagent.com/v2/users/2","first_name":"Ada","last_name":"Lovelace","role":"Director"},
                  "project":{"url":"https://api.freeagent.com/v2/projects/3","name":"Website","status":"Active","currency":"GBP","budget_units":"Hours",
                    "contact":"https://api.freeagent.com/v2/contacts/5"},
                  "task":{"url":"https://api.freeagent.com/v2/tasks/4","name":"Design","is_billable":true,"status":"Active"}}]}
                """,
                Encoding.UTF8,
                "application/json"),
        };

        // Act
        Timeslip timeslip = singlePage
            ? (await this.timeslips.GetPageAsync(1, 25, nested: true)).Items.ShouldHaveSingleItem()
            : (await this.timeslips.GetAllAsync(nested: true)).ShouldHaveSingleItem();

        // Assert
        timeslip.Hours.ShouldBe(1.5m);
        timeslip.User.ShouldBe(new Uri("https://api.freeagent.com/v2/users/2"));
        timeslip.UserEntry.ShouldNotBeNull().FirstName.ShouldBe("Ada");
        timeslip.Project.ShouldBe(new Uri("https://api.freeagent.com/v2/projects/3"));
        timeslip.ProjectEntry.ShouldNotBeNull().Contact.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/5"));
        timeslip.Task.ShouldBe(new Uri("https://api.freeagent.com/v2/tasks/4"));
        timeslip.TaskEntry.ShouldNotBeNull().Name.ShouldBe("Design");
    }
}