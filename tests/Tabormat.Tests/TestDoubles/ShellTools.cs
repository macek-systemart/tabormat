using System.Diagnostics;
using System.Text;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Running the scripts of <c>tools/</c> from tests: a bash that understands the paths and the Node.js tools with a clean environment.
/// </summary>
public static class ShellTools
{
    /// <summary>
    /// <c>Process.Start("bash")</c> on Windows finds <c>C:\Windows\System32\bash.exe</c>, the WSL launcher, before PATH (CreateProcess searches the
    /// system folders first). It does not understand Windows paths (exit 127, temporary files that never appear), so the first <c>bash.exe</c> on
    /// PATH outside the Windows folders is used (Git Bash when the gate runs the tests, MSYS2 from PowerShell). <c>TABORMAT_TEST_BASH</c> overrides it.
    /// </summary>
    public static string Bash { get; } = FindBash();

    /// <summary>Forward slashes: bash (MSYS) and Linux both take them, backslashes only MSYS.</summary>
    public static string Posix(string path) => path.Replace('\\', '/');

    private static string FindBash()
    {
        var chosen = Environment.GetEnvironmentVariable("TABORMAT_TEST_BASH");
        if (!string.IsNullOrEmpty(chosen) || !OperatingSystem.IsWindows())
        {
            return string.IsNullOrEmpty(chosen) ? "bash" : chosen;
        }
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var folder = directory.Trim('"');
            if (folder.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || folder.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var candidate = Path.Combine(folder, "bash.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        var git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        return File.Exists(git) ? git : "bash";
    }

    /// <summary>
    /// The variables the gate exports (from <c>tools/hw-profile.mjs</c>) and the test hook of that tool: the tools under test must not see the
    /// machine of the caller, or a manual override would silently win.
    /// </summary>
    private static readonly string[] Inherited =
        ["IT_SHARDS", "E2E_WORKERS", "NUNIT_WORKERS", "TABORMAT_TIMEOUT_FACTOR", "TABORMAT_BIG_HOST", "TABORMAT_HW_SUMMARY", "HW_PROFILE_FAKE", "IT_TIMEOUT_MIN"];

    /// <summary>Runs <c>node &lt;script&gt; &lt;arguments&gt;</c> and returns its standard output; a non-zero exit code fails the test.</summary>
    public static string RunNode(string script, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(RepositoryFiles.Find(script));
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        foreach (var name in Inherited)
        {
            info.Environment.Remove(name);
        }
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            info.Environment[name] = value;
        }
        using var process = Process.Start(info)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        Assert.That(process.WaitForExit(TimeSpan.FromSeconds(60)), Is.True, $"{script} did not finish");
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.EqualTo(0), $"{script} failed: {errors.Result}");
        return output.Result;
    }
}
