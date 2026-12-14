namespace Tabormat.Shared.DTOs;

/// <summary>
/// The urge of the parents of an event to complete a document (W1, D-142): the e-mail <c>document_missing_reminder</c> goes to the parents of the applications that have no document
/// of the chosen type or one that does not count (rejected, or valid for too short a time), each with the list of his own. The text is the template of the event, so nobody types it here.
/// </summary>
public class MissingDocumentsReminderRequest
{
    /// <summary>The required document to urge; null urges every document that is missing, rejected or invalid.</summary>
    public Guid? RequiredDocumentId { get; set; }
}

/// <summary>One required document of the event with how many applications lack it (the choice of the form of the urge).</summary>
public class MissingDocumentsReminderDocumentResponse
{
    public Guid RequiredDocumentId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The applications that have no such document, only a rejected one or one that is valid for too short a time.</summary>
    public int ApplicationCount { get; set; }
}

/// <summary>One application the urge is for: the child and what the parent is asked for (the same sentences as in the readiness).</summary>
public class MissingDocumentsReminderRecipientResponse
{
    public Guid ApplicationId { get; set; }

    public string? ChildName { get; set; }

    /// <summary>False when the application has no address of the parent: the e-mail cannot reach it.</summary>
    public bool HasParentEmail { get; set; }

    public List<string> Items { get; set; } = new();
}

/// <summary>What the urge would do, with nothing sent: who gets it, how many e-mails it makes and what the first parent would read.</summary>
public class MissingDocumentsReminderPreviewResponse
{
    /// <summary>The document the preview is for; null for every document.</summary>
    public Guid? RequiredDocumentId { get; set; }

    /// <summary>The required documents of the event, each with the number of applications that lack it (the ones without a gap too), for the choice.</summary>
    public List<MissingDocumentsReminderDocumentResponse> Documents { get; set; } = new();

    public List<MissingDocumentsReminderRecipientResponse> Recipients { get; set; } = new();

    /// <summary>The applications the e-mail would reach (the ones with an address of the parent).</summary>
    public int ApplicationCount { get; set; }

    /// <summary>The e-mails it makes: one per address of a parent, where siblings share it.</summary>
    public int ParentCount { get; set; }

    /// <summary>The applications that lack the document and have no address of the parent: nobody is written to for them.</summary>
    public int WithoutEmailCount { get; set; }

    /// <summary>The subject of the e-mail as the first parent would read it; null when nobody gets one.</summary>
    public string? Subject { get; set; }

    /// <summary>The body of the e-mail (sanitized HTML) as the first parent would read it; null when nobody gets one.</summary>
    public string? Body { get; set; }
}
