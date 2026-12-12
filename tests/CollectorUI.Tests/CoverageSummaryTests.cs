using ArchTeck.AppKit.Updates;
using System.Collections.ObjectModel;
using CollectorUI.Models;
using CollectorUI.Services;
using CollectorUI.ViewModels;
using NSubstitute;
using Xunit;

namespace CollectorUI.Tests;

public sealed class CoverageSummaryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "collector-cov-" + Guid.NewGuid().ToString("N"));

    public CoverageSummaryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string WriteCobertura(string name, string lineRate, string branchRate, int covered, int valid)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path,
            $"""<?xml version="1.0" encoding="utf-8"?><coverage line-rate="{lineRate}" branch-rate="{branchRate}" lines-covered="{covered}" lines-valid="{valid}" version="1.9"><packages /></coverage>""");
        return path;
    }

    [Fact(DisplayName = "TryRead parses the Cobertura totals")]
    public void TryRead_ValidFile_ReturnsTotals()
    {
        var summary = CoverageSummary.TryRead(WriteCobertura("a.xml", "0.8236", "0.5", 700, 850));

        Assert.NotNull(summary);
        Assert.Equal(82.4, summary.LinePercent);
        Assert.Equal(50.0, summary.BranchPercent);
        Assert.Equal(700, summary.LinesCovered);
        Assert.Equal(850, summary.LinesValid);
    }

    [Fact(DisplayName = "TryRead returns null for missing or invalid files")]
    public void TryRead_InvalidFile_ReturnsNull()
    {
        var bad = Path.Combine(_root, "bad.xml");
        File.WriteAllText(bad, "not xml");

        Assert.Null(CoverageSummary.TryRead(bad));
        Assert.Null(CoverageSummary.TryRead(Path.Combine(_root, "missing.xml")));
        Assert.Null(CoverageSummary.TryRead(null));
    }

    [Theory(DisplayName = "Coverage level follows thresholds")]
    [InlineData(0.85, true, false, false)]
    [InlineData(0.65, false, true, false)]
    [InlineData(0.30, false, false, true)]
    public void CoverageLevel_FollowsThresholds(double rate, bool good, bool warning, bool bad)
    {
        var project = new ProjectModel { Coverage = new CoverageSummary(rate, 0, 0, 0) };

        Assert.Equal(good, project.IsCoverageGood);
        Assert.Equal(warning, project.IsCoverageWarning);
        Assert.Equal(bad, project.IsCoverageBad);
    }

    [Fact(DisplayName = "Delta text compares with the previous run")]
    public void CoverageDeltaText_ComparesWithPrevious()
    {
        var project = new ProjectModel { Coverage = new CoverageSummary(0.75, 0, 0, 0) };
        Assert.Equal("First run", project.CoverageDeltaText);

        project.PreviousCoverage = new CoverageSummary(0.70, 0, 0, 0);
        Assert.Equal("▲ +5.0 pp since last run", project.CoverageDeltaText);

        project.PreviousCoverage = new CoverageSummary(0.80, 0, 0, 0);
        Assert.Equal("▼ -5.0 pp since last run", project.CoverageDeltaText);
    }

    [Fact(DisplayName = "coverlet.msbuild is detected even after the test framework")]
    public void FromProjectFile_DetectsCoverletAfterTestFramework()
    {
        var projectPath = Path.Combine(_root, "Sample.Tests.csproj");
        File.WriteAllText(projectPath,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="xunit.v3" Version="3.2.2" />
                <PackageReference Include="coverlet.msbuild" Version="6.0.4" />
              </ItemGroup>
            </Project>
            """);

        var model = ProjectModel.FromProjectFile(projectPath);

        Assert.True(model.IsTestProject);
        Assert.True(model.HasCoverletMsBuild);
    }

    [Theory(DisplayName = "Report types include the chosen extras")]
    [InlineData(false, false, "Html")]
    [InlineData(true, false, "Html;MarkdownSummaryGithub")]
    [InlineData(true, true, "Html;MarkdownSummaryGithub;Badges")]
    public void ReportOptions_BuildsReportTypes(bool markdown, bool badges, string expected)
        => Assert.Equal(expected, new ReportOptions(markdown, badges).ReportTypes);

    [Fact(DisplayName = "View model lists test projects without coverlet")]
    public void MissingCoverletText_ListsProjects()
    {
        var a = new ProjectModel { Name = "A.Tests", IsTestProject = true, HasCoverletMsBuild = true };
        var b = new ProjectModel { Name = "B.Tests", IsTestProject = true };
        a.ApplyRunnerMode(TestRunnerMode.VSTest);
        b.ApplyRunnerMode(TestRunnerMode.VSTest);
        var vm = new MainWindowViewModel(new FakeSelectionService(), Substitute.For<IReportGeneratorService>(),
            Substitute.For<IUpdateService>())
        {
            TestProjects = [a, b]
        };

        Assert.True(vm.HasMissingCoverlet);
        Assert.Contains("B.Tests", vm.MissingCoverletText);
        Assert.DoesNotContain("A.Tests", vm.MissingCoverletText);
    }

    [Fact(DisplayName = "Generate passes report options and shows the overall summary")]
    public async Task GenerateCoverage_PassesOptionsAndSummarises()
    {
        var reportService = Substitute.For<IReportGeneratorService>();
        reportService.CreateReportAsync(Arg.Any<string?>(), Arg.Any<List<ProjectModel>>(), Arg.Any<ReportOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var project = ci.ArgAt<List<ProjectModel>>(1)[0];
                project.CoverageReportIndexPath = "/tmp/index.html";
                project.Coverage = new CoverageSummary(0.5, 0.25, 50, 100);
                return Task.FromResult("Success");
            });

        var vm = new MainWindowViewModel(new FakeSelectionService(), reportService, Substitute.For<IUpdateService>())
        {
            SolutionPath = "/tmp/test.slnx",
            IncludeBadges = true,
            TestProjects = new ObservableCollection<ProjectModel>(
                [new ProjectModel { Name = "P", FullPath = "/tmp/p.csproj", IsTestProject = true }])
        };

        await vm.GenerateCoverage();

        await reportService.Received(1).CreateReportAsync(Arg.Any<string?>(), Arg.Any<List<ProjectModel>>(),
            Arg.Is<ReportOptions?>(o => o != null && o.IncludeBadges && !o.IncludeMarkdownSummary),
            Arg.Any<CancellationToken>());
        Assert.True(vm.HasCoverageSummary);
        Assert.StartsWith("50.0% of lines overall", vm.CoverageSummaryText);
    }

    [Fact(DisplayName = "Generate records the run and loads the trend")]
    public async Task GenerateCoverage_RecordsRunAndLoadsHistory()
    {
        var reportService = Substitute.For<IReportGeneratorService>();
        reportService.CreateReportAsync(Arg.Any<string?>(), Arg.Any<List<ProjectModel>>(), Arg.Any<ReportOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                ci.ArgAt<List<ProjectModel>>(1)[0].Coverage = new CoverageSummary(0.8, 0.5, 80, 100);
                return Task.FromResult("Success");
            });
        var selection = Substitute.For<ISelectionService>();
        selection.GetLineCoverageHistory("/tmp/test.slnx", "/tmp/p.csproj", Arg.Any<int>())
            .Returns([0.6, 0.8]);

        var vm = new MainWindowViewModel(selection, reportService, Substitute.For<IUpdateService>())
        {
            SolutionPath = "/tmp/test.slnx",
            TestProjects = new ObservableCollection<ProjectModel>(
                [new ProjectModel { Name = "P", FullPath = "/tmp/p.csproj", IsTestProject = true }])
        };

        await vm.GenerateCoverage();

        selection.Received(1).AddCoverageRun("/tmp/test.slnx", "/tmp/p.csproj",
            Arg.Is<CoverageSummary>(c => c.LineRate == 0.8));
        var project = vm.TestProjects[0];
        Assert.True(project.HasCoverageHistory);
        Assert.Equal("Last 2 runs: 60.0% → 80.0% (best 80.0%)", project.CoverageHistoryText);
    }

    [Fact(DisplayName = "Generate still succeeds when history can't be saved")]
    public async Task GenerateCoverage_HistoryFailure_IsIgnored()
    {
        var reportService = Substitute.For<IReportGeneratorService>();
        reportService.CreateReportAsync(Arg.Any<string?>(), Arg.Any<List<ProjectModel>>(), Arg.Any<ReportOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                ci.ArgAt<List<ProjectModel>>(1)[0].Coverage = new CoverageSummary(0.8, 0.5, 80, 100);
                return Task.FromResult("Success");
            });
        var selection = Substitute.For<ISelectionService>();
        selection.When(s => s.AddCoverageRun(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CoverageSummary>()))
            .Do(_ => throw new InvalidOperationException("db locked"));

        var vm = new MainWindowViewModel(selection, reportService, Substitute.For<IUpdateService>())
        {
            SolutionPath = "/tmp/test.slnx",
            TestProjects = new ObservableCollection<ProjectModel>(
                [new ProjectModel { Name = "P", FullPath = "/tmp/p.csproj", IsTestProject = true }])
        };

        await vm.GenerateCoverage();

        Assert.True(vm.HasCoverageSummary);
        Assert.False(vm.TestProjects[0].HasCoverageHistory);
    }

    [Theory(DisplayName = "Trend text needs at least two runs")]
    [InlineData(new double[0], false)]
    [InlineData(new[] { 0.5 }, false)]
    [InlineData(new[] { 0.5, 0.7, 0.6 }, true)]
    public void CoverageHistory_NeedsTwoRuns(double[] history, bool expected)
    {
        var project = new ProjectModel { CoverageHistory = history };
        Assert.Equal(expected, project.HasCoverageHistory);
        if (expected)
        {
            Assert.Equal("Last 3 runs: 50.0% → 60.0% (best 70.0%)", project.CoverageHistoryText);
        }
    }

    [Fact(DisplayName = "Dropping a non-solution file explains what to drop")]
    public async Task HandleDroppedPath_NonSolution_SetsHint()
    {
        var vm = new MainWindowViewModel(new FakeSelectionService(), Substitute.For<IReportGeneratorService>(),
            Substitute.For<IUpdateService>());

        await vm.HandleDroppedPathAsync("/tmp/readme.md");

        Assert.Equal("Drop a .sln or .slnx file to load it.", vm.StatusMessage);
    }

    [Fact(DisplayName = "Initialize checks for updates quietly")]
    public async Task InitializeAsync_SetsUpdateBanner()
    {
        var updateService = Substitute.For<IUpdateService>();
        var latest = new ReleaseInfo("v99.0.0", "R", new Version(99, 0, 0), "a.zip", "http://example.com/a.zip");
        updateService.GetLatestReleaseAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ReleaseInfo?>(latest));
        updateService.IsUpdateAvailable(Arg.Any<Version>()).Returns(true);
        var vm = new MainWindowViewModel(new FakeSelectionService(), Substitute.For<IReportGeneratorService>(), updateService);

        await vm.InitializeAsync();

        Assert.True(vm.IsUpdateAvailable);
        Assert.Equal("Version v99.0.0 is available.", vm.UpdateBannerText);
        Assert.Null(vm.StatusMessage);
    }
}
