using Tabormat.Application.Demo;
using Tabormat.Application.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Demo;

/// <summary>The events of the demo organization.</summary>
internal enum DemoEventKey
{
    /// <summary>The summer camp: the required document, the custom fields, the terms and the transport.</summary>
    Summer,

    /// <summary>The day camp.</summary>
    Science,

    /// <summary>A free one-day event with no birth number.</summary>
    OpenDay,

    /// <summary>A weekend of three places, full, with two waiting and an open offer of a place.</summary>
    Trip,

    /// <summary>A camp being prepared, the registration closed.</summary>
    Prepared,

    /// <summary>An event that is over, with a paid and an overdue invoice.</summary>
    Past,
}

internal sealed record DemoEvent(
    DemoEventKey Key,
    string Name,
    EventType Type,
    int Capacity,
    decimal Price,
    string Description,
    string Location,
    int? MinAge,
    int? MaxAge,
    bool RequireBirthNumber = true,
    string? Terms = null,
    bool OpenRegistration = true);

internal sealed record DemoSecondGuardian(string FirstName, string LastName, Relationship Relationship, string Email, string Phone);

/// <summary>A parent account and the primary guardian of its applications.</summary>
internal sealed record DemoFamily(
    string Local, string FirstName, string LastName, Relationship Relationship, string Phone, string Address, DemoSecondGuardian? Second = null)
{
    public string Email => $"{Local}@{DemoAccounts.Domain}";
}

/// <summary>A child; <see cref="Age"/> is its age at the start of the summer camp, <see cref="Serial"/> makes its birth number its own.</summary>
internal sealed record DemoChild(
    string Key, string Family, string FirstName, string LastName, Gender Gender, int Age, int Month, int Day, string InsurerCode, int Serial);

/// <summary>Where an application of the demo ends.</summary>
internal enum DemoState
{
    /// <summary>Not sent: the child and the guardians only.</summary>
    Draft,
    New,
    PendingCompletion,
    Approved,
    Rejected,

    /// <summary>Sent, then cancelled by the parent.</summary>
    Cancelled,

    /// <summary>Sent to a full event.</summary>
    Waitlisted,

    /// <summary>Waitlisted, and the organizer offered it the place a cancellation freed.</summary>
    Offered,
}

internal enum DemoDocument
{
    None,
    PendingReview,
    Approved,
    Rejected,
}

internal enum DemoInvoice
{
    None,
    Issued,
    Sent,
    PartiallyPaid,
    Paid,
    Overdue,
}

/// <summary>One application of the demo. <see cref="SubmittedDaysAgo"/> is when it was sent (for a draft, when it was started), counted back from today.</summary>
internal sealed record DemoApplication(string Key, DemoEventKey Event, string Child, DemoState State, int SubmittedDaysAgo)
{
    public DemoDocument Document { get; init; }
    public DemoInvoice Invoice { get; init; }
    public string? Note { get; init; }
    public string? Health { get; init; }
    public string? Shirt { get; init; }
    public string? Tent { get; init; }
    public string? Pickup { get; init; }

    /// <summary>The reason of the rejection or the message of the request to complete.</summary>
    public string? Message { get; init; }

    /// <summary>The comment of a rejected document.</summary>
    public string? DocumentComment { get; init; }

    /// <summary>The parent asked for a correction of the child's data, the organizer has not decided yet.</summary>
    public bool ChangeRequest { get; init; }
}

/// <summary>
/// The fictional data of the public demo (taken from the former e2e seed): the sample organization, six families, nine children and fourteen applications
/// in every state the organizer sees. Everything is made up (the organization, the people, the birth numbers). The IČO and the bank account deliberately
/// fail their checksums and the phones start with 0 after +420, which is never assigned, so none of them belongs to a real subject. The postal addresses are
/// made up too; some of them may match real streets. The addresses of the accounts are in <see cref="DemoAccounts.Domain"/>. The dates are relative to today
/// (<see cref="DemoCalendar"/>).
/// </summary>
internal static class DemoData
{
    public const string OrganizationName = "Táborníci z Vysočiny, z.s.";
    public const string ShortName = "Táborníci";
    public const string OrganizerLocal = "poradatel";
    public const string ContactPhone = "+420 000 100 200";
    public const string Ico = "27123450";
    public const string Street = "Lesní 12";
    public const string City = "Jihlava";
    public const string PostalCode = "58601";
    public const string BankAccount = "2701234560/2010";
    public const string BankAccountIban = "CZ5920100000002701234560";

    public static string OrganizerEmail => $"{OrganizerLocal}@{DemoAccounts.Domain}";

    /// <summary>The partial payment of the invoice that stays partially paid.</summary>
    public const decimal PartialPayment = 1000m;

    /// <summary>
    /// The legal texts of the demo are obviously invented: Tabormat ships no wording, so the demo shows only where an organization puts its own
    /// (the policy has to have at least 100 characters).
    /// </summary>
    public const string PrivacyPolicyPlaceholder =
        "Ukázkový text zásad ochrany osobních údajů. Slouží jen pro ukázku Tabormatu a není právní vzor. "
        + "Skutečná organizace sem vloží vlastní zásady: kdo je správcem údajů, k jakému účelu a na jakém právním základě je zpracovává, "
        + "komu je předává, jak dlouho je uchovává a jaká práva mají rodiče.";

    public const string DataProcessingPlaceholder =
        "Ukázkový text souhlasu se zpracováním osobních údajů – není právní vzor. Organizace sem napíše vlastní znění.";

    public const string PrivacyPolicyConsentPlaceholder =
        "Ukázkový text potvrzení zásad ochrany osobních údajů – není právní vzor. Organizace sem napíše vlastní znění.";

    public const string SelfDeparturePlaceholder =
        "Ukázkový text souhlasu se samostatným odjezdem dítěte – není právní vzor. Organizace sem napíše vlastní znění.";

    private const string CampTerms =
        "Ukázkové podmínky – nejsou právní vzor. " +
        "Storno podmínky: do 31. 5. vracíme celou cenu, do 30. 6. 50 %, později jen při doložené nemoci dítěte. " +
        "Dítě s sebou přiveze kartičku pojišťovny, posudek o zdravotní způsobilosti a podepsané prohlášení o bezinfekčnosti " +
        "(ne starší než 1 den). Mobilní telefony děti odevzdávají vedoucím, volat domů lze v neděli odpoledne.";

    public static readonly IReadOnlyList<DemoEvent> Events =
    [
        new(DemoEventKey.Summer, "Letní tábor „Lesní moudrost“", EventType.Camp, 30, 6900m,
            "Čtrnáct dní pod stany s podsadou na louce u potoka. Celotáborová hra o tom, co se les může naučit nás, výpravy do okolí, " +
            "lanové aktivity, táborák a noční hra. Strava 5× denně, vaříme sami v táborové kuchyni. Na děti dohlíží 8 vedoucích " +
            "s kvalifikací hlavního vedoucího a zdravotník.",
            "Tábořiště U Tří buků, Vysočina", 7, 15, Terms: CampTerms),
        new(DemoEventKey.Science, "Příměstský tábor „Věda hrou“", EventType.Camp, 20, 2900m,
            "Pět dní objevování přírody a techniky: pokusy, mikroskopy, stavba vodního mlýnku a výlet do hvězdárny. " +
            "Program 8:00 až 16:00, oběd a dvě svačiny v ceně.",
            "Klubovna oddílu, Lesní 12, Jihlava", 6, 11),
        new(DemoEventKey.OpenDay, "Den otevřených dveří v klubovně", EventType.Other, 40, 0m,
            "Přijďte se podívat, jak u nás trávíme oddílové schůzky: hry, lanová dráha, ukázka táborových písní a čaj u kamen. " +
            "Vstup zdarma, stačí se přihlásit, ať víme, kolik nás bude.",
            "Klubovna oddílu, Lesní 12, Jihlava", null, null, RequireBirthNumber: false),
        new(DemoEventKey.Trip, "Víkendová výprava do srubu", EventType.Camp, 3, 1800m,
            "Pátek až neděle ve srubu u rybníka: stezka odvahy, vaření na ohni, výlet na rozhlednu a hry na celý víkend. " +
            "Srub má jen tři lůžka pro děti, proto je míst tak málo; kdo se nevejde, počká mezi náhradníky.",
            "Srub U Rybníka, Havlíčkobrodsko", 8, 15),
        new(DemoEventKey.Prepared, "Letní tábor pro starší (příprava)", EventType.Camp, 36, 5800m,
            "Dva týdny pod stany u řeky. Program se ještě připravuje, registraci otevřeme na jaře.",
            "Tábořiště u Sázavy", 8, 14, OpenRegistration: false),
        new(DemoEventKey.Past, "Víkendové soustředění oddílu", EventType.Training, 20, 950m,
            "Tři dny her, uzlování a první pomoci v klubovně oddílu; spí se ve spacácích na karimatkách.",
            "Klubovna oddílu, Lesní 12, Jihlava", 7, 15),
    ];

    public static DemoEvent Event(DemoEventKey key) => Events.Single(e => e.Key == key);

    public static readonly IReadOnlyList<DemoFamily> Families =
    [
        new("rodic1", "Jana", "Svobodová", Relationship.Mother, "+420 000 111 222", "Polní 7, 586 01 Jihlava",
            new DemoSecondGuardian("Pavel", "Svoboda", Relationship.Father, $"pavel.svoboda@{DemoAccounts.Domain}", "+420 000 333 444")),
        new("rodic2", "Petr", "Horák", Relationship.Father, "+420 000 210 310", "Brněnská 41, 586 01 Jihlava"),
        new("rodic3", "Lucie", "Marková", Relationship.Mother, "+420 000 220 320", "Za Prachárnou 3, 586 01 Jihlava"),
        new("rodic4", "Martin", "Král", Relationship.Father, "+420 000 230 330", "U Pivovaru 15, 588 13 Polná"),
        new("rodic5", "Kateřina", "Veselá", Relationship.Mother, "+420 000 240 340", "Hradní 2, 588 56 Telč"),
        new("rodic6", "Tomáš", "Procházka", Relationship.Father, "+420 000 250 350", "Nádražní 18, 396 01 Humpolec"),
    ];

    public static DemoFamily Family(string local) => Families.Single(f => f.Local == local);

    public static readonly IReadOnlyList<DemoChild> Children =
    [
        new("tereza", "rodic1", "Tereza", "Svobodová", Gender.Female, 11, 3, 14, "111", 101),
        new("matej", "rodic1", "Matěj", "Svoboda", Gender.Male, 7, 2, 9, "111", 102),
        new("adam", "rodic2", "Adam", "Horák", Gender.Male, 12, 5, 21, "201", 103),
        new("barbora", "rodic2", "Barbora", "Horáková", Gender.Female, 9, 4, 8, "201", 104),
        new("eliska", "rodic3", "Eliška", "Marková", Gender.Female, 10, 1, 30, "205", 105),
        new("ondrej", "rodic4", "Ondřej", "Král", Gender.Male, 13, 6, 11, "211", 106),
        new("anna", "rodic5", "Anna", "Veselá", Gender.Female, 11, 3, 7, "111", 107),
        new("vojtech", "rodic5", "Vojtěch", "Veselý", Gender.Male, 9, 6, 12, "111", 108),
        new("jakub", "rodic6", "Jakub", "Procházka", Gender.Male, 14, 4, 18, "207", 109),
    ];

    public static DemoChild Child(string key) => Children.Single(c => c.Key == key);

    /// <summary>
    /// The applications in the order they are sent: on the trip the three that take its places come before the two that wait (one of the three is then
    /// cancelled and its place offered to the first who waits).
    /// </summary>
    public static readonly IReadOnlyList<DemoApplication> Applications =
    [
        new("summer-tereza", DemoEventKey.Summer, "tereza", DemoState.Approved, 25)
        {
            Document = DemoDocument.Approved, Invoice = DemoInvoice.Paid, ChangeRequest = true,
            Health = "Alergie na pyl, s sebou antihistaminika.", Note = "Dcera jede poprvé, ráda by byla ve stanu s kamarádkou.",
            Shirt = "152", Tent = "S kamarádkou z oddílu, pokud to půjde.",
        },
        new("summer-adam", DemoEventKey.Summer, "adam", DemoState.Approved, 22)
        {
            Document = DemoDocument.Approved, Invoice = DemoInvoice.Sent, Shirt = "164",
        },
        new("trip-barbora", DemoEventKey.Trip, "barbora", DemoState.Approved, 20) { Invoice = DemoInvoice.PartiallyPaid },
        new("summer-jakub", DemoEventKey.Summer, "jakub", DemoState.Rejected, 18)
        {
            Shirt = "M",
            Message = "Tento turnus je pro starší chlapce už plně obsazený. Nabízíme místo náhradníka na víkendové výpravě.",
        },
        new("trip-anna", DemoEventKey.Trip, "anna", DemoState.Approved, 15) { Invoice = DemoInvoice.Issued },
        new("trip-vojtech", DemoEventKey.Trip, "vojtech", DemoState.Cancelled, 14),
        new("summer-ondrej", DemoEventKey.Summer, "ondrej", DemoState.PendingCompletion, 12)
        {
            Document = DemoDocument.Rejected, Health = "Astma, inhalátor má v batohu.", Shirt = "S",
            DocumentComment = "Sken posudku je nečitelný, nahrajte prosím ostřejší kopii.",
            Message = "Nahrajte prosím čitelný posudek o zdravotní způsobilosti a upřesněte, jaké léky na astma Ondřej používá.",
        },
        new("trip-jakub", DemoEventKey.Trip, "jakub", DemoState.Offered, 8) { Note = "Jakub rád chodí do přírody." },
        new("trip-eliska", DemoEventKey.Trip, "eliska", DemoState.Waitlisted, 6),
        new("summer-eliska", DemoEventKey.Summer, "eliska", DemoState.New, 3)
        {
            Document = DemoDocument.PendingReview, Note = "Prosíme o stan s kamarádkou z Jihlavy.", Shirt = "140",
        },
        new("science-matej", DemoEventKey.Science, "matej", DemoState.New, 2) { Pickup = "Maminka nebo babička" },
        new("science-eliska", DemoEventKey.Science, "eliska", DemoState.Draft, 1),
        new("past-tereza", DemoEventKey.Past, "tereza", DemoState.Approved, 55) { Invoice = DemoInvoice.Paid },
        new("past-adam", DemoEventKey.Past, "adam", DemoState.Approved, 52) { Invoice = DemoInvoice.Overdue },
    ];

    /// <summary>The correction the parent of the change request asks for: the child's health insurer.</summary>
    public const string ChangeRequestInsurerCode = "207";

    public const string ChangeRequestNote = "Od ledna má Tereza pojišťovnu OZP, prosíme o opravu v přihlášce.";

    /// <summary>The quick replies of the organizer's mailbox.</summary>
    public static readonly IReadOnlyList<(string Name, string Body)> ReplySnippets =
    [
        ("Platba faktury",
            "Dobrý den,\n\nděkujeme za zprávu. Fakturu najdete v aplikaci u přihlášky. Zaplatit ji můžete převodem na účet uvedený na faktuře, " +
            "jako variabilní symbol uveďte číslo faktury.\n\nS pozdravem\nTáborníci z Vysočiny"),
        ("Co s sebou",
            "Dobrý den,\n\nseznam věcí s sebou najdete v informacích k akci v aplikaci. Nezapomeňte prosím kartičku pojišťovny " +
            "a posudek o zdravotní způsobilosti.\n\nS pozdravem\nTáborníci z Vysočiny"),
    ];
}

/// <summary>
/// The dates of the demo, relative to <see cref="Today"/> (the day in Prague): the summer camp starts on the nearest 4 July at least 30 days away, the day
/// camp on the Monday after 9 August of the same summer, the open day on a Saturday at least 60 days away, the trip on a Friday at least 90 days away and the
/// past event ran from 30 to 28 days ago. The ages of the children are their ages at the start of the summer camp.
/// </summary>
internal sealed class DemoCalendar
{
    /// <summary>How many days the past event is moved back after it was made (a service makes no event in the past).</summary>
    public const int PastShiftDays = 31;

    public DemoCalendar(DateOnly today)
    {
        Today = today;
        var july4 = new DateOnly(today.Year, 7, 4);
        SummerYear = july4.DayNumber - today.DayNumber >= 30 ? today.Year : today.Year + 1;
    }

    public static DemoCalendar At(DateTime utcNow) => new(DateOnly.FromDateTime(PragueTime.ToPragueDate(utcNow)));

    public DateOnly Today { get; }

    public int SummerYear { get; }

    /// <summary>The first and the last day of the event as it ends up.</summary>
    public (DateOnly First, DateOnly Last) Days(DemoEventKey key)
    {
        switch (key)
        {
            case DemoEventKey.Summer:
                return (new DateOnly(SummerYear, 7, 4), new DateOnly(SummerYear, 7, 17));
            case DemoEventKey.Science:
                var monday = OnOrAfter(new DateOnly(SummerYear, 8, 9), DayOfWeek.Monday);
                return (monday, monday.AddDays(4));
            case DemoEventKey.OpenDay:
                var saturday = OnOrAfter(Today.AddDays(60), DayOfWeek.Saturday);
                return (saturday, saturday);
            case DemoEventKey.Trip:
                var friday = OnOrAfter(Today.AddDays(90), DayOfWeek.Friday);
                return (friday, friday.AddDays(2));
            case DemoEventKey.Prepared:
                return (new DateOnly(SummerYear, 8, 2), new DateOnly(SummerYear, 8, 14));
            case DemoEventKey.Past:
                return (Today.AddDays(-30), Today.AddDays(-28));
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, null);
        }
    }

    /// <summary>The first and the last day the event is made with: the past event is made in the future and moved back by <see cref="PastShiftDays"/>.</summary>
    public (DateOnly First, DateOnly Last) DaysWhenMade(DemoEventKey key)
    {
        var (first, last) = Days(key);
        return key == DemoEventKey.Past ? (first.AddDays(PastShiftDays), last.AddDays(PastShiftDays)) : (first, last);
    }

    /// <summary>The start and the end of the event in UTC, at the hours of the event in Prague.</summary>
    public (DateTime Start, DateTime End) Times(DemoEventKey key, bool whenMade)
    {
        var (first, last) = whenMade ? DaysWhenMade(key) : Days(key);
        var (startHour, endHour) = key switch
        {
            DemoEventKey.Science => (8, 16),
            DemoEventKey.OpenDay => (10, 14),
            DemoEventKey.Trip => (17, 15),
            DemoEventKey.Past => (17, 14),
            _ => (9, 12),
        };
        return (InPrague(first, startHour), InPrague(last, endHour));
    }

    public DateOnly DateOfBirth(DemoChild child) => new(SummerYear - child.Age, child.Month, child.Day);

    /// <summary>A moment of a day back from today, in UTC (evening in Prague, a minute per <paramref name="minute"/> so no two are the same).</summary>
    public DateTime DaysAgo(int days, int minute = 0) => InPrague(Today.AddDays(-days), 19).AddMinutes(minute);

    public static DateTime InPrague(DateOnly day, int hour) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Unspecified), PragueTime.Zone);

    private static DateOnly OnOrAfter(DateOnly day, DayOfWeek dayOfWeek) => day.AddDays(((int)dayOfWeek - (int)day.DayOfWeek + 7) % 7);
}
