using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Services;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Domain;

/// <summary>
/// Doménová pravidla, která drží entity a model samy: výchozí stav nově založené entity, seedovaná data a jména
/// enumů ukládaných jako text. Mapování (sloupce, délky, FK) hlídá test migrací (<c>MigrationsTests</c>) a skutečná
/// DB omezení integrační testy nad PostgreSQL (<c>DatabaseConstraintTests</c>); EF InMemory nevynucuje nic z toho.
/// </summary>
[TestFixture]
public class EntityDefaultsAndSeedTests
{
    private static IEnumerable<TestCaseData> NewEntityInitialStates()
    {
        yield return Case("přihláška začíná jako nová", new CampApplication().Status, ApplicationStatus.New);
        yield return Case("faktura začíná jako koncept", new Invoice().Status, InvoiceStatus.Draft);
        yield return Case("faktura je v Kč", new Invoice().Currency, "CZK");
        yield return Case("platba začíná nezaplacená", new Payment().Status, PaymentStatus.Unpaid);
        yield return Case("platba je v Kč", new Payment().Currency, "CZK");
        yield return Case("nahraný dokument čeká na kontrolu", new ApplicationDocument().Status, ApplicationDocumentStatus.PendingReview);
        yield return Case("požadovaný dokument je typu Jiné", new CampRequiredDocument().DocumentType, DocumentType.Jine);
        yield return Case("požadovaný dokument se musí odevzdat", new CampRequiredDocument().SubmissionRequired, true);
        yield return Case("požadovaný dokument přijímá PDF a obrázky", new CampRequiredDocument().AllowedFileTypes, new[] { "pdf", "jpg", "png" });
        yield return Case("fakturační adresa pořadatele je v ČR", new OrganizerBillingInfo().Country, "CZ");
        yield return Case("tábor je v Kč", new Camp().Currency, "CZK");
        yield return Case("tábor má registraci zavřenou, dokud ji pořadatel neotevře", new Camp().IsRegistrationOpen, false);
        yield return Case("plný tábor bere náhradníky, dokud pořadatel čekací listinu nevypne (D-128)", new Camp().AllowWaitlist, true);
        yield return Case("nabídnuté místo je pro rodiče rezervované 3 dny, dokud pořadatel nezvolí jinak (D-129)", new Camp().WaitlistOfferDays, 3);
        yield return Case("nabídka místa začíná jako čekající na odpověď", new WaitlistOffer().Status, WaitlistOfferStatus.Pending);

        static TestCaseData Case(string rule, object? actual, object expected) =>
            new TestCaseData(actual, expected).SetArgDisplayNames(rule);
    }

    [TestCaseSource(nameof(NewEntityInitialStates))]
    public void NewEntity_StartsInItsInitialBusinessState(object? actual, object expected)
    {
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void SeedData_SystemEmailTemplates_AreTheCodesTheApplicationSends()
    {
        var seed = SeedData<EmailTemplate>();

        Assert.That(seed.Select(row => row["Code"]), Is.EquivalentTo(new[]
        {
            "application_confirmed", "application_approved", "application_rejected", "application_pending_completion",
            "application_cancelled", "invoice_sent", "invoice_reminder", "invoice_cancelled", "payment_confirmed",
            "payment_refunded", "document_received", "document_approved", "document_rejected", "document_missing_reminder",
            "password-reset", "team-invitation", "bulk_email",
            // Registration (D-059).
            "email-verification", "registration-existing-account",
            // New e-mail in the mailbox of the organizer (E3a, D-098) and the download of his own mailbox switched off by the platform (B-265, D-103).
            "inbox_new_mail_organizer", "mailbox_download_disabled_organizer",
            // An AI application was connected to the account (D-108).
            "mcp_connection_created",
            // A full event takes the application as a waiting one, and the organizer offers it a place (D-128, D-129).
            "application_waitlisted", "waitlist_offer",
            // An AI application proposed a change and it waits for the user (D-123).
            "mcp_proposal_created",
            // The automatic use of AI proposals was turned on.
            "ai_auto_apply_enabled",
            // A key of the REST API was made.
            "api_key_created"
        }));
        Assert.That(seed.Select(row => row["IsSystem"]), Is.All.EqualTo(true));
        Assert.That(seed.Select(row => row["TextBody"] as string), Is.All.Not.Null.And.Not.Empty);
    }

    // Saving a camp template refuses placeholders the e-mail cannot fill in (O5): the offered variables plus whatever the
    // system template itself uses. Apart from the camp name in the title of the HTML layout (written into every e-mail,
    // also those that do not offer "campName") the system templates use only their offered variables, so the check really
    // is about the offered list; a new exception has to be decided here, not slip in unnoticed.
    [Test]
    public void SeedData_SystemEmailTemplates_UseOnlyTheirOfferedVariables_ApartFromTheCampNameOfTheLayout()
    {
        var outsideTheOffered = SeedData<EmailTemplate>()
            .SelectMany(row => EmailTemplatePlaceholders.Unknown(
                (string[])row["AvailableVariables"]!, (string)row["Subject"]!, (string)row["Body"]!, (string)row["TextBody"]!)
                .Select(placeholder => $"{row["Code"]}: {placeholder}"))
            .ToList();

        Assert.That(outsideTheOffered.Select(found => found[(found.IndexOf(':') + 2)..]).Distinct(),
            Is.SubsetOf(new[] { "{{campName}}" }), string.Join("; ", outsideTheOffered));
    }

    // The header of every seeded e-mail names the organization, never the software: the layout of the e-mails of an event and the one of the account and system
    // e-mails both write {{organizerName}} (the renderer fills in the organization of the instance where the caller has no organizer) and offer it.
    [Test]
    public void SeedData_SystemEmailTemplates_HeaderIsTheNameOfTheOrganization()
    {
        var header = new Regex("<h1[^>]*>(.*?)</h1>", RegexOptions.CultureInvariant);

        var seed = SeedData<EmailTemplate>();

        Assert.Multiple(() =>
        {
            foreach (var row in seed)
            {
                var code = (string)row["Code"]!;
                Assert.That(header.Matches((string)row["Body"]!).Select(m => m.Groups[1].Value), Is.EqualTo(new[] { "{{organizerName}}" }), code);
                Assert.That((string[])row["AvailableVariables"]!, Does.Contain("organizerName"), code);
            }
        });
    }

    // The account e-mails anybody gets (a parent too) come from the organization of the instance: its name is the subject, the title and the end of the text, never the
    // software, and the text says "your account", not "your account in Tabormat". The notices only the organizer gets (its mailbox, the proposals of the AI, a key of
    // the API) speak of "the application" and sign with the organization like the others; no subject and no text names the software. The title of no layout is the
    // software.
    [Test]
    public void SeedData_AccountEmailsOfAnybody_NameTheOrganization_AndNoTitleIsTheSoftware()
    {
        var title = new Regex("<title>(.*?)</title>", RegexOptions.CultureInvariant);
        var seed = SeedData<EmailTemplate>();
        var byCode = seed.ToDictionary(row => (string)row["Code"]!);

        Assert.Multiple(() =>
        {
            foreach (var code in new[] { "password-reset", "team-invitation", "email-verification", "registration-existing-account", "mcp_connection_created" })
            {
                var row = byCode[code];
                Assert.That((string)row["Subject"]!, Does.StartWith("{{organizerName}} – "), code);
                Assert.That(title.Match((string)row["Body"]!).Groups[1].Value, Is.EqualTo("{{organizerName}}"), code);
                Assert.That((string)row["TextBody"]!, Does.EndWith("S pozdravem\n{{organizerName}}"), code);
                Assert.That((string)row["Body"]! + row["TextBody"], Does.Not.Contain("v Tabormatu"), code);
            }

            foreach (var row in seed)
            {
                Assert.That(title.Matches((string)row["Body"]!).Select(m => m.Groups[1].Value), Is.SubsetOf(new[] { "{{campName}}", "{{organizerName}}" }), (string)row["Code"]!);
            }
        });
    }

    // The notices only the organizer gets: the application speaks of itself as "the application", the subject has no brand in front of it and the text part is signed
    // by the organization (the renderer fills in the organization of the instance where the caller passes none), never by the software.
    [Test]
    public void SeedData_NoticesOnlyTheOrganizerGets_DoNotNameTheSoftware()
    {
        var seed = SeedData<EmailTemplate>().ToDictionary(row => (string)row["Code"]!);

        Assert.Multiple(() =>
        {
            foreach (var code in new[] { "inbox_new_mail_organizer", "mailbox_download_disabled_organizer", "mcp_proposal_created", "ai_auto_apply_enabled", "api_key_created" })
            {
                var row = seed[code];
                Assert.That((string)row["Subject"]!, Does.Not.Contain("Tabormat"), code);
                Assert.That((string)row["Body"]! + row["TextBody"], Does.Not.Contain("Tabormat"), code);
                Assert.That((string)row["TextBody"]!, Does.EndWith("S pozdravem\n{{organizerName}}"), code);
            }
        });
    }

    // The layout of the system e-mails (the account e-mails a parent gets included) ends with a footer that does not name the software, and no seeded template names it in
    // its subject or its text either: the brand of the instance is the organization (its name fills {{organizerName}}), "Tabormat" only where the instance has none.
    [Test]
    public void SeedData_NoTemplate_NamesTheSoftware_AndTheSystemLayoutHasANeutralFooter()
    {
        var seed = SeedData<EmailTemplate>();

        Assert.Multiple(() =>
        {
            foreach (var row in seed)
            {
                var code = (string)row["Code"]!;
                Assert.That((string)row["Subject"]! + row["Body"] + row["TextBody"], Does.Not.Contain("Tabormat"), code);
            }

            foreach (var code in new[] { "password-reset", "team-invitation", "email-verification", "registration-existing-account", "inbox_new_mail_organizer", "mailbox_download_disabled_organizer",
                "mcp_connection_created", "mcp_proposal_created", "ai_auto_apply_enabled", "api_key_created" })
            {
                var body = (string)seed.Single(row => (string)row["Code"]! == code)["Body"]!;
                Assert.That(body, Does.Contain(">Tento e-mail byl odeslán automaticky.</p>"), code);
            }
        });
    }

    // B-225: the name of an event cannot be declined and is not always a camp (D-051, D-055). A template therefore never
    // writes "{{campName}}" after a preposition or after the word "tábor" ("přihláška na tábor Víkendová výprava"): the name
    // stands after a dash in the subject, in brackets or after a colon in the text.
    [Test]
    public void SeedData_SystemEmailTemplates_NeverPutTheEventNameAfterAPrepositionOrTheWordCamp()
    {
        var afterWordThatDeclines = new Regex(
            @"(?<!\p{L})(?:na|za|pro|k|ke|o|do|od|v|ve|z|ze|u|po|před|s|se|tábor|táboru|táboře|akci|akce)\s+(?:<strong>)?\{\{campName\}\}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var offending = SeedData<EmailTemplate>()
            .SelectMany(row => new[] { "Subject", "Body", "TextBody" }
                .SelectMany(column => afterWordThatDeclines.Matches((string)row[column]!).Select(m => $"{row["Code"]}.{column}: {m.Value}")))
            .ToList();

        Assert.That(offending, Is.Empty, string.Join("; ", offending));
    }

    // B-229: an event is not always a camp (D-051, D-055), so the text of a template written for parents never says
    // "tábor" in any form ("Před táborem Vám zašleme ..."): it says "akce" or leaves the noun out. The placeholders
    // ({{campName}} is the name the organizer gave the event, whatever it contains) and the name of the platform
    // "Tabormat" are not part of the wording.
    [Test]
    public void SeedData_SystemEmailTemplates_NeverMentionTheWordCampInAnyForm()
    {
        var placeholder = new Regex(@"\{\{[^}]*\}\}", RegexOptions.CultureInvariant);
        var platformName = new Regex("T[áa]bormat", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var wordCamp = new Regex("t[áa]bor", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var offending = SeedData<EmailTemplate>()
            .SelectMany(row => new[] { "Name", "Subject", "Body", "TextBody" }
                .SelectMany(column =>
                {
                    var wording = platformName.Replace(placeholder.Replace((string)row[column]!, ""), "");
                    return wordCamp.Matches(wording).Select(m =>
                        $"{row["Code"]}.{column}: …{wording[Math.Max(0, m.Index - 25)..Math.Min(wording.Length, m.Index + 35)]}…");
                }))
            .ToList();

        Assert.That(offending, Is.Empty, string.Join("; ", offending));
    }

    [Test]
    public void SeedData_HealthInsuranceCompanies_AreTheSevenCzechInsurersByCode()
    {
        var seed = SeedData<HealthInsuranceCompany>();

        Assert.That(seed.ToDictionary(row => (string)row["Code"]!, row => row["Name"]), Is.EquivalentTo(new Dictionary<string, object?>
        {
            ["111"] = "VZP", ["201"] = "VOZP", ["205"] = "ČPZP", ["207"] = "OZP", ["209"] = "ZPŠ", ["211"] = "ZPMV", ["213"] = "RBP"
        }));
        Assert.That(seed.Select(row => row["IsActive"]), Is.All.EqualTo(true));
    }

    // Enumy ukládané jako text: přejmenování nebo smazání členu rozbije už uložená data (řádek nepůjde načíst).
    // Přidání členu nebo změna pořadí jsou bezpečné (ukládá se název členu, ne číslo). Nový enum uložený jako text
    // se musí do tabulky doplnit.
    private static readonly Dictionary<Type, string[]> StringStoredEnums = new()
    {
        [typeof(ApiKeyAccess)] = ["Read", "Write"],
        [typeof(ApplicationStatus)] = ["New", "PendingCompletion", "Approved", "Rejected", "Cancelled", "Waitlisted"],
        [typeof(ApplicationDocumentStatus)] = ["PendingReview", "Approved", "Rejected"],
        [typeof(ApplicationEmailType)] = ["System", "Invoice", "Custom"],
        [typeof(ApplicationFileSource)] = ["InboundEmail", "Organizer"],
        [typeof(CustomFieldType)] = ["ShortText", "LongText", "Number", "Date", "Select", "MultiSelect", "Checkbox", "File"],
        [typeof(DocumentType)] = ["Jine", "ZdravotniPosudek"],
        [typeof(EmailDeliveryStatus)] = ["Unknown", "Queued", "Sent", "SentViaOwnSmtp", "SentViaFallback", "Failed", "Demo"],
        [typeof(EventType)] = ["Camp", "Training", "Other"],
        [typeof(Gender)] = ["Female", "Male", "Other"],
        [typeof(InboundAssignmentSource)] = ["None", "Thread", "Manual"],
        [typeof(InboundMessageSource)] = ["Imap", "Pop3"],
        [typeof(InboundMessageStatus)] = ["Received", "Processing", "Processed", "Duplicate", "Dropped", "Failed"],
        [typeof(InvoiceStatus)] = ["Draft", "Issued", "Sent", "Paid", "Overdue", "Cancelled"],
        [typeof(MailboxProtocol)] = ["Imap", "Pop3"],
        [typeof(MailReplyMode)] = ["ContactEmail", "OwnMailbox"],
        [typeof(McpAuditOutcome)] = ["Ok", "Error", "Rejected"],
        [typeof(McpDocumentKind)] = ["Invoice", "CampPoster"],
        [typeof(McpProposalStatus)] = ["Pending", "Applied", "Discarded"],
        [typeof(McpTokenType)] = ["Code", "Access", "Refresh"],
        [typeof(OAuthClientSource)] = ["Dcr", "Cimd"],
        [typeof(OwnSmtpSecurity)] = ["SslOnConnect", "StartTls"],
        [typeof(PaymentMethod)] = ["BankTransfer", "Manual"],
        [typeof(PaymentStatus)] = ["Unpaid", "Paid", "Refunded"],
        [typeof(Relationship)] = ["Mother", "Father", "Guardian", "Other"],
        [typeof(SenderVerificationStatus)] = ["Unknown", "Verified", "Unverified", "Failed"],
        [typeof(TeamRole)] = ["Leader", "Viewer"],
        [typeof(ParentMailTarget)] = ["Account", "Contact", "AccountCopy"],
        [typeof(UserRole)] = ["Organizer", "Parent", "Admin"],
        [typeof(WaitlistOfferStatus)] = ["Pending", "Accepted", "Declined", "Expired", "Cancelled"],
        [typeof(ChangeActor)] = ["Parent", "Organizer", "Correction"],
        [typeof(ChangeNotificationMode)] = ["Digest", "Immediate", "Off"],
        [typeof(ChangeRequestStatus)] = ["Pending", "Approved", "Rejected", "Withdrawn"],
        [typeof(ConversationStatus)] = ["NeedsReply", "WaitingForParent", "Resolved"],
        [typeof(EarlyPickupStatus)] = ["None", "Requested", "Confirmed"],
        [typeof(TransportDirection)] = ["Outbound", "Return"],
    };

    [Test]
    public void StringStoredEnums_AreAllListed()
    {
        var stored = new IModel[] { NpgsqlModel(new TabormatDbContext(NpgsqlOptions<TabormatDbContext>())) }
            .SelectMany(model => model.GetEntityTypes())
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.GetProviderClrType() == typeof(string))
            .Select(property => Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
            .Where(type => type.IsEnum)
            .Distinct();

        Assert.That(stored, Is.EquivalentTo(StringStoredEnums.Keys));
    }

    private static IEnumerable<TestCaseData> StringStoredEnumCases() =>
        StringStoredEnums.Select(entry => new TestCaseData(entry.Key, entry.Value).SetArgDisplayNames(entry.Key.Name));

    [TestCaseSource(nameof(StringStoredEnumCases))]
    public void StringStoredEnum_KeepsThePersistedMemberNames(Type enumType, string[] persistedNames)
    {
        Assert.That(Enum.GetNames(enumType), Is.SupersetOf(persistedNames));
    }

    private static List<IDictionary<string, object?>> SeedData<TEntity>()
    {
        using var context = new TabormatDbContext(NpgsqlOptions<TabormatDbContext>());
        var model = context.GetService<IDesignTimeModel>().Model;
        return model.FindEntityType(typeof(TEntity))!.GetSeedData().ToList();
    }

    private static IModel NpgsqlModel(DbContext context)
    {
        using (context)
        {
            return context.GetService<IDesignTimeModel>().Model;
        }
    }

    // Model postavený providerem PostgreSQL jako v produkci; k databázi se nepřipojuje.
    private static DbContextOptions<TContext> NpgsqlOptions<TContext>() where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>().UseNpgsql("Host=localhost;Database=model-only").Options;
}
