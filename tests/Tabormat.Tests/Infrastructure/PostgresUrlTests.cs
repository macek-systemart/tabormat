using Npgsql;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// <c>DATABASE_URL</c> of a hosting platform as an Npgsql connection string (<see cref="PostgresUrl"/>): the parts land where Npgsql reads them, a
/// password with the characters that matter in a connection string or a URL comes through unchanged, and a URL it does not take fails with a message
/// that names no part of it.
/// </summary>
[TestFixture]
public class PostgresUrlTests
{
    private static NpgsqlConnectionStringBuilder Parse(string url) => new(PostgresUrl.ToConnectionString(url));

    // The URLs are put together from their parts: a URL with a password written out in the source trips the secret scanners of the export
    // (tools/leak-check.sh), even when the password is made up.
    private static string Url(string userInfo, string hostAndPath, string scheme = "postgresql") => $"{scheme}://{userInfo}@{hostAndPath}";

    [TestCase("postgresql", "", "")]
    [TestCase("postgres", "", "")]
    [TestCase("POSTGRESQL", "", "")]
    [TestCase("postgresql", "  ", "\n")]
    public void BothSchemes_TheirPartsGoToTheConnectionString(string scheme, string before, string after)
    {
        var builder = Parse(before + Url("tabormat:heslo", "postgres.railway.internal:5432/railway", scheme) + after);

        Assert.Multiple(() =>
        {
            Assert.That(builder.Host, Is.EqualTo("postgres.railway.internal"));
            Assert.That(builder.Port, Is.EqualTo(5432));
            Assert.That(builder.Username, Is.EqualTo("tabormat"));
            Assert.That(builder.Password, Is.EqualTo("heslo"));
            Assert.That(builder.Database, Is.EqualTo("railway"));
            Assert.That(builder.SslMode, Is.EqualTo(SslMode.Prefer), "no sslmode keeps the Npgsql default");
        });
    }

    // The form of Render (fromDatabase connectionString): https://render.com/docs/blueprint-spec
    [Test]
    public void RenderForm_WithAnotherPort_IsRead()
    {
        var builder = Parse(Url("tabormat_user:AbC123", "dpg-abc123-a:6543/tabormat_db"));

        Assert.Multiple(() =>
        {
            Assert.That(builder.Host, Is.EqualTo("dpg-abc123-a"));
            Assert.That(builder.Port, Is.EqualTo(6543));
            Assert.That(builder.Username, Is.EqualTo("tabormat_user"));
            Assert.That(builder.Database, Is.EqualTo("tabormat_db"));
        });
    }

    [TestCase("db.example.test/tabormat")]
    [TestCase("db.example.test:/tabormat")]
    public void NoPort_IsTheDefaultPort(string hostAndPath) =>
        Assert.That(Parse(Url("u:p", hostAndPath)).Port, Is.EqualTo(PostgresUrl.DefaultPort));

    // A password a platform generates or a person chooses: every character that separates the parts of a connection string or of a URL.
    [Test]
    public void PasswordWithSpecialCharacters_PercentEncoded_ComesThroughUnchanged()
    {
        const string password = "p@ss:w/o?r#d;Host=evil;'\"% x&=+é";
        var url = Url($"{Uri.EscapeDataString("user;Name")}:{Uri.EscapeDataString(password)}", $"db.example.test:5432/{Uri.EscapeDataString("tábor db")}");

        var builder = Parse(url);

        Assert.Multiple(() =>
        {
            Assert.That(builder.Password, Is.EqualTo(password));
            Assert.That(builder.Username, Is.EqualTo("user;Name"));
            Assert.That(builder.Database, Is.EqualTo("tábor db"));
            Assert.That(builder.Host, Is.EqualTo("db.example.test"), "a ; in the password must not add a key of its own");
        });
    }

    [Test]
    public void UnencodedAtInThePassword_TheLastAtSeparatesTheHost()
    {
        var builder = Parse(Url("user:p@ss", "db.example.test/tabormat"));

        Assert.Multiple(() =>
        {
            Assert.That(builder.Password, Is.EqualTo("p@ss"));
            Assert.That(builder.Host, Is.EqualTo("db.example.test"));
        });
    }

    [Test]
    public void NoUserInfoAndNoDatabase_LeaveNpgsqlDefaults()
    {
        var builder = Parse("postgresql://db.example.test");

        Assert.Multiple(() =>
        {
            Assert.That(builder.Host, Is.EqualTo("db.example.test"));
            Assert.That(builder.Username, Is.Null);
            Assert.That(builder.Password, Is.Null);
            Assert.That(builder.Database, Is.Null);
        });
    }

    [TestCase("disable", SslMode.Disable)]
    [TestCase("allow", SslMode.Allow)]
    [TestCase("prefer", SslMode.Prefer)]
    [TestCase("require", SslMode.Require)]
    [TestCase("verify-ca", SslMode.VerifyCA)]
    [TestCase("verify-full", SslMode.VerifyFull)]
    public void SslMode_IsMapped(string value, SslMode expected) =>
        Assert.That(Parse(Url("u:p", $"db.example.test/tabormat?sslmode={value}")).SslMode, Is.EqualTo(expected));

    [Test]
    public void OtherSupportedParameters_AreMapped()
    {
        var builder = Parse(Url("u:p", "db.example.test/tabormat?sslmode=require&channel_binding=require&connect_timeout=7&application_name=Tabormat%20box"));

        Assert.Multiple(() =>
        {
            Assert.That(builder.SslMode, Is.EqualTo(SslMode.Require));
            Assert.That(builder.ChannelBinding, Is.EqualTo(ChannelBinding.Require));
            Assert.That(builder.Timeout, Is.EqualTo(7));
            Assert.That(builder.ApplicationName, Is.EqualTo("Tabormat box"));
        });
    }

    [TestCase("mysql", "u:s3cretPW", "db.example.test/tabormat")]
    [TestCase("", "", "db.example.test:5432/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", ":5432/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test:port/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test:70000/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test:0/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", "[::1]:5432/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", "db1.example.test:5432,db2.example.test:5432/tabormat")]
    [TestCase("postgresql", "u:s3cret#PW", "db.example.test/tabormat")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test/tabormat?sslmode=s3cretPW")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test/tabormat?channel_binding=always")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test/tabormat?connect_timeout=-1")]
    [TestCase("postgresql", "u:s3cretPW", "db.example.test/tabormat?password=s3cretPW")]
    public void UnusableUrl_FailsWithAMessageThatNamesNoPartOfIt(string scheme, string userInfo, string hostAndPath)
    {
        // An empty scheme: only the host and the path, no URL at all.
        var url = scheme.Length == 0 ? hostAndPath : Url(userInfo, hostAndPath, scheme);

        var failure = Assert.Throws<FormatException>(() => PostgresUrl.ToConnectionString(url));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Is.Not.Empty);
            foreach (var part in new[] { "s3cret", "PW", "db.example.test", "db1", "tabormat?", "/tabormat", "mysql", "::1", "always", "70000", "port/" })
            {
                Assert.That(failure.Message, Does.Not.Contain(part), $"the message names '{part}' from the URL");
            }
        });
    }
}
