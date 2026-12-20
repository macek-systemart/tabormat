using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages;

public class TeamPagesTests
{
    private BunitContext _ctx = null!;
    private TeamClient _client = null!;
    private FakeInstanceFeatures _features = null!;
    private NavigationManager Navigation => _ctx.Services.GetRequiredService<NavigationManager>();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _client = new TeamClient();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_client);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void Invite_InvalidAddressMarksEmailWithoutSending()
    {
        var cut = _ctx.Render<Team>();
        cut.Find("input[type=email]").Input("invalid");
        cut.Find("form").Submit();
        Assert.That(cut.Find("input[type=email]").GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(_client.Invited, Is.Null);
    }

    [Test]
    public void Invite_DefaultsToViewer_NoRemovalForOwner()
    {
        var cut = _ctx.Render<Team>();
        Assert.That(cut.Markup, Does.Contain("owner@example.test").And.Not.Contain("Odebrat z týmu"));
        cut.Find("input[type=email]").Input("user@example.test");
        cut.Find("form").Submit();
        Assert.That(_client.Invited?.Email, Is.EqualTo("user@example.test"));
        Assert.That(_client.Invited?.Role, Is.EqualTo(TeamRole.Viewer));
    }

    [Test]
    public void Demo_OffersNeitherFormAndDoesNotSubmitALink()
    {
        _features.Demo = new DemoInfoResponse();
        var team = _ctx.Render<Team>();
        Assert.That(team.Markup, Does.Contain(DemoTexts.Team));
        Assert.That(team.FindAll("input"), Is.Empty);
        Navigation.NavigateTo("/auth/accept-invitation#token=test");
        var accept = _ctx.Render<AcceptInvitation>();
        Assert.That(accept.FindAll("input"), Is.Empty);
        Assert.That(_client.Validated, Is.Null);
    }

    [Test]
    public void Accept_UsesOnlyTheFragment_ClearsIt_AndRequiresMatchingPasswords()
    {
        Navigation.NavigateTo("/auth/accept-invitation#token=test");
        var cut = _ctx.Render<AcceptInvitation>();
        Assert.That(Navigation.Uri, Does.EndWith("/auth/accept-invitation"));
        Assert.That(_client.Validated, Is.EqualTo("test"));
        cut.Find("input[autocomplete=name]").Input("Jana Nová");
        cut.FindAll("input[autocomplete=new-password]")[0].Input("Test-password");
        cut.Find("form").Submit();
        Assert.That(_client.Accepted, Is.Null);
        cut.FindAll("input[autocomplete=new-password]")[1].Input("Test-password");
        cut.Find("form").Submit();
        Assert.That(_client.Accepted?.Token, Is.EqualTo("test"));
        Assert.That(_client.Accepted?.FullName, Is.EqualTo("Jana Nová"));
        Assert.That(Navigation.Uri, Does.EndWith("/auth/login"));
    }

    [TestCase("?token=query")]
    [TestCase("#token=expired")]
    public void InvalidLink_AsksForNoPassword(string suffix)
    {
        Navigation.NavigateTo("/auth/accept-invitation" + suffix);
        var cut = _ctx.Render<AcceptInvitation>();
        Assert.That(cut.FindAll("form"), Is.Empty);
        Assert.That(_client.Validated, Is.Not.EqualTo("query"));
    }

    [Test]
    public void ReturningMember_ConfirmsTheOldAccountInsteadOfChoosingANewPassword()
    {
        Navigation.NavigateTo("/auth/accept-invitation#token=return");
        var cut = _ctx.Render<AcceptInvitation>();
        Assert.That(cut.FindAll("input"), Has.Count.EqualTo(1));
        cut.Find("input[autocomplete=current-password]").Input("Test-password");
        cut.Find("form").Submit();
        Assert.That(_client.Accepted?.Token, Is.EqualTo("return"));
        Assert.That(_client.Accepted?.FullName, Is.Null);
    }

    private sealed class TeamClient : FakeTabormatApiClientBase
    {
        public string? Validated { get; private set; }
        public InviteTeamMemberRequest? Invited { get; private set; }
        public AcceptTeamInvitationRequest? Accepted { get; private set; }

        public override Task<TeamResponse> GetTeamAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TeamResponse { OwnerEmail = "owner@example.test" });

        public override Task InviteTeamMemberAsync(InviteTeamMemberRequest body, CancellationToken cancellationToken = default)
        {
            Invited = body;
            return Task.CompletedTask;
        }

        public override Task<TeamInvitationStatusResponse> ValidateTeamInvitationAsync(ValidateTeamInvitationRequest body, CancellationToken cancellationToken = default)
        {
            Validated = body.Token;
            return Task.FromResult(new TeamInvitationStatusResponse { IsValid = body.Token != "expired", IsReturning = body.Token == "return", Role = TeamRole.Viewer });
        }

        public override Task AcceptTeamInvitationAsync(AcceptTeamInvitationRequest body, CancellationToken cancellationToken = default)
        {
            Accepted = body;
            return Task.CompletedTask;
        }
    }
}
