using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Tests.TestDoubles;

/// <summary>The signature service for tests that do not test the signature (D-107): it composes nothing, so the e-mails keep the body the test asserts.</summary>
public static class EmailSignatureDefaults
{
    public static IEmailSignatureService None()
    {
        var signatures = new Mock<IEmailSignatureService>();
        signatures.Setup(s => s.RenderAsync(It.IsAny<Organizer>(), It.IsAny<Camp?>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSignature.None);
        signatures.Setup(s => s.RenderForCampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSignature.None);
        return signatures.Object;
    }
}
