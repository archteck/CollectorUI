using CollectorUI.Models;

namespace CollectorUI.Services;

public class ReportGeneratorServiceWrapper : IReportGeneratorService
{
    public Task<string> CreateReportAsync(string? solutionPath, List<ProjectModel> testProjects,
        ReportOptions? options = null, CancellationToken cancellationToken = default)
        => ReportGeneratorService.CreateReportAsync(solutionPath, testProjects, options, cancellationToken);
}
