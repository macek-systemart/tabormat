using System.Diagnostics;
using System.Text;
using Tabormat.Tests.TestDoubles;
using static Tabormat.Tests.TestDoubles.ShellTools;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The CPU lock of the gate (D-148, <c>tools/cpu-lock.sh</c>): shared holders (unit, integration tests, build) run together, the exclusive
/// one (Playwright) runs alone, waits for the shared ones and is not starved by new shared requests. Each test runs the real script over its
/// own lock file in a temporary folder. A negative check ("it did not start yet") can only pass for a wrong reason when the machine is slow,
/// never fail for one. Where <c>flock</c> does not work on a descriptor (Git Bash on Windows finds the MSYS2 <c>flock</c>, which fails there),
/// the script runs the command without a lock, which the tests check instead; whether it works is decided by the script itself
/// (<c>cpu-lock.sh --probe</c>), so the tests and the script cannot disagree.
/// </summary>
[TestFixture]
[NonParallelizable] // runs the real tools/cpu-lock.sh in bash processes with sleeps and time limits: needs an idle CPU
public class CpuLockTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);

    private string _dir = "";
    private readonly List<Process> _started = [];
    private readonly Dictionary<Process, StringBuilder> _errors = [];

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("tabormat-cpu-lock-").FullName;

    [TearDown]
    public void TearDown()
    {
        foreach (var process in _started)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            process.Dispose();
        }
        _started.Clear();
        _errors.Clear();
        Directory.Delete(_dir, recursive: true);
    }

    private static string Script => Posix(RepositoryFiles.Find("tools/cpu-lock.sh"));

    private string BashDir => Posix(_dir);

    /// <summary>
    /// The start info of the script under test. The gate runs the tests with <c>TABORMAT_CPU_LOCK=off</c> and, under the lock, with
    /// <c>TABORMAT_CPU_LOCKED</c> set; neither may leak into the script, which would then run the command without a lock.
    /// </summary>
    private ProcessStartInfo Info(IEnumerable<string> arguments, string? lockOff = null, string? maxWait = null)
    {
        var info = new ProcessStartInfo(Bash)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment["TABORMAT_CPU_LOCK_FILE"] = Path.Combine(BashDir, "lock");
        info.Environment.Remove("TABORMAT_CPU_LOCKED");
        info.Environment.Remove("TABORMAT_CPU_LOCK");
        info.Environment.Remove("TABORMAT_CPU_LOCK_MAX_WAIT");
        if (lockOff is not null)
        {
            info.Environment["TABORMAT_CPU_LOCK"] = lockOff;
        }
        if (maxWait is not null)
        {
            info.Environment["TABORMAT_CPU_LOCK_MAX_WAIT"] = maxWait;
        }
        return info;
    }

    private Process Start(string mode, string label, string command, string? lockOff = null, string? maxWait = null, string? path = null)
    {
        var info = Info([Script, mode, label, "--", Bash, "-c", command], lockOff, maxWait);
        if (path is not null)
        {
            info.Environment["PATH"] = path + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        }
        var process = Process.Start(info)!;
        _started.Add(process);
        var errors = new StringBuilder();
        _errors[process] = errors;
        // Pipes must be drained or a chatty child blocks on a full buffer.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, e) =>
        {
            lock (errors)
            {
                errors.AppendLine(e.Data);
            }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private string Messages(Process process)
    {
        var errors = _errors[process];
        lock (errors)
        {
            return errors.ToString();
        }
    }

    private static void WaitFor(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(until), $"timed out waiting for: {what}");
            Thread.Sleep(50);
        }
    }

    private static void Exits(Process process, string what)
    {
        Assert.That(process.WaitForExit(Limit), Is.True, $"{what} did not finish");
        process.WaitForExit(); // the asynchronous readers have seen the end of the output
    }

    /// <summary>A command that records its start in <c>order</c> and then holds the lock until the file <paramref name="release"/> exists.</summary>
    private string Holding(string label, string release) =>
        $"echo {label} >> '{BashDir}/order'; while [ ! -f '{BashDir}/{release}' ]; do sleep 0.1; done";

    private string Marking(string label) => $"echo {label} >> '{BashDir}/order'";

    private string[] Order() => File.Exists(Path.Combine(_dir, "order")) ? File.ReadAllLines(Path.Combine(_dir, "order")) : [];

    /// <summary>The registry entry (state|mode|label|pid|since|cwd) of the request with the label; the pid is the one the script sees, which on MSYS is not the Windows one.</summary>
    private string[]? Registered(string label)
    {
        var registry = Path.Combine(_dir, "lock.d");
        if (!Directory.Exists(registry))
        {
            return null;
        }
        foreach (var file in Directory.GetFiles(registry))
        {
            try
            {
                var fields = File.ReadAllText(file).Trim().Split('|');
                if (fields.Length > 3 && fields[2] == label)
                {
                    return fields;
                }
            }
            catch (IOException)
            {
                // the entry is being rewritten
            }
        }
        return null;
    }

    /// <summary>The probe of the script itself: does <c>flock</c> work on a descriptor here?</summary>
    private static bool HasFlock()
    {
        var info = new ProcessStartInfo(Bash, [Script, "--probe"]) { UseShellExecute = false };
        using var probe = Process.Start(info)!;
        probe.WaitForExit();
        return probe.ExitCode == 0;
    }

    [Test]
    public void ExitCodeOfTheCommand_IsTheExitCodeOfTheWrapper()
    {
        var process = Start("shared", "code", "exit 7");

        Exits(process, "the wrapper");

        Assert.That(process.ExitCode, Is.EqualTo(7));
    }

    [Test]
    public void TurnedOff_TheCommandRunsWithoutTheLock()
    {
        var holder = Start("exclusive", "holder", Holding("holder", "release-holder"));
        WaitFor(() => Order().Contains("holder"), "the holder to start");

        var off = Start("exclusive", "off", Marking("off"), lockOff: "off");
        Exits(off, "the command with the lock turned off");

        Assert.That(Order(), Is.EqualTo(new[] { "holder", "off" }), "TABORMAT_CPU_LOCK=off does not wait for the holder");
        File.WriteAllText(Path.Combine(_dir, "release-holder"), "");
        Exits(holder, "the holder");
    }

    [Test]
    public void SharedHolders_RunTogether()
    {
        var first = Start("shared", "first", Holding("first", "release"));
        WaitFor(() => Order().Contains("first"), "the first holder to start");

        var second = Start("shared", "second", Marking("second"));
        Exits(second, "the second shared command, while the first still holds the lock");

        Assert.That(first.HasExited, Is.False, "the first one still holds the lock when the second is done");
        File.WriteAllText(Path.Combine(_dir, "release"), "");
        Exits(first, "the first holder");
    }

    [Test]
    public void TheExclusiveWaitsForSharedHolders_AndANewSharedOneQueuesBehindIt()
    {
        if (!HasFlock())
        {
            Assert.Pass("no working flock on this machine: the script runs commands without a lock (checked by the other tests)");
        }

        var shared = Start("shared", "holder", Holding("holder", "release"));
        WaitFor(() => Order().Contains("holder"), "the shared holder to start");
        var exclusive = Start("exclusive", "writer", Marking("writer"));
        Thread.Sleep(1500);
        var late = Start("shared", "late", Marking("late"));
        Thread.Sleep(1500);

        Assert.That(Order(), Is.EqualTo(new[] { "holder" }), "neither the exclusive nor the later shared command started while the shared one holds the lock");
        File.WriteAllText(Path.Combine(_dir, "release"), "");
        Exits(shared, "the shared holder");
        Exits(exclusive, "the exclusive command");
        Exits(late, "the later shared command");

        Assert.That(Order(), Is.EqualTo(new[] { "holder", "writer", "late" }), "the waiting exclusive request goes before the shared one that came later");
    }

    [Test]
    public void TheWaiterSaysWhoItWaitsFor()
    {
        if (!HasFlock())
        {
            Assert.Pass("no working flock on this machine: nothing to wait for");
        }

        var holder = Start("exclusive", "playwright-of-someone", Holding("holder", "release"));
        WaitFor(() => Order().Contains("holder"), "the holder to start");
        var waiter = Start("shared", "waiter", "true");
        WaitFor(() => Registered("waiter") is not null, "the waiter to register");
        Thread.Sleep(3500); // the waiter reports after two seconds of waiting
        var holderPid = Registered("playwright-of-someone")![3];

        File.WriteAllText(Path.Combine(_dir, "release"), "");
        Exits(waiter, "the waiter");
        Exits(holder, "the holder");

        Assert.That(Messages(waiter), Does.Contain("playwright-of-someone").And.Contain("exclusive").And.Contain($"pid {holderPid}"));
    }

    [Test]
    public void TheWaiterGivesUpAfterTheMaximumWait_AndNamesTheHolder()
    {
        if (!HasFlock())
        {
            Assert.Pass("no working flock on this machine: nothing to wait for");
        }

        var holder = Start("exclusive", "slow-holder", Holding("holder", "release"));
        WaitFor(() => Order().Contains("holder"), "the holder to start");
        var waiter = Start("shared", "impatient", Marking("impatient"), maxWait: "0.05"); // three seconds
        Exits(waiter, "the waiter that gives up");

        Assert.Multiple(() =>
        {
            Assert.That(waiter.ExitCode, Is.EqualTo(75), "exit 75: the lock was not obtained");
            Assert.That(Messages(waiter), Does.Contain("'impatient' čekal 0.05 min, drží:").And.Contain("slow-holder"));
            Assert.That(Order(), Is.EqualTo(new[] { "holder" }), "the command did not run");
        });
        File.WriteAllText(Path.Combine(_dir, "release"), "");
        Exits(holder, "the holder");
    }

    [Test]
    public void WhenFlockFailsOnADescriptor_TheCommandRunsWithoutTheLock()
    {
        // What Git Bash on Windows does: a `flock` is found, but it cannot lock a descriptor ("Bad file descriptor").
        var bin = Path.Combine(_dir, "bin");
        Directory.CreateDirectory(bin);
        var fake = Path.Combine(bin, "flock");
        File.WriteAllText(fake, "#!/usr/bin/env bash\necho \"flock: $#: Bad file descriptor\" >&2\nexit 65\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var probe = Info([Script, "--probe"]);
        probe.Environment["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        using var probing = Process.Start(probe)!;
        probing.WaitForExit();
        var wrapper = Start("exclusive", "no-lock", $"echo ran >> '{BashDir}/order'; exit 7", path: bin);
        Exits(wrapper, "the command without the lock");

        Assert.Multiple(() =>
        {
            Assert.That(probing.ExitCode, Is.EqualTo(1), "the probe sees that flock does not work");
            Assert.That(wrapper.ExitCode, Is.EqualTo(7), "the command ran and its exit code is the exit code of the wrapper");
            Assert.That(Order(), Is.EqualTo(new[] { "ran" }));
            Assert.That(Messages(wrapper), Does.Contain("bez zámku CPU").And.Contain("'no-lock'"), "one line says that it runs without the lock");
            Assert.That(Messages(wrapper).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries), Has.Length.EqualTo(1));
        });
    }

    [Test]
    public void ExclusiveInsideShared_IsAnError_SharedInsideSharedPasses()
    {
        // The outer command is the one the real wrapper runs, so a flock-less machine sets no variable: the second request names its parent's mode itself.
        var outer = Start("shared", "outer",
            $"'{Posix(Bash)}' '{Script}' shared inner -- true; echo $? > '{BashDir}/shared-in-shared'; " +
            $"TABORMAT_CPU_LOCKED=shared '{Posix(Bash)}' '{Script}' exclusive inner -- true; echo $? > '{BashDir}/exclusive-in-shared'");

        Exits(outer, "the outer command");

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(Path.Combine(_dir, "shared-in-shared")).Trim(), Is.EqualTo("0"), "a nested shared request does not wait for the lock its parent holds");
            Assert.That(File.ReadAllText(Path.Combine(_dir, "exclusive-in-shared")).Trim(), Is.EqualTo("2"), "the lock cannot be raised from shared to exclusive");
        });
    }

    [Test]
    public void TheGateAndTheTestToolsGoThroughTheLock()
    {
        var gate = File.ReadAllText(RepositoryFiles.Find("tools/gate.sh"));
        var e2e = File.ReadAllText(RepositoryFiles.Find("tools/e2e-stack.sh"));
        var shards = File.ReadAllText(RepositoryFiles.Find("tools/it-shards.mjs"));

        Assert.Multiple(() =>
        {
            // `heavy` is the gate's wrapper: the shared lock with the time limit inside it.
            Assert.That(gate, Does.Match(@"heavy unit-backend .*dotnet test").And.Match(@"heavy unit-frontend .*dotnet test").And.Match(@"heavy build .*dotnet build"),
                "build and unit tests of the gate take the shared lock");
            Assert.That(gate, Does.Match(@"tools/cpu-lock\.sh shared ""\$label"" -- timeout .*""\$@"""), "heavy takes the lock and runs the command under timeout inside it");
            Assert.That(e2e, Does.Contain("tools/cpu-lock.sh exclusive playwright"), "Playwright takes the exclusive lock");
            Assert.That(shards, Does.Contain("'tools/cpu-lock.sh', 'shared', 'it-shards'"), "integration shards take the shared lock");
        });
    }
}
