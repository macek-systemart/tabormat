using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The write tools called at the application that holds the data an AI client must never get (D-120, T4): the birth number, the insurer, the health text, the answer to a
/// sensitive question. The sweep of the write tools calls them at targets made for the call, which hold none of it, so it cannot tell a tool that echoes the data from one that
/// does not; here every tool that has an application, an invoice, a document or a message of the organizer in its answer is pointed at the one that does, and neither the answer
/// of the organizer nor the one of the parent may hold a marker. A tool that writes to such an application must also leave the data it does not name as it was.
/// </summary>
[TestFixture]
public class McpMarkedTargetsTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() =>
        _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?> { ["Mcp:WritePermitLimit"] = "5000", ["Mcp:EmailEffectsPerUserPerHour"] = "5000" });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private async Task<string> CallAsync(Actor actor, string tool, object arguments, bool expectSuccess)
    {
        var reply = await _world.CallAsync(actor, tool, arguments);
        var answer = McpReadWorld.Searchable(reply);

        McpReadToolMatrixTests.AssertNothingSensitive(tool, actor, answer);
        if (expectSuccess)
        {
            Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor}: {answer}");
            Assert.That(McpReadWorld.StructuredOf(reply), Is.Not.Null, $"{tool} as {actor}: a structured answer, so the check above had something to look at");
        }

        return answer;
    }

    [Test]
    public async Task TheOrganizersTools_AtTheMarkedApplication_AnswerWithoutAnySensitiveValue()
    {
        var campId = _world.CampId;
        var applicationId = _world.MarkedApplicationId;

        await CallAsync(Actor.OrganizerA, "bulk_update_application_status", new { campId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" }, true);
        await CallAsync(Actor.OrganizerA, "generate_invoices", new { campId, applicationIds = new[] { applicationId } }, true);
        await CallAsync(Actor.OrganizerA, "assign_inbox_message", new { emailId = _world.MarkedMailId, applicationId, campId }, true);
        await CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId = _world.MarkedMailId, body = "Dobrý den, děkujeme za zprávu." }, true);
        await CallAsync(Actor.OrganizerA, "review_application_document", new { applicationId, documentId = _world.MarkedDocumentId, status = "Rejected", reason = "Unreadable" }, true);
        await CallAsync(Actor.OrganizerA, "record_invoice_payment", new { invoiceId = _world.UploadedInvoiceId }, true);
        await CallAsync(Actor.OrganizerA, "update_application_status", new { applicationId, newStatus = "Rejected", rejectionReason = "CapacityFull" }, false);
        await CallAsync(Actor.OrganizerA, "delete_application_file", new { applicationId, fileId = _world.MarkedApplicationFileId }, false);
    }

    // The parent writes his own application, which holds the sensitive answer he gave: the answer never echoes it, and a write that does not name it leaves it as it was.
    [Test]
    public async Task TheParentsTools_AtTheMarkedApplication_AnswerWithoutAnySensitiveValue_AndLeaveWhatTheyDoNotNameAsItWas()
    {
        var applicationId = _world.MarkedApplicationId;

        await CallAsync(Actor.ParentA, "update_application_custom_fields",
            new { applicationId, values = new[] { new { customFieldId = _world.OrdinaryFieldId, value = "Nová oblíbená hra" }, new { customFieldId = _world.SensitiveFieldId, value = "Přepsáno asistentem" } } }, false);
        await CallAsync(Actor.ParentA, "update_application_child", new { applicationId, firstName = "Zdeňka" }, false);
        await CallAsync(Actor.ParentA, "update_application_guardians", new { applicationId, phone = "777123457" }, false);

        var stored = await _world.WithDbAsync(async db => new
        {
            Answer = await db.CustomFieldValues.Where(v => v.ApplicationId == applicationId && v.CustomFieldId == _world.SensitiveFieldId).Select(v => v.StringValue).SingleAsync(),
            Child = await db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == applicationId),
        });
        Assert.Multiple(() =>
        {
            Assert.That(stored.Answer, Is.EqualTo(McpReadWorld.SecretAnswerMarker), "the sensitive answer is not written by an AI client");
            Assert.That(stored.Child.HealthRestrictions, Is.EqualTo(McpReadWorld.HealthMarker), "a partial update keeps the health text");
            Assert.That(stored.Child.HealthInsuranceCompanyOther, Is.EqualTo(McpReadWorld.InsurerMarker), "a partial update keeps the insurer");
            Assert.That(stored.Child.BirthNumber, Is.Not.Null.And.Not.Empty, "a partial update keeps the birth number");
        });
    }
}
