using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The page "AI asistent → Nástroje": the owner of the instance turns the MCP server off and on for every connected AI application (the parents' too), turns the automatic
/// use of proposals on (a warning first), gives the AI applications access to every value of the data (a confirmation first) and switches single tools. Only an account with the profile of an organizer may (the administrator passes
/// the policy and is refused here). An AI client never reaches it: it is REST with the JWT of the application. Turning the automatic use on takes the confirmed warning and the
/// password of the account (checked like a sign-in, through the counters of <see cref="LoginLockout"/>), so a stolen token or a script in the page cannot turn on what lifts the step
/// of a person; turning it on and off goes to the audit of the instance, a wrong password too, and turning it on e-mails the sign-in address of who did it. The
/// access to every value takes one confirmation that the responsibility is the organizer's and no password; turning it on and off goes to the audit of the instance. A save writes only the switches
/// the request names, and one that names the automatic use writes only while it is still what the save decided from: a save that read "already on" cannot keep it on without the
/// password when another save turned it off between its read and its write (409, nothing saved or audited). A save forgets the kept state of <see cref="McpInstanceState"/>, so this instance of
/// the API applies it at once. The log says what changed and who did it, nothing else.
/// </summary>
public sealed class McpInstanceSettingsService(
    IMcpInstanceSettingsRepository repository, IOrganizerRepository organizers, IUserRepository users, IPasswordConfirmationService passwordConfirmation,
    IInstanceAuditService audit, IAiAutoApplyNotificationService notifications, McpInstanceState state, TimeProvider time, ILogger<McpInstanceSettingsService> logger)
{
    public const string NoOrganizerText = "Nastavení AI asistenta mění jen pořadatel.";

    public const string ConfirmAutoApplyText =
        "Automatické použití návrhů AI je potřeba potvrdit: text od AI se tak k rodičům a veřejnosti dostane bez kontroly člověka.";

    public const string PasswordRequiredText = "Automatické použití návrhů AI zapnete jen s heslem k účtu.";

    public const string WrongPasswordText = "Heslo je nesprávné.";

    public const string ConfirmSensitiveDataText =
        "Přístup AI ke všem údajům je potřeba potvrdit: za zpracování údajů dětí a rodičů připojenou AI aplikací odpovídá pořadatel.";

    public const string TooManyToolsText = "Najednou lze přepnout nejvýše 200 nástrojů.";

    public const string ChangedMeanwhileText = "Nastavení se mezitím změnilo. Načtěte stránku znovu.";

    public static string UnknownToolText(string name) => $"Neznámý nástroj: {name}.";

    public async Task<(McpSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerText, StatusCodes.Status403Forbidden);
        }

        return (await ResponseAsync(cancellationToken), null, StatusCodes.Status200OK);
    }

    /// <summary>
    /// Saves the switches the request names. Turning the automatic use on: without the confirmed warning or the password 400 (the access to every value: without its confirmation 400), a locked password check 429, a wrong password 400 and
    /// an entry of the audit; the automatic use changed by another save since this one read it 409 <see cref="ChangedMeanwhileText"/>. <paramref name="clientNetwork"/> is the network of
    /// the client (<c>ClientNetwork.PartitionKey</c>) for the counters and the audit.
    /// </summary>
    public async Task<(McpSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid userId, UpdateMcpSettingsRequest request, string clientNetwork, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerText, StatusCodes.Status403Forbidden);
        }

        var stored = await repository.GetSettingsAsync(cancellationToken) ?? new InstanceAiSettings();
        // A switch left out stays as stored: the page of another organizer with an older state of one switch does not turn the other back.
        var enabled = request.Enabled ?? stored.McpEnabled;
        var autoApply = request.AutoApplyProposals ?? stored.AutoApplyProposals;
        var autoApplySwitched = autoApply != stored.AutoApplyProposals;
        var allowSensitiveData = request.AllowSensitiveData ?? stored.AllowSensitiveData;
        var sensitiveDataSwitched = allowSensitiveData != stored.AllowSensitiveData;
        if (sensitiveDataSwitched && allowSensitiveData && !request.ConfirmSensitiveDataRisk)
        {
            return (null, ConfirmSensitiveDataText, StatusCodes.Status400BadRequest);
        }

        User? turnedOnBy = null;
        // Turning it on needs the warning read and the password; keeping it on or turning it off does not.
        if (autoApplySwitched && autoApply)
        {
            if (!request.ConfirmAutoApplyRisk)
            {
                return (null, ConfirmAutoApplyText, StatusCodes.Status400BadRequest);
            }

            if (string.IsNullOrEmpty(request.Password))
            {
                return (null, PasswordRequiredText, StatusCodes.Status400BadRequest);
            }

            var user = await users.GetByIdAsync(userId, cancellationToken);
            if (user is null || user.DeletedAt is not null)
            {
                return (null, NoOrganizerText, StatusCodes.Status403Forbidden);
            }

            switch (await passwordConfirmation.ConfirmAsync(user, request.Password, clientNetwork, cancellationToken))
            {
                case PasswordConfirmationResult.Locked:
                    return (null, PasswordConfirmationService.LockedMessage, StatusCodes.Status429TooManyRequests);
                case PasswordConfirmationResult.Wrong:
                    await audit.RecordAsync(InstanceAuditActions.AiAutoApplyWrongPassword, userId, null, clientNetwork, cancellationToken);
                    return (null, WrongPasswordText, StatusCodes.Status400BadRequest);
            }

            turnedOnBy = user;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var mcpSwitched = enabled != stored.McpEnabled;
        // Whether the password was needed came from the stored automatic use: the save holds only while it is still that value. A switch left out is not written at all.
        var saved = await repository.SaveSettingsAsync(new InstanceAiSettingsUpdate(
            McpEnabled: request.Enabled,
            ExpectedAutoApply: request.AutoApplyProposals is null ? null : stored.AutoApplyProposals,
            AutoApplyProposals: autoApplySwitched ? autoApply : null,
            AllowSensitiveData: sensitiveDataSwitched ? allowSensitiveData : null,
            UserId: userId,
            Now: now), cancellationToken);
        state.Invalidate();
        if (!saved)
        {
            return (null, ChangedMeanwhileText, StatusCodes.Status409Conflict);
        }

        if (mcpSwitched)
        {
            logger.LogInformation("The AI assistant (MCP) of the instance was turned {State} by user {UserId}.", enabled ? "on" : "off", userId);
        }

        if (autoApplySwitched)
        {
            logger.LogInformation("The automatic use of AI proposals was turned {State} by user {UserId}.", autoApply ? "on" : "off", userId);
            await audit.RecordAsync(autoApply ? InstanceAuditActions.AiAutoApplyOn : InstanceAuditActions.AiAutoApplyOff, userId, null, clientNetwork, cancellationToken);
        }

        if (sensitiveDataSwitched)
        {
            logger.LogInformation("The access of AI applications to every value of the data was turned {State} by user {UserId}.", allowSensitiveData ? "on" : "off", userId);
            await audit.RecordAsync(allowSensitiveData ? InstanceAuditActions.AiSensitiveDataOn : InstanceAuditActions.AiSensitiveDataOff, userId, null, clientNetwork, cancellationToken);
        }

        if (turnedOnBy is not null)
        {
            try
            {
                await notifications.NotifyEnabledAsync(turnedOnBy.Email, now, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The switch is saved and in the audit; a queue that is down does not undo it.
                logger.LogWarning(ex, "The e-mail that the automatic use of AI proposals was turned on was not queued for user {UserId}.", userId);
            }
        }

        return (await ResponseAsync(cancellationToken), null, StatusCodes.Status200OK);
    }

    /// <summary>Switches the named tools; a name the server does not have is refused before anything is saved, and a name given twice keeps its last switch.</summary>
    public async Task<(McpSettingsResponse? Response, string? Error, int StatusCode)> UpdateToolsAsync(
        Guid userId, UpdateMcpToolsRequest request, CancellationToken cancellationToken = default)
    {
        if (!await organizers.ExistsByUserIdAsync(userId, cancellationToken))
        {
            return (null, NoOrganizerText, StatusCodes.Status403Forbidden);
        }

        if (request.Tools.Count > UpdateMcpToolsRequest.MaxTools)
        {
            return (null, TooManyToolsText, StatusCodes.Status400BadRequest);
        }

        var switches = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var tool in request.Tools)
        {
            if (McpToolGroups.Find(tool.Name) is null)
            {
                return (null, UnknownToolText(tool.Name), StatusCodes.Status400BadRequest);
            }

            switches[tool.Name] = tool.Enabled;
        }

        await repository.SaveToolsAsync([.. switches.Select(pair => (pair.Key, pair.Value))], userId, time.GetUtcNow().UtcDateTime, cancellationToken);
        state.Invalidate();

        if (switches.Count > 0)
        {
            logger.LogInformation("MCP tools were switched by user {UserId}: off {Off}, on {On}.", userId,
                string.Join(", ", switches.Where(pair => !pair.Value).Select(pair => pair.Key)), string.Join(", ", switches.Where(pair => pair.Value).Select(pair => pair.Key)));
        }

        return (await ResponseAsync(cancellationToken), null, StatusCodes.Status200OK);
    }

    private async Task<McpSettingsResponse> ResponseAsync(CancellationToken cancellationToken)
    {
        var snapshot = await state.GetAsync(cancellationToken);
        var stored = await repository.GetSettingsAsync(cancellationToken);
        return new McpSettingsResponse
        {
            Configured = snapshot.Configured,
            NotConfiguredReason = snapshot.NotConfiguredReason,
            Enabled = snapshot.EnabledByOwner,
            Available = snapshot.Available,
            AutoApplyProposals = snapshot.AutoApplyProposals,
            AutoApplyChangedAt = stored?.AutoApplyChangedAt,
            AllowSensitiveData = snapshot.AllowSensitiveData,
            Tools =
            [
                .. McpToolGroups.All.Select(tool => new McpToolSettingResponse
                {
                    Name = tool.Name,
                    Title = tool.Title,
                    Group = tool.Group,
                    Access = tool.Access,
                    Roles = [.. tool.Roles],
                    Enabled = !snapshot.IsToolDisabled(tool.Name),
                    NeedsAllData = McpToolSwitches.NeedsAllData(tool.Name),
                }),
            ],
        };
    }
}
