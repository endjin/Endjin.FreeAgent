// <copyright file="LinkHeaderTests.cs" company="Endjin Limited">
// Copyright (c) Endjin Limited. All rights reserved.
// </copyright>

using System.Net.Http.Headers;

using Endjin.FreeAgent.Domain;

namespace Endjin.FreeAgent.Client.Tests;

/// <summary>
/// Checks how <see cref="ClientBase.ExtractLinksFromHeader(HttpResponseHeaders, Uri?)"/> reads <c>Link</c> headers.
/// </summary>
[TestClass]
public class LinkHeaderTests
{
    private static readonly Uri RequestUri = new("https://api.freeagent.com/v2/users?page=1");

    [TestMethod]
    public void ExtractLinksFromHeader_FreeAgentDocumentedFormat_ReadsNextAndLast()
    {
        // Arrange: the format in FreeAgent's documentation, with single-quoted rel values.
        HttpResponseHeaders headers = Headers(
            "<https://api.freeagent.com/v2/contacts?page=2>; rel='next', <https://api.freeagent.com/v2/contacts?page=5>; rel='last'");

        // Act
        List<Link> links = [.. ClientBase.ExtractLinksFromHeader(headers, RequestUri)];

        // Assert
        links.Select(Describe).ShouldBe(
        [
            "next https://api.freeagent.com/v2/contacts?page=2",
            "last https://api.freeagent.com/v2/contacts?page=5",
        ]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_DoubleQuotedAndUnquotedRel_ReadsBoth()
    {
        HttpResponseHeaders headers = Headers(
            "<https://api.freeagent.com/v2/users?page=2>; rel=\"next\", <https://api.freeagent.com/v2/users?page=1>; rel=prev");

        ClientBase.ExtractLinksFromHeader(headers, RequestUri).Select(Describe).ShouldBe(
        [
            "next https://api.freeagent.com/v2/users?page=2",
            "prev https://api.freeagent.com/v2/users?page=1",
        ]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_SeveralLinkHeaders_ReadsEveryOne()
    {
        // Arrange: the next link is in the second header, which reading only the first would miss.
        HttpResponseHeaders headers = Headers(
            "<https://api.freeagent.com/v2/users?page=1>; rel=\"prev\"",
            "<https://api.freeagent.com/v2/users?page=3>; rel=\"next\"");

        // Act
        List<Link> links = [.. ClientBase.ExtractLinksFromHeader(headers, RequestUri)];

        // Assert
        links.Select(Describe).ShouldBe(
        [
            "prev https://api.freeagent.com/v2/users?page=1",
            "next https://api.freeagent.com/v2/users?page=3",
        ]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_RelWithSeveralTypes_ReturnsALinkForEach()
    {
        HttpResponseHeaders headers = Headers("<https://api.freeagent.com/v2/users?page=2>; rel=\"next last\"");

        ClientBase.ExtractLinksFromHeader(headers, RequestUri).Select(Describe).ShouldBe(
        [
            "next https://api.freeagent.com/v2/users?page=2",
            "last https://api.freeagent.com/v2/users?page=2",
        ]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_ParametersBeforeRel_ReadsRel()
    {
        HttpResponseHeaders headers = Headers(
            "<https://api.freeagent.com/v2/users?page=2>; type=\"application/json\"; title=\"Page two\"; rel=\"next\"");

        ClientBase.ExtractLinksFromHeader(headers, RequestUri).Select(Describe)
            .ShouldBe(["next https://api.freeagent.com/v2/users?page=2"]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_RelativeLink_IsResolvedAgainstTheRequestUri()
    {
        HttpResponseHeaders headers = Headers("</v2/users?page=2>; rel=\"next\", <?page=3>; rel=\"last\"");

        ClientBase.ExtractLinksFromHeader(headers, RequestUri).Select(Describe).ShouldBe(
        [
            "next https://api.freeagent.com/v2/users?page=2",
            "last https://api.freeagent.com/v2/users?page=3",
        ]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_RelativeLinkWithoutABaseUri_IsLeftOut()
    {
        HttpResponseHeaders headers = Headers(
            "</v2/users?page=2>; rel=\"next\", <https://api.freeagent.com/v2/users?page=5>; rel=\"last\"");

        ClientBase.ExtractLinksFromHeader(headers).Select(Describe)
            .ShouldBe(["last https://api.freeagent.com/v2/users?page=5"]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_CommasInsideTheUriAndAQuotedValue_DoNotSplitTheLink()
    {
        HttpResponseHeaders headers = Headers(
            "<https://api.freeagent.com/v2/users?ids=1,2,3&page=2>; title=\"Users, page 2\"; rel=\"next\", "
            + "<https://api.freeagent.com/v2/users?ids=1,2,3&page=4>; rel=\"last\"");

        ClientBase.ExtractLinksFromHeader(headers, RequestUri).Select(Describe).ShouldBe(
        [
            "next https://api.freeagent.com/v2/users?ids=1,2,3&page=2",
            "last https://api.freeagent.com/v2/users?ids=1,2,3&page=4",
        ]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_MalformedLink_IsSkippedAndTheOthersAreRead()
    {
        HttpResponseHeaders headers = Headers(
            "not-a-link; rel=\"prev\", <https://api.freeagent.com/v2/users?page=2>; rel=\"next\", "
            + "<https://api.freeagent.com/v2/users?page=9>, <https://api.freeagent.com/v2/users?page=5>; rel=\"last\"");

        ClientBase.ExtractLinksFromHeader(headers, RequestUri).Select(Describe).ShouldBe(
        [
            "next https://api.freeagent.com/v2/users?page=2",
            "last https://api.freeagent.com/v2/users?page=5",
        ]);
    }

    [TestMethod]
    [DataRow("/v2/contacts")]
    [DataRow("https://api.freeagent.com/v2/contacts?page=1")]
    [DataRow("?page=2")]
    public void ExtractLinksFromHeader_AnchorNamesAnotherContext_IsLeftOut(string anchor)
    {
        // Arrange: on a users page, a link about the contacts list (or another users page) says nothing about
        // this page. RFC 8288 requires the whole link to be ignored when its anchor cannot be applied.
        HttpResponseHeaders headers = Headers(
            $"<?page=2>; anchor=\"{anchor}\"; rel=\"next\", <https://api.freeagent.com/v2/users?page=5>; rel=\"last\"");

        // Act
        List<Link> links = [.. ClientBase.ExtractLinksFromHeader(headers, RequestUri)];

        // Assert
        links.Select(Describe).ShouldBe(["last https://api.freeagent.com/v2/users?page=5"]);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("https://api.freeagent.com/v2/users?page=1")]
    [DataRow("?page=1")]
    [DataRow("#top")]
    public void ExtractLinksFromHeader_AnchorIsTheRequestedPage_IsRead(string anchor)
    {
        // Arrange: an empty anchor, or one that resolves to the page requested, is the default context.
        HttpResponseHeaders headers = Headers($"<?page=2>; rel=\"next\"; anchor=\"{anchor}\"");

        // Act
        List<Link> links = [.. ClientBase.ExtractLinksFromHeader(headers, RequestUri)];

        // Assert
        links.Select(Describe).ShouldBe(["next https://api.freeagent.com/v2/users?page=2"]);
    }

    [TestMethod]
    public void ExtractLinksFromHeader_AnchorWithoutABaseUri_IsLeftOut()
    {
        // Arrange: with no request URI, the context of a link with a non-empty anchor cannot be known.
        HttpResponseHeaders headers = Headers(
            "<https://api.freeagent.com/v2/contacts?page=2>; anchor=\"https://api.freeagent.com/v2/contacts\"; rel=\"next\"");

        // Act and assert
        ClientBase.ExtractLinksFromHeader(headers).ShouldBeEmpty();
    }

    [TestMethod]
    public void ExtractLinksFromHeader_NoLinkHeader_ReturnsNothing()
    {
        ClientBase.ExtractLinksFromHeader(Headers(), RequestUri).ShouldBeEmpty();
    }

    private static string Describe(Link link) => $"{link.Rel} {link.Uri.AbsoluteUri}";

    private static HttpResponseHeaders Headers(params string[] linkValues)
    {
        HttpResponseMessage response = new();
        foreach (string value in linkValues)
        {
            response.Headers.TryAddWithoutValidation("Link", value);
        }

        return response.Headers;
    }
}
