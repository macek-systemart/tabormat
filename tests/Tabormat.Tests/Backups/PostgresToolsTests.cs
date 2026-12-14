using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Backups;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The commands of <c>pg_dump</c> and <c>pg_restore</c> (<see cref="PostgresToolCommands"/>) and what they print (<see cref="PostgresToolOutput"/>): the
/// password only in <c>PGPASSWORD</c> of the child, the TLS mode of Npgsql as libpq writes it, and the log without the lines of the server that quote data.
/// The integration tests run the same commands against a real PostgreSQL 17 (<c>BackupRestoreTests</c>).
/// </summary>
[TestFixture]
public class PostgresToolsTests
{
    private static string Connection(SslMode sslMode = SslMode.Prefer, int timeout = 15, string? password = BackupSandbox.DatabasePassword) =>
        new NpgsqlConnectionStringBuilder
        {
            Host = "db.example",
            Port = 6543,
            Database = "tabormat",
            Username = "tabor",
            Password = password,
            SslMode = sslMode,
            Timeout = timeout,
        }.ConnectionString;

    [Test]
    public void Dump_PassesTheConnectionAsArguments_AndThePasswordOnlyInTheEnvironment()
    {
        var command = PostgresToolCommands.Dump("pg_dump", Connection(), "/data/backups/x.dump");

        Assert.Multiple(() =>
        {
            Assert.That(command.Arguments, Is.EqualTo(new[]
            {
                "--format=custom", "--file=/data/backups/x.dump", "--host=db.example", "--port=6543", "--username=tabor", "--dbname=tabormat", "--no-password",
            }));
            Assert.That(command.Arguments.Any(a => a.Contains(BackupSandbox.DatabasePassword)), Is.False, "the password is never an argument");
            Assert.That(command.Environment["PGPASSWORD"], Is.EqualTo(BackupSandbox.DatabasePassword));
            Assert.That(command.Environment["PGCONNECT_TIMEOUT"], Is.EqualTo("15"));
        });
    }

    [Test]
    public void Restore_IsOneTransaction_ThatStopsAtTheFirstError_WithoutTheOwnersOfTheSource_AndTheFileLast()
    {
        var command = PostgresToolCommands.Restore("pg_restore", Connection(), "/tmp/x.dump");

        Assert.Multiple(() =>
        {
            Assert.That(command.Arguments.Take(4), Is.EqualTo(new[] { "--no-owner", "--no-privileges", "--exit-on-error", "--single-transaction" }));
            Assert.That(command.Arguments, Does.Contain("--dbname=tabormat"));
            Assert.That(command.Arguments[^1], Is.EqualTo("/tmp/x.dump"));
            Assert.That(command.Arguments.Any(a => a.Contains(BackupSandbox.DatabasePassword)), Is.False);
        });
    }

    [Test]
    public void ListMigrations_ReadsOnlyTheFile()
    {
        var command = PostgresToolCommands.ListMigrations("pg_restore", "/tmp/x.dump");

        Assert.Multiple(() =>
        {
            Assert.That(command.Arguments, Is.EqualTo(new[] { "--data-only", "--table=__EFMigrationsHistory", "--file=-", "/tmp/x.dump" }));
            Assert.That(command.Environment, Is.Empty);
        });
    }

    [TestCase(SslMode.Disable, "disable")]
    [TestCase(SslMode.Allow, "allow")]
    [TestCase(SslMode.Prefer, "prefer")]
    [TestCase(SslMode.Require, "require")]
    [TestCase(SslMode.VerifyCA, "verify-ca")]
    [TestCase(SslMode.VerifyFull, "verify-full")]
    public void TheTlsModeOfNpgsql_IsTheSslModeOfLibpq(SslMode mode, string expected)
    {
        Assert.That(PostgresToolCommands.Dump("pg_dump", Connection(mode), "x").Environment["PGSSLMODE"], Is.EqualTo(expected));
    }

    // libpq waits at least 2 s; 0 means no limit in both.
    [TestCase(0, "0")]
    [TestCase(1, "2")]
    [TestCase(30, "30")]
    public void TheTimeoutOfTheConnection_IsPgConnectTimeout(int timeout, string expected)
    {
        Assert.That(PostgresToolCommands.Dump("pg_dump", Connection(timeout: timeout), "x").Environment["PGCONNECT_TIMEOUT"], Is.EqualTo(expected));
    }

    [Test]
    public void WithoutAPassword_ThereIsNoPgPassword_AndTheChildDoesNotInheritOne()
    {
        var command = PostgresToolCommands.Dump("pg_dump", Connection(password: null), "x");
        var start = ProcessPostgresClientTools.StartInfo(command);

        Assert.Multiple(() =>
        {
            Assert.That(command.Environment.ContainsKey("PGPASSWORD"), Is.False);
            Assert.That(start.Environment.ContainsKey("PGPASSWORD"), Is.False);
            Assert.That(start.ArgumentList, Is.EqualTo(command.Arguments), "one argument each, no command line");
            Assert.That(start.UseShellExecute, Is.False);
        });
    }

    [Test]
    public void AConnectionWithoutAHostOrADatabase_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => PostgresToolCommands.Dump("pg_dump", "Username=x", "x"));
    }

    [Test]
    public void TheLog_GetsNoLineOfTheServerThatQuotesData()
    {
        const string output =
            "pg_restore: error: COPY failed for table \"ChildInfos\": ERROR:  invalid input syntax for type date: \"2015-13-40\"\n" +
            "CONTEXT:  COPY ChildInfos, line 1, column BirthNumber: \"150101/1234\"\n" +
            "\tcontinued: \"Jan Novák\"\n" +
            "pg_restore: error: could not execute query: ERROR:  duplicate key value violates unique constraint \"IX_Users_Email\"\n" +
            "DETAIL:  Key (\"Email\")=(rodic@example.cz) already exists.\n" +
            "pg_restore: warning: errors ignored on restore: 2\n";

        // The lines of the server go, the first line of the tool ends at its first quote, and every line of the tool after the message of the server keeps
        // only the tool and its level: what failed stays readable, no value does.
        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo(
            "pg_restore: error: COPY failed for table …\n" +
            "pg_restore: error: …\n" +
            "pg_restore: warning: …"));
    }

    // A server with a localized lc_messages (a Czech instance) names the severity in its language ("CHYBA:", not "ERROR:"), and a client with a Czech locale
    // translates the labels of libpq ("KONTEXT:", "DOPORUČENÍ:"): the values quoted after the severity and the lines of the server go nowhere all the same.
    [Test]
    public void TheLog_GetsNoDataOfALocalizedServer()
    {
        const string output =
            "pg_restore: chyba: COPY selhal pro tabulku \"ChildInfos\": CHYBA:  neplatná vstupní syntaxe pro typ date: \"2015-13-40\"\n" +
            "KONTEXT:  COPY ChildInfos, řádek 1, sloupec BirthNumber: \"150101/1234\"\n" +
            "pg_restore: chyba: nelze provést dotaz: CHYBA:  duplicitní hodnota klíče porušuje omezení unikátnosti \"IX_Users_Email\"\n" +
            "DETAIL:  Klíč (\"Email\")=(rodic@example.cz) již existuje.\n" +
            "DOPORUČENÍ:  Zkontrolujte řádek Jan Novák.\n" +
            "詳細:  キー (\"Email\")=(druhy@example.cz)\n" +
            "pg_restore: varování: chyby ignorované při obnově: 2\n";

        // The Czech severity of the server starts the shortened lines as the English one does; a level of the tool that is not one of the English words the
        // tool prints in the C locale is not kept either.
        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo(
            "pg_restore: chyba: COPY selhal pro tabulku …\n" +
            "pg_restore: …\n" +
            "pg_restore: …"));
    }

    // A message of the server whose severity is not written the way libpq writes it (two spaces after the colon) gives no place where the data start: the
    // line ends at its first quote all the same.
    [Test]
    public void ALineWithoutTheSeverityOfLibpq_EndsAtItsFirstQuote()
    {
        const string output = "pg_dump: error: query failed: FEHLER: Wert \"tajne-heslo\" ist zu lang\n";

        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo("pg_dump: error: query failed: FEHLER: Wert …"));
    }

    // The server does not escape a quote inside a value it quotes: pairing the quotes would take the inner one for the end and log the rest. A line ends at its
    // first quote instead, before the severity of the server or after it.
    [TestCase("pg_restore: error: COPY failed for table \"ChildInfos\": ERROR:  invalid input syntax for type date: \"Jan\" Novák 150101/1234\"\n",
        "pg_restore: error: COPY failed for table …")]
    [TestCase("pg_dump: error: query failed: ERROR:  value too long for type character varying(20): \"Jan\" Novák 150101/1234\"\n",
        "pg_dump: error: query failed: ERROR:  value too long for type character varying(20): …")]
    [TestCase("pg_dump: error: query failed: ERROR:  invalid input syntax for type uuid: 'Jan' Novák 150101/1234'\n",
        "pg_dump: error: query failed: ERROR:  invalid input syntax for type uuid: …")]
    public void AQuoteInsideAValue_LeaksNothingAfterIt(string output, string expected)
    {
        var logged = PostgresToolOutput.ForLog(output);

        Assert.Multiple(() =>
        {
            Assert.That(logged, Is.EqualTo(expected));
            Assert.That(logged, Does.Not.Contain("150101/1234").And.Not.Contain("Novák"));
        });
    }

    // A value with a line break is printed over several lines; a line of it that looks like a line of the tool (or of any program) comes after the severity of
    // the server, so it keeps no more than the name of the tool and a level the tool itself prints.
    [TestCase("x\npg_dump: tajne 150101/1234\"\n", "pg_dump: …")]
    [TestCase("x\npg_dump: tajne: 150101/1234\"\n", "pg_dump: …")]
    [TestCase("x\npg_dump: 150101/1234: zbytek\"\n", "pg_dump: …")]
    [TestCase("x\npg_dump: error: tajne 150101/1234\"\n", "pg_dump: error: …")]
    [TestCase("x\npg_dump: detail: tajne 150101/1234\"\n", "pg_dump: detail: …")]
    [TestCase("x\nchild: tajne 150101/1234\"\n", null)]
    public void ALineBreakInsideAValue_MakesNoLineOfTheToolThatLeaks(string valueTail, string? forgedLine)
    {
        var output = "pg_dump: error: query failed: ERROR:  invalid input syntax for type date: \"" + valueTail;

        var logged = PostgresToolOutput.ForLog(output);

        Assert.Multiple(() =>
        {
            var expected = "pg_dump: error: query failed: ERROR:  invalid input syntax for type date: …" + (forgedLine is null ? "" : "\n" + forgedLine);
            Assert.That(logged, Is.EqualTo(expected));
            Assert.That(logged, Does.Not.Contain("150101/1234").And.Not.Contain("tajne"));
        });
    }

    // A server with lc_messages in Czech: its severity ("CHYBA:  ") starts the shortened lines all the same, and a line of the value that copies a real line of
    // the tool keeps only its level.
    [Test]
    public void ALocalizedSeverity_ShortensTheLinesAfterIt()
    {
        const string output =
            "pg_dump: error: query failed: CHYBA:  hodnota je příliš dlouhá pro typ character varying(20): \"abc\n" +
            "pg_dump: warning: 150101/1234\"\n" +
            "pg_dump: detail: Command was: COPY public.\"ChildInfos\" TO stdout;\n";

        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo(
            "pg_dump: error: query failed: CHYBA:  hodnota je příliš dlouhá pro typ character varying(20): …\n" +
            "pg_dump: warning: …\n" +
            "pg_dump: detail: …"));
    }

    // A localized server quotes with its own marks (»…« in German, „…“ in Czech translations of other programs): they end a line as " and ' do.
    [TestCase("pg_restore: error: could not execute query: FEHLER:  ungültige Eingabesyntax für Typ date: »150101/1234«\n",
        "pg_restore: error: could not execute query: FEHLER:  ungültige Eingabesyntax für Typ date: …")]
    [TestCase("pg_restore: error: could not execute query: CHYBA:  neplatná hodnota „150101/1234“\n",
        "pg_restore: error: could not execute query: CHYBA:  neplatná hodnota …")]
    public void ATypographicQuote_EndsTheLineToo(string output, string expected)
    {
        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo(expected));
    }

    // Only pg_dump and pg_restore write the lines that stay: a line of another program, or of a value, that merely looks like "name: text" goes.
    [Test]
    public void OnlyTheLinesOfPgDumpAndPgRestore_Stay()
    {
        const string output = "sh: 1: tajne 150101/1234\npsql: error: Jan Novák\npg_dump: error: aborting because of server version mismatch\n";

        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo("pg_dump: error: aborting because of server version mismatch"));
    }

    // Backups__PgDumpPath and Backups__PgRestorePath may name a binary of another name (pg_dump17): the tool prints the name it was started by (argv[0]
    // without the directory; Windows drops ".exe"), so the lines of that name stay too, shortened like those of pg_dump.
    [TestCase("/usr/local/bin/pg_dump17", "pg_dump17")]
    [TestCase("/opt/pg/bin/pg_dump-17.2", "pg_dump-17.2")]
    [TestCase("/opt/pg/bin/pg_restore17.exe", "pg_restore17")]
    [TestCase("pg_dump17", "pg_dump17")]
    public void AToolOfAnotherName_KeepsItsLines(string toolPath, string printed)
    {
        var output = $"{printed}: error: connection to server at \"db\" (172.18.0.2), port 5432 failed: Connection refused\n" +
                     "\tIs the server running on that host and accepting TCP/IP connections?\n";

        Assert.Multiple(() =>
        {
            Assert.That(PostgresToolOutput.ForLog(output, toolPath), Is.EqualTo($"{printed}: error: connection to server at …"));
            Assert.That(PostgresToolOutput.ForLog(output), Is.Empty, "without the path only pg_dump and pg_restore stay");
            Assert.That(new PostgresToolException(toolPath, 1, output).Message, Does.EndWith($"{printed}: error: connection to server at …"));
        });
    }

    // The lines of a tool of another name after the severity of the server keep only the name and the level, like those of pg_dump.
    [Test]
    public void AToolOfAnotherName_IsShortenedAfterTheServerLikePgDump()
    {
        const string output =
            "pg_dump17: error: query failed: ERROR:  value too long for type character varying(20): \"abc\n" +
            "pg_dump17: warning: 150101/1234\"\n" +
            "pg_dump17: Jan Novák\n";

        Assert.That(PostgresToolOutput.ForLog(output, "/usr/local/bin/pg_dump17"), Is.EqualTo(
            "pg_dump17: error: query failed: ERROR:  value too long for type character varying(20): …\n" +
            "pg_dump17: warning: …\n" +
            "pg_dump17: …"));
    }

    // Only a plain file name joins the tools: an empty one (": " would keep every line with a colon), one with a space, a colon or another odd character, an
    // overlong one, and one without a lowercase letter (the labels of the server and libpq, DETAIL, HINT, CONTEXT, are upper case) are ignored.
    [TestCase("", ": tajne 150101/1234")]
    [TestCase("   ", "   : tajne 150101/1234")]
    [TestCase("/usr/bin/", ": tajne 150101/1234")]
    [TestCase("/opt/pg dump", "pg dump: tajne 150101/1234")]
    [TestCase("/opt/a:b", "a:b: tajne 150101/1234")]
    [TestCase("/opt/-pg", "-pg: tajne 150101/1234")]
    [TestCase("/opt/DETAIL", "DETAIL:  Key (Email)=(rodic@example.cz) already exists.")]
    [TestCase("/opt/pg_dump\u00e9", "pg_dump\u00e9: tajne 150101/1234")]
    public void AnOddToolName_IsIgnored(string toolPath, string line)
    {
        Assert.That(PostgresToolOutput.ForLog(line + "\n", toolPath), Is.Empty);
    }

    [Test]
    public void AnOverlongToolName_IsIgnored()
    {
        var name = "pg_dump" + new string('x', 60);

        Assert.That(PostgresToolOutput.ForLog($"{name}: error: tajne\n", "/opt/" + name), Is.Empty);
    }

    // A failed connection stays readable up to the first quote (the name of the host is quoted), the indented hint of libpq goes.
    [Test]
    public void AFailedConnection_StaysReadableUpToTheFirstQuote()
    {
        const string output =
            "pg_dump: error: connection to server at \"db\" (172.18.0.2), port 5432 failed: Connection refused\n" +
            "\tIs the server running on that host and accepting TCP/IP connections?\n";

        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo("pg_dump: error: connection to server at …"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \n\t\n")]
    public void NoOutput_LogsNothing(string? output)
    {
        Assert.That(PostgresToolOutput.ForLog(output), Is.Empty);
    }

    // libpq translates its labels by the locale of the client: the child runs in the C locale, so what it prints reads the same on every instance.
    [Test]
    public void TheChild_RunsInTheCLocale()
    {
        var start = ProcessPostgresClientTools.StartInfo(PostgresToolCommands.Dump("pg_dump", Connection(), "x"));

        Assert.Multiple(() =>
        {
            Assert.That(start.Environment["LC_ALL"], Is.EqualTo("C"));
            Assert.That(start.Environment["LC_MESSAGES"], Is.EqualTo("C"));
            Assert.That(start.Environment["LANG"], Is.EqualTo("C"));
        });
    }

    [Test]
    public void TheLog_GetsAtMost2kB()
    {
        var logged = PostgresToolOutput.ForLog(string.Concat(Enumerable.Repeat("pg_dump: warning: something\n", 500)));

        Assert.That(logged, Has.Length.LessThanOrEqualTo(PostgresToolOutput.MaxLoggedLength + 1));
    }

    [Test]
    public void TheVersionMismatchOfTheTool_StaysInTheLog()
    {
        const string output = "pg_dump: error: aborting because of server version mismatch\npg_dump: detail: server version: 18.1; pg_dump version: 17.7\n";

        Assert.That(PostgresToolOutput.ForLog(output), Is.EqualTo(output.TrimEnd()));
    }

    [Test]
    public void TheMigrationsOfADump_AreTheRowsOfItsCopyBlock()
    {
        const string output =
            "--\n-- PostgreSQL database dump\n--\nSET statement_timeout = 0;\n\n" +
            "COPY public.\"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") FROM stdin;\n" +
            "20261211180525_Initial\t10.0.4\n20261220100000_InstanceAudit\t10.0.4\n\\.\n\n";

        Assert.That(PostgresToolOutput.ParseMigrations(output), Is.EqualTo(new[] { "20261211180525_Initial", "20261220100000_InstanceAudit" }));
    }

    [TestCase("pg_dump (PostgreSQL) 17.7 (Debian 17.7-3.pgdg13+1)", 17)]
    [TestCase("pg_dump (PostgreSQL) 18.1", 18)]
    [TestCase("something else", null)]
    public void TheMajorVersion_OfATool(string output, int? expected)
    {
        Assert.That(PostgresToolOutput.MajorVersion(output), Is.EqualTo(expected));
    }

    [Test]
    public void AServerNewerThanPgDump_IsRefusedWithTheReason()
    {
        var failure = Assert.Throws<PostgresVersionException>(() =>
            PostgresCompatibility.EnsureDumpable(new PostgresServerVersion("18.1", 18), "pg_dump (PostgreSQL) 17.7"));

        Assert.That(failure.Message, Does.Contain("PostgreSQL 18").And.Contain("pg_dump 17"));
        Assert.DoesNotThrow(() => PostgresCompatibility.EnsureDumpable(new PostgresServerVersion("16.4", 16), "pg_dump (PostgreSQL) 17.7"));
    }

    // The real process: a script in place of pg_dump that records its arguments and whether it got the password, or fails with data in its output.
    [Test]
    [UnsupportedOSPlatform("windows")]
    public async Task TheProcess_GetsThePasswordInItsEnvironment_AndAFailureLogsOnlyTheFilteredOutput()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "the stand-in of pg_dump is a shell script");
        var folder = Directory.CreateTempSubdirectory("tabormat-pgtool-").FullName;
        try
        {
            var record = Path.Combine(folder, "record.txt");
            var tool = Script(folder, "pg_dump",
                $"printf '%s\\n' \"$@\" > '{record}'\nprintf 'PASSWORD=%s\\n' \"$PGPASSWORD\" >> '{record}'\nprintf 'PGDMP' > \"${{2#--file=}}\"\n");
            var failing = Script(folder, "pg_restore",
                "echo 'pg_restore: error: COPY failed for table \"ChildInfos\": ERROR:  bad' >&2\n" +
                "echo 'CONTEXT:  COPY ChildInfos, line 1, column BirthNumber: \"150101/1234\"' >&2\nexit 3\n");
            var logger = new RecordingLogger<ProcessPostgresClientTools>();
            var tools = new ProcessPostgresClientTools(Options.Create(new BackupSettings { PgDumpPath = tool, PgRestorePath = failing }), logger);

            await tools.DumpAsync(Connection(), Path.Combine(folder, "out.dump"), CancellationToken.None);
            var recorded = await File.ReadAllLinesAsync(record);
            var failure = (await Assert.ThrowsAsync<PostgresToolException>(() => tools.RestoreAsync(Connection(), Path.Combine(folder, "out.dump"), CancellationToken.None)))!;

            Assert.Multiple(() =>
            {
                Assert.That(recorded[..^1].Any(line => line.Contains(BackupSandbox.DatabasePassword)), Is.False, "not an argument");
                Assert.That(recorded[^1], Is.EqualTo($"PASSWORD={BackupSandbox.DatabasePassword}"), "but in the environment");
                Assert.That(File.ReadAllText(Path.Combine(folder, "out.dump")), Is.EqualTo("PGDMP"));
                Assert.That(failure.ExitCode, Is.EqualTo(3));
                Assert.That(failure.Message, Does.Not.Contain("150101/1234"));
                Assert.That(failure.FullOutput, Does.Contain("150101/1234"), "the whole output is kept for the console of the restore");
                Assert.That(logger.Entries.Select(e => e.Message), Has.None.Contain("150101/1234"));
                Assert.That(logger.At(LogLevel.Error).Single().Message, Does.Contain("exit code 3"));
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // A configured tool of another name: its own lines reach the log of the failure (they were dropped, the log said only the exit code).
    [Test]
    [UnsupportedOSPlatform("windows")]
    public async Task AFailureOfAToolOfAnotherName_LogsItsLines()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "the stand-in of pg_restore is a shell script");
        var folder = Directory.CreateTempSubdirectory("tabormat-pgtool-").FullName;
        try
        {
            var failing = Script(folder, "pg_restore17", "echo 'pg_restore17: error: could not open input file: Permission denied' >&2\nexit 1\n");
            var logger = new RecordingLogger<ProcessPostgresClientTools>();
            var tools = new ProcessPostgresClientTools(Options.Create(new BackupSettings { PgRestorePath = failing }), logger);

            var failure = (await Assert.ThrowsAsync<PostgresToolException>(() => tools.ListMigrationsAsync(Path.Combine(folder, "x.dump"), CancellationToken.None)))!;

            Assert.Multiple(() =>
            {
                Assert.That(logger.At(LogLevel.Error).Single().Message, Does.Contain("pg_restore17: error: could not open input file: Permission denied"));
                Assert.That(failure.Message, Does.Contain("pg_restore17: error: could not open input file: Permission denied"));
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task AToolThatIsMissing_FailsWithoutAnExitCode()
    {
        var tools = new ProcessPostgresClientTools(
            Options.Create(new BackupSettings { PgDumpPath = Path.Combine(Path.GetTempPath(), $"no-pg-dump-{Guid.NewGuid():N}") }),
            new RecordingLogger<ProcessPostgresClientTools>());

        var failure = (await Assert.ThrowsAsync<PostgresToolException>(() => tools.DumpVersionAsync(CancellationToken.None)))!;

        Assert.That(failure.ExitCode, Is.Null);
    }

    [UnsupportedOSPlatform("windows")]
    private static string Script(string folder, string name, string body)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
