using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    // The schema of Initial that the model cannot express, apart from the part the generator writes, so that the migration can be generated again without
    // losing it (Model_HasNoChangesMissingFromMigrations does not see it; InitialMigrationTests holds it on PostgreSQL).
    public partial class Initial
    {
        /// <summary>The name of the unique index of the e-mail of an account regardless of case and surrounding spaces (D-044); <c>UserRepository</c> recognizes it.</summary>
        public const string UserEmailNormalizedIndex = "IX_Users_EmailNormalized";

        private static void CreateSchemaTheModelCannotExpress(MigrationBuilder migrationBuilder)
        {
            // D-044: one account per address however it is written. The index on "Email" (the model) keeps the exact spelling unique, this one any spelling;
            // EF Core maps no index on an expression.
            migrationBuilder.Sql($"""CREATE UNIQUE INDEX "{UserEmailNormalizedIndex}" ON "Users" (lower(btrim("Email")));""");
        }
    }
}
