using Tabormat.Shared.Enums;

namespace Tabormat.Shared;

/// <summary>
/// How the text names an event by its type (D-051, D-092): „tábor“, „soustředění“, „akce“ in all seven cases, the
/// demonstrative and the adjective that agree with it, for the server (error messages, PDF) and the frontend alike.
/// An unknown type reads as a camp, the default type.
/// </summary>
public static class EventTypeLabelService
{
    /// <summary>The type whose word is the neutral „akce“: what a text says when no type is known or the events differ.</summary>
    public const EventType Neutral = EventType.Other;

    private enum Gender
    {
        MasculineInanimate,
        Neuter,
        Feminine
    }

    private static readonly Dictionary<EventType, string[]> DeclensionTable = new()
    {
        [EventType.Camp] = new[]
        {
            "tábor",    // Nominative  - kdo? co?
            "tábora",   // Genitive    - koho? čeho?
            "táboru",   // Dative      - komu? čemu?
            "tábor",    // Accusative  - koho? co?
            "tábore",   // Vocative    - oslovení
            "táboře",   // Locative    - o kom? o čem?
            "táborem"   // Instrumental - kým? čím?
        },
        [EventType.Training] = new[]
        {
            "soustředění",  // Nominative
            "soustředění",  // Genitive
            "soustředění",  // Dative
            "soustředění",  // Accusative
            "soustředění",  // Vocative
            "soustředění",  // Locative
            "soustředěním"  // Instrumental
        },
        [EventType.Other] = new[]
        {
            "akce",   // Nominative
            "akce",   // Genitive
            "akci",   // Dative
            "akci",   // Accusative
            "akce",   // Vocative
            "akci",   // Locative
            "akcí"    // Instrumental
        }
    };

    public static string GetName(EventType eventType, CzechCase czechCase)
    {
        if (!DeclensionTable.TryGetValue(eventType, out var forms))
            return "tábor";

        var index = (int)czechCase;
        if (index < 0 || index >= forms.Length)
            return "tábor";

        return forms[index];
    }

    public static string GetNameCapitalized(EventType eventType, CzechCase czechCase) =>
        Capitalize(GetName(eventType, czechCase));

    /// <summary>The text with the first letter upper-cased (a sentence start: „Vaše“, „Žádná“); an empty text stays.</summary>
    public static string Capitalize(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0]) + text[1..];

    private static readonly Dictionary<EventType, string[]> PluralTable = new()
    {
        [EventType.Camp] = new[]
        {
            "tábory",   // Nominative
            "táborů",   // Genitive
            "táborům",  // Dative
            "tábory",   // Accusative
            "tábory",   // Vocative
            "táborech", // Locative
            "tábory"    // Instrumental
        },
        [EventType.Training] = new[]
        {
            "soustředění",   // Nominative
            "soustředění",   // Genitive
            "soustředěním",  // Dative
            "soustředění",   // Accusative
            "soustředění",   // Vocative
            "soustředěních", // Locative
            "soustředěními"  // Instrumental
        },
        [EventType.Other] = new[]
        {
            "akce",   // Nominative
            "akcí",   // Genitive
            "akcím",  // Dative
            "akce",   // Accusative
            "akce",   // Vocative
            "akcích", // Locative
            "akcemi"  // Instrumental
        }
    };

    public static string GetPluralName(EventType eventType, CzechCase czechCase)
    {
        if (!PluralTable.TryGetValue(eventType, out var forms))
            forms = PluralTable[EventType.Camp];

        var index = (int)czechCase;
        if (index < 0 || index >= forms.Length)
            return forms[0];

        return forms[index];
    }

    public static string GetPluralNameCapitalized(EventType eventType, CzechCase czechCase) =>
        Capitalize(GetPluralName(eventType, czechCase));

    /// <summary>
    /// Returns the correctly gendered past participle suffix for an event type.
    /// Camp (masculine) → "", Training (neuter) → "o", Other (feminine) → "a".
    /// Usage: $"{Label} vytvořen{Suffix}" → "Tábor vytvořen" / "Soustředění vytvořeno" / "Akce vytvořena";
    /// $"{Label} byl{Suffix} zrušen{Suffix}" → "Tábor byl zrušen" / "Soustředění bylo zrušeno" / "Akce byla zrušena".
    /// </summary>
    public static string GetPastParticipleSuffix(EventType eventType)
    {
        return GenderOf(eventType) switch
        {
            Gender.Neuter => "o",       // neuter: vytvořeno, aktualizováno, smazáno
            Gender.Feminine => "a",     // feminine: vytvořena, aktualizována, smazána
            _ => ""                     // masculine inanimate: vytvořen, aktualizován, smazán
        };
    }

    // Demonstrative „ten“ with the „-to“ particle, by gender and case (Nominative … Instrumental).
    private static readonly Dictionary<Gender, string[]> DemonstrativeTable = new()
    {
        [Gender.MasculineInanimate] = new[] { "tento", "tohoto", "tomuto", "tento", "tento", "tomto", "tímto" },
        [Gender.Neuter] = new[] { "toto", "tohoto", "tomuto", "toto", "toto", "tomto", "tímto" },
        [Gender.Feminine] = new[] { "tato", "této", "této", "tuto", "tato", "této", "touto" }
    };

    /// <summary>
    /// The demonstrative that agrees with the type in the case: „tento tábor“, „toto soustředění“, „tuto akci“ (the
    /// Accusative), „tohoto tábora / tohoto soustředění / této akce“ (the Genitive).
    /// </summary>
    public static string GetDemonstrative(EventType eventType, CzechCase czechCase) =>
        DemonstrativeTable[GenderOf(eventType)][CaseIndex(czechCase)];

    /// <summary>The demonstrative with the name: „tento tábor“, „toto soustředění“, „tuto akci“.</summary>
    public static string GetDemonstrativeName(EventType eventType, CzechCase czechCase) =>
        $"{GetDemonstrative(eventType, czechCase)} {GetName(eventType, czechCase)}";

    // Endings of the hard adjective („nový“), by gender and case (Nominative … Instrumental).
    private static readonly Dictionary<Gender, string[]> AdjectiveEndingTable = new()
    {
        [Gender.MasculineInanimate] = new[] { "ý", "ého", "ému", "ý", "ý", "ém", "ým" },
        [Gender.Neuter] = new[] { "é", "ého", "ému", "é", "é", "ém", "ým" },
        [Gender.Feminine] = new[] { "á", "é", "é", "ou", "á", "é", "ou" }
    };

    /// <summary>
    /// A hard adjective (the stem without the ending of „nový“, „otevřený“, „zrušený“) that agrees with the type in
    /// the case: <c>GetAdjective("nov", Camp, Nominative)</c> „nový“, <c>(…, Training, Nominative)</c> „nové“,
    /// <c>(…, Other, Accusative)</c> „novou“, <c>(…, Camp, Genitive)</c> „nového“. Soft adjectives („poslední“) are not
    /// covered.
    /// </summary>
    public static string GetAdjective(string stem, EventType eventType, CzechCase czechCase) =>
        stem + AdjectiveEndingTable[GenderOf(eventType)][CaseIndex(czechCase)];

    // Endings of the hard adjective in the plural, by gender and case (Nominative … Instrumental): „žádné tábory“,
    // „žádná soustředění“, „žádné akce“.
    private static readonly Dictionary<Gender, string[]> PluralAdjectiveEndingTable = new()
    {
        [Gender.MasculineInanimate] = new[] { "é", "ých", "ým", "é", "é", "ých", "ými" },
        [Gender.Neuter] = new[] { "á", "ých", "ým", "á", "á", "ých", "ými" },
        [Gender.Feminine] = new[] { "é", "ých", "ým", "é", "é", "ých", "ými" }
    };

    /// <summary>
    /// A hard adjective in the plural (the stem without the ending of „žádný“, „přidaný“, „nový“) that agrees with the
    /// plural of the type in the case: <c>GetPluralAdjective("žádn", Camp, Nominative)</c> „žádné“, <c>(…, Training,
    /// Nominative)</c> „žádná“, <c>(…, Other, Accusative)</c> „žádné“. Soft adjectives („nejnovější“, „aktivní“) do not
    /// change with the type and need no helper.
    /// </summary>
    public static string GetPluralAdjective(string stem, EventType eventType, CzechCase czechCase) =>
        stem + PluralAdjectiveEndingTable[GenderOf(eventType)][CaseIndex(czechCase)];

    /// <summary>„žádné tábory“, „žádná soustředění“, „žádné akce“ (the Nominative / Accusative): the empty list of a type.</summary>
    public static string GetPluralNoneName(EventType eventType, CzechCase czechCase) =>
        $"{GetPluralAdjective("žádn", eventType, czechCase)} {GetPluralName(eventType, czechCase)}";

    // „všechen“ in the plural, by gender and case (Nominative … Instrumental).
    private static readonly Dictionary<Gender, string[]> PluralAllTable = new()
    {
        [Gender.MasculineInanimate] = new[] { "všechny", "všech", "všem", "všechny", "všechny", "všech", "všemi" },
        [Gender.Neuter] = new[] { "všechna", "všech", "všem", "všechna", "všechna", "všech", "všemi" },
        [Gender.Feminine] = new[] { "všechny", "všech", "všem", "všechny", "všechny", "všech", "všemi" }
    };

    /// <summary>„všechny tábory“, „všechna soustředění“, „všechny akce“ (the Nominative / Accusative).</summary>
    public static string GetPluralAll(EventType eventType, CzechCase czechCase) =>
        PluralAllTable[GenderOf(eventType)][CaseIndex(czechCase)];

    /// <summary>The possessives the texts address the organizer with („svůj první tábor“, „Váš první tábor“).</summary>
    public enum Possessive
    {
        /// <summary>„svůj“, the reflexive: „Vytvořte svůj první tábor“.</summary>
        Own,

        /// <summary>„váš“: „Váš první tábor se tu objeví“.</summary>
        Your
    }

    // The possessives in the singular, by gender and case (Nominative … Instrumental).
    private static readonly Dictionary<(Possessive, Gender), string[]> PossessiveTable = new()
    {
        [(Possessive.Own, Gender.MasculineInanimate)] = new[] { "svůj", "svého", "svému", "svůj", "svůj", "svém", "svým" },
        [(Possessive.Own, Gender.Neuter)] = new[] { "své", "svého", "svému", "své", "své", "svém", "svým" },
        [(Possessive.Own, Gender.Feminine)] = new[] { "svá", "své", "své", "svou", "svá", "své", "svou" },
        [(Possessive.Your, Gender.MasculineInanimate)] = new[] { "váš", "vašeho", "vašemu", "váš", "váš", "vašem", "vaším" },
        [(Possessive.Your, Gender.Neuter)] = new[] { "vaše", "vašeho", "vašemu", "vaše", "vaše", "vašem", "vaším" },
        [(Possessive.Your, Gender.Feminine)] = new[] { "vaše", "vaší", "vaší", "vaši", "vaše", "vaší", "vaší" }
    };

    /// <summary>
    /// The possessive that agrees with the type in the case: <c>GetPossessive(Own, Camp, Accusative)</c> „svůj“,
    /// <c>(Own, Training, Accusative)</c> „své“, <c>(Own, Other, Accusative)</c> „svou“; <c>(Your, Other, Nominative)</c>
    /// „vaše“ (<see cref="Capitalize"/> for a sentence start).
    /// </summary>
    public static string GetPossessive(Possessive possessive, EventType eventType, CzechCase czechCase) =>
        PossessiveTable[(possessive, GenderOf(eventType))][CaseIndex(czechCase)];

    /// <summary>
    /// The type a text names a set of events by, for a list or a navigation item that covers several events: one type
    /// among them → that type („Tábory“, „Soustředění“), different types → <see cref="Neutral"/> („Akce“), none (an
    /// organizer without an event yet) → <see cref="EventType.Camp"/>, the default type (D-051), so a new organizer sees
    /// „Tábory“. The result feeds <see cref="GetPluralNameCapitalized"/> and the other helpers like any type.
    /// </summary>
    public static EventType ForTypes(IEnumerable<EventType> types)
    {
        var found = types.Distinct().Take(2).ToList();
        return found.Count switch
        {
            0 => EventType.Camp,
            1 => found[0],
            _ => Neutral
        };
    }

    /// <summary>
    /// <see cref="ForTypes"/> for a context the app may not know yet (D-092): null (the answer has not arrived, it failed or
    /// it is an older server) → <see cref="Neutral"/>, because „akce“ is right for any events, a known empty set → the
    /// default <see cref="EventType.Camp"/> like <see cref="ForTypes"/>.
    /// </summary>
    public static EventType ForTypesOrNeutral(IEnumerable<EventType>? types) =>
        types is null ? Neutral : ForTypes(types);

    private static Gender GenderOf(EventType eventType) => eventType switch
    {
        EventType.Training => Gender.Neuter,
        EventType.Other => Gender.Feminine,
        _ => Gender.MasculineInanimate
    };

    private static int CaseIndex(CzechCase czechCase) =>
        Enum.IsDefined(czechCase) ? (int)czechCase : (int)CzechCase.Nominative;
}
