using Tabormat.Api.Mcp;
using Tabormat.Application.Authorization;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// What a bulk tool tells of an item that failed (D-120, T6): a thing that does not exist and a thing of somebody else read the same, so that a model (or whoever steers it) cannot
/// probe for ids. The services answer an item with text only, so <see cref="McpBulk.Problem(string?)"/> recognizes the refusals by their wording; these tests take that wording from the
/// services' own constants and the shape of their messages, so a service that is reworded in a way the filter no longer recognizes fails here, not in a leak to a client.
/// </summary>
[TestFixture]
public class McpBulkTests
{
    [Test]
    public void TheAccessDeniedTextOfTheServices_ReadsLikeAThingThatDoesNotExist() =>
        Assert.That(McpBulk.Problem(ResourceAccess.AccessDenied), Is.EqualTo(McpToolResult.NotFoundText));

    [TestCase("Přihláška nenalezena.")]
    [TestCase("Faktura nenalezena.")]
    [TestCase("Zpráva nenalezena.")]
    [TestCase("Akce nenalezena.")]
    [TestCase("PŘIHLÁŠKA NENALEZENA.")]
    [TestCase("Nemáte oprávnění upravovat tuto přihlášku.")]
    public void ARefusalOfTheServices_ReadsLikeAThingThatDoesNotExist(string text) =>
        Assert.That(McpBulk.Problem(text), Is.EqualTo(McpToolResult.NotFoundText));

    [TestCase("Přihláška už má fakturu.")]
    [TestCase("Kapacita akce je naplněna.")]
    [TestCase("Chybí fakturační údaje pořadatele.")]
    public void AnotherProblem_IsToldAsItIs(string text) =>
        Assert.That(McpBulk.Problem(text), Is.EqualTo(text));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void NoText_StaysNoText(string? text) =>
        Assert.That(McpBulk.Problem(text), Is.EqualTo(text));

    [TestCase(403)]
    [TestCase(404)]
    public void AFailureWithAForbiddenOrMissingStatus_ReadsLikeAThingThatDoesNotExist_WhateverTheText(int status) =>
        Assert.That(McpBulk.Problem("Libovolné znění, které služba zvolí.", status), Is.EqualTo(McpToolResult.NotFoundText));

    [TestCase(400)]
    [TestCase(409)]
    [TestCase(422)]
    public void AFailureWithAnotherStatus_IsToldAsItIs(int status) =>
        Assert.That(McpBulk.Problem("Přihláška už má fakturu.", status), Is.EqualTo("Přihláška už má fakturu."));
}
