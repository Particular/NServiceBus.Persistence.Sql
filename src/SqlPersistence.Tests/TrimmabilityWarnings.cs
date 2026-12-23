namespace NServiceBus.Persistence.Sql.Tests;

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Particular.Approvals;

[TestFixture]
public partial class TrimmabilityWarnings
{
    [Test]
    [CancelAfter(300_000)]
    public async Task ApproveTrimmabilityWarnings(CancellationToken cancellationToken = default)
    {
        var projectPath = Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..",
            "SqlPersistence",
            "SqlPersistence.csproj"));
        var repositoryRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectPath)!, "..", ".."));

        var analysisOutput = Path.Combine(Path.GetTempPath(), "sqlpersistence-trimmability", Guid.NewGuid().ToString("N"));
        try
        {
            var buildOutput = await BuildWithTrimAndAotAnalyzers(projectPath, analysisOutput, cancellationToken);

            Approver.Verify(FormatWarnings(buildOutput, repositoryRoot));
        }
        finally
        {
            try
            {
                Directory.Delete(analysisOutput, recursive: true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }

    static async Task<string> BuildWithTrimAndAotAnalyzers(string projectPath, string analysisOutput, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        // The analyzer messages are localized, so the child process is pinned to en-US
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        startInfo.Environment["VSLANG"] = "1033";
        startInfo.Environment["PreferredUILang"] = "en-US";

        startInfo.ArgumentList.Add("build");
        startInfo.ArgumentList.Add(projectPath);
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("Release");
        startInfo.ArgumentList.Add("--no-dependencies");
        // The analyzers only load when restore also sees this property, so the build cannot use --no-restore
        startInfo.ArgumentList.Add("-p:IsAotCompatible=true");
        startInfo.ArgumentList.Add("-p:TreatWarningsAsErrors=false");
        startInfo.ArgumentList.Add("-p:IsPackable=false");
        // Keeps the compiled output away from the obj and bin folders of the regular build
        startInfo.ArgumentList.Add($"-p:IntermediateOutputPath={Path.Combine(analysisOutput, "obj")}{Path.DirectorySeparatorChar}");
        startInfo.ArgumentList.Add($"-p:OutDir={Path.Combine(analysisOutput, "bin")}{Path.DirectorySeparatorChar}");
        startInfo.ArgumentList.Add("-nodeReuse:false");
        startInfo.ArgumentList.Add("-tl:off");
        startInfo.ArgumentList.Add("-nologo");
        startInfo.ArgumentList.Add("-v:m");

        using var process = Process.Start(startInfo)!;

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        var output = await outputTask;
        var error = await errorTask;

        Assert.That(process.ExitCode, Is.Zero, $"Build failed:{Environment.NewLine}{error}{Environment.NewLine}{output}");

        return output;
    }

    static string FormatWarnings(string buildOutput, string repositoryRoot)
    {
        var rootPrefix = repositoryRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        // MSBuild prints each warning inline and again in its summary, so identical lines, including positions, are collapsed first.
        // Positions are then dropped so that unrelated edits do not change the approved file.
        var warnings = buildOutput.Split('\n')
            .Select(line => ILWarningRegex().Match(line.TrimEnd()))
            .Where(match => match.Success)
            .Select(match => match.Value)
            .Distinct()
            .Select(line => ILWarningRegex().Match(line))
            .Select(match => (
                File: RelativePath(match.Groups["file"].Value, rootPrefix),
                Message: $"{match.Groups["code"].Value}: {match.Groups["message"].Value}"))
            .OrderBy(warning => warning.File, StringComparer.Ordinal)
            .ThenBy(warning => warning.Message, StringComparer.Ordinal)
            .ToList();

        var result = new StringBuilder()
            .AppendLine("The following trimming and AOT warnings are present in NServiceBus.Persistence.Sql.")
            .AppendLine("Changes that make this list longer should not be approved.")
            .AppendLine("-----");

        foreach (var group in warnings.GroupBy(warning => warning.File))
        {
            _ = result.AppendLine().AppendLine(group.Key);
            foreach (var warning in group)
            {
                _ = result.AppendLine($"  {warning.Message}");
            }
        }

        return result.ToString();
    }

    static string RelativePath(string path, string rootPrefix)
    {
        var relativePath = path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ? path[rootPrefix.Length..] : path;
        return relativePath.Replace('\\', '/');
    }

    [GeneratedRegex(@"^(?<file>.+?)\(\d+,\d+\): warning (?<code>IL\d{4}): (?<message>.+?)(?: \[[^\]]+\.csproj\])?$")]
    private static partial Regex ILWarningRegex();
}
