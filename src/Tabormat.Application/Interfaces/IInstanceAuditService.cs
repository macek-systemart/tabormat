namespace Tabormat.Application.Interfaces;

/// <summary>
/// The audit of the instance: what a person did with the instance as a whole (backups, updates), not with the data of a tenant. Only human actions are
/// recorded, never an automatic one (a dump before migrations is not recorded, its file is the record).
/// </summary>
public interface IInstanceAuditService
{
    /// <summary>
    /// Records <paramref name="action"/> (one of <see cref="InstanceAuditActions"/>) of <paramref name="userId"/> with a short <paramref name="detail"/>
    /// (at most 200 characters, never personal data or a secret) and the network of the client (<c>ClientNetwork.PartitionKey</c>, never the whole address).
    /// </summary>
    Task RecordAsync(string action, Guid? userId, string? detail, string? clientNetwork, CancellationToken cancellationToken = default);
}

/// <summary>The actions of <see cref="IInstanceAuditService"/> (at most 40 characters each).</summary>
public static class InstanceAuditActions
{
    /// <summary>The owner was given a link to download a backup.</summary>
    public const string BackupLink = "backup.link";

    /// <summary>A backup was downloaded to the end (the detail carries its size).</summary>
    public const string BackupDownloaded = "backup.downloaded";

    /// <summary>A download of a backup broke off before the end.</summary>
    public const string BackupAborted = "backup.aborted";

    /// <summary>A wrong password was given for a backup.</summary>
    public const string BackupWrongPassword = "backup.wrong-password";

    /// <summary>The owner started the deploy hook of the hosting (an update).</summary>
    public const string UpdateDeployHook = "update.deploy-hook";

    /// <summary>The automatic use of AI proposals was turned on (after the warning and the password).</summary>
    public const string AiAutoApplyOn = "ai.auto-apply.on";

    /// <summary>The automatic use of AI proposals was turned off.</summary>
    public const string AiAutoApplyOff = "ai.auto-apply.off";

    /// <summary>A wrong password was given to turn the automatic use of AI proposals on.</summary>
    public const string AiAutoApplyWrongPassword = "ai.auto-apply.wrong-password";

    /// <summary>The access of AI applications to every value of the data was turned on (after the confirmation).</summary>
    public const string AiSensitiveDataOn = "ai.sensitive-data.on";

    /// <summary>The access of AI applications to every value of the data was turned off.</summary>
    public const string AiSensitiveDataOff = "ai.sensitive-data.off";

    /// <summary>A key of the REST API was made (the detail says what it may do).</summary>
    public const string ApiKeyCreated = "api-key.created";

    /// <summary>A key of the REST API was revoked.</summary>
    public const string ApiKeyRevoked = "api-key.revoked";

    /// <summary>A wrong password was given for a new key of the REST API.</summary>
    public const string ApiKeyWrongPassword = "api-key.wrong-password";

    /// <summary>The sign-in of parents with Google was set up or its client changed (the detail says what changed, never the secret).</summary>
    public const string GoogleSignInSaved = "sign-in.google.saved";

    /// <summary>The sign-in of parents with Google was turned off: the client ID and the secret are gone.</summary>
    public const string GoogleSignInOff = "sign-in.google.off";
}
