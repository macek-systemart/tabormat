using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// Why the texts the tests give to the tools that write are <see cref="McpTestText.Unique"/> and not a GUID: the guard of the texts refuses some GUIDs (the cause of
/// the flaky <c>McpAuditTests.ACallOverTheWriteBudget…</c>), and it never refuses the texts of the helper.
/// </summary>
public class McpTestTextTests
{
    // Two GUIDs a run of the tests drew: the hex of the first holds an IBAN with a valid checksum (DE…), the second a valid birth number.
    [TestCase("budget-3-a4bede9832e34585aaacd8d6de9228c7", McpTextProblem.ForeignAccount)]
    [TestCase("budget-3-4b244b3608274890a7c40785f16f09db", McpTextProblem.BirthNumber)]
    public void AGuid_IsNoSafeTextOfATest_TheGuardRefusesSomeOfThem(string text, McpTextProblem problem) =>
        Assert.That(McpOutboundTextGuard.Check(text, McpTextAllowance.Empty), Is.EqualTo(problem));

    [Test]
    public void TheTextsOfTheHelper_AreUnique_AndTheGuardRefusesNoneOfThem()
    {
        var texts = Enumerable.Range(0, 5000).Select(i => McpTestText.Unique($"budget-{i % 5}")).ToList();

        Assert.That(texts.Distinct().Count(), Is.EqualTo(texts.Count));
        Assert.That(texts.Where(t => McpOutboundTextGuard.Check(t, McpTextAllowance.Empty) != McpTextProblem.None), Is.Empty);
    }
}
