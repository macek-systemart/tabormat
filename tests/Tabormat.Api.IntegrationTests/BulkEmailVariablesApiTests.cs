using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// D-125 (W7): the variables of a bulk e-mail are filled in for every parent from his own application, and what the organizer sees in the preview is what that parent reads. The rules of the
// values are in the unit tests (BulkEmailVariablesTests, ReplyVariablesTests); here the wiring through the endpoint and the queue: one e-mail per address, siblings in one, a text without
// variables unchanged, an unknown name left as written, and a preview that sends nothing.
public class BulkEmailVariablesApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record World(ApiSession Organizer, ApiSession ParentWithTwo, ApiSession ParentWithOne, Guid CampId, Guid First, Guid Second, Guid Other);

    // One parent with two children (siblings) and another parent with one child; the required document is added after the applications were submitted, so every one of them lacks it.
    // Names and the document are ASCII, so the assertions do not depend on how the template encodes letters.
    private async Task<World> BuildAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var twoChildren = await _factory.RegisterParentAsync();
        var oneChild = await _factory.RegisterParentAsync();
        var first = await twoChildren.SubmitNewApplicationAsync(campId, "Tomas");
        var second = await twoChildren.SubmitNewApplicationAsync(campId, "Anna");
        var other = await oneChild.SubmitNewApplicationAsync(campId, "Eva");
        await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: true, name: "Posudek");
        return new World(organizer, twoChildren, oneChild, campId, first, second, other);
    }

    private static MultipartFormDataContent Form(string subject, string body, params Guid[] applications)
    {
        var content = new MultipartFormDataContent { { new StringContent(subject), "Subject" }, { new StringContent(body), "Body" } };
        foreach (var id in applications)
        {
            content.Add(new StringContent(id.ToString()), "ApplicationIds");
        }

        return content;
    }

    private async Task<List<Tabormat.Application.Models.EmailMessage>> BulkMailsToAsync(string address, int count)
    {
        // The e-mails are queued after the response (a background step), so the test waits for them like the other flows do.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var mails = _factory.EmailQueue.EmailsTo(address).Where(e => e.TemplateCode == "bulk_email").ToList();
            if (mails.Count >= count || DateTime.UtcNow > deadline)
            {
                return mails;
            }

            await Task.Delay(25);
        }
    }

    [Test]
    public async Task EveryParent_GetsHisOwnText_AndSiblingsGetOneEmailThatNamesBoth()
    {
        var world = await BuildAsync();

        var response = await world.Organizer.Client.PostAsync(
            $"/api/camps/{world.CampId}/participants/bulk-email",
            Form("Co chybi u {{childName}}", "Dobry den, {{childName}} ({{campName}}): {{missingItems}}", world.First, world.Second, world.Other));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        Assert.That((await response.Content.ReadFromJsonAsync<BulkEmailResponse>())!.RecipientCount, Is.EqualTo(2), "one e-mail per address, not per application");
        var siblings = await BulkMailsToAsync(world.ParentWithTwo.Email, 1);
        var single = await BulkMailsToAsync(world.ParentWithOne.Email, 1);
        Assert.Multiple(() =>
        {
            Assert.That(siblings, Has.Count.EqualTo(1), "two applications of one parent are one e-mail");
            Assert.That(single, Has.Count.EqualTo(1));
            Assert.That(siblings[0].Subject, Does.Contain("Tomas").And.Contain("Anna"));
            Assert.That(siblings[0].Body, Does.Contain("Tomas").And.Contain("Anna").And.Contain("Posudek"));
            Assert.That(siblings[0].Body, Does.Not.Contain("Eva"), "another parent's child is never named");
            Assert.That(single[0].Subject, Does.Contain("Eva"));
            Assert.That(single[0].Body, Does.Contain("Eva").And.Contain("Posudek"));
            Assert.That(single[0].Body, Does.Not.Contain("Tomas").And.Not.Contain("Anna"));
            Assert.That(siblings[0].Body + single[0].Body, Does.Not.Contain("{{"), "every variable is filled in");
        });
    }

    [Test]
    public async Task ATextWithoutVariables_IsTheSameForEveryone_AndAnUnknownNameStaysAsWritten()
    {
        var world = await BuildAsync();

        var response = await world.Organizer.Client.PostAsync(
            $"/api/camps/{world.CampId}/participants/bulk-email",
            Form("Informace", "Sraz v 8:00. Pozdrav {{nope}}.", world.First, world.Other));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        var a = (await BulkMailsToAsync(world.ParentWithTwo.Email, 1)).Single();
        var b = (await BulkMailsToAsync(world.ParentWithOne.Email, 1)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(a.Body, Does.Contain("Sraz v 8:00."));
            Assert.That(b.Body, Does.Contain("Sraz v 8:00."));
            Assert.That(a.Body, Does.Contain("{{nope}}"), "a name nobody fills in is left as written (the editor warned about it)");
        });
    }

    [Test]
    public async Task ThePreview_ShowsWhatThatParentWouldRead_AndSendsNothing()
    {
        var world = await BuildAsync();
        var queuedBefore = _factory.EmailQueue.Emails.Count;

        var response = await world.Organizer.Client.PostAsJsonAsync($"/api/camps/{world.CampId}/participants/bulk-email/preview", new BulkEmailPreviewRequest
        {
            ApplicationId = world.Other,
            Subject = "Co chybi u {{childName}}",
            Body = "Dobry den, {{guardianName}}: {{missingItems}} {{nope}}",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var preview = (await response.Content.ReadFromJsonAsync<BulkEmailPreviewResponse>())!;
        await Task.Delay(100);
        Assert.Multiple(() =>
        {
            Assert.That(preview.Subject, Does.StartWith("Co chybi u Eva"));
            Assert.That(preview.Body, Does.Contain("Posudek").And.Contain("{{nope}}"));
            Assert.That(preview.UnknownVariables, Is.EqualTo(new[] { "nope" }));
            Assert.That(_factory.EmailQueue.Emails.Count, Is.EqualTo(queuedBefore), "a preview queues nothing");
        });
    }

    [Test]
    public async Task ThePreview_OfAParentWithSeveralSelectedApplications_IsTheOneEmailHeGetsForAll()
    {
        var world = await BuildAsync();
        var request = new BulkEmailPreviewRequest
        {
            ApplicationId = world.First,
            ApplicationIds = [world.First, world.Second, world.Other],
            Subject = "Co chybi u {{childName}}",
            Body = "Dobry den, {{childName}}: {{missingItems}}",
        };

        var response = await world.Organizer.Client.PostAsJsonAsync($"/api/camps/{world.CampId}/participants/bulk-email/preview", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var preview = (await response.Content.ReadFromJsonAsync<BulkEmailPreviewResponse>())!;
        var aloneResponse = await world.Organizer.Client.PostAsJsonAsync($"/api/camps/{world.CampId}/participants/bulk-email/preview",
            new BulkEmailPreviewRequest { ApplicationId = world.First, Subject = request.Subject, Body = request.Body });
        var alone = (await aloneResponse.Content.ReadFromJsonAsync<BulkEmailPreviewResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(preview.ApplicationCount, Is.EqualTo(2), "the sibling is covered by the same e-mail, the other parent's child is not");
            Assert.That(preview.Subject, Does.Contain("Tomas").And.Contain("Anna"));
            Assert.That(preview.Body, Does.Contain("Tomas").And.Contain("Anna").And.Contain("Posudek"));
            Assert.That(preview.Body, Does.Not.Contain("Eva"), "another parent's child is never named");
            Assert.That(preview.ChildName, Does.Contain("Tomas").And.Contain("Anna"));
            Assert.That(alone.ApplicationCount, Is.EqualTo(1), "without the selection the preview is of the one application, as before");
            Assert.That(alone.Body, Does.Not.Contain("Anna"));
        });
    }

    [Test]
    public async Task ThePreviewOfASelection_NeverCoversAnApplicationOfAnotherEvent()
    {
        var world = await BuildAsync();
        var otherCamp = await world.Organizer.CreateOpenCampAsync();
        var foreign = await world.ParentWithOne.SubmitNewApplicationAsync(otherCamp, "Cizi");

        var response = await world.Organizer.Client.PostAsJsonAsync($"/api/camps/{world.CampId}/participants/bulk-email/preview", new BulkEmailPreviewRequest
        {
            ApplicationId = world.Other,
            ApplicationIds = [world.Other, foreign],
            Subject = "S {{childName}}",
            Body = "{{childName}}",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var preview = (await response.Content.ReadFromJsonAsync<BulkEmailPreviewResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(preview.ApplicationCount, Is.EqualTo(1), "an application of another event is no recipient of this one");
            Assert.That(preview.Body, Does.Not.Contain("Cizi"));
        });
    }

    [Test]
    public async Task ASubjectThatFillsInLong_GoesOutAsOneLineNotLongerThanTheFormAllows_AndThePreviewSaysTheSame()
    {
        var world = await BuildAsync();
        await world.Organizer.CreateRequiredDocumentAsync(world.CampId, submissionRequired: true, name: "Souhlas");
        var subject = "Chybi: " + string.Join(' ', Enumerable.Repeat("{{missingItems}}", 11));

        var response = await world.Organizer.Client.PostAsync($"/api/camps/{world.CampId}/participants/bulk-email", Form(subject, "Dobry den.", world.First));
        var preview = await world.Organizer.Client.PostAsJsonAsync($"/api/camps/{world.CampId}/participants/bulk-email/preview",
            new BulkEmailPreviewRequest { ApplicationId = world.First, Subject = subject, Body = "Dobry den." });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        var mail = (await BulkMailsToAsync(world.ParentWithTwo.Email, 1)).Single();
        var previewed = (await preview.Content.ReadFromJsonAsync<BulkEmailPreviewResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(mail.Subject, Does.Not.Contain('\n').And.Not.Contain('\r'), "a list of several lines would break the header of the e-mail");
            Assert.That(mail.Subject, Has.Length.LessThanOrEqualTo(ReplyVariables.SubjectMaxLength));
            Assert.That(mail.Subject, Does.StartWith("Chybi: - "));
            Assert.That(previewed.Subject, Is.EqualTo(mail.Subject), "what the organizer sees is what goes out");
        });
    }

    [Test]
    public async Task ThePreview_OfAnApplicationOfAnotherEvent_IsRefused()
    {
        var world = await BuildAsync();
        var otherCamp = await world.Organizer.CreateOpenCampAsync();

        var response = await world.Organizer.Client.PostAsJsonAsync($"/api/camps/{otherCamp}/participants/bulk-email/preview", new BulkEmailPreviewRequest
        {
            ApplicationId = world.First,
            Subject = "S",
            Body = "{{childName}}",
        });

        Assert.That(response.StatusCode, Is.Not.EqualTo(HttpStatusCode.OK), "the name of a child of another event is not shown");
    }

    [Test]
    public void TheNamesOfTheVariables_AreTheOnesTheEditorsOffer() =>
        Assert.That(ReplyVariables.Names, Is.EquivalentTo(new[] { "childName", "guardianName", "campName", "campTerm", "missingItems", "applicationUrl" }));
}
