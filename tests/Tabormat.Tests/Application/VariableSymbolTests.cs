using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class VariableSymbolTests
{
    [TestCase("1", true)]
    [TestCase("2600000042", true)]
    [TestCase("12345678901", false)]
    [TestCase("3fa85f6457", false)]
    [TestCase("SUB-2026-00001", false)]
    [TestCase("12 345", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsValid_AcceptsOnlyUpToTenDigits(string? value, bool expected)
    {
        Assert.That(VariableSymbol.IsValid(value), Is.EqualTo(expected));
    }

    [Test]
    public void ForInvoice_IsTwoDigitYearAndEightDigitSequence()
    {
        Assert.That(VariableSymbol.ForInvoice(2026, 42), Is.EqualTo("2600000042"));
        Assert.That(VariableSymbol.ForInvoice(2030, VariableSymbol.MaxInvoiceSequence), Is.EqualTo("3099999999"));
    }

    [TestCase(0)]
    [TestCase(VariableSymbol.MaxInvoiceSequence + 1)]
    public void ForInvoice_SequenceOutOfRange_Throws(int sequence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VariableSymbol.ForInvoice(2026, sequence));
    }

    [TestCase("2600000042", 2026, 42)]
    [TestCase("2500000042", 2026, null)]
    [TestCase("3fa85f6457", 2026, null)]
    [TestCase("260042", 2026, null)]
    [TestCase(null, 2026, null)]
    public void InvoiceSequenceOf_ParsesOnlyInvoiceSymbolsOfTheYear(string? value, int year, int? expected)
    {
        Assert.That(VariableSymbol.InvoiceSequenceOf(value, year), Is.EqualTo(expected));
    }

}
