using CollectorUI.Services;
using Xunit;

namespace CollectorUI.Tests;

public sealed class ReportGeneratorServiceFailureDetailsTests
{
    [Fact(DisplayName = "Build errors written to stdout are surfaced without duplicates")]
    public void GetFailureDetails_StdoutCompilerErrors_ReturnsDistinctErrorLines()
    {
        var stdout = """
                     Determining projects to restore...
                     /src/App/Foo.cs(10,5): error CS1002: ; expected [/src/App/App.csproj]
                     /src/App/Foo.cs(10,5): error CS1002: ; expected [/src/App/App.csproj]
                     Build FAILED.
                     """;

        var details = ReportGeneratorService.GetFailureDetails(
            new ReportGeneratorService.ProcessResult(1, stdout, string.Empty));

        Assert.Equal("/src/App/Foo.cs(10,5): error CS1002: ; expected [/src/App/App.csproj]", details);
    }

    [Fact(DisplayName = "Falls back to stderr when no error lines are found")]
    public void GetFailureDetails_NoErrorLines_ReturnsStderr()
    {
        var details = ReportGeneratorService.GetFailureDetails(
            new ReportGeneratorService.ProcessResult(1, "some output", "fatal problem"));

        Assert.Equal("fatal problem", details);
    }

    [Fact(DisplayName = "Falls back to stdout when stderr is empty and no error lines are found")]
    public void GetFailureDetails_NoErrorLinesAndNoStderr_ReturnsStdout()
    {
        var details = ReportGeneratorService.GetFailureDetails(
            new ReportGeneratorService.ProcessResult(1, "some output", string.Empty));

        Assert.Equal("some output", details);
    }

    [Fact(DisplayName = "Failed test names are surfaced")]
    public void GetFailureDetails_FailedTests_ReturnsFailedLines()
    {
        var stdout = """
                     Starting test execution, please wait...
                       Failed MyTests.Calculator_Adds [12 ms]
                       Passed MyTests.Calculator_Subtracts [1 ms]
                     """;

        var details = ReportGeneratorService.GetFailureDetails(
            new ReportGeneratorService.ProcessResult(1, stdout, string.Empty));

        Assert.Equal("Failed MyTests.Calculator_Adds [12 ms]", details);
    }
}
