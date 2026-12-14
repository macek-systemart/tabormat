using System.Security.Cryptography;
using System.Text;

namespace Tabormat.Application.Services;

/// <summary>
/// Ochrana přihlášení proti zkoušení hesel. Počítá se podle normalizovaného přihlašovacího e-mailu
/// (<see cref="AccountKey"/>), ať účet existuje, nebo ne: neexistující e-mail jde stejnou cestou (rezervace, ověření
/// proti dummy hashi, stejná odpověď), takže odpověď ani doba odezvy neprozradí existenci účtu ani zámek. Nikde se
/// nečeká (žádné umělé zpomalení).
/// <list type="number">
/// <item>Dvojice (e-mail, síť klienta podle <see cref="ClientNetwork"/>): po <see cref="MaxFailuresPerNetwork"/>
/// neúspěšných pokusech během <see cref="FailureWindow"/> se přihlášení k e-mailu z této sítě na
/// <see cref="NetworkLockoutDuration"/> zablokuje. Útočník z jedné sítě nezamkne oběť, která se přihlašuje odjinud.</item>
/// <item>Strop účtu přes všechny sítě (distribuovaný útok): nejvýš <see cref="MaxFailuresPerAccount"/> neúspěšných
/// ověření hesla během <see cref="FailureWindow"/>. Nad stropem dostane každý pokus o přihlášení k e-mailu stejnou
/// generickou odpověď bez ověření hesla (i se správným heslem), dokud okno nevyprší.</item>
/// </list>
/// Pokus se do obou počítadel atomicky zarezervuje ještě před ověřením hesla (souběžné požadavky strop nepřekročí);
/// pokus bez rezervace nic nezapíše. Úspěšné přihlášení vynuluje svou síť a vrátí svůj pokus ze stropu účtu (strop tak
/// vyčerpají jen neúspěšná ověření). Reset hesla z e-mailu smaže obě počítadla e-mailu a síť, ze které proběhl, vyjme
/// na <see cref="ResetGrantDuration"/> ze stropu účtu (zámek sítě dál platí): útok, který smazaný strop hned znovu
/// naplní, tak vlastníka e-mailu z této sítě nezablokuje. Prošlé záznamy maže denní retence (DataRetention).
/// Stejnými počítadly prochází i ověření hesla při změně hesla a výmazu účtu (<see cref="PasswordConfirmationService"/>):
/// pokusy z těchto cest se sčítají s pokusy o přihlášení a zámek platí pro obojí.
/// </summary>
public static class LoginLockout
{
    public const int MaxFailuresPerNetwork = 5;

    public const int MaxFailuresPerAccount = 20;

    /// <summary>Okno, ve kterém se počítají neúspěšné pokusy (od prvního pokusu okna).</summary>
    public static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan NetworkLockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Jak dlouho po resetu hesla je síť, ze které reset proběhl, vyjmutá ze stropu účtu.</summary>
    public static readonly TimeSpan ResetGrantDuration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Klíč počítadel pro přihlašovací e-mail: SHA-256 (hex) e-mailu bez okrajových mezer a v malých písmenech.
    /// Varianty zápisu téhož e-mailu sdílí počítadla a tabulka neobsahuje e-maily zadané útočníkem v čitelné podobě.
    /// </summary>
    public static string AccountKey(string email) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant())));

    /// <summary>
    /// Klíč počítadel pro pokus o e-mail ze sítě klienta: <see cref="AccountKey"/>, ve veřejném demu (<paramref name="demo"/>) stejný hash e-mailu
    /// spolu se sítí. Do zveřejněných účtů dema se přihlašují všichni návštěvníci, takže strop účtu přes všechny sítě by jeden z nich mohl vyčerpat
    /// a zamknout účet ostatním. Se sítí v klíči strop nikdy nezabere (síť se zamkne po <see cref="MaxFailuresPerNetwork"/> pokusech, dlouho před ním)
    /// a zámek sítě platí dál.
    /// </summary>
    public static string CounterKey(string email, string clientNetwork, bool demo) =>
        demo ? AccountKey($"{email.Trim()}|{clientNetwork}") : AccountKey(email);
}
