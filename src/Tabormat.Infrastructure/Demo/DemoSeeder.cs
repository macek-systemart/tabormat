using System.Buffers;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Utils;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Demo;

/// <summary>What one seed made (only counts: the log of the demo never says a password or a name).</summary>
public sealed record DemoSeedSummary(int Users, int Events, int Applications, int Invoices, int InboxMessages);

/// <summary>
/// The demo data of an empty database (<see cref="DemoData"/>, phase 6). The accounts and the organization are written directly (a demo registers nobody),
/// everything else goes through the services of the application as the organizer and the parents would do it in the app, each step in a scope of its own
/// as one request; a service that refuses a step stops the seed with the name of the step. What no service makes in the past (the event that is over, the
/// moments the applications were sent) is moved back at the end. The e-mails the services queue stay in the outbox for the dispatcher.
/// </summary>
internal sealed class DemoSeeder(IServiceScopeFactory scopes, TimeProvider time, ILogger<DemoSeeder> logger)
{
    private const string DocumentFileName = "posudek.pdf";

    private sealed record SeededEvent(Guid CampId, Guid? DocumentId, Guid? ShirtId, Guid? TentId, Guid? PickupId);

    private sealed record Accounts(Guid OrganizerUserId, Guid OrganizerId, IReadOnlyDictionary<string, Guid> Parents);

    public async Task<DemoSeedSummary> SeedAsync(CancellationToken cancellationToken = default)
    {
        var calendar = DemoCalendar.At(time.GetUtcNow().UtcDateTime);
        var accounts = await CreateAccountsAsync(cancellationToken);
        var organizer = accounts.OrganizerUserId;

        // Invented texts only (DemoData): the demo is public and Tabormat ships no legal wording.
        await Step("zásady OÚ", sp => sp.GetRequiredService<IOrganizerPrivacyPolicyService>()
            .UpsertAsync(accounts.OrganizerId, organizer, false, Valid(new UpdateOrganizerPrivacyPolicyRequest { Content = DemoData.PrivacyPolicyPlaceholder }), cancellationToken));
        await Step("texty souhlasů", sp => sp.GetRequiredService<IOrganizerConsentTextsService>()
            .UpdateAsync(accounts.OrganizerId, organizer, false, Valid(new UpdateOrganizerConsentTextsRequest
            {
                DataProcessingText = DemoData.DataProcessingPlaceholder,
                PrivacyPolicyConsentText = DemoData.PrivacyPolicyConsentPlaceholder,
                SelfDepartureText = DemoData.SelfDeparturePlaceholder,
            }), cancellationToken));

        await Step("fakturační údaje", sp => sp.GetRequiredService<IOrganizerBillingService>().UpdateBillingInfoAsync(
            accounts.OrganizerId, organizer, false, Valid(new UpdateBillingInfoRequest
            {
                BillingName = DemoData.OrganizationName,
                ICO = DemoData.Ico,
                Street = DemoData.Street,
                City = DemoData.City,
                PostalCode = DemoData.PostalCode,
                BankAccount = DemoData.BankAccount,
                BankAccountIBAN = DemoData.BankAccountIban,
            }), cancellationToken));

        var events = new Dictionary<DemoEventKey, SeededEvent>();
        foreach (var definition in DemoData.Events)
        {
            events[definition.Key] = await CreateEventAsync(definition, calendar, organizer, cancellationToken);
        }

        foreach (var (name, body) in DemoData.ReplySnippets)
        {
            await Step($"rychlá odpověď {name}", sp => sp.GetRequiredService<IReplySnippetService>()
                .CreateAsync(accounts.OrganizerId, organizer, false, name, body, null, cancellationToken));
        }

        var insurers = await WithScopeAsync(async sp =>
            (await sp.GetRequiredService<IHealthInsuranceCompanyRepository>().GetAllAsync(cancellationToken: cancellationToken))
            .ToDictionary(i => i.Code, i => i.Id));

        var applications = new Dictionary<string, (Guid ApplicationId, Guid? DocumentId)>();
        foreach (var row in DemoData.Applications)
        {
            applications[row.Key] = await SendAsync(row, events[row.Event], calendar, accounts, insurers, cancellationToken);
        }

        var invoices = 0;
        foreach (var row in DemoData.Applications)
        {
            invoices += await DecideAsync(row, applications[row.Key], calendar, organizer, cancellationToken);
        }

        // A parent cancels a place of the full trip, and the organizer offers it to the first who waits.
        foreach (var row in DemoData.Applications.Where(r => r.State == DemoState.Cancelled))
        {
            var parent = ParentOf(row, accounts);
            await Step($"{row.Key}: zrušení", sp => sp.GetRequiredService<IApplicationLifecycleService>()
                .CancelApplicationAsync(applications[row.Key].ApplicationId, parent, false, cancellationToken));
        }

        foreach (var row in DemoData.Applications.Where(r => r.State == DemoState.Offered))
        {
            await Step($"{row.Key}: nabídka místa", sp => sp.GetRequiredService<IWaitlistService>()
                .OfferPlaceAsync(applications[row.Key].ApplicationId, organizer, false, cancellationToken));
        }

        foreach (var row in DemoData.Applications.Where(r => r.ChangeRequest))
        {
            var parent = ParentOf(row, accounts);
            await Step($"{row.Key}: žádost o opravu", sp => sp.GetRequiredService<IApplicationChangeRequestService>().CreateAsync(
                applications[row.Key].ApplicationId, parent, false,
                Valid(new CreateChangeRequestRequest { Note = DemoData.ChangeRequestNote, HealthInsuranceCompanyId = insurers[DemoData.ChangeRequestInsurerCode] }),
                cancellationToken));
        }

        var inbox = await ReceiveMailAsync(accounts.OrganizerId, applications["summer-adam"].ApplicationId, cancellationToken);

        await Step("minulá akce: zavření registrace", sp => sp.GetRequiredService<ICampService>().ToggleRegistrationAsync(
            events[DemoEventKey.Past].CampId, organizer, false, new ToggleRegistrationRequest { IsOpen = false }, cancellationToken));
        await MoveBackAsync(events[DemoEventKey.Past].CampId, applications, calendar, cancellationToken);

        var expectedOverdue = DemoData.Applications.Count(r => r.Invoice == DemoInvoice.Overdue);
        var overdue = await WithScopeAsync(sp => sp.GetRequiredService<IOverdueInvoiceService>().ProcessOverdueInvoicesAsync(cancellationToken));
        if (overdue != expectedOverdue)
        {
            throw new InvalidOperationException($"Demo seed: {overdue} invoices became overdue, {expectedOverdue} expected.");
        }

        var summary = new DemoSeedSummary(
            accounts.Parents.Count + 1, events.Count, applications.Count, invoices, inbox);
        logger.LogInformation(
            "Demo data seeded: {Users} accounts, {Events} events, {Applications} applications, {Invoices} invoices, {InboxMessages} messages in the mailbox",
            summary.Users, summary.Events, summary.Applications, summary.Invoices, summary.InboxMessages);
        return summary;
    }

    // The accounts are verified as a registration with its code would leave them; the organization is what the first-run setup makes, without the own SMTP
    // server (a demo sends nothing out). Its billing details go through the service, which checks the IČO.
    private async Task<Accounts> CreateAccountsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var now = time.GetUtcNow().UtcDateTime;
        // One hash for all: they share the published password, and a hash of the production work factor takes a while.
        var passwordHash = hasher.HashPassword(DemoAccounts.Password);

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

        var organizerUser = NewUser(DemoData.OrganizerEmail, UserRole.Organizer);
        db.Users.Add(organizerUser);
        var parents = new Dictionary<string, Guid>();
        foreach (var family in DemoData.Families)
        {
            var parent = NewUser(family.Email, UserRole.Parent);
            db.Users.Add(parent);
            parents[family.Local] = parent.Id;
        }

        var organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = organizerUser.Id,
            OrganizationName = DemoData.OrganizationName,
            ShortName = DemoData.ShortName,
            ContactEmail = DemoData.OrganizerEmail,
            ContactPhone = DemoData.ContactPhone,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Organizers.Add(organizer);
        await db.SaveChangesAsync(cancellationToken);
        return new Accounts(organizerUser.Id, organizer.Id, parents);
    }

    private async Task<SeededEvent> CreateEventAsync(DemoEvent definition, DemoCalendar calendar, Guid organizer, CancellationToken cancellationToken)
    {
        var (start, end) = calendar.Times(definition.Key, whenMade: true);
        var created = await Step($"akce {definition.Key}", sp => sp.GetRequiredService<ICampService>().CreateCampAsync(organizer, false, Valid(new CreateCampRequest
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
        }), cancellationToken));
        var campId = created.CampId;

        Guid? documentId = null, shirtId = null, tentId = null, pickupId = null;
        if (definition.Key == DemoEventKey.Summer)
        {
            // A document that can come after the application is sent: only some applications bring it at once.
            documentId = (await Step("letní tábor: povinný dokument", sp => sp.GetRequiredService<ICampRequiredDocumentService>().CreateAsync(
                campId, organizer, false, Valid(new CreateRequiredDocumentRequest
                {
                    Name = "Potvrzení o zdravotní způsobilosti",
                    Description = "Vystaví praktický lékař pro děti a dorost, ne starší než rok.",
                    DocumentType = DocumentType.ZdravotniPosudek,
                    SubmissionRequired = false,
                    AllowedFileTypes = ["pdf", "jpg", "png"],
                }), cancellationToken))).Id;
            shirtId = (await Step("letní tábor: velikost trička", sp => sp.GetRequiredService<ICustomFieldService>().CreateAsync(
                campId, organizer, false, Valid(new CreateCustomFieldRequest
                {
                    FieldType = CustomFieldType.Select,
                    Label = "Velikost trička",
                    IsRequired = true,
                    Options = [.. new[] { "128", "140", "152", "164", "S", "M", "L" }.Select((size, i) => new CustomFieldOptionDto { Value = size, Label = size, SortOrder = i })],
                }), cancellationToken))).Id;
            tentId = (await Step("letní tábor: stan", sp => sp.GetRequiredService<ICustomFieldService>().CreateAsync(
                campId, organizer, false, Valid(new CreateCustomFieldRequest
                {
                    FieldType = CustomFieldType.LongText,
                    Label = "S kým chce být dítě ve stanu",
                    SortOrder = 1,
                }), cancellationToken))).Id;
            await Step("letní tábor: odjezd", sp => sp.GetRequiredService<ICampTransportService>().CreateAsync(campId, organizer, false,
                Valid(new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = "Společný autobus", Place = "Autobusové nádraží Jihlava", Time = new TimeOnly(8, 0) }),
                cancellationToken));
            await Step("letní tábor: návrat", sp => sp.GetRequiredService<ICampTransportService>().CreateAsync(campId, organizer, false,
                Valid(new CreateTransportOptionRequest { Direction = TransportDirection.Return, Name = "Společný autobus", Place = "Autobusové nádraží Jihlava", Time = new TimeOnly(14, 30) }),
                cancellationToken));
        }
        else if (definition.Key == DemoEventKey.Science)
        {
            pickupId = (await Step("příměstský tábor: vyzvedávání", sp => sp.GetRequiredService<ICustomFieldService>().CreateAsync(
                campId, organizer, false, Valid(new CreateCustomFieldRequest
                {
                    FieldType = CustomFieldType.ShortText,
                    Label = "Kdo bude dítě vyzvedávat",
                    IsRequired = true,
                }), cancellationToken))).Id;
        }

        if (definition.OpenRegistration)
        {
            await Step($"akce {definition.Key}: otevření registrace", sp => sp.GetRequiredService<ICampService>().ToggleRegistrationAsync(
                campId, organizer, false, new ToggleRegistrationRequest { IsOpen = true }, cancellationToken));
        }

        return new SeededEvent(campId, documentId, shirtId, tentId, pickupId);
    }

    // What the parent does in the wizard: the child, the guardians, then (unless it stays a draft) the consents, the custom fields, the document and the sending.
    private async Task<(Guid ApplicationId, Guid? DocumentId)> SendAsync(
        DemoApplication row,
        SeededEvent seeded,
        DemoCalendar calendar,
        Accounts accounts,
        IReadOnlyDictionary<string, Guid> insurers,
        CancellationToken cancellationToken)
    {
        var definition = DemoData.Event(row.Event);
        var child = DemoData.Child(row.Child);
        var family = DemoData.Family(child.Family);
        var parent = accounts.Parents[family.Local];

        var applicationId = (await Step($"{row.Key}: nová přihláška", sp => sp.GetRequiredService<IApplicationLifecycleService>()
            .CreateApplicationAsync(seeded.CampId, parent, false, cancellationToken))).ApplicationId;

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

        await Step($"{row.Key}: zástupci", sp => sp.GetRequiredService<IGuardianService>().UpsertGuardiansAsync(applicationId, parent, family.Email, Valid(new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = family.FirstName,
                LastName = family.LastName,
                Relationship = family.Relationship,
                Email = family.Email,
                Phone = family.Phone,
                Address = family.Address,
            },
            SecondaryGuardian = family.Second is { } second
                ? new SecondaryGuardianRequest
                {
                    FirstName = second.FirstName,
                    LastName = second.LastName,
                    Relationship = second.Relationship,
                    Email = second.Email,
                    Phone = second.Phone,
                }
                : null,
        }), false, cancellationToken));

        if (row.State == DemoState.Draft)
        {
            return (applicationId, null);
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
            throw new InvalidOperationException($"Demo seed: {row.Key} was sent as {submitted.Status}, {expected} expected.");
        }

        return (applicationId, documentId);
    }

    // What the organizer decides: the document, the status and the invoice. Returns the number of invoices made.
    private async Task<int> DecideAsync(
        DemoApplication row, (Guid ApplicationId, Guid? DocumentId) application, DemoCalendar calendar, Guid organizer, CancellationToken cancellationToken)
    {
        var applicationId = application.ApplicationId;
        if (row.Document is DemoDocument.Approved or DemoDocument.Rejected)
        {
            await Step($"{row.Key}: kontrola dokumentu", sp => sp.GetRequiredService<IApplicationDocumentService>().ReviewDocumentAsync(
                applicationId, application.DocumentId!.Value, organizer, Valid(new ReviewDocumentRequest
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
                .UpdateApplicationStatusAsync(applicationId, organizer, Valid(decision), false, cancellationToken));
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
                .SendInvoiceAsync(invoice.InvoiceId, organizer, false, cancellationToken));
        }

        if (row.Invoice is DemoInvoice.PartiallyPaid or DemoInvoice.Paid)
        {
            var amount = row.Invoice == DemoInvoice.Paid ? invoice.Amount : DemoData.PartialPayment;
            await Step($"{row.Key}: platba", sp => sp.GetRequiredService<IInvoicePaymentService>().RecordManualPaymentAsync(
                invoice.InvoiceId, organizer, amount, past ? calendar.DaysAgo(38) : null, false, cancellationToken));
        }

        return 1;
    }

    // Two messages in the organizer's mailbox, stored as a download from it would store them and processed at once: a reply of a parent to the invoice the
    // demo sent (the thread assigns it to the application) and a message of somebody who is no parent.
    private async Task<int> ReceiveMailAsync(Guid organizerId, Guid invoicedApplicationId, CancellationToken cancellationToken)
    {
        var sent = await WithScopeAsync(sp => sp.GetRequiredService<TabormatDbContext>().ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.ApplicationId == invoicedApplicationId && l.TemplateCode == "invoice_sent" && l.EmailMessageId != null)
            .Select(l => new { l.EmailMessageId, l.Subject })
            .SingleAsync(cancellationToken));
        var parent = DemoData.Family("rodic2");
        var now = time.GetUtcNow();

        var reply = new MimeMessage();
        reply.From.Add(new MailboxAddress($"{parent.FirstName} {parent.LastName}", parent.Email));
        reply.To.Add(new MailboxAddress(DemoData.OrganizationName, DemoData.OrganizerEmail));
        reply.Subject = $"Re: {sent.Subject}";
        reply.MessageId = MimeUtils.GenerateMessageId(DemoAccounts.Domain);
        reply.InReplyTo = $"{sent.EmailMessageId!.Value:N}@{DemoAccounts.Domain}";
        reply.References.Add(reply.InReplyTo);
        reply.Date = now.AddHours(-3);
        reply.Body = new TextPart("plain")
        {
            Text = "Dobrý den,\n\nfakturu jsme dostali, děkujeme. Můžeme ji zaplatit ve dvou splátkách, polovinu teď a zbytek do konce příštího měsíce?\n\n" +
                   $"S pozdravem\n{parent.FirstName} {parent.LastName}",
        };

        var other = new MimeMessage();
        other.From.Add(new MailboxAddress("Srub U Rybníka", "rezervace@srub-u-rybnika.test"));
        other.To.Add(new MailboxAddress(DemoData.OrganizationName, DemoData.OrganizerEmail));
        other.Subject = "Potvrzení rezervace srubu";
        other.MessageId = MimeUtils.GenerateMessageId("srub-u-rybnika.test");
        other.Date = now.AddDays(-1);
        other.Body = new TextPart("plain")
        {
            Text = "Dobrý den,\n\npotvrzujeme rezervaci srubu na víkendovou výpravu. Klíče si prosím vyzvedněte v pátek od 16 hodin u správce. " +
                   "Dřevo na oheň je připravené pod přístřeškem.\n\nS pozdravem\nJiří Malý, Srub U Rybníka",
        };

        await using (var scope = scopes.CreateAsyncScope())
        {
            var writer = scope.ServiceProvider.GetRequiredService<InboundMessageWriter>();
            foreach (var message in new[] { other, reply })
            {
                using var raw = new MemoryStream();
                await message.WriteToAsync(raw, cancellationToken);
                await writer.SaveAsync(
                    new InboundMessageDraft { OrganizerId = organizerId, Source = InboundMessageSource.Imap },
                    new ReadOnlySequence<byte>(raw.ToArray()),
                    inTransaction: null,
                    cancellationToken);
            }
        }

        var processor = await WithScopeAsync(sp => Task.FromResult(sp.GetRequiredService<IInboundMailProcessor>()));
        for (var round = 0; round < 10 && await processor.ProcessPendingAsync(cancellationToken) > 0; round++)
        {
        }

        var stored = await WithScopeAsync(sp => sp.GetRequiredService<TabormatDbContext>().InboundEmails.CountAsync(e => e.OrganizerId == organizerId, cancellationToken));
        if (stored != 2)
        {
            throw new InvalidOperationException($"Demo seed: {stored} messages reached the mailbox, 2 expected.");
        }

        return stored;
    }

    // The past event is moved to its days and every application to the moment it was sent (a minute apart, in the order of the rows, so the order of the
    // waitlist stays the order they were sent in); a draft only to the moment it was started.
    private async Task MoveBackAsync(
        Guid pastCampId, IReadOnlyDictionary<string, (Guid ApplicationId, Guid? DocumentId)> applications, DemoCalendar calendar, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var (start, end) = calendar.Times(DemoEventKey.Past, whenMade: false);
        await db.Camps.Where(c => c.Id == pastCampId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.StartDate, start).SetProperty(c => c.EndDate, end), cancellationToken);

        for (var i = 0; i < DemoData.Applications.Count; i++)
        {
            var row = DemoData.Applications[i];
            var moment = calendar.DaysAgo(row.SubmittedDaysAgo, i);
            DateTime? submittedAt = row.State == DemoState.Draft ? null : moment;
            var createdAt = moment.AddMinutes(-25);
            var id = applications[row.Key].ApplicationId;
            await db.Applications.Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, createdAt).SetProperty(a => a.SubmittedAt, submittedAt), cancellationToken);
        }
    }

    private static Guid ParentOf(DemoApplication row, Accounts accounts) => accounts.Parents[DemoData.Child(row.Child).Family];

    private async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> run)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await run(scope.ServiceProvider);
    }

    private async Task<T> Step<T>(string name, Func<IServiceProvider, Task<(T? Response, string? Error, int StatusCode)>> run)
        where T : class
    {
        await using var scope = scopes.CreateAsyncScope();
        var (response, error, statusCode) = await run(scope.ServiceProvider);
        if (response is null || statusCode is < 200 or > 299)
        {
            throw new InvalidOperationException($"Demo seed failed at the step „{name}“: {statusCode} {error}");
        }

        return response;
    }

    // The validation MVC runs on a request body (data annotations, nested request objects too): the seed calls the services without it.
    private static T Valid<T>(T request) where T : class
    {
        var errors = new List<ValidationResult>();
        Validate(request, errors);
        return errors.Count == 0
            ? request
            : throw new InvalidOperationException($"Demo seed: {typeof(T).Name} is not valid: {string.Join(" ", errors.Select(e => e.ErrorMessage))}");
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
