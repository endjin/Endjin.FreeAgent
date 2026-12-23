// <copyright file="NewEndpointsTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net;
using System.Text;

using Endjin.FreeAgent.Domain;
using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Tests the requests of the resource classes for the endpoints that FreeAgent added in 2026, and of the Accountancy
/// Practice API.
/// </summary>
[TestClass]
public class NewEndpointsTests
{
    private const string Mtd = "/v2/users/1/income_tax/mtd/2027-04-05";
    private static readonly DateOnly YearEnd = new(2027, 4, 5);

    private MemoryCache cache = null!;
    private TestHttpMessageHandler handler = null!;
    private HttpClient httpClient = null!;
    private IHttpClientFactory httpClientFactory = null!;
    private FreeAgentClient client = null!;

    public static IEnumerable<object[]> Requests =>
    [
        Row("GET", "/v2/account_locks", """{"account_locks":[]}""", c => c.AccountLocks.GetAsync()),
        Row("PUT", "/v2/account_locks", string.Empty, c => c.AccountLocks.SetUserLockAsync(new DateOnly(2024, 1, 1)), """{"account_lock":{"locked_to_date":"2024-01-01"}}"""),
        Row("DELETE", "/v2/account_locks", string.Empty, c => c.AccountLocks.DeleteUserLockAsync()),
        Row("GET", "/v2/cis_settings", """{"cis_settings":{}}""", c => c.CisSettings.GetAsync()),
        Row("PUT", "/v2/cis_settings", """{"cis_settings":{}}""", c => c.CisSettings.UpdateAsync(new() { ContractorDetails = new() { PayeNiPeriod = "Quarterly" } }), """{"cis_settings":{"contractor_details":{"paye_ni_period":"Quarterly"}}}"""),
        Row("PUT", "/v2/cis_settings", """{"cis_settings":{}}""", c => c.CisSettings.RemoveContractorDetailsAsync(), """{"cis_settings":{"contractor_details":null}}"""),
        Row("PUT", "/v2/cis_settings", """{"cis_settings":{}}""", c => c.CisSettings.RemoveSubcontractorDetailsAsync(), """{"cis_settings":{"subcontractor_details":null}}"""),
        Row("PUT", "/v2/cis_settings", """{"cis_settings":{}}""", c => c.CisSettings.RemovePriorDeductionsAsync(), """{"cis_settings":{"subcontractor_details":{"prior_deductions":null}}}"""),
        Row("GET", "/v2/tracking_groups?per_page=100", """{"tracking_groups":[]}""", c => c.TrackingGroups.GetAllAsync()),
        Row("GET", "/v2/tracking_groups?include_hidden=true&order_by=labels_count&reverse=true&per_page=100", """{"tracking_groups":[]}""", c => c.TrackingGroups.GetAllAsync(true, "labels_count", true)),
        Row("GET", "/v2/tracking_groups/1", """{"tracking_group":{}}""", c => c.TrackingGroups.GetByIdAsync("1")),
        Row("GET", "/v2/users/1/income_tax?per_page=100", """{"income_tax_returns":[]}""", c => c.IncomeTaxReturns.GetAllAsync("1")),
        Row("GET", "/v2/users/1/income_tax/mtd?per_page=100", """{"income_tax_returns":[]}""", c => c.IncomeTaxReturns.GetAllMtdAsync("1")),
        Row("GET", Mtd, """{"income_tax_return":{}}""", c => c.IncomeTaxReturns.GetMtdByPeriodEndAsync("1", YearEnd)),
        Row("PUT", Mtd + "/payments/2028-01-31/mark_as_paid", """{"income_tax_return":{}}""", c => c.IncomeTaxReturns.MarkMtdPaymentAsPaidAsync("1", YearEnd, new DateOnly(2028, 1, 31))),
        Row("PUT", Mtd + "/payments/2028-01-31/mark_as_unpaid", """{"income_tax_return":{}}""", c => c.IncomeTaxReturns.MarkMtdPaymentAsUnpaidAsync("1", YearEnd, new DateOnly(2028, 1, 31))),
        Row("PUT", Mtd + "/submissions/update/2026-07-05/mark_as_filed", """{"income_tax_return":{}}""", c => c.IncomeTaxReturns.MarkMtdUpdatesAsFiledAsync("1", YearEnd, new DateOnly(2026, 7, 5))),
        Row("PUT", Mtd + "/submissions/update/2026-07-05/mark_as_unfiled", """{"income_tax_return":{}}""", c => c.IncomeTaxReturns.MarkMtdUpdatesAsUnfiledAsync("1", YearEnd, new DateOnly(2026, 7, 5))),
        Row("GET", "/v2/practice", """{"name":"My Practice"}""", c => c.AccountancyPractices.GetPracticeAsync()),
        Row("GET", "/v2/clients?per_page=100", """{"clients":[]}""", c => c.AccountancyPractices.GetClientsAsync()),
        Row("GET", "/v2/clients?view=active&sort=-created_at&from_date=2020-01-01&to_date=2021-03-31&minimal_data=true&per_page=500", """{"clients":[]}""", c => c.AccountancyPractices.GetClientsAsync("active", "-created_at", new DateOnly(2020, 1, 1), new DateOnly(2021, 3, 31), minimalData: true)),
        Row("GET", "/v2/account_managers?per_page=100", """{"account_managers":[]}""", c => c.AccountancyPractices.GetAccountManagersAsync()),
        Row("GET", "/v2/account_managers/123", """{"account_manager":{}}""", c => c.AccountancyPractices.GetAccountManagerByIdAsync("123")),
        Row("GET", "/v2/account_managers/me", """{"account_manager":{}}""", c => c.AccountancyPractices.GetCurrentAccountManagerAsync()),
    ];

    [TestInitialize]
    public async Task Setup()
    {
        this.cache = new MemoryCache(new MemoryCacheOptions());
        this.handler = new TestHttpMessageHandler();
        this.httpClient = new HttpClient(this.handler, disposeHandler: false);
        this.httpClientFactory = Substitute.For<IHttpClientFactory>();
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(this.httpClient);
        this.client = new FreeAgentClient(new FreeAgentOptionsBuilder().Build(), this.cache, this.httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(this.client, this.httpClientFactory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        this.httpClient.Dispose();
        this.handler.Dispose();
        this.cache.Dispose();
    }

    [TestMethod]
    [DynamicData(nameof(Requests))]
    public async Task Method_SendsTheDocumentedRequest(string method, string pathAndQuery, string response, Func<FreeAgentClient, Task> call, string? body)
    {
        // Arrange
        this.handler.Response = Json(response);

        // Act
        await call(this.client);

        // Assert
        HttpRequestMessage request = this.handler.LastRequest.ShouldNotBeNull();
        request.Method.Method.ShouldBe(method);
        request.RequestUri!.PathAndQuery.ShouldBe(pathAndQuery);

        if (body is not null)
        {
            (await request.Content!.ReadAsStringAsync()).ShouldBe(body);
        }
    }

    [TestMethod]
    public async Task CisSettingsWrite_ExpiresTheCachedBands()
    {
        // Arrange
        this.handler.Response = Json("""{"available_bands":[{"name":"cis_gross"}]}""");
        await this.client.CisBands.GetAvailableBandsAsync();
        this.handler.Response = Json("""{"cis_settings":{}}""");
        await this.client.CisSettings.RemoveSubcontractorDetailsAsync();
        this.handler.Response = Json("""{"available_bands":[]}""");

        // Act
        IEnumerable<CisBand> bands = await this.client.CisBands.GetAvailableBandsAsync();

        // Assert
        bands.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task ForClientCompany_SendsTheSubdomainAndDoesNotShareCachedData()
    {
        // Arrange: a new HttpClient each time, as a real factory gives, because the header belongs to the HttpClient.
        this.httpClientFactory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(this.handler, disposeHandler: false));
        this.handler.Response = Json("""{"contacts":[{"organisation_name":"Practice contact"}]}""");
        await this.client.Contacts.GetAllAsync("active", cancellationToken: CancellationToken.None);
        this.handler.LastRequest!.Headers.Contains("X-Subdomain").ShouldBeFalse();
        this.handler.Response = Json("""{"contacts":[{"organisation_name":"Client contact"}]}""");

        // Act
        FreeAgentClient company = this.client.ForClientCompany("TestCompany");
        IEnumerable<Contact> contacts = await company.Contacts.GetAllAsync("active", cancellationToken: CancellationToken.None);

        // Assert
        contacts.ShouldHaveSingleItem().OrganisationName.ShouldBe("Client contact");
        HttpRequestMessage request = this.handler.LastRequest!;
        request.Headers.GetValues("X-Subdomain").ShouldBe(["testcompany"]);
        request.Headers.Authorization!.Parameter.ShouldBe("test-token");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("a.b")]
    [DataRow("a\r\nX-Other: 1")]
    public void ForClientCompany_InvalidSubdomain_Throws(string subdomain) =>
        Should.Throw<ArgumentException>(() => this.client.ForClientCompany(subdomain));

    private static object[] Row(string method, string pathAndQuery, string response, Func<FreeAgentClient, Task> call, string? body = null) =>
        [method, pathAndQuery, response, call, body!];

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
}
