using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Data;

public class TabormatDbContext : DbContext
{
    public TabormatDbContext(DbContextOptions<TabormatDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<ParentProfile> ParentProfiles => Set<ParentProfile>();

    public DbSet<Organizer> Organizers => Set<Organizer>();

    public DbSet<OrganizerMember> OrganizerMembers => Set<OrganizerMember>();

    public DbSet<TeamInvitation> TeamInvitations => Set<TeamInvitation>();

    public DbSet<OrganizerBillingInfo> OrganizerBillingInfos => Set<OrganizerBillingInfo>();

    public DbSet<Camp> Camps => Set<Camp>();
    public DbSet<CampPhoto> CampPhotos => Set<CampPhoto>();

    public DbSet<CampParentInfoAttachment> CampParentInfoAttachments => Set<CampParentInfoAttachment>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    public DbSet<EmailVerificationCode> EmailVerificationCodes => Set<EmailVerificationCode>();

    public DbSet<CampRequiredDocument> CampRequiredDocuments => Set<CampRequiredDocument>();

    public DbSet<CampApplication> Applications => Set<CampApplication>();

    public DbSet<EmailSendLog> EmailSendLogs => Set<EmailSendLog>();

    public DbSet<ApplicationDocument> ApplicationDocuments => Set<ApplicationDocument>();

    public DbSet<ApplicationFile> ApplicationFiles => Set<ApplicationFile>();

    public DbSet<ApplicationConversation> ApplicationConversations => Set<ApplicationConversation>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<ConversationAttachment> ConversationAttachments => Set<ConversationAttachment>();
    public DbSet<ConversationReader> ConversationReaders => Set<ConversationReader>();
    public DbSet<ConversationDraft> ConversationDrafts => Set<ConversationDraft>();

    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();

    public DbSet<CampEmailTemplate> CampEmailTemplates => Set<CampEmailTemplate>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<InvoiceNumberCounter> InvoiceNumberCounters => Set<InvoiceNumberCounter>();

    public DbSet<ChildProfile> ChildProfiles => Set<ChildProfile>();

    public DbSet<ChildProfileLink> ChildProfileLinks => Set<ChildProfileLink>();

    public DbSet<ChildInfo> ChildInfos => Set<ChildInfo>();

    public DbSet<HealthInsuranceCompany> HealthInsuranceCompanies => Set<HealthInsuranceCompany>();

    public DbSet<PrimaryGuardian> PrimaryGuardians => Set<PrimaryGuardian>();

    public DbSet<SecondaryGuardian> SecondaryGuardians => Set<SecondaryGuardian>();

    public DbSet<ApplicationConsents> ApplicationConsents => Set<ApplicationConsents>();

    public DbSet<CustomField> CustomFields => Set<CustomField>();

    public DbSet<CustomFieldOption> CustomFieldOptions => Set<CustomFieldOption>();

    public DbSet<CustomFieldValue> CustomFieldValues => Set<CustomFieldValue>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<LoginThrottle> LoginThrottles => Set<LoginThrottle>();

    public DbSet<LoginAccountThrottle> LoginAccountThrottles => Set<LoginAccountThrottle>();

    public DbSet<LoginResetGrant> LoginResetGrants => Set<LoginResetGrant>();

    public DbSet<PasswordResetRequest> PasswordResetRequests => Set<PasswordResetRequest>();


    public DbSet<ApplicationEmailLog> ApplicationEmailLogs => Set<ApplicationEmailLog>();

    public DbSet<OrganizerPrivacyPolicy> OrganizerPrivacyPolicies => Set<OrganizerPrivacyPolicy>();

    public DbSet<OrganizerPrivacyPolicyRevision> OrganizerPrivacyPolicyRevisions => Set<OrganizerPrivacyPolicyRevision>();

    public DbSet<OrganizerConsentRevision> OrganizerConsentRevisions => Set<OrganizerConsentRevision>();

    public DbSet<OrganizerConsentTexts> OrganizerConsentTexts => Set<OrganizerConsentTexts>();


    public DbSet<OrganizerMailSettings> OrganizerMailSettings => Set<OrganizerMailSettings>();
    public DbSet<OrganizerMailbox> OrganizerMailboxes => Set<OrganizerMailbox>();
    public DbSet<OrganizerMailboxSeenUid> OrganizerMailboxSeenUids => Set<OrganizerMailboxSeenUid>();

    public DbSet<EmailOutboxMessage> EmailOutboxMessages => Set<EmailOutboxMessage>();
    public DbSet<EmailOutboxAttachmentSet> EmailOutboxAttachmentSets => Set<EmailOutboxAttachmentSet>();

    public DbSet<InboundMessage> InboundMessages => Set<InboundMessage>();

    public DbSet<InboundEmail> InboundEmails => Set<InboundEmail>();

    public DbSet<InboundEmailAttachment> InboundEmailAttachments => Set<InboundEmailAttachment>();

    public DbSet<InboundEmailReply> InboundEmailReplies => Set<InboundEmailReply>();

    public DbSet<InboundEmailReplyAttachment> InboundEmailReplyAttachments => Set<InboundEmailReplyAttachment>();

    // The OAuth sign-in of the MCP server (D-108).
    public DbSet<OAuthClient> OAuthClients => Set<OAuthClient>();

    public DbSet<OAuthAuthorizationRequest> OAuthAuthorizationRequests => Set<OAuthAuthorizationRequest>();

    public DbSet<McpGrant> McpGrants => Set<McpGrant>();

    public DbSet<McpToken> McpTokens => Set<McpToken>();

    // The keys of the REST API.
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    // The short-lived links to the documents Tabormat generated (D-108, D-113).
    public DbSet<McpDocumentLink> McpDocumentLinks => Set<McpDocumentLink>();

    // The calls of the tools that write, and the replies of the mailbox an AI assistant drafted (D-108, D-120).
    public DbSet<McpAuditEntry> McpAuditEntries => Set<McpAuditEntry>();

    public DbSet<InboxReplyDraft> InboxReplyDrafts => Set<InboxReplyDraft>();

    // The changes an AI assistant proposes and a person decides about in the app, and the quick replies of an organizer (D-123, D-124, W7).
    public DbSet<McpProposal> McpProposals => Set<McpProposal>();

    public DbSet<OrganizerReplySnippet> OrganizerReplySnippets => Set<OrganizerReplySnippet>();

    // The choices of the owner about the AI assistant of the instance: MCP on or off, the automatic use of proposals, the tools switched off.
    public DbSet<InstanceAiSettings> InstanceAiSettings => Set<InstanceAiSettings>();

    public DbSet<McpToolSetting> McpToolSettings => Set<McpToolSetting>();

    // The sign-in of parents with Google: the client of the instance, the Google accounts tied to accounts and the sign-ins under way.
    public DbSet<InstanceSignInSettings> InstanceSignInSettings => Set<InstanceSignInSettings>();

    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();

    public DbSet<ExternalSignInRequest> ExternalSignInRequests => Set<ExternalSignInRequest>();

    // The passkeys of parents and the ceremonies under way (WebAuthn).
    public DbSet<PasskeyCredential> PasskeyCredentials => Set<PasskeyCredential>();

    public DbSet<PasskeyChallenge> PasskeyChallenges => Set<PasskeyChallenge>();

    // Changes after sending, transport and handover (D-143 to D-146, W2).
    public DbSet<ApplicationChangeRequest> ApplicationChangeRequests => Set<ApplicationChangeRequest>();

    public DbSet<ApplicationChangeLog> ApplicationChangeLogs => Set<ApplicationChangeLog>();

    public DbSet<CampTransportOption> CampTransportOptions => Set<CampTransportOption>();

    public DbSet<ApplicationLogistics> ApplicationLogistics => Set<ApplicationLogistics>();

    public DbSet<AuthorizedPickupPerson> AuthorizedPickupPersons => Set<AuthorizedPickupPerson>();

    // The offers of a place to the waiting applications of a full event (D-129).
    public DbSet<WaitlistOffer> WaitlistOffers => Set<WaitlistOffer>();

    // The e-mails the public demo caught instead of sending them (Demo:Enabled); empty outside a demo.
    public DbSet<DemoEmail> DemoEmails => Set<DemoEmail>();

    // The audit of the instance: what a person did with the instance as a whole (backups, updates).
    public DbSet<InstanceAuditEntry> InstanceAuditEntries => Set<InstanceAuditEntry>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeDateTimesToUtc();
        if (UsersWhoseAccessChanged() is { Count: > 0 } changed)
        {
            RevokeMcpGrants(McpGrants.Where(g => changed.Contains(g.UserId) && g.RevokedAt == null).ToList());
        }

        if (UsersWhoseKeysEnd() is { Count: > 0 } ended)
        {
            RevokeApiKeys(ApiKeys.Where(k => ended.Contains(k.UserId) && k.RevokedAt == null).ToList());
        }

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        NormalizeDateTimesToUtc();
        if (UsersWhoseAccessChanged() is { Count: > 0 } changed)
        {
            RevokeMcpGrants(await McpGrants.Where(g => changed.Contains(g.UserId) && g.RevokedAt == null).ToListAsync(cancellationToken));
        }

        if (UsersWhoseKeysEnd() is { Count: > 0 } ended)
        {
            RevokeApiKeys(await ApiKeys.Where(k => ended.Contains(k.UserId) && k.RevokedAt == null).ToListAsync(cancellationToken));
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// The users this save changes the role or the security stamp of (a new password, a reset, another role). The AI applications a user has connected were
    /// authorized as the account was, so the same save ends them (D-108): revoked in the same transaction as the change, not left to be noticed at the next use,
    /// because a role changed and changed back would otherwise bring a paused grant back to life.
    /// </summary>
    private List<Guid> UsersWhoseAccessChanged() =>
        [.. ChangeTracker.Entries<User>()
            .Where(e => e.State == EntityState.Modified && (HasChanged(e.Property(u => u.Role)) || HasChanged(e.Property(u => u.SecurityStamp))))
            .Select(e => e.Entity.Id)];

    private static bool HasChanged<TProperty>(PropertyEntry<User, TProperty> property) =>
        property.IsModified && !Equals(property.OriginalValue, property.CurrentValue);

    private static void RevokeMcpGrants(List<McpGrant> grants)
    {
        var now = DateTime.UtcNow;
        foreach (var grant in grants)
        {
            grant.RevokedAt = now;
            grant.RevokedReason = McpGrant.AccountChangedReason;
        }
    }

    /// <summary>
    /// The users this save gives another role to or deletes: their keys of the REST API end with the same save, so a role changed back does not bring a key back to life. A new password
    /// (another security stamp) leaves the keys alone on purpose.
    /// </summary>
    private List<Guid> UsersWhoseKeysEnd() =>
        [.. ChangeTracker.Entries<User>()
            .Where(e => e.State == EntityState.Modified && (HasChanged(e.Property(u => u.Role)) || HasChanged(e.Property(u => u.DeletedAt))))
            .Select(e => e.Entity.Id)];

    private static void RevokeApiKeys(List<ApiKey> keys)
    {
        var now = DateTime.UtcNow;
        foreach (var key in keys)
        {
            key.RevokedAt = now;
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TabormatDbContext).Assembly);

        // Hledání bez diakritiky (D-047): PostgreSQL unaccent z rozšíření, které zakládá migrace (Initial).
        modelBuilder.HasPostgresExtension("unaccent");
        modelBuilder.HasDbFunction(typeof(SearchDbFunctions).GetMethod(nameof(SearchDbFunctions.Unaccent), [typeof(string)])!)
            .HasName("unaccent")
            .IsBuiltIn();
    }

    /// <summary>
    /// Iterates over all Added/Modified entities and converts any DateTime property with Kind != Utc to UTC.
    /// This prevents PostgreSQL 'timestamp with time zone' errors when DateTime values arrive with
    /// Kind=Unspecified (e.g., from JSON deserialization of frontend date picker values), which are taken as UTC.
    /// A Local value is converted to the same instant (as UtcDateTimeModelBinder.ToUtc does), not relabelled.
    /// </summary>
    internal void NormalizeDateTimesToUtc()
    {
        var entries = ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified);

        foreach (var entry in entries)
        {
            var entity = entry.Entity;
            var entityType = entity.GetType();

            foreach (var prop in entityType.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite) continue;

                if (prop.PropertyType == typeof(DateTime))
                {
                    var dt = (DateTime)prop.GetValue(entity)!;
                    if (dt.Kind != DateTimeKind.Utc)
                        prop.SetValue(entity, ToUtc(dt));
                }
                else if (prop.PropertyType == typeof(DateTime?))
                {
                    var dt = (DateTime?)prop.GetValue(entity);
                    if (dt.HasValue && dt.Value.Kind != DateTimeKind.Utc)
                        prop.SetValue(entity, ToUtc(dt.Value));
                }
            }
        }
    }

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
