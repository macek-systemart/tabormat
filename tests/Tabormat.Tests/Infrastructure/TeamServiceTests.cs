using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Infrastructure;

public class TeamServiceTests
{
    private const string Email = "clen@example.test";
    private const string Password = "Nove-Heslo-123!";
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _organization = Guid.NewGuid();
    private TabormatDbContext _db = null!;
    private TeamService _service = null!;
    private FakeTimeProvider _clock = null!;
    private Mock<IDemoMode> _demo = null!;
    private Mock<IPasswordConfirmationService> _confirmation = null!;
    private readonly List<EmailMessage> _messages = [];
    private bool _refuse;

    [SetUp]
    public void SetUp()
    {
        _db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        _db.Database.EnsureCreated();
        _db.Organizers.Add(new Organizer
        {
            Id = _organization, UserId = _owner, OrganizationName = "Výpravy & výlety",
            User = new User { Id = _owner, Email = "owner@example.test", Role = UserRole.Organizer }
        });
        _db.SaveChanges();
        _clock = new FakeTimeProvider();
        _demo = new Mock<IDemoMode>();
        _confirmation = new Mock<IPasswordConfirmationService>(MockBehavior.Strict);
        var frontend = Options.Create(new FrontendSettings { BaseUrl = "https://example.test/" });
        var renderer = new EmailTemplateRendererService(new EmailTemplateRepository(_db), new CampEmailTemplateRepository(_db),
            Mock.Of<IApplicationRepository>(), Mock.Of<IEmailSignatureService>(), Mock.Of<IBrandingService>(), frontend);
        _messages.Clear();
        _refuse = false;
        var queue = new Mock<IEmailQueueService>();
        queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns((EmailMessage mail, CancellationToken _) =>
            {
                if (!_refuse) _messages.Add(mail);
                return Task.FromResult(!_refuse);
            });
        _service = new TeamService(_db, new UnitOfWork(_db, Mock.Of<IEmailOutboxSignal>()), new UserRepository(_db),
            new PasswordHasher(4), _confirmation.Object, renderer, queue.Object, new AccountMailLimiter(_clock), frontend, _demo.Object, _clock);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<string> InviteAsync(TeamRole role = TeamRole.Viewer)
    {
        var result = await _service.InviteAsync(_owner, new() { Email = "  Clen@EXAMPLE.TEST ", Role = role }, default);
        Assert.That(result.StatusCode, Is.EqualTo(204), result.Error);
        _db.ChangeTracker.Clear();
        var mail = _messages.Last();
        var match = Regex.Match(mail.Body, @"https://example.test/auth/accept-invitation#token=([\w-]{43})");
        Assert.That(match.Success, Is.True);
        Assert.That(mail.To, Is.EqualTo(Email));
        Assert.That(mail.Subject, Does.Not.Contain(match.Groups[1].Value));
        Assert.That(mail.Body, Does.Contain(role == TeamRole.Leader ? "Vedoucí" : "Náhled").And.Contain("48 hodin"));
        Assert.That(mail.OrganizerId, Is.Null);
        return match.Groups[1].Value;
    }

    private async Task<int> AcceptAsync(string token, string password = Password, string? name = "  Jana Nová  ")
    {
        _db.ChangeTracker.Clear();
        return (await _service.AcceptAsync(new() { Token = token, Password = password, FullName = name }, "network", default)).StatusCode;
    }

    [Test]
    public async Task Invitation_IsHashedSingleUseAndCreatesOnlyAMemberOfTheExistingOrganization()
    {
        var token = await InviteAsync(TeamRole.Leader);
        var stored = _db.TeamInvitations.Single();
        Assert.That(stored.TokenHash, Has.Length.EqualTo(64).And.Not.EqualTo(token));
        Assert.That(stored.ExpiresAt, Is.EqualTo(_clock.GetUtcNow().UtcDateTime.AddHours(48)));
        Assert.That((await _service.ValidateAsync(token, default)).IsValid, Is.True);
        Assert.That(await AcceptAsync(token, name: "  "), Is.EqualTo(400));
        Assert.That(await AcceptAsync(token, password: "short"), Is.EqualTo(400));
        Assert.That(await AcceptAsync(token), Is.EqualTo(204));
        Assert.That(await AcceptAsync(token), Is.EqualTo(400));
        Assert.That(_db.TeamInvitations.Any(), Is.False);
        Assert.That(_db.Organizers.Count(), Is.EqualTo(1));
        var member = _db.OrganizerMembers.Include(m => m.User).Single();
        Assert.That(member.OrganizerId, Is.EqualTo(_organization));
        Assert.That(member.FullName, Is.EqualTo("Jana Nová"));
        Assert.That(member.Role, Is.EqualTo(TeamRole.Leader));
        Assert.That(member.IsActive, Is.True);
        Assert.That(member.User.EmailVerifiedAt, Is.Not.Null);
        Assert.That(member.User.Email, Is.EqualTo(Email));
        Assert.That(member.User.Role, Is.EqualTo(UserRole.Organizer));
        Assert.That(new PasswordHasher(4).VerifyPassword(Password, member.User.PasswordHash), Is.True);
        Assert.That((await _service.GetAsync(member.UserId, default)).StatusCode, Is.EqualTo(403));
        Assert.That((await _service.InviteAsync(member.UserId, new() { Email = "other@example.test", Role = TeamRole.Leader }, default)).StatusCode, Is.EqualTo(403));
        Assert.That((await _service.RemoveAsync(_owner, _owner, default)).StatusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task ResendCancelAndExpiration_InvalidateLinks_RefusedMailDoesNot()
    {
        var first = await InviteAsync();
        _refuse = true;
        Assert.That((await _service.InviteAsync(_owner, new() { Email = Email, Role = TeamRole.Leader }, default)).StatusCode, Is.EqualTo(503));
        Assert.That((await _service.ValidateAsync(first, default)).IsValid, Is.True);
        _refuse = false;
        var second = await InviteAsync(TeamRole.Leader);
        Assert.That(await AcceptAsync(first), Is.EqualTo(400));
        var invitation = (await _service.GetAsync(_owner, default)).Response!.Invitations.Single();
        Assert.That(invitation.Role, Is.EqualTo(TeamRole.Leader));
        Assert.That((await _service.CancelAsync(_owner, invitation.Id, default)).StatusCode, Is.EqualTo(204));
        Assert.That(await AcceptAsync(second), Is.EqualTo(400));
        var third = await InviteAsync();
        Assert.That((await _service.InviteAsync(_owner, new() { Email = Email, Role = TeamRole.Viewer }, default)).StatusCode, Is.EqualTo(429));
        _clock.Advance(TimeSpan.FromHours(48));
        Assert.That(await AcceptAsync(third), Is.EqualTo(400));
        Assert.That((await _service.GetAsync(_owner, default)).Response!.Invitations, Is.Empty);
    }

    [Test]
    public async Task ExistingParent_BlocksEvenAnEarlierInvitation_NoPasswordOrRoleChanges()
    {
        var token = await InviteAsync();
        _db.Users.Add(new User { Id = Guid.NewGuid(), Email = Email.ToUpperInvariant(), Role = UserRole.Parent, PasswordHash = "unchanged" });
        await _db.SaveChangesAsync();
        Assert.That(await AcceptAsync(token), Is.EqualTo(409));
        Assert.That((await _service.InviteAsync(_owner, new() { Email = Email, Role = TeamRole.Leader }, default)).StatusCode, Is.EqualTo(409));
        Assert.That(_db.Users.Single(u => u.Role == UserRole.Parent).PasswordHash, Is.EqualTo("unchanged"));
        Assert.That(_db.OrganizerMembers.Any(), Is.False);
    }

    [Test]
    public async Task RoleChangeAndRemoval_EndAccess_ReturnRequiresNewInvitationAndOriginalPassword()
    {
        var first = await InviteAsync();
        Assert.That(await AcceptAsync(first), Is.EqualTo(204));
        var account = _db.Users.Single(u => u.Email == Email);
        var id = account.Id;
        var hash = account.PasswordHash;
        var stamp = account.SecurityStamp;
        _db.RefreshTokens.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = id });
        _db.ApiKeys.Add(new ApiKey { Id = Guid.NewGuid(), UserId = id });
        _db.McpGrants.Add(new McpGrant { Id = Guid.NewGuid(), UserId = id });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        Assert.That((await _service.ChangeRoleAsync(_owner, id, new() { Role = TeamRole.Leader }, default)).StatusCode, Is.EqualTo(204));
        Assert.That(_db.Users.Single(u => u.Id == id).SecurityStamp, Is.Not.EqualTo(stamp));
        Assert.That(_db.RefreshTokens.Single().RevokedAt, Is.Not.Null);
        Assert.That(_db.ApiKeys.Single().RevokedAt, Is.Not.Null);
        Assert.That(_db.McpGrants.Single().RevokedAt, Is.Not.Null);
        stamp = _db.Users.Single(u => u.Id == id).SecurityStamp;
        Assert.That((await _service.RemoveAsync(_owner, id, default)).StatusCode, Is.EqualTo(204));
        Assert.That(_db.Users.Single(u => u.Id == id).SecurityStamp, Is.Not.EqualTo(stamp));
        Assert.That(await AcceptAsync(first), Is.EqualTo(400));
        var token = await InviteAsync();
        Assert.That((await _service.ValidateAsync(token, default)).IsReturning, Is.True);
        _confirmation.Setup(c => c.ConfirmAsync(It.Is<User>(u => u.Id == id), "wrong-password", "network", default)).ReturnsAsync(PasswordConfirmationResult.Wrong);
        _confirmation.Setup(c => c.ConfirmAsync(It.Is<User>(u => u.Id == id), Password, "network", default)).ReturnsAsync(PasswordConfirmationResult.Confirmed);
        Assert.That(await AcceptAsync(token, "wrong-password"), Is.EqualTo(400));
        Assert.That(_db.OrganizerMembers.Single().IsActive, Is.False);
        Assert.That(await AcceptAsync(token, name: "New name"), Is.EqualTo(204));
        var member = _db.OrganizerMembers.Include(m => m.User).Single();
        Assert.That(member.IsActive, Is.True);
        Assert.That(member.UserId, Is.EqualTo(id));
        Assert.That(member.User.PasswordHash, Is.EqualTo(hash));
        Assert.That(member.FullName, Is.EqualTo("Jana Nová"));
        Assert.That(member.Role, Is.EqualTo(TeamRole.Viewer));
    }

    [Test]
    public async Task DemoAndInvalidRoles_DoNotSendOrCreateAccounts()
    {
        foreach (var role in new TeamRole?[] { null, (TeamRole)99 })
            Assert.That((await _service.InviteAsync(_owner, new() { Email = Email, Role = role }, default)).StatusCode, Is.EqualTo(400));
        _demo.SetupGet(d => d.IsEnabled).Returns(true);
        Assert.That((await _service.InviteAsync(_owner, new() { Email = Email, Role = TeamRole.Leader }, default)).StatusCode, Is.EqualTo(403));
        Assert.That(await AcceptAsync("anything"), Is.EqualTo(403));
        Assert.That(_messages, Is.Empty);
        Assert.That(_db.TeamInvitations.Any(), Is.False);
        Assert.That(_db.OrganizerMembers.Any(), Is.False);
    }
}
