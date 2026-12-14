using NUnit.Framework;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class SensitiveFieldHintTests
{
    [TestCase("Alergie")]
    [TestCase("alergie na pyl")]
    [TestCase("ALERGIE")]
    [TestCase("Zdravotní omezení")]
    [TestCase("Zdravotni stav dítěte")]
    [TestCase("Užívané léky")]
    [TestCase("Uzivane leky")]
    [TestCase("Lék na astma")]
    [TestCase("lek")]
    [TestCase("Potvrzení od lékaře")]
    [TestCase("Diagnóza")]
    [TestCase("Stanovená diagnoza")]
    [TestCase("Medikace")]
    [TestCase("Dieta / stravování")]
    [TestCase("Očkování")]
    [TestCase("Ockovani proti klíšťovce")]
    [TestCase("Chronická nemoc")]
    [TestCase("Epilepsie")]
    [TestCase("Cukrovka")]
    [TestCase("Zdravotní pojišťovna")]
    [TestCase("Pojistovna")]
    [TestCase("Rodné číslo dítěte")]
    [TestCase("rodne cislo")]
    [TestCase("Postižení")]
    [TestCase("ZDRAVOTNÍ OMEZENÍ")]
    public void ANameAboutHealth_LooksSensitive(string label) => Assert.That(SensitiveFieldHint.LooksSensitive(label), Is.True, label);

    [TestCase("Přezdívka")]
    [TestCase("Velikost trička")]
    [TestCase("Telefon na rodiče")]
    [TestCase("Plavec")]
    [TestCase("Pozdrav pro vedoucí")]
    [TestCase("Kolektiv")]
    [TestCase("Lekce plavání")]
    [TestCase("Kolik dětí z oddílu")]
    public void AnOrdinaryName_DoesNotLookSensitive(string label) => Assert.That(SensitiveFieldHint.LooksSensitive(label), Is.False, label);

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void NoName_DoesNotLookSensitive(string? label) => Assert.That(SensitiveFieldHint.LooksSensitive(label), Is.False);
}
