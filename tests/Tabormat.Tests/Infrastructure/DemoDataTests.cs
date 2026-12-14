using System.Numerics;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Demo;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The fictional data of the demo hold on any day the seed runs: the dates relative to today, the ages the events admit, the birth numbers. The seed
/// itself, over PostgreSQL, is <c>DemoSeederTests</c>.
/// </summary>
[TestFixture]
public class DemoDataTests
{
    // Every day of three years: the leap year, the turn of the year and the 4 July cut-off of each.
    private static IEnumerable<DateOnly> EveryDay()
    {
        for (var day = new DateOnly(2026, 1, 1); day <= new DateOnly(2028, 12, 31); day = day.AddDays(1))
        {
            yield return day;
        }
    }

    [TestCase("2027-03-15", 2027)]
    [TestCase("2027-06-04", 2027)]
    [TestCase("2027-06-05", 2028)]
    [TestCase("2027-06-20", 2028)]
    [TestCase("2027-07-10", 2028)]
    [TestCase("2027-12-31", 2028)]
    public void Summer_camp_is_the_nearest_4_July_at_least_30_days_away(string today, int summerYear)
    {
        var calendar = new DemoCalendar(DateOnly.Parse(today));

        Assert.That(calendar.SummerYear, Is.EqualTo(summerYear));
        Assert.That(calendar.Days(DemoEventKey.Summer).First, Is.EqualTo(new DateOnly(summerYear, 7, 4)));
    }

    [Test]
    public void Days_of_the_events_follow_today()
    {
        foreach (var today in EveryDay())
        {
            var calendar = new DemoCalendar(today);
            var summer = calendar.Days(DemoEventKey.Summer);
            var science = calendar.Days(DemoEventKey.Science);
            var openDay = calendar.Days(DemoEventKey.OpenDay);
            var trip = calendar.Days(DemoEventKey.Trip);
            var past = calendar.Days(DemoEventKey.Past);

            Assert.Multiple(() =>
            {
                Assert.That(summer.First.DayNumber - today.DayNumber, Is.GreaterThanOrEqualTo(30), $"{today}: summer camp");
                Assert.That(science.First.DayOfWeek, Is.EqualTo(DayOfWeek.Monday), $"{today}: day camp");
                Assert.That(science.First, Is.GreaterThanOrEqualTo(new DateOnly(calendar.SummerYear, 8, 9)).And.LessThan(new DateOnly(calendar.SummerYear, 8, 16)));
                Assert.That(openDay.First.DayOfWeek, Is.EqualTo(DayOfWeek.Saturday), $"{today}: open day");
                Assert.That(openDay.First.DayNumber - today.DayNumber, Is.InRange(60, 66), $"{today}: open day");
                Assert.That(trip.First.DayOfWeek, Is.EqualTo(DayOfWeek.Friday), $"{today}: trip");
                Assert.That(trip.First.DayNumber - today.DayNumber, Is.InRange(90, 96), $"{today}: trip");
                Assert.That(past, Is.EqualTo((today.AddDays(-30), today.AddDays(-28))), $"{today}: past event");
            });
        }
    }

    [Test]
    public void Every_event_is_made_in_the_future_and_ends_after_it_starts()
    {
        foreach (var today in EveryDay())
        {
            var calendar = new DemoCalendar(today);
            // The latest moment of the day in Prague the seed can run at.
            var now = DemoCalendar.InPrague(today, 23).AddMinutes(59);
            foreach (var definition in DemoData.Events)
            {
                var made = calendar.Times(definition.Key, whenMade: true);
                var final = calendar.Times(definition.Key, whenMade: false);
                Assert.That(made.Start, Is.GreaterThan(now), $"{today}: {definition.Key} is made in the future");
                Assert.That(made.End, Is.GreaterThan(made.Start), $"{today}: {definition.Key}");
                Assert.That(final.End, Is.GreaterThan(final.Start), $"{today}: {definition.Key}");
            }

            Assert.That(calendar.Times(DemoEventKey.Past, whenMade: false).End, Is.LessThan(DemoCalendar.InPrague(today, 0)), $"{today}: the past event is over");
        }
    }

    [Test]
    public void Every_child_is_of_an_age_its_event_admits()
    {
        var validator = new DateOfBirthValidator(new FakeTimeProvider());
        foreach (var today in EveryDay())
        {
            var calendar = new DemoCalendar(today);
            foreach (var row in DemoData.Applications)
            {
                var definition = DemoData.Event(row.Event);
                var dateOfBirth = calendar.DateOfBirth(DemoData.Child(row.Child)).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var start = calendar.Times(row.Event, whenMade: true).Start;

                var result = validator.ValidateAgeRange(dateOfBirth, definition.MinAge, definition.MaxAge, start);

                Assert.That(result.IsValid, Is.True, $"{today}: {row.Key}: {string.Join(" ", result.Errors)}");
            }
        }
    }

    [Test]
    public void Birth_numbers_are_valid_and_their_own_and_carry_the_date_of_birth()
    {
        var validator = new BirthNumberValidator();
        foreach (var summerYear in Enumerable.Range(2026, 6))
        {
            var calendar = new DemoCalendar(new DateOnly(summerYear, 3, 15));
            var numbers = new HashSet<string>();
            foreach (var child in DemoData.Children)
            {
                var dateOfBirth = calendar.DateOfBirth(child);
                var number = DemoBirthNumbers.For(dateOfBirth, child.Gender == Gender.Female, child.Serial);

                Assert.That(validator.ValidateBirthNumber(number).IsValid, Is.True, $"{summerYear}: {child.Key}");
                Assert.That(validator.ExtractDateOfBirth(number), Is.EqualTo(dateOfBirth.ToDateTime(TimeOnly.MinValue)), $"{summerYear}: {child.Key}");
                Assert.That(number, Is.EqualTo(DemoBirthNumbers.For(dateOfBirth, child.Gender == Gender.Female, child.Serial)), "the same at every seed");
                Assert.That(numbers.Add(number), Is.True, $"{summerYear}: {child.Key} has a number of its own");
            }
        }
    }

    [Test]
    public void Birth_number_of_a_girl_has_the_month_raised_by_50()
    {
        Assert.That(DemoBirthNumbers.For(new DateOnly(2016, 3, 14), female: true, serial: 0), Does.StartWith("165314/"));
        Assert.That(DemoBirthNumbers.For(new DateOnly(2016, 3, 14), female: false, serial: 0), Does.StartWith("160314/"));
    }

    [Test]
    public void Data_references_hold_together()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DemoData.Events.Select(e => e.Key), Is.Unique);
            Assert.That(DemoData.Families.Select(f => f.Local), Is.Unique);
            Assert.That(DemoData.Children.Select(c => c.Key), Is.Unique);
            Assert.That(DemoData.Children.Select(c => c.Serial), Is.Unique);
            Assert.That(DemoData.Applications.Select(a => a.Key), Is.Unique);
            Assert.That(DemoData.Children.Select(c => c.Family).Distinct(), Is.SubsetOf(DemoData.Families.Select(f => f.Local)));
            Assert.That(DemoData.Applications.Select(a => a.Child).Distinct(), Is.SubsetOf(DemoData.Children.Select(c => c.Key)));
            Assert.That(DemoData.Applications.Where(a => a.Event != DemoEventKey.Summer).Select(a => a.Document), Has.All.EqualTo(DemoDocument.None),
                "only the summer camp asks for a document");
        });
    }

    [Test]
    public void Trip_is_full_with_two_waiting()
    {
        var trip = DemoData.Event(DemoEventKey.Trip);
        var rows = DemoData.Applications.Where(a => a.Event == DemoEventKey.Trip).ToList();
        var holdingBeforeCancel = rows.TakeWhile(a => a.State is not (DemoState.Waitlisted or DemoState.Offered)).ToList();

        Assert.That(holdingBeforeCancel, Has.Count.EqualTo(trip.Capacity), "the applications sent first take every place");
        Assert.That(rows.Skip(trip.Capacity).Select(a => a.State), Is.All.AnyOf(DemoState.Waitlisted, DemoState.Offered), "the later ones wait");
        Assert.That(rows.Count(a => a.State == DemoState.Cancelled), Is.EqualTo(1), "one cancellation frees the place that is offered");
        Assert.That(rows.Count(a => a.State == DemoState.Offered), Is.EqualTo(1));
    }

    [Test]
    public void No_text_names_the_second_organization_of_the_former_seed()
    {
        var texts = DemoData.Events.SelectMany(e => new[] { e.Name, e.Description, e.Location, e.Terms })
            .Concat(DemoData.Applications.SelectMany(a => new[] { a.Note, a.Health, a.Message, a.DocumentComment, a.Tent, a.Pickup }))
            .Where(t => t is not null)
            .ToList();

        // The former e2e seed had a second organizer, the „Orlíci“; a demo has one organization.
        Assert.That(texts, Has.None.Matches("(?i)orl[ií]"));
    }

    // The public demo prints the organization's IČO and account on invoices and in the QR payment: values that pass their checksums
    // may belong to a real subject. Nothing in Tabormat checks the checksums, so the seed still passes.
    [Test]
    public void Ico_and_bank_account_fail_their_checksums()
    {
        var prefix = DemoData.Ico[..7];
        var account = DemoData.BankAccount.Split('/')[0];

        Assert.Multiple(() =>
        {
            // Known valid vectors keep the helpers honest: the IČO of a public office and a made-up account whose weighted sum is 11.
            Assert.That(IsValidIco("00006947"), Is.True, "a valid IČO passes the helper");
            Assert.That(IsValidAccount("0000000019"), Is.True, "a valid account passes the helper");
            Assert.That(DemoData.Ico, Does.Match(@"^\d{8}$"));
            Assert.That(Enumerable.Range(0, 10).Count(d => IsValidIco(prefix + d)), Is.EqualTo(1), "the check of the IČO accepts one last digit");
            Assert.That(IsValidIco(DemoData.Ico), Is.False, "IČO");
            Assert.That(account, Does.Match(@"^\d{2,10}$"), "an account without a prefix");
            Assert.That(Enumerable.Range(0, 10).Count(d => IsValidAccount(account[..^1] + d)), Is.EqualTo(1), "the check of the account accepts one last digit");
            Assert.That(IsValidAccount(account), Is.False, "account");
        });
    }

    [Test]
    public void Billing_details_and_phones_pass_the_checks_of_the_seed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BillingDetailsValidator.Validate(DemoData.Ico, null, "CZ", false), Is.Null);
            Assert.That(CzechIbanCalculator.TryComputeIban(DemoData.BankAccount, out var iban), Is.True);
            Assert.That(iban, Is.EqualTo(DemoData.BankAccountIban), "the IBAN the profile computes from the account");
            Assert.That(Mod97(DemoData.BankAccountIban), Is.EqualTo(1), "ISO 13616 check of the IBAN");

            var phones = DemoData.Families.SelectMany(f => new[] { f.Phone, f.Second?.Phone }).Append(DemoData.ContactPhone).OfType<string>();
            foreach (var phone in phones)
            {
                // Czech numbers starting with 0 are never assigned to a subscriber.
                Assert.That(phone, Does.StartWith("+420 0"), phone);
                Assert.That(ContactRules.CheckPhone(phone), Is.EqualTo(PhoneNumberProblem.None), phone);
            }
        });
    }

    // IČO: the weights 8 to 2 over the first seven digits, the eighth is (11 − sum mod 11) mod 10.
    private static bool IsValidIco(string ico)
    {
        var sum = Enumerable.Range(0, 7).Sum(i => (ico[i] - '0') * (8 - i));
        return (11 - (sum % 11)) % 10 == ico[7] - '0';
    }

    // The number of a Czech account (without the prefix): the weights 6, 3, 7, 9, 10, 5, 8, 4, 2, 1 of its ten digits sum to a multiple of 11.
    private static bool IsValidAccount(string number)
    {
        int[] weights = [6, 3, 7, 9, 10, 5, 8, 4, 2, 1];
        var digits = number.PadLeft(10, '0');
        return Enumerable.Range(0, 10).Sum(i => (digits[i] - '0') * weights[i]) % 11 == 0;
    }

    private static int Mod97(string iban)
    {
        var rearranged = iban[4..] + iban[..4];
        var digits = string.Concat(rearranged.Select(c => char.IsLetter(c) ? (c - 'A' + 10).ToString() : c.ToString()));
        return (int)(BigInteger.Parse(digits) % 97);
    }

    [Test]
    public void Minimal_pdf_is_a_pdf_document()
    {
        var pdf = DemoSeeder.MinimalPdf("Test");

        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.That(document.NumberOfPages, Is.EqualTo(1));
        Assert.That(document.GetPage(1).Text, Does.Contain("Test"));
    }
}
