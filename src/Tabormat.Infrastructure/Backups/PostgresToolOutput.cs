using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// What the tools of PostgreSQL print. Their error output can carry the data of the children: a failed <c>COPY</c> names the row and the value
/// (<c>CONTEXT:  COPY … column …: "hodnota"</c>), a broken constraint the key (<c>DETAIL:  Key (…)=(…)</c>) and an invalid value is quoted in the
/// message of the server itself, unescaped and over several lines when it has a line break. The server writes its severity in the language of its
/// <c>lc_messages</c> (<c>CHYBA:</c> on a Czech one), which the client cannot set, so what may leak never depends on a word of a language: a word only
/// keeps a level the tools print in the C locale they run in. The log gets only <see cref="ForLog"/>; the whole output goes nowhere but the console of the
/// restore that an administrator runs by hand.
/// </summary>
public static partial class PostgresToolOutput
{
    /// <summary>The most characters of the error output that go to the log.</summary>
    public const int MaxLoggedLength = 2048;

    // The tools whose lines stay, each line as "<name>: " (the name as the tool prints it, from argv[0]).
    private static readonly string[] ToolPrefixes = ["pg_dump: ", "pg_restore: "];

    // The levels the tools print after their name in the C locale (src/common/logging.c of PostgreSQL 17); anything else in that place is not kept.
    private static readonly string[] Levels = ["error", "warning", "detail", "hint"];

    // A quote of any kind ends a line: ASCII, and the marks a localized server quotes with („…“, »…«, «…», ‚…‘, 「…」).
    private static readonly SearchValues<char> Quotes = SearchValues.Create("\"'„“”‚‘’«»‹›「」『』");

    /// <summary>
    /// The error output for the log, at most <see cref="MaxLoggedLength"/> characters: only the lines that start with <c>pg_dump: </c> or
    /// <c>pg_restore: </c> (the lines of the server, <c>DETAIL:</c>, <c>CONTEXT:</c> in any language, the indented lines that continue them and the lines of
    /// any other program are dropped), each of them ending at its first quote (<c>"</c>, <c>'</c> or a typographic one) with <c>…</c>, because the server
    /// quotes values and does not escape a quote inside them. After the first line with the severity of the server (<c>: ERROR:  </c>, <c>: CHYBA:  </c>:
    /// a word and two spaces, as libpq writes it) every further line of the tool is only <c>&lt;tool&gt;: &lt;level&gt;: …</c>, or <c>&lt;tool&gt;: …</c>
    /// when no level of the tool follows its name: a value of the server with a line break can make a line that looks like a line of the tool.
    /// <paramref name="toolPath"/> is the path the tool was started by (<c>Backups__PgDumpPath</c>, <c>Backups__PgRestorePath</c>): a binary of another name
    /// (<c>pg_dump17</c>) prints that name, so its lines stay too, under the same rules. Only a plain file name counts (<see cref="ToolNames"/>).
    /// </summary>
    public static string ForLog(string? errorOutput, string? toolPath = null)
    {
        if (string.IsNullOrWhiteSpace(errorOutput))
        {
            return string.Empty;
        }

        string[] prefixes = [.. ToolPrefixes, .. ToolNames(toolPath).Select(name => name + ": ").Except(ToolPrefixes)];
        var kept = new StringBuilder();
        var afterServer = false;
        foreach (var raw in errorOutput.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (Array.Find(prefixes, prefix => line.StartsWith(prefix, StringComparison.Ordinal)) is { } tool)
            {
                if (kept.Length > 0)
                {
                    kept.Append('\n');
                }

                kept.Append(afterServer ? LevelOnly(line, tool) : UpToQuote(line));
            }

            // The severity is looked for in the whole line: the first quote often comes before it ("COPY failed for table "ChildInfos": ERROR:  …").
            afterServer |= ServerSeverity().IsMatch(line);
        }

        return kept.Length <= MaxLoggedLength ? kept.ToString() : kept.ToString(0, MaxLoggedLength) + "…";
    }

    /// <summary>
    /// The names a tool started by <paramref name="toolPath"/> prints before its lines: the file name (Linux keeps it whole, <c>pg_dump-17.2</c>) and the file
    /// name without its extension (Windows drops <c>.exe</c>). Only a plain name counts: ASCII letters, digits, <c>.</c>, <c>_</c>, <c>+</c> and <c>-</c>, starting
    /// with a letter or a digit, at most 64 characters and with a lowercase letter. An empty name would keep every line with ": ", and the labels of the
    /// server and libpq that start a line (<c>DETAIL</c>, <c>HINT</c>, <c>CONTEXT</c>) are upper case. The names are compared as text, never as a pattern.
    /// </summary>
    private static IEnumerable<string> ToolNames(string? toolPath)
    {
        if (string.IsNullOrWhiteSpace(toolPath))
        {
            return [];
        }

        return new[] { Path.GetFileName(toolPath), Path.GetFileNameWithoutExtension(toolPath) }
            .Where(name => PlainToolName().IsMatch(name))
            .Distinct(StringComparer.Ordinal);
    }

    private static string UpToQuote(string line)
    {
        var quote = line.AsSpan().IndexOfAny(Quotes);
        return quote < 0 ? line : line[..quote] + "…";
    }

    private static string LevelOnly(string line, string tool)
    {
        var level = Array.Find(Levels, level => line.StartsWith(tool + level + ":", StringComparison.Ordinal));
        return level is null ? tool + "…" : $"{tool}{level}: …";
    }

    /// <summary>The migration ids in the <c>COPY</c> block <c>pg_restore --data-only --table=__EFMigrationsHistory --file=-</c> printed, in their order.</summary>
    public static IReadOnlyList<string> ParseMigrations(string output)
    {
        var ids = new List<string>();
        var inCopy = false;
        foreach (var line in output.ReplaceLineEndings("\n").Split('\n'))
        {
            if (!inCopy)
            {
                inCopy = line.StartsWith("COPY ", StringComparison.Ordinal) && line.Contains(PostgresToolCommands.MigrationsHistoryTable, StringComparison.Ordinal);
                continue;
            }

            if (line == "\\.")
            {
                break;
            }

            var id = line.Split('\t')[0];
            if (id.Length > 0)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>The major version in the output of <c>--version</c> (<c>pg_dump (PostgreSQL) 17.7 …</c>); null when there is none.</summary>
    public static int? MajorVersion(string versionOutput)
    {
        var match = ToolVersion().Match(versionOutput);
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    // The severity of the message of the server inside a line of the tool: ": ", a word, ":" and two spaces (libpq prints "%s:  " for the severity in any language).
    [GeneratedRegex(@":\s+[^\s:""']+: {2}")]
    private static partial Regex ServerSeverity();

    [GeneratedRegex(@"\(PostgreSQL\)\s+(\d+)")]
    private static partial Regex ToolVersion();

    // A plain file name of a tool (ToolNames): ASCII only, a letter or a digit first, at most 64 characters, a lowercase letter somewhere.
    [GeneratedRegex(@"^(?=[^a-z]*[a-z])[A-Za-z0-9][A-Za-z0-9._+-]{0,63}\z")]
    private static partial Regex PlainToolName();
}
