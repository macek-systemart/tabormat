using Tabormat.Application.Models;

namespace Tabormat.Tests.MailSending;

[TestFixture]
public class EmailEventCategoriesTests
{
    // The event categories are texts the API stores and the UI maps to a message: the value of a constant is its name.
    [Test]
    public void EventCategory_ValueIsItsName()
    {
        var fields = typeof(EmailEventCategories).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

        Assert.That(fields, Is.Not.Empty);
        Assert.That(fields.Where(f => (string?)f.GetRawConstantValue() != f.Name), Is.Empty);
    }
}
