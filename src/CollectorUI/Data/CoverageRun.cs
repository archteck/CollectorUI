namespace CollectorUI.Data;

/// <summary>Totals of one coverage run of a test project, kept to draw the trend per solution.</summary>
public class CoverageRun
{
    public int Id { get; set; }

    public string SolutionPath { get; set; } = default!;

    public string ProjectPath { get; set; } = default!;

    public DateTime GeneratedAt { get; set; }

    public double LineRate { get; set; }

    public double BranchRate { get; set; }

    public int LinesCovered { get; set; }

    public int LinesValid { get; set; }
}
