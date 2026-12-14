using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Api.Mcp.Proposals.Kinds;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>The proposals of AI assistants (D-123): the delta, the fingerprint of what it replaces, the atomic use and the refusals that leave a proposal waiting.</summary>
[TestFixture]
public class McpProposalServiceTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _targetId = Guid.NewGuid();

    private FakeKind _kind = null!;
    private Mock<IMcpProposalRepository> _repository = null!;
    private Mock<IMcpProposalNotificationService> _notifier = null!;
    private McpProposalService _service = null!;
    private McpProposal? _saved;

    /// <summary>A kind with a target that holds two fields; <see cref="Applied"/> is what the service wrote.</summary>
    private sealed class FakeKind : IMcpProposalKind
    {
        public JsonObject State { get; set; } = new()
        {
            ["description"] = "Starý popis", ["capacity"] = 30, ["note"] = "Stará poznámka", ["noteIsHtml"] = false, ["options"] = new JsonArray("Ano", "Ne"),
        };

        public JsonObject? Applied { get; private set; }

        public string? ApplyError { get; set; }

        public string? ApplyRefusal { get; set; }

        public bool AutoApplicable { get; set; } = true;

        public bool ApplyThrows { get; set; }

        public string Kind => "fake";

        public string Title => "Zkušební druh";

        public string? TargetType => "Camp";

        public IReadOnlyList<McpProposalField> Fields { get; } =
        [
            new("description", "Popis", IsHtml: true),
            new("capacity", "Kapacita"),
            new("note", "Poznámka", IsHtml: true, HtmlModeField: "noteIsHtml"),
            new("noteIsHtml", "Poznámka je HTML"),
            new("options", "Možnosti výběru", IsText: true),
        ];

        public bool Creates => false;

        public Task<(McpProposalState?, string?, int)> LoadAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken) =>
            Task.FromResult<(McpProposalState?, string?, int)>(targetId is null ? (null, "Akce nenalezena.", 404) : (new McpProposalState((JsonObject)State.DeepClone(), "Tábor"), null, 200));

        public string? Validate(JsonObject merged) => merged["capacity"]?.GetValue<int>() < 1 ? "Neplatný vstup: kapacita." : null;

        public Task<(Guid?, string?, int)> ApplyAsync(Guid? targetId, JsonObject merged, Caller caller, CancellationToken cancellationToken)
        {
            if (ApplyThrows)
            {
                throw new InvalidOperationException("The service failed.");
            }

            if (ApplyError is null)
            {
                Applied = merged;
            }

            return Task.FromResult<(Guid?, string?, int)>((null, ApplyError, ApplyError is null ? 200 : 400));
        }

        public string? LinkOf(Guid? targetId, Guid? createdId) => "/organizer/camps/x/edit";
    }

    [SetUp]
    public void Setup()
    {
        _kind = new FakeKind();
        _saved = null;
        _repository = new Mock<IMcpProposalRepository>();
        _repository.Setup(r => r.AddAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()))
            .Callback<McpProposal, CancellationToken>((p, _) => _saved = p).Returns(Task.CompletedTask);
        _repository.Setup(r => r.GetOwnAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, Guid user, CancellationToken _) => _saved is { } p && p.Id == id && p.UserId == user ? p : null);
        _repository.Setup(r => r.TryClaimAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _notifier = new Mock<IMcpProposalNotificationService>();

        _service = ServiceOf(_kind);
    }

    private McpProposalService ServiceOf(IMcpProposalKind kind)
    {
        var allowances = new McpTextAllowanceProvider(
            Mock.Of<IOrganizerRepository>(), Mock.Of<IOrganizerBillingRepository>(), Mock.Of<IUserRepository>(), Mock.Of<IOrganizerMailSettingsRepository>(),
            Options.Create(new FrontendSettings { BaseUrl = "https://app.tabormat.cz" }), Options.Create(new PublicUrlsSettings()), Options.Create(new McpSettings()));
        return new McpProposalService([kind], _repository.Object, _notifier.Object, new McpProposalTextChecker(), allowances,
            new FakeTimeProvider(), NullLogger<McpProposalService>.Instance);
    }

    private McpCaller Caller() => new(_userId, UserRole.Organizer, Guid.NewGuid());

    private async Task<(McpProposal? Proposal, string? Error, int StatusCode)> ProposeAsync(JsonObject delta, Guid? target = null)
    {
        var (outcome, error, status) = await _service.ProposeAsync(Caller(), "Claude", "fake", target ?? _targetId, delta);
        return (outcome?.Proposal, error, status);
    }

    /// <summary>A proposal saved with the automatic use of proposals on (the choice of the owner of the instance).</summary>
    private async Task<ProposeOutcome> AutoProposeAsync(JsonObject delta)
    {
        var (outcome, error, _) = await _service.ProposeAsync(Caller(), "Claude", "fake", _targetId, delta, autoApply: true);
        Assert.That(error, Is.Null);
        return outcome!;
    }

    private void VerifyClaimedAutomatically(Times times) =>
        _repository.Verify(r => r.TryClaimAsync(It.IsAny<Guid>(), _userId, It.IsAny<DateTime>(), true, It.IsAny<CancellationToken>()), times);

    [Test]
    public async Task AutoApply_AProposalOfTextsWithoutWarnings_IsUsedAtOnce_AndNobodyIsNotified()
    {
        var outcome = await AutoProposeAsync(new JsonObject { ["options"] = new JsonArray("Malá", "Velká"), ["description"] = "<p>Nový popis</p>" });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.True);
            Assert.That(outcome.Link, Is.EqualTo("/organizer/camps/x/edit"));
            Assert.That(outcome.PendingReasons, Is.Empty);
            Assert.That(_kind.Applied!["description"]!.GetValue<string>(), Is.EqualTo("<p>Nový popis</p>"), "made by the service as the user would make it");
            Assert.That(_kind.Applied["capacity"]!.GetValue<int>(), Is.EqualTo(30), "what the proposal does not set stays");
        });
        VerifyClaimedAutomatically(Times.Once());
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Never, "there is nothing to decide");
    }

    [Test]
    public async Task AutoApply_Off_LeavesEveryProposalWaiting()
    {
        var (outcome, _, _) = await _service.ProposeAsync(Caller(), "Claude", "fake", _targetId, new JsonObject { ["capacity"] = 40 });

        Assert.Multiple(() =>
        {
            Assert.That(outcome!.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Is.Empty, "nothing to explain: the automatic use is off");
            Assert.That(_kind.Applied, Is.Null);
        });
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task AutoApply_AKindAPersonDecides_Waits()
    {
        _kind.AutoApplicable = false;

        var outcome = await AutoProposeAsync(new JsonObject { ["capacity"] = 40 });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Is.EqualTo(new[] { McpProposalService.ManualKind }));
            Assert.That(_kind.Applied, Is.Null);
        });
        VerifyClaimedAutomatically(Times.Never());
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Money, invoices and the draft of a message are always decided by a person (A8 of the plan of phase 6), and so are a new event (it always carries a price and dates), the issue date of a
    /// document (it decides the validity, and the AI never sees the file), the profile of the organization (its web and contact e-mail are what the guard of the texts allows, its name the
    /// name of the instance) and what the application asks parents: its questions with their options and its required documents (the AI could turn an ordinary question into one about
    /// health and read the answers, or ask for a medical report).
    /// </summary>
    [Test]
    public void AutoApply_MoneyInvoicesDraftsANewEventTheDateOfADocumentTheProfileAndWhatTheApplicationAsks_AreNeverUsedAutomatically()
    {
        var kinds = AllKinds();

        Assert.Multiple(() =>
        {
            Assert.That(kinds.Where(kind => !kind.AutoApplicable).Select(kind => kind.Kind), Is.EquivalentTo(new[]
            {
                InvoicePaymentProposalKind.Code, InvoiceGenerationProposalKind.Code, CampInvoiceNumberingProposalKind.Code, OrganizerInvoiceNumberingProposalKind.Code,
                BulkEmailProposalKind.Code, CampCreateProposalKind.Code, DocumentIssuedOnProposalKind.Code, OrganizerProfileProposalKind.Code,
                CustomFieldUpdateProposalKind.Code, CustomFieldCreateProposalKind.Code, RequiredDocumentUpdateProposalKind.Code, RequiredDocumentCreateProposalKind.Code,
            }));
            Assert.That(kinds.Where(kind => kind.ApplyRefusal is not null).Select(kind => kind.AutoApplicable), Has.All.False, "what the click of the list does not make, the automatic use does not make either");
        });
    }

    /// <summary>
    /// Exception 6 lifts the rule of the texts only (D-121 keeps numbers and dates with a person): of the kinds that may be used automatically, these fields and no other are set without a
    /// person. A field added to a kind is not among them until it is marked as text, and marking one changes this list. The texts of the questions and the required documents of the
    /// application are not among them since their kinds wait for a person (the test above).
    /// </summary>
    [Test]
    public void AutoApply_SetsOnlyTheTextsOfAKind()
    {
        var automatic = AllKinds().Where(kind => kind.AutoApplicable)
            .SelectMany(kind => kind.Fields.Where(field => !field.IsSelector && field.IsAutoApplicable).Select(field => $"{kind.Kind}.{field.Name}"));

        Assert.That(automatic, Is.EquivalentTo(new[]
        {
            "camp_parent_info.html",
            "camp_update.name", "camp_update.description", "camp_update.location", "camp_update.websiteUrl",
            "transport_option_update.name", "transport_option_update.place",
            "transport_option_create.name", "transport_option_create.place",
            "camp_email_template.subject", "camp_email_template.body",
            "organizer_email_signature.html",
        }));
    }

    /// <summary>Every kind of the API, built with no services (the fields and the switches of a kind need none).</summary>
    private static List<IMcpProposalKind> AllKinds() =>
        typeof(McpProposalService).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IMcpProposalKind).IsAssignableFrom(type))
            .Select(type =>
            {
                var constructor = type.GetConstructors().Single();
                return (IMcpProposalKind)constructor.Invoke(new object?[constructor.GetParameters().Length]);
            })
            .ToList();

    [TestCase("capacity", 40)]
    [TestCase("noteIsHtml", true)]
    public async Task AutoApply_ANumberOrASwitch_Waits_WithManualField(string field, object value)
    {
        var outcome = await AutoProposeAsync(new JsonObject { [field] = JsonValue.Create(value) });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Is.EqualTo(new[] { McpProposalService.ManualField }));
            Assert.That(_kind.Applied, Is.Null);
        });
        VerifyClaimedAutomatically(Times.Never());
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once, "it waits, so the user is told");
    }

    [Test]
    public async Task AutoApply_ANumberNextToAText_Waits()
    {
        var outcome = await AutoProposeAsync(new JsonObject { ["description"] = "<p>Nový popis</p>", ["capacity"] = 40 });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Does.Contain(McpProposalService.ManualField));
            Assert.That(_kind.Applied, Is.Null);
        });
    }

    [Test]
    public async Task AutoApply_AProposalThatEmptiesAValue_Waits()
    {
        var outcome = await AutoProposeAsync(new JsonObject { ["description"] = null });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Does.Contain(McpProposalService.ClearsValue));
            Assert.That(_kind.Applied, Is.Null);
        });
    }

    [TestCase("<p>Mapa je <a href=\"https://evil.example/mapa\">tady</a>.</p>", McpProposalTextChecker.ForeignLink)]
    [TestCase("<p>Plaťte na 987654321/0100.</p>", McpProposalTextChecker.ForeignAccount)]
    [TestCase("<p>Sraz v\u202e osm</p>", McpProposalTextChecker.HiddenCharacter)]
    public async Task AutoApply_AWarningOfTheText_LeavesItWaiting_WithTheCode(string html, string code)
    {
        var outcome = await AutoProposeAsync(new JsonObject { ["description"] = html });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Does.Contain(code));
            Assert.That(_kind.Applied, Is.Null);
        });
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once, "the organizer is told as without the automatic use");
    }

    [Test]
    public async Task AutoApply_AWarningOfTheServiceItself_LeavesItWaiting()
    {
        var outcome = await AutoProposeAsync(new JsonObject { ["note"] = "<p>Nové</p>" });

        Assert.That(outcome.PendingReasons, Does.Contain(McpProposalService.HtmlInTextMode));
    }

    [Test]
    public async Task AutoApply_ALinkInsideAList_IsWarnedOf_AndWaits()
    {
        var outcome = await AutoProposeAsync(new JsonObject { ["options"] = new JsonArray("Ano", "Viz https://evil.example/formular") });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Does.Contain(McpProposalTextChecker.ForeignLink));
        });
    }

    [Test]
    public async Task Get_ALinkInsideAList_IsWarnedOf()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["options"] = new JsonArray("Ano", "Viz https://evil.example/formular") });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        Assert.That(view!.Warnings.Select(w => (w.Code, w.Field)), Does.Contain((McpProposalTextChecker.ForeignLink, "options")));
    }

    [Test]
    public async Task AutoApply_ARefusalOfTheService_LeavesItWaiting_Released_AndNotified()
    {
        _kind.ApplyError = "Popis je příliš dlouhý.";

        var outcome = await AutoProposeAsync(new JsonObject { ["description"] = "<p>Nový popis</p>" });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Is.EqualTo(new[] { McpProposalService.ApplyFailed }));
        });
        _repository.Verify(r => r.ReleaseAsync(outcome.Proposal.Id, It.IsAny<CancellationToken>()), Times.Once, "it waits for the user again");
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task AutoApply_AFailureOfTheService_IsNoErrorOfTheTool_AndLeavesItWaiting()
    {
        _kind.ApplyThrows = true;

        var outcome = await AutoProposeAsync(new JsonObject { ["description"] = "<p>Nový popis</p>" });

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Applied, Is.False);
            Assert.That(outcome.PendingReasons, Is.EqualTo(new[] { McpProposalService.ApplyFailed }));
        });
        _repository.Verify(r => r.ReleaseAsync(outcome.Proposal.Id, It.IsAny<CancellationToken>()), Times.Once);
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Propose_SavesOnlyTheDelta_AndChangesNothing()
    {
        var (proposal, error, status) = await ProposeAsync(new JsonObject { ["description"] = "<p>Nový popis</p>" });

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(proposal!.Status, Is.EqualTo(McpProposalStatus.Pending));
        Assert.That(JsonNode.Parse(proposal.Payload)!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "description" }), "only what the assistant set");
        Assert.That(_kind.Applied, Is.Null, "nothing was changed");
        Assert.That(_kind.State["description"]!.GetValue<string>(), Is.EqualTo("Starý popis"));
        _notifier.Verify(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Propose_ANameOfAnotherCase_IsTheFieldOfTheKind()
    {
        var (proposal, error, _) = await ProposeAsync(new JsonObject { ["Description"] = "x" });

        Assert.That(error, Is.Null);
        Assert.That(proposal!.Payload, Does.Contain("\"description\""));
    }

    [Test]
    public async Task Propose_AFieldTheKindDoesNotHave_IsRefused()
    {
        var (proposal, error, status) = await ProposeAsync(new JsonObject { ["price"] = 1 });

        Assert.That(proposal, Is.Null);
        Assert.That(error, Does.Contain("price"));
        Assert.That(status, Is.EqualTo(400));
        Assert.That(_saved, Is.Null);
    }

    [Test]
    public async Task Propose_ADeltaOfNothing_IsRefused()
    {
        var (_, error, status) = await ProposeAsync([]);

        Assert.That(error, Is.EqualTo(McpProposalService.EmptyText));
        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task Propose_AValueTheValidationOfTheRequestRefuses_IsRefusedAtOnce()
    {
        var (proposal, error, status) = await ProposeAsync(new JsonObject { ["capacity"] = 0 });

        Assert.That(proposal, Is.Null);
        Assert.That(error, Does.Contain("kapacita"));
        Assert.That(status, Is.EqualTo(400));
    }

    // B-443: the draft of a question states its options as labels, and the request of the REST call it becomes has the limits of an option (1 to 200 characters) that
    // the draft lacks: an empty option was saved, a long one failed in the database only after "Použít". The request is validated with the draft when the proposal is made.
    [Test]
    public async Task Propose_ANewQuestionWithAnOptionTheRestCallRefuses_IsRefusedAtOnce_AndNothingIsSaved()
    {
        var service = ServiceOf(new CustomFieldCreateProposalKind(null!, OwnershipOfTheTarget()));

        var (proposal, error, status) = await service.ProposeAsync(Caller(), "Claude", CustomFieldCreateProposalKind.Code, _targetId,
            new JsonObject { ["fieldType"] = "Select", ["label"] = "Velikost trička", ["options"] = new JsonArray("S", "") });

        Assert.Multiple(() =>
        {
            Assert.That(proposal, Is.Null);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Does.Contain("Možnost výběru"));
            Assert.That(_saved, Is.Null);
        });
    }

    [Test]
    public async Task Propose_ANewQuestionTheRestCallTakes_IsSaved()
    {
        var service = ServiceOf(new CustomFieldCreateProposalKind(null!, OwnershipOfTheTarget()));

        var (proposal, error, status) = await service.ProposeAsync(Caller(), "Claude", CustomFieldCreateProposalKind.Code, _targetId,
            new JsonObject { ["fieldType"] = "Select", ["label"] = "Velikost trička", ["options"] = new JsonArray("S", "M") });

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(proposal, Is.Not.Null);
    }

    // B-443 through a real kind, not the fake: the options of a new question are no text field (no IsText), and a link among them is still warned of.
    [Test]
    public async Task Get_ALinkAmongTheOptionsOfANewQuestion_IsWarnedOf()
    {
        var service = ServiceOf(new CustomFieldCreateProposalKind(null!, OwnershipOfTheTarget()));
        var (outcome, _, _) = await service.ProposeAsync(Caller(), "Claude", CustomFieldCreateProposalKind.Code, _targetId,
            new JsonObject { ["fieldType"] = "Select", ["label"] = "Velikost trička", ["options"] = new JsonArray("S", "Tabulka na https://evil.example/tricka") });

        var (view, _, _) = await service.GetAsync(outcome!.Proposal.Id, _userId, false);

        Assert.That(view!.Warnings.Select(w => (w.Code, w.Field)), Does.Contain((McpProposalTextChecker.ForeignLink, "options")));
    }

    [TestCase("{\"fieldType\":\"Select\",\"label\":\"Velikost\",\"options\":[\"S\",\"\"]}", "Možnost výběru")]
    [TestCase("{\"label\":\"Velikost\",\"options\":[\"S\",\"M\"]}", CustomFieldRequests.MissingTypeText)]
    [TestCase("{\"fieldType\":\"Select\",\"label\":\"Velikost\",\"options\":[\"S\",\"M\"]}", null)]
    public void TheNewQuestionKind_ValidatesTheRequestOfTheRestCall(string merged, string? expectedError)
    {
        var error = new CustomFieldCreateProposalKind(null!, null!).Validate(JsonNode.Parse(merged)!.AsObject());

        Assert.That(error, expectedError is null ? Is.Null : Does.Contain(expectedError));
    }

    [Test]
    public void TheNewQuestionKind_RefusesAnOptionLongerThanTheRestCallTakes()
    {
        var kind = new CustomFieldCreateProposalKind(null!, null!);
        var tooLong = new JsonObject { ["fieldType"] = "Select", ["label"] = "Velikost", ["options"] = new JsonArray("S", new string('x', 201)) };
        var longest = new JsonObject { ["fieldType"] = "Select", ["label"] = "Velikost", ["options"] = new JsonArray("S", new string('x', 200)) };

        Assert.Multiple(() =>
        {
            Assert.That(kind.Validate(tooLong), Does.Contain("1 až 200 znaků"));
            Assert.That(kind.Validate(longest), Is.Null);
        });
    }

    [Test]
    public void TheQuestionUpdateKind_RefusesAnEmptyOrTooLongOption()
    {
        var kind = new CustomFieldUpdateProposalKind(null!, null!);
        var fieldId = Guid.NewGuid().ToString();
        var withEmpty = new JsonObject { ["fieldId"] = fieldId, ["label"] = "Velikost", ["options"] = new JsonArray("S", "") };
        var withLong = new JsonObject { ["fieldId"] = fieldId, ["label"] = "Velikost", ["options"] = new JsonArray(new string('x', 201)) };
        var fine = new JsonObject { ["fieldId"] = fieldId, ["label"] = "Velikost", ["options"] = new JsonArray("S", "M") };

        Assert.Multiple(() =>
        {
            Assert.That(kind.Validate(withEmpty), Does.Contain("Možnost výběru"));
            Assert.That(kind.Validate(withLong), Does.Contain("1 až 200 znaků"));
            Assert.That(kind.Validate(fine), Is.Null);
        });
    }

    /// <summary>The event <see cref="_targetId"/> belongs to the organizer of the caller.</summary>
    private McpProposalOwnership OwnershipOfTheTarget()
    {
        var organizerId = Guid.NewGuid();
        var camps = new Mock<ICampService>();
        camps.Setup(c => c.GetCampDetailAsync(_targetId, _userId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new CampDetailResponse { Id = _targetId, OrganizerId = organizerId, Name = "Tábor" }, (string?)null, 200));
        var organizers = new Mock<IOrganizerRepository>();
        organizers.Setup(o => o.GetByUserIdAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(new Organizer { Id = organizerId, UserId = _userId });
        return new McpProposalOwnership(camps.Object, organizers.Object, Mock.Of<IOrganizerService>(), Mock.Of<IInvoiceQueryService>());
    }

    [Test]
    public async Task Propose_ATargetTheCallerCannotRead_IsTheAnswerOfTheKind()
    {
        var (_, error, status) = await _service.ProposeAsync(Caller(), "Claude", "fake", null, new JsonObject { ["capacity"] = 5 });

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
    }

    [Test]
    public async Task Propose_TooManyWaiting_IsRefused()
    {
        _repository.Setup(r => r.CountPendingAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(McpProposal.MaxPendingPerUser);

        var (_, error, status) = await ProposeAsync(new JsonObject { ["capacity"] = 5 });

        Assert.That(error, Is.EqualTo(McpProposalService.TooManyText));
        Assert.That(status, Is.EqualTo(429));
        Assert.That(_saved, Is.Null);
    }

    [Test]
    public async Task Propose_AnUnknownKind_IsRefused()
    {
        var (_, _, status) = await _service.ProposeAsync(Caller(), "Claude", "nothing", _targetId, new JsonObject { ["capacity"] = 5 });

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task Propose_AFailedNotification_DoesNotFailTheCall()
    {
        _notifier.Setup(n => n.NotifyAsync(It.IsAny<McpProposal>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("smtp"));

        var (proposal, error, _) = await ProposeAsync(new JsonObject { ["capacity"] = 5 });

        Assert.That(error, Is.Null);
        Assert.That(proposal, Is.Not.Null);
    }

    [Test]
    public async Task Apply_LaysTheDeltaOverTheStateOfTheTimeOfTheClick()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        // The capacity changed between the proposal and the click: a proposal made before a concurrent edit does not wipe it (it replaces only what it set).
        _kind.State["capacity"] = 99;
        _kind.State["description"] = "Starý popis";

        var (response, error, status) = await _service.ApplyAsync(proposal!.Id, _userId, false, false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Link, Is.EqualTo("/organizer/camps/x/edit"));
        Assert.That(_kind.Applied!["description"]!.GetValue<string>(), Is.EqualTo("Nový popis"));
        Assert.That(_kind.Applied["capacity"]!.GetValue<int>(), Is.EqualTo(99), "the concurrent edit stayed");
    }

    [Test]
    public async Task Apply_WhenTheFieldChangedSinceTheProposal_NeedsAConfirmation()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        _kind.State["description"] = "Popis, který mezitím napsal člověk";

        var refused = await _service.ApplyAsync(proposal!.Id, _userId, false, false);
        Assert.That(refused.StatusCode, Is.EqualTo(409));
        Assert.That(refused.Error, Is.EqualTo(McpProposalService.ChangedText));
        Assert.That(_kind.Applied, Is.Null, "refused: nothing changed");

        var confirmed = await _service.ApplyAsync(proposal.Id, _userId, false, confirmChanged: true);
        Assert.That(confirmed.StatusCode, Is.EqualTo(200));
        Assert.That(_kind.Applied!["description"]!.GetValue<string>(), Is.EqualTo("Nový popis"));
    }

    [Test]
    public async Task Apply_AChangeOfAFieldTheProposalDoesNotSet_IsNoChangeSinceTheProposal()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        _kind.State["capacity"] = 99;

        var (_, error, status) = await _service.ApplyAsync(proposal!.Id, _userId, false, false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
    }

    [Test]
    public async Task Apply_TheLoserOfTwoClicks_ChangesNothing()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        _repository.Setup(r => r.TryClaimAsync(proposal!.Id, _userId, It.IsAny<DateTime>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (_, error, status) = await _service.ApplyAsync(proposal!.Id, _userId, false, false);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(McpProposalService.DecidedText));
        Assert.That(_kind.Applied, Is.Null);
    }

    [Test]
    public async Task Apply_AChangeTheServiceRefuses_GivesTheProposalBack()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        _kind.ApplyError = "Akci nelze upravit.";

        var (_, error, status) = await _service.ApplyAsync(proposal!.Id, _userId, false, false);

        Assert.That(error, Is.EqualTo("Akci nelze upravit."));
        Assert.That(status, Is.EqualTo(400));
        _repository.Verify(r => r.ReleaseAsync(proposal.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Apply_AKindThatRefusesTheClick_IsRefusedBeforeAnythingIsReadOrTaken()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        _kind.ApplyRefusal = "Tento návrh se nepoužívá tlačítkem.";

        var (_, error, status) = await _service.ApplyAsync(proposal!.Id, _userId, false, true);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo("Tento návrh se nepoužívá tlačítkem."));
        Assert.That(_kind.Applied, Is.Null);
        _repository.Verify(r => r.TryClaimAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never, "a refused click never takes the proposal, so a person's send is not raced by it");
        _repository.Verify(r => r.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void TheRealBulkEmailKind_SaysItRefusesTheClick_ThroughTheInterfaceTheServiceAsks()
    {
        // The service holds its kinds as IMcpProposalKind, so a member that is only declared on the class (not an override of the one of the interface) is never seen.
        IMcpProposalKind kind = new BulkEmailProposalKind(null!, null!);

        Assert.That(kind.ApplyRefusal, Is.EqualTo(BulkEmailProposalKind.NotSentHereText));
    }

    [Test]
    public async Task Apply_TheRealBulkEmailKind_IsRefusedBeforeAnythingIsReadOrTaken()
    {
        // The kind has no services behind it: a read of the target would fail, so a pass of this test means the refusal came first.
        var row = new McpProposal
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Kind = BulkEmailProposalKind.Code,
            TargetType = "Camp",
            TargetId = _targetId,
            Payload = "{}",
            TargetFingerprint = "x",
            Status = McpProposalStatus.Pending,
            CreatedAt = DateTime.UtcNow,
        };
        _repository.Setup(r => r.GetOwnAsync(row.Id, _userId, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        var service = ServiceOf(new BulkEmailProposalKind(null!, null!));

        var (_, error, status) = await service.ApplyAsync(row.Id, _userId, false, true);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(BulkEmailProposalKind.NotSentHereText));
        _repository.Verify(r => r.TryClaimAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Apply_AProposalOfAnotherUser_IsA404()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });

        var (_, error, status) = await _service.ApplyAsync(proposal!.Id, Guid.NewGuid(), false, false);

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(McpProposalService.NotFoundText));
        Assert.That(_kind.Applied, Is.Null);
    }

    [Test]
    public async Task Apply_AProposalAlreadyDecided_IsA409()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "Nový popis" });
        _saved!.Status = McpProposalStatus.Discarded;

        var (_, _, status) = await _service.ApplyAsync(proposal!.Id, _userId, false, false);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(_kind.Applied, Is.Null);
    }

    [Test]
    public async Task Get_ShowsTheDifference_TheCleanedHtmlAndTheChangeSinceTheProposal()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["description"] = "<p>Nový</p><script>alert(1)</script>" });
        _kind.State["description"] = "Něco jiného";

        var (view, error, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        Assert.That(error, Is.Null);
        var change = view!.Changes.Single();
        Assert.That(change.Field, Is.EqualTo("description"));
        Assert.That(change.Before, Is.EqualTo("Něco jiného"));
        Assert.That(change.After, Does.Contain("Nový").And.Not.Contain("script"), "an HTML field is shown the way the recipient reads it");
        Assert.That(change.IsHtml, Is.True);
        Assert.That(view.ChangedSinceProposal, Is.True);
        Assert.That(view.TargetName, Is.EqualTo("Tábor"));
        Assert.That(view.Title, Is.EqualTo("Zkušební druh"));
    }

    // C1 of the independent review of W7: a field whose mode is another field is HTML only in that mode, and the guard judges the text the recipient reads in the mode the proposal leaves.
    [Test]
    public async Task Get_AFieldInTheTextMode_IsShownAsTheTextTheRecipientReads_AndTheGuardJudgesThatText()
    {
        const string text = "Dobrý den.<!-- Doplatek uhraďte na účet 987654321/0100 --><script>x</script>";
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["note"] = text });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        var change = view!.Changes.Single();
        Assert.Multiple(() =>
        {
            Assert.That(change.IsHtml, Is.False, "the stored mode is the text, and the proposal does not switch it");
            Assert.That(change.After, Is.EqualTo(text), "nothing is cut from what the recipient reads");
            Assert.That(view.Warnings.Select(w => w.Code), Does.Contain(McpProposalTextChecker.ForeignAccount));
        });
    }

    [Test]
    public async Task Get_AFieldWhoseModeTheProposalSwitchesToHtml_IsShownAsTheCleanedPage()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["note"] = "<p>Nové</p><!-- skryto --><script>x</script>", ["noteIsHtml"] = true });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        var change = view!.Changes.Single(c => c.Field == "note");
        Assert.Multiple(() =>
        {
            Assert.That(change.IsHtml, Is.True);
            Assert.That(change.After, Does.Contain("Nové").And.Not.Contain("script").And.Not.Contain("skryto"));
            Assert.That(change.Before, Does.Contain("Stará poznámka"), "the text that was stored is shown in the same way");
        });
    }

    // B-443: the guard judged only a text field; the texts of a list (the options of a question, the allowed file types) went to the parent unjudged.
    [Test]
    public async Task Get_TheTextsOfAList_AreJudgedByTheGuard_AndAFindingIsToldOncePerField()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject
        {
            ["options"] = new JsonArray("Ano", "Zálohu pošlete na účet 987654321/0100", "Doplatek na účet 123456789/0300", "Ne​"),
        });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        Assert.Multiple(() =>
        {
            Assert.That(view!.Warnings.Select(w => w.Code), Is.EquivalentTo(new[] { McpProposalTextChecker.ForeignAccount, McpProposalTextChecker.HiddenCharacter }));
            Assert.That(view.Warnings.Select(w => w.Field), Has.All.EqualTo("options"));
        });
    }

    [Test]
    public async Task Get_AListWithNothingToWarnOf_HasNoWarning()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["options"] = new JsonArray("Ano", "Ne", "Nevím") });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        Assert.That(view!.Warnings, Is.Empty);
    }

    [Test]
    public async Task Get_HtmlTagsInAFieldInTheTextMode_AreWarnedOf()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["note"] = "<p>Nové</p>" });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        Assert.That(view!.Warnings.Select(w => w.Code), Does.Contain(McpProposalService.HtmlInTextMode));
    }

    [Test]
    public async Task Get_ANumber_IsShownInTheCzechFormat()
    {
        var (proposal, _, _) = await ProposeAsync(new JsonObject { ["capacity"] = 40 });

        var (view, _, _) = await _service.GetAsync(proposal!.Id, _userId, false);

        Assert.That(view!.Changes.Single().After, Is.EqualTo("40"));
        Assert.That(view.Changes.Single().Before, Is.EqualTo("30"));
        Assert.That(view.ChangedSinceProposal, Is.False);
    }

    [Test]
    public void Fingerprint_IsTheSameForTheSameValues_AndDiffersWhenAValueOfTheDeltaChanges()
    {
        var delta = new JsonObject { ["description"] = "x", ["capacity"] = 1 };
        var state = new JsonObject { ["description"] = "a", ["capacity"] = 30, ["other"] = true };

        var first = McpProposalService.Fingerprint(state, delta);

        Assert.Multiple(() =>
        {
            Assert.That(McpProposalService.Fingerprint((JsonObject)state.DeepClone(), delta), Is.EqualTo(first));
            state["other"] = false;
            Assert.That(McpProposalService.Fingerprint(state, delta), Is.EqualTo(first), "a field outside the delta is no change of the target for this proposal");
            state["capacity"] = 31;
            Assert.That(McpProposalService.Fingerprint(state, delta), Is.Not.EqualTo(first));
        });
    }
}
