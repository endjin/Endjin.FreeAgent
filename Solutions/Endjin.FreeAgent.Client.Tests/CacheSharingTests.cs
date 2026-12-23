// <copyright file="CacheSharingTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Endjin.FreeAgent.Domain;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Covers what clients see of each other's cache entries: clients that share an <see cref="IMemoryCache"/>
/// share its generations, so a write through one expires what another cached under the same key, and
/// clients with separate caches do not affect each other. Also covers the joins that read one class's
/// cache to build another's.
/// </summary>
[TestClass]
public class CacheSharingTests
{
    private const string InvoiceUrl = "https://api.freeagent.com/v2/invoices/1";
    private const string FirstContact = "https://api.freeagent.com/v2/contacts/1";
    private const string SecondContact = "https://api.freeagent.com/v2/contacts/2";

    [TestMethod]
    public async Task SharedCache_InvoiceUpdatedThroughOneClient_ItsByIdReadIsFresh()
    {
        // Arrange: client B caches version 1; client A then updates the invoice and reads it.
        using MemoryCache cache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient a = await CreateClientAsync(cache, server);
        FreeAgentClient b = await CreateClientAsync(cache, server);
        (await b.Invoices.GetByIdAsync("1")).Reference.ShouldBe("v1");

        // Act
        await a.Invoices.UpdateAsync("1", new Invoice());
        Invoice afterWrite = await a.Invoices.GetByIdAsync("1");
        Invoice throughOtherClient = await b.Invoices.GetByIdAsync("1");

        // Assert
        afterWrite.Reference.ShouldBe("v2");
        throughOtherClient.Reference.ShouldBe("v2");
    }

    [TestMethod]
    public async Task SharedCache_ProjectCreatedThroughOneClient_TheOtherClientsListIsFresh()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient a = await CreateClientAsync(cache, server);
        FreeAgentClient b = await CreateClientAsync(cache, server);
        (await b.Projects.GetAllActiveAsync()).Count().ShouldBe(1);

        // Act
        await a.Projects.CreateAsync(NewProject());
        List<Project> throughWriter = [.. await a.Projects.GetAllActiveAsync()];
        List<Project> throughOther = [.. await b.Projects.GetAllActiveAsync()];

        // Assert
        throughWriter.Count.ShouldBe(2);
        throughOther.Count.ShouldBe(2);
    }

    [TestMethod]
    public async Task SharedCache_WriteThroughOneClient_ExpiresAnotherClassCachedByTheOther()
    {
        // Arrange: a Projects write expires what Contacts cached, whichever client cached it.
        using MemoryCache cache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient a = await CreateClientAsync(cache, server);
        FreeAgentClient b = await CreateClientAsync(cache, server);
        (await b.Contacts.GetAllWithActiveProjectsAsync()).Count().ShouldBe(1);

        // Act
        await a.Projects.CreateAsync(NewProject());
        List<Contact> contacts = [.. await b.Contacts.GetAllWithActiveProjectsAsync()];

        // Assert
        contacts.Count.ShouldBe(2);
    }

    [TestMethod]
    public async Task SeparateCaches_WriteThroughOneClient_DoesNotExpireTheOthersEntries()
    {
        // Arrange
        using MemoryCache cacheA = new(new MemoryCacheOptions());
        using MemoryCache cacheB = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient a = await CreateClientAsync(cacheA, server);
        FreeAgentClient b = await CreateClientAsync(cacheB, server);
        await b.Invoices.GetByIdAsync("1");
        int readsBefore = server.Reads;

        // Act
        await a.Invoices.UpdateAsync("1", new Invoice());
        Invoice cachedInB = await b.Invoices.GetByIdAsync("1");

        // Assert: B's own cache was not touched by A's write.
        cachedInB.Reference.ShouldBe("v1");
        server.Reads.ShouldBe(readsBefore);
        a.GetCacheGeneration<Invoices>(cacheA).ShouldNotBeSameAs(b.GetCacheGeneration<Invoices>(cacheB));
    }

    [TestMethod]
    public async Task SharedCache_TwoClients_GetTheSameGeneration()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());
        using MemoryCache other = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient a = await CreateClientAsync(cache, server);
        FreeAgentClient b = await CreateClientAsync(cache, server);

        // Act
        CacheGeneration throughA = a.GetCacheGeneration<Invoices>(cache);
        CacheGeneration throughB = b.GetCacheGeneration<Invoices>(cache);

        // Assert
        throughB.ShouldBeSameAs(throughA);
        a.GetCacheGeneration<Invoices>(other).ShouldNotBeSameAs(throughA);
    }

    [TestMethod]
    public async Task WriterThatCachesNothing_GivenAnotherCache_ExpiresWhatIsCachedThere()
    {
        // Arrange: Estimates is created with a cache other than the client's own.
        using MemoryCache clientCache = new(new MemoryCacheOptions());
        using MemoryCache estimatesCache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient client = await CreateClientAsync(clientCache, server);
        CacheGeneration estimates = client.GetCacheGeneration<Estimates>(estimatesCache);
        estimates.Set("estimates", "value", estimates.Capture());

        // Act
        await new EstimateItems(client, estimatesCache).DeleteAsync("1");

        // Assert
        estimates.TryGet("estimates", out string? _).ShouldBeFalse();
    }

    [TestMethod]
    public async Task ProjectCreated_ThenGetAllActive_JoinsTheNewlyActiveContact()
    {
        // Arrange: the list, and the contacts with active projects it joins on, are both cached.
        using MemoryCache cache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient client = await CreateClientAsync(cache, server);
        (await client.Projects.GetAllActiveAsync()).Single().ContactEntry.ShouldNotBeNull();

        // Act: the new project's contact had no active project before.
        await client.Projects.CreateAsync(NewProject());
        List<Project> projects = [.. await client.Projects.GetAllActiveAsync()];

        // Assert
        projects.Count.ShouldBe(2);
        projects.ShouldAllBe(p => p.ContactEntry != null);
        projects.Single(p => p.Contact == new Uri(SecondContact)).ContactEntry!.Url.ShouldBe(new Uri(SecondContact));
    }

    [TestMethod]
    public async Task InvoiceWrite_ThenGetAllActiveProjects_JoinsTheContactsNewBalance()
    {
        // Arrange: the projects list embeds each project's contact, with its account balance.
        using MemoryCache cache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient client = await CreateClientAsync(cache, server);
        await client.Projects.CreateAsync(NewProject());
        (await client.Projects.GetAllActiveAsync()).Single(p => p.Contact == new Uri(SecondContact)).ContactEntry!.AccountBalance.ShouldBe(0m);

        // Act: an invoice changes what the contact owes.
        await client.Invoices.CreateAsync(new Invoice());
        Project project = (await client.Projects.GetAllActiveAsync()).Single(p => p.Contact == new Uri(SecondContact));

        // Assert
        project.ContactEntry!.AccountBalance.ShouldBe(100m);
    }

    [TestMethod]
    public async Task ContactRenamed_ThenGetAllInvoices_HasTheNewContactName()
    {
        // Arrange: each invoice carries its contact's name.
        using MemoryCache cache = new(new MemoryCacheOptions());
        FakeServer server = new();
        FreeAgentClient client = await CreateClientAsync(cache, server);
        (await client.Invoices.GetAllAsync()).Single().ContactName.ShouldBe("Second");

        // Act
        await client.Contacts.UpdateAsync("2", new Contact { OrganisationName = "Second Renamed" });
        Invoice invoice = (await client.Invoices.GetAllAsync()).Single();

        // Assert
        invoice.ContactName.ShouldBe("Second Renamed");
    }

    private static Project NewProject() => new()
    {
        Contact = new Uri(SecondContact),
        Name = "Second",
        Status = "Active",
        Currency = "GBP",
        BudgetUnits = "Hours",
    };

    private static async Task<FreeAgentClient> CreateClientAsync(IMemoryCache cache, FakeServer server)
    {
        HttpClient httpClient = new(server);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(httpClient);

        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, httpClientFactory);
        return client;
    }

    /// <summary>
    /// A FreeAgent stand-in holding one invoice for the second contact, whose reference is its version, and a
    /// list of active projects with the contacts that have them. Writing an invoice bumps its version and adds
    /// 100 to the second contact's balance; updating a contact renames the second contact; a POST to projects
    /// adds a project for the second contact. Several clients may use one instance.
    /// </summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        private readonly Lock gate = new();
        private int invoiceVersion = 1;
        private int projectCount = 1;
        private decimal secondContactBalance;
        private string secondContactName = "Second";
        private int reads;

        public int Reads => Volatile.Read(ref this.reads);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (this.gate)
            {
                return Task.FromResult(this.Respond(request));
            }
        }

        private HttpResponseMessage Respond(HttpRequestMessage request)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
            {
                this.reads++;
            }

            if (path.StartsWith("/v2/invoices", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Put || request.Method == HttpMethod.Post)
                {
                    // An invoice for the second contact raises what it owes.
                    this.invoiceVersion++;
                    this.secondContactBalance += 100m;
                }

                return path == "/v2/invoices" && request.Method == HttpMethod.Get
                    ? Json($$"""{"invoices":[{{this.Invoice()}}]}""")
                    : Json(this.Invoice(), root: "invoice");
            }

            if (path.StartsWith("/v2/projects", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Post)
                {
                    this.projectCount = 2;
                    return Json(Project(2, SecondContact), HttpStatusCode.Created, "project");
                }

                string projects = this.projectCount == 1
                    ? Project(1, FirstContact)
                    : $"{Project(1, FirstContact)},{Project(2, SecondContact)}";
                return Json($$"""{"projects":[{{projects}}]}""");
            }

            if (path.StartsWith("/v2/contacts", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Put)
                {
                    this.secondContactName = "Second Renamed";
                    return Json(this.Contact(SecondContact), root: "contact");
                }

                string contacts = this.projectCount == 1
                    ? this.Contact(FirstContact)
                    : $"{this.Contact(FirstContact)},{this.Contact(SecondContact)}";
                return Json($$"""{"contacts":[{{contacts}}]}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        private static string Project(int id, string contact) =>
            $$"""{"url":"https://api.freeagent.com/v2/projects/{{id}}","name":"Project {{id}}","status":"Active","currency":"GBP","budget_units":"Hours","contact":"{{contact}}"}""";

        private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK, string? root = null) => new(status)
        {
            Content = new StringContent(root is null ? body : $$"""{"{{root}}":{{body}}}""", Encoding.UTF8, "application/json"),
        };

        private string Invoice() =>
            $$$"""{"url":"{{{InvoiceUrl}}}","reference":"v{{{this.invoiceVersion}}}","contact":"{{{SecondContact}}}","contact_name":"{{{this.secondContactName}}}"}""";

        private string Contact(string url) => url == SecondContact
            ? $$"""{"url":"{{url}}","organisation_name":"{{this.secondContactName}}","account_balance":"{{this.secondContactBalance}}"}"""
            : $$"""{"url":"{{url}}","organisation_name":"First","account_balance":"0"}""";
    }

    [TestMethod]
    public async Task SharedCache_DifferentAccountsAndSandbox_UseTheirOwnTokensAndData()
    {
        // Arrange: each client has its own credentials, and the server answers with the account of the token it gets.
        using MemoryCache cache = new(new MemoryCacheOptions());
        AccountServer server = new();
        FreeAgentClient[] clients =
        [
            CreateAccountClient(cache, server, "acme", useSandbox: false),
            CreateAccountClient(cache, server, "globex", useSandbox: false),
            CreateAccountClient(cache, server, "acme", useSandbox: true),
        ];

        // Act
        List<string?> names = [];
        foreach (FreeAgentClient client in clients)
        {
            names.Add((await client.Company.GetAsync()).Name);
            names.Add((await client.Company.GetAsync()).Name);
        }

        // Assert
        names.ShouldBe(
        [
            "acme@api.freeagent.com", "acme@api.freeagent.com",
            "globex@api.freeagent.com", "globex@api.freeagent.com",
            "acme@api.sandbox.freeagent.com", "acme@api.sandbox.freeagent.com",
        ]);
        server.TokenRequests.ShouldBe(3);
        server.Reads.ShouldBe(3);
    }

    [TestMethod]
    public async Task SharedCache_SameCredentials_ShareTheTokenAndData()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());
        AccountServer server = new();

        // Act
        await CreateAccountClient(cache, server, "acme", useSandbox: false).Company.GetAsync();
        await CreateAccountClient(cache, server, "acme", useSandbox: false).Company.GetAsync();

        // Assert
        server.TokenRequests.ShouldBe(1);
        server.Reads.ShouldBe(1);
    }

    [TestMethod]
    public void SharedCache_CustomProviders_ShareOnlyForTheSameProviderInstance()
    {
        // Arrange
        using MemoryCache cache = new(new MemoryCacheOptions());
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        ILoggerFactory loggers = Substitute.For<ILoggerFactory>();
        IAuthenticationProvider provider = Substitute.For<IAuthenticationProvider>();
        FreeAgentClient first = new(provider, cache, factory, loggers);

        // Act and assert
        new FreeAgentClient(provider, cache, factory, loggers).GetCacheGeneration<Invoices>(cache)
            .ShouldBeSameAs(first.GetCacheGeneration<Invoices>(cache));
        new FreeAgentClient(provider, cache, factory, loggers, FreeAgentOptions.SandboxApiBaseUrl).GetCacheGeneration<Invoices>(cache)
            .ShouldNotBeSameAs(first.GetCacheGeneration<Invoices>(cache));
        new FreeAgentClient(Substitute.For<IAuthenticationProvider>(), cache, factory, loggers).GetCacheGeneration<Invoices>(cache)
            .ShouldNotBeSameAs(first.GetCacheGeneration<Invoices>(cache));
    }

    [TestMethod]
    public void CacheKeys_DoNotContainCredentials()
    {
        // Act
        string key = CacheScope.ForCredentials(FreeAgentOptions.ProductionApiBaseUrl, "client-id", "refresh-token").Key;

        // Assert
        key.ShouldNotContain("client-id");
        key.ShouldNotContain("refresh-token");
    }

    private static FreeAgentClient CreateAccountClient(IMemoryCache cache, AccountServer server, string account, bool useSandbox)
    {
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(server, disposeHandler: false));
        FreeAgentOptions options = new() { ClientId = "app", ClientSecret = "secret", RefreshToken = account, UseSandbox = useSandbox };

        return new FreeAgentClient(options, cache, factory, Substitute.For<ILoggerFactory>());
    }

    /// <summary>
    /// A server where the refresh token is the account's name, and the company's name is the access token's.
    /// </summary>
    private sealed class AccountServer : HttpMessageHandler
    {
        public int TokenRequests { get; private set; }

        public int Reads { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string host = request.RequestUri!.Host;
            string body;
            if (request.RequestUri.AbsolutePath == "/v2/token_endpoint")
            {
                this.TokenRequests++;
                string form = await request.Content!.ReadAsStringAsync(cancellationToken);
                string account = form.Split('&').Single(p => p.StartsWith("refresh_token=", StringComparison.Ordinal))["refresh_token=".Length..];

                // Rotate the refresh token, which must not change what the client shares.
                body = $$"""{"access_token":"{{account}}@{{host}}","token_type":"bearer","expires_in":3600,"refresh_token":"rotated-{{account}}"}""";
            }
            else
            {
                this.Reads++;
                body = $$$"""{"company":{"name":"{{{request.Headers.Authorization!.Parameter}}}"}}""";
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}