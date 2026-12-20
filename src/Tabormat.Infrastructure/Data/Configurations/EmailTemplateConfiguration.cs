using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class EmailTemplateConfiguration : IEntityTypeConfiguration<EmailTemplate>
{
    public void Configure(EntityTypeBuilder<EmailTemplate> builder)
    {
        builder.ToTable("EmailTemplates");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Code)
            .IsRequired()
            .HasMaxLength(100);

        builder.HasIndex(e => e.Code)
            .IsUnique();

        builder.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(e => e.Subject)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(e => e.Body)
            .IsRequired()
            .HasMaxLength(10000);

        builder.Property(e => e.TextBody)
            .IsRequired()
            .HasMaxLength(10000);

        builder.Property(e => e.AvailableVariables)
            .IsRequired();

        builder.Property(e => e.IsSystem)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        builder.Property(e => e.UpdatedAt)
            .IsRequired();

        SeedSystemTemplates(builder);
    }

    /// <summary>
    /// Wraps email content in a responsive HTML layout with organizer branding header and the signature of the organizer as its footer (D-107).
    /// Compatible with Gmail, Outlook, and Apple Mail (table-based, inline styles).
    /// </summary>
    private static string WrapInHtmlLayout(string contentHtml)
    {
        return "<!DOCTYPE html>" +
            "<html lang=\"cs\">" +
            "<head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\">" +
            "<title>{{campName}}</title></head>" +
            "<body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\">" +
            "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\">" +
            "<tr><td align=\"center\" style=\"padding:24px 16px;\">" +
            "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\">" +
            // Header
            "<tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\">" +
            "<h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1>" +
            "</td></tr>" +
            // Content
            "<tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\">" +
            contentHtml +
            "</td></tr>" +
            // The signature of the organizer (D-107): the saved one or the default from the profile, with the block of the event above it.
            "<tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr>" +
            "</table>" +
            "</td></tr></table>" +
            "</body></html>";
    }

    /// <summary>
    /// Wraps email content in a responsive HTML layout of the account and system e-mails (no event, no signature).
    /// Used for system-level emails like password reset. The title and the header name the organization: the caller's
    /// <c>{{organizerName}}</c>, otherwise the renderer fills in the brand of the instance.
    /// </summary>
    private static string WrapInSystemHtmlLayout(string contentHtml)
    {
        return "<!DOCTYPE html>" +
            "<html lang=\"cs\">" +
            "<head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\">" +
            "<title>{{organizerName}}</title></head>" +
            "<body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\">" +
            "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\">" +
            "<tr><td align=\"center\" style=\"padding:24px 16px;\">" +
            "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\">" +
            // Header
            "<tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\">" +
            "<h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1>" +
            "</td></tr>" +
            // Content
            "<tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\">" +
            contentHtml +
            "</td></tr>" +
            // Footer
            "<tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\">" +
            "<p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky.</p>" +
            "</td></tr>" +
            "</table>" +
            "</td></tr></table>" +
            "</body></html>";
    }

    private static string ResetPasswordButton()
    {
        return "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\">" +
            "<tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\">" +
            "<a href=\"{{resetLink}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Nastavit nové heslo</a>" +
            "</td></tr></table>";
    }

    private static string SystemLinkButton(string variable, string label)
    {
        return "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\">" +
            "<tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\">" +
            "<a href=\"{{" + variable + "}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">" + label + "</a>" +
            "</td></tr></table>";
    }

    private static string ApplicationLinkButton(string label = "Zobrazit přihlášku")
    {
        return "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\">" +
            "<tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\">" +
            "<a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">" + label + "</a>" +
            "</td></tr></table>";
    }

    private static void SeedSystemTemplates(EntityTypeBuilder<EmailTemplate> builder)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        builder.HasData(
            // 1. application_confirmed
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000001"),
                Code = "application_confirmed",
                Name = "Potvrzení přijetí přihlášky",
                Subject = "Přihláška přijata ke zpracování – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">rádi Vám potvrzujeme, že přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, " +
                    "{{campTerm}}) byla úspěšně přijata a <strong>čeká na schválení pořadatelem</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Jakmile pořadatel Vaši přihlášku posoudí, budeme Vás informovat e-mailem o výsledku. Aktuální stav přihlášky můžete kdykoli zkontrolovat kliknutím na tlačítko níže.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0 0 4px 0;\">Děkujeme za Vaši důvěru a těšíme se na Vaše dítě!</p>" +
                    "<p style=\"margin:0;\">S přátelským pozdravem</p>"),
                TextBody = "Dobrý den,\n\nrádi Vám potvrzujeme, že přihláška dítěte {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}) byla úspěšně přijata a čeká na schválení pořadatelem.\n\nJakmile pořadatel Vaši přihlášku posoudí, budeme Vás informovat e-mailem o výsledku. Aktuální stav přihlášky můžete zkontrolovat na:\n{{parentApplicationUrl}}\n\nDěkujeme za Vaši důvěru a těšíme se na Vaše dítě!\n\nS přátelským pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "campParentInfo", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 2. application_approved
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000002"),
                Code = "application_approved",
                Name = "Schválení přihlášky",
                Subject = "Přihláška schválena – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">máme radost, že Vám můžeme oznámit schválení přihlášky dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, " +
                    "{{campTerm}}).</p>" +
                    "<p style=\"margin:0 0 16px 0;\">{{paymentNote}}</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0 0 4px 0;\">Těšíme se na setkání!</p>" +
                    "<p style=\"margin:0;\">S přátelským pozdravem</p>"),
                TextBody = "Dobrý den,\n\nmáme radost, že Vám můžeme oznámit schválení přihlášky dítěte {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}).\n\n{{paymentNote}}\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nTěšíme se na setkání!\n\nS přátelským pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "campParentInfo", "paymentNote", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 3. application_rejected
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000003"),
                Code = "application_rejected",
                Name = "Zamítnutí přihlášky",
                Subject = "Přihláška zamítnuta – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">s lítostí Vám oznamujeme, že přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) byla zamítnuta.</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef2f2;border-left:4px solid #ef4444;border-radius:0 6px 6px 0;color:#991b1b;\"><strong>Důvod zamítnutí:</strong> {{rejectionReason}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Pokud máte jakékoli dotazy nebo se domníváte, že došlo k omylu, neváhejte nás kontaktovat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\ns lítostí Vám oznamujeme, že přihláška dítěte {{childName}} {{childSurname}} ({{campName}}) byla zamítnuta.\n\nDůvod zamítnutí: {{rejectionReason}}\n\nPokud máte jakékoli dotazy nebo se domníváte, že došlo k omylu, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "rejectionReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 4. application_pending_completion
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000004"),
                Code = "application_pending_completion",
                Name = "Čekání na doplnění přihlášky",
                Subject = "Přihláška k doplnění – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) vyžaduje doplnění informací, aby mohla být zpracována.</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\"><strong>Zpráva od pořadatele:</strong><br>{{completionMessage}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Klikněte prosím na tlačítko níže, zkontrolujte přihlášku a doplňte potřebné údaje či dokumenty.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0 0 4px 0;\">Děkujeme za spolupráci.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\npřihláška dítěte {{childName}} {{childSurname}} ({{campName}}) vyžaduje doplnění informací, aby mohla být zpracována.\n\nZpráva od pořadatele:\n{{completionMessage}}\n\nZkontrolujte prosím přihlášku a doplňte potřebné údaje či dokumenty:\n{{parentApplicationUrl}}\n\nDěkujeme za spolupráci.\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "completionMessage", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 5. invoice_sent
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000005"),
                Code = "invoice_sent",
                Name = "Odeslání faktury",
                Subject = "Faktura – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">zasíláme Vám fakturu za účast dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>). Faktura je přiložena k tomuto e-mailu.</p>" +
                    "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\">" +
                    "<tr style=\"background-color:#f8f9fa;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Částka k úhradě</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;\">{{amount}}&nbsp;Kč</td></tr>" +
                    "<tr><td style=\"padding:10px 16px;color:#6b7280;border-top:1px solid #e5e7eb;\">Datum splatnosti</td><td style=\"padding:10px 16px;font-weight:600;border-top:1px solid #e5e7eb;\">{{dueDate}}</td></tr>" +
                    "</table>" +
                    "<p style=\"margin:0 0 16px 0;\">Prosíme o uhrazení faktury do data splatnosti. Pokud jste platbu již provedli, považujte tento e-mail za bezpředmětný.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nzasíláme Vám fakturu za účast dítěte {{childName}} {{childSurname}} ({{campName}}). Faktura je přiložena k tomuto e-mailu.\n\nČástka k úhradě: {{amount}} Kč\nDatum splatnosti: {{dueDate}}\n\nProsíme o uhrazení faktury do data splatnosti. Pokud jste platbu již provedli, považujte tento e-mail za bezpředmětný.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "amount", "dueDate", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 6. invoice_reminder
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000006"),
                Code = "invoice_reminder",
                Name = "Upomínka k faktuře",
                Subject = "Upomínka k faktuře – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">dovolujeme si Vás upozornit, že faktura pro dítě <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) dosud nebyla uhrazena.</p>" +
                    "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\">" +
                    "<tr style=\"background-color:#fef2f2;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Dlužná částka</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;color:#dc2626;\">{{amount}}&nbsp;Kč</td></tr>" +
                    "<tr><td style=\"padding:10px 16px;color:#6b7280;border-top:1px solid #e5e7eb;\">Datum splatnosti</td><td style=\"padding:10px 16px;font-weight:600;border-top:1px solid #e5e7eb;color:#dc2626;\">{{dueDate}}</td></tr>" +
                    "</table>" +
                    "<p style=\"margin:0 0 16px 0;\">Prosíme o co nejrychlejší úhradu. Pokud jste platbu mezitím zaslali, děkujeme a tento e-mail prosím ignorujte.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\ndovolujeme si Vás upozornit, že faktura pro dítě {{childName}} {{childSurname}} ({{campName}}) dosud nebyla uhrazena.\n\nDlužná částka: {{amount}} Kč\nDatum splatnosti: {{dueDate}}\n\nProsíme o co nejrychlejší úhradu. Pokud jste platbu mezitím zaslali, děkujeme a tento e-mail prosím ignorujte.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "amount", "dueDate", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 7. payment_confirmed
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000007"),
                Code = "payment_confirmed",
                Name = "Potvrzení platby",
                Subject = "Platba přijata – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">potvrzujeme přijetí Vaší platby za účast dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>).</p>" +
                    "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\">" +
                    "<tr style=\"background-color:#f0fdf4;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Uhrazená částka</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;color:#16a34a;\">{{amount}}&nbsp;Kč</td></tr>" +
                    "</table>" +
                    "<p style=\"margin:0 0 16px 0;\">Děkujeme! Před začátkem akce Vám zašleme pokyny k nástupu a další praktické informace.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S přátelským pozdravem</p>"),
                TextBody = "Dobrý den,\n\npotvrzujeme přijetí Vaší platby za účast dítěte {{childName}} {{childSurname}} ({{campName}}).\n\nUhrazená částka: {{amount}} Kč\n\nDěkujeme! Před začátkem akce Vám zašleme pokyny k nástupu a další praktické informace.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS přátelským pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "amount", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 8. document_approved
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000008"),
                Code = "document_approved",
                Name = "Schválení dokumentu",
                Subject = "Dokument schválen – {{documentName}} ({{campName}})",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">rádi Vám oznamujeme, že dokument &bdquo;<strong>{{documentName}}</strong>&ldquo; přiložený k přihlášce dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) byl zkontrolován a <strong style=\"color:#16a34a;\">schválen</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">S tímto dokumentem není třeba nic dalšího řešit.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nrádi Vám oznamujeme, že dokument \"{{documentName}}\" přiložený k přihlášce dítěte {{childName}} {{childSurname}} ({{campName}}) byl zkontrolován a schválen.\n\nS tímto dokumentem není třeba nic dalšího řešit.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "documentName", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 9. document_rejected
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000009"),
                Code = "document_rejected",
                Name = "Zamítnutí dokumentu",
                Subject = "Dokument je potřeba opravit – {{documentName}} ({{campName}})",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">dokument &bdquo;<strong>{{documentName}}</strong>&ldquo; přiložený k přihlášce dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) bohužel <strong style=\"color:#dc2626;\">nesplnil požadavky</strong> a nebyl schválen.</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef2f2;border-left:4px solid #ef4444;border-radius:0 6px 6px 0;color:#991b1b;\"><strong>Důvod:</strong> {{rejectionReason}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Prosíme, nahrajte opravený dokument co nejdříve, abychom mohli přihlášku zpracovat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\ndokument \"{{documentName}}\" přiložený k přihlášce dítěte {{childName}} {{childSurname}} ({{campName}}) bohužel nesplnil požadavky a nebyl schválen.\n\nDůvod: {{rejectionReason}}\n\nProsíme, nahrajte opravený dokument co nejdříve, abychom mohli přihlášku zpracovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "documentName", "rejectionReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // document_received (D-139): the parent's document arrived and waits for the review
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000050"),
                Code = "document_received",
                Name = "Přijetí dokumentu",
                Subject = "Dokument přijat – {{documentName}} ({{campName}})",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">potvrzujeme, že jsme přijali dokument &bdquo;<strong>{{documentName}}</strong>&ldquo; k přihlášce dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>).</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Teď ho zkontrolujeme a dáme Vám vědět, jestli je v pořádku. Zatím není třeba nic dalšího dělat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\npotvrzujeme, že jsme přijali dokument \"{{documentName}}\" k přihlášce dítěte {{childName}} {{childSurname}} ({{campName}}).\n\nTeď ho zkontrolujeme a dáme Vám vědět, jestli je v pořádku. Zatím není třeba nic dalšího dělat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "documentName", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // document_missing_reminder (D-142): the organizer urges the parents of the applications that miss a document; {{missingItems}} is the list of each parent's own (HTML by contract)
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000051"),
                Code = "document_missing_reminder",
                Name = "Urgence chybějícího dokumentu",
                Subject = "Chybí dokumenty k přihlášce – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">k přihlášce nám ještě chybí dokumenty. Akce: <strong>{{campName}}</strong> ({{campTerm}}), dítě: <strong>{{childName}}</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\">{{missingItems}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Prosíme, nahrajte je co nejdříve v přihlášce, abychom ji mohli zpracovat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nk přihlášce nám ještě chybí dokumenty. Akce: {{campName}} ({{campTerm}}), dítě: {{childName}}.\n\n{{missingItems}}\n\nProsíme, nahrajte je co nejdříve v přihlášce, abychom ji mohli zpracovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "guardianName", "campName", "campTerm", "missingItems", "organizerName", "organizerEmail", "organizerPhone", "signature", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 11. application_cancelled
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-00000000000d"),
                Code = "application_cancelled",
                Name = "Zrušení přihlášky",
                Subject = "Přihláška zrušena – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">potvrzujeme, že přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) byla <strong>zrušena</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Pokud ke zrušení došlo omylem nebo máte jakékoli dotazy, neváhejte nás kontaktovat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\npotvrzujeme, že přihláška dítěte {{childName}} {{childSurname}} ({{campName}}) byla zrušena.\n\nPokud ke zrušení došlo omylem nebo máte jakékoli dotazy, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 12. invoice_cancelled
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-00000000000e"),
                Code = "invoice_cancelled",
                Name = "Storno faktury",
                Subject = "Faktura stornována – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">oznamujeme Vám, že faktura (<strong>{{campName}}</strong>) byla <strong>stornována</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\"><strong>Důvod storna:</strong> {{cancelReason}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Pokud máte jakékoli dotazy, neváhejte nás kontaktovat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\noznamujeme Vám, že faktura ({{campName}}) byla stornována.\n\nDůvod storna: {{cancelReason}}\n\nPokud máte jakékoli dotazy, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "campName", "cancelReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 13. payment_refunded
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-00000000000f"),
                Code = "payment_refunded",
                Name = "Vrácení platby",
                Subject = "Platba vrácena – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">oznamujeme Vám, že Vaše platba (<strong>{{campName}}</strong>) byla <strong>vrácena</strong>.</p>" +
                    "<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\">" +
                    "<tr style=\"background-color:#fef2f2;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Vrácená částka</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;\">{{amount}}&nbsp;{{currency}}</td></tr>" +
                    "</table>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\"><strong>Důvod vrácení:</strong> {{refundReason}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Pokud máte jakékoli dotazy, neváhejte nás kontaktovat.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\noznamujeme Vám, že Vaše platba ({{campName}}) byla vrácena.\n\nVrácená částka: {{amount}} {{currency}}\nDůvod vrácení: {{refundReason}}\n\nPokud máte jakékoli dotazy, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "campName", "amount", "currency", "refundReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 14. bulk_email
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000010"),
                Code = "bulk_email",
                Name = "Hromadný e-mail",
                Subject = "{{subject}}",
                Body = WrapInHtmlLayout(
                    "{{body}}"),
                TextBody = "{{body}}\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "subject", "body", "organizerName", "organizerEmail", "organizerPhone", "signature" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 15. password-reset (styled HTML)
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-00000000000c"),
                Code = "password-reset",
                Name = "Reset hesla",
                Subject = "{{organizerName}} – žádost o reset hesla",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">obdrželi jsme žádost o obnovení hesla pro účet <strong>{{email}}</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Pro nastavení nového hesla klikněte na tlačítko níže:</p>" +
                    ResetPasswordButton() +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;font-size:13px;\">" +
                    "<strong>Upozornění:</strong> Odkaz je platný po dobu 24 hodin. Po uplynutí této doby bude nutné požádat o reset hesla znovu.</p>" +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste o reset hesla nežádali, tento e-mail můžete ignorovat. Vaše heslo zůstane beze změny.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nobdrželi jsme žádost o obnovení hesla pro účet {{email}}.\n\nPro nastavení nového hesla použijte následující odkaz:\n{{resetLink}}\n\nUpozornění: Odkaz je platný po dobu 24 hodin. Po uplynutí této doby bude nutné požádat o reset hesla znovu.\n\nPokud jste o reset hesla nežádali, tento e-mail můžete ignorovat. Vaše heslo zůstane beze změny.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "resetLink", "email", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 16. email-verification: the code of a new account (D-059). The code is in the body only, never in the
            // subject (subjects are logged).
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000011"),
                Code = "email-verification",
                Name = "Ověření e-mailu",
                Subject = "{{organizerName}} – ověřte svůj e-mail",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">pro dokončení registrace účtu <strong>{{email}}</strong> zadejte na stránce registrace tento ověřovací kód:</p>" +
                    "<p style=\"margin:0 0 16px 0;text-align:center;font-size:28px;font-weight:700;letter-spacing:6px;color:#1e3a5f;\">{{code}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Nebo klikněte na tlačítko, tím e-mail ověříte a přihlásíte se:</p>" +
                    SystemLinkButton("verifyLink", "Ověřit e-mail a přihlásit se") +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;font-size:13px;\">" +
                    "<strong>Upozornění:</strong> Kód platí {{validMinutes}} minut. Potom si na stránce registrace nebo přihlášení pošlete nový.</p>" +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste se neregistrovali, e-mail ignorujte a kód nikam nezadávejte. Bez ověření se k účtu nikdo nepřihlásí.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\npro dokončení registrace účtu {{email}} zadejte na stránce registrace tento ověřovací kód:\n\n{{code}}\n\nNebo otevřete tento odkaz, tím e-mail ověříte a přihlásíte se:\n{{verifyLink}}\n\nUpozornění: Kód platí {{validMinutes}} minut. Potom si na stránce registrace nebo přihlášení pošlete nový.\n\nPokud jste se neregistrovali, e-mail ignorujte a kód nikam nezadávejte. Bez ověření se k účtu nikdo nepřihlásí.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "code", "verifyLink", "email", "validMinutes", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 17. registration-existing-account: a registration with an e-mail that already has an account (D-059);
            // the registration answers the same as for a new e-mail and only this e-mail tells the owner.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000012"),
                Code = "registration-existing-account",
                Name = "Registrace existujícího účtu",
                Subject = "{{organizerName}} – účet s tímto e-mailem už máte",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">někdo, pravděpodobně vy, se právě registroval s adresou <strong>{{email}}</strong>. Účet s touto adresou už máte, nový proto nevznikl.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Přihlaste se ke svému účtu:</p>" +
                    SystemLinkButton("loginLink", "Přihlásit se") +
                    "<p style=\"margin:0 0 16px 0;\">Heslo si nepamatujete? Nastavte si nové: <a href=\"{{forgotPasswordLink}}\" style=\"color:#1e3a5f;\">Zapomenuté heslo</a>.</p>" +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste se neregistrovali, e-mail ignorujte. Váš účet ani heslo se nezměnily.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nněkdo, pravděpodobně vy, se právě registroval s adresou {{email}}. Účet s touto adresou už máte, nový proto nevznikl.\n\nPřihlaste se ke svému účtu:\n{{loginLink}}\n\nHeslo si nepamatujete? Nastavte si nové:\n{{forgotPasswordLink}}\n\nPokud jste se neregistrovali, e-mail ignorujte. Váš účet ani heslo se nezměnily.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "email", "loginLink", "forgotPasswordLink", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 18. inbox_new_mail_organizer: the organizer's mailbox has new mail (D-098). An account e-mail to the organizer's contact
            // address, without anything of the message (a sender or a subject would travel through the organizer's own mail provider).
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000013"),
                Code = "inbox_new_mail_organizer",
                Name = "Nová pošta ve schránce pořadatele",
                Subject = "Ve schránce je nová pošta",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">do schránky pořadatele <strong>{{organizerName}}</strong> v aplikaci přišla nová pošta. Nepřečtených zpráv: <strong>{{unreadCount}}</strong>.</p>" +
                    SystemLinkButton("inboxUrl", "Otevřít schránku") +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Obsah zpráv e-mailem neposíláme. Upozornění chodí nejvýš jednou za 30 minut a vypnete ho v <a href=\"{{settingsUrl}}\" style=\"color:#1e3a5f;\">nastavení pošty</a>.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\ndo schránky pořadatele {{organizerName}} v aplikaci přišla nová pošta. Nepřečtených zpráv: {{unreadCount}}.\n\nOtevřít schránku:\n{{inboxUrl}}\n\nObsah zpráv e-mailem neposíláme. Upozornění chodí nejvýš jednou za 30 minut a vypnete ho v nastavení pošty:\n{{settingsUrl}}\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "organizerName", "unreadCount", "inboxUrl", "settingsUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 19. mailbox_download_disabled_organizer: the platform switched off the download of the organizer's own mailbox after the tenth failure in a
            // row (B-265, D-103). An account e-mail to the organizer's contact address with the kind of the failure and the way to the settings of the mail;
            // nothing of the organizer's server, user or password and of what the server answered.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000014"),
                Code = "mailbox_download_disabled_organizer",
                Name = "Vypnuté stahování pošty ze schránky pořadatele",
                Subject = "Vypnuli jsme stahování pošty z vaší schránky",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Aplikace vypnula stahování pošty z vaší vlastní schránky u pořadatele <strong>{{organizerName}}</strong>, protože stahování opakovaně po sobě selhalo. Poslední chyba: <strong>{{failureTitle}}</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">{{failureAdvice}}</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Dokud stahování nezapnete znovu, nová pošta z této schránky se v aplikaci neobjeví.</p>" +
                    SystemLinkButton("settingsUrl", "Otevřít nastavení pošty") +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Po opravě zapněte stahování tlačítkem „Zapnout stahování znovu“. Přihlašovací údaje ani obsah schránky e-mailem neposíláme a tento e-mail chodí jen jednou, když stahování vypneme.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nAplikace vypnula stahování pošty z vaší vlastní schránky u pořadatele {{organizerName}}, protože stahování opakovaně po sobě selhalo. Poslední chyba: {{failureTitle}}.\n\n{{failureAdvice}}\n\nDokud stahování nezapnete znovu, nová pošta z této schránky se v aplikaci neobjeví.\n\nOtevřít nastavení pošty:\n{{settingsUrl}}\n\nPo opravě zapněte stahování tlačítkem „Zapnout stahování znovu“. Přihlašovací údaje ani obsah schránky e-mailem neposíláme a tento e-mail chodí jen jednou, když stahování vypneme.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "organizerName", "failureTitle", "failureAdvice", "settingsUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 20. mcp_connection_created: an AI application was connected to the account (D-108). An account e-mail to the sign-in address of the user, sent when
            // the client has exchanged the code, so a connection made with a stolen session does not stay unnoticed. Says which application, what it may do, when,
            // what is known about it (verified, where its data came from, where the code went, until when the connection lasts: variables of their own since
            // D-120) and where to disconnect it; nothing of any token.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000015"),
                Code = "mcp_connection_created",
                Name = "Nová připojená AI aplikace",
                Subject = "{{organizerName}} – k vašemu účtu se připojila AI aplikace",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">k vašemu účtu se připojila AI aplikace <strong>{{clientName}}</strong> s oprávněním <strong>{{access}}</strong> ({{connectedAt}}).</p>" +
                    "<p style=\"margin:0 0 16px 0;\">O aplikaci víme: je <strong>{{verified}}</strong> a {{source}}. Po vašem souhlasu se vrátila na <strong>{{returnHost}}</strong>. Připojení platí do <strong>{{validUntil}}</strong>, pak je třeba aplikaci připojit znovu.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Aplikace může s vaším účtem pracovat v rozsahu tohoto oprávnění, dokud ji neodpojíte.</p>" +
                    SystemLinkButton("manageUrl", "Zobrazit připojené aplikace") +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste aplikaci nepřipojili vy, odpojte ji hned v přehledu připojených aplikací a změňte si heslo (změna hesla odpojí všechny aplikace). Tento e-mail chodí při každém novém připojení.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nk vašemu účtu se připojila AI aplikace {{clientName}} s oprávněním {{access}} ({{connectedAt}}).\n\nO aplikaci víme: je {{verified}} a {{source}}. Po vašem souhlasu se vrátila na {{returnHost}}. Připojení platí do {{validUntil}}, pak je třeba aplikaci připojit znovu.\n\nAplikace může s vaším účtem pracovat v rozsahu tohoto oprávnění, dokud ji neodpojíte.\n\nZobrazit připojené aplikace:\n{{manageUrl}}\n\nPokud jste aplikaci nepřipojili vy, odpojte ji hned v přehledu připojených aplikací a změňte si heslo (změna hesla odpojí všechny aplikace). Tento e-mail chodí při každém novém připojení.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "clientName", "access", "connectedAt", "verified", "source", "returnHost", "validUntil", "manageUrl", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 21. application_waitlisted: the application of a full event was taken as a waiting one (D-128). The parent reads the place in the line and what comes next;
            // an organizer edits it for the event as every e-mail of the parent, and the signature of the organizer closes it (D-107).
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000040"),
                Code = "application_waitlisted",
                Name = "Přihláška náhradníka",
                Subject = "Jste náhradník – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, {{campTerm}}) byla přijata, " +
                    "ale všechna místa jsou zatím obsazená, nebo na volná čekají dřívější náhradníci. Zařadili jsme Vás mezi <strong>náhradníky</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#eff6ff;border-left:4px solid #3b82f6;border-radius:0 6px 6px 0;color:#1e3a8a;\"><strong>Vaše pořadí: {{waitlistPosition}}</strong></p>" +
                    "<p style=\"margin:0 0 16px 0;\">Náhradník místo nedrží. Uvolní-li se místo, pořadatel Vám ho nabídne e-mailem a bude pro Vás po uvedenou dobu rezervované; stačí ho přijmout v přihlášce. " +
                    "Pořadí i stav přihlášky můžete kdykoli zkontrolovat kliknutím na tlačítko níže. Nechcete-li už čekat, přihlášku tam můžete zrušit.</p>" +
                    ApplicationLinkButton() +
                    "<p style=\"margin:0 0 4px 0;\">Děkujeme za trpělivost.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\npřihláška dítěte {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}) byla přijata, ale všechna místa jsou zatím obsazená, nebo na volná čekají dřívější náhradníci. Zařadili jsme Vás mezi náhradníky.\n\nVaše pořadí: {{waitlistPosition}}\n\nNáhradník místo nedrží. Uvolní-li se místo, pořadatel Vám ho nabídne e-mailem a bude pro Vás po uvedenou dobu rezervované; stačí ho přijmout v přihlášce. Pořadí i stav přihlášky můžete kdykoli zkontrolovat na:\n{{parentApplicationUrl}}\nNechcete-li už čekat, přihlášku tam můžete zrušit.\n\nDěkujeme za trpělivost.\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "waitlistPosition", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 22. waitlist_offer: the organizer offers a place to a waiting application (D-129). It says until when the place is reserved and where to answer; the answer is given
            // in the application (accepting needs the parent's own sign-in), never by a link that works for whoever holds the e-mail.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000041"),
                Code = "waitlist_offer",
                Name = "Nabídka místa náhradníkovi",
                Subject = "Nabízíme Vám místo – {{campName}}",
                Body = WrapInHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">uvolnilo se místo a pořadatel Vám ho nabízí pro dítě <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, {{campTerm}}).</p>" +
                    "<p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#f0fdf4;border-left:4px solid #16a34a;border-radius:0 6px 6px 0;color:#166534;\"><strong>Místo je pro Vás rezervované do {{offerValidUntil}}.</strong></p>" +
                    "<p style=\"margin:0 0 16px 0;\">Místo přijměte, nebo odmítněte v přihlášce (tlačítko níže). Po přijetí pokračuje přihláška jako každá jiná a pořadatel ji schválí. " +
                    "Neodpovíte-li do uvedeného času, nabídka propadne a místo může dostat další náhradník.</p>" +
                    ApplicationLinkButton("Odpovědět na nabídku") +
                    "<p style=\"margin:0 0 4px 0;\">Těšíme se na Vaši odpověď.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nuvolnilo se místo a pořadatel Vám ho nabízí pro dítě {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}).\n\nMísto je pro Vás rezervované do {{offerValidUntil}}.\n\nMísto přijměte, nebo odmítněte v přihlášce:\n{{parentApplicationUrl}}\nPo přijetí pokračuje přihláška jako každá jiná a pořadatel ji schválí. Neodpovíte-li do uvedeného času, nabídka propadne a místo může dostat další náhradník.\n\nTěšíme se na Vaši odpověď.\n\nS pozdravem\n{{signature}}",
                AvailableVariables = new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "offerValidUntil", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 23. mcp_proposal_created: an AI application proposed a change and it waits for the decision of the user (D-123). An account e-mail to the sign-in address of the
            // user with the name of the application, the number of the proposals that wait and the way to them, and nothing of what the proposal says: the text of an assistant
            // is read in the app, never in an e-mail. One e-mail covers the proposals of a quarter of an hour.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000016"),
                Code = "mcp_proposal_created",
                Name = "Návrh od AI asistenta čeká na rozhodnutí",
                Subject = "AI asistent navrhl změnu",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">AI aplikace <strong>{{clientName}}</strong> navrhla změnu. Návrhů, které čekají na vaše rozhodnutí: <strong>{{pendingCount}}</strong>.</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Nic se nezměnilo a nezmění, dokud návrh sami nepoužijete. Najdete ho v aplikaci s rozdílem oproti současnému stavu; můžete ho použít, nebo zahodit.</p>" +
                    SystemLinkButton("proposalsUrl", "Zobrazit návrhy") +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Text návrhu e-mailem neposíláme. Upozornění chodí nejvýš jednou za čtvrt hodiny.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nAI aplikace {{clientName}} navrhla změnu. Návrhů, které čekají na vaše rozhodnutí: {{pendingCount}}.\n\nNic se nezměnilo a nezmění, dokud návrh sami nepoužijete. Najdete ho v aplikaci s rozdílem oproti současnému stavu; můžete ho použít, nebo zahodit.\n\nZobrazit návrhy:\n{{proposalsUrl}}\n\nText návrhu e-mailem neposíláme. Upozornění chodí nejvýš jednou za čtvrt hodiny.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "clientName", "pendingCount", "proposalsUrl", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 24. ai_auto_apply_enabled: the automatic use of AI proposals was turned on. An account e-mail to the sign-in address of who turned it on:
            // from then on a text an AI writes reaches parents without a person reading it, so a password that leaked does not turn it on unnoticed. Says when and where to
            // turn it off; only the organizer gets it, so it says what the software did.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000017"),
                Code = "ai_auto_apply_enabled",
                Name = "Zapnuté automatické použití návrhů AI",
                Subject = "Návrhy AI se teď použijí automaticky",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">ve vaší aplikaci se zapnulo <strong>automatické použití návrhů AI</strong> ({{enabledAt}}).</p>" +
                    "<p style=\"margin:0 0 16px 0;\">Návrh AI asistenta, který mění jen texty a ve kterém kontrola nenašla nic podezřelého, se od teď použije bez vašeho kliknutí a k rodičům a na veřejnou stránku akce se dostane bez kontroly člověka. Ceny, čísla, data, platby a návrhy s varováním dál čekají na vás.</p>" +
                    SystemLinkButton("settingsUrl", "Otevřít nastavení AI asistenta") +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste to nezapnuli vy, vypněte to hned v nastavení AI asistenta a změňte si heslo. Tento e-mail chodí při každém zapnutí.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nve vaší aplikaci se zapnulo automatické použití návrhů AI ({{enabledAt}}).\n\nNávrh AI asistenta, který mění jen texty a ve kterém kontrola nenašla nic podezřelého, se od teď použije bez vašeho kliknutí a k rodičům a na veřejnou stránku akce se dostane bez kontroly člověka. Ceny, čísla, data, platby a návrhy s varováním dál čekají na vás.\n\nOtevřít nastavení AI asistenta:\n{{settingsUrl}}\n\nPokud jste to nezapnuli vy, vypněte to hned v nastavení AI asistenta a změňte si heslo. Tento e-mail chodí při každém zapnutí.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "enabledAt", "settingsUrl", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 25. api_key_created: a key of the REST API was made. An account e-mail to the sign-in address of who made it: a program with the key acts as the organizer, so
            // a password that leaked does not make one unnoticed. Says the name of the key, what it may do and where to revoke it, never a part of the key.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000018"),
                Code = "api_key_created",
                Name = "Nový klíč API",
                Subject = "Vznikl nový klíč API",
                Body = WrapInSystemHtmlLayout(
                    "<p style=\"margin:0 0 16px 0;\">Dobrý den,</p>" +
                    "<p style=\"margin:0 0 16px 0;\">ve vaší aplikaci vznikl klíč API <strong>{{keyName}}</strong> ({{createdAt}}).</p>" +
                    "<p style=\"margin:0 0 8px 0;\">Co smí: <strong>{{access}}</strong></p>" +
                    "<p style=\"margin:0 0 16px 0;\">Platí: <strong>{{validUntil}}</strong></p>" +
                    "<p style=\"margin:0 0 16px 0;\">Program s tímto klíčem jedná vaším jménem. Klíč samotný e-mailem neposíláme, ukázal se jednou při založení.</p>" +
                    SystemLinkButton("manageUrl", "Zobrazit klíče API") +
                    "<p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste klíč nezaložili vy, hned ho odvolejte a změňte si heslo. Změna hesla sama klíč neodvolá.</p>" +
                    "<p style=\"margin:0;\">S pozdravem</p>"),
                TextBody = "Dobrý den,\n\nve vaší aplikaci vznikl klíč API {{keyName}} ({{createdAt}}).\n\nCo smí: {{access}}\nPlatí: {{validUntil}}\n\nProgram s tímto klíčem jedná vaším jménem. Klíč samotný e-mailem neposíláme, ukázal se jednou při založení.\n\nZobrazit klíče API:\n{{manageUrl}}\n\nPokud jste klíč nezaložili vy, hned ho odvolejte a změňte si heslo. Změna hesla sama klíč neodvolá.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "keyName", "access", "createdAt", "validUntil", "manageUrl", "organizerName" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            // 26. team-invitation: only the body contains the single-use link.
            new EmailTemplate
            {
                Id = new Guid("a0000000-0000-0000-0000-000000000019"),
                Code = "team-invitation",
                Name = "Pozvánka do týmu",
                Subject = "{{organizerName}} – pozvánka do týmu",
                Body = WrapInSystemHtmlLayout(
                    "<p>Dobrý den,</p>" +
                    "<p>Organizace <strong>{{organizerName}}</strong> vás zve do týmu. Vaše role: <strong>{{teamRole}}</strong>.</p>" +
                    "<p>Pro přijetí pozvánky otevřete odkaz do 48 hodin. Platí jen jednou.</p>" +
                    SystemLinkButton("invitationLink", "Přijmout pozvánku") +
                    "<p>Odkaz nikomu nepřeposílejte. Pokud pozvánku nečekáte, e-mail ignorujte.</p>" +
                    "<p>S pozdravem</p>"),
                TextBody = "Dobrý den,\n\norganizace {{organizerName}} vás zve do týmu. Vaše role: {{teamRole}}.\n\nPro přijetí pozvánky otevřete odkaz do 48 hodin. Platí jen jednou.\n{{invitationLink}}\n\nOdkaz nikomu nepřeposílejte. Pokud pozvánku nečekáte, e-mail ignorujte.\n\nS pozdravem\n{{organizerName}}",
                AvailableVariables = new[] { "organizerName", "teamRole", "invitationLink" },
                IsSystem = true,
                CreatedAt = now,
                UpdatedAt = now
            }
        );
    }
}
