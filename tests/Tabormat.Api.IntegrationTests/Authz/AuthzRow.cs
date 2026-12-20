using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tabormat.Application.Authorization;

namespace Tabormat.Api.IntegrationTests.Authz;

/// <summary>The authorization declared on the endpoint (<c>[Authorize(Policy = ...)]</c> or a plain <c>[Authorize]</c>).</summary>
public enum Gate
{
    /// <summary><c>RequireOrganizer</c>: organizers and the admin pass the policy, parents get 403.</summary>
    Organizer,

    /// <summary><c>RequireParent</c>: parents and the admin pass the policy, organizers get 403.</summary>
    Parent,

    /// <summary>A plain <c>[Authorize]</c>: any signed-in user passes, the service decides by role and ownership.</summary>
    Authenticated,
}

/// <summary>How the API refuses an actor that is signed in with a fitting role but is not allowed to touch the resource.</summary>
public enum Denial
{
    /// <summary>403 from the ownership check of the service.</summary>
    Forbidden,

    /// <summary>404: the resource must not reveal its existence to this caller.</summary>
    NotFound,

    /// <summary>
    /// 200 for a bulk request whose items are authorized one by one: nothing is processed, every item is reported
    /// as failed (<c>successCount</c> is 0).
    /// </summary>
    BulkItemsRejected,
}

/// <summary>The answer to one request of the matrix.</summary>
public sealed record Reply(int Status, byte[] Bytes)
{
    public string Text => Encoding.UTF8.GetString(Bytes);

    /// <summary>The text of every entry when the answer is a ZIP archive (an xlsx workbook, the print forms), else empty.</summary>
    public string ArchiveText()
    {
        if (Bytes.Length < 4 || Bytes[0] != (byte)'P' || Bytes[1] != (byte)'K')
        {
            return "";
        }
        using var archive = new ZipArchive(new MemoryStream(Bytes));
        var text = new StringBuilder();
        foreach (var entry in archive.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            text.Append(reader.ReadToEnd());
        }
        return text.ToString();
    }

    public int? SuccessCount()
    {
        try
        {
            using var json = JsonDocument.Parse(Bytes);
            return json.RootElement.EnumerateObject()
                .FirstOrDefault(p => string.Equals(p.Name, "successCount", StringComparison.OrdinalIgnoreCase))
                .Value.GetInt32();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>What one actor must get from one row.</summary>
public readonly record struct Expectation(string Description, Func<Reply, bool> Matches)
{
    public static Expectation Exactly(int status) => new($"exactly {status}", r => r.Status == status);

    /// <summary>
    /// Authorization passed. A read has no body to validate and no state to conflict with, so it must succeed (2xx; 404
    /// only where the row says a missing resource is a business answer). A write may also end in a 4xx validation or
    /// business answer because the bodies are minimal, but never in 401/403 (refused), 404 (unless the row says so),
    /// 405/415 (a wrong verb or content type, i.e. a broken row) or a server error.
    /// </summary>
    public static Expectation Passed(HttpMethod verb, bool notFoundIsBusinessAnswer)
    {
        if (verb == HttpMethod.Get)
        {
            return new(notFoundIsBusinessAnswer ? "2xx (404 allowed for this row)" : "2xx",
                r => r.Status is >= 200 and < 300 || (notFoundIsBusinessAnswer && r.Status == 404));
        }
        return new(notFoundIsBusinessAnswer
                ? "authorized (2xx, or a 4xx business/validation answer; 404 allowed for this row)"
                : "authorized (2xx, or a 4xx business/validation answer other than 401/403/404/405/415)",
            r => r.Status < 500 && r.Status is not (401 or 403 or 405 or 415) && (notFoundIsBusinessAnswer || r.Status != 404));
    }

    public static Expectation For(Denial denial) => denial switch
    {
        Denial.Forbidden => Exactly(403),
        Denial.NotFound => Exactly(404),
        Denial.BulkItemsRejected => new("200 with successCount 0", r => r.Status == 200 && r.SuccessCount() == 0),
        _ => throw new ArgumentOutOfRangeException(nameof(denial)),
    };

    /// <summary>
    /// A request that mixes the caller's own resource with a foreign id is refused with exactly this status. A 400 can
    /// also come from a body that does not pass validation, so such a row names a <paramref name="messageFragment"/>
    /// of the service's reason and thereby proves that the foreign id, not the body, was refused.
    /// </summary>
    public static Expectation Refusal(int status, string? messageFragment = null) =>
        new(messageFragment is null ? $"exactly {status}" : $"exactly {status} saying '{messageFragment}'",
            r => r.Status == status && (messageFragment is null || r.Text.Contains(messageFragment, StringComparison.Ordinal)));

    /// <summary>The answer must not carry <paramref name="foreignText"/> (data of another tenant), in the body or inside an archive.</summary>
    public static Expectation WithoutForeignData(string foreignText) =>
        new($"200 or 404 without '{foreignText}' in the answer",
            r => r.Status is 200 or 404
                 && !r.Text.Contains(foreignText, StringComparison.Ordinal)
                 && !r.ArchiveText().Contains(foreignText, StringComparison.Ordinal));

    /// <summary>Positive control of a "nothing happened" expectation: the rightful caller gets the processed items.</summary>
    public static Expectation BulkProcessed() =>
        new("200 with successCount of at least 1", r => r.Status == 200 && r.SuccessCount() >= 1);

    /// <summary>Positive control: the rightful caller gets <paramref name="text"/> in the answer, in the body or inside an archive.</summary>
    public static Expectation Containing(string text) =>
        new($"200 containing '{text}'",
            r => r.Status == 200
                 && (r.Text.Contains(text, StringComparison.Ordinal) || r.ArchiveText().Contains(text, StringComparison.Ordinal)));
}

/// <summary>
/// One endpoint of the authorization matrix: the verb and route with scenario tokens, the body the endpoint
/// accepts, the gate it declares and who may really use it. Expectations per actor are derived from these.
/// </summary>
public sealed partial record AuthzRow
{
    public required HttpMethod Verb { get; init; }

    /// <summary>Route with scenario tokens (<c>{camp}</c>, <c>{camp!}</c>) and an optional query string; no leading slash.</summary>
    public required string Route { get; init; }

    public required Gate Gate { get; init; }

    /// <summary>The actors that pass authorization and ownership; everybody else must be refused.</summary>
    public required IReadOnlyCollection<Actor> Allowed { get; init; }

    /// <summary>Builds a fresh body for every request; null for a request without one.</summary>
    public Func<AuthzContext, Task<HttpContent>>? Body { get; init; }

    public Denial Denial { get; init; } = Denial.Forbidden;

    /// <summary>
    /// The resource may legitimately be missing for an allowed actor (e.g. nothing uploaded yet), so 404
    /// is a business answer there. The refusal of everybody else must then be 403, otherwise a 404 would prove nothing.
    /// </summary>
    public bool NotFoundIsBusinessAnswer { get; init; }

    /// <summary>
    /// The message of the admin's 403 where the row does not allow him. Writes and reads of a parent's or an organizer's resource refuse him with
    /// <see cref="ResourceAccess.AdminCannotAct"/> (D-050); the mailbox of an organizer refuses him even to read, with
    /// <see cref="ResourceAccess.MailboxAdminDenied"/> (D-098).
    /// </summary>
    public string AdminRefusal { get; init; } = ResourceAccess.AdminCannotAct;

    /// <summary>Why this row looks the way it does when that is not obvious from the gate; shown in a failure.</summary>
    public string? Note { get; init; }

    /// <summary>The policy name the endpoint must declare for this <see cref="Gate"/> (empty for a plain [Authorize]).</summary>
    public string DeclaredPolicy => Gate switch
    {
        Gate.Organizer => PolicyNames.RequireOrganizer,
        Gate.Parent => PolicyNames.RequireParent,
        _ => "",
    };

    /// <summary>Verb plus normalized route shape, the key the sweep matches against the endpoints of the running API.</summary>
    public string Key => EndpointKey(Verb.Method, Route);

    public override string ToString() => $"{Verb.Method} {Route}";

    public Expectation ExpectationFor(Actor actor)
    {
        if (actor == Actor.Anonymous)
        {
            return Expectation.Exactly(401);
        }
        if (actor is Actor.Leader or Actor.Viewer)
        {
            return AuthzMatrix.TeamMayUse(actor, Key)
                ? Expectation.Passed(Verb, NotFoundIsBusinessAnswer)
                : Expectation.Exactly(403);
        }
        if (!GateAdmits(actor))
        {
            return Expectation.Exactly(403);
        }
        if (Allowed.Contains(actor))
        {
            return Expectation.Passed(Verb, NotFoundIsBusinessAnswer);
        }
        if (actor == Actor.Admin)
        {
            // D-050: the admin passes the role policies but does not act as a parent or an organizer. Whatever the row's
            // denial for a foreign tenant, his refusal is a 403 with its own message (also proves no validation came first).
            return Expectation.Refusal(403, AdminRefusal);
        }
        return NotFoundIsBusinessAnswer ? Expectation.Exactly(403) : Expectation.For(Denial);
    }

    private bool GateAdmits(Actor actor) => Gate switch
    {
        Gate.Organizer => actor is Actor.OrganizerA or Actor.OrganizerB or Actor.Admin,
        Gate.Parent => actor is Actor.ParentA or Actor.ParentB or Actor.Admin,
        _ => true,
    };

    /// <summary>
    /// <c>VERB route</c> with the verb upper-cased, the route lower-cased, without leading slash and query, and every
    /// parameter or token reduced to <c>{}</c>, so a row and the route template of an endpoint compare equal.
    /// </summary>
    public static string EndpointKey(string verb, string route)
    {
        var path = route.Split('?')[0].Trim('/').ToLowerInvariant();
        return $"{verb.ToUpperInvariant()} {ParameterPattern().Replace(path, "{}")}";
    }

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex ParameterPattern();
}

/// <summary>
/// A request of an attacker who owns the parent resource of the route (its own camp, its own application) and smuggles
/// in the id of a child or an item of another tenant. Each service has to check that the child belongs to the parent
/// and the parent to the caller, so these are the usual place for an IDOR that the plain matrix cannot see.
/// A control row sends the same request as the rightful owner and must see it processed: it proves that the attack
/// row is refused because of the foreign id and not because the request is broken.
/// </summary>
public sealed record AuthzNestedRow(
    Actor Actor, HttpMethod Verb, string Route, Func<AuthzContext, Task<HttpContent>>? Body, Expectation Expected, bool IsControl = false)
{
    public override string ToString() => $"{(IsControl ? "control" : "attack")} {Actor}: {Verb.Method} {Route}";
}
