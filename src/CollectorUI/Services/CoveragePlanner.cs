using System.Text.Json;
using CollectorUI.Models;

namespace CollectorUI.Services;

/// <summary>How <c>dotnet test</c> runs for a solution (.NET 10+ reads this from global.json).</summary>
public enum TestRunnerMode
{
    VSTest,
    MicrosoftTestingPlatform
}

/// <summary>The coverage package a test project references.</summary>
public enum CoverageTool
{
    None,
    CoverletMsBuild,
    CoverletCollector,
    CoverletMtp,
    MicrosoftCodeCoverage
}

/// <summary>The command to run for one test project and where its Cobertura file will be written.</summary>
public sealed record CoveragePlan(
    CoverageTool Tool,
    IReadOnlyList<string> Arguments,
    string ResultsDirectory,
    string? ReportClassFilters);

public static class CoveragePlanner
{
    public const string MtpRunnerName = "Microsoft.Testing.Platform";

    private static readonly Dictionary<string, CoverageTool> s_packages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["coverlet.msbuild"] = CoverageTool.CoverletMsBuild,
        ["coverlet.collector"] = CoverageTool.CoverletCollector,
        ["coverlet.MTP"] = CoverageTool.CoverletMtp,
        ["Microsoft.Testing.Extensions.CodeCoverage"] = CoverageTool.MicrosoftCodeCoverage
    };

    public static CoverageTool FromPackageName(string packageName)
        => s_packages.TryGetValue(packageName, out var tool) ? tool : CoverageTool.None;

    public static string DisplayName(CoverageTool tool) => tool switch
    {
        CoverageTool.CoverletMsBuild => "coverlet.msbuild",
        CoverageTool.CoverletCollector => "coverlet.collector",
        CoverageTool.CoverletMtp => "coverlet.MTP",
        CoverageTool.MicrosoftCodeCoverage => "Microsoft.Testing.Extensions.CodeCoverage",
        _ => "none"
    };

    /// <summary>
    /// Looks for the nearest global.json from the solution folder up. With .NET 10+ SDKs,
    /// <c>"test": { "runner": "Microsoft.Testing.Platform" }</c> switches <c>dotnet test</c> to MTP mode.
    /// </summary>
    public static TestRunnerMode DetectRunnerMode(string? solutionPath)
    {
        var dir = string.IsNullOrWhiteSpace(solutionPath) ? null : Path.GetDirectoryName(Path.GetFullPath(solutionPath));
        while (!string.IsNullOrEmpty(dir))
        {
            var globalJson = Path.Combine(dir, "global.json");
            if (File.Exists(globalJson))
            {
                return ReadRunnerMode(globalJson);
            }

            dir = Path.GetDirectoryName(dir);
        }

        return TestRunnerMode.VSTest;
    }

    internal static TestRunnerMode ReadRunnerMode(string globalJsonPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(globalJsonPath),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.TryGetProperty("test", out var test) &&
                test.ValueKind == JsonValueKind.Object &&
                test.TryGetProperty("runner", out var runner) &&
                string.Equals(runner.GetString(), MtpRunnerName, StringComparison.OrdinalIgnoreCase))
            {
                return TestRunnerMode.MicrosoftTestingPlatform;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable global.json leaves dotnet test in its default mode.
        }

        return TestRunnerMode.VSTest;
    }

    /// <summary>
    /// Picks the coverage package to use for the runner mode, or explains why none can work.
    /// coverlet.msbuild and coverlet.collector rely on VSTest; coverlet.MTP and Microsoft's
    /// CodeCoverage extension need Microsoft.Testing.Platform.
    /// </summary>
    public static CoverageTool ChooseTool(IReadOnlySet<CoverageTool> available, TestRunnerMode mode, out string? error)
    {
        error = null;
        CoverageTool[] preferred = mode == TestRunnerMode.MicrosoftTestingPlatform
            ? [CoverageTool.CoverletMtp, CoverageTool.MicrosoftCodeCoverage]
            : [CoverageTool.CoverletMsBuild, CoverageTool.CoverletCollector];

        foreach (var tool in preferred)
        {
            if (available.Contains(tool))
            {
                return tool;
            }
        }

        var hasVsTestTool = available.Contains(CoverageTool.CoverletMsBuild) ||
                            available.Contains(CoverageTool.CoverletCollector);
        var hasMtpTool = available.Contains(CoverageTool.CoverletMtp) ||
                         available.Contains(CoverageTool.MicrosoftCodeCoverage);

        if (mode == TestRunnerMode.MicrosoftTestingPlatform)
        {
            error = hasVsTestTool
                ? "This solution runs tests on Microsoft.Testing.Platform (global.json), where coverlet.msbuild and " +
                  "coverlet.collector don't work. Add coverlet.MTP or Microsoft.Testing.Extensions.CodeCoverage to the test project."
                : "No coverage package found. Add coverlet.MTP or Microsoft.Testing.Extensions.CodeCoverage to the test project.";
        }
        else
        {
            error = hasMtpTool
                ? "This project uses a Microsoft.Testing.Platform coverage package, but dotnet test runs in VSTest mode. " +
                  "Add \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } to global.json, or use coverlet.msbuild."
                : "No coverage package found. Add coverlet.msbuild or coverlet.collector to the test project.";
        }

        return CoverageTool.None;
    }

    /// <summary>Builds the dotnet test arguments for the chosen tool.</summary>
    /// <param name="includeNamespaces">Namespaces to keep (empty = all).</param>
    /// <param name="excludeNamespaces">Namespaces to drop.</param>
    public static CoveragePlan BuildPlan(
        CoverageTool tool,
        string projectPath,
        IReadOnlyCollection<string> includeNamespaces,
        IReadOnlyCollection<string> excludeNamespaces)
    {
        var projectDir = Path.GetDirectoryName(projectPath) ?? ".";
        var resultsDir = Path.Combine(projectDir, "TestResults", "collectorui");
        var coverletInclude = string.Join(',', includeNamespaces.Select(n => $"[*]{n}.*"));
        var coverletExclude = string.Join(',', excludeNamespaces.Select(n => $"[*]{n}.*"));

        switch (tool)
        {
            case CoverageTool.CoverletMsBuild:
            {
                // Forces VSTest so the coverlet MSBuild targets run.
                var args = new List<string>
                {
                    "test", projectPath, "--no-build",
                    "-p:TestingPlatformDotnetTestSupport=false",
                    "-p:UseMicrosoftTestingPlatformRunner=false",
                    "/p:CollectCoverage=true",
                    "/p:CoverletOutputFormat=cobertura",
                    "/p:CoverletOutput=./TestResults/"
                };
                if (coverletInclude.Length > 0)
                {
                    args.Add($"/p:Include=\"{coverletInclude}\"");
                }

                if (coverletExclude.Length > 0)
                {
                    args.Add($"/p:Exclude=\"{coverletExclude}\"");
                }

                return new CoveragePlan(tool, args, Path.Combine(projectDir, "TestResults"), null);
            }

            case CoverageTool.CoverletCollector:
            {
                var args = new List<string>
                {
                    "test", projectPath, "--no-build",
                    "--collect", "XPlat Code Coverage",
                    "--results-directory", resultsDir,
                    "--",
                    "DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=cobertura"
                };
                if (coverletInclude.Length > 0)
                {
                    args.Add($"DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include={coverletInclude}");
                }

                if (coverletExclude.Length > 0)
                {
                    args.Add($"DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Exclude={coverletExclude}");
                }

                return new CoveragePlan(tool, args, resultsDir, null);
            }

            case CoverageTool.CoverletMtp:
            {
                var args = new List<string>
                {
                    "test", "--project", projectPath, "--no-build",
                    "--results-directory", resultsDir,
                    "--coverlet", "--coverlet-output-format", "cobertura"
                };
                foreach (var ns in includeNamespaces)
                {
                    args.Add("--coverlet-include");
                    args.Add($"[*]{ns}.*");
                }

                foreach (var ns in excludeNamespaces)
                {
                    args.Add("--coverlet-exclude");
                    args.Add($"[*]{ns}.*");
                }

                return new CoveragePlan(tool, args, resultsDir, null);
            }

            case CoverageTool.MicrosoftCodeCoverage:
            {
                var args = new List<string>
                {
                    "test", "--project", projectPath, "--no-build",
                    "--results-directory", resultsDir,
                    "--coverage", "--coverage-output-format", "cobertura"
                };

                // Microsoft's collector filters by module/function in a settings file; filtering the
                // report by class in ReportGenerator gives the same namespace selection.
                return new CoveragePlan(tool, args, resultsDir, BuildClassFilters(includeNamespaces, excludeNamespaces));
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(tool), tool, "No coverage tool selected.");
        }
    }

    internal static string? BuildClassFilters(IReadOnlyCollection<string> include, IReadOnlyCollection<string> exclude)
    {
        var filters = include.Select(n => $"+{n}.*").Concat(exclude.Select(n => $"-{n}.*")).ToList();
        return filters.Count == 0 ? null : string.Join(';', filters);
    }

    /// <summary>Newest Cobertura file written under the folder (names differ per tool).</summary>
    public static string? FindNewestCobertura(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        return Directory.EnumerateFiles(directory, "*.xml", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f).Contains("cobertura", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }
}
