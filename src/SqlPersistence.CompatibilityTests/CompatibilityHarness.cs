using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

// Runs one build of SqlPersistence.CompatibilityHarness as a child process, because two versions of NServiceBus.Persistence.Sql cannot load into one process.
public static class CompatibilityHarness
{
    public const string Current = "Current";

    public static async Task<HarnessRun> Run(string variant, string engine, IEnumerable<string> options, IReadOnlyCollection<HarnessMessage> messages, CancellationToken cancellationToken = default)
    {
        var resultPath = Path.Combine(Path.GetTempPath(), $"SqlPersistence.CompatibilityTests-{Guid.NewGuid():N}.json");
        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(HarnessPath(variant));
        startInfo.ArgumentList.Add("--engine");
        startInfo.ArgumentList.Add(engine);
        startInfo.ArgumentList.Add("--result");
        startInfo.ArgumentList.Add(resultPath);
        foreach (var option in options)
        {
            startInfo.ArgumentList.Add(option);
        }
        foreach (var message in messages)
        {
            startInfo.ArgumentList.Add("--message");
            startInfo.ArgumentList.Add($"{message.Saga}:{message.CorrelationId}:{message.Step}");
        }

        var output = new StringBuilder();
        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => Append(output, e.Data);
        process.ErrorDataReceived += (_, e) => Append(output, e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromMinutes(3), cancellationToken);
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"Harness '{variant}' did not exit within 3 minutes. Output:{Environment.NewLine}{output}");
        }

        await TestContext.Out.WriteLineAsync($"Harness {variant} on {engine} [{string.Join(" ", options)}] {string.Join(", ", messages.Select(m => $"{m.Saga}/{m.Step}"))}: exit {process.ExitCode} in {stopwatch.ElapsedMilliseconds} ms");

        if (process.ExitCode != 0 || !File.Exists(resultPath))
        {
            Assert.Fail($"Harness '{variant}' exited with {process.ExitCode}. Output:{Environment.NewLine}{output}");
        }

        try
        {
            var run = JsonSerializer.Deserialize<HarnessRun>(await File.ReadAllTextAsync(resultPath, cancellationToken));
            run.Output = output.ToString();
            return run;
        }
        finally
        {
            File.Delete(resultPath);
        }
    }

    static void Append(StringBuilder output, string line)
    {
        if (line == null)
        {
            return;
        }

        lock (output)
        {
            output.AppendLine(line);
        }
    }

    static string HarnessPath(string variant)
    {
        var key = $"CompatibilityHarness:{variant}";
        var path = typeof(CompatibilityHarness).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == key).Value;
        if (!File.Exists(path))
        {
            Assert.Fail($"The harness '{variant}' was not built at '{path}'.");
        }
        return path;
    }
}

public record HarnessMessage(string Saga, Guid CorrelationId, string Step);

public class HarnessRun
{
    public string PersistenceAssemblyLocation { get; set; }
    public string PersistenceInformationalVersion { get; set; }
    public string PersistenceFileVersion { get; set; }
    public string NewtonsoftJsonVersion { get; set; }
    public List<MessageResult> Messages { get; set; } = [];
    public string Output { get; set; }

    public MessageResult Single() => Messages.Single();

    public MessageResult For(Guid correlationId) => Messages.Single(message => message.CorrelationId == correlationId);
}

public class MessageResult
{
    public string Saga { get; set; }
    public Guid CorrelationId { get; set; }
    public string Step { get; set; }
    public string Outcome { get; set; }
    public Guid SagaId { get; set; }
    public bool IsNew { get; set; }
    public string ProbeType { get; set; }
    public List<string> VisitsBefore { get; set; } = [];
    public Dictionary<string, string> Values { get; set; } = [];
    public List<string> Mismatches { get; set; } = [];
    public List<string> Exceptions { get; set; } = [];

    public override string ToString() => JsonSerializer.Serialize(this);
}
