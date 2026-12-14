// <copyright file="CacheGenerationTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Collections;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;

using Endjin.FreeAgent.Domain;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers <see cref="CacheGeneration"/> and the resource classes that cache through it: a write expires
/// every entry its class and the classes it changes have cached, a read that was in flight during the
/// write does not cache its pre-write result, a cached entry is not served once its generation has been
/// invalidated, and nothing is kept per cache key.
/// </summary>
[TestClass]
public class CacheGenerationTests
{
    private MemoryCache cache = null!;
    private GatedHandler handler = null!;
    private FreeAgentClient freeAgentClient = null!;

    /// <summary>
    /// Gets the names of the resource classes that send writes, one test case each.
    /// </summary>
    public static IEnumerable<object[]> WritingResourceNames => WriteCases.Keys.Order().Select(name => new object[] { name });

    /// <summary>
    /// Gets every link in <see cref="CacheDependencies"/>: a writing class and a class whose cache its writes invalidate.
    /// </summary>
    public static IEnumerable<object[]> DependencyLinks => WriteCases.Keys.Order()
        .Select(name => ClientIl.ResourceTypes.Single(t => t.Name == name))
        .SelectMany(writer => CacheDependencies.AlsoInvalidatedBy(writer).Select(dependent => new object[] { writer.Name, dependent.Name }));

    /// <summary>
    /// Gets a write for each class that sends writes. A write whose response body the test handler does not
    /// supply fails after the response arrives, which is after the cache has been invalidated, so that
    /// failure is ignored; the handler's count shows the request was sent.
    /// </summary>
    private static Dictionary<string, Func<FreeAgentClient, IMemoryCache, Task>> WriteCases { get; } = new()
    {
        [nameof(Attachments)] = (c, m) => c.Attachments.DeleteAsync("1"),
        [nameof(BankAccounts)] = (c, m) => c.BankAccounts.DeleteAsync("1"),
        [nameof(BankStatementUploads)] = (c, m) => c.BankStatementUploads.UploadStatementAsync(new Uri(c.ApiBaseUrl, "v2/bank_accounts/1"), "date,amount", "csv"),
        [nameof(BankTransactionExplanations)] = (c, m) => c.BankTransactionExplanations.DeleteAsync("1"),
        [nameof(BankTransactions)] = (c, m) => c.BankTransactions.DeleteAsync("1"),
        [nameof(Bills)] = (c, m) => c.Bills.DeleteAsync("1"),
        [nameof(CapitalAssetTypes)] = (c, m) => c.CapitalAssetTypes.DeleteAsync("1"),
        [nameof(Categories)] = (c, m) => c.Categories.DeleteAsync("270"),
        [nameof(Contacts)] = (c, m) => c.Contacts.DeleteAsync("1"),
        [nameof(CorporationTaxReturns)] = (c, m) => c.CorporationTaxReturns.MarkAsFiledAsync(new DateOnly(2024, 3, 31)),
        [nameof(CreditNoteReconciliations)] = (c, m) => c.CreditNoteReconciliations.DeleteAsync("1"),
        [nameof(CreditNotes)] = (c, m) => c.CreditNotes.MarkAsSentAsync("1"),
        [nameof(EstimateItems)] = (c, m) => new EstimateItems(c).DeleteAsync("1"),
        [nameof(Estimates)] = (c, m) => c.Estimates.ConvertToInvoiceAsync("1"),
        [nameof(EstimateSettings)] = (c, m) => new EstimateSettings(c, m).DeleteDefaultAdditionalTextAsync(),
        [nameof(Expenses)] = (c, m) => c.Expenses.DeleteAsync("1"),
        [nameof(FinalAccountsReports)] = (c, m) => c.FinalAccountsReports.MarkAsFiledAsync(new DateOnly(2024, 3, 31)),
        [nameof(Invoices)] = (c, m) => c.Invoices.MarkAsSentAsync("1"),
        [nameof(InvoiceSettings)] = (c, m) => c.InvoiceSettings.DeleteDefaultAdditionalTextAsync(),
        [nameof(JournalSets)] = (c, m) => c.JournalSets.DeleteAsync("1"),
        [nameof(Mileages)] = (c, m) => c.Mileages.DeleteAsync("1"),
        [nameof(Notes)] = (c, m) => c.Notes.DeleteAsync("1"),
        [nameof(OpeningBalances)] = (c, m) => c.OpeningBalances.UpdateAsync(new OpeningBalance()),
        [nameof(Payroll)] = (c, m) => c.Payroll.MarkPaymentAsPaidAsync(2024, "2024-04-30"),
        [nameof(PriceListItems)] = (c, m) => c.PriceListItems.DeleteAsync("1"),
        [nameof(Projects)] = (c, m) => c.Projects.DeleteAsync("1"),
        [nameof(Properties)] = (c, m) => c.Properties.DeleteAsync("1"),
        [nameof(SalesTaxPeriods)] = (c, m) => c.SalesTaxPeriods.DeleteAsync("1"),
        [nameof(SelfAssessmentReturns)] = (c, m) => c.SelfAssessmentReturns.MarkAsFiledAsync("1", new DateOnly(2024, 4, 5)),
        [nameof(Tasks)] = (c, m) => c.Tasks.DeleteAsync("1"),
        [nameof(Timeslips)] = (c, m) => c.Timeslips.StopTimerAsync("1"),
        [nameof(Users)] = (c, m) => c.Users.DeleteAsync("1"),
        [nameof(VatReturns)] = (c, m) => c.VatReturns.MarkAsFiledAsync("2024-03-31"),
        [nameof(Webhooks)] = (c, m) => c.Webhooks.DeleteAsync("1"),
    };

    /// <summary>
    /// Gets a cached read, and the body to answer it with, for each class that caches and is either
    /// written to or read in place of a class that caches nothing itself.
    /// </summary>
    private static Dictionary<string, ReadCase> ReadCases { get; } = new()
    {
        [nameof(Attachments)] = new((c, m) => c.Attachments.GetByIdAsync("1"), """{"attachment":{}}"""),
        [nameof(BankAccounts)] = new((c, m) => c.BankAccounts.GetAllAsync(), """{"bank_accounts":[]}"""),
        [nameof(BankTransactionExplanations)] = new((c, m) => c.BankTransactionExplanations.GetAllAsync(), """{"bank_transaction_explanations":[]}"""),
        [nameof(BankTransactions)] = new((c, m) => c.BankTransactions.GetAllAsync(new Uri(c.ApiBaseUrl, "v2/bank_accounts/1")), """{"bank_transactions":[]}"""),
        [nameof(Bills)] = new((c, m) => c.Bills.GetAllAsync(), """{"bills":[]}"""),
        [nameof(CapitalAssetTypes)] = new((c, m) => c.CapitalAssetTypes.GetAllAsync(), """{"capital_asset_types":[]}"""),
        [nameof(Categories)] = new((c, m) => c.Categories.GetAllAsync(), "{}"),
        [nameof(Contacts)] = new((c, m) => c.Contacts.GetAllAsync("active", cancellationToken: CancellationToken.None), """{"contacts":[]}"""),
        [nameof(CorporationTaxReturns)] = new((c, m) => c.CorporationTaxReturns.GetAllAsync(), """{"corporation_tax_returns":[]}"""),
        [nameof(CreditNoteReconciliations)] = new((c, m) => c.CreditNoteReconciliations.GetAllAsync(), """{"credit_note_reconciliations":[]}"""),
        [nameof(CreditNotes)] = new((c, m) => c.CreditNotes.GetAllAsync(), """{"credit_notes":[]}"""),
        [nameof(Estimates)] = new((c, m) => c.Estimates.GetAllByStatusAsync("draft"), """{"estimates":[]}"""),
        [nameof(EstimateSettings)] = new((c, m) => new EstimateSettings(c, m).GetDefaultAdditionalTextAsync(), "{}"),
        [nameof(Expenses)] = new((c, m) => c.Expenses.GetAllAsync(), """{"expenses":[]}"""),
        [nameof(FinalAccountsReports)] = new((c, m) => c.FinalAccountsReports.GetAllAsync(), """{"final_accounts_reports":[]}"""),
        [nameof(Invoices)] = new((c, m) => c.Invoices.GetAllAsync(), """{"invoices":[]}"""),
        [nameof(InvoiceSettings)] = new((c, m) => c.InvoiceSettings.GetDefaultAdditionalTextAsync(), "{}"),
        [nameof(Mileages)] = new((c, m) => c.Mileages.GetAllAsync(), """{"mileages":[]}"""),
        [nameof(Notes)] = new((c, m) => c.Notes.GetAllByProjectUrlAsync(new Uri(c.ApiBaseUrl, "v2/projects/1")), """{"notes":[]}"""),
        [nameof(OpeningBalances)] = new((c, m) => c.OpeningBalances.GetAsync(), """{"opening_balance":{}}"""),
        [nameof(Payroll)] = new((c, m) => c.Payroll.GetPayrollYearAsync(2024), "{}"),
        [nameof(PriceListItems)] = new((c, m) => c.PriceListItems.GetAllAsync("-code"), """{"price_list_items":[]}"""),
        [nameof(Projects)] = new((c, m) => c.Projects.GetAllAsync(), """{"projects":[]}"""),
        [nameof(Properties)] = new((c, m) => c.Properties.GetAllAsync(), """{"properties":[]}"""),
        [nameof(SelfAssessmentReturns)] = new((c, m) => c.SelfAssessmentReturns.GetAllAsync("1"), """{"self_assessment_returns":[]}"""),
        [nameof(Tasks)] = new((c, m) => c.Tasks.GetAllAsync(), """{"tasks":[]}"""),
        [nameof(Timeslips)] = new((c, m) => c.Timeslips.GetAllAsync(), """{"timeslips":[]}"""),
        [nameof(TrialBalances)] = new((c, m) => c.TrialBalances.GetSummaryAsync(), """{"trial_balance_summary":[]}"""),
        [nameof(Users)] = new((c, m) => c.Users.GetAllUsersAsync(), """{"users":[]}"""),
        [nameof(VatReturns)] = new((c, m) => c.VatReturns.GetAllAsync(), """{"vat_returns":[]}"""),
        [nameof(Webhooks)] = new((c, m) => c.Webhooks.GetAllAsync(), """{"webhooks":[]}"""),
    };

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
        generation.TryGet("key", out string? before).ShouldBeTrue();
        before.ShouldBe("value");

        // Act
        generation.Invalidate();

        // Assert
        generation.TryGet("key", out string? _).ShouldBeFalse();
        this.cache.TryGetValue("key", out object? _).ShouldBeFalse();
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
        this.cache.TryGetValue("key", out object? _).ShouldBeFalse();
        generation.TryGet("key", out string? _).ShouldBeFalse();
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
        generation.TryGet("key", out string? cached).ShouldBeTrue();
        cached.ShouldBe("value");
    }

    [TestMethod]
    public void TryGet_EntryWhoseGenerationWasInvalidated_IsAMiss()
    {
        // Arrange: the memory cache still holds an entry whose generation has been cancelled, as it can
        // for a moment after the expiration token fires.
        CacheGeneration generation = new(this.cache);
        using CancellationTokenSource invalidated = new();
        invalidated.Cancel();
        this.cache.Set("key", new CacheGeneration.Entry<string>("pre-write value", invalidated.Token));
        this.cache.TryGetValue("key", out object? _).ShouldBeTrue("The memory cache serves the entry.");

        // Act
        bool hit = generation.TryGet("key", out string? value);

        // Assert
        hit.ShouldBeFalse();
        value.ShouldBeNull();
    }

    [TestMethod]
    public void TryGet_EntryWhoseGenerationIsCurrent_IsAHit()
    {
        // Arrange: the same entry as above, under a generation that has not been invalidated.
        CacheGeneration generation = new(this.cache);
        this.cache.Set("key", new CacheGeneration.Entry<string>("value", generation.Capture()));

        // Act
        bool hit = generation.TryGet("key", out string? value);

        // Assert
        hit.ShouldBeTrue();
        value.ShouldBe("value");
    }

    [TestMethod]
    public void TryGet_ValueCachedWithoutAGeneration_IsAMiss()
    {
        // Arrange: something other than CacheGeneration wrote the key.
        CacheGeneration generation = new(this.cache);
        this.cache.Set("key", "value");

        // Act and assert
        generation.TryGet("key", out string? _).ShouldBeFalse();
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
        lists.TryGet("list", out string? _).ShouldBeFalse();
        others.TryGet("other", out string? _).ShouldBeTrue();
    }

    [TestMethod]
    public void Invalidate_InvalidatesDependentsButNotTheirDependents()
    {
        // Arrange: a's writes change b's data, and b's writes change c's.
        CacheGeneration c = new(this.cache);
        CacheGeneration b = new(this.cache, () => [c]);
        CacheGeneration a = new(this.cache, () => [b]);
        a.Set("a", "a", a.Capture());
        b.Set("b", "b", b.Capture());
        c.Set("c", "c", c.Capture());

        // Act
        a.Invalidate();

        // Assert: nothing was written through b, so what c caches is still current.
        a.TryGet("a", out string? _).ShouldBeFalse();
        b.TryGet("b", out string? _).ShouldBeFalse();
        c.TryGet("c", out string? _).ShouldBeTrue();
    }

    [TestMethod]
    public void Invalidate_DependentsThatDependOnEachOther_Completes()
    {
        // Arrange
        CacheGeneration? b = null;
        CacheGeneration a = new(this.cache, () => [b!]);
        b = new(this.cache, () => [a]);
        a.Set("a", "a", a.Capture());
        b.Set("b", "b", b.Capture());

        // Act
        a.Invalidate();

        // Assert
        a.TryGet("a", out string? _).ShouldBeFalse();
        b.TryGet("b", out string? _).ShouldBeFalse();
    }

    [TestMethod]
    public async Task InvalidateAfterAsync_WriteSucceeds_InvalidatesAndReturnsTheResult()
    {
        // Arrange
        CacheGeneration generation = new(this.cache);
        generation.Set("key", "value", generation.Capture());

        // Act
        int result = await generation.InvalidateAfterAsync(Task.FromResult(42));

        // Assert
        result.ShouldBe(42);
        generation.TryGet("key", out string? _).ShouldBeFalse();
    }

    [TestMethod]
    public async Task InvalidateAfterAsync_WriteFails_InvalidatesAndRethrows()
    {
        // Arrange: a 5xx, a timeout or a lost connection may follow a write the server carried out.
        CacheGeneration generation = new(this.cache);
        generation.Set("key", "value", generation.Capture());

        // Act
        await Should.ThrowAsync<HttpRequestException>(
            () => generation.InvalidateAfterAsync(Task.FromException<int>(new HttpRequestException("Connection reset."))));

        // Assert
        generation.TryGet("key", out string? _).ShouldBeFalse();
    }

    [TestMethod]
    public async Task CaptureAndSet_ConcurrentWithInvalidate_NeverThrow()
    {
        // Arrange: Invalidate disposes the source it replaces, which Capture may have just read.
        CacheGeneration generation = new(this.cache);
        using StressWindow window = new(loops: 5);

        // Act
        Task invalidator = Task.Run(() =>
        {
            window.Started();
            while (window.Running)
            {
                generation.Invalidate();
            }
        });

        Task[] readers = [.. Enumerable.Range(0, 4).Select(r => Task.Run(() =>
        {
            window.Started();
            int i = 0;
            while (window.Running)
            {
                generation.Set($"key-{r}-{i++ % 50}", "value", generation.Capture());
                generation.TryGet($"key-{r}-{i % 50}", out string? _);
            }
        }))];

        // Assert
        await Should.NotThrowAsync(() => window.RunAsync(TimeSpan.FromMilliseconds(500), static () => true, [invalidator, .. readers]));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ConcurrentReadsAndWrites_NoReadAfterACompletedWriteSeesAPreWriteValue(bool readersShareKeys)
    {
        // Arrange: writers bump a server version, invalidate, then publish the version as completed.
        // Readers note the completed version, then read through the cache, fetching the server version on
        // a miss. A read that returns less than the completed version it noted saw a pre-write value.
        CacheGeneration generation = new(this.cache);
        int serverVersion = 0;
        int completedVersion = 0;
        int violations = 0;
        long reads = 0;
        using StressWindow window = new(loops: 10);

        Task[] writers = [.. Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            window.Started();
            while (window.Running)
            {
                int version = Interlocked.Increment(ref serverVersion);
                if (Random.Shared.Next(3) == 0)
                {
                    await Task.Yield();
                }

                generation.Invalidate();
                PublishCompleted(ref completedVersion, version);
                Thread.SpinWait(Random.Shared.Next(2000));
                await Task.Yield();
            }
        }))];

        Task[] readers = [.. Enumerable.Range(0, 8).Select(r => Task.Run(async () =>
        {
            window.Started();
            while (window.Running)
            {
                int floor = Volatile.Read(ref completedVersion);
                string key = readersShareKeys ? $"list-{Random.Shared.Next(4)}" : $"list-r{r}-{Random.Shared.Next(4)}";
                CancellationToken captured = generation.Capture();
                if (!generation.TryGet(key, out int result))
                {
                    result = Volatile.Read(ref serverVersion);
                    if (Random.Shared.Next(4) == 0)
                    {
                        await Task.Yield();
                    }

                    generation.Set(key, result, captured, slidingExpiration: TimeSpan.FromMinutes(5));
                }

                if (result < floor)
                {
                    Interlocked.Increment(ref violations);
                }

                Interlocked.Increment(ref reads);
            }
        }))];

        // Act
        await window.RunAsync(StressDuration, () => Interlocked.Read(ref reads) > 1000 && Volatile.Read(ref serverVersion) > 10, [.. writers, .. readers]);

        // Assert
        Console.WriteLine($"readersShareKeys={readersShareKeys} reads={reads} writes={serverVersion} violations={violations}");
        reads.ShouldBeGreaterThan(1000);
        violations.ShouldBe(0);
    }

    [TestMethod]
    public async Task ConcurrentNotesReadsAndDeletes_NoReadAfterACompletedDeleteSeesThePreDeleteList()
    {
        // Arrange: the server's list carries a version that each delete bumps before it responds.
        Notes notes = new(this.freeAgentClient, this.cache);
        Uri project = new(this.freeAgentClient.ApiBaseUrl, "v2/projects/1");
        int serverVersion = 0;
        int completedVersion = 0;
        int violations = 0;
        long reads = 0;
        this.handler.Responder = async request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                int version = Volatile.Read(ref serverVersion);
                if (Random.Shared.Next(3) == 0)
                {
                    await Task.Yield();
                }

                return Json($$"""{"notes":[{"note":"{{version}}"}]}""");
            }

            Interlocked.Increment(ref serverVersion);
            if (Random.Shared.Next(3) == 0)
            {
                await Task.Yield();
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        };

        using StressWindow window = new(loops: 9);
        Task writer = Task.Run(async () =>
        {
            window.Started();
            while (window.Running)
            {
                await notes.DeleteAsync("1");
                PublishCompleted(ref completedVersion, Volatile.Read(ref serverVersion));
                Thread.SpinWait(Random.Shared.Next(2000));
                await Task.Yield();
            }
        });

        Task[] readers = [.. Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            window.Started();
            while (window.Running)
            {
                int floor = Volatile.Read(ref completedVersion);
                IEnumerable<NoteItem> list = await notes.GetAllByProjectUrlAsync(project);
                if (int.Parse(list.Single().Note!) < floor)
                {
                    Interlocked.Increment(ref violations);
                }

                Interlocked.Increment(ref reads);
            }
        }))];

        // Act
        await window.RunAsync(StressDuration, () => Interlocked.Read(ref reads) > 100 && Volatile.Read(ref serverVersion) > 10, [writer, .. readers]);
        int finalRead = int.Parse((await notes.GetAllByProjectUrlAsync(project)).Single().Note!);

        // Assert
        Console.WriteLine($"reads={reads} writes={serverVersion} violations={violations}");
        finalRead.ShouldBe(Volatile.Read(ref serverVersion), "No stale entry should outlive the writes.");
        reads.ShouldBeGreaterThan(100);
        violations.ShouldBe(0);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task StressWindow_ALoopThrows_FailsWithoutWaitingForTheTimeToRunOut(bool throwsAfterStarting)
    {
        // Arrange: one loop throws, whether or not it has signalled that it started; another runs until stopped.
        using StressWindow window = new(loops: 2);
        Task failing = Task.Run(() =>
        {
            if (throwsAfterStarting)
            {
                window.Started();
            }

            throw new InvalidOperationException("The loop failed.");
        });
        Task running = Task.Run(async () =>
        {
            window.Started();
            while (window.Running)
            {
                await Task.Yield();
            }
        });
        System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();

        // Act
        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => window.RunAsync(TimeSpan.FromMinutes(10), static () => false, [failing, running]));

        // Assert
        thrown.Message.ShouldBe("The loop failed.");
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
        running.IsCompleted.ShouldBeTrue();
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

        generation.Invalidate();

        // Assert: the only state is the cache it writes to, the current generation's source, the lock that
        // serializes invalidations, and the dependents, which are fixed by the class's links in CacheDependencies.
        fields.Select(f => f.FieldType).OrderBy(t => t.Name).ShouldBe(
            [typeof(CacheGeneration[]), typeof(CancellationTokenSource), typeof(Func<IEnumerable<CacheGeneration>>), typeof(IMemoryCache), typeof(Lock)]);
    }

    [TestMethod]
    public void ResourceClasses_KeepNoCollectionOfCacheKeys()
    {
        // Assert: a collection field would grow with every distinct query cached.
        List<string> collectionFields = [.. ClientIl.ResourceTypes
            .SelectMany(t => t.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => !f.IsLiteral && f.FieldType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(f.FieldType))
            .Select(f => $"{f.DeclaringType!.Name}.{f.Name}")];

        collectionFields.ShouldBeEmpty();
    }

    [TestMethod]
    public void ResourceClassesThatCacheOrWrite_HoldACacheGeneration()
    {
        // Act
        List<string> without = [.. ClientIl.ResourceTypes
            .Where(t => (t.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(IMemoryCache))) || WriteCases.ContainsKey(t.Name))
                && !t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Any(f => f.FieldType == typeof(CacheGeneration)))
            .Select(t => t.Name)];

        // Assert
        without.ShouldBeEmpty();
    }

    [TestMethod]
    public void GetCacheGeneration_TwoInstancesOfAClass_ShareOneGeneration()
    {
        // Act
        CacheGeneration first = this.freeAgentClient.GetCacheGeneration<Notes>(this.cache);
        CacheGeneration second = this.freeAgentClient.GetCacheGeneration<Notes>(this.cache);

        // Assert
        second.ShouldBeSameAs(first);
        this.freeAgentClient.GetCacheGeneration<Contacts>(this.cache).ShouldNotBeSameAs(first);
    }

    [TestMethod]
    public async Task WriteThroughOneInstance_ExpiresWhatAnotherInstanceCached()
    {
        // Arrange
        Notes reader = new(this.freeAgentClient, this.cache);
        Notes writer = new(this.freeAgentClient, this.cache);
        Uri project = new(this.freeAgentClient.ApiBaseUrl, "v2/projects/1");
        this.handler.ListBody = """{"notes":[]}""";
        await reader.GetAllByProjectUrlAsync(project);

        // Act
        await writer.DeleteAsync("1");
        await reader.GetAllByProjectUrlAsync(project);

        // Assert
        this.handler.ListRequests.ShouldBe(2);
    }

    [TestMethod]
    public void WriteCases_CoverEveryClassThatWrites()
    {
        // Assert: CacheConventionTests counts the writing classes from the IL; this keeps the cases in step.
        List<string> writing = [.. ClientIl.ResourceTypes
            .Where(t => ClientIl.MethodsIncludingNested(t).SelectMany(ClientIl.Calls).Any(c => c.DeclaringType == typeof(CacheGeneration) && c.Name == nameof(CacheGeneration.InvalidateAfterAsync)))
            .Select(t => t.Name)
            .Order()];

        WriteCases.Keys.Order().ShouldBe(writing);
    }

    [TestMethod]
    [DynamicData(nameof(WritingResourceNames))]
    public async Task Write_AfterAReadWasCached_NextReadIsFetchedAgain(string resourceName)
    {
        // Arrange
        ReadCase read = ReadCaseFor(resourceName);
        this.handler.ListBody = read.Body;

        await read.ReadAsync(this.freeAgentClient, this.cache);
        await read.ReadAsync(this.freeAgentClient, this.cache);
        this.handler.ListRequests.ShouldBe(1, "The second read should come from the cache.");

        // Act
        await this.WriteAsync(resourceName);
        await read.ReadAsync(this.freeAgentClient, this.cache);

        // Assert
        this.handler.WriteRequests.ShouldBe(1);
        this.handler.ListRequests.ShouldBe(2);
    }

    [TestMethod]
    [DynamicData(nameof(WritingResourceNames))]
    public async Task ReadInFlightDuringAWrite_DoesNotCacheThePreWriteResult(string resourceName)
    {
        // Arrange: the read request is held at the handler until the write has completed.
        ReadCase read = ReadCaseFor(resourceName);
        this.handler.ListBody = read.Body;
        this.handler.HoldNextList();

        Task staleRead = Task.Run(() => read.ReadAsync(this.freeAgentClient, this.cache));
        await this.handler.ListRequestReceived.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        await this.WriteAsync(resourceName);
        this.handler.ReleaseList();
        await staleRead.WaitAsync(TimeSpan.FromSeconds(10));

        await read.ReadAsync(this.freeAgentClient, this.cache);

        // Assert: the read after the write goes to the API instead of returning the pre-write result.
        this.handler.ListRequests.ShouldBe(2);
    }

    [TestMethod]
    [DynamicData(nameof(WritingResourceNames))]
    public async Task WriteThatFails_StillExpiresTheCache(string resourceName)
    {
        // Arrange: the server may have carried out a write that ends in a 5xx.
        ReadCase read = ReadCaseFor(resourceName);
        this.handler.ListBody = read.Body;
        this.handler.WriteStatus = HttpStatusCode.BadGateway;
        await read.ReadAsync(this.freeAgentClient, this.cache);

        // Act
        await Should.ThrowAsync<FreeAgentApiException>(() => WriteCases[resourceName](this.freeAgentClient, this.cache));
        await read.ReadAsync(this.freeAgentClient, this.cache);

        // Assert
        this.handler.ListRequests.ShouldBe(2);
    }

    [TestMethod]
    public void CacheDependencies_AreTheReviewedLinks()
    {
        // Arrange: written out by hand, so removing or adding a link in CacheDependencies fails here until
        // the change is reviewed. "L" stands for every ledger-derived class.
        const string L = "L";
        Dictionary<string, string[]> expected = new()
        {
            [nameof(Attachments)] = [nameof(Expenses), nameof(Bills), nameof(BankTransactionExplanations)],
            [nameof(BankAccounts)] = [nameof(BankTransactions), L],
            [nameof(BankStatementUploads)] = [nameof(BankTransactions), nameof(BankAccounts), nameof(BankTransactionExplanations), L],
            [nameof(BankTransactionExplanations)] = [nameof(BankTransactions), nameof(Invoices), nameof(Bills), nameof(Contacts), L],
            [nameof(BankTransactions)] = [nameof(BankAccounts), nameof(BankTransactionExplanations), L],
            [nameof(Bills)] = [nameof(Contacts), L],
            [nameof(Categories)] = [L],
            [nameof(Contacts)] = [nameof(Projects), nameof(AgedDebtorsAndCreditors), nameof(Estimates)],
            [nameof(CreditNoteReconciliations)] = [nameof(CreditNotes), nameof(Invoices), nameof(Contacts), L],
            [nameof(CreditNotes)] = [nameof(Contacts), L],
            [nameof(EstimateItems)] = [nameof(Estimates)],
            [nameof(Estimates)] = [nameof(Invoices), nameof(Contacts), L],
            [nameof(Expenses)] = [nameof(Mileages), L],
            [nameof(Invoices)] = [nameof(CreditNotes), nameof(Timeslips), nameof(Expenses), nameof(Mileages), nameof(Estimates), nameof(Contacts), L],
            [nameof(JournalSets)] = [L],
            [nameof(Mileages)] = [nameof(Expenses), L],
            [nameof(OpeningBalances)] = [L],
            [nameof(Payroll)] = [L],
            [nameof(Projects)] = [nameof(Tasks), nameof(Timeslips), nameof(Estimates), nameof(Contacts)],
            [nameof(SalesTaxPeriods)] = [L],
            [nameof(Tasks)] = [nameof(Projects)],
            [nameof(Timeslips)] = [nameof(Projects)],
            [nameof(Users)] = [nameof(Projects)],
        };
        string[] ledgerDerived =
        [
            nameof(AgedDebtorsAndCreditors), nameof(BalanceSheetReports), nameof(CashFlowReports), nameof(ProfitAndLossReports),
            nameof(TrialBalances), nameof(Transactions), nameof(VatReturns), nameof(CorporationTaxReturns),
            nameof(FinalAccountsReports), nameof(SelfAssessmentReturns), nameof(CapitalAssets), nameof(HirePurchases), nameof(StockItems),
        ];

        // Act
        Dictionary<string, string> actual = ClientIl.ResourceTypes
            .Where(t => CacheDependencies.AlsoInvalidatedBy(t).Count > 0)
            .ToDictionary(t => t.Name, t => string.Join(", ", CacheDependencies.AlsoInvalidatedBy(t).Select(d => d.Name).Order()));

        // Assert
        actual.Keys.Order().ShouldBe(expected.Keys.Order());
        foreach ((string writer, string[] dependents) in expected)
        {
            string expectedDependents = string.Join(", ", dependents.SelectMany(d => d == L ? ledgerDerived : [d]).Distinct().Order());
            actual[writer].ShouldBe(expectedDependents, $"{writer} invalidates");
        }
    }

    [TestMethod]
    [DynamicData(nameof(DependencyLinks))]
    public async Task Write_ExpiresTheClassesItChanges(string writerName, string dependentName)
    {
        // Arrange: an entry cached by the dependent class, and one by a class no write is linked to.
        Type dependent = ClientIl.ResourceTypes.Single(t => t.Name == dependentName);
        CacheGeneration dependentGeneration = this.freeAgentClient.GetCacheGeneration(dependent, this.cache);
        CacheGeneration unrelated = this.freeAgentClient.GetCacheGeneration<Company>(this.cache);
        dependentGeneration.Set("dependent", "value", dependentGeneration.Capture());
        unrelated.Set("unrelated", "value", unrelated.Capture());

        // Act
        await this.WriteAsync(writerName);

        // Assert
        dependentGeneration.TryGet("dependent", out string? _).ShouldBeFalse($"A {writerName} write should expire what {dependentName} cached.");
        unrelated.TryGet("unrelated", out string? _).ShouldBeTrue();
    }

    private static TimeSpan StressDuration => TimeSpan.FromMilliseconds(
        int.TryParse(Environment.GetEnvironmentVariable("FREEAGENT_CACHE_STRESS_MS"), out int milliseconds) ? milliseconds : 1500);

    private static void PublishCompleted(ref int completedVersion, int version)
    {
        int seen;
        do
        {
            seen = Volatile.Read(ref completedVersion);
        }
        while (version > seen && Interlocked.CompareExchange(ref completedVersion, version, seen) != seen);
    }

    /// <summary>
    /// Gets the read to check for a writing class: its own, or, for a class that caches nothing, that of
    /// the first class its writes change.
    /// </summary>
    private static ReadCase ReadCaseFor(string resourceName)
    {
        if (ReadCases.TryGetValue(resourceName, out ReadCase? own))
        {
            return own;
        }

        Type writer = ClientIl.ResourceTypes.Single(t => t.Name == resourceName);
        return CacheDependencies.AlsoInvalidatedBy(writer).Select(t => ReadCases.GetValueOrDefault(t.Name)).First(r => r is not null)!;
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private async Task WriteAsync(string resourceName)
    {
        try
        {
            await WriteCases[resourceName](this.freeAgentClient, this.cache);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // The response arrived, and the cache was invalidated, before its empty body was read.
        }
    }

    /// <summary>
    /// Times a stress test from when all of its loops have started, not from when they were queued, so a
    /// busy machine that is slow to schedule them does not use up the time before they run.
    /// </summary>
    private sealed class StressWindow(int loops) : IDisposable
    {
        private static readonly TimeSpan HardCap = TimeSpan.FromSeconds(60);
        private readonly CountdownEvent started = new(loops);
        private readonly CancellationTokenSource stop = new();

        /// <summary>
        /// Gets a value indicating whether the loops should keep going.
        /// </summary>
        public bool Running => !this.stop.IsCancellationRequested;

        /// <summary>
        /// Called by each loop once, before its first iteration.
        /// </summary>
        public void Started() => this.started.Signal();

        /// <summary>
        /// Waits for every loop to start, then lets them run for at least the given time and until they have
        /// done enough work, but no longer than a hard cap, then stops them.
        /// </summary>
        /// <param name="minimum">The least time to run once every loop has started.</param>
        /// <param name="enough">Returns <see langword="true"/> once the loops have done enough work to check.</param>
        /// <returns>A task that completes when the loops have been told to stop.</returns>
        public async Task RunAsync(TimeSpan minimum, Func<bool> enough)
        {
            DateTime deadline = DateTime.UtcNow + HardCap;
            try
            {
                await Task.Run(() => this.started.Wait(HardCap)).ConfigureAwait(false);
                await Task.Delay(minimum).ConfigureAwait(false);
                while (!enough() && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(50).ConfigureAwait(false);
                }
            }
            finally
            {
                await this.stop.CancelAsync().ConfigureAwait(false);
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            this.started.Dispose();
            this.stop.Dispose();
        }
    }


    private sealed record ReadCase(Func<FreeAgentClient, IMemoryCache, Task> ReadAsync, string Body);

    /// <summary>
    /// Answers every GET with the list body, counting them, and can hold one GET until released.
    /// Every other request is counted as a write and gets an empty body with the write status.
    /// </summary>
    private sealed class GatedHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource listRequestReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int listRequests;
        private int writeRequests;
        private int holdNextList;

        public string ListBody { get; set; } = "{}";

        public HttpStatusCode WriteStatus { get; set; } = HttpStatusCode.OK;

        public Func<HttpRequestMessage, Task<HttpResponseMessage>>? Responder { get; set; }

        public int ListRequests => Volatile.Read(ref this.listRequests);

        public int WriteRequests => Volatile.Read(ref this.writeRequests);

        public Task ListRequestReceived => this.listRequestReceived.Task;

        public void HoldNextList() => Volatile.Write(ref this.holdNextList, 1);

        public void ReleaseList() => this.release.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (this.Responder is not null)
            {
                return await this.Responder(request).ConfigureAwait(false);
            }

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

            Interlocked.Increment(ref this.writeRequests);
            return new HttpResponseMessage(this.WriteStatus) { Content = new StringContent(string.Empty) };
        }
    }
}
