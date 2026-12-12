namespace CollectorUI.Services;

public interface ISelectionService
{
    HashSet<string> LoadDeselectedNamespaces(string solutionPath, string projectPath);

    void SaveDeselectedForSolution(string solutionPath, IEnumerable<(string ProjectPath, IEnumerable<string> DeselectedNamespaces)> data);

    void UpsertSolutionReport(string solutionPath);

    IReadOnlyList<string> GetRecentSolutions(int limit = 10);

    void RemoveSolutionRecords(string solutionPath);

    /// <summary>Stores the totals of a coverage run for the trend chart.</summary>
    void AddCoverageRun(string solutionPath, string projectPath, Models.CoverageSummary summary);

    /// <summary>Line coverage (0..1) of the last runs, oldest first.</summary>
    IReadOnlyList<double> GetLineCoverageHistory(string solutionPath, string projectPath, int limit = 20);
}