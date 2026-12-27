using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Demo;

/// <summary>Where the steps of <see cref="DemoSteps"/> run.</summary>
internal interface IDemoStepRunner
{
    Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> step);
}

/// <summary>Every step in a scope of its own, as one request of the application.</summary>
internal sealed class ScopePerStepRunner(IServiceScopeFactory scopes) : IDemoStepRunner
{
    public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> step)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await step(scope.ServiceProvider);
    }
}

/// <summary>
/// An organization of the demo and its accounts. <see cref="MailPrefix"/> stands before every made-up address of <see cref="DemoData"/>: nothing for the
/// sample organization, the name of its own for a trial one, so no address of a trial organization is an account of the sample one (its parents would read
/// the mail of a stranger).
/// </summary>
internal sealed record DemoOrganization(Guid OrganizerUserId, Guid OrganizerId, string Name, string MailPrefix, IReadOnlyDictionary<string, Guid> Parents)
{
    public string AddressOf(string email) => MailPrefix + email;

    public Guid ParentOf(DemoApplication row) => Parents[DemoData.Child(row.Child).Family];

    /// <summary>
    /// Writes the accounts and the organization directly (a demo registers nobody): the accounts verified as a registration with its code would leave them,
    /// all with <paramref name="passwordHash"/>, the organization as the first-run setup makes it, without the own SMTP server (a demo sends nothing out).
    /// </summary>
    public static async Task<DemoOrganization> CreateAsync(
        TabormatDbContext db, DemoOrganizationDraft draft, string passwordHash, DateTime now, CancellationToken cancellationToken)
    {
        User NewUser(string email, UserRole role) => new()
        {
            Id = Guid.NewGuid(),
            Email = email,
            PasswordHash = passwordHash,
            SecurityStamp = Guid.NewGuid(),
            Role = role,
            EmailVerifiedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        var organizerUser = NewUser(draft.OrganizerEmail, UserRole.Organizer);
        db.Users.Add(organizerUser);
        var parents = new Dictionary<string, Guid>();
        foreach (var family in draft.Families)
        {
            var parent = NewUser(draft.MailPrefix + family.Email, UserRole.Parent);
            db.Users.Add(parent);
            parents[family.Local] = parent.Id;
        }

        var organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = organizerUser.Id,
            OrganizationName = draft.Name,
            ShortName = draft.ShortName,
            BrandColor = draft.BrandColor,
            ContactEmail = draft.OrganizerEmail,
            ContactPhone = DemoData.ContactPhone,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Organizers.Add(organizer);
        await db.SaveChangesAsync(cancellationToken);
        return new DemoOrganization(organizerUser.Id, organizer.Id, draft.Name, draft.MailPrefix, parents);
    }
}

/// <summary>What <see cref="DemoOrganization.CreateAsync"/> makes: the organization, its sign-in and the families that get an account.</summary>
internal sealed record DemoOrganizationDraft(
    string Name, string? ShortName, string? BrandColor, string OrganizerEmail, string MailPrefix, IEnumerable<DemoFamily> Families);

/// <summary>An event a step made, with the ids the applications answer to (null where the event does not have the thing).</summary>
internal sealed record DemoMadeEvent(Guid CampId, Guid? DocumentId, Guid? ShirtId, Guid? TentId, Guid? PickupId);

/// <summary>An application a step sent, and its document.</summary>
internal sealed record DemoMadeApplication(Guid ApplicationId, Guid? DocumentId);

/// <summary>
/// What the organizer and the parents of the demo do, through the services of the application as they would do it in the app: shared by the seed of the
/// demo (<see cref="DemoSeeder"/>) and by the trial organization of a visitor (<see cref="DemoTrialOrganizerService"/>). Each step is one request; where it
/// runs is up to the caller (<see cref="IDemoStepRunner"/>). A service that refuses a step throws with the name of the step; <paramref name="started"/> then
/// tells which applications may have left files.
/// </summary>
internal sealed class DemoSteps(IDemoStepRunner runner, DemoOrganization organization, DemoCalendar calendar, ICollection<Guid>? started = null)
{
    private const string DocumentFileName = "posudek.pdf";

    private readonly Guid _organizer = organization.OrganizerUserId;

    /// <summary>The policy, the wording of the consents and the billing details. Invented texts only (<see cref="DemoData"/>): the demo is public and Tabormat ships no legal wording.</summary>
    public async Task SetUpOrganizationAsync(CancellationToken cancellationToken)
    {
        await Step("zásady OÚ", sp => sp.GetRequiredService<IOrganizerPrivacyPolicyService>()
            .UpsertAsync(organization.OrganizerId, _organizer, false, Valid(new UpdateOrganizerPrivacyPolicyRequest { Content = DemoData.PrivacyPolicyPlaceholder }), cancellationToken));
        await Step("texty souhlasů", sp => sp.GetRequiredService<IOrganizerConsentTextsService>()
            .UpdateAsync(organization.OrganizerId, _organizer, false, Valid(new UpdateOrganizerConsentTextsRequest
            {
                DataProcessingText = DemoData.DataProcessingPlaceholder,
                PrivacyPolicyConsentText = DemoData.PrivacyPolicyConsentPlaceholder,
                SelfDepartureText = DemoData.SelfDeparturePlaceholder,
            }), cancellationToken));

        await Step("fakturační údaje", sp => sp.GetRequiredService<IOrganizerBillingService>().UpdateBillingInfoAsync(
            organization.OrganizerId, _organizer, false, Valid(new UpdateBillingInfoRequest
            {
                BillingName = organization.Name,
                ICO = DemoData.Ico,
                Street = DemoData.Street,
                City = DemoData.City,
                PostalCode = DemoData.PostalCode,
                BankAccount = DemoData.BankAccount,
                BankAccountIBAN = DemoData.BankAccountIban,
            }), cancellationToken));
    }

    /// <summary>The health insurers by their code (they come with the migrations).</summary>
    public Task<Dictionary<string, Guid>> InsurersAsync(CancellationToken cancellationToken) => runner.RunAsync(async sp =>
        (await sp.GetRequiredService<IHealthInsuranceCompanyRepository>().GetAllAsync(cancellationToken: cancellationToken))
        .ToDictionary(i => i.Code, i => i.Id));

    public async Task StartConversationsAsync(IReadOnlyDictionary<string, DemoMadeApplication> applications, CancellationToken cancellationToken)
    {
        Task<ConversationMessageResponse> Send(string key, bool fromOrganizer, string body) =>
            Step($"{key}: zpráva", sp => sp.GetRequiredService<IApplicationConversationService>().SendAsync(
                applications[key].ApplicationId, fromOrganizer ? _organizer : organization.ParentOf(DemoData.Applications.Single(row => row.Key == key)),
                false, Valid(new SendConversationMessageRequest { ClientMessageId = Guid.NewGuid(), Body = body }), null, cancellationToken));

        await Send("summer-tereza", false, "Dobrý den, máme přibalit i karimatku?");
        await Send("summer-tereza", true, "Dobrý den, karimatky máme na místě. Stačí si vzít spacák.");
        await Send("summer-adam", false, "Dobrý den, kde bude sraz při cestě vlakem? Děkuji.");
    }

    public async Task<DemoMadeEvent> CreateEventAsync(DemoEvent definition, CancellationToken cancellationToken, Guid? cancellationRevision = null)
    {
        var (start, end) = calendar.Times(definition.Key, whenMade: true);
        var created = await Step($"akce {definition.Key}", sp => sp.GetRequiredService<ICampService>().CreateCampAsync(_organizer, false, Valid(new CreateCampRequest
        {
            Name = definition.Name,
            EventType = definition.Type,
            StartDate = start,
            EndDate = end,
            Capacity = definition.Capacity,
            Price = definition.Price,
            Description = definition.Description,
            Location = definition.Location,
            MinAge = definition.MinAge,
            MaxAge = definition.MaxAge,
            RequireBirthNumber = definition.RequireBirthNumber,
            ShowCapacity = true,
            TermsEnabled = definition.Terms is not null,
            TermsText = definition.Terms,
            ConsentSettings = cancellationRevision is { } revision ? new CampConsentSettings
            {
                Terms = definition.Terms is null ? ApplicationFieldMode.Hidden : ApplicationFieldMode.Required,
                Custom = [new(revision, definition.Key == DemoEventKey.Summer ? ApplicationFieldMode.Required : ApplicationFieldMode.Optional)],
            } : null,
        }), cancellationToken));
        var campId = created.CampId;

        Guid? documentId = null, shirtId = null, tentId = null, pickupId = null;
        if (definition.Key == DemoEventKey.Summer)
        {
            // A document that can come after the application is sent: only some applications bring it at once.
            documentId = (await Step("letní tábor: povinný dokument", sp => sp.GetRequiredService<ICampRequiredDocumentService>().CreateAsync(
                campId, _organizer, false, Valid(new CreateRequiredDocumentRequest
                {
                    Name = "Potvrzení o zdravotní způsobilosti",
                    Description = "Vystaví praktický lékař pro děti a dorost, ne starší než rok.",
                    DocumentType = DocumentType.ZdravotniPosudek,
                    SubmissionRequired = false,
                    AllowedFileTypes = ["pdf", "jpg", "png"],
                }), cancellationToken))).Id;
            shirtId = (await Step("letní tábor: velikost trička", sp => sp.GetRequiredService<ICustomFieldService>().CreateAsync(
                campId, _organizer, false, Valid(new CreateCustomFieldRequest
                {
                    FieldType = CustomFieldType.Select,
                    Label = "Velikost trička",
                    IsRequired = true,
                    Options = [.. new[] { "128", "140", "152", "164", "S", "M", "L" }.Select((size, i) => new CustomFieldOptionDto { Value = size, Label = size, SortOrder = i })],
                }), cancellationToken))).Id;
            tentId = (await Step("letní tábor: stan", sp => sp.GetRequiredService<ICustomFieldService>().CreateAsync(
                campId, _organizer, false, Valid(new CreateCustomFieldRequest
                {
                    FieldType = CustomFieldType.LongText,
                    Label = "S kým chce být dítě ve stanu",
                }), cancellationToken))).Id;
            await Step("letní tábor: odjezd", sp => sp.GetRequiredService<ICampTransportService>().CreateAsync(campId, _organizer, false,
                Valid(new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = "Společný autobus", Place = "Autobusové nádraží Jihlava", Time = new TimeOnly(8, 0) }),
                cancellationToken));
            await Step("letní tábor: návrat", sp => sp.GetRequiredService<ICampTransportService>().CreateAsync(campId, _organizer, false,
                Valid(new CreateTransportOptionRequest { Direction = TransportDirection.Return, Name = "Společný autobus", Place = "Autobusové nádraží Jihlava", Time = new TimeOnly(14, 30) }),
                cancellationToken));
        }
        else if (definition.Key == DemoEventKey.Science)
        {
            pickupId = (await Step("příměstský tábor: vyzvedávání", sp => sp.GetRequiredService<ICustomFieldService>().CreateAsync(
                campId, _organizer, false, Valid(new CreateCustomFieldRequest
                {
                    FieldType = CustomFieldType.ShortText,
                    Label = "Kdo bude dítě vyzvedávat",
                    IsRequired = true,
                }), cancellationToken))).Id;
        }

        if (definition.OpenRegistration)
        {
            await Step($"akce {definition.Key}: otevření registrace", sp => sp.GetRequiredService<ICampService>().ToggleRegistrationAsync(
                campId, _organizer, false, new ToggleRegistrationRequest { IsOpen = true }, cancellationToken));
        }

        return new DemoMadeEvent(campId, documentId, shirtId, tentId, pickupId);
    }

    // What the parent does in the wizard: the child, the guardians, then (unless it stays a draft) the consents, the custom fields, the document and the sending.
    public async Task<DemoMadeApplication> SendAsync(
        DemoApplication row, DemoMadeEvent seeded, IReadOnlyDictionary<string, Guid> insurers, CancellationToken cancellationToken)
    {
        var definition = DemoData.Event(row.Event);
        var child = DemoData.Child(row.Child);
        var family = DemoData.Family(child.Family);
        var parent = organization.Parents[family.Local];

        var applicationId = (await Step($"{row.Key}: nová přihláška", sp => sp.GetRequiredService<IApplicationLifecycleService>()
            .CreateApplicationAsync(seeded.CampId, parent, false, cancellationToken))).ApplicationId;
        started?.Add(applicationId);

        var dateOfBirth = calendar.DateOfBirth(child);
        await Step($"{row.Key}: dítě", sp => sp.GetRequiredService<IChildInfoService>().UpsertChildInfoAsync(applicationId, parent, Valid(new UpsertChildInfoRequest
        {
            FirstName = child.FirstName,
            LastName = child.LastName,
            DateOfBirth = dateOfBirth.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            Gender = child.Gender,
            Nationality = "CZ",
            BirthNumber = definition.RequireBirthNumber ? DemoBirthNumbers.For(dateOfBirth, child.Gender == Gender.Female, child.Serial) : null,
            HealthInsuranceCompanyId = insurers[child.InsurerCode],
            HealthRestrictions = row.Health,
        }), false, cancellationToken));

        await Step($"{row.Key}: zástupci", sp => sp.GetRequiredService<IGuardianService>().UpsertGuardiansAsync(applicationId, parent, organization.AddressOf(family.Email), Valid(new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = family.FirstName,
                LastName = family.LastName,
                Relationship = family.Relationship,
                Email = organization.AddressOf(family.Email),
                Phone = family.Phone,
                Address = family.Address,
            },
            SecondaryGuardian = family.Second is { } second
                ? new SecondaryGuardianRequest
                {
                    FirstName = second.FirstName,
                    LastName = second.LastName,
                    Relationship = second.Relationship,
                    Email = organization.AddressOf(second.Email),
                    Phone = second.Phone,
                }
                : null,
        }), false, cancellationToken));

        if (row.State == DemoState.Draft)
        {
            return new DemoMadeApplication(applicationId, null);
        }

        var privacy = await Step($"{row.Key}: zásady akce", sp => sp.GetRequiredService<IOrganizerPrivacyPolicyService>()
            .GetCampPrivacyInfoAsync(seeded.CampId, cancellationToken));
        await Step($"{row.Key}: souhlasy", sp => sp.GetRequiredService<IConsentsService>().UpsertConsentsAsync(applicationId, parent, Valid(new UpsertConsentsRequest
        {
            DataProcessingConsent = true,
            CampTermsConsent = definition.Terms is not null,
            OrganizerPrivacyPolicyConsent = true,
            OrganizerPrivacyPolicyVersion = privacy.OrganizerPrivacyPolicyVersion,
            DataProcessingVersion = privacy.DataProcessingVersion,
            PrivacyPolicyConsentTextVersion = privacy.PrivacyPolicyConsentTextVersion,
            ConsentFingerprint = privacy.ConsentFingerprint,
            CustomAnswers = privacy.Definitions.Where(d => Guid.TryParse(d.Key, out _)).ToDictionary(d => d.Key, d => d.Mode == ApplicationFieldMode.Required),
            ParentNote = row.Note,
        }), false, cancellationToken));

        var values = new List<CustomFieldValueItemRequest>();
        void Answer(Guid? field, string? value)
        {
            if (field is { } id && value is not null)
            {
                values.Add(new CustomFieldValueItemRequest { CustomFieldId = id, Value = value });
            }
        }

        Answer(seeded.ShirtId, row.Shirt);
        Answer(seeded.TentId, row.Tent);
        Answer(seeded.PickupId, row.Pickup);
        if (values.Count > 0)
        {
            await Step($"{row.Key}: vlastní pole", sp => sp.GetRequiredService<ICustomFieldValueService>().UpdateValuesAsync(
                applicationId, parent, Valid(new UpdateCustomFieldValuesRequest { Values = values }), false, cancellationToken));
        }

        Guid? documentId = null;
        if (row.Document != DemoDocument.None)
        {
            var pdf = MinimalPdf("Posudek o zdravotni zpusobilosti (fiktivni dokument ukazky)");
            documentId = (await Step($"{row.Key}: dokument", sp =>
            {
                var stream = new MemoryStream(pdf);
                return sp.GetRequiredService<IApplicationDocumentService>().UploadDocumentAsync(
                    applicationId, parent, seeded.DocumentId!.Value, DocumentFileName, stream, pdf.Length, false, null, cancellationToken);
            })).DocumentId;
        }

        var submitted = await Step($"{row.Key}: odeslání", sp => sp.GetRequiredService<IApplicationLifecycleService>()
            .SubmitApplicationAsync(applicationId, parent, false, cancellationToken));
        var expected = row.State is DemoState.Waitlisted or DemoState.Offered ? ApplicationStatus.Waitlisted : ApplicationStatus.New;
        if (submitted.Status != expected)
        {
            throw new InvalidOperationException($"Demo data: {row.Key} was sent as {submitted.Status}, {expected} expected.");
        }

        return new DemoMadeApplication(applicationId, documentId);
    }

    // What the organizer decides: the document, the status and the invoice. Returns the number of invoices made.
    public async Task<int> DecideAsync(DemoApplication row, DemoMadeApplication application, CancellationToken cancellationToken)
    {
        var applicationId = application.ApplicationId;
        if (row.Document is DemoDocument.Approved or DemoDocument.Rejected)
        {
            await Step($"{row.Key}: kontrola dokumentu", sp => sp.GetRequiredService<IApplicationDocumentService>().ReviewDocumentAsync(
                applicationId, application.DocumentId!.Value, _organizer, Valid(new ReviewDocumentRequest
                {
                    NewStatus = row.Document == DemoDocument.Approved ? ApplicationDocumentStatus.Approved : ApplicationDocumentStatus.Rejected,
                    Comment = row.DocumentComment,
                }), false, cancellationToken));
        }

        UpdateApplicationStatusRequest? decision = row.State switch
        {
            DemoState.Approved => new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved },
            DemoState.Rejected => new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Rejected, RejectionReason = row.Message },
            DemoState.PendingCompletion => new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = row.Message },
            _ => null,
        };
        if (decision is not null)
        {
            await Step($"{row.Key}: rozhodnutí", sp => sp.GetRequiredService<IApplicationLifecycleService>()
                .UpdateApplicationStatusAsync(applicationId, _organizer, Valid(decision), false, cancellationToken));
        }

        if (row.Invoice == DemoInvoice.None)
        {
            return 0;
        }

        // The invoices of the past event were issued before it and fell due the day after it ended.
        var past = row.Event == DemoEventKey.Past;
        var invoice = await Step($"{row.Key}: faktura", sp => sp.GetRequiredService<IInvoiceGeneratorService>().GenerateInvoiceAsync(
            applicationId, past ? calendar.DaysAgo(45) : null, past ? calendar.DaysAgo(27) : null, cancellationToken));
        if (row.Invoice is DemoInvoice.Sent or DemoInvoice.PartiallyPaid or DemoInvoice.Paid or DemoInvoice.Overdue)
        {
            await Step($"{row.Key}: odeslání faktury", sp => sp.GetRequiredService<IInvoiceDeliveryService>()
                .SendInvoiceAsync(invoice.InvoiceId, _organizer, false, cancellationToken));
        }

        if (row.Invoice is DemoInvoice.PartiallyPaid or DemoInvoice.Paid)
        {
            var amount = row.Invoice == DemoInvoice.Paid ? invoice.Amount : DemoData.PartialPayment;
            await Step($"{row.Key}: platba", sp => sp.GetRequiredService<IInvoicePaymentService>().RecordManualPaymentAsync(
                invoice.InvoiceId, _organizer, amount, past ? calendar.DaysAgo(38) : null, false, cancellationToken));
        }

        return 1;
    }

    /// <summary>The parent of an application asks for the correction of the child's health insurer.</summary>
    public Task RequestChangeAsync(DemoApplication row, DemoMadeApplication application, IReadOnlyDictionary<string, Guid> insurers, CancellationToken cancellationToken) =>
        Step($"{row.Key}: žádost o opravu", sp => sp.GetRequiredService<IApplicationChangeRequestService>().CreateAsync(
            application.ApplicationId, organization.ParentOf(row), false,
            Valid(new CreateChangeRequestRequest { Note = DemoData.ChangeRequestNote, HealthInsuranceCompanyId = insurers[DemoData.ChangeRequestInsurerCode] }),
            cancellationToken));

    /// <summary>
    /// Moves every application of <paramref name="rows"/> to the moment it was sent (a minute apart, in the order of the rows, so the order of the waitlist
    /// stays the order they were sent in); a draft only to the moment it was started.
    /// </summary>
    public Task MoveApplicationsBackAsync(
        IReadOnlyList<DemoApplication> rows, IReadOnlyDictionary<string, DemoMadeApplication> applications, CancellationToken cancellationToken) =>
        runner.RunAsync(async sp =>
        {
            var db = sp.GetRequiredService<TabormatDbContext>();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var moment = calendar.DaysAgo(row.SubmittedDaysAgo, i);
                DateTime? submittedAt = row.State == DemoState.Draft ? null : moment;
                var createdAt = moment.AddMinutes(-25);
                var id = applications[row.Key].ApplicationId;
                await db.Applications.Where(a => a.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, createdAt).SetProperty(a => a.SubmittedAt, submittedAt), cancellationToken);
            }

            return rows.Count;
        });

    /// <summary>One request of the organizer or a parent: the answer of the service, or an exception with the name of the step when it refuses.</summary>
    public Task<T> Step<T>(string name, Func<IServiceProvider, Task<(T? Response, string? Error, int StatusCode)>> run)
        where T : class =>
        runner.RunAsync(async sp =>
        {
            var (response, error, statusCode) = await run(sp);
            return response is null || statusCode is < 200 or > 299
                ? throw new InvalidOperationException($"Demo data failed at the step „{name}“: {statusCode} {error}")
                : response;
        });

    // The validation MVC runs on a request body (data annotations, nested request objects too): the steps call the services without it.
    internal static T Valid<T>(T request) where T : class
    {
        var errors = new List<ValidationResult>();
        Validate(request, errors);
        return errors.Count == 0
            ? request
            : throw new InvalidOperationException($"Demo data: {typeof(T).Name} is not valid: {string.Join(" ", errors.Select(e => e.ErrorMessage))}");
    }

    private static void Validate(object value, List<ValidationResult> errors)
    {
        Validator.TryValidateObject(value, new ValidationContext(value), errors, validateAllProperties: true);
        foreach (var property in value.GetType().GetProperties())
        {
            if (property.PropertyType.Namespace == typeof(CreateCampRequest).Namespace && property.GetValue(value) is { } nested)
            {
                Validate(nested, errors);
            }
        }
    }

    /// <summary>A valid one-page PDF with one line of text (the former e2e helper <c>api.minimalPdf</c>).</summary>
    internal static byte[] MinimalPdf(string text)
    {
        var content = $"BT /F1 18 Tf 50 750 Td ({text}) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append($"{offset:0000000000} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return System.Text.Encoding.Latin1.GetBytes(pdf.ToString());
    }
}
