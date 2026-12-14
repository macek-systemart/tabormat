using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>B-200: which address is the wizard completing a submitted application.</summary>
[TestFixture]
public class CompletionRouteTests
{
    private const string Camp = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private static readonly Guid Application = Guid.Parse("8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f");

    [TestCase($"parent/camps/{Camp}/apply?completion=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f")]
    [TestCase($"parent/camps/{Camp}/apply?draft=x&completion=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f#top")]
    [TestCase($"Parent/Camps/{Camp}/Apply?Completion=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f")]
    public void ApplicationId_CompletionInTheWizard(string uri)
    {
        Assert.That(CompletionRoute.ApplicationId(uri), Is.EqualTo(Application));
    }

    [TestCase($"parent/camps/{Camp}/apply")]
    [TestCase($"parent/camps/{Camp}/apply?draft=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f")]
    [TestCase($"parent/camps/{Camp}/apply?completion=neni-guid")]
    [TestCase($"parent/camps/{Camp}?completion=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f")]
    [TestCase("parent/applications/8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f")]
    [TestCase("")]
    public void ApplicationId_NullElsewhere(string uri)
    {
        Assert.That(CompletionRoute.ApplicationId(uri), Is.Null);
    }
}
