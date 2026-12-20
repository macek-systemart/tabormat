using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

public class TeamInvitationTests
{
    private const string Invitations = "/api/team/invitations";
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<string> InviteAsync(ApiSession owner, string email, TeamRole role)
    {
        var response = await owner.Client.PostAsJsonAsync(Invitations, new InviteTeamMemberRequest { Email = email, Role = role });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var mail = _factory.EmailQueue.EmailsTo(email).Last(m => m.TemplateCode == "team-invitation");
        var link = Regex.Match(mail.Body, @"/auth/accept-invitation#token=([\w-]{43})");
        Assert.That(link.Success, Is.True);
        return link.Groups[1].Value;
    }

    private async Task<HttpStatusCode> AcceptAsync(string token, string password = Sessions.Password)
    {
        using var visitor = _factory.CreateClient();
        using var response = await visitor.PostAsJsonAsync($"{Invitations}/accept",
            new AcceptTeamInvitationRequest { Token = token, FullName = "Aleš Nový", Password = password });
        return response.StatusCode;
    }

    [Test]
    public async Task ResendReplacesTheLink_ConcurrentAcceptanceCreatesOneAccountAndNoOrganization()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var email = Sessions.UniqueEmail("team");
        var first = await InviteAsync(owner, email, TeamRole.Leader);
        var second = await InviteAsync(owner, email.ToUpperInvariant(), TeamRole.Viewer);
        Assert.That(await AcceptAsync(first), Is.EqualTo(HttpStatusCode.BadRequest));
        var results = await Task.WhenAll(AcceptAsync(second), AcceptAsync(second));
        Assert.That(results, Is.EquivalentTo(new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest }));
        var member = await _factory.WithDbAsync(db => db.OrganizerMembers.Include(m => m.User).SingleAsync(m => m.User.Email == email));
        Assert.That(member.OrganizerId, Is.EqualTo(owner.OrganizerId));
        Assert.That(member.Role, Is.EqualTo(TeamRole.Viewer));
        Assert.That(await _factory.WithDbAsync(db => db.Organizers.AnyAsync(o => o.UserId == member.UserId)), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.TeamInvitations.AnyAsync(i => i.Email == email)), Is.False);
    }

    [Test]
    public async Task RoleChangesAndRemoval_RevokeSessions_OnlyAnotherInvitationAndTheOldPasswordRestoreAccess()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var email = Sessions.UniqueEmail("team");
        var token = await InviteAsync(owner, email, TeamRole.Leader);
        Assert.That(await AcceptAsync(token), Is.EqualTo(HttpStatusCode.NoContent));
        var leader = await _factory.LoginAsync(email, Sessions.Password);
        Assert.That(leader.OrganizerId, Is.EqualTo(owner.OrganizerId));
        Assert.That((await leader.Client.GetAsync("/api/team")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await leader.Client.PostAsJsonAsync(Invitations, new InviteTeamMemberRequest { Email = Sessions.UniqueEmail("other"), Role = TeamRole.Leader })).StatusCode,
            Is.EqualTo(HttpStatusCode.Forbidden));
        var memberUrl = $"/api/team/members/{leader.UserId}";
        Assert.That((await owner.Client.PutAsJsonAsync(memberUrl, new ChangeTeamRoleRequest { Role = TeamRole.Viewer })).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await leader.Client.GetAsync("/api/auth/me")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var viewer = await _factory.LoginAsync(email, Sessions.Password);
        Assert.That((await owner.Client.DeleteAsync(memberUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await viewer.Client.GetAsync("/api/auth/me")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await _factory.WithDbAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == viewer.UserId && t.RevokedAt == null)), Is.False);

        var otherOwner = await _factory.RegisterOrganizerAsync();
        Assert.That((await otherOwner.Client.PostAsJsonAsync(Invitations, new InviteTeamMemberRequest { Email = email, Role = TeamRole.Leader })).StatusCode,
            Is.EqualTo(HttpStatusCode.Conflict));
        var invitation = await InviteAsync(owner, email, TeamRole.Viewer);
        Assert.That(await AcceptAsync(invitation, "Wrong-Password-123!"), Is.EqualTo(HttpStatusCode.BadRequest));
        using var visitor = _factory.CreateClient();
        var denied = await visitor.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = Sessions.Password });
        Assert.That(denied.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized));
        Assert.That(await AcceptAsync(invitation), Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await _factory.LoginAsync(email, Sessions.Password)).UserId, Is.EqualTo(viewer.UserId));
    }

    [Test]
    public async Task ResetAfterRemoval_ChangesPasswordButDoesNotRestoreMembership()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var email = Sessions.UniqueEmail("team");
        var invitation = await InviteAsync(owner, email, TeamRole.Leader);
        Assert.That(await AcceptAsync(invitation), Is.EqualTo(HttpStatusCode.NoContent));
        var member = await _factory.LoginAsync(email, Sessions.Password);
        using var removed = await owner.Client.DeleteAsync($"/api/team/members/{member.UserId}");
        Assert.That(removed.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var visitor = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, visitor, email, _factory.EmailQueue.EmailsTo(email).Count() + 1);
        const string replacement = "Resetovane-Heslo-123!";
        using var reset = await visitor.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = replacement });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var denied = await visitor.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = replacement });
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        var fresh = await InviteAsync(owner, email, TeamRole.Viewer);
        Assert.That(await AcceptAsync(fresh, replacement), Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await _factory.LoginAsync(email, replacement)).UserId, Is.EqualTo(member.UserId));
    }

    [Test]
    public async Task MissingOrUnknownRole_CannotInviteOrChangeAccess()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var email = Sessions.UniqueEmail("team");
        foreach (var role in new TeamRole?[] { null, (TeamRole)99 })
        {
            var response = await owner.Client.PostAsJsonAsync(Invitations, new InviteTeamMemberRequest { Email = email, Role = role });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
        Assert.That(_factory.EmailQueue.EmailsTo(email), Is.Empty);
        Assert.That((await owner.Client.DeleteAsync($"/api/team/members/{owner.UserId}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
