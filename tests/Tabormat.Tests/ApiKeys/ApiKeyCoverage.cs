namespace Tabormat.Tests.ApiKeys;

/// <summary>
/// The operations of the API a key of the REST API never reaches, with the reason of each. Every action of every controller is either marked with <c>[ApiKeyAllowed]</c> or listed here
/// (<see cref="ApiKeyCoverageTests"/>), so a new endpoint fails the test until somebody decides; until then the server refuses it to the keys (default deny). The operations whose mark differs from what the HTTP
/// method suggests are listed too, with the reason.
/// </summary>
public static class ApiKeyCoverage
{
    private const string SignIn = "Sign-in, registration, passwords and sessions belong to the person in the application; a key must not get its owner's account.";
    private const string Team = "Only the owner manages team accounts and invitations in the application, never a program with a key.";
    private const string Keys = "A key must not make, list or revoke keys: a leaked one would give itself successors with more access.";
    private const string Backups = "A backup holds every personal datum and the keys of the instance; it is downloaded by the owner after giving the password again.";
    private const string Ai = "Connecting AI applications, their settings and their proposals are decisions of a person in the application.";
    private const string Setup = "The first run creates the owner with the setup token of the operator; there is no key yet.";
    private const string MailPassword = "Saves or uses the password of the mail server or of the mailbox.";
    private const string Erasure = "Deleting an account or erasing a parent is irreversible and stays with a person in the application.";
    private const string Parent = "An operation of a parent; a key belongs to the organizer.";
    private const string Conversation = "Private messages, files and read positions belong to the family and individual team members, never to an API key.";
    private const string Demo = "A tool of the public demo, where no key can be created.";
    private const string Browser = "A file of the web application for the browser.";
    private const string ParentSignIn = "The Google client signs the parents in; a key that read or changed it could send their sign-in to another project.";

    /// <summary>Action name → why no key reaches it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Closed = new Dictionary<string, string>
    {
        ["ListConsentRevisions"] = "The private library of legal texts belongs to the organizer and the leaders, not a program with a key.",
        ["CreateConsentRevision"] = "Only the owner writes the legal texts in the application.",
        ["GetApplicationConversation"] = Conversation,
        ["ListApplicationConversations"] = Conversation,
        ["GetParentConversationUnread"] = Conversation,
        ["SendConversationMessage"] = Conversation,
        ["GetConversationAttachment"] = Conversation,
        ["MarkConversationRead"] = Conversation,
        ["ResolveConversation"] = Conversation,
        ["GetTeam"] = Team,
        ["InviteTeamMember"] = Team,
        ["CancelTeamInvitation"] = Team,
        ["ChangeTeamRole"] = Team,
        ["RemoveTeamMember"] = Team,
        ["ValidateTeamInvitation"] = SignIn,
        ["AcceptTeamInvitation"] = SignIn,
        ["AcceptWaitlistOffer"] = Parent,
        ["ApplyMcpProposal"] = Ai,
        ["ApproveOAuthConnection"] = Ai,
        ["CancelApplication"] = Parent,
        ["ChangePassword"] = SignIn,
        ["UnlinkGoogle"] = SignIn,
        ["StartGoogleSignIn"] = SignIn,
        ["StartGoogleLink"] = SignIn,
        ["SetPassword"] = SignIn,
        ["GetParentProfile"] = SignIn,
        ["UpdateParentProfile"] = SignIn,
        ["SendParentContactCode"] = SignIn,
        ["SetParentContactEmail"] = SignIn,
        ["RemoveParentContactEmail"] = SignIn,
        ["GetSignInMethods"] = SignIn,
        ["CompleteGoogleSignIn"] = SignIn,
        ["CompleteGoogleLink"] = SignIn,
        ["StartPasskeyRegistration"] = SignIn,
        ["RegisterPasskey"] = SignIn,
        ["DeletePasskey"] = SignIn,
        ["StartPasskeySignIn"] = SignIn,
        ["CompletePasskeySignIn"] = SignIn,
        ["CompleteSetup"] = Setup,
        ["CreateApiKey"] = Keys,
        ["CreateApplication"] = Parent,
        ["CreateBackupDownloadLink"] = Backups,
        ["CreateChangeRequest"] = Parent,
        ["CreateDemoOrganizer"] = Demo,
        ["DeclineWaitlistOffer"] = Parent,
        ["DeleteDocument"] = Parent,
        ["DeleteDraft"] = Parent,
        ["DeleteOrganizerMailbox"] = MailPassword,
        ["DeleteOwnAccount"] = Erasure,
        ["DeleteParentApplicationFile"] = Parent,
        ["DenyOAuthConnection"] = Ai,
        ["DiscardMcpProposal"] = Ai,
        ["DisconnectMcpGrant"] = Ai,
        ["DownloadBackup"] = Backups,
        ["EraseParentAccount"] = Erasure,
        ["FindReusableDocuments"] = Parent,
        ["ForgotPassword"] = SignIn,
        ["GetBackupOverview"] = Backups,
        ["GetBrandingCss"] = Browser,
        ["GetDemoEmail"] = Demo,
        ["GetManifest"] = Browser,
        ["GetMcpProposal"] = Ai,
        ["GetMcpSettings"] = Ai,
        ["GetMyChildren"] = Parent,
        ["CreateChildProfile"] = Parent,
        ["UpdateChildProfile"] = Parent,
        ["DeleteChildProfile"] = Parent,
        ["LinkChildApplication"] = Parent,
        ["GetChildPrefill"] = Parent,
        ["GetMyApplications"] = Parent,
        ["GetMyCatalogCamps"] = Parent,
        ["GetOAuthRequest"] = Ai,
        ["GetParentApplicationForm"] = Parent,
        ["GetParentApplicationFormPdf"] = Parent,
        ["GetReusableDocumentsOfApplication"] = Parent,
        ["GetSetupStatus"] = Setup,
        ["GetSignInSettings"] = ParentSignIn,
        ["ListApiKeys"] = Keys,
        ["ListDemoEmails"] = Demo,
        ["ListMcpAuditEntries"] = Ai,
        ["ListMcpGrants"] = Ai,
        ["ListMcpProposals"] = Ai,
        ["Login"] = SignIn,
        ["OpenMcpDocumentLink"] = Ai,
        ["RefreshToken"] = SignIn,
        ["Register"] = SignIn,
        ["RequestEarlyPickup"] = Parent,
        ["ResendVerificationCode"] = SignIn,
        ["ResetPassword"] = SignIn,
        ["ReuseDocument"] = Parent,
        ["RevokeApiKey"] = Keys,
        ["RevokeToken"] = SignIn,
        ["SendSetupCode"] = Setup,
        ["SubmitApplication"] = Parent,
        ["TestOrganizerMailbox"] = MailPassword,
        ["TestOrganizerSmtp"] = MailPassword,
        ["TriggerDeployHook"] = "Starts the update of the whole instance; the owner starts it in the application.",
        ["TurnOffGoogleSignIn"] = ParentSignIn,
        ["UpdateCustomFieldValues"] = Parent,
        ["UpdateMcpSettings"] = Ai,
        ["UpdateMcpTools"] = Ai,
        ["UpdateOrganizerMailSettings"] = MailPassword,
        ["UpdateOrganizerMailbox"] = MailPassword,
        ["UpdateRegistrationNotice"] = ParentSignIn,
        ["UpdateSignInSettings"] = ParentSignIn,
        ["UploadCustomFieldFile"] = Parent,
        ["UploadDocument"] = Parent,
        ["UploadParentApplicationFile"] = Parent,
        ["UpsertChildInfo"] = Parent,
        ["UpsertConsents"] = Parent,
        ["UpsertGuardians"] = Parent,
        ["ValidateResetPasswordToken"] = SignIn,
        ["VerifyEmail"] = SignIn,
        ["WithdrawChangeRequest"] = Parent,
        ["WithdrawEarlyPickup"] = Parent,
    };

    /// <summary>Not a GET and still only reading, so a key that only reads may call it: action name → why.</summary>
    public static readonly IReadOnlyDictionary<string, string> ReadingWithBody = new Dictionary<string, string>
    {
        ["ExportPrintForms"] = "Takes the chosen applications in the body.",
        ["ExportSelectedParticipantsCsv"] = "Takes the chosen applications in the body.",
        ["ExportSelectedParticipantsExcel"] = "Takes the chosen applications in the body.",
        ["ListBulkEmailRecipients"] = "Counts the recipients of a text in the body, nothing is sent.",
        ["PreviewBulkEmail"] = "Renders a text in the body, nothing is sent.",
        ["PreviewOrganizerEmailSignature"] = "Renders a signature in the body, nothing is saved.",
        ["RenderReplySnippet"] = "Fills a quick reply with the data of an application, nothing is sent.",
    };
}
