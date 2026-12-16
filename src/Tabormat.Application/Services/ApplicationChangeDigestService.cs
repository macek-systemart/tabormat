using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationChangeDigestService"/>
/// <remarks>
/// It reads the rows of the history that nobody has been told about, never a value of a field: <see cref="ApplicationChangeMessages.DigestBody"/> names the child, the event and the labels of the changed
/// fields, so a birth number, a health field or a sensitive answer cannot reach the e-mail (a row of such a field has no value anyway, D-144). The rows are marked with a conditional update in the same transaction
/// as the e-mail is queued, so two instances never send the same digest and a digest that was not queued leaves its rows unnotified for the next run; a failure is logged (the kind of exception only).
/// </remarks>
public class ApplicationChangeDigestService(
    IApplicationChangeRepository changes,
    IOrganizerMailSettingsRepository mailSettings,
    IChildInfoRepository children,
    IEmailQueueService emailQueue,
    IEmailTemplateRenderer renderer,
    IUnitOfWork unitOfWork,
    IOptions<ChangeDigestSettings> options,
    TimeProvider time,
    ILogger<ApplicationChangeDigestService> logger) : IApplicationChangeDigestService
{
    private readonly ChangeDigestSettings _settings = options.Value;

    public async Task<int> SendDigestsAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var rows = await changes.GetUnnotifiedAsync(now.AddMinutes(-_settings.GracePeriodMinutes), _settings.MaxRowsPerRun, cancellationToken);
        var sent = 0;
        foreach (var organizerRows in rows.GroupBy(r => r.Application.Camp.OrganizerId))
        {
            try
            {
                if (await SendDigestAsync(organizerRows.ToList(), now, cancellationToken))
                {
                    sent++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("The digest of the changes of applications could not be sent to organizer {OrganizerId} ({ExceptionType})", organizerRows.Key, ex.GetType().Name);
            }
        }

        return sent;
    }

    private async Task<bool> SendDigestAsync(List<ApplicationChangeLog> rows, DateTime now, CancellationToken cancellationToken)
    {
        var organizer = rows[0].Application.Camp.Organizer;
        var ids = rows.Select(r => r.Id).ToList();
        var setting = await mailSettings.GetReadOnlyByOrganizerIdAsync(rows[0].Application.Camp.OrganizerId, cancellationToken);
        var mode = setting?.ChangeNotification ?? ChangeNotificationMode.Digest;
        var email = organizer?.ContactEmail;
        if (mode == ChangeNotificationMode.Off || string.IsNullOrWhiteSpace(email) || AnonymizedAccount.IsUndeliverable(email))
        {
            // Nobody is to be told (or there is nobody to tell): the rows are done, they must not wait for ever.
            await changes.MarkNotifiedAsync(ids, now, cancellationToken);
            return false;
        }

        var applicationIds = rows.Select(r => r.ApplicationId).Distinct().ToList();
        var childByApplication = await ParticipantLookups.LoadChildInfosAsync(children, applicationIds, cancellationToken);
        var entries = rows
            .GroupBy(r => r.ApplicationId)
            .Select(g =>
            {
                var application = g.First().Application;
                childByApplication.TryGetValue(g.Key, out var child);
                return new ApplicationChangeMessages.DigestEntry(
                    application.Camp.Name,
                    child is null ? null : $"{child.FirstName} {child.LastName}",
                    g.OrderBy(r => r.ChangedAt).Select(r => r.FieldLabel).Distinct().ToList(),
                    renderer.BuildOrganizerApplicationUrl(application.CampId, application.Id));
            })
            .OrderBy(e => e.CampName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(e => e.ChildName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        try
        {
            // The claim and the e-mail stand or fall together: rows marked as told without a queued e-mail would never be told about again.
            return await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                if (await changes.MarkNotifiedAsync(ids, now, ct) != ids.Count)
                {
                    throw new ChangesClaimedElsewhereException();
                }

                if (!await emailQueue.PublishEmailAsync(new EmailMessage
                {
                    TemplateCode = ApplicationChangeMessages.DigestTemplateCode,
                    NoticeToOrganizerId = organizer!.Id,
                    To = email.Trim(),
                    ToName = organizer.OrganizationName,
                    Subject = $"Souhrn změn přihlášek ({entries.Count})",
                    Body = ApplicationChangeMessages.DigestBody(entries),
                    CorrelationId = Guid.NewGuid(),
                }, ct))
                {
                    throw new EmailNotQueuedException();
                }

                return true;
            }, cancellationToken);
        }
        catch (ChangesClaimedElsewhereException)
        {
            // Another instance marked some of the rows and sends them; this claim is rolled back.
            return false;
        }
    }
}
