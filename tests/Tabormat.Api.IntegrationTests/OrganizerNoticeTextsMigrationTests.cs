using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The seeded e-mails stopped naming the software: the migration <c>SystemEmailsWithoutProductName</c> rewrites the notices only the organizer gets (its mailbox, the proposals
/// of the AI, a key of the API) and the footer of the layout every system e-mail has, the account e-mails a parent gets included, in a database that already has the rows.
/// The database is taken back to the migration before it, so the old wording is there to be replaced, and the new words are written out here, not read from the model: the
/// seed of the model alone would pass without the migration.
/// </summary>
public class OrganizerNoticeTextsMigrationTests
{
    private const string Migration = "_SystemEmailsWithoutProductName";

    private static readonly string[] OrganizerNotices =
        ["inbox_new_mail_organizer", "mailbox_download_disabled_organizer", "mcp_proposal_created", "ai_auto_apply_enabled", "api_key_created"];

    // The account e-mails: a parent gets them too, and only their footer changes.
    private static readonly string[] AccountEmails = ["password-reset", "email-verification", "registration-existing-account", "mcp_connection_created"];

    private const string OldFooter = "Tento e-mail byl odeslán automaticky systémem Tabormat.</p>";
    private const string NewFooter = "Tento e-mail byl odeslán automaticky.</p>";

    private IsolatedDatabase _database = null!;
    private TabormatDbContext _db = null!;

    [SetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("notice_texts");
        _db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>().UseNpgsql(_database.ConnectionString).Options);
        await _db.Database.MigrateAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _db.DisposeAsync();
        await _database.DisposeAsync();
    }

    private async Task<Dictionary<string, EmailTemplate>> TemplatesAsync()
    {
        _db.ChangeTracker.Clear();
        return await _db.EmailTemplates.AsNoTracking().ToDictionaryAsync(t => t.Code);
    }

    [Test]
    public async Task TheMigration_ReplacesTheWordingOfTheNoticesOfTheOrganizer_AndTheFooterOfTheSystemLayout_AndNothingElse()
    {
        var all = _db.Database.GetMigrations().ToList();
        var index = all.FindIndex(m => m.EndsWith(Migration, StringComparison.Ordinal));
        Assert.That(index, Is.GreaterThan(0), "the migration exists and is not the first one");

        await _db.GetService<IMigrator>().MigrateAsync(all[index - 1]);
        var before = await TemplatesAsync();
        Assert.Multiple(() =>
        {
            Assert.That(before["inbox_new_mail_organizer"].Subject, Is.EqualTo("Tabormat – ve schránce je nová pošta"));
            Assert.That(before["mailbox_download_disabled_organizer"].Subject, Is.EqualTo("Tabormat – vypnuli jsme stahování pošty z vaší schránky"));
            Assert.That(before["mcp_proposal_created"].Subject, Is.EqualTo("Tabormat – AI asistent navrhla změnu"));
            Assert.That(before["ai_auto_apply_enabled"].Subject, Is.EqualTo("Tabormat – návrhy AI se teď použijí automaticky"));
            Assert.That(before["api_key_created"].Subject, Is.EqualTo("Tabormat – vznikl nový klíč API"));
            foreach (var code in OrganizerNotices.Concat(AccountEmails))
            {
                Assert.That(before[code].Body, Does.Contain(OldFooter), $"{code}: the footer names the software before the migration");
            }
        });

        await _db.GetService<IMigrator>().MigrateAsync(all[index]);
        var after = await TemplatesAsync();
        Assert.That(after.Keys, Is.EquivalentTo(before.Keys), "the migration neither adds nor removes templates");

        Assert.Multiple(() =>
        {
            Assert.That(after["inbox_new_mail_organizer"].Subject, Is.EqualTo("Ve schránce je nová pošta"));
            Assert.That(after["inbox_new_mail_organizer"].TextBody,
                Does.Contain("do schránky pořadatele {{organizerName}} v aplikaci přišla nová pošta. Nepřečtených zpráv: {{unreadCount}}."));
            Assert.That(after["inbox_new_mail_organizer"].Body, Does.Contain("<strong>{{organizerName}}</strong> v aplikaci přišla nová pošta."));

            Assert.That(after["mailbox_download_disabled_organizer"].Subject, Is.EqualTo("Vypnuli jsme stahování pošty z vaší schránky"));
            Assert.That(after["mailbox_download_disabled_organizer"].TextBody,
                Does.Contain("Aplikace vypnula stahování pošty z vaší vlastní schránky u pořadatele {{organizerName}}").And.Contain("se v aplikaci neobjeví."));
            Assert.That(after["mailbox_download_disabled_organizer"].Body, Does.Contain(">Aplikace vypnula stahování pošty").And.Contain("se v aplikaci neobjeví."));

            Assert.That(after["mcp_proposal_created"].Subject, Is.EqualTo("AI asistent navrhl změnu"));
            Assert.That(after["mcp_proposal_created"].TextBody, Does.Contain("AI aplikace {{clientName}} navrhla změnu. Návrhů, které čekají na vaše rozhodnutí: {{pendingCount}}."));

            Assert.That(after["ai_auto_apply_enabled"].Subject, Is.EqualTo("Návrhy AI se teď použijí automaticky"));
            Assert.That(after["ai_auto_apply_enabled"].TextBody, Does.Contain("ve vaší aplikaci se zapnulo automatické použití návrhů AI ({{enabledAt}})."));

            Assert.That(after["api_key_created"].Subject, Is.EqualTo("Vznikl nový klíč API"));
            Assert.That(after["api_key_created"].TextBody, Does.Contain("ve vaší aplikaci vznikl klíč API {{keyName}} ({{createdAt}})."));

            foreach (var code in OrganizerNotices)
            {
                Assert.That(after[code].TextBody, Does.EndWith("S pozdravem\n{{organizerName}}"), code);
            }

            // The account e-mails a parent gets: the footer loses the software, the subject, the title and the text stay as they were.
            foreach (var code in AccountEmails)
            {
                Assert.That(after[code].Body, Does.Contain(NewFooter).And.Not.Contain("Tabormat").And.Contain("<title>{{organizerName}}</title>"), code);
                Assert.That(after[code].Body, Is.EqualTo(before[code].Body.Replace(OldFooter, NewFooter)), $"{code}: only the footer changes");
                Assert.That(after[code].Subject, Is.EqualTo(before[code].Subject), $"{code}: the subject stays");
                Assert.That(after[code].TextBody, Is.EqualTo(before[code].TextBody), $"{code}: the text part stays");
            }

            foreach (var code in OrganizerNotices.Concat(AccountEmails))
            {
                Assert.That(after[code].Body, Does.Contain(NewFooter), code);
                Assert.That(after[code].Subject + after[code].Body + after[code].TextBody, Does.Not.Contain("Tabormat"), code);
                Assert.That(after[code].AvailableVariables, Is.EqualTo(before[code].AvailableVariables), $"{code}: the variables of the template stay");
            }

            var changed = after.Keys.Where(code => (after[code].Subject, after[code].Body, after[code].TextBody) != (before[code].Subject, before[code].Body, before[code].TextBody));
            Assert.That(changed, Is.EquivalentTo(OrganizerNotices.Concat(AccountEmails)), "no other template is touched");
        });
    }
}
