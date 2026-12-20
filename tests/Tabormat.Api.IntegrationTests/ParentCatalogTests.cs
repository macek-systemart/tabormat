using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Api.IntegrationTests;

public class ParentCatalogTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task PrivateFilters_AreScopedToParentAndPagedInPostgres_WithoutChangingPublicCatalog()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var other = await _factory.RegisterParentAsync();
        var marker = Guid.NewGuid().ToString("N");
        var camps = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var name = $"{marker} {i}";
            camps.Add(await organizer.CreateOpenCampAsync(c => c.Name = name));
        }

        var now = DateTime.UtcNow;
        await _factory.WithDbAsync(async db =>
        {
            var closed = await db.Camps.SingleAsync(c => c.Id == camps[0]);
            closed.IsRegistrationOpen = false;
            CampApplication Application(int camp, Guid owner, ApplicationStatus status, bool submitted = true) => new()
            {
                Id = Guid.NewGuid(), CampId = camps[camp], ParentId = owner, Status = status,
                SubmittedAt = submitted ? now : null, CreatedAt = now, UpdatedAt = now
            };
            var first = Application(0, parent.UserId, ApplicationStatus.New);
            var sibling = Application(0, parent.UserId, ApplicationStatus.Approved);
            var second = Application(1, parent.UserId, ApplicationStatus.PendingCompletion);
            var draft = Application(2, parent.UserId, ApplicationStatus.New, submitted: false);
            var offered = Application(3, parent.UserId, ApplicationStatus.Waitlisted);
            var foreign = Application(4, other.UserId, ApplicationStatus.New);
            db.Applications.AddRange(first, sibling, second, draft, offered, foreign);
            db.WaitlistOffers.Add(new WaitlistOffer
            {
                Id = Guid.NewGuid(), ApplicationId = offered.Id, OfferedAt = now, ExpiresAt = now.AddDays(1)
            });
            await db.SaveChangesAsync();
        });

        var baseQuery = $"search={marker}&sortBy=name";
        var firstPage = await parent.Client.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps/mine?reserved=false&{baseQuery}&page=1&pageSize=1");
        var secondPage = await parent.Client.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps/mine?reserved=false&{baseQuery}&page=2&pageSize=1");
        var reserved = await parent.Client.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps/mine?reserved=true&{baseQuery}");
        var otherPage = await other.Client.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps/mine?reserved=false&{baseQuery}");
        var publicPage = await _factory.CreateClient().GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps?reserved=true&{baseQuery}&pageSize=100");
        var spoofed = await parent.Client.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps/mine?reserved=false&parentId={other.UserId}&{baseQuery}");
        var anonymous = await _factory.CreateClient().GetAsync("/api/camps/mine?reserved=true");
        var privateResponse = await parent.Client.GetAsync("/api/camps/mine?reserved=true");

        Assert.Multiple(() =>
        {
            Assert.That(firstPage!.TotalCount, Is.EqualTo(2));
            Assert.That(firstPage.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[0] }));
            Assert.That(secondPage!.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[1] }));
            Assert.That(reserved!.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[3] }));
            Assert.That(otherPage!.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[4] }));
            Assert.That(spoofed!.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[0], camps[1] }));
            Assert.That(publicPage!.Items.Select(c => c.Id), Does.Not.Contain(camps[0]));
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(privateResponse.Headers.CacheControl?.NoStore, Is.True);
        });

        await _factory.WithDbAsync(async db =>
        {
            await db.WaitlistOffers.Where(o => o.Application.CampId == camps[3])
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.ExpiresAt, now.AddMinutes(-1)));
        });
        var expired = await parent.Client.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps/mine?reserved=true&{baseQuery}");
        Assert.That(expired!.Items, Is.Empty);
    }
}
