using System.Text.Json;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The profile of the machine (<c>tools/hw-profile.mjs</c>): the one place that decides how many integration shards, Playwright workers and NUnit
/// threads the gate uses. The tool is run for real over a faked measurement (<c>HW_PROFILE_FAKE</c>), so the numbers do not depend on the machine
/// that runs the tests; the manual overrides of the caller are cleared before each run.
/// </summary>
[TestFixture]
public class HwProfileTests
{
    private sealed record Profile(Dictionary<string, string> Values, Dictionary<string, string> Source, string Summary);

    /// <summary>Faked measurement: memory in GB; no <c>dockerCpus</c> means that Docker is not available.</summary>
    private static Profile Run(string fake, Dictionary<string, string>? overrides = null)
    {
        var environment = new Dictionary<string, string> { ["HW_PROFILE_FAKE"] = fake };
        foreach (var (name, value) in overrides ?? [])
        {
            environment[name] = value;
        }
        using var json = JsonDocument.Parse(ShellTools.RunNode("tools/hw-profile.mjs", ["--json"], environment));
        var root = json.RootElement;
        Dictionary<string, string> Strings(string name) => root.GetProperty(name).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        return new Profile(Strings("values"), Strings("source"), root.GetProperty("summary").GetString()!);
    }

    [Test]
    public void TheWorkstation_GetsTheCapsAndNoLongerTimeouts()
    {
        var profile = Run("""{"cpus":22,"mem":64,"dockerCpus":16,"dockerMem":31}""");

        Assert.Multiple(() =>
        {
            Assert.That(profile.Values["IT_SHARDS"], Is.EqualTo("6"), "min(Docker CPUs 16, Docker memory 31 GB / 1.5 = 20, cap 6)");
            Assert.That(profile.Values["E2E_WORKERS"], Is.EqualTo("6"), "min(16, 31 - 4 = 27, cap 6)");
            Assert.That(profile.Values["NUNIT_WORKERS"], Is.EqualTo("11"), "half of the 22 host threads, unit and bUnit run together");
            Assert.That(profile.Values["TABORMAT_TIMEOUT_FACTOR"], Is.EqualTo("1"));
            Assert.That(profile.Values["TABORMAT_BIG_HOST"], Is.EqualTo("1"));
            Assert.That(profile.Summary, Is.EqualTo("stroj: 22 jader, Docker 16 CPU / 31 GB → IT_SHARDS=6 E2E_WORKERS=6 NUNIT_WORKERS=11 timeout×1"));
        });
    }

    [Test]
    public void TheFourCoreServer_GetsFewerWorkersAndLongerTimeouts()
    {
        var profile = Run("""{"cpus":4,"mem":16,"dockerCpus":4,"dockerMem":16}""");

        Assert.Multiple(() =>
        {
            Assert.That(profile.Values["IT_SHARDS"], Is.EqualTo("4"));
            Assert.That(profile.Values["E2E_WORKERS"], Is.EqualTo("4"));
            Assert.That(profile.Values["NUNIT_WORKERS"], Is.EqualTo("2"));
            Assert.That(profile.Values["TABORMAT_TIMEOUT_FACTOR"], Is.EqualTo("1.5"), "four cores or fewer");
            Assert.That(profile.Values["TABORMAT_BIG_HOST"], Is.EqualTo("0"));
        });
    }

    [TestCase("""{"cpus":22,"mem":64,"dockerCpus":4,"dockerMem":6}""", "4", "2", TestName = "DockerSmallerThanTheHost_LimitsTheShardsAndTheWorkers_ByTheVm")]
    [TestCase("""{"cpus":22,"mem":64,"dockerCpus":8,"dockerMem":3}""", "2", "2", TestName = "DockerWithLittleMemory_KeepsTwoWorkersAndAtLeastOneShard")]
    [TestCase("""{"cpus":1,"mem":2,"dockerCpus":1,"dockerMem":1}""", "1", "2", TestName = "TheSmallestMachine_StillRunsOneShardAndTwoWorkers")]
    public void TheLimitsOfDocker_NotTheHost_DecideShardsAndWorkers(string fake, string shards, string workers)
    {
        var profile = Run(fake);

        Assert.Multiple(() =>
        {
            Assert.That(profile.Values["IT_SHARDS"], Is.EqualTo(shards));
            Assert.That(profile.Values["E2E_WORKERS"], Is.EqualTo(workers));
            Assert.That(int.Parse(profile.Values["NUNIT_WORKERS"]), Is.GreaterThanOrEqualTo(1));
        });
    }

    [Test]
    public void WithoutDocker_TheHostDecides()
    {
        var profile = Run("""{"cpus":8,"mem":32}""");

        Assert.Multiple(() =>
        {
            Assert.That(profile.Values["IT_SHARDS"], Is.EqualTo("6"));
            Assert.That(profile.Values["E2E_WORKERS"], Is.EqualTo("6"));
            Assert.That(profile.Values["TABORMAT_BIG_HOST"], Is.EqualTo("0"), "eight threads are not a big host");
            Assert.That(profile.Summary, Does.Contain("Docker nedostupný"));
        });
    }

    [Test]
    public void OnLinux_TheFreeMemoryOfTheHostLimitsDocker_WhichSharesItsKernel()
    {
        var profile = Run("""{"platform":"linux","cpus":4,"mem":16,"freeMem":3,"dockerCpus":4,"dockerMem":16}""");

        Assert.That(profile.Values["IT_SHARDS"], Is.EqualTo("2"), "3 GB free / 1.5 GB per shard");
    }

    [TestCase("""{"cpus":8,"load":9.5}""", "1.5", TestName = "LoadAboveTheCores_LengthensTheTimeouts")]
    [TestCase("""{"cpus":8,"load":3}""", "1", TestName = "LoadBelowTheCores_KeepsTheTimeouts")]
    [TestCase("""{"cpus":8}""", "1", TestName = "WithoutLoadAverage_AsOnWindows_TheTimeoutsAreKept")]
    public void TheTimeoutFactor_FollowsTheLoad(string fake, string factor)
    {
        Assert.That(Run(fake).Values["TABORMAT_TIMEOUT_FACTOR"], Is.EqualTo(factor));
    }

    [Test]
    public void WhatIsAlreadyInTheEnvironment_IsNotOverwritten()
    {
        var profile = Run("""{"cpus":4,"mem":16,"dockerCpus":4,"dockerMem":16}""", new() { ["IT_SHARDS"] = "2", ["TABORMAT_TIMEOUT_FACTOR"] = "3" });

        Assert.Multiple(() =>
        {
            Assert.That(profile.Values["IT_SHARDS"], Is.EqualTo("2"));
            Assert.That(profile.Values["TABORMAT_TIMEOUT_FACTOR"], Is.EqualTo("3"));
            Assert.That(profile.Source["IT_SHARDS"], Is.EqualTo("env"));
            Assert.That(profile.Source["E2E_WORKERS"], Is.EqualTo("computed"), "the others are still computed");
            Assert.That(profile.Summary, Does.Contain("IT_SHARDS=2").And.Contain("timeout×3"));
        });
    }

    [Test]
    public void TheDefaultOutput_IsExportLinesForEval()
    {
        var output = ShellTools.RunNode("tools/hw-profile.mjs", [], new Dictionary<string, string> { ["HW_PROFILE_FAKE"] = """{"cpus":4,"mem":16,"dockerCpus":4,"dockerMem":16}""" });
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        Assert.Multiple(() =>
        {
            Assert.That(lines, Is.All.Match(@"^export [A-Z0-9_]+=\S.*$"), "only `export NAME=value` lines");
            Assert.That(lines, Does.Contain("export IT_SHARDS=4").And.Contain("export TABORMAT_TIMEOUT_FACTOR=1.5").And.Contain("export TABORMAT_BIG_HOST=0"));
            Assert.That(lines.Single(l => l.StartsWith("export TABORMAT_HW_SUMMARY=")), Does.StartWith("export TABORMAT_HW_SUMMARY='stroj: 4 jader"), "the summary is quoted for the shell");
        });
    }

    [Test]
    public void TheRealMeasurement_ProducesAUsableProfile()
    {
        using var json = JsonDocument.Parse(ShellTools.RunNode("tools/hw-profile.mjs", ["--json"]));
        var values = json.RootElement.GetProperty("values");

        Assert.Multiple(() =>
        {
            Assert.That(json.RootElement.GetProperty("host").GetProperty("cpus").GetInt32(), Is.GreaterThan(0));
            Assert.That(int.Parse(values.GetProperty("IT_SHARDS").GetString()!), Is.InRange(1, 6));
            Assert.That(int.Parse(values.GetProperty("E2E_WORKERS").GetString()!), Is.InRange(2, 6));
            Assert.That(int.Parse(values.GetProperty("NUNIT_WORKERS").GetString()!), Is.GreaterThanOrEqualTo(1));
        });
    }
}
