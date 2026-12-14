// <copyright file="CacheGenerationTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers <see cref="CacheGeneration"/> and the resource classes that invalidate their caches with it:
/// a write expires every cached list, a list read that was in flight during the write does not cache
/// its pre-write result, and nothing is kept per cache key.
/// </summary>
[TestClass]
public class CacheGenerationTests
{
    /// <summary>
    /// The resource classes whose caches are invalidated through <see cref="CacheGeneration"/>.
    /// </summary>
    private static readonly Type[] ConvertedResourceTypes =
    [
        typeof(Categories),
        typeof(Contacts),
        typeof(Expenses),
        typeof(Notes),
        typeof(PriceListItems),
        typeof(Properties),
        typeof(Tasks),
        typeof(Timeslips),
        typeof(Users),
    ];

    private MemoryCache cache = null!;
    private GatedHandler handler = null!;
    private FreeAgentClient freeAgentClient = null!;

    public static IEnumerable<object[]> ResourceNames => ConvertedResourceTypes.Select(t => new object[] { t.Name });

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new GatedHandler();
        HttpClient httpClient = new(this.handler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(httpClient);

        this.freeAgentClient = new FreeAgentClient(
            new FreeAgentOptionsBuilder().Build(),
            this.cache,
            httpClientFactory,
            Substitute.For<ILoggerFactory>());

        await TestHelper.SetupForTestingAsync(this.freeAgentClient, httpClientFactory);
    }

    [TestCleanup]
    public void Cleanup() => this.cache.Dispose();

    [TestMethod]
    public void Set_ThenInvalidate_ExpiresTheEntry()
    {
        // Arrange
        CacheGeneration generation = new(this.cache);
        generation.Set("key", "value", generation.Capture(), slidingExpiration: TimeSpan.FromMinutes(5));
        this.cache.TryGetValue("key", out string? before).ShouldBeTrue();
        before.ShouldBe("value");

        // Act
        generation.Invalidate();

        // Assert
        this.cache.TryGetValue("key", out string? _).ShouldBeFalse();
    }

    [TestMethod]
    public void Set_WithAGenerationCapturedBeforeAnInvalidation_DoesNotCache()
    {
        // Arrange: the read captured its generation, then a write invalidated the cache.
        CacheGeneration generation = new(this.cache);
        CancellationToken captured = generation.Capture();
        generation.Invalidate();

        // Act
        generation.Set("key", "pre-write value", captured);

        // Assert
        this.cache.TryGetValue("key", out string? _).ShouldBeFalse();
    }

    [TestMethod]
    public void Set_WithAGenerationCapturedAfterAnInvalidation_Caches()
    {
        // Arrange
        CacheGeneration generation = new(this.cache);
        generation.Invalidate();

        // Act
        generation.Set("key", "value", generation.Capture());

        // Assert
        this.cache.TryGetValue("key", out string? cached).ShouldBeTrue();
        cached.ShouldBe("value");
    }

    [TestMethod]
    public void Invalidate_LeavesEntriesOfAnotherGenerationAlone()
    {
        // Arrange
        CacheGeneration lists = new(this.cache);
        CacheGeneration others = new(this.cache);
        lists.Set("list", "a", lists.Capture());
        others.Set("other", "b", others.Capture());

        // Act
        lists.Invalidate();

        // Assert
        this.cache.TryGetValue("list", out string? _).ShouldBeFalse();
        this.cache.TryGetValue("other", out string? _).ShouldBeTrue();
    }

    [TestMethod]
    public async Task CaptureAndSet_ConcurrentWithInvalidate_NeverThrow()
    {
        // Arrange: Invalidate disposes the source it replaces, which Capture may have just read.
        CacheGeneration generation = new(this.cache);
        using CancellationTokenSource stop = new(TimeSpan.FromMilliseconds(500));

        // Act
        Task invalidator = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                generation.Invalidate();
            }
        });

        Task[] readers = [.. Enumerable.Range(0, 4).Select(r => Task.Run(() =>
        {
            int i = 0;
            while (!stop.IsCancellationRequested)
            {
                generation.Set($"key-{r}-{i++ % 50}", "value", generation.Capture());
            }
        }))];

        // Assert
        await Should.NotThrowAsync(() => Task.WhenAll([invalidator, .. readers]));
    }

    [TestMethod]
    public void CacheGeneration_HoldsNoStatePerKey()
    {
        // Arrange
        CacheGeneration generation = new(this.cache);
        FieldInfo[] fields = typeof(CacheGeneration).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        // Act: cache many distinct keys, as a long-running reader varying date ranges would.
        for (int i = 0; i < 1000; i++)
        {
            generation.Set($"v2/timeslips?from_date={i}", i, generation.Capture(), slidingExpiration: TimeSpan.FromMinutes(5));
        }

        // Assert: the only state is the cache it writes to and the current generation's source.
        fields.Select(f => f.FieldType).OrderBy(t => t.Name).ShouldBe([typeof(CancellationTokenSource), typeof(IMemoryCache)]);
    }

    [TestMethod]
    public void ConvertedResources_KeepNoCollectionOfCacheKeys()
    {
        // Assert: a collection field would grow with every distinct query cached.
        List<string> collectionFields = [.. ConvertedResourceTypes
            .SelectMany(t => t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => f.FieldType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(f.FieldType))
            .Select(f => $"{f.DeclaringType!.Name}.{f.Name}")];

        collectionFields.ShouldBeEmpty();
        ConvertedResourceTypes.ShouldAllBe(t => t
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Any(f => f.FieldType == typeof(CacheGeneration)));
    }

    [TestMethod]
    [DynamicData(nameof(ResourceNames))]
    public async Task Write_AfterAListWasCached_NextListIsFetchedAgain(string resourceName)
    {
        // Arrange
        ResourceCase resource = this.CreateCase(resourceName);
        this.handler.ListBody = resource.ListBody;
        this.handler.WriteBody = resource.WriteBody;

        await resource.ListAsync();
        await resource.ListAsync();
        this.handler.ListRequests.ShouldBe(1, "The second list should come from the cache.");

        // Act
        await resource.WriteAsync();
        await resource.ListAsync();

        // Assert
        this.handler.ListRequests.ShouldBe(2);
    }

    [TestMethod]
    [DynamicData(nameof(ResourceNames))]
    public async Task ListInFlightDuringAWrite_DoesNotCacheThePreWriteList(string resourceName)
    {
        // Arrange: the list request is held at the handler until the write has completed.
        ResourceCase resource = this.CreateCase(resourceName);
        this.handler.ListBody = resource.ListBody;
        this.handler.WriteBody = resource.WriteBody;
        this.handler.HoldNextList();

        Task staleRead = Task.Run(resource.ListAsync);
        await this.handler.ListRequestReceived.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        await resource.WriteAsync();
        this.handler.ReleaseList();
        await staleRead.WaitAsync(TimeSpan.FromSeconds(10));

        await resource.ListAsync();

        // Assert: the read after the write goes to the API instead of returning the pre-write list.
        this.handler.ListRequests.ShouldBe(2);
    }

    private ResourceCase CreateCase(string resourceName)
    {
        // Each case uses one resource instance for both the reads and the write, as the generation is per instance.
        switch (resourceName)
        {
            case nameof(Categories):
            {
                Categories categories = new(this.freeAgentClient, this.cache);
                return new(
                    () => categories.GetAllAsync(),
                    () => categories.DeleteAsync("270"),
                    "{}",
                    """{"admin_expenses_categories":{"nominal_code":"270","description":"Deleted"}}""");
            }

            case nameof(Contacts):
            {
                Contacts contacts = new(this.freeAgentClient, this.cache);
                return new(() => contacts.GetAllAsync("active", cancellationToken: CancellationToken.None), () => contacts.DeleteAsync("1"), """{"contacts":[]}""");
            }

            case nameof(Expenses):
            {
                Expenses expenses = new(this.freeAgentClient, this.cache);
                return new(() => expenses.GetAllAsync(), () => expenses.DeleteAsync("1"), """{"expenses":[]}""");
            }

            case nameof(Notes):
            {
                Notes notes = new(this.freeAgentClient, this.cache);
                Uri project = new(this.freeAgentClient.ApiBaseUrl, "v2/projects/1");
                return new(() => notes.GetAllByProjectUrlAsync(project), () => notes.DeleteAsync("1"), """{"notes":[]}""");
            }

            case nameof(PriceListItems):
            {
                PriceListItems items = new(this.freeAgentClient, this.cache);
                return new(() => items.GetAllAsync("-code"), () => items.DeleteAsync("1"), """{"price_list_items":[]}""");
            }

            case nameof(Properties):
            {
                Properties properties = new(this.freeAgentClient, this.cache);
                return new(() => properties.GetAllAsync(), () => properties.DeleteAsync("1"), """{"properties":[]}""");
            }

            case nameof(Tasks):
            {
                Tasks tasks = new(this.freeAgentClient, this.cache);
                return new(() => tasks.GetAllAsync(), () => tasks.DeleteAsync("1"), """{"tasks":[]}""");
            }

            case nameof(Timeslips):
            {
                Timeslips timeslips = new(this.freeAgentClient, this.cache);
                return new(() => timeslips.GetAllAsync(), () => timeslips.DeleteAsync("1"), """{"timeslips":[]}""");
            }

            case nameof(Users):
            {
                Users users = new(this.freeAgentClient, this.cache);
                return new(() => users.GetAllUsersAsync(), () => users.DeleteAsync("1"), """{"users":[]}""");
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(resourceName), resourceName, "No test case for this resource.");
        }
    }

    private sealed record ResourceCase(Func<Task> ListAsync, Func<Task> WriteAsync, string ListBody, string WriteBody = "");

    /// <summary>
    /// Answers every GET with the list body, counting them, and can hold one GET until released.
    /// Every other request gets the write body.
    /// </summary>
    private sealed class GatedHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource listRequestReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int listRequests;
        private int holdNextList;

        public string ListBody { get; set; } = "{}";

        public string WriteBody { get; set; } = string.Empty;

        public int ListRequests => Volatile.Read(ref this.listRequests);

        public Task ListRequestReceived => this.listRequestReceived.Task;

        public void HoldNextList() => Volatile.Write(ref this.holdNextList, 1);

        public void ReleaseList() => this.release.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                Interlocked.Increment(ref this.listRequests);

                if (Interlocked.Exchange(ref this.holdNextList, 0) == 1)
                {
                    this.listRequestReceived.TrySetResult();
                    await this.release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                return Json(this.ListBody);
            }

            return Json(this.WriteBody);
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }
}
