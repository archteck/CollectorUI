using CollectorUI.Models;
using CollectorUI.Services;
using Xunit;

namespace CollectorUI.Tests;

public sealed class CoveragePlannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "collector-plan-" + Guid.NewGuid().ToString("N"));

    public CoveragePlannerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact(DisplayName = "global.json with the MTP runner switches to MTP mode, found from a parent folder")]
    public void DetectRunnerMode_ReadsNearestGlobalJson()
    {
        File.WriteAllText(Path.Combine(_root, "global.json"),
            """{ "sdk": { "version": "11.0.101" }, "test": { "runner": "Microsoft.Testing.Platform" } }""");
        var slnDir = Directory.CreateDirectory(Path.Combine(_root, "src")).FullName;

        Assert.Equal(TestRunnerMode.MicrosoftTestingPlatform,
            CoveragePlanner.DetectRunnerMode(Path.Combine(slnDir, "App.slnx")));
    }

    [Fact(DisplayName = "No test runner in global.json means VSTest")]
    public void DetectRunnerMode_DefaultsToVsTest()
    {
        File.WriteAllText(Path.Combine(_root, "global.json"), """{ "sdk": { "version": "11.0.101" } }""");

        Assert.Equal(TestRunnerMode.VSTest, CoveragePlanner.DetectRunnerMode(Path.Combine(_root, "App.sln")));
    }

    [Theory(DisplayName = "Tool choice depends on the runner mode")]
    [InlineData(TestRunnerMode.VSTest, new[] { CoverageTool.CoverletMsBuild, CoverageTool.CoverletMtp }, CoverageTool.CoverletMsBuild)]
    [InlineData(TestRunnerMode.VSTest, new[] { CoverageTool.CoverletCollector }, CoverageTool.CoverletCollector)]
    [InlineData(TestRunnerMode.MicrosoftTestingPlatform, new[] { CoverageTool.CoverletMsBuild, CoverageTool.CoverletMtp }, CoverageTool.CoverletMtp)]
    [InlineData(TestRunnerMode.MicrosoftTestingPlatform, new[] { CoverageTool.MicrosoftCodeCoverage }, CoverageTool.MicrosoftCodeCoverage)]
    public void ChooseTool_PrefersToolForMode(TestRunnerMode mode, CoverageTool[] available, CoverageTool expected)
    {
        var tool = CoveragePlanner.ChooseTool(available.ToHashSet(), mode, out var error);

        Assert.Equal(expected, tool);
        Assert.Null(error);
    }

    [Fact(DisplayName = "coverlet.msbuild under MTP explains what to add")]
    public void ChooseTool_MsBuildUnderMtp_ExplainsFix()
    {
        var tool = CoveragePlanner.ChooseTool(new HashSet<CoverageTool> { CoverageTool.CoverletMsBuild },
            TestRunnerMode.MicrosoftTestingPlatform, out var error);

        Assert.Equal(CoverageTool.None, tool);
        Assert.Contains("coverlet.MTP", error);
    }

    [Fact(DisplayName = "MTP package under VSTest points to global.json")]
    public void ChooseTool_MtpUnderVsTest_ExplainsFix()
    {
        var tool = CoveragePlanner.ChooseTool(new HashSet<CoverageTool> { CoverageTool.CoverletMtp },
            TestRunnerMode.VSTest, out var error);

        Assert.Equal(CoverageTool.None, tool);
        Assert.Contains("global.json", error);
    }

    [Fact(DisplayName = "coverlet.MTP plan uses --project and repeats include filters")]
    public void BuildPlan_CoverletMtp()
    {
        var plan = CoveragePlanner.BuildPlan(CoverageTool.CoverletMtp, "/src/T/T.csproj", ["Lib.A", "Lib.B"], ["Lib.C"]);

        Assert.Equal(["test", "--project", "/src/T/T.csproj", "--no-build"], plan.Arguments.Take(4));
        Assert.Contains("--coverlet", plan.Arguments);
        Assert.Equal(2, plan.Arguments.Count(a => a == "--coverlet-include"));
        Assert.Contains("[*]Lib.C.*", plan.Arguments);
        Assert.Equal(Path.Combine("/src/T", "TestResults", "collectorui"), plan.ResultsDirectory);
        Assert.Null(plan.ReportClassFilters);
    }

    [Fact(DisplayName = "Microsoft CodeCoverage plan filters namespaces in the report")]
    public void BuildPlan_MicrosoftCodeCoverage()
    {
        var plan = CoveragePlanner.BuildPlan(CoverageTool.MicrosoftCodeCoverage, "/src/T/T.csproj", ["Lib.A"], ["Lib.C"]);

        Assert.Contains("--coverage", plan.Arguments);
        Assert.Contains("cobertura", plan.Arguments);
        Assert.Equal("+Lib.A.*;-Lib.C.*", plan.ReportClassFilters);
    }

    [Fact(DisplayName = "coverlet.collector plan passes filters as run settings")]
    public void BuildPlan_CoverletCollector()
    {
        var plan = CoveragePlanner.BuildPlan(CoverageTool.CoverletCollector, "/src/T/T.csproj", ["Lib.A"], []);

        Assert.Contains("XPlat Code Coverage", plan.Arguments);
        Assert.Contains("DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include=[*]Lib.A.*",
            plan.Arguments);
        Assert.DoesNotContain(plan.Arguments, a => a.Contains("Configuration.Exclude", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Project detection finds MTP coverage packages and MSTest.Sdk")]
    public void FromProjectFile_DetectsCoveragePackages()
    {
        var mtp = Path.Combine(_root, "A.Tests.csproj");
        File.WriteAllText(mtp,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="xunit.v3.mtp-v2" />
                <PackageReference Include="coverlet.MTP" />
              </ItemGroup>
            </Project>
            """);
        var mstest = Path.Combine(_root, "B.Tests.csproj");
        File.WriteAllText(mstest, """<Project Sdk="MSTest.Sdk/3.10.0"></Project>""");

        var a = ProjectModel.FromProjectFile(mtp);
        var b = ProjectModel.FromProjectFile(mstest);

        Assert.True(a.IsTestProject);
        Assert.Contains(CoverageTool.CoverletMtp, a.CoverageTools);
        Assert.True(b.IsTestProject);
        Assert.Contains(CoverageTool.MicrosoftCodeCoverage, b.CoverageTools);
    }

    [Fact(DisplayName = "ReportGenerator summary is read as rates")]
    public void TryReadReportSummary_ParsesJson()
    {
        var path = Path.Combine(_root, "Summary.json");
        File.WriteAllText(path,
            """{ "summary": { "coveredlines": 40, "coverablelines": 50, "linecoverage": 80, "branchcoverage": 62.5 } }""");

        var summary = CoverageSummary.TryReadReportSummary(path);

        Assert.NotNull(summary);
        Assert.Equal(80.0, summary.LinePercent);
        Assert.Equal(62.5, summary.BranchPercent);
        Assert.Equal(40, summary.LinesCovered);
        Assert.Equal(50, summary.LinesValid);
    }

    [Fact(DisplayName = "ReportGenerator summary has method coverage when the report has it")]
    public void TryReadReportSummary_ReadsMethodCoverage()
    {
        var path = Path.Combine(_root, "Summary.json");
        File.WriteAllText(path,
            """{ "summary": { "coveredlines": 40, "coverablelines": 50, "linecoverage": 80, "branchcoverage": 62.5, "coveredmethods": 9, "totalmethods": 12, "methodcoverage": 75 } }""");

        var summary = CoverageSummary.TryReadReportSummary(path);
        var project = new ProjectModel { Coverage = summary };

        Assert.NotNull(summary);
        Assert.True(summary.HasMethodCoverage);
        Assert.Equal(75.0, summary.MethodPercent);
        Assert.True(project.HasMethodCoverage);
        Assert.Equal("75.0%", project.MethodCoverageText);
        Assert.Equal("9 of 12 methods", project.MethodsDetailText);
    }

    [Theory(DisplayName = "Method coverage is hidden when the report does not have it")]
    [InlineData("""{ "summary": { "linecoverage": 80 } }""")]
    [InlineData("""{ "summary": { "linecoverage": 80, "totalmethods": 0, "methodcoverage": null } }""")]
    public void TryReadReportSummary_NoMethodCoverage(string json)
    {
        var path = Path.Combine(_root, "Summary.json");
        File.WriteAllText(path, json);

        var summary = CoverageSummary.TryReadReportSummary(path);
        var project = new ProjectModel { Coverage = summary };

        Assert.NotNull(summary);
        Assert.False(summary.HasMethodCoverage);
        Assert.Null(summary.MethodPercent);
        Assert.False(project.HasMethodCoverage);
        Assert.Equal(string.Empty, project.MethodCoverageText);
        Assert.Equal(string.Empty, project.MethodsDetailText);
    }

    [Fact(DisplayName = "Cobertura totals have no method coverage")]
    public void TryRead_Cobertura_HasNoMethodCoverage()
    {
        var path = Path.Combine(_root, "c.xml");
        File.WriteAllText(path, """<coverage line-rate="0.5" branch-rate="0.5" lines-covered="1" lines-valid="2" />""");

        Assert.False(CoverageSummary.TryRead(path)!.HasMethodCoverage);
    }

    [Fact(DisplayName = "Newest Cobertura file is found in nested folders")]
    public void FindNewestCobertura_FindsNestedFile()
    {
        var nested = Directory.CreateDirectory(Path.Combine(_root, "r", Guid.NewGuid().ToString("N"))).FullName;
        var file = Path.Combine(nested, "coverage.cobertura.xml");
        File.WriteAllText(file, "<coverage />");
        File.WriteAllText(Path.Combine(_root, "r", "other.xml"), "<x />");

        Assert.Equal(file, CoveragePlanner.FindNewestCobertura(Path.Combine(_root, "r")));
        Assert.Null(CoveragePlanner.FindNewestCobertura(Path.Combine(_root, "missing")));
    }
}
