using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Tabormat.Infrastructure.Services;

public class QuestPdfGeneratorService : IPdfGeneratorService
{
    private readonly ISpdQrCodeService _spdQrCodeService;

    public QuestPdfGeneratorService(ISpdQrCodeService spdQrCodeService)
    {
        _spdQrCodeService = spdQrCodeService;
    }

    public byte[] GenerateInvoicePdf(InvoicePdfData data)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        byte[]? qrCodeImage = null;
        // A QR payment needs a positive amount (free events produce 0 Kč invoices).
        if (!string.IsNullOrWhiteSpace(data.BankAccountIBAN) && data.Amount > 0)
        {
            var spdRequest = new SpdPaymentRequest
            {
                Iban = data.BankAccountIBAN,
                Amount = data.Amount,
                Currency = data.Currency,
                VariableSymbol = data.VariableSymbol,
                Message = $"Faktura {data.InvoiceNumber}"
            };
            qrCodeImage = _spdQrCodeService.GenerateQrCode(spdRequest);
        }

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(40);
                page.MarginVertical(30);
                page.DefaultTextStyle(x => x.FontSize(10));

                page.Header().Element(header => ComposeHeader(header, data));
                page.Content().Element(content => ComposeContent(content, data, qrCodeImage));
                page.Footer().Element(footer => ComposeFooter(footer));
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposeHeader(IContainer container, InvoicePdfData data)
    {
        container.Column(column =>
        {
            column.Item().Text($"Faktura č. {data.InvoiceNumber}")
                .FontSize(20).Bold();

            column.Item().PaddingTop(10).Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text("Dodavatel:").Bold();
                    col.Item().Text(data.SupplierName);
                    col.Item().Text(data.SupplierStreet);
                    col.Item().Text($"{data.SupplierPostalCode} {data.SupplierCity}");
                    col.Item().Text(data.SupplierCountry);
                    if (!string.IsNullOrEmpty(data.SupplierICO))
                        col.Item().Text($"IČO: {data.SupplierICO}");
                    if (!string.IsNullOrEmpty(data.SupplierDIC))
                        col.Item().Text($"DIČ: {data.SupplierDIC}");
                    if (!string.IsNullOrEmpty(data.SupplierBankAccount))
                        col.Item().Text($"Bankovní účet: {data.SupplierBankAccount}");
                });

                row.RelativeItem().Column(col =>
                {
                    col.Item().Text("Odběratel:").Bold();
                    col.Item().Text(data.RecipientName);
                    if (!string.IsNullOrEmpty(data.RecipientEmail))
                        col.Item().Text(data.RecipientEmail);
                    if (!string.IsNullOrEmpty(data.RecipientAddress))
                        col.Item().Text(data.RecipientAddress);
                });
            });
        });
    }

    private static void ComposeContent(IContainer container, InvoicePdfData data, byte[]? qrCodeImage)
    {
        container.PaddingVertical(20).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"Datum vystavení: {data.IssuedAt:dd.MM.yyyy}");
                row.RelativeItem().Text($"Datum splatnosti: {data.DueDate:dd.MM.yyyy}");
            });

            if (data.TaxableSupplyDate.HasValue)
            {
                column.Item().PaddingTop(5).Text($"Datum zdanitelného plnění: {data.TaxableSupplyDate.Value:dd.MM.yyyy}");
            }

            if (!string.IsNullOrEmpty(data.VariableSymbol))
            {
                column.Item().PaddingTop(5).Text($"Variabilní symbol: {data.VariableSymbol}");
            }

            column.Item().PaddingTop(15).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(4);
                    columns.RelativeColumn(1);
                });

                table.Header(header =>
                {
                    header.Cell().BorderBottom(1).Padding(5).Text("Položka").Bold();
                    header.Cell().BorderBottom(1).Padding(5).AlignRight().Text("Částka").Bold();
                });

                table.Cell().Padding(5).Text(data.ItemDescription);
                table.Cell().Padding(5).AlignRight().Text(Money(data.Amount, data.Currency));
            });

            if (data.IsVatPayer)
            {
                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(4);
                        columns.RelativeColumn(1);
                    });

                    table.Cell().Padding(5).Text("Základ bez DPH");
                    table.Cell().Padding(5).AlignRight().Text(Money(data.BaseAmount, data.Currency));

                    table.Cell().Padding(5).Text($"DPH {data.VatRate:0} %");
                    table.Cell().Padding(5).AlignRight().Text(Money(data.VatAmount, data.Currency));
                });
            }

            column.Item().PaddingTop(10).AlignRight()
                .Text($"Celkem: {Money(data.Amount, data.Currency)}").FontSize(14).Bold();

            if (qrCodeImage is { Length: > 0 })
            {
                column.Item().PaddingTop(20).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text("QR kód pro platbu:").Bold();
                        col.Item().PaddingTop(5).Width(120).Height(120).Image(qrCodeImage);
                    });
                });
            }
        });
    }

    private static void ComposeFooter(IContainer container)
    {
        container.AlignCenter().Text(text =>
        {
            text.Span("Strana ");
            text.CurrentPageNumber();
            text.Span(" z ");
            text.TotalPages();
        });
    }

    public byte[] GenerateCampPosterPdf(CampPosterPdfData data)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        byte[]? qrCodeImage = null;
        if (!string.IsNullOrWhiteSpace(data.PublicUrl))
        {
            using var qrGenerator = new QRCoder.QRCodeGenerator();
            using var qrCodeData = qrGenerator.CreateQrCode(data.PublicUrl, QRCoder.QRCodeGenerator.ECCLevel.M);
            using var qrCode = new QRCoder.PngByteQRCode(qrCodeData);
            qrCodeImage = qrCode.GetGraphic(10);
        }

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(30);
                page.MarginVertical(25);
                page.DefaultTextStyle(x => x.FontSize(11));

                page.Header().Element(header => ComposePosterHeader(header, data));
                page.Content().Element(content => ComposePosterContent(content, data, qrCodeImage));
                page.Footer().Element(footer => ComposePosterFooter(footer, data));
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposePosterHeader(IContainer container, CampPosterPdfData data)
    {
        container.Column(column =>
        {
            if (data.PhotoBytes is { Length: > 0 })
            {
                column.Item().Height(200).Image(data.PhotoBytes).FitArea();
                column.Item().PaddingTop(15);
            }

            column.Item().AlignCenter().Text(data.CampName)
                .FontSize(28).Bold();
        });
    }

    private static void ComposePosterContent(IContainer container, CampPosterPdfData data, byte[]? qrCodeImage)
    {
        container.PaddingTop(15).Column(column =>
        {
            // Date row
            column.Item().AlignCenter().Text(text =>
            {
                text.Span("Termín: ").Bold();
                text.Span(FormatTerm(data.StartDate, data.EndDate));
            });

            // Location
            if (!string.IsNullOrWhiteSpace(data.Location))
            {
                column.Item().PaddingTop(5).AlignCenter().Text(text =>
                {
                    text.Span("Místo: ").Bold();
                    text.Span(data.Location);
                });
            }

            // Info row: price, capacity, age
            column.Item().PaddingTop(20).Row(row =>
            {
                row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(10).Column(col =>
                {
                    col.Item().AlignCenter().Text("Cena").Bold().FontSize(10);
                    // A free event (D-045) says so, as the app does, not „0 Kč“; a price reads like in the app („8 500 Kč“).
                    col.Item().AlignCenter().Text(data.Price == 0 ? "Zdarma" : CzechFormat.Price(data.Price, data.Currency))
                        .FontSize(16).Bold();
                });

                row.ConstantItem(10);

                row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(10).Column(col =>
                {
                    col.Item().AlignCenter().Text("Kapacita").Bold().FontSize(10);
                    col.Item().AlignCenter().Text($"{data.Capacity} míst")
                        .FontSize(16).Bold();
                });

                if (data.MinAge.HasValue || data.MaxAge.HasValue)
                {
                    row.ConstantItem(10);

                    row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(10).Column(col =>
                    {
                        col.Item().AlignCenter().Text("Věk").Bold().FontSize(10);
                        var ageText = FormatAgeRange(data.MinAge, data.MaxAge);
                        col.Item().AlignCenter().Text(ageText)
                            .FontSize(16).Bold();
                    });
                }
            });

            // Description
            if (!string.IsNullOrWhiteSpace(data.Description))
            {
                column.Item().PaddingTop(20).Text(AboutHeading(data.EventType)).FontSize(14).Bold();
                column.Item().PaddingTop(5).Text(data.Description).FontSize(11).LineHeight(1.4f);
            }

            // QR code section
            if (qrCodeImage is { Length: > 0 })
            {
                column.Item().PaddingTop(25).AlignCenter().Column(col =>
                {
                    col.Item().AlignCenter().Width(130).Height(130).Image(qrCodeImage);
                    col.Item().PaddingTop(5).AlignCenter()
                        .Text("Naskenujte QR kód pro více informací a přihlášení").FontSize(9);
                });
            }
        });
    }

    private static void ComposePosterFooter(IContainer container, CampPosterPdfData data)
    {
        container.Column(column =>
        {
            if (!string.IsNullOrWhiteSpace(data.OrganizerName))
            {
                column.Item().AlignCenter().Text($"Pořádá: {data.OrganizerName}").FontSize(10);
            }

            column.Item().PaddingTop(3).AlignCenter().DefaultTextStyle(x => x.FontSize(9)).Text(text =>
            {
                text.Span("Strana ");
                text.CurrentPageNumber();
                text.Span(" z ");
                text.TotalPages();
            });
        });
    }

    public byte[] GeneratePrintFormPdf(PrintFormPdfData data) =>
        GenerateFormPdf(header => ComposePrintFormHeader(header, data), content => ComposePrintFormContent(content, data));

    public byte[] GenerateParentApplicationFormPdf(Tabormat.Shared.DTOs.ParentApplicationFormResponse data) =>
        GenerateFormPdf(header => header.Column(column =>
        {
            column.Item().Text("Vyplněná přihláška").FontSize(20).Bold();
            column.Item().PaddingTop(5).Text(data.CampName).FontSize(14).Bold();
            column.Item().Text($"Termín: {FormatTerm(data.StartDate, data.EndDate)}   Pořadatel: {data.OrganizerName}");
            column.Item().PaddingTop(5).Text("Aktuálně uložené údaje včetně změn po odeslání přihlášky.");
        }), content => content.PaddingVertical(15).Column(column =>
        {
            ComposeFormSections(column, data.Sections);
            if (data.SubmittedAt is { } submittedAt)
            {
                column.Item().PaddingTop(15).Text($"Přihláška odeslána: {PragueTime.ToPragueTime(submittedAt):dd.MM.yyyy HH:mm}");
            }
        }));

    private static byte[] GenerateFormPdf(Action<IContainer> header, Action<IContainer> content)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(40);
                page.MarginVertical(30);
                page.DefaultTextStyle(x => x.FontSize(10));

                page.Header().Element(header);
                page.Content().Element(content);
                page.Footer().Element(footer => ComposeFooter(footer));
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposePrintFormHeader(IContainer container, PrintFormPdfData data)
    {
        container.Column(column =>
        {
            column.Item().Text("Tisková přihláška")
                .FontSize(20).Bold();

            column.Item().PaddingTop(10).Text(data.CampName)
                .FontSize(14).Bold();

            column.Item().PaddingTop(5).Row(row =>
            {
                row.RelativeItem().Text($"Termín: {FormatTerm(data.CampStartDate, data.CampEndDate)}");
                if (!string.IsNullOrWhiteSpace(data.CampLocation))
                {
                    row.RelativeItem().Text($"Místo: {data.CampLocation}");
                }
            });

            column.Item().PaddingTop(3).Row(row =>
            {
                row.RelativeItem().Text($"Pořadatel: {data.OrganizerName}");
            });

            if (!string.IsNullOrWhiteSpace(data.OrganizerContactEmail) || !string.IsNullOrWhiteSpace(data.OrganizerContactPhone))
            {
                column.Item().Row(row =>
                {
                    if (!string.IsNullOrWhiteSpace(data.OrganizerContactEmail))
                        row.RelativeItem().Text($"E-mail: {data.OrganizerContactEmail}");
                    if (!string.IsNullOrWhiteSpace(data.OrganizerContactPhone))
                        row.RelativeItem().Text($"Telefon: {data.OrganizerContactPhone}");
                });
            }
        });
    }

    private static void ComposePrintFormContent(IContainer container, PrintFormPdfData data)
    {
        container.PaddingVertical(15).Column(column =>
        {
            // Child info section
            ComposePrintFormSection(column, "Dítě", col =>
            {
                col.Item().Text($"{data.ChildFirstName} {data.ChildLastName}").Bold();
                if (data.ChildDateOfBirth is { } dateOfBirth)
                    col.Item().Text($"Datum narození: {dateOfBirth:dd.MM.yyyy}");
                if (!string.IsNullOrWhiteSpace(data.ChildGender))
                    col.Item().Text($"Pohlaví: {data.ChildGender}");
                if (!string.IsNullOrWhiteSpace(data.ChildBirthNumber))
                    col.Item().Text($"Rodné číslo: {data.ChildBirthNumber}");
                if (!string.IsNullOrWhiteSpace(data.ChildNationality))
                    col.Item().Text($"Státní občanství: {Countries.NameOf(data.ChildNationality) ?? data.ChildNationality}");
                if (!string.IsNullOrWhiteSpace(data.ChildHealthInsuranceCompanyName))
                    col.Item().Text($"Zdravotní pojišťovna: {data.ChildHealthInsuranceCompanyName}");
                if (!string.IsNullOrWhiteSpace(data.ChildHealthRestrictions))
                    col.Item().Text($"Zdravotní omezení: {data.ChildHealthRestrictions}");
            });

            // Primary guardian section; of an application without a guardian only the e-mail of the account, as a contact
            var guardianName = ApplicationContact.FullName(data.PrimaryGuardianFirstName, data.PrimaryGuardianLastName);
            var hasGuardian = guardianName is not null || !string.IsNullOrWhiteSpace(data.PrimaryGuardianRelationship)
                || !string.IsNullOrWhiteSpace(data.PrimaryGuardianPhone) || !string.IsNullOrWhiteSpace(data.PrimaryGuardianAddress);
            if (hasGuardian || !string.IsNullOrWhiteSpace(data.PrimaryGuardianEmail))
            {
                ComposePrintFormSection(column, hasGuardian ? "Zákonný zástupce" : "Kontakt", col =>
                {
                    if (guardianName is not null)
                        col.Item().Text(guardianName).Bold();
                    if (!string.IsNullOrWhiteSpace(data.PrimaryGuardianRelationship))
                        col.Item().Text($"Vztah: {data.PrimaryGuardianRelationship}");
                    if (!string.IsNullOrWhiteSpace(data.PrimaryGuardianEmail))
                        col.Item().Text($"E-mail: {data.PrimaryGuardianEmail}");
                    if (!string.IsNullOrWhiteSpace(data.PrimaryGuardianPhone))
                        col.Item().Text($"Telefon: {data.PrimaryGuardianPhone}");
                    if (!string.IsNullOrWhiteSpace(data.PrimaryGuardianAddress))
                        col.Item().Text($"Adresa: {data.PrimaryGuardianAddress}");
                });
            }

            // Secondary guardian section
            if (data.HasSecondaryGuardian)
            {
                ComposePrintFormSection(column, "Druhý zákonný zástupce", col =>
                {
                    if (ApplicationContact.FullName(data.SecondaryGuardianFirstName, data.SecondaryGuardianLastName) is { } secondaryName)
                        col.Item().Text(secondaryName).Bold();
                    if (!string.IsNullOrWhiteSpace(data.SecondaryGuardianRelationship))
                        col.Item().Text($"Vztah: {data.SecondaryGuardianRelationship}");
                    if (!string.IsNullOrWhiteSpace(data.SecondaryGuardianEmail))
                        col.Item().Text($"E-mail: {data.SecondaryGuardianEmail}");
                    if (!string.IsNullOrWhiteSpace(data.SecondaryGuardianPhone))
                        col.Item().Text($"Telefon: {data.SecondaryGuardianPhone}");
                    if (!string.IsNullOrWhiteSpace(data.SecondaryGuardianAddress))
                        col.Item().Text($"Adresa: {data.SecondaryGuardianAddress}");
                });
            }

            // Consents section
            if (data.ConsentSections.Count > 0)
                ComposeFormSections(column, data.ConsentSections);
            else
                ComposePrintFormSection(column, "Souhlasy", col =>
                {
                    var dpLabel = data.DataProcessingConsent ? "Ano" : "Ne";
                    var dpDate = data.DataProcessingConsentAt.HasValue
                        ? $" ({PragueTime.ToPragueTime(data.DataProcessingConsentAt.Value):dd.MM.yyyy HH:mm})"
                        : "";
                    col.Item().Text($"Souhlas se zpracováním osobních údajů: {dpLabel}{dpDate}");

                    var ctLabel = data.CampTermsConsent ? "Ano" : "Ne";
                    var ctDate = data.CampTermsConsentAt.HasValue
                        ? $" ({PragueTime.ToPragueTime(data.CampTermsConsentAt.Value):dd.MM.yyyy HH:mm})"
                        : "";
                    col.Item().Text($"Souhlas s podmínkami {EventTypeLabelService.GetName(data.EventType, CzechCase.Genitive)}: {ctLabel}{ctDate}");

                    var oppLabel = data.OrganizerPrivacyPolicyConsent ? "Ano" : "Ne";
                    var oppDate = data.OrganizerPrivacyPolicyConsentAt.HasValue
                        ? $" ({PragueTime.ToPragueTime(data.OrganizerPrivacyPolicyConsentAt.Value):dd.MM.yyyy HH:mm})"
                        : "";
                    var oppVersion = data.OrganizerPrivacyPolicyVersion > 0
                        ? $" (verze {data.OrganizerPrivacyPolicyVersion})"
                        : "";
                    col.Item().Text($"Souhlas se zásadami ochrany osobních údajů pořadatele{oppVersion}: {oppLabel}{oppDate}");

                    if (!string.IsNullOrWhiteSpace(data.ParentNote))
                        col.Item().PaddingTop(3).Text($"Poznámka rodiče: {data.ParentNote}");
                });

            // Custom fields section
            if (data.CustomFields.Count > 0)
            {
                ComposePrintFormSection(column, "Vlastní pole", col =>
                {
                    foreach (var field in data.CustomFields)
                    {
                        col.Item().Text(text =>
                        {
                            text.Span($"{field.Label}: ").Bold();
                            text.Span(field.Value);
                        });
                    }
                });
            }

            // Parent note already in consents section

            // Signature section
            column.Item().PaddingTop(30).Column(signCol =>
            {
                if (data.SubmittedAt.HasValue)
                {
                    signCol.Item().Text($"Přihláška odeslána: {PragueTime.ToPragueTime(data.SubmittedAt.Value):dd.MM.yyyy HH:mm}");
                }

                ComposeSignature(signCol.Item().PaddingTop(30), hasGuardian);
            });

            // A page to sign for every optional consent the parent did not give in the application
            foreach (var consent in data.ConsentsToSign)
            {
                column.Item().PageBreak();
                column.Item().Decoration(page =>
                {
                    // Repeated on every page, so a long wording never leaves a signature on a sheet without the child and the consent.
                    page.Before().Column(before => ComposePrintFormSection(before, consent.Name, col =>
                    {
                        var born = data.ChildDateOfBirth is { } dateOfBirth ? $", datum narození {dateOfBirth:dd.MM.yyyy}" : "";
                        col.Item().Text($"Dítě: {data.ChildFirstName} {data.ChildLastName}{born}").Bold();
                    }));
                    page.Content().Column(col =>
                    {
                        col.Item().PaddingTop(10).Text(consent.Description);
                        if (consent.Text != consent.Description)
                            col.Item().PaddingTop(10).Text(consent.Text);
                        ComposeSignature(col.Item().PaddingTop(30), hasGuardian);
                    });
                });
            }
        });
    }

    private static void ComposeSignature(IContainer container, bool hasGuardian) => container.ShowEntire().Row(row =>
    {
        row.RelativeItem().Column(col =>
        {
            col.Item().BorderBottom(1).BorderColor(Colors.Grey.Medium).PaddingBottom(40).Text("");
            col.Item().PaddingTop(3).Text(hasGuardian ? "Podpis zákonného zástupce" : "Podpis").FontSize(9);
        });

        row.ConstantItem(40);

        row.RelativeItem().Column(col =>
        {
            col.Item().BorderBottom(1).BorderColor(Colors.Grey.Medium).PaddingBottom(40).Text("");
            col.Item().PaddingTop(3).Text("Datum").FontSize(9);
        });
    });

    public byte[] GenerateTransportOverviewPdf(Tabormat.Shared.DTOs.TransportOverviewResponse data)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(40);
                page.MarginVertical(30);
                page.DefaultTextStyle(x => x.FontSize(10));

                page.Header().Column(column =>
                {
                    column.Item().Text("Kdo jak přijede").FontSize(20).Bold();
                    column.Item().PaddingTop(6).Text(data.CampName).FontSize(14).Bold();
                    column.Item().PaddingTop(3).Text($"Termín: {FormatTerm(data.StartDate, data.EndDate)}, přihlášek: {data.ApplicationCount}");
                });
                page.Content().PaddingVertical(12).Column(column =>
                {
                    if (data.Groups.Count == 0)
                    {
                        column.Item().PaddingTop(12).Text("Akce nenabízí žádnou dopravu.");
                    }

                    foreach (var direction in new[] { TransportDirection.Outbound, TransportDirection.Return })
                    {
                        var groups = data.Groups.Where(g => g.Direction == direction).ToList();
                        if (groups.Count == 0)
                        {
                            continue;
                        }

                        column.Item().PaddingTop(12).BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingBottom(3)
                            .Text(direction == TransportDirection.Outbound ? "Doprava na akci" : "Doprava z akce domů").FontSize(13).Bold();
                        foreach (var group in groups)
                        {
                            column.Item().PaddingTop(8).Column(section =>
                            {
                                var title = group.Kind == Tabormat.Shared.DTOs.TransportOverviewGroupKind.Option && group.Time is { } time
                                    ? TransportLabels.Option(group.Name, time)
                                    : group.Name;
                                section.Item().Text($"{title} ({group.Children.Count})").Bold();
                                if (!string.IsNullOrWhiteSpace(group.Place))
                                {
                                    section.Item().Text($"Místo: {group.Place}").FontSize(9);
                                }

                                foreach (var child in group.Children)
                                {
                                    var name = $"{child.LastName} {child.FirstName}".Trim();
                                    var age = child.Age is { } years ? $", {years} let" : string.Empty;
                                    var phone = string.IsNullOrWhiteSpace(child.ParentPhone) ? string.Empty : $", tel. rodiče {child.ParentPhone}";
                                    section.Item().PaddingLeft(10).Text($"{name}{age}{phone}");
                                }
                            });
                        }
                    }
                });
                page.Footer().Element(footer => ComposeFooter(footer));
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposeFormSections(ColumnDescriptor column, List<Tabormat.Shared.DTOs.ParentFormSection> sections)
    {
        foreach (var section in sections)
        {
            ComposePrintFormSection(column, section.Title, col =>
            {
                foreach (var field in section.Fields)
                {
                    col.Item().Text(text =>
                    {
                        text.Span($"{field.Label}: ").Bold();
                        text.Span(field.Value);
                    });
                }
            });
        }
    }

    private static void ComposePrintFormSection(ColumnDescriptor column, string title, Action<ColumnDescriptor> content)
    {
        column.Item().PaddingTop(15).Column(section =>
        {
            section.Item().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingBottom(3)
                .Text(title).FontSize(12).Bold();
            section.Item().PaddingTop(5).Column(content);
        });
    }

    /// <summary>
    /// The printed entry check (D-141): a landscape A4 list for the door (the children with the payment, the documents, the originals to tick and the extra columns of other parts of the
    /// application), or the list of the originals that are to be given back. It prints only what <see cref="CheckInPdfData"/> holds: no birth number, no health datum, no insurance
    /// company, no file name.
    /// </summary>
    public byte[] GenerateCheckInPdf(CheckInPdfData data)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var returns = data.Mode == CheckInPdfMode.Return;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.MarginHorizontal(30);
                page.MarginVertical(25);
                page.DefaultTextStyle(x => x.FontSize(9));

                page.Header().Column(column =>
                {
                    column.Item().Text(returns ? "Originály k vrácení" : "Nástupní kontrola").FontSize(18).Bold();
                    column.Item().PaddingTop(4).Text(data.CampName).FontSize(13).Bold();
                    column.Item().Text($"Termín: {FormatTerm(data.StartDate, data.EndDate)}   Pořadatel: {data.OrganizerName}");
                    column.Item().PaddingBottom(8).Text(returns ? $"Počet dětí: {data.Rows.Count}" : $"Počet dětí: {data.Rows.Count}   Originály zaškrtněte při předložení, po akci je vraťte.").FontColor(Colors.Grey.Darken1);
                });

                page.Content().Element(content =>
                {
                    if (returns)
                    {
                        ComposeCheckInReturnTable(content, data);
                    }
                    else
                    {
                        ComposeCheckInEntryTable(content, data);
                    }
                });
                page.Footer().Element(footer => ComposeFooter(footer));
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposeCheckInEntryTable(IContainer container, CheckInPdfData data)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(3);
                if (data.ShowPayment)
                {
                    columns.RelativeColumn(2.5f);
                }

                columns.RelativeColumn(3);
                columns.RelativeColumn(3);
                foreach (var _ in data.ExtraColumns)
                {
                    columns.RelativeColumn(2);
                }
            });

            table.Header(header =>
            {
                header.Cell().Element(CheckInHeaderCell).Text("Dítě");
                if (data.ShowPayment)
                {
                    header.Cell().Element(CheckInHeaderCell).Text("Platba");
                }

                header.Cell().Element(CheckInHeaderCell).Text("Dokumenty");
                header.Cell().Element(CheckInHeaderCell).Text("Originály (předloženo)");
                foreach (var title in data.ExtraColumns)
                {
                    header.Cell().Element(CheckInHeaderCell).Text(title);
                }
            });

            foreach (var row in data.Rows)
            {
                table.Cell().Element(CheckInBodyCell).Column(column =>
                {
                    column.Item().Text(row.ChildName).Bold();
                    if (!string.IsNullOrWhiteSpace(row.GuardianName))
                    {
                        column.Item().Text(row.GuardianName).FontColor(Colors.Grey.Darken1);
                    }
                });

                if (data.ShowPayment)
                {
                    table.Cell().Element(CheckInBodyCell).Text(row.Payment);
                }

                table.Cell().Element(CheckInBodyCell).Column(column =>
                {
                    foreach (var document in row.Documents)
                    {
                        column.Item().Text($"{document.Name}: {document.State}");
                    }
                });

                table.Cell().Element(CheckInBodyCell).Column(column =>
                {
                    foreach (var document in row.Documents.Where(d => d.RequiresOriginal))
                    {
                        column.Item().PaddingBottom(2).Row(line =>
                        {
                            line.ConstantItem(12).Element(box => CheckInBox(box, document.OriginalPresented));
                            line.RelativeItem().PaddingLeft(4).Text(document.Name);
                        });
                    }
                });

                foreach (var cell in row.Cells)
                {
                    table.Cell().Element(CheckInBodyCell).Text(cell);
                }
            }
        });
    }

    private static void ComposeCheckInReturnTable(IContainer container, CheckInPdfData data)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(3);
                columns.RelativeColumn(3);
                columns.RelativeColumn(3);
                columns.RelativeColumn(2);
                columns.ConstantColumn(70);
            });

            table.Header(header =>
            {
                header.Cell().Element(CheckInHeaderCell).Text("Dítě");
                header.Cell().Element(CheckInHeaderCell).Text("Zástupce");
                header.Cell().Element(CheckInHeaderCell).Text("Originál");
                header.Cell().Element(CheckInHeaderCell).Text("Předložen");
                header.Cell().Element(CheckInHeaderCell).Text("Vráceno");
            });

            foreach (var row in data.Rows)
            {
                foreach (var document in row.Documents)
                {
                    table.Cell().Element(CheckInBodyCell).Text(row.ChildName).Bold();
                    table.Cell().Element(CheckInBodyCell).Text(row.GuardianName);
                    table.Cell().Element(CheckInBodyCell).Text(document.Name);
                    table.Cell().Element(CheckInBodyCell).Text(document.OriginalPresentedAt is { } at
                        ? PragueTime.ToPragueTime(at).ToString("d. M. yyyy", System.Globalization.CultureInfo.InvariantCulture)
                        : string.Empty);
                    table.Cell().Element(CheckInBodyCell).Element(box => CheckInBox(box, false));
                }
            }
        });
    }

    private static IContainer CheckInHeaderCell(IContainer container) =>
        container.Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Grey.Medium).PaddingVertical(4).PaddingHorizontal(5).DefaultTextStyle(x => x.Bold());

    private static IContainer CheckInBodyCell(IContainer container) =>
        container.BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).PaddingHorizontal(5);

    // A box to tick by hand; a presented original is already marked. Drawn, not a glyph, so it prints the same in every font.
    private static void CheckInBox(IContainer container, bool ticked) =>
        container.Width(12).Height(12).Border(1).AlignCenter().AlignMiddle().Text(ticked ? "X" : string.Empty).FontSize(9).Bold();

    /// <summary>The heading of the poster's description by the type of the event.</summary>
    private static string AboutHeading(EventType eventType) => eventType switch
    {
        EventType.Training => "O soustředění",
        EventType.Other => "O akci",
        _ => "O táboře"
    };

    /// <summary>The term of an event: „01.07.2026 – 14.07.2026“; a one-day event (D-051) shows its day once.</summary>
    private static string FormatTerm(DateTime start, DateTime end) => Tabormat.Shared.CzechFormat.Term(start, end);

    /// <summary>„3–4 roky“, „od 1 roku“, „6–12 let“ like the app (D-070: „3–4 let“, „od 1 let“ before); empty without limits.</summary>
    private static string FormatAgeRange(int? minAge, int? maxAge) => PluralForms.AgeRange(minAge, maxAge);

    // Amounts on documents are Czech whatever the culture of the server (the container runs with the invariant culture)
    // and for people „Kč“, not the ISO code: „4 132,23 Kč“. The ISO code stays only in the QR payment (SPD „CC:CZK“).
    private static string Money(decimal amount, string currency) => CzechFormat.Money(amount, currency);
}
