using System.Globalization;

// Bez namespace: SetUpFixture platí pro všechny testy v assembly.
/// <summary>Frontend běží vždy v kultuře cs-CZ (Program.cs); testy formátování musí běžet ve stejné kultuře.</summary>
[SetUpFixture]
public sealed class CzechCultureSetUp
{
    [OneTimeSetUp]
    public void UseCzechCulture()
    {
        var czech = new CultureInfo("cs-CZ");
        CultureInfo.DefaultThreadCurrentCulture = czech;
        CultureInfo.DefaultThreadCurrentUICulture = czech;
        CultureInfo.CurrentCulture = czech;
        CultureInfo.CurrentUICulture = czech;
    }
}
