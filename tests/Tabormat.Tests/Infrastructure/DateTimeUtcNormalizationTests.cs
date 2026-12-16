using System.Reflection;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// PostgreSQL <c>timestamp with time zone</c> přijímá jen UTC: hodnoty bez zóny (datum z date pickeru) se při
/// uložení berou jako UTC, lokální se převedou na stejný okamžik.
/// </summary>
[TestFixture]
public class DateTimeUtcNormalizationTests
{
    private static readonly DateTime Unspecified = new(2015, 6, 15, 0, 0, 0, DateTimeKind.Unspecified);
    private TabormatDbContext _context = null!;

    [SetUp]
    public void Setup() =>
        _context = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [TearDown]
    public void TearDown() => _context.Dispose();

    private static User NewUser(DateTime createdAt) => new()
    {
        Id = Guid.NewGuid(),
        Email = "rodic@example.com",
        PasswordHash = "hash",
        Role = UserRole.Parent,
        CreatedAt = createdAt,
        UpdatedAt = createdAt
    };

    private static IEnumerable<PropertyInfo> DateTimeProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && (p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?)));

    private static IEnumerable<TestCaseData> EntitiesWithDateTimes()
    {
        using var context = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseInMemoryDatabase("model-only").Options);
        return context.Model.GetEntityTypes()
            .Where(e => !e.IsOwned() && DateTimeProperties(e.ClrType).Any())
            .Select(e => new TestCaseData(e.ClrType).SetArgDisplayNames(e.ClrType.Name))
            .ToList();
    }

    // Normalizace je obecná (reflexe přes všechny DateTime a DateTime? vlastnosti), takže platí pro každou entitu.
    [TestCaseSource(nameof(EntitiesWithDateTimes))]
    public void AddedEntity_EveryUnspecifiedDateTime_BecomesUtcWithTheSameClockTime(Type entityType)
    {
        var entity = Activator.CreateInstance(entityType)!;
        var properties = DateTimeProperties(entityType).ToList();
        foreach (var property in properties)
        {
            property.SetValue(entity, Unspecified);
        }
        _context.Add(entity);

        _context.NormalizeDateTimesToUtc();

        Assert.Multiple(() =>
        {
            foreach (var property in properties)
            {
                var value = (DateTime?)property.GetValue(entity);
                Assert.That(value, Is.EqualTo(Unspecified), property.Name);
                Assert.That(value!.Value.Kind, Is.EqualTo(DateTimeKind.Utc), property.Name);
            }
        });
    }

    // Regrese: Local hodnota (System.Text.Json z data s offsetem, DateTime.Now) se jen přeznačila na UTC a uložil se
    // jiný okamžik (10:30 SELČ jako 10:30 UTC) — na každém stroji s jinou zónou než UTC (lokální vývoj přes Aspire).
    // Převádí se na stejný okamžik jako v UtcDateTimeModelBinder.ToUtc. Kind=Local znamená zónu hostitele, kterou proces
    // nemůže podvrhnout; rozlišuje tedy jen na hostu mimo UTC — závazná gate běží lokálně (Europe/Prague, v červenci
    // +2 h), CI na ubuntu (UTC) je jen pojistka a tam se chyba ani projevit nemůže.
    [Test]
    public void NormalizeDateTimesToUtc_LocalKind_IsConvertedToTheSameInstant()
    {
        var localDate = new DateTime(2026, 7, 1, 10, 30, 0, DateTimeKind.Local);
        var user = NewUser(localDate);
        _context.Users.Add(user);

        _context.NormalizeDateTimesToUtc();

        Assert.That(user.CreatedAt.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(user.CreatedAt, Is.EqualTo(localDate.ToUniversalTime()));
    }

    [Test]
    public void NormalizeDateTimesToUtc_UtcAndNullValues_StayAsTheyAre()
    {
        var utc = new DateTime(2026, 1, 15, 10, 30, 0, DateTimeKind.Utc);
        var application = new Tabormat.Domain.Entities.Application { Id = Guid.NewGuid(), SubmittedAt = null, CreatedAt = utc, UpdatedAt = utc };
        _context.Applications.Add(application);

        _context.NormalizeDateTimesToUtc();

        Assert.That((application.SubmittedAt, application.CreatedAt), Is.EqualTo(((DateTime?)null, utc)));
        Assert.That(application.CreatedAt.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public async Task ModifiedEntity_IsNormalizedOnSave()
    {
        var user = NewUser(DateTime.UtcNow);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        user.UpdatedAt = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);

        await _context.SaveChangesAsync();

        Assert.That(user.UpdatedAt.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    // Jen přidané a změněné entity: načtené (Unchanged) se nemění, aby je change tracker nevyhodnotil jako upravené.
    [Test]
    public void UnchangedEntity_IsLeftAsItIs()
    {
        var user = NewUser(Unspecified);
        _context.Users.Attach(user);

        _context.NormalizeDateTimesToUtc();

        Assert.That(user.CreatedAt.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        Assert.That(_context.Entry(user).State, Is.EqualTo(EntityState.Unchanged));
    }

    // Původní hlášená chyba: datum narození z date pickeru (Unspecified) shodilo uložení; oba overridy SaveChanges.
    [TestCase(true)]
    [TestCase(false)]
    public async Task SaveChanges_ChildDateOfBirthFromDatePicker_IsSavedAsUtcDate(bool async)
    {
        var child = new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = Guid.NewGuid(),
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = Unspecified,
            CreatedAt = Unspecified,
            UpdatedAt = Unspecified
        };
        _context.ChildInfos.Add(child);

        if (async)
        {
            await _context.SaveChangesAsync();
        }
        else
        {
            _context.SaveChanges();
        }

        Assert.That(child.DateOfBirth, Is.EqualTo(new DateTime(2015, 6, 15, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(new[] { child.DateOfBirth!.Value.Kind, child.CreatedAt.Kind, child.UpdatedAt.Kind }, Is.All.EqualTo(DateTimeKind.Utc));
    }
}
