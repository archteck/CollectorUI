using System.Diagnostics;
using CollectorUI.Models;
using System.Text.RegularExpressions;
using Serilog;

namespace CollectorUI.Services;

public static partial class ReportGeneratorService
{
    public static async Task<string> CreateReportAsync(string? solutionPath, List<ProjectModel> testProjects,
        ReportOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= ReportOptions.Default;
        cancellationToken.ThrowIfCancellationRequested();

        // Garantir que o reportgenerator está instalado
        var ensured = await EnsureReportGeneratorInstalledAsync(cancellationToken);
        if (!ensured.success)
        {
            Log.Error("Failed to ensure reportgenerator tool: {Message}", ensured.message);
            return $"Failed to ensure reportgenerator: {ensured.message}";
        }
        Log.Information("CreateReportAsync started for {SolutionPath} with {ProjectCount} test project(s)",
            solutionPath, testProjects.Count);

        //Validate path
        if (!Path.Exists(solutionPath) || !(Path.GetExtension(solutionPath) == ".slnx" || Path.GetExtension(solutionPath) == ".sln"))
        {
            Log.Warning("Invalid Solution Path provided: {SolutionPath}", solutionPath);
            return "Invalid Solution Path";
        }

        // dotnet reads global.json (SDK and test runner) from the working directory.
        var solutionDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath!))!;
        var runnerMode = CoveragePlanner.DetectRunnerMode(solutionPath);
        Log.Information("Test runner mode for {SolutionPath}: {Mode}", solutionPath, runnerMode);

        Log.Information("Building solution {SolutionPath}", solutionPath);
        //build da slnx
        var buildResult = await BuildSolutionAsync(solutionPath!, solutionDir, cancellationToken);
        Log.Debug("Build result for {SolutionPath}: {BuildResult}", solutionPath, buildResult);
        if (!buildResult.StartsWith("Build succeeded", StringComparison.OrdinalIgnoreCase))
        {
            Log.Error("Build failed for {SolutionPath}", solutionPath);
            // Preserve detailed build output to surface the failure reason in the UI
            return buildResult;
        }

        var selectedProjects = testProjects.Where(p => p is { IsTestProject: true, IsSelected: true }).ToList();
        if (selectedProjects.Count == 0)
        {
            Log.Warning("No test projects selected for {SolutionPath}", solutionPath);
            return "No test projects selected.";
        }

        Log.Information("Selected {SelectedCount} test project(s) out of {TotalCount}", selectedProjects.Count,
            testProjects!.Count);

        int successCount = 0;
        var failures = new List<string>();

        foreach (var testProject in selectedProjects)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var projectName = string.IsNullOrWhiteSpace(testProject.Name) ? testProject.FullPath : testProject.Name;

            //include e exclude do que é para in/exc
            var includeList = testProject.GetSelectedNamespaces().ToList();
            var excludeList = testProject.GetUnselectedNamespaces().ToList();

            testProject.ApplyRunnerMode(runnerMode);
            if (testProject.SelectedCoverageTool == CoverageTool.None)
            {
                failures.Add($"{projectName}: {testProject.CoverageSetupError}");
                Log.Warning("No usable coverage tool for {Project}: {Error}", projectName, testProject.CoverageSetupError);
                continue;
            }

            var plan = CoveragePlanner.BuildPlan(testProject.SelectedCoverageTool, testProject.FullPath!, includeList,
                excludeList);
            Log.Debug("Running coverage for project {Project} with {Tool}", projectName, plan.Tool);

            // The previous run's totals are still on disk until coverlet overwrites them.
            var previous = CoverageSummary.TryReadReportSummary(testProject.ReportSummaryPath)
                           ?? CoverageSummary.TryRead(testProject.DefaultCoberturaPath)
                           ?? testProject.Coverage;

            //criar cobertura para cada projecto
            var (success, indexPath, message, coberturaPath) =
                await CreateCoberturaAndReportAsync(testProject, plan, solutionDir, options.ReportTypes,
                    cancellationToken);
            if (success && !string.IsNullOrWhiteSpace(indexPath))
            {
                testProject.CoverageReportIndexPath = indexPath;
                testProject.PreviousCoverage = previous;
                testProject.Coverage = CoverageSummary.TryReadReportSummary(
                                           Path.Combine(Path.GetDirectoryName(indexPath)!, "Summary.json"))
                                       ?? CoverageSummary.TryRead(coberturaPath);
                successCount++;
                Log.Information("Coverage report generated for {Project}: {IndexPath}", projectName, indexPath);
            }
            else
            {
                failures.Add($"{projectName}: {message}");
                Log.Error("Coverage generation failed for {Project}: {Message}", projectName, message);
            }
        }

        await Task.Delay(1, cancellationToken);

        if (successCount == 0)
        {
            var err = failures.FirstOrDefault() ?? "Unknown error";
            Log.Error("Failed to generate coverage reports. First/last error: {Error}", err);
            return $"Failed to generate coverage reports. {err}";
        }

        if (failures.Count > 0)
        {
            Log.Warning("Generated {Success}/{Total} coverage report(s). Some projects failed. Last error: {LastError}",
                successCount, selectedProjects.Count, failures[^1]);
            return
                $"Generated {successCount}/{selectedProjects.Count} coverage report(s). Some projects failed. Last error: {failures[^1]}";
        }

        Log.Information("Coverage reports generated successfully for all {Total} selected projects",
            selectedProjects.Count);
        return "Success";
    }

    private static async Task<string> BuildSolutionAsync(string solutionPath, string workingDirectory,
        CancellationToken cancellationToken)
    {
        Log.Information("Starting dotnet build for {SolutionPath}", solutionPath);

        try
        {
            var result = await RunProcessAsync("dotnet", ["build", solutionPath], cancellationToken, workingDirectory);

            if (result.ExitCode == 0)
            {
                Log.Information("Build succeeded for {SolutionPath}", solutionPath);
                Log.Debug("Build stdout: {Stdout}", result.StdOut);
                return $"Build succeeded:\n{result.StdOut}";
            }

            Log.Error("Build failed for {SolutionPath} with exit code {ExitCode}", solutionPath, result.ExitCode);
            Log.Debug("Build stdout: {Stdout}", result.StdOut);
            Log.Debug("Build stderr: {Stderr}", result.StdErr);
            return $"Build failed:\n{GetFailureDetails(result)}";
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Build cancelled for {SolutionPath}", solutionPath);
            return "Operation canceled.";
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Exception during build for {SolutionPath}", solutionPath);
            return $"Exception during build: {ex.Message}";
        }
    }

    private static async Task<(bool success, string? indexPath, string message, string? coberturaPath)>
        CreateCoberturaAndReportAsync(ProjectModel testProject, CoveragePlan plan, string workingDirectory,
            string reportTypes, CancellationToken cancellationToken)
    {
        var projectPath = testProject.FullPath!;
        Log.Information("Running dotnet test for project {ProjectPath} using {Tool}", projectPath, plan.Tool);

        // Tools other than coverlet.msbuild write into a folder we own; start it empty so the newest file is ours.
        if (plan.Tool != CoverageTool.CoverletMsBuild && Directory.Exists(plan.ResultsDirectory))
        {
            Directory.Delete(plan.ResultsDirectory, recursive: true);
        }

        try
        {
            var testResult = await RunProcessAsync("dotnet", plan.Arguments, cancellationToken, workingDirectory);

            if (testResult.ExitCode != 0)
            {
                Log.Error("dotnet test failed for {ProjectPath} with exit code {ExitCode}", projectPath,
                    testResult.ExitCode);
                Log.Debug("dotnet test stdout: {Stdout}", testResult.StdOut);
                Log.Debug("dotnet test stderr: {Stderr}", testResult.StdErr);
                return (false, null, $"Tests failed:\n{GetFailureDetails(testResult)}", null);
            }

            var output = testResult.StdOut;
            Log.Debug("dotnet test stdout for {ProjectPath}: {Stdout}", projectPath, output);

            string? coberturaPath;
            if (plan.Tool == CoverageTool.CoverletMsBuild)
            {
                coberturaPath = TryExtractCoberturaPath(output, out var extracted) ? extracted : null;
            }
            else
            {
                // Each tool names the file differently; keep a stable copy where the next run looks for it.
                var produced = CoveragePlanner.FindNewestCobertura(plan.ResultsDirectory);
                coberturaPath = null;
                if (produced is not null && testProject.DefaultCoberturaPath is { } stablePath)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(stablePath)!);
                    File.Copy(produced, stablePath, overwrite: true);
                    coberturaPath = stablePath;
                }
            }

            if (coberturaPath is not null)
            {
                Log.Information("Found coverage file for {ProjectPath} at {CoberturaPath}", projectPath, coberturaPath);

                // Executar reportgenerator
                var folderPath = Path.GetDirectoryName(coberturaPath)!;
                var targetDir = Path.Combine(folderPath, "coveragereport");
                var historyDir = Path.Combine(folderPath, "historycoveragereport");

                Log.Information("Generating HTML report for {ProjectPath} to {TargetDir}", projectPath, targetDir);

                var rgArgs = new List<string>
                {
                    $"-reports:{coberturaPath}",
                    $"-targetdir:{targetDir}",
                    $"-historydir:{historyDir}",
                    $"-reporttypes:{reportTypes};JsonSummary"
                };
                if (!string.IsNullOrWhiteSpace(plan.ReportClassFilters))
                {
                    rgArgs.Add($"-classfilters:{plan.ReportClassFilters}");
                }

                var rgResult = await RunProcessAsync("reportgenerator", rgArgs, cancellationToken, workingDirectory);
                var rgOutput = FormatOutput(rgResult);

                Log.Debug("reportgenerator output for {ProjectPath}: {Output}", projectPath, rgOutput);

                var indexPath = Path.Combine(targetDir, "index.html");
                if (rgResult.ExitCode != 0 || !File.Exists(indexPath))
                {
                    Log.Error("reportgenerator failed for {ProjectPath} with exit code {ExitCode}", projectPath,
                        rgResult.ExitCode);
                    return (false, null, $"ReportGenerator failed:\n{GetFailureDetails(rgResult)}", coberturaPath);
                }

                Log.Information("Report generated for {ProjectPath}: {IndexPath}", projectPath, indexPath);
                return (true, indexPath, rgOutput, coberturaPath);
            }

            Log.Warning("Coverage path not found in output for {ProjectPath}", projectPath);
            // Se não encontrarmos o caminho, devolvemos o output original como mensagem
            return (false, null, $"Build succeeded but coverage path not found:\n{output}", null);
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Coverage generation cancelled for {ProjectPath}", projectPath);
            return (false, null, "Operation canceled.", null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Exception during coverage/report generation for {ProjectPath}", projectPath);
            return (false, null, $"Exception during coverage generation: {ex.Message}", null);
        }
    }

    private static async Task<string> RunCommand(string file, string[] args, CancellationToken cancellationToken)
    {
        var result = await RunProcessAsync(file, args, cancellationToken);
        Log.Debug("Command exited with code {ExitCode}", result.ExitCode);

        if (!string.IsNullOrWhiteSpace(result.StdErr))
        {
            Log.Warning("Command produced stderr: {Stderr}", result.StdErr);
        }

        Log.Debug("Command stdout: {Stdout}", result.StdOut);

        return FormatOutput(result);
    }

    internal readonly record struct ProcessResult(int ExitCode, string StdOut, string StdErr);

    /// <summary>
    /// Executa um processo lendo stdout e stderr em paralelo (evita deadlocks quando um dos buffers enche)
    /// e termina a árvore de processos se a operação for cancelada.
    /// </summary>
    private static async Task<ProcessResult> RunProcessAsync(string file, IEnumerable<string> args,
        CancellationToken cancellationToken, string? workingDirectory = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var psi = new ProcessStartInfo
        {
            FileName = file,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // Finds dotnet/reportgenerator when the app's PATH lacks them (opened from Finder, or installed just now).
        ArchTeck.AppKit.Tools.DotnetTools.Prepare(psi);

        Log.Debug("Executing command: {File} {Args}", file, string.Join(" ", psi.ArgumentList));

        using var process = Process.Start(psi)
                            ?? throw new InvalidOperationException($"Failed to start process '{file}'.");

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore race conditions when process exits while cancelling.
            }
        });

        // Ler os dois streams em simultâneo; a leitura termina quando o processo fecha os pipes.
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        return new ProcessResult(process.ExitCode, stdout, stderr);
    }

    private static string FormatOutput(ProcessResult result) =>
        string.IsNullOrWhiteSpace(result.StdErr)
            ? result.StdOut
            : $"{result.StdOut}\nERROR:\n{result.StdErr}";

    /// <summary>
    /// O dotnet build/test escreve os erros de compilação no stdout e não no stderr.
    /// Devolve as linhas de erro (sem duplicados) quando existem; caso contrário o stderr ou o stdout completo.
    /// </summary>
    internal static string GetFailureDetails(ProcessResult result)
    {
        var errorLines = (result.StdOut + "\n" + result.StdErr)
            .Split('\n')
            .Select(l => l.TrimEnd('\r').Trim())
            .Where(l => ErrorLineRegex().IsMatch(l))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (errorLines.Count > 0)
        {
            return string.Join(Environment.NewLine, errorLines);
        }

        return string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
    }

    [GeneratedRegex(@"(:\s*error\s+[A-Z]*\d+\s*:)|(^\s*Failed\s+\S+)|(\[FAIL\])", RegexOptions.IgnoreCase, "en-US")]
    private static partial Regex ErrorLineRegex();

    private static bool TryExtractCoberturaPath(string output, out string path)
    {
        // Procura caminhos absolutos que terminem em coverage.cobertura.xml (Windows e Unix-like)
        var pattern = @"([A-Za-z]:\\[^\r\n]*?coverage\.cobertura\.xml)|(/[^:\r\n]*?/coverage\.cobertura\.xml)";
        var match = Regex.Matches(output, pattern, RegexOptions.IgnoreCase)
            .Cast<Match>()
            .FirstOrDefault(m => m.Success);

        if (match != null && match.Success)
        {
            path = match.Value.Trim();
            return true;
        }

        // Fallback: tentar compor o caminho esperado a partir do output da pasta de TestResults
        // Ex.: .../TestResults/<hash>/coverage.cobertura.xml
        var dirHint = MyRegex().Matches(output)
            .Cast<Match>()
            .Select(m => m.Value)
            .FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(dirHint))
        {
            var possible =
                Path.Combine(
                    dirHint.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar),
                    "coverage.cobertura.xml");
            if (File.Exists(possible))
            {
                path = Path.GetFullPath(possible);
                return true;
            }
        }

        path = string.Empty;
        return false;
    }

    private static async Task<(bool success, string message)> EnsureReportGeneratorInstalledAsync(CancellationToken cancellationToken)
    {
        var listOut = await RunCommand("dotnet", ["tool", "list", "-g"], cancellationToken);
        if (listOut.Contains("dotnet-reportgenerator-globaltool", StringComparison.OrdinalIgnoreCase))
        {
            return (true, "Already installed");
        }

        var installOut = await RunCommand("dotnet", ["tool", "install", "-g", "dotnet-reportgenerator-globaltool"], cancellationToken);

        // Se a instalação falhar, o RunCommand já inclui stderr no retorno
        // Vamos validar instalação novamente para confirmar
        var postCheck = await RunCommand("dotnet", ["tool", "list", "-g"], cancellationToken);
        var ok = postCheck.Contains("dotnet-reportgenerator-globaltool", StringComparison.OrdinalIgnoreCase);
        return (ok, ok ? "Installed" : installOut);
    }

    [GeneratedRegex(@"(TestResults[\\/][^\r\n]+)", RegexOptions.IgnoreCase, "en-US")]
    private static partial Regex MyRegex();
}
