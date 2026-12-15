// <copyright file="CultureSiteTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Globalization;
using System.Net;
using System.Text;

using Microsoft.Extensions.Logging;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks, under the <c>th-TH</c> culture (Buddhist calendar), the request URI of each resource method that
/// writes a date or an absolute URI into its path or query string and has no culture test of its own.
/// </summary>
[TestClass]
public class CultureSiteTests
{
    private static readonly DateOnly PeriodEnd = new(2024, 3, 31);
    private static readonly DateOnly PaymentDate = new(2025, 1, 31);
    private static readonly Uri User = new("https://api.freeagent.com/v2/users/1");
    private static readonly Uri Contact = new("https://api.freeagent.com/v2/contacts/7");

    private static readonly Dictionary<string, (Func<FreeAgentClient, IMemoryCache, Task> Call, string Expected)> Sites = new(StringComparer.Ordinal)
    {
        ["CorporationTaxReturns.MarkAsFiledAsync"] = ((c, m) => new CorporationTaxReturns(c, m).MarkAsFiledAsync(PeriodEnd), "/v2/corporation_tax_returns/2024-03-31/mark_as_filed"),
        ["CorporationTaxReturns.MarkAsUnfiledAsync"] = ((c, m) => new CorporationTaxReturns(c, m).MarkAsUnfiledAsync(PeriodEnd), "/v2/corporation_tax_returns/2024-03-31/mark_as_unfiled"),
        ["CorporationTaxReturns.MarkAsPaidAsync"] = ((c, m) => new CorporationTaxReturns(c, m).MarkAsPaidAsync(PeriodEnd), "/v2/corporation_tax_returns/2024-03-31/mark_as_paid"),
        ["CorporationTaxReturns.MarkAsUnpaidAsync"] = ((c, m) => new CorporationTaxReturns(c, m).MarkAsUnpaidAsync(PeriodEnd), "/v2/corporation_tax_returns/2024-03-31/mark_as_unpaid"),
        ["FinalAccountsReports.MarkAsFiledAsync"] = ((c, m) => new FinalAccountsReports(c, m).MarkAsFiledAsync(PeriodEnd), "/v2/final_accounts_reports/2024-03-31/mark_as_filed"),
        ["FinalAccountsReports.MarkAsUnfiledAsync"] = ((c, m) => new FinalAccountsReports(c, m).MarkAsUnfiledAsync(PeriodEnd), "/v2/final_accounts_reports/2024-03-31/mark_as_unfiled"),
        ["SelfAssessmentReturns.GetByPeriodEndAsync"] = ((c, m) => new SelfAssessmentReturns(c, m).GetByPeriodEndAsync("1", PeriodEnd), "/v2/users/1/self_assessment_returns/2024-03-31"),
        ["SelfAssessmentReturns.MarkAsFiledAsync"] = ((c, m) => new SelfAssessmentReturns(c, m).MarkAsFiledAsync("1", PeriodEnd), "/v2/users/1/self_assessment_returns/2024-03-31/mark_as_filed"),
        ["SelfAssessmentReturns.MarkAsUnfiledAsync"] = ((c, m) => new SelfAssessmentReturns(c, m).MarkAsUnfiledAsync("1", PeriodEnd), "/v2/users/1/self_assessment_returns/2024-03-31/mark_as_unfiled"),
        ["SelfAssessmentReturns.MarkPaymentAsPaidAsync"] = ((c, m) => new SelfAssessmentReturns(c, m).MarkPaymentAsPaidAsync("1", PeriodEnd, PaymentDate), "/v2/users/1/self_assessment_returns/2024-03-31/payments/2025-01-31/mark_as_paid"),
        ["SelfAssessmentReturns.MarkPaymentAsUnpaidAsync"] = ((c, m) => new SelfAssessmentReturns(c, m).MarkPaymentAsUnpaidAsync("1", PeriodEnd, PaymentDate), "/v2/users/1/self_assessment_returns/2024-03-31/payments/2025-01-31/mark_as_unpaid"),
        ["PayrollProfiles.GetByUserAsync"] = ((c, m) => new PayrollProfiles(c, m).GetByUserAsync(2026, User), "/v2/payroll_profiles/2026?user=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fusers%2F1&per_page=100"),
        ["RecurringInvoices.GetAllByContactAsync"] = ((c, m) => new RecurringInvoices(c, m).GetAllByContactAsync(Contact), "/v2/recurring_invoices?contact=https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fcontacts%2F7&per_page=100"),
    };

    /// <summary>
    /// Gets the names of the methods the test runs.
    /// </summary>
    public static IEnumerable<object[]> SiteNames => Sites.Keys.Select(name => new object[] { name });

    [TestMethod]
    [DynamicData(nameof(SiteNames))]
    public async Task Method_UnderThaiCulture_SendsGregorianDatesAndEscapedAbsoluteUris(string name)
    {
        // Arrange
        (Func<FreeAgentClient, IMemoryCache, Task> call, string expected) = Sites[name];
        using MemoryCache cache = new(new MemoryCacheOptions());
        using TestHttpMessageHandler handler = new();
        using HttpClient httpClient = new(handler);
        IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(Arg.Any<string>()).Returns(httpClient);
        FreeAgentClient client = new(new FreeAgentOptionsBuilder().Build(), cache, httpClientFactory, Substitute.For<ILoggerFactory>());
        await TestHelper.SetupForTestingAsync(client, httpClientFactory).ConfigureAwait(false);

        // Only the request URI matters here, so the body may not deserialise into the method's result.
        handler.Response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("th-TH");

        // Act
        try
        {
            await call(client, cache).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // The empty body has no record; the request has already been sent.
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        // Assert
        handler.LastRequest!.RequestUri!.PathAndQuery.ShouldBe(expected);
    }
}
