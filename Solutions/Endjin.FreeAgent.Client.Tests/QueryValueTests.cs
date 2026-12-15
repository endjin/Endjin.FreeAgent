// <copyright file="QueryValueTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Globalization;

namespace Endjin.FreeAgent.Client.Tests;

[TestClass]
public class QueryValueTests
{
    [TestMethod]
    [DataRow("th-TH")]
    [DataRow("ar-SA")]
    [DataRow("fi-FI")]
    public void Date_DateOnlyUnderNonGregorianCulture_FormatsInvariantGregorianDate(string cultureName)
    {
        string result = InCulture(cultureName, () => QueryValue.Date(new DateOnly(2025, 3, 6)));

        result.ShouldBe("2025-03-06");
    }

    [TestMethod]
    [DataRow("th-TH")]
    [DataRow("ar-SA")]
    [DataRow("fi-FI")]
    public void Date_DateTimeUnderNonGregorianCulture_FormatsInvariantGregorianDate(string cultureName)
    {
        string result = InCulture(cultureName, () => QueryValue.Date(new DateTime(2025, 3, 6, 23, 59, 59, DateTimeKind.Local)));

        result.ShouldBe("2025-03-06");
    }

    [TestMethod]
    [DataRow("th-TH")]
    [DataRow("ar-SA")]
    [DataRow("fi-FI")]
    public void Timestamp_OffsetInputUnderCulture_ConvertsToUtcAndEscapes(string cultureName)
    {
        DateTimeOffset value = new(2025, 3, 15, 10, 30, 0, 123, TimeSpan.FromHours(1));

        string result = InCulture(cultureName, () => QueryValue.Timestamp(value));

        result.ShouldBe("2025-03-15T09%3A30%3A00.123Z");
    }

    [TestMethod]
    public void Timestamp_OffsetCrossesMidnight_UsesUtcDate()
    {
        DateTimeOffset value = new(2025, 3, 6, 0, 30, 0, TimeSpan.FromHours(1));

        string result = InCulture("th-TH", () => QueryValue.Timestamp(value));

        result.ShouldBe("2025-03-05T23%3A30%3A00.000Z");
    }

    [TestMethod]
    [DataRow("th-TH")]
    [DataRow("ar-SA")]
    [DataRow("fi-FI")]
    public void AbsoluteUri_AbsoluteUri_ReturnsEscapedUri(string cultureName)
    {
        Uri value = new("https://api.freeagent.com/v2/contacts/a b");

        string result = InCulture(cultureName, () => QueryValue.AbsoluteUri(value));

        result.ShouldBe(Uri.EscapeDataString(value.AbsoluteUri));
        result.ShouldBe("https%3A%2F%2Fapi.freeagent.com%2Fv2%2Fcontacts%2Fa%2520b");
    }

    [TestMethod]
    public void AbsoluteUri_Null_ThrowsArgumentNullExceptionNamingParameter()
    {
        Uri contact = null!;

        ArgumentNullException ex = Should.Throw<ArgumentNullException>(() => QueryValue.AbsoluteUri(contact));

        ex.ParamName.ShouldBe("contact");
    }

    [TestMethod]
    public void AbsoluteUri_RelativeUri_ThrowsArgumentExceptionNamingParameter()
    {
        Uri contact = new("contacts/123", UriKind.Relative);

        ArgumentException ex = Should.Throw<ArgumentException>(() => QueryValue.AbsoluteUri(contact));

        ex.ShouldNotBeOfType<ArgumentNullException>();
        ex.ParamName.ShouldBe("contact");
    }

    [TestMethod]
    [DataRow("https://api.freeagent.com/v2/contacts/123?view=all")]
    [DataRow("https://api.freeagent.com/v2/contacts/123?")]
    [DataRow("https://api.freeagent.com/v2/contacts/123#top")]
    [DataRow("https://api.freeagent.com/v2/contacts/123?view=all#top")]
    public void AbsoluteUri_UriWithQueryOrFragment_ThrowsArgumentExceptionNamingParameter(string uri)
    {
        Uri contact = new(uri);

        ArgumentException ex = Should.Throw<ArgumentException>(() => QueryValue.AbsoluteUri(contact));

        ex.ShouldNotBeOfType<ArgumentNullException>();
        ex.ParamName.ShouldBe("contact");
    }

    private static T InCulture<T>(string cultureName, Func<T> action)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
