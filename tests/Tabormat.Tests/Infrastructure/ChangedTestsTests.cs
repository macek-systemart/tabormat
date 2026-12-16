using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The choice of tests by the changed files (<c>tools/changed-tests.mjs</c>, <c>gate.sh changed</c>): the tool runs for real over the real
/// integration classes and e2e specs of the repository with a given list of changed files (<c>--files</c>, no git). A wrong choice does not fail the
/// build, it silently skips a test, so each rule has its own test: fail-closed (a file without a match runs everything), the guards that always run
/// when what they watch changes, and the matching by whole name tokens. The class names below are those the rules name, so renaming one of them
/// breaks the rule and this test with it.
/// </summary>
[TestFixture]
public class ChangedTestsTests
{
    private const string Integration = "Tabormat.Api.IntegrationTests.";

    private sealed class Selection(JsonElement root)
    {
        public string ItMode => root.GetProperty("it").GetProperty("mode").GetString()!;
        public string[] ItClasses => root.GetProperty("it").GetProperty("classes").EnumerateArray().Select(c => c.GetString()!).ToArray();
        public string? ItFilter => root.GetProperty("it").GetProperty("filter").GetString();
        public List<string[]> E2eRuns => root.GetProperty("e2e").GetProperty("runs").EnumerateArray()
            .Select(run => run.GetProperty("args").EnumerateArray().Select(a => a.GetString()!).ToArray()).ToList();
        public string[] E2eSpecs => root.GetProperty("e2e").GetProperty("specs").EnumerateArray().Select(s => s.GetString()!).ToArray();
        public bool Ef => root.GetProperty("drift").GetProperty("ef").GetBoolean();
        public bool OpenApi => root.GetProperty("drift").GetProperty("openapi").GetBoolean();
        public string[] FailClosed => root.GetProperty("failClosed").EnumerateObject().Select(p => p.Name).ToArray();
        public string[] Scripts => root.GetProperty("scripts").EnumerateArray().Select(s => s.GetString()!).ToArray();
        public string[] Notes => root.GetProperty("notes").EnumerateArray().Select(n => n.GetString()!).ToArray();

        /// <summary>The e2e run that goes through the given project (the first one).</summary>
        public string[] RunOf(string project) => E2eRuns.First(run => run.Contains($"--project={project}"));
    }

    private static Selection Select(params string[] files) => Select(files, []);

    private static Selection Select(string[] files, string[] extra)
    {
        string[] arguments = ["--json", .. extra, "--files", .. files];
        using var json = JsonDocument.Parse(ShellTools.RunNode("tools/changed-tests.mjs", arguments));
        return new Selection(json.RootElement.Clone());
    }

    [Test]
    public void OnlyDocumentsAndTools_SelectNothing_BesideTheUnitTestsThatAlwaysRun()
    {
        var selection = Select("docs/FEATURES.md", "README.md", "tools/gate.sh", "tests/Tabormat.Tests/Infrastructure/CpuLockTests.cs", "web/src/pages/index.astro");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("none"));
            Assert.That(selection.E2eRuns, Is.Empty);
            Assert.That(selection.Ef || selection.OpenApi, Is.False);
            Assert.That(selection.FailClosed, Is.Empty);
        });
    }

    // A script of the server with a test without Docker (restore.sh): its test runs when the script or the test changes, nothing else does. compose.yml holds
    // the entrypoint of Caddy, which the test of install.sh runs, so it selects that test and no other.
    [Test]
    public void AScriptOfTheServer_RunsItsOwnTest_AndNothingElse()
    {
        var script = Select("deploy/compose/restore.sh");
        var test = Select("tools/test-restore-sh.sh");
        var compose = Select("deploy/compose/compose.yml");
        var other = Select("tools/gate.sh", "deploy/compose/env.example");

        Assert.Multiple(() =>
        {
            Assert.That(script.Scripts, Is.EqualTo(new[] { "tools/test-restore-sh.sh" }));
            Assert.That(test.Scripts, Is.EqualTo(new[] { "tools/test-restore-sh.sh" }));
            Assert.That(compose.Scripts, Is.EqualTo(new[] { "tools/test-install-sh.sh" }));
            Assert.That(other.Scripts, Is.Empty);
            Assert.That(script.ItMode, Is.EqualTo("none"));
            Assert.That(script.E2eRuns, Is.Empty);
            Assert.That(script.FailClosed, Is.Empty);
        });
    }

    // A script test declares the files it covers in its own header (`# changed-tests: …`, `# changed-tests linux: …` for one that needs Linux), so a
    // script outside the trees the rules know runs its test instead of falling through to everything. The oracle reads the headers itself.
    [Test]
    public void EveryScriptTestThatDeclaresItsFiles_RunsWhenOneOfThemChanges_AndNothingElse()
    {
        var tests = ShellTools.RunNode("tools/changed-tests.mjs", ["--script-tests"]).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.That(tests, Does.Contain("tools/test-restore-sh.sh"));

        foreach (var test in tests)
        {
            var header = Regex.Match(File.ReadAllText(RepositoryFiles.Find(test)), @"^# changed-tests(?: linux)?: (.+)$", RegexOptions.Multiline);
            Assert.That(header.Success, Is.True, $"{test} has no `# changed-tests:` line");
            foreach (var file in header.Groups[1].Value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Append(test))
            {
                var selection = Select(file);
                Assert.Multiple(() =>
                {
                    Assert.That(selection.Scripts, Does.Contain(test), file);
                    Assert.That(selection.FailClosed, Is.Empty, file);
                    Assert.That(selection.ItMode, Is.EqualTo("none"), file);
                    Assert.That(selection.E2eRuns, Is.Empty, file);
                });
            }
        }
    }

    // The install and update tests need Docker and minutes, so the gate never runs them: their change says so instead of "covered by unit tests".
    [Test]
    public void ATestOfTheBoxWithDocker_IsOutsideTheGate_AndSaysItRunsByHand()
    {
        var selection = Select("tools/test-upgrade.sh", "tools/test-install.sh");

        Assert.Multiple(() =>
        {
            Assert.That(selection.Scripts, Is.Empty);
            Assert.That(selection.FailClosed, Is.Empty);
            Assert.That(selection.ItMode, Is.EqualTo("none"));
            Assert.That(selection.Notes, Has.Some.StartsWith("tools/test-upgrade.sh:").And.Contains("ručně"));
            Assert.That(selection.Notes, Has.Some.StartsWith("tools/test-install.sh:").And.Contains("ručně"));
            Assert.That(selection.Notes, Has.None.Contains("pokryjí unit a bUnit"));
        });
    }

    [Test]
    public void AFileNoRuleKnows_FailsClosed_ToEverything()
    {
        var selection = Select("zzqx/unknown-tool.sh");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("all"));
            Assert.That(selection.FailClosed, Is.EqualTo(new[] { "zzqx/unknown-tool.sh" }));
            Assert.That(selection.RunOf("desktop-light"), Does.Contain("specs/screens.spec.ts"));
        });
    }

    // The read-only smoke of the public demo runs only against the live demo (E2E_TARGET=demo), never against the local stack: its change runs no e2e
    // locally and does not fall through to the screen matrix.
    [Test]
    public void TheSmokeOfThePublicDemo_RunsNothingLocally()
    {
        var selection = Select("tests/e2e/specs/demo-smoke.spec.ts");

        Assert.Multiple(() =>
        {
            Assert.That(selection.E2eSpecs, Is.EqualTo(new[] { "specs/demo-smoke.spec.ts" }));
            Assert.That(selection.E2eRuns, Is.Empty);
            Assert.That(selection.ItMode, Is.EqualTo("none"));
            Assert.That(selection.FailClosed, Is.Empty);
        });
    }

    [Test]
    public void ABackendFileWithoutAnyMatch_FailsClosed_ToAllIntegrationTests()
    {
        var selection = Select("src/Tabormat.Infrastructure/Services/ZzqxQqqq.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("all"));
            Assert.That(selection.FailClosed, Is.EqualTo(new[] { "src/Tabormat.Infrastructure/Services/ZzqxQqqq.cs" }));
            Assert.That(selection.Ef, Is.True, "Infrastructure is watched by the EF drift check");
            Assert.That(selection.E2eRuns, Is.Empty, "a backend file that is not a controller or the contract has no e2e");
        });
    }

    [Test]
    public void AFrontendFileWithoutAnyMatch_FailsClosed_ToTheScreenMatrixOfDesktopLight()
    {
        var selection = Select("src/Tabormat.Frontend/Components/ZzqxQqqq.razor");

        Assert.Multiple(() =>
        {
            Assert.That(selection.E2eRuns, Is.EqualTo(new[] { new[] { "--project=desktop-light", "specs/screens.spec.ts" } }));
            Assert.That(selection.ItMode, Is.EqualTo("none"), "a frontend file has no integration test");
            Assert.That(selection.FailClosed, Has.Length.EqualTo(1));
        });
    }

    [Test]
    public void ABackendFile_SelectsTheIntegrationClassesOfTheSameWords()
    {
        var selection = Select("src/Tabormat.Application/Services/WaitlistOfferService.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("filter"));
            Assert.That(selection.ItClasses, Does.Contain(Integration + "WaitlistOfferTests"));
            Assert.That(selection.ItFilter, Does.Contain($"FullyQualifiedName~{Integration}WaitlistOfferTests."), "the dot after the class does not let it select WaitlistOfferTestsExtra");
            Assert.That(selection.FailClosed, Is.Empty);
            Assert.That(selection.E2eRuns, Is.Empty);
            Assert.That(selection.Ef || selection.OpenApi, Is.False, "Application is watched by neither drift check");
        });
    }

    [Test]
    public void TheMatchIsByWholeWords_SoQuestPdfDoesNotSelectTheRequestTests()
    {
        var selection = Select("src/Tabormat.Infrastructure/Services/QuestPdfGenerator.cs");

        Assert.That(selection.ItMode, Is.EqualTo("all"), "no class has the word `quest`, so it is fail-closed, not a substring match on `Request`");
    }

    [Test]
    public void ASingularAndAPlural_MatchEachOther()
    {
        var selection = Select("src/Tabormat.Api/Controllers/CampsController.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItClasses, Does.Contain(Integration + "PublicCampSearchTests").And.Contain(Integration + "CampDetailForParentsTests"), "camps and camp");
            Assert.That(selection.E2eSpecs, Is.Not.Empty, "a controller has e2e specs of the same words");
            Assert.That(selection.OpenApi, Is.True, "the controllers are the contract");
        });
    }

    [Test]
    public void AControllerChange_AlwaysRunsTheAuthorizationMatrix()
    {
        var selection = Select("src/Tabormat.Api/Controllers/ZzqxQqqqController.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItClasses, Does.Contain(Integration + "Authz.AuthorizationMatrixTests"));
            Assert.That(selection.ItMode, Is.EqualTo("all"), "and without a name match it is still fail-closed");
        });
    }

    [Test]
    public void AControllerChange_WithAMatch_RunsTheMatrixBesideTheMatchedClasses_NotEverything()
    {
        var selection = Select("src/Tabormat.Api/Controllers/CampsController.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("filter"));
            Assert.That(selection.ItClasses, Does.Contain(Integration + "Authz.AuthorizationMatrixTests"));
        });
    }

    [TestCase("src/Tabormat.Application/Services/WaitlistOfferService.cs")]
    [TestCase("src/Tabormat.Domain/Entities/Camp.cs")]
    [TestCase("src/Tabormat.Infrastructure/Services/ZzqxQqqq.cs")]
    public void AChangeOfTheServicesOrTheModel_AlwaysRunsTheDemoSeedAndTheTrialOrganizations(string file)
    {
        var selection = Select(file);

        Assert.That(selection.ItClasses, Does.Contain(Integration + "DemoSeederTests").And.Contain(Integration + "DemoOrganizersTests"));
    }

    [Test]
    public void AnMcpChange_AlwaysRunsTheThreeMcpMatrices()
    {
        var selection = Select("src/Tabormat.Api/Mcp/McpAudit.cs");

        Assert.That(selection.ItClasses, Does.Contain(Integration + "Mcp.McpReadToolMatrixTests")
            .And.Contain(Integration + "Mcp.McpWriteToolMatrixTests")
            .And.Contain(Integration + "Mcp.McpTextChannelSweepTests"));
    }

    [Test]
    public void AMigration_RunsEveryMigrationClassAndTheEfDrift_NotEverything()
    {
        var selection = Select("src/Tabormat.Infrastructure/Migrations/20261021100742_Whatever.cs", "src/Tabormat.Infrastructure/Migrations/20260207114702_Else.Designer.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("filter"), "the migration classes are the choice, it is not fail-closed");
            Assert.That(selection.ItClasses, Does.Contain(Integration + "InitialMigrationTests"));
            Assert.That(selection.ItClasses, Is.All.Matches<string>(c => c != null && c.Contains("Migration")));
            Assert.That(selection.Ef, Is.True);
            Assert.That(selection.FailClosed, Is.Empty);
        });
    }

    [Test]
    public void ARazorPage_SelectsItsRoute_ForDesktopAndMobile_AndTheInventoryOfRoutes()
    {
        var selection = Select("src/Tabormat.Frontend/Pages/Organizer/Inbox.razor");

        var desktop = selection.E2eRuns.Single(run => run.Contains("--project=desktop-light") && run.Contains("--grep"));
        var mobile = selection.RunOf("mobile-dark");
        const string grep = "(obrazovka|na) (/organizer/inbox) ";
        Assert.Multiple(() =>
        {
            Assert.That(desktop[(Array.IndexOf(desktop, "--grep") + 1)..], Is.EqualTo(new[] { grep }));
            Assert.That(desktop, Does.Contain("specs/access-control.spec.ts"), "the route of the page is also checked for access");
            Assert.That(mobile, Is.EqualTo(new[] { "--project=mobile-dark", "--grep", grep }));
            Assert.That(selection.RunOf("meta"), Is.EqualTo(new[] { "--project=meta", "specs/routes-coverage.spec.ts" }), "a page changed: the inventory of routes is checked");
            Assert.That(selection.FailClosed, Is.Empty, "a route is a match");
        });
    }

    [Test]
    public void ARazorPage_SelectsTheFlowSpecsThatGoToItsRoute_ButNotThoseOfALongerRoute()
    {
        var selection = Select("src/Tabormat.Frontend/Pages/Parent/CampCatalog.razor");

        Assert.Multiple(() =>
        {
            Assert.That(selection.E2eSpecs, Does.Contain("specs/flows/parent.spec.ts"), "parent.spec.ts opens /parent/camps");
            Assert.That(selection.E2eSpecs, Has.None.EqualTo("specs/flows/parent-drafts.spec.ts"), "parent-drafts.spec.ts opens only /parent/camps/{id}");
            Assert.That(selection.E2eSpecs, Has.None.EqualTo("specs/screens.spec.ts"), "the screen matrix goes through --grep of the route");
            Assert.That(selection.RunOf("desktop-light"), Does.Contain("specs/flows/parent.spec.ts"));
        });
    }

    // A spec the first run already takes whole does not run again by the route. The access spec has no test of a public route, so on its own
    // it may select nothing; the gate used to end there with "No tests found".
    [Test]
    public void APublicPage_DoesNotRunTheWholeAccessSpecAgain_AndAnEmptySelectionIsNotAFailure()
    {
        var access = Select("src/Tabormat.Frontend/Pages/Auth/Login.razor");
        var both = Select("src/Tabormat.Frontend/Pages/Auth/Login.razor", "tests/e2e/specs/screens.spec.ts");
        var screens = Select("src/Tabormat.Frontend/Pages/Organizer/Backups.razor", "tests/e2e/specs/screens.spec.ts");

        Assert.Multiple(() =>
        {
            Assert.That(access.RunOf("desktop-light"), Does.Contain("specs/access-control.spec.ts").And.Not.Contain("--grep"));
            Assert.That(ByRoute(access).Single(), Does.Contain("specs/screens.spec.ts").And.Not.Contain("specs/access-control.spec.ts").And.Not.Contain("--pass-with-no-tests"));
            Assert.That(ByRoute(both), Is.Empty);
            Assert.That(ByRoute(screens).Single(), Does.Contain("specs/access-control.spec.ts").And.Contain("--pass-with-no-tests").And.Not.Contain("specs/screens.spec.ts"));
        });

        static List<string[]> ByRoute(Selection selection) => selection.E2eRuns.Where(run => run.Contains("--project=desktop-light") && run.Contains("--grep")).ToList();
    }

    [Test]
    public void ARouteWithBracesAndAColon_IsEscapedForTheGrepRegularExpression()
    {
        var selection = Select("src/Tabormat.Frontend/Pages/Organizer/CampDetail.razor");

        var grep = selection.RunOf("mobile-dark")[^1];
        Assert.That(grep, Does.Contain(@"/organizer/camps/\{CampId:guid\}"));
    }

    [TestCase("Dockerfile")]
    [TestCase(".dockerignore")]
    [TestCase("deploy/e2e/compose.yml")]
    [TestCase("tools/e2e-stack.sh")]
    public void TheE2eStackOrTheImageItIsBuiltFrom_RunsTheScreenMatrixOfDesktopLight(string file)
    {
        var selection = Select(file);

        Assert.Multiple(() =>
        {
            Assert.That(selection.RunOf("desktop-light"), Does.Contain("specs/screens.spec.ts"), "the e2e stack is built from the root Dockerfile, the production image");
            Assert.That(selection.RunOf("demo"), Is.EqualTo(new[] { "--project=demo", "specs/demo/demo.spec.ts" }), "the public demo of the stack runs from the same image");
            Assert.That(selection.FailClosed, Does.Contain(file));
        });
    }

    [Test]
    public void ASharedChange_SelectsEverything()
    {
        var selection = Select("src/Tabormat.Shared/Countries.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("all"));
            Assert.That(selection.E2eRuns, Is.EqualTo(new[] { new[] { "--project=desktop-light" }, new[] { "--project=demo" } }),
                "all the specs of desktop-light, and the public demo, which desktop-light leaves out");
            Assert.That(selection.OpenApi, Is.True);
        });
    }

    [Test]
    public void ABuildFile_SelectsEveryIntegrationTestAndTheMatrix()
    {
        var selection = Select("Directory.Packages.props");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("all"));
            Assert.That(selection.RunOf("desktop-light"), Is.EqualTo(new[] { "--project=desktop-light", "specs/screens.spec.ts" }));
            Assert.That(selection.Ef && selection.OpenApi, Is.True);
        });
    }

    [Test]
    public void AnE2eSupportFile_SelectsTheSpecsThatImportIt()
    {
        var selection = Select("tests/e2e/support/mailpit.ts");

        Assert.Multiple(() =>
        {
            Assert.That(selection.E2eSpecs, Does.Contain("specs/flows/organizer.spec.ts"));
            Assert.That(selection.ItMode, Is.EqualTo("none"));
            Assert.That(selection.FailClosed, Is.Empty);
        });
    }

    [Test]
    public void TheInventoryOfRoutes_SelectsTheMatrixSpecs()
    {
        var selection = Select("tests/e2e/routes.ts");

        Assert.Multiple(() =>
        {
            Assert.That(selection.E2eSpecs, Does.Contain("specs/screens.spec.ts").And.Contain("specs/access-control.spec.ts").And.Contain("specs/routes-coverage.spec.ts"));
            Assert.That(selection.RunOf("meta"), Is.EqualTo(new[] { "--project=meta", "specs/routes-coverage.spec.ts" }), "routes-coverage runs in its own project");
        });
    }

    [Test]
    public void AChangedE2eSpec_RunsThatSpec_InItsOwnProject()
    {
        var selection = Select(
            "tests/e2e/specs/flows/organizer.spec.ts", "tests/e2e/specs/spa/screens.spec.ts", "tests/e2e/specs/flows/one-day-event.spec.ts", "tests/e2e/specs/flows/ai-settings.spec.ts",
            "tests/e2e/specs/demo/demo.spec.ts");

        Assert.Multiple(() =>
        {
            Assert.That(selection.RunOf("desktop-light"), Is.EqualTo(new[] { "--project=desktop-light", "specs/flows/organizer.spec.ts" }));
            Assert.That(selection.RunOf("mobile-dark"), Is.EqualTo(new[] { "--project=mobile-dark", "specs/spa/screens.spec.ts" }));
            Assert.That(selection.RunOf("platform-wide"), Is.EqualTo(new[] { "--project=platform-wide", "--no-deps", "specs/flows/ai-settings.spec.ts", "specs/flows/one-day-event.spec.ts" }),
                "the project depends on all the others, which must not run; the settings of the AI assistant are the instance's too");
            Assert.That(selection.RunOf("demo"), Is.EqualTo(new[] { "--project=demo", "specs/demo/demo.spec.ts" }), "desktop-light leaves the public demo out");
        });
    }

    // A page of the demo matches the spec of the demo by its name; desktop-light, where every other matched spec goes, would find no test in it.
    [Test]
    public void AFrontendFileOfTheDemo_RunsTheDemoSpec_InTheDemoProject_NotInDesktopLight()
    {
        var selection = Select("src/Tabormat.Frontend/Components/Layout/DemoBanner.razor");

        Assert.Multiple(() =>
        {
            Assert.That(selection.RunOf("demo"), Is.EqualTo(new[] { "--project=demo", "specs/demo/demo.spec.ts" }));
            Assert.That(selection.E2eRuns.Where(run => run.Contains("--project=desktop-light")).SelectMany(run => run), Has.None.StartsWith("specs/demo/"));
        });
    }

    [Test]
    public void AChangedIntegrationTestFile_SelectsItsClasses()
    {
        var selection = Select("tests/Tabormat.Api.IntegrationTests/Mcp/McpAuditTests.cs");

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("filter"));
            Assert.That(selection.ItClasses, Is.EqualTo(new[] { Integration + "Mcp.McpAuditTests" }));
        });
    }

    [Test]
    public void SharedCodeOfTheIntegrationTests_FailsClosed()
    {
        var selection = Select("tests/Tabormat.Api.IntegrationTests/Infrastructure/ApiSession.cs");

        Assert.That(selection.ItMode, Is.EqualTo("all"), "a helper has no class of its own, so everything may depend on it");
    }

    [Test]
    public void ExplicitSelections_AreUnitedWithTheComputedOne()
    {
        var selection = Select(["docs/FEATURES.md"], ["--it", "FullyQualifiedName~ZzqxExplicit", "--e2e", "specs/flows/auth.spec.ts --grep \"two words\""]);

        Assert.Multiple(() =>
        {
            Assert.That(selection.ItMode, Is.EqualTo("filter"));
            Assert.That(selection.ItFilter, Is.EqualTo("(FullyQualifiedName~ZzqxExplicit)"));
            Assert.That(selection.E2eRuns, Is.EqualTo(new[] { new[] { "specs/flows/auth.spec.ts", "--grep", "two words" } }));
        });
    }

    [Test]
    public void ExplicitFilter_IsOredWithTheClassesOfTheChange()
    {
        var selection = Select(["tests/Tabormat.Api.IntegrationTests/Mcp/McpAuditTests.cs"], ["--it", "FullyQualifiedName~ZzqxExplicit"]);

        Assert.That(selection.ItFilter, Is.EqualTo($"(FullyQualifiedName~{Integration}Mcp.McpAuditTests.)|(FullyQualifiedName~ZzqxExplicit)"));
    }

    [Test]
    public void TheShellFormat_QuotesEveryArgumentOfARunForEval()
    {
        // The gate does exactly this: eval of the exports, then eval of "bash tools/e2e-stack.sh test $CT_E2E_RUN_n", so every argument must survive as one word.
        var script = ShellTools.Posix(RepositoryFiles.Find("tools/changed-tests.mjs"));
        var command =
            $"eval \"$(node '{script}' --shell --files src/Tabormat.Frontend/Pages/Organizer/Inbox.razor 2>/dev/null)\"; " +
            "for i in $(seq 1 \"$CT_E2E_RUNS\"); do eval \"args=\\$CT_E2E_RUN_$i\"; eval \"printf '<%s>\\n' $args\"; echo ---; done; echo \"IT=$CT_IT_MODE\"";
        var info = new ProcessStartInfo(ShellTools.Bash) { RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(command);
        info.Environment.Remove("HW_PROFILE_FAKE");
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.Multiple(() =>
        {
            Assert.That(process.ExitCode, Is.EqualTo(0));
            Assert.That(output, Does.Contain("<(obrazovka|na) (/organizer/inbox) >"), "the grep with spaces, parentheses and a pipe is one argument");
            Assert.That(output, Does.Contain("<--project=mobile-dark>"));
            Assert.That(output, Does.Contain("IT=none"));
        });
    }
}
