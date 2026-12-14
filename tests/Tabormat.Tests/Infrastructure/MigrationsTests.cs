using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Tests.Infrastructure;

// Schéma začíná jedinou migrací Initial (sloučený řetězec, fáze 5); že projde nad prázdným PostgreSQL a drží pravidla, která
// model nevyjádří, ověřují integrační InitialMigrationTests. Tady bez databáze: migrace smí v Up mazat nebo přejmenovávat tabulky
// a sloupce jen tehdy, když je níže zapsaná s rozhodnutím, které to povolilo (DECISIONS: zálohou DB, od 1.0 jen v hlavní verzi).
[TestFixture]
public class MigrationsTests
{
    private static readonly HashSet<string> ApprovedDestructiveMigrations = new(StringComparer.Ordinal)
    {
        // Tabormat ships no legal wording (decision of 2026-12-14): the provider names the default template of the privacy policy printed go with it.
        "20261214085544_DropLegalTextDetails",
    };

    private static IEnumerable<TestCaseData> AllMigrations() =>
        new[] { typeof(TabormatDbContext).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => typeof(Migration).IsAssignableFrom(type) && !type.IsAbstract)
            .Select(type => (Type: type, Attribute: type.GetCustomAttribute<MigrationAttribute>()))
            .Where(migration => migration.Attribute is not null)
            .Select(migration => new TestCaseData(migration.Type).SetArgDisplayNames(migration.Attribute!.Id));

    [TestCaseSource(nameof(AllMigrations))]
    public void Up_EveryMigration_IsAdditiveOrApprovedDestructive(Type migrationType)
    {
        var id = migrationType.GetCustomAttribute<MigrationAttribute>()!.Id;
        var migration = (Migration)Activator.CreateInstance(migrationType)!;

        var destructive = migration.UpOperations
            .Where(operation => operation is DropColumnOperation or DropTableOperation
                or RenameColumnOperation or RenameTableOperation)
            .Select(operation => operation.GetType().Name)
            .ToList();

        if (ApprovedDestructiveMigrations.Contains(id))
        {
            Assert.That(destructive, Is.Not.Empty, "výjimka jen pro migraci, která opravdu maže nebo přejmenovává");
            return;
        }
        Assert.That(destructive, Is.Empty, $"{id}: rušící migrace jen s D-nnn zapsaným v ApprovedDestructiveMigrations (D-060)");
    }

    // Každá změna mapování (sloupec, délka, index, FK, cascade, konverze) musí mít migraci, jinak se do databáze
    // nedostane. Model staví provider PostgreSQL jako v produkci, k databázi se nepřipojuje.
    [TestCaseSource(nameof(DbContexts))]
    public void Model_HasNoChangesMissingFromMigrations(Func<DbContext> createContext)
    {
        using var context = createContext();

        Assert.That(context.Database.HasPendingModelChanges(), Is.False,
            $"model {context.GetType().Name} se liší od posledního snapshotu: dotnet ef migrations add <Název>");
    }

    private static IEnumerable<TestCaseData> DbContexts()
    {
        yield return Case(() => new TabormatDbContext(Npgsql<TabormatDbContext>()), nameof(TabormatDbContext));

        static TestCaseData Case(Func<DbContext> create, string name) => new TestCaseData(create).SetArgDisplayNames(name);
        static DbContextOptions<T> Npgsql<T>() where T : DbContext =>
            new DbContextOptionsBuilder<T>().UseNpgsql("Host=localhost;Database=model-only").Options;
    }
}
