using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The quick replies of an organizer (D-125): who may touch them, what a text may be, the order, the suggested set, and the variables of one application filled in.</summary>
[TestFixture]
public class ReplySnippetServiceTests
{
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _strangerUserId = Guid.NewGuid();
    private Organizer _organizer = null!;
    private List<OrganizerReplySnippet> _stored = null!;
    private Mock<IReplySnippetRepository> _snippets = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<IPrimaryGuardianRepository> _guardians = null!;
    private Mock<IApplicationReadinessService> _readiness = null!;
    private FakeTimeProvider _clock = null!;
    private ReplySnippetService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _organizer = TestEntities.Organizer(_ownerUserId);
        _stored = [];
        _snippets = new Mock<IReplySnippetRepository>();
        _snippets.Setup(x => x.GetByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. _stored.OrderBy(s => s.SortOrder)]);
        _snippets.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid id, CancellationToken _) => _stored.FirstOrDefault(s => s.Id == id));
        _snippets.Setup(x => x.AddAsync(It.IsAny<OrganizerReplySnippet>(), It.IsAny<CancellationToken>())).ReturnsAsync((OrganizerReplySnippet s, CancellationToken _) => { _stored.Add(s); return s; });
        _snippets.Setup(x => x.Remove(It.IsAny<OrganizerReplySnippet>())).Callback((OrganizerReplySnippet s) => _stored.Remove(s));

        var organizers = new Mock<IOrganizerRepository>();
        organizers.Setup(x => x.GetByIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);
        _applications = new Mock<IApplicationRepository>();
        _children = new Mock<IChildInfoRepository>();
        _children.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _guardians = new Mock<IPrimaryGuardianRepository>();
        _guardians.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _readiness = new Mock<IApplicationReadinessService>();
        var urls = new Mock<IEmailTemplateRenderer>();
        urls.Setup(x => x.BuildParentApplicationUrl(It.IsAny<Guid>())).Returns((Guid id) => $"https://app.test/parent/applications/{id}");
        urls.Setup(x => x.BuildParentApplicationsUrl()).Returns("https://app.test/parent/applications");
        _clock = new FakeTimeProvider(new DateTimeOffset(ApplicationFixtureDefaults.Now));
        _service = new ReplySnippetService(_snippets.Object, organizers.Object, _applications.Object, _children.Object, _guardians.Object, _readiness.Object, urls.Object, _clock);
    }

    private Task<(ReplySnippetResponse? Response, string? Error, int StatusCode)> CreateAsync(string name = "Poděkování", string body = "Děkujeme.", string? ai = null) =>
        _service.CreateAsync(_organizer.Id, _ownerUserId, false, name, body, ai);

    [Test]
    public async Task Create_AddsTheReplyAtTheEnd_Trimmed()
    {
        await CreateAsync("První", "Text");
        var (response, error, status) = await CreateAsync("  Druhá  ", "  Dobrý den.  ");

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(201));
            Assert.That(response!.Name, Is.EqualTo("Druhá"));
            Assert.That(response.Body, Is.EqualTo("Dobrý den."));
            Assert.That(response.SortOrder, Is.EqualTo(1));
            Assert.That(response.AiClientName, Is.Null);
            Assert.That(response.UpdatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
        });
        _snippets.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task Create_MarksAReplyThatAnAiApplicationWrote_AndTheEditorWarnsAboutAnUnknownVariable()
    {
        var (response, _, _) = await CreateAsync("Zpráva", "Dobrý den, {{guardianName}} {{neexistuje}}", "Claude Desktop");

        Assert.That(response!.AiClientName, Is.EqualTo("Claude Desktop"));
        Assert.That(response.UnknownVariables, Is.EqualTo(new[] { "neexistuje" }));
    }

    [TestCase("", "Text", "Název rychlé odpovědi je povinný.")]
    [TestCase("   ", "Text", "Název rychlé odpovědi je povinný.")]
    [TestCase("Název", " ", "Text rychlé odpovědi je povinný.")]
    [TestCase("Ná\u0000zev", "Text", "Název rychlé odpovědi obsahuje nepovolený znak.")]
    [TestCase("Název", "Te\u0000xt", "Text rychlé odpovědi obsahuje nepovolený znak.")]
    [TestCase("Název", "Te\u001bxt", "Text rychlé odpovědi obsahuje nepovolený znak.")]
    public async Task Create_RefusesAnEmptyOrUnreadableNameOrText(string name, string body, string expected)
    {
        var (response, error, status) = await CreateAsync(name, body);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expected));
        Assert.That(_stored, Is.Empty);
    }

    [Test]
    public async Task Create_RefusesATextAndANameThatAreTooLong_AndAcceptsTheLongestOnes()
    {
        Assert.That((await CreateAsync(new string('n', OrganizerReplySnippet.NameMaxLength + 1))).StatusCode, Is.EqualTo(400));
        Assert.That((await CreateAsync(body: new string('t', OrganizerReplySnippet.BodyMaxLength + 1))).StatusCode, Is.EqualTo(400));
        Assert.That((await CreateAsync(new string('n', OrganizerReplySnippet.NameMaxLength), new string('t', OrganizerReplySnippet.BodyMaxLength))).StatusCode, Is.EqualTo(201));
        Assert.That((await CreateAsync("Zalamování", "Řádek 1\r\n\tŘádek 2")).StatusCode, Is.EqualTo(201), "line breaks and the tab are text");
    }

    [Test]
    public async Task Create_RefusesTheReplyAfterTheLimit()
    {
        for (var i = 0; i < OrganizerReplySnippet.MaxPerOrganizer; i++)
        {
            Assert.That((await CreateAsync($"R{i}")).StatusCode, Is.EqualTo(201));
        }

        var (response, error, status) = await CreateAsync("Navíc");

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("100"));
        Assert.That(_stored, Has.Count.EqualTo(OrganizerReplySnippet.MaxPerOrganizer));
    }

    [Test]
    public async Task OnlyTheOwnerWrites_TheAdminAndAStrangerAreRefused_TheAdminReads()
    {
        var seeded = (await CreateAsync()).Response!;

        var stranger = await _service.CreateAsync(_organizer.Id, _strangerUserId, false, "N", "T", null);
        var admin = await _service.CreateAsync(_organizer.Id, Guid.NewGuid(), true, "N", "T", null);
        var strangerUpdate = await _service.UpdateAsync(_organizer.Id, seeded.Id, _strangerUserId, false, "N", null, null);
        var strangerDelete = await _service.DeleteAsync(_organizer.Id, seeded.Id, _strangerUserId, false);
        var strangerList = await _service.ListAsync(_organizer.Id, _strangerUserId, false);
        var adminList = await _service.ListAsync(_organizer.Id, Guid.NewGuid(), true);

        Assert.Multiple(() =>
        {
            Assert.That(stranger.StatusCode, Is.EqualTo(403));
            Assert.That(admin.StatusCode, Is.EqualTo(403), "the admin reads but does not write as the organizer (D-050)");
            Assert.That(strangerUpdate.StatusCode, Is.EqualTo(403));
            Assert.That(strangerDelete.StatusCode, Is.EqualTo(403));
            Assert.That(strangerList.StatusCode, Is.EqualTo(403));
            Assert.That(adminList.StatusCode, Is.EqualTo(200));
            Assert.That(_stored, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AReplyOfAnotherOrganizer_IsNotFound_WhateverTheAddress()
    {
        var foreign = new OrganizerReplySnippet { Id = Guid.NewGuid(), OrganizerId = Guid.NewGuid(), Name = "Cizí", Body = "Text" };
        _stored.Add(foreign);

        Assert.Multiple(async () =>
        {
            Assert.That((await _service.UpdateAsync(_organizer.Id, foreign.Id, _ownerUserId, false, "X", null, null)).StatusCode, Is.EqualTo(404));
            Assert.That((await _service.DeleteAsync(_organizer.Id, foreign.Id, _ownerUserId, false)).StatusCode, Is.EqualTo(404));
            Assert.That((await _service.RenderAsync(_organizer.Id, foreign.Id, null, _ownerUserId, false)).StatusCode, Is.EqualTo(404));
            Assert.That(_stored, Has.Count.EqualTo(1));
            Assert.That(foreign.Name, Is.EqualTo("Cizí"));
        });
    }

    [Test]
    public async Task Update_ChangesOnlyWhatIsGiven_AndTheMarkOfAnAiApplicationFollowsWhoSavedIt()
    {
        var seeded = (await CreateAsync("Původní", "Původní text", "Claude Desktop")).Response!;
        _clock.Advance(TimeSpan.FromHours(1));

        var onlyText = await _service.UpdateAsync(_organizer.Id, seeded.Id, _ownerUserId, false, null, "Nový text", "Claude Desktop");
        var byPerson = await _service.UpdateAsync(_organizer.Id, seeded.Id, _ownerUserId, false, "Nový název", null, null);

        Assert.Multiple(() =>
        {
            Assert.That(onlyText.Response!.Name, Is.EqualTo("Původní"));
            Assert.That(onlyText.Response.Body, Is.EqualTo("Nový text"));
            Assert.That(onlyText.Response.AiClientName, Is.EqualTo("Claude Desktop"));
            Assert.That(byPerson.Response!.Name, Is.EqualTo("Nový název"));
            Assert.That(byPerson.Response.Body, Is.EqualTo("Nový text"));
            Assert.That(byPerson.Response.AiClientName, Is.Null, "a person who saved it has read it");
            Assert.That(byPerson.Response.UpdatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now.AddHours(1)));
        });
    }

    [Test]
    public async Task Update_RefusesNothingToChange_AndABadValue()
    {
        var seeded = (await CreateAsync()).Response!;

        Assert.Multiple(async () =>
        {
            Assert.That((await _service.UpdateAsync(_organizer.Id, seeded.Id, _ownerUserId, false, null, null, null)).StatusCode, Is.EqualTo(400));
            Assert.That((await _service.UpdateAsync(_organizer.Id, seeded.Id, _ownerUserId, false, " ", null, null)).StatusCode, Is.EqualTo(400));
            Assert.That((await _service.UpdateAsync(_organizer.Id, seeded.Id, _ownerUserId, false, null, new string('t', OrganizerReplySnippet.BodyMaxLength + 1), null)).StatusCode, Is.EqualTo(400));
            Assert.That(_stored.Single().Body, Is.EqualTo("Děkujeme."));
        });
    }

    [Test]
    public async Task Delete_RemovesTheReply()
    {
        var seeded = (await CreateAsync()).Response!;

        var (deleted, _, status) = await _service.DeleteAsync(_organizer.Id, seeded.Id, _ownerUserId, false);

        Assert.That(deleted, Is.True);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(_stored, Is.Empty);
    }

    [Test]
    public async Task Reorder_NeedsAllTheRepliesOnce_AndSetsTheOrder()
    {
        var a = (await CreateAsync("A")).Response!;
        var b = (await CreateAsync("B")).Response!;
        var c = (await CreateAsync("C")).Response!;

        var bad = new[]
        {
            await _service.ReorderAsync(_organizer.Id, _ownerUserId, false, [a.Id, b.Id]),
            await _service.ReorderAsync(_organizer.Id, _ownerUserId, false, [a.Id, a.Id, b.Id]),
            await _service.ReorderAsync(_organizer.Id, _ownerUserId, false, [a.Id, b.Id, Guid.NewGuid()]),
        };
        var good = await _service.ReorderAsync(_organizer.Id, _ownerUserId, false, [c.Id, a.Id, b.Id]);

        Assert.Multiple(() =>
        {
            Assert.That(bad.Select(r => r.StatusCode), Is.All.EqualTo(400));
            Assert.That(good.StatusCode, Is.EqualTo(200));
            Assert.That(good.Response!.Items.Select(i => i.Name), Is.EqualTo(new[] { "C", "A", "B" }));
        });
    }

    [Test]
    public async Task TheList_OffersTheSuggestedRepliesTheOrganizerHasNotAdded_ByName()
    {
        var all = (await _service.ListAsync(_organizer.Id, _ownerUserId, false)).Response!;
        await CreateAsync(ReplySnippetDefaults.All[1].Name.ToUpperInvariant(), "Vlastní znění");
        var afterAdding = (await _service.ListAsync(_organizer.Id, _ownerUserId, false)).Response!;

        Assert.Multiple(() =>
        {
            Assert.That(all.Items, Is.Empty);
            Assert.That(all.Suggested.Select(s => s.Key), Is.EqualTo(ReplySnippetDefaults.All.Select(d => d.Key)));
            Assert.That(all.Suggested.Select(s => s.Key), Does.Contain(ReplySnippetDefaults.MissingItemsKey));
            Assert.That(all.MaxCount, Is.EqualTo(OrganizerReplySnippet.MaxPerOrganizer));
            Assert.That(afterAdding.Suggested, Has.Count.EqualTo(ReplySnippetDefaults.All.Count - 1), "a reply with the name of a suggestion (any case) replaces the suggestion");
            Assert.That(afterAdding.Suggested.Select(s => s.Name), Does.Not.Contain(ReplySnippetDefaults.All[1].Name));
        });
    }

    [Test]
    public void TheSuggestedReplies_UseOnlyKnownVariables_AndFitTheLimits()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ReplySnippetDefaults.All.Select(d => d.Key), Is.Unique);
            Assert.That(ReplySnippetDefaults.All.Select(d => d.Name), Is.Unique);
            foreach (var suggestion in ReplySnippetDefaults.All)
            {
                Assert.That(ReplyVariables.Unknown(suggestion.Body), Is.Empty, suggestion.Key);
                Assert.That(suggestion.Name.Length, Is.LessThanOrEqualTo(OrganizerReplySnippet.NameMaxLength), suggestion.Key);
                Assert.That(suggestion.Body.Length, Is.LessThanOrEqualTo(OrganizerReplySnippet.BodyMaxLength), suggestion.Key);
            }

            Assert.That(ReplySnippetDefaults.All.Single(d => d.Key == ReplySnippetDefaults.MissingItemsKey).Body, Does.Contain("{{missingItems}}"));
            Assert.That(ReplyVariables.Unknown(ReplySnippetDefaults.MissingItemsSubject), Is.Empty);
        });
    }

    private CampApplication ApplicationOf(Guid organizerId)
    {
        var camp = TestEntities.Camp(Guid.NewGuid(), organizerId == _organizer.Id ? _organizer : TestEntities.Organizer(Guid.NewGuid(), organizerId), name: "Letní tábor");
        camp.OrganizerId = organizerId;
        var application = TestEntities.Application(Guid.NewGuid(), camp, Guid.NewGuid(), ApplicationStatus.Approved, ApplicationFixtureDefaults.Now.AddDays(-2), withParent: true);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);
        return application;
    }

    [Test]
    public async Task Render_WithoutAnApplication_ReturnsTheTextAsItIs_AndNamesTheUnknownVariables()
    {
        var seeded = (await CreateAsync("Zpráva", "Dobrý den, {{guardianName}} {{neexistuje}}")).Response!;

        var (response, _, status) = await _service.RenderAsync(_organizer.Id, seeded.Id, null, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Text, Is.EqualTo("Dobrý den, {{guardianName}} {{neexistuje}}"));
        Assert.That(response.UnknownVariables, Is.EqualTo(new[] { "neexistuje" }));
    }

    [Test]
    public async Task Render_FillsInTheVariablesOfTheApplication_AndLeavesWhatItDoesNotKnow()
    {
        var seeded = (await CreateAsync("Zpráva", "{{childName}} / {{guardianName}} / {{campName}} / {{applicationUrl}} / {{missingItems}} / {{neexistuje}}")).Response!;
        var application = ApplicationOf(_organizer.Id);
        _children.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Eliška", LastName = "Testová" }]);
        _readiness.Setup(x => x.GetItemsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), ReadinessAudience.Parent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, IReadOnlyList<ReadinessItemResponse>>
            {
                [application.Id] = [new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = "Chybí posudek" }],
            });

        var (response, error, status) = await _service.RenderAsync(_organizer.Id, seeded.Id, application.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Text, Is.EqualTo($"Eliška Testová / {{{{guardianName}}}} / Letní tábor / https://app.test/parent/applications/{application.Id} / - Chybí posudek / {{{{neexistuje}}}}"),
                "no guardian is filled in yet: the variable stays for the person to see instead of a hole in the greeting");
        });
    }

    [Test]
    public async Task Render_ReadsTheItemsOfTheReadiness_OnlyForAReplyThatAsksForThem()
    {
        var seeded = (await CreateAsync("Zpráva", "Dobrý den, {{campName}}")).Response!;
        var application = ApplicationOf(_organizer.Id);

        await _service.RenderAsync(_organizer.Id, seeded.Id, application.Id, _ownerUserId, false);

        _readiness.Verify(x => x.GetItemsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<ReadinessAudience>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Render_RefusesAnApplicationOfAnotherOrganizer_AndOneThatDoesNotExist()
    {
        var seeded = (await CreateAsync()).Response!;
        var foreign = ApplicationOf(Guid.NewGuid());

        var ofAnother = await _service.RenderAsync(_organizer.Id, seeded.Id, foreign.Id, _ownerUserId, false);
        var unknown = await _service.RenderAsync(_organizer.Id, seeded.Id, Guid.NewGuid(), _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(ofAnother.Response, Is.Null);
            Assert.That(ofAnother.StatusCode, Is.EqualTo(404));
            Assert.That(unknown.StatusCode, Is.EqualTo(404));
        });
    }
}
