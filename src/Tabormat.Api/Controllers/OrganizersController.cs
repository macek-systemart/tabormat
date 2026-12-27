using Tabormat.Api.ApiKeys;
using Tabormat.Shared;
using Tabormat.Api.Demo;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrganizersController : ControllerBase
{
    private readonly IOrganizerService _organizerService;
    private readonly IOrganizerBillingService _billingService;
    private readonly ILogoService _logoService;
    private readonly ICampService _campService;
    private readonly IOrganizerPrivacyPolicyService _privacyPolicyService;
    private readonly IInvoiceNumberingService _invoiceNumberingService;
    private readonly IOrganizerMailSettingsService _mailSettingsService;
    private readonly IOrganizerSignatureService _signatureService;
    private readonly IOrganizerHomePageService _homePageService;
    private readonly IOrganizerMailboxService _mailboxService;
    private readonly ICurrentUserService _currentUserService;

    public OrganizersController(
        IOrganizerService organizerService,
        IOrganizerBillingService billingService,
        ILogoService logoService,
        ICampService campService,
        IOrganizerPrivacyPolicyService privacyPolicyService,
        IInvoiceNumberingService invoiceNumberingService,
        IOrganizerMailSettingsService mailSettingsService,
        IOrganizerSignatureService signatureService,
        IOrganizerHomePageService homePageService,
        IOrganizerMailboxService mailboxService,
        ICurrentUserService currentUserService)
    {
        _organizerService = organizerService;
        _billingService = billingService;
        _logoService = logoService;
        _campService = campService;
        _privacyPolicyService = privacyPolicyService;
        _invoiceNumberingService = invoiceNumberingService;
        _mailSettingsService = mailSettingsService;
        _signatureService = signatureService;
        _homePageService = homePageService;
        _mailboxService = mailboxService;
        _currentUserService = currentUserService;
    }

    [HttpGet("{organizerId}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Profil organizace")]
    [Authorize]
    [ProducesResponseType(typeof(OrganizerProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerProfile(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _organizerService.GetOrganizerProfileAsync(
            organizerId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpGet("{organizerId}/dashboard")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Souhrn organizace")]
    [Authorize]
    [ProducesResponseType(typeof(DashboardResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerDashboard(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _organizerService.GetDashboardAsync(
            organizerId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam(IncludeViewers = true)]
    [HttpGet("{organizerId}/camps")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Akce organizace")]
    [Authorize]
    [ProducesResponseType(typeof(PaginatedResponse<CampListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerCamps(
        Guid organizerId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string sortBy = "createdAt",
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            organizerId, userId.Value, isAdmin, page, pageSize, sortBy, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    /// <summary>
    /// The conditions of opening the registration of a camp the organizer is creating (B-027): the last step of the
    /// camp form lists what is missing before the camp exists (no slot yet).
    /// </summary>
    [HttpGet("{organizerId}/registration-readiness")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Co chybí, aby nová akce mohla otevřít přihlašování")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RegistrationReadinessResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetNewCampRegistrationReadiness(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _campService.GetNewCampRegistrationReadinessAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Numbering of the organizer's invoices to parents: template and next number (D-054). The admin reads.</summary>
    [HttpGet("{organizerId}/invoice-numbering")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Číselná řada faktur organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(InvoiceNumberingResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInvoiceNumbering(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _invoiceNumberingService.GetForOrganizerAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Sets the template and the next number of the organizer's invoice series (D-054): 400 for an invalid template or
    /// number, 409 when the next number would repeat an issued invoice.
    /// </summary>
    [HttpPut("{organizerId}/invoice-numbering")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit číselnou řadu faktur organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(InvoiceNumberingResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateInvoiceNumbering(
        Guid organizerId,
        [FromBody] UpdateInvoiceNumberingRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _invoiceNumberingService.UpdateForOrganizerAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// How the organizer's e-mails are sent (their own SMTP server, when they have one) and where the replies go (D-097). The password is never
    /// returned, only whether one is stored. The admin reads.
    /// </summary>
    [HttpGet("{organizerId}/mail-settings")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Nastavení odesílání e-mailů, bez hesla")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(MailSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerMailSettings(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailSettingsService.GetAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Saves the sending and reply settings. 400 for invalid values or a server that is not allowed, or a missing password after a change of the
    /// connection details; 409 when the platform has no key for the passwords. A change of the connection details or the sender address clears the
    /// verification, so the own server is used again only after a new test.
    /// </summary>
    [HttpPut("{organizerId}/mail-settings")]
    [DemoBlocked(DemoTexts.MailSettings)]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(MailSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOrganizerMailSettings(
        Guid organizerId,
        [FromBody] UpdateMailSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailSettingsService.UpdateAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Tests the saved own SMTP server: a login and a test e-mail to the organizer's contact e-mail. A test that ran and failed is a 200 with the
    /// category of the failure (never the server's text); 409 when there is nothing to test or the platform has no key. Limited per user.
    /// </summary>
    [HttpPost("{organizerId}/mail-settings/smtp-test")]
    [DemoBlocked(DemoTexts.MailSettings)]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [EnableRateLimiting("smtp-test")]
    [ProducesResponseType(typeof(SmtpTestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> TestOrganizerSmtp(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailSettingsService.TestSmtpAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The settings of the public home page: the single event mode and the text for the time there is no event (null while none is saved, the default one stands).
    /// Own endpoints, because the profile is saved whole. The admin reads.
    /// </summary>
    [HttpGet("{organizerId}/home-page")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Nastavení úvodní stránky: režim jedné akce a text bez akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(HomePageSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerHomePage(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _homePageService.GetAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Saves the settings of the public home page whole. The text is trimmed, an empty one is saved as none; 400 when it is longer than 2 000 characters.
    /// A presentation only: the public list, the REST API and the AI tools keep giving the open events. The public demo refuses it (its home page is the catalog of
    /// the sample organization for everybody).
    /// </summary>
    [HttpPut("{organizerId}/home-page")]
    [DemoBlocked(DemoTexts.HomePage)]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit nastavení úvodní stránky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(HomePageSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateOrganizerHomePage(
        Guid organizerId,
        [FromBody] HomePageSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _homePageService.UpdateAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The signature of the organizer's e-mails to parents (D-107): the saved one, or the default one built from the profile and the billing details while none
    /// is saved, with the switch of the block of the event and the address of the logo. The admin reads. Own endpoints, because the mail settings are saved whole.
    /// </summary>
    [HttpGet("{organizerId}/mail-settings/signature")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Podpis e-mailů organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(EmailSignatureResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerEmailSignature(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _signatureService.GetAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Saves the signature sanitized (D-029, D-107). 400 when the HTML is longer than 20 000 characters, as sent or after the cleaning. The default signature
    /// saved as it stands is saved as „the default“ (it follows the profile); an empty text is a signature of nothing.
    /// </summary>
    [HttpPut("{organizerId}/mail-settings/signature")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit podpis e-mailů organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(EmailSignatureResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOrganizerEmailSignature(
        Guid organizerId,
        [FromBody] EmailSignatureRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _signatureService.UpdateAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>The default signature as it is built now from the profile and the billing details (what „Obnovit výchozí“ loads into the editor). The admin reads.</summary>
    [HttpGet("{organizerId}/mail-settings/signature/default")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Výchozí podpis e-mailů")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(EmailSignatureHtmlResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerDefaultEmailSignature(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _signatureService.GetDefaultAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The sanitized HTML of the signature in the body with a block of a sample event, as a parent would see it; nothing is saved. A POST because of the body,
    /// but it only reads, so the admin may ask for it too.
    /// </summary>
    [HttpPost("{organizerId}/mail-settings/signature/preview")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Náhled podpisu e-mailů, nic se neuloží")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(EmailSignatureHtmlResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PreviewOrganizerEmailSignature(
        Guid organizerId,
        [FromBody] EmailSignatureRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _signatureService.PreviewAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The organizer's own mailbox (IMAP or POP3) the platform downloads mail from (E5, D-100). The password is never returned, only whether one is
    /// stored. Everything about the mailbox is for its owner only: the admin gets 403 here too (the admin sees the summary of the state of the mail).
    /// </summary>
    [HttpGet("{organizerId}/mail-settings/mailbox")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Nastavení poštovní schránky, bez hesla")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(MailboxResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerMailbox(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailboxService.GetAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Saves the mailbox. 400 for invalid values, a server that is not allowed or a missing password (also after a change of the server, the port, the
    /// security or the user: the saved password is sent only to the server it was entered for); 409 when the platform has no key for the passwords.
    /// Changing the mailbox or enabling it clears the test, so mail is downloaded only after a new passed test.
    /// </summary>
    [HttpPut("{organizerId}/mail-settings/mailbox")]
    [DemoBlocked(DemoTexts.MailSettings)]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(MailboxResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOrganizerMailbox(
        Guid organizerId,
        [FromBody] UpdateMailboxRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailboxService.UpdateAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Deletes the mailbox with everything the platform keeps about it (the password, the starting point, the list of the messages it has seen). 204 also when there is none.</summary>
    [HttpDelete("{organizerId}/mail-settings/mailbox")]
    [DemoBlocked(DemoTexts.MailSettings)]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteOrganizerMailbox(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (error, statusCode) = await _mailboxService.DeleteAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return error is null ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>
    /// Tests the saved mailbox: a login, the folder and the number of messages in it. A test that ran and failed is a 200 with the category of the
    /// failure (never the server's text); 409 when there is nothing to test or the platform has no key. Limited per user.
    /// </summary>
    [HttpPost("{organizerId}/mail-settings/mailbox/test")]
    [DemoBlocked(DemoTexts.MailSettings)]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [EnableRateLimiting("mailbox-test")]
    [ProducesResponseType(typeof(MailboxTestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> TestOrganizerMailbox(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailboxService.TestAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Asks for the mailbox to be downloaded now instead of at the next round; 409 when it is not enabled and tested. Limited per user.</summary>
    [HttpPost("{organizerId}/mail-settings/mailbox/poll-now")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Zkontrolovat poštovní schránku hned")]
    [DemoBlocked(DemoTexts.MailSettings)]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [EnableRateLimiting("mailbox-test")]
    [ProducesResponseType(typeof(MailboxResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> PollOrganizerMailboxNow(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _mailboxService.PollNowAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPut("{organizerId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit profil organizace")]
    [Authorize]
    [ProducesResponseType(typeof(UpdateOrganizerResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateOrganizerProfile(
        Guid organizerId,
        [FromBody] UpdateOrganizerRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(
            organizerId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPut("{organizerId}/billing")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit fakturační údaje organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BillingInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateBillingInfo(
        Guid organizerId,
        [FromBody] UpdateBillingInfoRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(
            organizerId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{organizerId}/logo")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nahrát logo organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(UploadOrganizerLogoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadLogo(
        Guid organizerId,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        using var stream = file.OpenReadStream();
        var (logoUrl, error, statusCode) = await _logoService.UploadLogoAsync(
            organizerId, userId.Value, isAdmin, file.FileName, stream, file.Length, cancellationToken);

        if (logoUrl is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(new UploadOrganizerLogoResponse { LogoUrl = logoUrl });
    }

    [HttpGet("{organizerId}/logo")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Logo organizace")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "image/jpeg", "image/png", "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLogo(Guid organizerId, CancellationToken cancellationToken)
    {
        var (fileBytes, contentType, error, statusCode) = await _logoService.GetLogoAsync(organizerId, cancellationToken);

        if (fileBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(fileBytes, contentType!);
    }

    [HttpGet("{organizerId}/privacy-policy")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Zásady zpracování údajů organizace")]
    [Authorize]
    [ProducesResponseType(typeof(OrganizerPrivacyPolicyResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerPrivacyPolicy(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Forbid();

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _privacyPolicyService.GetAsync(
            organizerId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPut("{organizerId}/registration-notice")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(OrganizerPrivacyPolicyResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateRegistrationNotice(Guid organizerId, [FromBody] UpdateRegistrationNoticeRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();
        var (response, error, status) = await _privacyPolicyService.UpdateRegistrationNoticeAsync(
            organizerId, userId, _currentUserService.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    [HttpPut("{organizerId}/privacy-policy")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit zásady zpracování údajů organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(OrganizerPrivacyPolicyResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateOrganizerPrivacyPolicy(
        Guid organizerId,
        [FromBody] UpdateOrganizerPrivacyPolicyRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var userId = _currentUserService.UserId;
        if (userId is null)
            return Forbid();

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _privacyPolicyService.UpsertAsync(
            organizerId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
