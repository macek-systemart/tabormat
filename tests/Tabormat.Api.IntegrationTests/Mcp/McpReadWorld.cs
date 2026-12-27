using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The data the tests of the read tools run against (D-113): the two tenants of the authorization scenario (organizer A with an open event, an approved application
/// with a document, a file, a custom-field file and an invoice, a mail with an attachment; organizer B and parent B with theirs), and a second application of parent A
/// that carries the data an AI client must never read, each under a marker the tests look for in every answer: the birth number, the insurer, a health text, the answer
/// to a sensitive custom question. The same host serves the log checks (<see cref="Sink"/> sees every log event).
/// </summary>
public sealed class McpReadWorld : IDisposable
{
    public const string BirthNumber = "130812/1001";
    public const string InsurerMarker = "POJISTOVNA-MARKER-4711";
    public const string HealthMarker = "ZDRAVOTNI-MARKER-ORECHY-4711";
    public const string SecretAnswerMarker = "TAJNA-ODPOVED-MARKER-4711";
    public const string OrdinaryAnswerMarker = "OBYCEJNA-ODPOVED-4711";
    public const string ConversationMarker = "ZPRAVA-MARKER-4711";
    public const string ConversationFileName = "zprava-marker-4711.pdf";
    public const string ConversationDraftMarker = "KONCEPT-ZPRAVY-MARKER-4711";
    public const string ParentInfoMarker = "INFO-PRO-RODICE-MARKER-4711";
    public const string MarkedChildFirstName = "Zdenka";
    public const string MarkedChildLastName = "Markerova";
    public const string SecretNumberText = "7391842";
    public const string SecretDateText = "1971-03-17";

    // The options of a question are part of the question, which everybody who may see the event reads; only which of them was picked is the answer.
    // Transport and handover (D-145..D-147): the note of the parent, the reason of the early pickup and the insurer asked for in a request for a correction are never part of an answer of an AI client;
    // the adult who may collect the child is the data of a person who is not a user: only the organizer of the event and the owning parent read the name, the phone only with detail=full.
    public const string TransportOptionName = "AUTOBUS-MARKER-4711";
    public const string LogisticsNoteMarker = "POZNAMKA-K-DOPRAVE-MARKER-4711";
    public const string PickupReasonMarker = "DUVOD-VYZVEDNUTI-MARKER-4711";
    public const string RequestedInsurerMarker = "NOVA-POJISTOVNA-MARKER-4711";
    public const string AuthorizedPersonName = "Vyzvedavac Markerovic";
    public const string AuthorizedPersonPhone = "777468135";
    public const string RequestedFirstName = "Zdenicka";

    public const string OptionLabel = "VOLBA-OTAZKY-4711";
    public const string MultiOptionLabel = "VICEVOLBA-OTAZKY-4711";

    // The bytes of the files of the marked application: each one its own text, so a file that turns up in an answer is known by which one it is.
    public static readonly byte[] DocumentBytes = "%PDF-1.4 DOKUMENT-OBSAH-MARKER-4711"u8.ToArray();
    public static readonly byte[] ApplicationFileBytes = "%PDF-1.4 SOUBOR-OBSAH-MARKER-4711"u8.ToArray();
    public static readonly byte[] CustomFieldFileBytes = "%PDF-1.4 POLE-SOUBOR-OBSAH-MARKER-4711"u8.ToArray();
    public static readonly byte[] InvoiceFileBytes = "%PDF-1.4 FAKTURA-OBSAH-MARKER-4711"u8.ToArray();
    public static readonly byte[] AttachmentBytes = "%PDF-1.4 PRILOHA-OBSAH-MARKER-4711"u8.ToArray();
    public static readonly byte[] ConversationBytes = "%PDF-1.4 ZPRAVA-SOUBOR-MARKER-4711"u8.ToArray();

    /// <summary>
    /// Everything that must not be in the answer of any tool, whoever asks, while the owner of the instance has not given the AI applications access to every value: the birth numbers (with and without the slash) of both applications, the insurer, the health
    /// text, the answer to a sensitive question, the bytes of every file (as text and as base64).
    /// </summary>
    public static IReadOnlyList<string> ForbiddenMarkers { get; } =
    [
        BirthNumber,
        BirthNumber.Replace("/", string.Empty, StringComparison.Ordinal),
        CampFlow.ValidBirthNumber,
        CampFlow.ValidBirthNumber.Replace("/", string.Empty, StringComparison.Ordinal),
        InsurerMarker,
        HealthMarker,
        SecretAnswerMarker,
        LogisticsNoteMarker,
        PickupReasonMarker,
        RequestedInsurerMarker,
        ConversationMarker,
        ConversationFileName,
        ConversationDraftMarker,
        "%PDF-1.4",
        Convert.ToBase64String(AuthzScenario.Pdf),
        Convert.ToBase64String("%PDF-1.4\n% IT faktura\n%%EOF\n"u8.ToArray()),
        SecretNumberText,
        SecretDateText,
        "JVBERi0", // "%PDF-" in base64: the start of any PDF a tool would hand out as text
        "%PDF-",
        .. new[] { DocumentBytes, ApplicationFileBytes, CustomFieldFileBytes, InvoiceFileBytes, AttachmentBytes, ConversationBytes }
            .SelectMany(bytes => new[] { Encoding.UTF8.GetString(bytes), Convert.ToBase64String(bytes) }),
    ];

    private readonly Dictionary<(Actor, string), string> _tokens = [];
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private McpReadWorld(McpTestHost host, OAuthClientHelper oauth, AuthzScenario scenario, CapturingSink sink)
    {
        Host = host;
        Oauth = oauth;
        Scenario = scenario;
        Sink = sink;
    }

    public McpTestHost Host { get; }

    public OAuthClientHelper Oauth { get; }

    public AuthzScenario Scenario { get; }

    public CapturingSink Sink { get; }

    public Guid OrganizerAId => Guid.Parse(Scenario.Shared("organizer"));

    public Guid OrganizerBId => Guid.Parse(Scenario.Shared("organizerB"));

    /// <summary>The open event of organizer A.</summary>
    public Guid CampId => Guid.Parse(Scenario.Shared("camp"));

    /// <summary>The event of organizer B.</summary>
    public Guid CampBId => Guid.Parse(Scenario.Shared("campB"));

    /// <summary>The approved application of parent A with a document, a file, a file of a custom question and a generated invoice.</summary>
    public Guid ApplicationId => Guid.Parse(Scenario.Shared("application"));

    /// <summary>The application of parent B to the event of organizer B.</summary>
    public Guid ApplicationBId => Guid.Parse(Scenario.Shared("applicationB"));

    public Guid InvoiceId => Guid.Parse(Scenario.Shared("invoice"));

    public Guid InboxEmailId => Guid.Parse(Scenario.Shared("inboxEmail"));

    public Guid InboxAttachmentId => Guid.Parse(Scenario.Shared("inboxAttachment"));

    public Guid RequiredDocumentId => Guid.Parse(Scenario.Shared("requiredDocument"));

    /// <summary>The approved application of parent A with the marked child, the answers to a sensitive and an ordinary question and an invoice that organizer A uploaded as a file.</summary>
    public Guid MarkedApplicationId { get; private set; }

    public Guid UploadedInvoiceId { get; private set; }

    public Guid FirstMessageId { get; private set; }
    public Guid LastMessageId { get; private set; }
    public Guid ConversationAttachmentId { get; private set; }

    /// <summary>The document of the marked application (the bytes are <see cref="DocumentBytes"/>).</summary>
    public Guid MarkedDocumentId { get; private set; }

    /// <summary>The "Další soubor" of the marked application.</summary>
    public Guid MarkedApplicationFileId { get; private set; }

    /// <summary>A mail in the box of organizer A from the address of parent A, assigned to the marked application, with an attachment.</summary>
    public Guid MarkedMailId { get; private set; }

    /// <summary>The ids of the marked application and everything that belongs to it: a tool that takes one of them is called with it in some case.</summary>
    public IReadOnlyList<Guid> MarkedIds => [CampId, MarkedApplicationId, UploadedInvoiceId, MarkedDocumentId, MarkedApplicationFileId, MarkedMailId];

    /// <summary>The bus there that organizer A offers to the event and that the marked application chose (named <see cref="TransportOptionName"/>).</summary>
    public Guid TransportOptionId { get; private set; }

    /// <summary>The request of parent A to correct the first name, the birth number and the insurer of the marked child: it waits for the organizer.</summary>
    public Guid ChangeRequestId { get; private set; }

    public Guid SensitiveFieldId { get; private set; }

    public Guid OrdinaryFieldId { get; private set; }

    /// <summary>The sensitive question the marked application answered with a file (the bytes are <see cref="CustomFieldFileBytes"/>).</summary>
    public Guid FileFieldId { get; private set; }

    public string TemplateCode => AuthzScenario.TemplateCode;

    public ApiSession SessionOf(Actor actor) => Scenario.SessionOf(actor);

    /// <param name="config">Settings of the host on top of generous read and link limits.</param>
    /// <param name="configureServices">Replaces a service of the host (a test that makes a service fail in the middle of a call).</param>
    public static async Task<McpReadWorld> BuildAsync(Dictionary<string, string?>? config = null, Action<IServiceCollection>? configureServices = null)
    {
        var sink = new CapturingSink();
        var merged = new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "5000", ["Mcp:LinkPermitLimit"] = "500" };
        foreach (var (key, value) in config ?? [])
        {
            merged[key] = value;
        }

        var host = new McpTestHost(merged, services =>
        {
            services.AddSingleton<ILogEventSink>(sink);
            configureServices?.Invoke(services);
        });
        var scenario = await AuthzScenario.BuildAsync(host.Factory);
        var world = new McpReadWorld(host, new OAuthClientHelper(host), scenario, sink);
        await world.AddTheMarkedApplicationAsync();
        return world;
    }

    private async Task AddTheMarkedApplicationAsync()
    {
        var organizer = Scenario.OrganizerA;
        var parent = Scenario.ParentA;
        await WithDbAsync(async db =>
        {
            // The place of the event, so the filters of the public search have something to find it by.
            await db.Camps.Where(c => c.Id == CampId).ExecuteUpdateAsync(set => set.SetProperty(c => c.Location, "Jihlava"));
            return 0;
        });
        // The information for parents (D-123): a parent of a live application and the organizer read it, nobody else (get_event_parent_info).
        await CampFlow.EnsureAsync(
            await organizer.Client.PutAsJsonAsync($"/api/camps/{CampId}/parent-info", new UpdateCampParentInfoRequest { Html = $"<p>{ParentInfoMarker}</p>" }),
            HttpStatusCode.OK, "the information for parents");
        SensitiveFieldId = await CreateFieldAsync(organizer, "Tajné poznámky", sensitive: true);
        OrdinaryFieldId = await CreateFieldAsync(organizer, "Oblíbená hra", sensitive: false);
        FileFieldId = await CreateFieldAsync(organizer, "Tajný soubor", sensitive: true, CustomFieldType.File);

        var applicationId = await parent.CreateDraftAsync(CampId);
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = MarkedChildFirstName,
            LastName = MarkedChildLastName,
            Nationality = "CZ",
            BirthNumber = BirthNumber,
            Gender = Gender.Female,
            HealthInsuranceCompanyOther = InsurerMarker,
            HealthRestrictions = HealthMarker,
        }), HttpStatusCode.OK, "marked child");
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId);
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/custom-fields", new UpdateCustomFieldValuesRequest
        {
            Values =
            [
                new CustomFieldValueItemRequest { CustomFieldId = SensitiveFieldId, Value = SecretAnswerMarker },
                new CustomFieldValueItemRequest { CustomFieldId = OrdinaryFieldId, Value = OrdinaryAnswerMarker },
            ],
        }), HttpStatusCode.OK, "custom field values");
        // The file of a question is uploaded to a draft only (D-143); the documents until the application is approved.
        await UploadCustomFieldFileAsync(parent, applicationId, FileFieldId);
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit the marked application");
        MarkedDocumentId = await UploadDocumentAsync(parent, applicationId);
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve the marked application");
        var upload = await organizer.UploadInvoiceAsync(applicationId, 1500, content: InvoiceFileBytes);
        await CampFlow.EnsureAsync(upload, HttpStatusCode.Created, "upload an invoice as a file");
        UploadedInvoiceId = (await upload.Content.ReadFromJsonAsync<UploadExternalInvoiceResponse>())!.InvoiceId;
        MarkedApplicationId = applicationId;

        await AddSensitiveAnswersOfEveryTypeAsync(applicationId);
        MarkedApplicationFileId = await AddApplicationFileAsync(applicationId);
        MarkedMailId = await AddAssignedMailAsync(applicationId, parent.Email);
        await AddTransportAndHandoverAsync(applicationId);
    }

    /// <summary>
    /// The transport and the handover of the marked application (D-145, D-146): a bus the application chose, a note, an adult who may collect the child, a request to collect the child earlier with a reason, and a request for a
    /// correction that holds the first name, the birth number and the insurer. Every text the parent wrote is under a marker, so the sweeps find it in an answer, an e-mail or a log where it must not be.
    /// </summary>
    private async Task AddTransportAndHandoverAsync(Guid applicationId)
    {
        var organizer = Scenario.OrganizerA;
        var parent = Scenario.ParentA;
        var created = await organizer.Client.PostAsJsonAsync($"/api/camps/{CampId}/transport-options",
            new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = TransportOptionName, Place = "Hlavní nádraží", Time = new TimeOnly(7, 30) });
        await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "a transport option of the marked event");
        TransportOptionId = (await created.Content.ReadFromJsonAsync<TransportOptionResponse>())!.Id;

        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/logistics", new UpdateApplicationLogisticsRequest
        {
            OutboundOptionId = TransportOptionId,
            ReturnOwnTransport = true,
            Note = LogisticsNoteMarker,
            AuthorizedPersons = [new AuthorizedPersonDto { Name = AuthorizedPersonName, Relationship = "babička", Phone = AuthorizedPersonPhone }],
        }), HttpStatusCode.OK, "the transport of the marked application");
        await CampFlow.EnsureAsync(await parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
            new RequestEarlyPickupRequest { Date = DateTime.UtcNow.Date.AddMonths(3).AddDays(2), Time = new TimeOnly(14, 0), Reason = PickupReasonMarker }), HttpStatusCode.OK, "an early pickup of the marked application");

        var request = await parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/change-requests", new CreateChangeRequestRequest
        {
            FirstName = RequestedFirstName,
            BirthNumber = CampFlow.ValidBirthNumber,
            HealthInsuranceCompanyOther = RequestedInsurerMarker,
            Note = "překlep v přihlášce",
        });
        await CampFlow.EnsureAsync(request, HttpStatusCode.Created, "a request for a correction of the marked application");
        ChangeRequestId = (await request.Content.ReadFromJsonAsync<ChangeRequestResponse>())!.Id;
    }

    /// <summary>Two consecutive messages so the read sweeps can test both exclusive cursors and a file under the wrong message.</summary>
    public async Task AddMarkedConversationAsync()
    {
        var first = await SendParentMessageAsync(MarkedApplicationId, ConversationMarker + "\u200b", withAttachment: true);
        FirstMessageId = first.Id;
        ConversationAttachmentId = first.Attachments.Single().Id;
        LastMessageId = (await SendParentMessageAsync(MarkedApplicationId, ConversationMarker + "-2")).Id;
    }

    public async Task<ConversationMessageResponse> SendParentMessageAsync(Guid applicationId, string body, bool withAttachment = false)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(Guid.NewGuid().ToString()), "clientMessageId");
        form.Add(new StringContent(body), "body");
        if (withAttachment)
        {
            form.Add(Pdf(ConversationBytes), "attachments", ConversationFileName);
        }

        using var response = await Scenario.ParentA.Client.PostAsync($"/api/applications/{applicationId}/conversation/messages", form);
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "a parent message in the application");
        return (await response.Content.ReadFromJsonAsync<ConversationMessageResponse>())!;
    }

    private static ByteArrayContent Pdf(byte[] bytes)
    {
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return part;
    }

    private async Task<Guid> UploadDocumentAsync(ApiSession parent, Guid applicationId)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(RequiredDocumentId.ToString()), "requiredDocumentId");
        form.Add(Pdf(DocumentBytes), "file", "marker-dokument.pdf");
        var response = await parent.Client.PostAsync($"/api/applications/{applicationId}/documents", form);
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "upload the document of the marked application");
        return (await response.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    private async Task UploadCustomFieldFileAsync(ApiSession parent, Guid applicationId, Guid fieldId)
    {
        using var form = new MultipartFormDataContent();
        form.Add(Pdf(CustomFieldFileBytes), "file", "marker-pole.pdf");
        await CampFlow.EnsureAsync(await parent.Client.PostAsync($"/api/applications/{applicationId}/custom-fields/{fieldId}/file", form), HttpStatusCode.OK,
            "the file of a sensitive custom field");
    }

    /// <summary>The answers to a sensitive question of every other type, straight into the database (the number, the date, the check box, the options chosen).</summary>
    private Task AddSensitiveAnswersOfEveryTypeAsync(Guid applicationId) => WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        CustomFieldValue Answer(CustomFieldType type, string label, Action<CustomField>? options = null)
        {
            var field = new CustomField { Id = Guid.NewGuid(), CampId = CampId, FieldType = type, Label = label, IsSensitive = true, SortOrder = 10, CreatedAt = now, UpdatedAt = now };
            options?.Invoke(field);
            db.CustomFields.Add(field);
            var value = new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = applicationId, CustomFieldId = field.Id, CreatedAt = now, UpdatedAt = now };
            db.CustomFieldValues.Add(value);
            return value;
        }

        CustomFieldOption Option(Guid fieldId, string value, string label) => new() { Id = Guid.NewGuid(), CustomFieldId = fieldId, Value = value, Label = label, CreatedAt = now };

        Answer(CustomFieldType.Number, "Tajné číslo").NumberValue = decimal.Parse(SecretNumberText, System.Globalization.CultureInfo.InvariantCulture);
        Answer(CustomFieldType.Date, "Tajné datum").DateValue = new DateTime(1971, 3, 17, 0, 0, 0, DateTimeKind.Utc);
        Answer(CustomFieldType.Checkbox, "Tajná odpověď ano či ne").BoolValue = true;
        Answer(CustomFieldType.Select, "Tajný výběr", f => f.Options.Add(Option(f.Id, "tajna", OptionLabel))).StringValue = "tajna";
        Answer(CustomFieldType.MultiSelect, "Tajný výběr více", f => f.Options.Add(Option(f.Id, "tajna2", MultiOptionLabel))).MultiSelectValues = ["tajna2"];
        await db.SaveChangesAsync();
        return 0;
    });

    private async Task<Guid> AddApplicationFileAsync(Guid applicationId)
    {
        string storagePath;
        using (var scope = Host.Services.CreateScope())
        using (var stream = new MemoryStream(ApplicationFileBytes))
        {
            var (path, error, _) = await scope.ServiceProvider.GetRequiredService<IFileStorageService>().UploadApplicationFileAsync(applicationId, "marker-soubor.pdf", stream, ApplicationFileBytes.Length);
            storagePath = path ?? throw new InvalidOperationException($"Seeding the file of the marked application failed: {error}");
        }

        return await WithDbAsync(async db =>
        {
            var file = new ApplicationFile
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, FileName = "marker-soubor.pdf", ContentType = "application/pdf", Size = ApplicationFileBytes.Length,
                StoragePath = storagePath, Source = ApplicationFileSource.Organizer, UploadedByUserId = Scenario.OrganizerA.UserId, Note = "poznámka k souboru", CreatedAt = DateTime.UtcNow,
            };
            db.ApplicationFiles.Add(file);
            await db.SaveChangesAsync();
            return file.Id;
        });
    }

    /// <summary>
    /// An e-mail of organizer A that is assigned to the approved application of parent A and comes from the address of that parent, with the sender verified: the one an assistant may answer
    /// by itself when the subject and the text are about nothing but the plain logistics of an event (D-120, R1 and S3). <paramref name="configure"/> changes what a test needs to be different.
    /// </summary>
    public Task<Guid> AddFamilyMailAsync(string subject = "Kdy se sejdeme?", string text = "V kolik hodin začíná sraz?", Action<InboundEmail>? configure = null) =>
        AddMailOfApplicationAsync(ApplicationId, Scenario.SessionOf(Actor.ParentA).Email, subject, text, configure);

    /// <summary>The same kind of e-mail (the sender verified) for any application of organizer A and any address it came from.</summary>
    public Task<Guid> AddMailOfApplicationAsync(
        Guid applicationId, string fromAddress, string subject = "Kdy se sejdeme?", string text = "V kolik hodin začíná sraz?", Action<InboundEmail>? configure = null) =>
        AddAssignedMailAsync(applicationId, fromAddress, subject, text, e =>
        {
            e.SenderVerification = SenderVerificationStatus.Verified;
            configure?.Invoke(e);
        });

    /// <summary>
    /// Makes an e-mail of the mailbox the one a verified parent writes: it comes from the address of the primary guardian of the application and the sender is verified, which is the only
    /// kind of mail whose attachment an assistant may save for the family (D-120, fourth correction round).
    /// </summary>
    public Task MakeMailFromTheGuardianAsync(Guid emailId, Guid applicationId) => WithDbAsync(async db =>
    {
        var address = await db.PrimaryGuardians.Where(g => g.ApplicationId == applicationId).Select(g => g.Email).SingleAsync();
        await db.InboundEmails.Where(e => e.Id == emailId)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.FromAddress, address).SetProperty(e => e.SenderVerification, SenderVerificationStatus.Verified));
        return 0;
    });

    /// <summary>A new application of parent A to the event of organizer A in the given status (submitted, as the mailbox sees it).</summary>
    public Task<Guid> AddApplicationOfParentAAsync(ApplicationStatus status) => Scenario.Factory.SeedApprovedApplicationAsync(CampId, Scenario.ParentA, status);

    /// <summary>An approved application of another parent (another family) to the event of organizer A, with the child under the given name.</summary>
    public async Task<Guid> AddApplicationOfAnotherFamilyAsync(string childFirstName, string childLastName)
    {
        var parent = await Scenario.Factory.RegisterParentAsync();
        var applicationId = await Scenario.Factory.SeedApprovedApplicationAsync(CampId, parent);
        await WithDbAsync(async db =>
        {
            await db.ChildInfos.Where(c => c.ApplicationId == applicationId)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.FirstName, childFirstName).SetProperty(c => c.LastName, childLastName));
            return 0;
        });
        return applicationId;
    }

    /// <summary>The second guardian of the application, with the e-mail a parent typed into the form (it is nobody's confirmed address).</summary>
    public Task AddSecondGuardianAsync(Guid applicationId, string email) => WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        db.SecondaryGuardians.Add(new SecondaryGuardian
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, FirstName = "Petr", LastName = "Druhý", Email = email, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
        return 0;
    });

    private Task<Guid> AddAssignedMailAsync(Guid applicationId, string fromAddress, string subject = "Doplnění přihlášky", string text = "Posílám, co chybělo.", Action<InboundEmail>? configure = null) => WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        var rawPath = $"mail/raw/it/{Guid.NewGuid():N}.eml";
        var message = new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = OrganizerAId, Source = InboundMessageSource.Imap, Size = 100, RawPath = rawPath, ReceivedAt = now, Status = InboundMessageStatus.Processed, ProcessedAt = now,
        };
        var id = Guid.NewGuid();
        var email = new InboundEmail
        {
            Id = id, ThreadKey = id, OrganizerId = OrganizerAId, InboundMessageId = message.Id, Source = InboundMessageSource.Imap, CampId = CampId, ApplicationId = applicationId,
            MessageIdHeader = $"{Guid.NewGuid():N}@it.example.test", FromAddress = fromAddress, FromName = "Rodič značky", To = "tabor@poradatel.example.test",
            Subject = subject, TextBody = text, Preview = text, ReceivedAt = now, RawPath = rawPath, Size = 100,
            RawSha256 = new string('d', 64),
        };
        configure?.Invoke(email);
        email.Attachments.Add(new InboundEmailAttachment { Id = Guid.NewGuid(), InboundEmailId = email.Id, FileName = "marker-priloha.pdf", ContentType = "application/pdf", Size = AttachmentBytes.Length, PartIndex = 1 });
        db.InboundMessages.Add(message);
        db.InboundEmails.Add(email);
        await db.SaveChangesAsync();
        return email.Id;
    });

    private async Task<Guid> CreateFieldAsync(ApiSession organizer, string label, bool sensitive, CustomFieldType type = CustomFieldType.ShortText)
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{CampId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = type, Label = label, IsSensitive = sensitive });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, $"custom field {label}");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    /// <summary>An access token of the actor for the access (<c>read</c> or <c>write</c>), obtained the way an AI client gets one; one per actor and access.</summary>
    public async Task<string> AccessAsync(Actor actor, string access = "read")
    {
        await _tokenLock.WaitAsync();
        try
        {
            if (!_tokens.TryGetValue((actor, access), out var token))
            {
                token = (await Oauth.ObtainTokensAsync(SessionOf(actor), access)).Access;
                _tokens[(actor, access)] = token;
            }

            return token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    /// <summary>
    /// Calls the tool with a grant of the actor. The access, when it is not named, is the one the tool needs: a tool that changes something is called with a write grant, one
    /// that only reads with a read grant (the sweeps of the read tools thus keep proving what a read grant reads).
    /// </summary>
    public async Task<RawMcp.Reply> CallAsync(Actor actor, string tool, object? arguments = null, string? access = null)
    {
        // The clock of the host is a fake that stands still: two calls would write audit entries with one and the same moment and "the last entry" of a test would be a coin toss.
        Host.Time.Advance(TimeSpan.FromMilliseconds(1));
        return await RawMcp.PostAsync(Host.NoRedirect, await AccessAsync(actor, access ?? AccessFor(tool)), RawMcp.CallTool(tool, arguments));
    }

    /// <summary>A bulk tool the way it is used (R4): the preview, then the real call with the token of the preview, both with a grant of the same actor.</summary>
    public Task<(RawMcp.Reply Preview, RawMcp.Reply Real)> CallTwoStepAsync(Actor actor, string tool, object arguments) =>
        McpTwoStep.RunAsync(call => CallAsync(actor, tool, call), arguments);

    /// <summary>The grant a tool needs: <c>write</c> for a tool that changes something, <c>read</c> otherwise (and for a name no tool has).</summary>
    public static string AccessFor(string tool) =>
        McpToolCases.Registered.FirstOrDefault(t => t.Name == tool) is { ReadOnly: false } ? "write" : "read";

    /// <summary>
    /// Calls the tool and, while the marker is not in the answer and the answer names a next page, the next page: the test database holds the data of every test that ran
    /// before, so a list of the whole platform (the lists of the administrator) does not show the data of this world on its first page.
    /// </summary>
    public async Task<RawMcp.Reply> CallUntilAsync(Actor actor, string tool, object arguments, string marker)
    {
        var request = JsonSerializer.SerializeToNode(arguments)!.AsObject();
        var reply = await CallAsync(actor, tool, request);
        for (var page = 0; page < 200 && !Searchable(reply).Contains(marker, StringComparison.Ordinal) && StructuredOf(reply)?["nextCursor"]?.GetValue<string>() is { } cursor; page++)
        {
            request["cursor"] = cursor;
            reply = await CallAsync(actor, tool, request);
        }

        return reply;
    }

    /// <summary>The output schema of every tool the actor is offered, as <c>tools/list</c> gives it to a client (a tool without a structured answer has none).</summary>
    public async Task<IReadOnlyDictionary<string, JsonNode>> OutputSchemasAsync(Actor actor, string access = "read") =>
        (await RawMcp.PostAsync(Host.NoRedirect, await AccessAsync(actor, access), RawMcp.Rpc("tools/list"))).Json()!["result"]!["tools"]!.AsArray()
            .Where(t => t!["outputSchema"] is not null)
            .ToDictionary(t => t!["name"]!.GetValue<string>(), t => t!["outputSchema"]!.DeepClone());

    public async Task<string[]> ToolNamesAsync(Actor actor, string access = "read") =>
        [.. (await RawMcp.PostAsync(Host.NoRedirect, await AccessAsync(actor, access), RawMcp.Rpc("tools/list"))).Json()!["result"]!["tools"]!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>()).Order(StringComparer.Ordinal)];

    public Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action) => Host.Factory.WithDbAsync(action);

    public static bool IsError(RawMcp.Reply reply) =>
        reply.Status != HttpStatusCode.OK || reply.Json()?["error"] is not null || reply.Json()?["result"]?["isError"]?.GetValue<bool>() == true;

    /// <summary>The text of the first content block of a tool result (what a model reads), or the message of a protocol error.</summary>
    public static string TextOf(RawMcp.Reply reply) =>
        reply.Json()?["result"]?["content"]?.AsArray().FirstOrDefault()?["text"]?.GetValue<string>() ?? reply.Json()?["error"]?["message"]?.GetValue<string>() ?? reply.Body;

    public static JsonNode? StructuredOf(RawMcp.Reply reply) => reply.Json()?["result"]?["structuredContent"];

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Everything an answer says, in a form a marker can be looked for in: the raw body as it went over the wire, the structured content with the characters of
    /// the language as they are (the wire escapes them), and the text a model reads.
    /// </summary>
    public static string Searchable(RawMcp.Reply reply) =>
        reply.Body + "\n" + StructuredOf(reply)?.ToJsonString(Readable) + "\n" + TextOf(reply);

    public void Dispose()
    {
        _tokenLock.Dispose();
        Host.Dispose();
    }
}
