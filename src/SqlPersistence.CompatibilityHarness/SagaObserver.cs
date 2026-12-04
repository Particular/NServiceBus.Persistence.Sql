namespace SqlPersistence.CompatibilityHarness;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public static class SagaObserver
{
    static readonly ConcurrentDictionary<string, MessageResult> observations = new();
    static readonly ConcurrentDictionary<string, TaskCompletionSource<MessageResult>> completions = new();

    public static TaskCompletionSource<MessageResult> Expect(string messageId, MessageResult result)
    {
        observations[messageId] = result;
        var completion = new TaskCompletionSource<MessageResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        completions[messageId] = completion;
        return completion;
    }

    public static void Visit<TSagaData>(TSagaData data, string step, string messageId)
        where TSagaData : CompatSagaData, new()
    {
        var result = observations[messageId];
        data.Visits ??= [];
        result.SagaId = data.Id;
        result.ProbeType = data.Probe?.GetType().FullName;
        result.VisitsBefore = [.. data.Visits];

        if (data.Visits.Count == 0)
        {
            result.IsNew = true;
            data.Populate();
        }
        else
        {
            var expected = new TSagaData();
            expected.Populate();
            var actual = data.Describe();
            result.Values = actual;
            result.Mismatches = [.. expected.Describe()
                .Where(pair => !actual.TryGetValue(pair.Key, out var value) || value != pair.Value)
                .Select(pair => $"{pair.Key}: expected '{pair.Value}', actual '{actual.GetValueOrDefault(pair.Key)}'")];
        }

        data.Visits.Add(step);
    }

    public static void Handled(string messageId)
    {
        if (completions.TryRemove(messageId, out var completion))
        {
            var result = observations[messageId];
            result.Outcome = "Handled";
            completion.TrySetResult(result);
        }
    }

    public static void Failed(string messageId, Exception exception)
    {
        if (completions.TryRemove(messageId, out var completion))
        {
            var result = observations[messageId];
            result.Outcome = "Failed";
            for (var current = exception; current != null; current = current.InnerException)
            {
                result.Exceptions.Add($"{current.GetType().FullName}: {current.Message}");
            }
            completion.TrySetResult(result);
        }
    }
}

public sealed class HarnessResult
{
    public string PersistenceAssemblyLocation { get; set; }
    public string PersistenceInformationalVersion { get; set; }
    public string PersistenceFileVersion { get; set; }
    public string NewtonsoftJsonVersion { get; set; }
    public List<MessageResult> Messages { get; set; } = [];
}

public sealed class MessageResult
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
}
