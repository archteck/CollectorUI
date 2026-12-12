using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace CollectorUI.Models;

/// <summary>
/// Totals read from the root element of a Cobertura report (coverage.cobertura.xml).
/// </summary>
public sealed record CoverageSummary(double LineRate, double BranchRate, int LinesCovered, int LinesValid)
{
    public const double GoodThreshold = 0.8;
    public const double WarningThreshold = 0.6;

    public double LinePercent => Math.Round(LineRate * 100, 1);
    public double BranchPercent => Math.Round(BranchRate * 100, 1);

    public static CoverageSummary? TryRead(string? coberturaPath)
    {
        if (string.IsNullOrWhiteSpace(coberturaPath) || !File.Exists(coberturaPath))
        {
            return null;
        }

        try
        {
            var root = XDocument.Load(coberturaPath).Root;
            if (root is null || root.Name.LocalName != "coverage")
            {
                return null;
            }

            return new CoverageSummary(
                ReadDouble(root, "line-rate"),
                ReadDouble(root, "branch-rate"),
                ReadInt(root, "lines-covered"),
                ReadInt(root, "lines-valid"));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads ReportGenerator's Summary.json (JsonSummary report type). Unlike the raw Cobertura totals,
    /// it reflects class filters applied to the report.
    /// </summary>
    public static CoverageSummary? TryReadReportSummary(string? summaryJsonPath)
    {
        if (string.IsNullOrWhiteSpace(summaryJsonPath) || !File.Exists(summaryJsonPath))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(summaryJsonPath));
            if (!doc.RootElement.TryGetProperty("summary", out var summary))
            {
                return null;
            }

            return new CoverageSummary(
                ReadJsonDouble(summary, "linecoverage") / 100,
                ReadJsonDouble(summary, "branchcoverage") / 100,
                (int)ReadJsonDouble(summary, "coveredlines"),
                (int)ReadJsonDouble(summary, "coverablelines"));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static double ReadJsonDouble(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : 0;

    private static double ReadDouble(XElement element, string attribute)
        => double.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 0;

    private static int ReadInt(XElement element, string attribute)
        => int.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 0;
}
