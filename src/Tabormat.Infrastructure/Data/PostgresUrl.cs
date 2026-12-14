using Npgsql;

namespace Tabormat.Infrastructure.Data;

/// <summary>
/// A PostgreSQL URL (<c>postgresql://user:password@host:port/database?sslmode=require</c>, also <c>postgres://</c>), the form hosting platforms give
/// in <c>DATABASE_URL</c>, as an Npgsql connection string. The user name, the password and the database are percent-decoded; the connection string is
/// built by <see cref="NpgsqlConnectionStringBuilder"/>, which quotes what needs quoting. Without a port the port is 5432; without <c>sslmode</c> the
/// Npgsql default stays (Prefer: TLS when the server offers it, without checking the certificate, so both a platform database with a certificate of
/// its own and one without TLS on a private network work). Only one host name or IPv4 address; several hosts, IPv6 literals, a Unix socket and
/// parameters other than <see cref="SupportedParameters"/> are refused, so nothing the URL asks for is silently dropped.
/// <para>
/// The URL carries the password, so no message names any part of it: <see cref="FormatException.Message"/> says only what is wrong.
/// </para>
/// </summary>
public static class PostgresUrl
{
    public const int DefaultPort = 5432;

    /// <summary>The query parameters that are understood (libpq names).</summary>
    public static readonly IReadOnlyList<string> SupportedParameters = ["sslmode", "channel_binding", "connect_timeout", "application_name"];

    /// <exception cref="FormatException">The text is not a URL this converter takes; the message (Czech) names no part of it.</exception>
    public static string ToConnectionString(string url)
    {
        var text = url.Trim();
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        var scheme = schemeEnd < 0 ? string.Empty : text[..schemeEnd];
        if (!scheme.Equals("postgresql", StringComparison.OrdinalIgnoreCase) && !scheme.Equals("postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException("nezačíná postgresql:// ani postgres://");
        }

        var rest = text[(schemeEnd + 3)..];
        if (rest.Contains('#'))
        {
            throw new FormatException("obsahuje znak #, který v uživateli nebo heslu musí být zapsaný jako %23");
        }

        var authorityEnd = rest.IndexOfAny(['/', '?']);
        var authority = authorityEnd < 0 ? rest : rest[..authorityEnd];
        var afterAuthority = authorityEnd < 0 ? string.Empty : rest[authorityEnd..];

        var builder = new NpgsqlConnectionStringBuilder();
        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            var userInfo = authority[..at];
            var colon = userInfo.IndexOf(':');
            var user = Decode(colon < 0 ? userInfo : userInfo[..colon]);
            var password = colon < 0 ? null : Decode(userInfo[(colon + 1)..]);
            if (user.Length > 0)
            {
                builder.Username = user;
            }

            if (!string.IsNullOrEmpty(password))
            {
                builder.Password = password;
            }
        }

        var (host, port) = HostAndPort(authority[(at + 1)..]);
        builder.Host = host;
        builder.Port = port;

        var queryStart = afterAuthority.IndexOf('?');
        var path = queryStart < 0 ? afterAuthority : afterAuthority[..queryStart];
        var database = path.Length > 0 ? Decode(path[1..]) : string.Empty;
        if (database.Length > 0)
        {
            builder.Database = database;
        }

        if (queryStart >= 0)
        {
            ApplyParameters(builder, afterAuthority[(queryStart + 1)..]);
        }

        return builder.ConnectionString;
    }

    private static (string Host, int Port) HostAndPort(string hostPort)
    {
        if (hostPort.StartsWith('['))
        {
            throw new FormatException("adresa IPv6 není podporovaná, zadejte jméno serveru nebo použijte ConnectionStrings__tabormatdb");
        }

        if (hostPort.Contains(','))
        {
            throw new FormatException("více serverů není podporováno, použijte ConnectionStrings__tabormatdb");
        }

        var colon = hostPort.IndexOf(':');
        var host = colon < 0 ? hostPort : hostPort[..colon];
        if (host.Length == 0)
        {
            throw new FormatException("chybí jméno serveru");
        }

        if (colon < 0)
        {
            return (host, DefaultPort);
        }

        var portText = hostPort[(colon + 1)..];
        if (portText.Length == 0)
        {
            return (host, DefaultPort);
        }

        if (!portText.All(char.IsAsciiDigit) || !int.TryParse(portText, out var port) || port is < 1 or > 65535)
        {
            throw new FormatException("port není číslo od 1 do 65535");
        }

        return (host, port);
    }

    private static void ApplyParameters(NpgsqlConnectionStringBuilder builder, string query)
    {
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var name = Decode(equals < 0 ? pair : pair[..equals]);
            var value = equals < 0 ? string.Empty : Decode(pair[(equals + 1)..]);
            switch (name)
            {
                case "sslmode":
                    builder.SslMode = value switch
                    {
                        "disable" => SslMode.Disable,
                        "allow" => SslMode.Allow,
                        "prefer" => SslMode.Prefer,
                        "require" => SslMode.Require,
                        "verify-ca" => SslMode.VerifyCA,
                        "verify-full" => SslMode.VerifyFull,
                        _ => throw new FormatException("parametr sslmode musí být disable, allow, prefer, require, verify-ca nebo verify-full")
                    };
                    break;
                case "channel_binding":
                    builder.ChannelBinding = value switch
                    {
                        "disable" => ChannelBinding.Disable,
                        "prefer" => ChannelBinding.Prefer,
                        "require" => ChannelBinding.Require,
                        _ => throw new FormatException("parametr channel_binding musí být disable, prefer nebo require")
                    };
                    break;
                case "connect_timeout":
                    if (!value.All(char.IsAsciiDigit) || !int.TryParse(value, out var seconds) || seconds is < 1 or > 1024)
                    {
                        throw new FormatException("parametr connect_timeout musí být počet sekund od 1 do 1024");
                    }

                    builder.Timeout = seconds;
                    break;
                case "application_name":
                    builder.ApplicationName = value;
                    break;
                default:
                    throw new FormatException(
                        $"obsahuje nepodporovaný parametr (podporované jsou {string.Join(", ", SupportedParameters)}), " +
                        "ostatní nastavení zadejte v ConnectionStrings__tabormatdb");
            }
        }
    }

    // An invalid escape (a lone %) stays as it is.
    private static string Decode(string text) => Uri.UnescapeDataString(text);
}
