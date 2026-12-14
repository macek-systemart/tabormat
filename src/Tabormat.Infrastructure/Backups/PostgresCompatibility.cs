namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// <c>pg_dump</c> dumps only a server of its own major version or an older one: the image has client 17, so a managed PostgreSQL 18 or newer cannot be
/// backed up by it. Checked before a dump, with a message that says so instead of the error of the tool.
/// </summary>
public static class PostgresCompatibility
{
    /// <exception cref="PostgresVersionException">The server is newer than <c>pg_dump</c>.</exception>
    public static void EnsureDumpable(PostgresServerVersion server, string pgDumpVersion)
    {
        var client = PostgresToolOutput.MajorVersion(pgDumpVersion);
        if (client is not null && server.Major > client)
        {
            throw new PostgresVersionException(
                $"Server PostgreSQL {server.Major} je novější než pg_dump {client} v aplikaci a pg_dump novější server nezazálohuje. " +
                $"Tabormat podporuje PostgreSQL {client}; zálohujte databázi nástroji verze {server.Major} mimo aplikaci, nebo použijte PostgreSQL {client}.");
        }
    }
}

/// <summary>The server of PostgreSQL is newer than the tools of the backups.</summary>
public sealed class PostgresVersionException(string message) : Exception(message);
