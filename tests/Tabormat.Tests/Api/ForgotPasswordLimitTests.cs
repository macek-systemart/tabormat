using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Api.Controllers;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Api;

/// <summary>
/// B-193: anyone can ask for the reset of somebody else's password again and again, from many IP addresses. At most three requests of an address are taken an
/// hour, counted when they come (the processing of a request is retried after a failure, a count there would take more slots), and the one over the limit
/// answers exactly like the others, so the limit says nothing about the account.
/// </summary>
[TestFixture]
public class ForgotPasswordLimitTests
{
    private FakeTimeProvider _time = null!;
    private AccountMailLimiter _limiter = null!;
    private Mock<IPasswordResetRequestStore> _store = null!;
    private AuthController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero));
        _limiter = new AccountMailLimiter(_time);
        _store = new Mock<IPasswordResetRequestStore>();
        _controller = new AuthController(Mock.Of<IAuthService>(), Mock.Of<ICurrentUserService>(), _store.Object, _limiter, NullLogger<AuthController>.Instance);
    }

    private async Task<(int? Status, string? Message)> ForgotAsync(string email)
    {
        var result = await _controller.ForgotPassword(new ForgotPasswordRequest { Email = email }, CancellationToken.None);
        var objectResult = (ObjectResult)result;
        return (objectResult.StatusCode, (objectResult.Value as MessageResponse)?.Message);
    }

    [Test]
    public async Task TheRequestsOverTheLimit_AnswerTheSame_ButAreNotStored()
    {
        var answers = new List<(int?, string?)>();
        for (var i = 0; i < AccountMailLimiter.PerHour + 2; i++)
        {
            answers.Add(await ForgotAsync(i % 2 == 0 ? "rodic@example.com" : "Rodic@Example.com"));
        }

        Assert.That(answers.Distinct().Single(), Is.EqualTo(((int?)200, AuthController.ForgotPasswordAcceptedMessage)));
        _store.Verify(s => s.AddAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(AccountMailLimiter.PerHour));

        _time.Advance(TimeSpan.FromHours(1));
        await ForgotAsync("rodic@example.com");
        _store.Verify(s => s.AddAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(AccountMailLimiter.PerHour + 1));
    }

    [Test]
    public async Task ARequestThatCouldNotBeStored_GivesItsSlotBack()
    {
        _store.SetupSequence(s => s.AddAsync("rodic@example.com", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("the database is down"))
            .Returns(Task.CompletedTask)
            .Returns(Task.CompletedTask)
            .Returns(Task.CompletedTask);

        var failed = await ForgotAsync("rodic@example.com");
        var stored = new List<(int?, string?)>();
        for (var i = 0; i < AccountMailLimiter.PerHour; i++)
        {
            stored.Add(await ForgotAsync("rodic@example.com"));
        }

        Assert.That(failed.Status, Is.EqualTo(503));
        Assert.That(stored, Has.All.EqualTo(((int?)200, AuthController.ForgotPasswordAcceptedMessage)));
        _store.Verify(s => s.AddAsync("rodic@example.com", It.IsAny<CancellationToken>()), Times.Exactly(AccountMailLimiter.PerHour + 1));
    }
}
