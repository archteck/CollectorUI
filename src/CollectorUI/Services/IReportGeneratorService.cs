using CollectorUI.Models;

namespace CollectorUI.Services;

public interface IReportGeneratorService
{
    Task<string> CreateReportAsync(string? solutionPath, List<ProjectModel> testProjects,
        ReportOptions? options = null, CancellationToken cancellationToken = default);
}