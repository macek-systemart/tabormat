using Tabormat.Frontend.Store.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

[TestFixture]
public class ApplicationWizardRequestsTests
{
    // D-055: the citizenship select's value is the ISO code the server stores, sent as it is (no „Jiná“ with a typed code).
    [TestCase("CZ")]
    [TestCase("SK")]
    [TestCase("US")]
    public void ChildInfo_SendsTheChosenCountryCode(string code)
    {
        var request = ApplicationWizardRequests.ChildInfo(new ApplicationWizardState { Nationality = code });

        Assert.That(request.Nationality, Is.EqualTo(code));
    }
}
