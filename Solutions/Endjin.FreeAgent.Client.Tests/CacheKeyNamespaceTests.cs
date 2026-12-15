// <copyright file="CacheKeyNamespaceTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Endjin.FreeAgent.Domain;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks that a lookup by name is not cached under the same key as a lookup by id, so a name that is the
/// same as an id does not return the record with that id.
/// </summary>
[TestClass]
public class CacheKeyNamespaceTests
{
    private const string ContactById = """{"contact":{"url":"https://api.freeagent.com/v2/contacts/42","organisation_name":"Acme"}}""";
    private const string ContactsList = """{"contacts":[{"url":"https://api.freeagent.com/v2/contacts/7","organisation_name":"42"}]}""";
    private const string ProjectById = """{"project":{"url":"https://api.freeagent.com/v2/projects/42","name":"Website","contact":"https://api.freeagent.com/v2/contacts/1","status":"Active","currency":"GBP","budget_units":"Hours"}}""";
    private const string ProjectsList = """{"projects":[{"url":"https://api.freeagent.com/v2/projects/7","name":"42","contact":"https://api.freeagent.com/v2/contacts/1","status":"Active","currency":"GBP","budget_units":"Hours"}]}""";

    private MemoryCache cache = null!;
    private TestHttpMessageHandler handler = null!;
    private HttpClient httpClient = null!;
    private FreeAgentClient client = null!;

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.handler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
        this.client = new FreeAgentClient(new FreeAgentOptionsBuilder().Build(), this.cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(this.client, httpClientFactory).ConfigureAwait(false);

        this.handler.SetupResponse("/v2/contacts/42", Json(ContactById));
        this.handler.SetupResponse("/v2/contacts?", Json(ContactsList));
        this.handler.SetupResponse("/v2/projects/42", Json(ProjectById));
        this.handler.SetupResponse("/v2/projects", Json(ProjectsList));
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.handler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    public async Task ContactsGetByOrganisationNameAsync_NameIsAnIdAlreadyCached_ReturnsTheContactWithThatName()
    {
        // Arrange
        Contact byId = await this.client.Contacts.GetByIdAsync("42").ConfigureAwait(false);

        // Act
        Contact byName = await this.client.Contacts.GetByOrganisationNameAsync("42").ConfigureAwait(false);

        // Assert
        byId.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/42"));
        byName.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/7"));
    }

    [TestMethod]
    public async Task ContactsGetByIdAsync_IdIsANameAlreadyCached_ReturnsTheContactWithThatId()
    {
        // Arrange
        Contact byName = await this.client.Contacts.GetByOrganisationNameAsync("42").ConfigureAwait(false);

        // Act
        Contact byId = await this.client.Contacts.GetByIdAsync("42").ConfigureAwait(false);

        // Assert
        byName.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/7"));
        byId.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/contacts/42"));
    }

    [TestMethod]
    public async Task ProjectsGetByNameAsync_NameIsAnIdAlreadyCached_ReturnsTheProjectWithThatName()
    {
        // Arrange
        Project byId = await this.client.Projects.GetByIdAsync("42").ConfigureAwait(false);

        // Act
        Project byName = await this.client.Projects.GetByNameAsync("42").ConfigureAwait(false);

        // Assert
        byId.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/projects/42"));
        byName.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/projects/7"));
    }

    [TestMethod]
    public async Task ProjectsGetByIdAsync_IdIsANameAlreadyCached_ReturnsTheProjectWithThatId()
    {
        // Arrange
        Project byName = await this.client.Projects.GetByNameAsync("42").ConfigureAwait(false);

        // Act
        Project byId = await this.client.Projects.GetByIdAsync("42").ConfigureAwait(false);

        // Assert
        byName.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/projects/7"));
        byId.Url.ShouldBe(new Uri("https://api.freeagent.com/v2/projects/42"));
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}
