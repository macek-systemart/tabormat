using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.RateLimiting;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The limits of the mailbox that cost the platform something per request (E3a review, D-098): an organizer cannot send replies without end from
/// the domain of the platform (a budget per user, <c>429</c> with the Czech error), and the endpoints that read the raw message into memory
/// (attachment, source, saving an attachment) are limited by the number of them running at once.
/// </summary>
public class InboxRateLimitTests
{
    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;
    private ApiSession _other = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(InboundMailTestDelivery.Config(_root, new Dictionary<string, string?> { ["RateLimiting:InboxReplyPermitLimit"] = "2" }));
        _organizer = await _factory.RegisterReadyOrganizerAsync();
        _other = await _factory.RegisterReadyOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task<Guid> SeedEmailAsync(Guid organizerId)
    {
        var message = new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, Size = 40, RawPath = "mail/raw/none.eml",
            ReceivedAt = DateTime.UtcNow, Status = InboundMessageStatus.Processed, Attempts = 1, ProcessedAt = DateTime.UtcNow
        };
        var email = new InboundEmail
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, InboundMessageId = message.Id, Source = InboundMessageSource.Imap,
            AssignmentSource = InboundAssignmentSource.None, FromAddress = "jana@example.test", FromName = "Jana", Subject = "Dotaz",
            TextBody = "Text", ReceivedAt = DateTime.UtcNow, RawPath = message.RawPath, Size = 40,
            RawSha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")
        };
        await _factory.WithDbAsync(async db =>
        {
            db.InboundMessages.Add(message);
            db.InboundEmails.Add(email);
            await db.SaveChangesAsync();
        });
        return email.Id;
    }

    private static Task<HttpResponseMessage> ReplyAsync(ApiSession caller, Guid emailId)
    {
        var form = new MultipartFormDataContent { { new StringContent("Dobrý den, ještě máme volná místa."), "Body" } };
        return caller.Client.PostAsync($"/api/organizers/{caller.OrganizerId}/inbox/{emailId}/reply", form);
    }

    [Test]
    public async Task Reply_AfterTheBudgetOfTheUser_Is429WithTheCzechError_AndTheOtherUserIsNotAffected()
    {
        var organizerId = _organizer.OrganizerId!.Value;
        var emails = new[] { await SeedEmailAsync(organizerId), await SeedEmailAsync(organizerId), await SeedEmailAsync(organizerId) };
        var othersEmail = await SeedEmailAsync(_other.OrganizerId!.Value);

        using var first = await ReplyAsync(_organizer, emails[0]);
        using var second = await ReplyAsync(_organizer, emails[1]);
        using var third = await ReplyAsync(_organizer, emails[2]);
        using var other = await ReplyAsync(_other, othersEmail);

        Assert.Multiple(async () =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), "the first reply");
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), "the second reply");
            Assert.That(third.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "the third reply is over the budget of the hour");
            Assert.That(await third.Content.ReadAsStringAsync(), Does.Contain(InboxRateLimits.ReplyError));
            Assert.That(third.Headers.RetryAfter, Is.Not.Null);
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), "the budget is the user's own");
        });
        Assert.That(_factory.EmailQueue.Emails.Count(e => e.CorrelationId == emails[2]), Is.Zero, "nothing of the refused reply was queued");
    }

    [Test]
    public void TheEndpointsThatReadTheRawMessage_AreLimitedByTheDownloadPolicy()
    {
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.Contains("/inbox/", StringComparison.Ordinal) == true)
            .ToList();

        string[] reading =
        [
            "{emailId:guid}/attachments/{attachmentId:guid}",
            "{emailId:guid}/source",
            "{emailId:guid}/attachments/{attachmentId:guid}/save-as-document",
            "{emailId:guid}/attachments/{attachmentId:guid}/save-as-file"
        ];
        foreach (var suffix in reading)
        {
            var endpoint = endpoints.Single(e => e.RoutePattern.RawText!.EndsWith(suffix, StringComparison.Ordinal));
            Assert.That(endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName, Is.EqualTo(InboxRateLimits.Download), suffix);
        }

        var reply = endpoints.Single(e => e.RoutePattern.RawText!.EndsWith("{emailId:guid}/reply", StringComparison.Ordinal));
        Assert.That(reply.Metadata.GetMetadata<EnableRateLimitingAttribute>(), Is.Null, "the replies are counted by the budget the REST action and the MCP tools share (D-120), not by a policy of the endpoint");
    }
}
