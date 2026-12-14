using System.Text;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Tabormat.Api.Startup;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Tests.Api;

/// <summary>
/// The command <c>restore</c> of the image (<see cref="RestoreCommand"/>) up to the restorer: its arguments, the input from a file or the standard input
/// (spooled to the data folder and deleted), and a refusal that reaches no database. The restore itself against PostgreSQL in <c>BackupRestoreTests</c>.
/// </summary>
[TestFixture]
public class RestoreCommandTests
{
    private string _dataPath = null!;
    private StringWriter _output = null!;
    private StringWriter _error = null!;

    [SetUp]
    public void SetUp()
    {
        _dataPath = Directory.CreateTempSubdirectory("tabormat-restore-").FullName;
        _output = new StringWriter();
        _error = new StringWriter();
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(_dataPath, recursive: true);
        _output.Dispose();
        _error.Dispose();
    }

    private Task<int> RunAsync(Stream? input = null, params string[] args) =>
        RestoreCommand.RunAsync(args, new RestoreCommandHost(input ?? Stream.Null, _output, _error)
        {
            EnvironmentName = "Production",
            Configure = configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Instance:DataPath"] = _dataPath,
                ["FileStorage:BasePath"] = Path.Combine(_dataPath, "uploads"),
                // Never reached: a refusal comes before the database.
                ["ConnectionStrings:tabormatdb"] = new NpgsqlConnectionStringBuilder { Host = "db.invalid", Database = "tabormat" }.ConnectionString,
            }),
        }, CancellationToken.None);

    [TestCase]
    [TestCase("--force")]
    [TestCase("a.zip", "b.zip")]
    [TestCase("a.zip", "--yes")]
    public async Task WrongArguments_AreRefusedWithTheUsage(params string[] args)
    {
        var exit = await RunAsync(null, args);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Refused));
            Assert.That(_error.ToString(), Does.Contain("Použití: dotnet Tabormat.Api.dll restore"));
        });
    }

    [Test]
    public async Task Help_PrintsTheUsage()
    {
        var exit = await RunAsync(null, "--help");

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored));
            Assert.That(_output.ToString(), Does.Contain("--force"));
        });
    }

    [Test]
    public async Task AFileThatIsNoBackup_IsRefused()
    {
        var path = Path.Combine(_dataPath, "fotka.jpg");
        await File.WriteAllTextAsync(path, "nejde o zalohu");

        var exit = await RunAsync(null, path, "--force");

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Refused));
            Assert.That(_error.ToString(), Does.Contain("není záloha Tabormatu").And.Contain("Nic se nezměnilo"));
        });
    }

    [Test]
    public async Task TheStandardInput_IsSpooledToTheDataFolder_AndDeletedAfterwards()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("nejde o zalohu"));

        var exit = await RunAsync(input, "-");

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Refused));
            Assert.That(_error.ToString(), Does.Contain("není záloha Tabormatu"));
            Assert.That(Directory.EnumerateFiles(Path.Combine(_dataPath, BackupPaths.FolderName)), Is.Empty, "the spooled input is deleted");
        });
    }
}
