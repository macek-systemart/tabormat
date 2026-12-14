using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Shared;

[TestFixture]
public class EventTypeLabelServiceTests
{
    private const EventType Unknown = (EventType)99;

    [TestCase(EventType.Camp, CzechCase.Nominative, "tábor")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "tábora")]
    [TestCase(EventType.Camp, CzechCase.Dative, "táboru")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "tábor")]
    [TestCase(EventType.Camp, CzechCase.Vocative, "tábore")]
    [TestCase(EventType.Camp, CzechCase.Locative, "táboře")]
    [TestCase(EventType.Camp, CzechCase.Instrumental, "táborem")]
    [TestCase(EventType.Training, CzechCase.Nominative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Genitive, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Dative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Accusative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Vocative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Locative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "soustředěním")]
    [TestCase(EventType.Other, CzechCase.Nominative, "akce")]
    [TestCase(EventType.Other, CzechCase.Genitive, "akce")]
    [TestCase(EventType.Other, CzechCase.Dative, "akci")]
    [TestCase(EventType.Other, CzechCase.Accusative, "akci")]
    [TestCase(EventType.Other, CzechCase.Vocative, "akce")]
    [TestCase(EventType.Other, CzechCase.Locative, "akci")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "akcí")]
    [TestCase(Unknown, CzechCase.Nominative, "tábor")]
    [TestCase(EventType.Camp, (CzechCase)99, "tábor")]
    public void GetName_DeclinesTheEventType(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetName(eventType, czechCase), Is.EqualTo(expected));
    }

    [TestCase(EventType.Camp, CzechCase.Nominative, "Tábor")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "Tábora")]
    [TestCase(EventType.Training, CzechCase.Nominative, "Soustředění")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "Soustředěním")]
    [TestCase(EventType.Other, CzechCase.Nominative, "Akce")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "Akcí")]
    [TestCase(Unknown, CzechCase.Nominative, "Tábor")]
    public void GetNameCapitalized_CapitalizesTheFirstLetter(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetNameCapitalized(eventType, czechCase), Is.EqualTo(expected));
    }

    [TestCase(EventType.Camp, CzechCase.Nominative, "tábory")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "táborů")]
    [TestCase(EventType.Camp, CzechCase.Dative, "táborům")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "tábory")]
    [TestCase(EventType.Camp, CzechCase.Vocative, "tábory")]
    [TestCase(EventType.Camp, CzechCase.Locative, "táborech")]
    [TestCase(EventType.Camp, CzechCase.Instrumental, "tábory")]
    [TestCase(EventType.Training, CzechCase.Nominative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Genitive, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Dative, "soustředěním")]
    [TestCase(EventType.Training, CzechCase.Accusative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Vocative, "soustředění")]
    [TestCase(EventType.Training, CzechCase.Locative, "soustředěních")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "soustředěními")]
    [TestCase(EventType.Other, CzechCase.Nominative, "akce")]
    [TestCase(EventType.Other, CzechCase.Genitive, "akcí")]
    [TestCase(EventType.Other, CzechCase.Dative, "akcím")]
    [TestCase(EventType.Other, CzechCase.Accusative, "akce")]
    [TestCase(EventType.Other, CzechCase.Vocative, "akce")]
    [TestCase(EventType.Other, CzechCase.Locative, "akcích")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "akcemi")]
    [TestCase(Unknown, CzechCase.Nominative, "tábory")]
    [TestCase(Unknown, CzechCase.Genitive, "táborů")]
    [TestCase(EventType.Camp, (CzechCase)99, "tábory")]
    public void GetPluralName_DeclinesTheEventTypeInAllCases(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetPluralName(eventType, czechCase), Is.EqualTo(expected));
    }

    [TestCase(EventType.Camp, "Tábory")]
    [TestCase(EventType.Training, "Soustředění")]
    [TestCase(EventType.Other, "Akce")]
    [TestCase(Unknown, "Tábory")]
    public void GetPluralNameCapitalized_CapitalizesTheFirstLetter(EventType eventType, string expected)
    {
        Assert.That(EventTypeLabelService.GetPluralNameCapitalized(eventType, CzechCase.Nominative), Is.EqualTo(expected));
    }

    // "Tábor vytvořen" / "Soustředění vytvořeno" / "Akce vytvořena"
    [TestCase(EventType.Camp, "")]
    [TestCase(EventType.Training, "o")]
    [TestCase(EventType.Other, "a")]
    [TestCase(Unknown, "")]
    public void GetPastParticipleSuffix_MatchesTheGrammaticalGender(EventType eventType, string expected)
    {
        Assert.That(EventTypeLabelService.GetPastParticipleSuffix(eventType), Is.EqualTo(expected));
    }

    // The sentence a caller builds from the helpers reads right for every type.
    [TestCase(EventType.Camp, "Tábor byl zrušen, přihlášku nelze odeslat.")]
    [TestCase(EventType.Training, "Soustředění bylo zrušeno, přihlášku nelze odeslat.")]
    [TestCase(EventType.Other, "Akce byla zrušena, přihlášku nelze odeslat.")]
    public void GetPastParticipleSuffix_BuildsThePastTenseOfTheTypeSentence(EventType eventType, string expected)
    {
        var suffix = EventTypeLabelService.GetPastParticipleSuffix(eventType);

        var sentence = $"{EventTypeLabelService.GetNameCapitalized(eventType, CzechCase.Nominative)} byl{suffix} zrušen{suffix}, přihlášku nelze odeslat.";

        Assert.That(sentence, Is.EqualTo(expected));
    }

    // "tento tábor" / "toto soustředění" / "tato akce": the demonstrative agrees with the gender of the type.
    [TestCase(EventType.Camp, CzechCase.Nominative, "tento")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "tohoto")]
    [TestCase(EventType.Camp, CzechCase.Dative, "tomuto")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "tento")]
    [TestCase(EventType.Camp, CzechCase.Vocative, "tento")]
    [TestCase(EventType.Camp, CzechCase.Locative, "tomto")]
    [TestCase(EventType.Camp, CzechCase.Instrumental, "tímto")]
    [TestCase(EventType.Training, CzechCase.Nominative, "toto")]
    [TestCase(EventType.Training, CzechCase.Genitive, "tohoto")]
    [TestCase(EventType.Training, CzechCase.Dative, "tomuto")]
    [TestCase(EventType.Training, CzechCase.Accusative, "toto")]
    [TestCase(EventType.Training, CzechCase.Vocative, "toto")]
    [TestCase(EventType.Training, CzechCase.Locative, "tomto")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "tímto")]
    [TestCase(EventType.Other, CzechCase.Nominative, "tato")]
    [TestCase(EventType.Other, CzechCase.Genitive, "této")]
    [TestCase(EventType.Other, CzechCase.Dative, "této")]
    [TestCase(EventType.Other, CzechCase.Accusative, "tuto")]
    [TestCase(EventType.Other, CzechCase.Vocative, "tato")]
    [TestCase(EventType.Other, CzechCase.Locative, "této")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "touto")]
    [TestCase(Unknown, CzechCase.Nominative, "tento")]
    [TestCase(EventType.Other, (CzechCase)99, "tato")]
    public void GetDemonstrative_AgreesWithTheGenderOfTheType(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetDemonstrative(eventType, czechCase), Is.EqualTo(expected));
    }

    [TestCase(EventType.Camp, CzechCase.Accusative, "tento tábor")]
    [TestCase(EventType.Training, CzechCase.Accusative, "toto soustředění")]
    [TestCase(EventType.Other, CzechCase.Accusative, "tuto akci")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "tohoto tábora")]
    [TestCase(EventType.Training, CzechCase.Genitive, "tohoto soustředění")]
    [TestCase(EventType.Other, CzechCase.Genitive, "této akce")]
    [TestCase(EventType.Camp, CzechCase.Locative, "tomto táboře")]
    [TestCase(EventType.Training, CzechCase.Locative, "tomto soustředění")]
    [TestCase(EventType.Other, CzechCase.Locative, "této akci")]
    [TestCase(EventType.Camp, CzechCase.Instrumental, "tímto táborem")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "tímto soustředěním")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "touto akcí")]
    public void GetDemonstrativeName_PutsTheDemonstrativeBeforeTheName(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetDemonstrativeName(eventType, czechCase), Is.EqualTo(expected));
    }

    // "nový tábor" / "nové soustředění" / "novou akci"
    [TestCase(EventType.Camp, CzechCase.Nominative, "nový")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "nového")]
    [TestCase(EventType.Camp, CzechCase.Dative, "novému")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "nový")]
    [TestCase(EventType.Camp, CzechCase.Locative, "novém")]
    [TestCase(EventType.Camp, CzechCase.Instrumental, "novým")]
    [TestCase(EventType.Training, CzechCase.Nominative, "nové")]
    [TestCase(EventType.Training, CzechCase.Genitive, "nového")]
    [TestCase(EventType.Training, CzechCase.Accusative, "nové")]
    [TestCase(EventType.Training, CzechCase.Locative, "novém")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "novým")]
    [TestCase(EventType.Other, CzechCase.Nominative, "nová")]
    [TestCase(EventType.Other, CzechCase.Genitive, "nové")]
    [TestCase(EventType.Other, CzechCase.Dative, "nové")]
    [TestCase(EventType.Other, CzechCase.Accusative, "novou")]
    [TestCase(EventType.Other, CzechCase.Locative, "nové")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "novou")]
    [TestCase(Unknown, CzechCase.Nominative, "nový")]
    public void GetAdjective_AgreesWithTheGenderOfTheType(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetAdjective("nov", eventType, czechCase), Is.EqualTo(expected));
    }

    // One type → that type, different types → the neutral "akce", none → the default type (a new organizer sees "Tábory").
    [Test]
    public void ForTypes_OneType_IsThatType([Values] EventType type)
    {
        Assert.That(EventTypeLabelService.ForTypes([type, type, type]), Is.EqualTo(type));
    }

    [TestCase(EventType.Camp, EventType.Training)]
    [TestCase(EventType.Camp, EventType.Other)]
    [TestCase(EventType.Training, EventType.Other)]
    public void ForTypes_DifferentTypes_AreTheNeutralEvent(EventType first, EventType second)
    {
        var type = EventTypeLabelService.ForTypes([first, second, first]);

        Assert.Multiple(() =>
        {
            Assert.That(type, Is.EqualTo(EventTypeLabelService.Neutral));
            Assert.That(EventTypeLabelService.GetPluralNameCapitalized(type, CzechCase.Nominative), Is.EqualTo("Akce"));
        });
    }

    [Test]
    public void ForTypes_NoType_IsTheDefaultCamp()
    {
        var type = EventTypeLabelService.ForTypes([]);

        Assert.Multiple(() =>
        {
            Assert.That(type, Is.EqualTo(EventType.Camp));
            Assert.That(EventTypeLabelService.GetPluralNameCapitalized(type, CzechCase.Nominative), Is.EqualTo("Tábory"));
        });
    }

    [TestCase(EventType.Camp, CzechCase.Nominative, "žádné tábory")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "žádné tábory")]
    [TestCase(EventType.Training, CzechCase.Nominative, "žádná soustředění")]
    [TestCase(EventType.Training, CzechCase.Accusative, "žádná soustředění")]
    [TestCase(EventType.Other, CzechCase.Nominative, "žádné akce")]
    [TestCase(EventType.Other, CzechCase.Accusative, "žádné akce")]
    public void GetPluralNoneName_AgreesWithThePlural(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetPluralNoneName(eventType, czechCase), Is.EqualTo(expected));
    }

    // D-092: a context the app does not know yet (null) reads as the neutral "akce", a known empty one as the default camp.
    [Test]
    public void ForTypesOrNeutral_UnknownContext_IsTheNeutralEvent()
    {
        Assert.That(EventTypeLabelService.ForTypesOrNeutral(null), Is.EqualTo(EventTypeLabelService.Neutral));
    }

    [Test]
    public void ForTypesOrNeutral_KnownContext_IsForTypes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EventTypeLabelService.ForTypesOrNeutral([]), Is.EqualTo(EventType.Camp));
            Assert.That(EventTypeLabelService.ForTypesOrNeutral([EventType.Training]), Is.EqualTo(EventType.Training));
            Assert.That(EventTypeLabelService.ForTypesOrNeutral([EventType.Camp, EventType.Training]), Is.EqualTo(EventTypeLabelService.Neutral));
        });
    }

    [Test]
    public void Neutral_IsTheWordAkce()
    {
        Assert.That(EventTypeLabelService.GetName(EventTypeLabelService.Neutral, CzechCase.Nominative), Is.EqualTo("akce"));
    }

    // The plural adjective agrees with the plural of the type: "žádné tábory", "žádná soustředění", "žádné akce".
    [TestCase(EventType.Camp, CzechCase.Nominative, "žádné")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "žádné")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "žádných")]
    [TestCase(EventType.Camp, CzechCase.Dative, "žádným")]
    [TestCase(EventType.Camp, CzechCase.Locative, "žádných")]
    [TestCase(EventType.Camp, CzechCase.Instrumental, "žádnými")]
    [TestCase(EventType.Training, CzechCase.Nominative, "žádná")]
    [TestCase(EventType.Training, CzechCase.Accusative, "žádná")]
    [TestCase(EventType.Training, CzechCase.Genitive, "žádných")]
    [TestCase(EventType.Other, CzechCase.Nominative, "žádné")]
    [TestCase(EventType.Other, CzechCase.Accusative, "žádné")]
    [TestCase(EventType.Other, CzechCase.Instrumental, "žádnými")]
    [TestCase(Unknown, CzechCase.Nominative, "žádné")]
    public void GetPluralAdjective_AgreesWithThePluralOfTheType(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetPluralAdjective("žádn", eventType, czechCase), Is.EqualTo(expected));
    }

    [TestCase(EventType.Camp, "Naposledy přidané tábory")]
    [TestCase(EventType.Training, "Naposledy přidaná soustředění")]
    [TestCase(EventType.Other, "Naposledy přidané akce")]
    public void GetPluralAdjective_BuildsAPhraseWithThePlural(EventType eventType, string expected)
    {
        var phrase = $"Naposledy {EventTypeLabelService.GetPluralAdjective("přidan", eventType, CzechCase.Nominative)} "
            + EventTypeLabelService.GetPluralName(eventType, CzechCase.Nominative);

        Assert.That(phrase, Is.EqualTo(expected));
    }

    [TestCase(EventType.Camp, CzechCase.Nominative, "všechny")]
    [TestCase(EventType.Camp, CzechCase.Accusative, "všechny")]
    [TestCase(EventType.Camp, CzechCase.Genitive, "všech")]
    [TestCase(EventType.Training, CzechCase.Nominative, "všechna")]
    [TestCase(EventType.Training, CzechCase.Accusative, "všechna")]
    [TestCase(EventType.Training, CzechCase.Instrumental, "všemi")]
    [TestCase(EventType.Other, CzechCase.Nominative, "všechny")]
    [TestCase(EventType.Other, CzechCase.Dative, "všem")]
    public void GetPluralAll_AgreesWithThePluralOfTheType(EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetPluralAll(eventType, czechCase), Is.EqualTo(expected));
    }

    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Camp, CzechCase.Accusative, "svůj")]
    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Training, CzechCase.Accusative, "své")]
    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Other, CzechCase.Accusative, "svou")]
    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Camp, CzechCase.Genitive, "svého")]
    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Other, CzechCase.Genitive, "své")]
    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Training, CzechCase.Locative, "svém")]
    [TestCase(EventTypeLabelService.Possessive.Own, EventType.Other, CzechCase.Instrumental, "svou")]
    [TestCase(EventTypeLabelService.Possessive.Your, EventType.Camp, CzechCase.Nominative, "váš")]
    [TestCase(EventTypeLabelService.Possessive.Your, EventType.Training, CzechCase.Nominative, "vaše")]
    [TestCase(EventTypeLabelService.Possessive.Your, EventType.Other, CzechCase.Nominative, "vaše")]
    [TestCase(EventTypeLabelService.Possessive.Your, EventType.Other, CzechCase.Accusative, "vaši")]
    [TestCase(EventTypeLabelService.Possessive.Your, EventType.Camp, CzechCase.Genitive, "vašeho")]
    [TestCase(EventTypeLabelService.Possessive.Your, EventType.Other, CzechCase.Dative, "vaší")]
    public void GetPossessive_AgreesWithTheType(
        EventTypeLabelService.Possessive possessive, EventType eventType, CzechCase czechCase, string expected)
    {
        Assert.That(EventTypeLabelService.GetPossessive(possessive, eventType, czechCase), Is.EqualTo(expected));
    }

    [Test]
    public void Capitalize_UpperCasesTheFirstLetterOnly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EventTypeLabelService.Capitalize("vaše"), Is.EqualTo("Vaše"));
            Assert.That(EventTypeLabelService.Capitalize("Žádná"), Is.EqualTo("Žádná"));
            Assert.That(EventTypeLabelService.Capitalize(""), Is.EqualTo(""));
        });
    }
}
