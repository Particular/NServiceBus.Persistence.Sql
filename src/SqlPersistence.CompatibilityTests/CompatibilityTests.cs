using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NUnit.Framework;
using static CompatibilityHarness;

// Shares saga tables between this repository's persister and the released 9.0.8 and 9.1.1 packages.
public abstract class CompatibilityTests(BuildSqlDialect dialect, string engine)
{
    protected const string NewtonsoftRead = "System.Int64";
    protected const string SystemTextJsonRead = "System.Text.Json.JsonElement";

    protected static readonly string[] Stj = ["--stj"];
    protected static readonly string[] NoOptions = [];
    static readonly string[] CustomNewtonsoftSettings = ["--nj-settings-custom"];
    static readonly string[] StjWithCustomNewtonsoftSettings = ["--stj", "--nj-settings-custom"];

    public static readonly string[] ReleasedVersions = ["9.0.8", "9.1.1"];

    protected readonly SagaTables tables = new(dialect);

    [OneTimeSetUp]
    public void RecreateTables() => tables.Recreate();

    [TestCaseSource(nameof(ReleasedVersions))]
    public async Task Released_version_reads_and_updates_a_System_Text_Json_row(string releasedVersion)
    {
        var correlationId = Guid.NewGuid();

        var insert = await Run(Current, Stj, [Message("Subset", correlationId, "insert")]);
        AssertCurrentVersion(insert);
        Assert.That(insert.Single().IsNew, Is.True, insert.Single().ToString());
        var inserted = await tables.Read("Subset", correlationId);
        Assert.Multiple(() =>
        {
            Assert.That(inserted.Concurrency, Is.EqualTo(1), inserted.ToString());
            Assert.That(inserted.DataFormatMarker, Is.EqualTo("SystemTextJson:1"), inserted.ToString());
            Assert.That(inserted.WrittenBy, Is.EqualTo(StoredRow.SystemTextJson), inserted.ToString());
            Assert.That(inserted.PersistenceVersion, Is.EqualTo(insert.PersistenceFileVersion), inserted.ToString());
            Assert.That(inserted.MetadataValues.Keys, Is.EquivalentTo(new[] { "OriginalMessageId", "Originator", "DataFormat" }), inserted.ToString());
        });

        var released = await Run(releasedVersion, NoOptions, [Message("Subset", correlationId, "released")]);
        AssertReleasedVersion(released, releasedVersion);
        AssertHandled(released.Single(), NewtonsoftRead, "insert");
        var afterReleased = await tables.Read("Subset", correlationId);
        Assert.Multiple(() =>
        {
            Assert.That(afterReleased.Concurrency, Is.EqualTo(2), afterReleased.ToString());
            Assert.That(afterReleased.Metadata, Is.EqualTo(inserted.Metadata), "The released version must not touch Metadata.");
            Assert.That(afterReleased.MetadataValues, Is.EqualTo(inserted.MetadataValues));
            Assert.That(afterReleased.DataFormatMarker, Is.EqualTo("SystemTextJson:1"), "The stamp must stay at 1 and so no longer match Concurrency.");
            Assert.That(afterReleased.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterReleased.ToString());
            Assert.That(afterReleased.PersistenceVersion, Is.EqualTo(released.PersistenceFileVersion), afterReleased.ToString());
        });

        var current = await Run(Current, Stj, [Message("Subset", correlationId, "current")]);
        AssertHandled(current.Single(), NewtonsoftRead, "insert", "released");
        var afterCurrent = await tables.Read("Subset", correlationId);
        await TestContext.Out.WriteLineAsync($"Inserted by {insert.PersistenceInformationalVersion}: {inserted}");
        await TestContext.Out.WriteLineAsync($"Updated by {released.PersistenceInformationalVersion}: {afterReleased}");
        await TestContext.Out.WriteLineAsync($"Updated by {current.PersistenceInformationalVersion}: {afterCurrent}");
        Assert.Multiple(() =>
        {
            Assert.That(afterCurrent.Concurrency, Is.EqualTo(3), afterCurrent.ToString());
            Assert.That(afterCurrent.Metadata, Is.EqualTo(inserted.Metadata), "A Newtonsoft.Json update must not touch Metadata.");
            Assert.That(afterCurrent.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterCurrent.ToString());
            Assert.That(afterCurrent.PersistenceVersion, Is.EqualTo(current.PersistenceFileVersion), afterCurrent.ToString());
        });
    }

    [TestCaseSource(nameof(ReleasedVersions))]
    public async Task Alternating_updates_convert_a_System_Text_Json_row_once(string releasedVersion)
    {
        var correlationId = Guid.NewGuid();

        await Run(Current, Stj, [Message("Subset", correlationId, "insert")]);
        var inserted = await tables.Read("Subset", correlationId);

        var currentStj = await Run(Current, Stj, [Message("Subset", correlationId, "current-1")]);
        AssertHandled(currentStj.Single(), SystemTextJsonRead, "insert");
        var afterCurrentStj = await tables.Read("Subset", correlationId);
        Assert.Multiple(() =>
        {
            Assert.That(afterCurrentStj.Concurrency, Is.EqualTo(2), afterCurrentStj.ToString());
            Assert.That(afterCurrentStj.DataFormatMarker, Is.EqualTo("SystemTextJson:2"), afterCurrentStj.ToString());
            Assert.That(afterCurrentStj.MetadataWithoutMarker, Is.EqualTo(inserted.MetadataWithoutMarker));
            Assert.That(afterCurrentStj.WrittenBy, Is.EqualTo(StoredRow.SystemTextJson), afterCurrentStj.ToString());
        });

        var steps = new List<string> { "insert", "current-1" };
        for (var round = 1; round <= 2; round++)
        {
            var releasedStep = $"released-{round}";
            var released = await Run(releasedVersion, NoOptions, [Message("Subset", correlationId, releasedStep)]);
            AssertHandled(released.Single(), NewtonsoftRead, [.. steps]);
            steps.Add(releasedStep);
            var afterReleased = await tables.Read("Subset", correlationId);
            Assert.Multiple(() =>
            {
                Assert.That(afterReleased.Concurrency, Is.EqualTo(steps.Count), afterReleased.ToString());
                Assert.That(afterReleased.Metadata, Is.EqualTo(afterCurrentStj.Metadata), "The released version must not touch Metadata.");
                Assert.That(afterReleased.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterReleased.ToString());
            });

            var currentStep = $"current-{round + 1}";
            var current = await Run(Current, Stj, [Message("Subset", correlationId, currentStep)]);
            AssertHandled(current.Single(), NewtonsoftRead, [.. steps]);
            steps.Add(currentStep);
            var afterCurrent = await tables.Read("Subset", correlationId);
            Assert.Multiple(() =>
            {
                Assert.That(afterCurrent.Concurrency, Is.EqualTo(steps.Count), afterCurrent.ToString());
                Assert.That(afterCurrent.Metadata, Is.EqualTo(afterCurrentStj.Metadata), "A Newtonsoft.Json update must not touch Metadata.");
                Assert.That(afterCurrent.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterCurrent.ToString());
            });
        }
    }

    [TestCaseSource(nameof(ReleasedVersions))]
    public async Task Rows_inserted_by_the_released_version_stay_Newtonsoft(string releasedVersion)
    {
        var correlationId = Guid.NewGuid();

        var insert = await Run(releasedVersion, NoOptions, [Message("Subset", correlationId, "insert")]);
        AssertReleasedVersion(insert, releasedVersion);
        var inserted = await tables.Read("Subset", correlationId);
        Assert.Multiple(() =>
        {
            Assert.That(inserted.Concurrency, Is.EqualTo(1), inserted.ToString());
            Assert.That(inserted.MetadataValues.Keys, Is.EquivalentTo(new[] { "OriginalMessageId", "Originator" }), inserted.ToString());
            Assert.That(inserted.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), inserted.ToString());
        });

        var steps = new List<string> { "insert" };
        for (var round = 1; round <= 2; round++)
        {
            var currentStep = $"current-{round}";
            var current = await Run(Current, Stj, [Message("Subset", correlationId, currentStep)]);
            AssertHandled(current.Single(), NewtonsoftRead, [.. steps]);
            steps.Add(currentStep);
            var afterCurrent = await tables.Read("Subset", correlationId);
            Assert.Multiple(() =>
            {
                Assert.That(afterCurrent.Concurrency, Is.EqualTo(steps.Count), afterCurrent.ToString());
                Assert.That(afterCurrent.Metadata, Is.EqualTo(inserted.Metadata), "A Newtonsoft.Json update must not touch Metadata.");
                Assert.That(afterCurrent.MetadataValues, Is.EqualTo(inserted.MetadataValues));
                Assert.That(afterCurrent.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterCurrent.ToString());
            });

            var releasedStep = $"released-{round}";
            var released = await Run(releasedVersion, NoOptions, [Message("Subset", correlationId, releasedStep)]);
            AssertHandled(released.Single(), NewtonsoftRead, [.. steps]);
            steps.Add(releasedStep);
            var afterReleased = await tables.Read("Subset", correlationId);
            Assert.Multiple(() =>
            {
                Assert.That(afterReleased.Concurrency, Is.EqualTo(steps.Count), afterReleased.ToString());
                Assert.That(afterReleased.Metadata, Is.EqualTo(inserted.Metadata));
                Assert.That(afterReleased.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterReleased.ToString());
            });
        }
    }

    [TestCaseSource(nameof(ReleasedVersions))]
    public async Task Released_version_reading_shapes_outside_the_subset(string releasedVersion)
    {
        var renamed = Guid.NewGuid();
        var nonPublic = Guid.NewGuid();
        var initializer = Guid.NewGuid();
        var stjDiscriminator = Guid.NewGuid();
        var snakeCase = Guid.NewGuid();
        var camelCase = Guid.NewGuid();

        await Run(Current, Stj, [
            Message("RenamedProperty", renamed, "insert"),
            Message("NonPublicMember", nonPublic, "insert"),
            Message("Initializer", initializer, "insert"),
            Message("StjDiscriminator", stjDiscriminator, "insert")
        ]);
        await Run(Current, ["--stj", "--stj-naming", "snake"], [Message("NamingPolicy", snakeCase, "insert")]);
        await Run(Current, ["--stj", "--stj-naming", "camel"], [Message("NamingPolicy", camelCase, "insert")]);

        var rowsBefore = new Dictionary<Guid, StoredRow>
        {
            [renamed] = await tables.Read("RenamedProperty", renamed),
            [nonPublic] = await tables.Read("NonPublicMember", nonPublic),
            [initializer] = await tables.Read("Initializer", initializer),
            [stjDiscriminator] = await tables.Read("StjDiscriminator", stjDiscriminator),
            [snakeCase] = await tables.Read("NamingPolicy", snakeCase),
            [camelCase] = await tables.Read("NamingPolicy", camelCase)
        };
        Assert.That(rowsBefore.Values.Select(row => row.DataFormatMarker), Is.All.EqualTo("SystemTextJson:1"));

        var released = await Run(releasedVersion, NoOptions, [
            Message("RenamedProperty", renamed, "released"),
            Message("NonPublicMember", nonPublic, "released"),
            Message("Initializer", initializer, "released"),
            Message("StjDiscriminator", stjDiscriminator, "released"),
            Message("NamingPolicy", snakeCase, "released"),
            Message("NamingPolicy", camelCase, "released")
        ]);

        foreach (var message in released.Messages)
        {
            await TestContext.Out.WriteLineAsync($"{releasedVersion} {engine} {message.Saga} {message.CorrelationId}: {message}");
        }

        Assert.Multiple(() =>
        {
            AssertLoss(released.For(renamed), "Value: expected 'renamed', actual '<null>'");
            AssertLoss(released.For(nonPublic), "Hidden: expected 'hidden', actual '<null>'");
            AssertLoss(released.For(initializer),
                "WithInitializer: expected '0', actual '5'",
                "WithStringInitializer: expected '<null>', actual 'initial'");
            AssertLoss(released.For(snakeCase),
                "MultiWordValue: expected 'words', actual '<null>'",
                "AnotherNumber: expected '17', actual '0'");
            AssertLoss(released.For(camelCase));
            AssertFailure(released.For(stjDiscriminator),
                "NServiceBus.Persistence.Sql.SerializationException",
                "Newtonsoft.Json.JsonSerializationException: Could not create an instance of type SqlPersistence.CompatibilityHarness.Shape. Type is an interface or abstract class and cannot be instantiated.");
        });

        foreach (var correlationId in new[] { renamed, nonPublic, initializer, snakeCase, camelCase })
        {
            var message = released.For(correlationId);
            var row = await tables.Read(message.Saga, correlationId);
            Assert.Multiple(() =>
            {
                Assert.That(row.Concurrency, Is.EqualTo(2), row.ToString());
                Assert.That(row.Metadata, Is.EqualTo(rowsBefore[correlationId].Metadata));
                Assert.That(row.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), row.ToString());
            });
        }

        var failedRow = await tables.Read("StjDiscriminator", stjDiscriminator);
        Assert.That(failedRow, Is.EqualTo(rowsBefore[stjDiscriminator]), "A failed load must leave the row unchanged.");
    }

    [TestCaseSource(nameof(ReleasedVersions))]
    public async Task Released_version_with_custom_JsonSettings_reads_polymorphic_rows(string releasedVersion)
    {
        var newtonsoftDiscriminator = Guid.NewGuid();
        var stjDiscriminator = Guid.NewGuid();

        await Run(Current, StjWithCustomNewtonsoftSettings, [
            Message("NewtonsoftDiscriminator", newtonsoftDiscriminator, "insert"),
            Message("StjDiscriminator", stjDiscriminator, "insert")
        ]);
        var inserted = await tables.Read("NewtonsoftDiscriminator", newtonsoftDiscriminator);
        var stjInserted = await tables.Read("StjDiscriminator", stjDiscriminator);
        Assert.Multiple(() =>
        {
            Assert.That(inserted.DataFormatMarker, Is.EqualTo("SystemTextJson:1"), inserted.ToString());
            Assert.That(inserted.Data, Does.Contain("SqlPersistence.CompatibilityHarness.Dog, SqlPersistence.CompatibilityHarness"), inserted.ToString());
            Assert.That(stjInserted.DataFormatMarker, Is.EqualTo("SystemTextJson:1"), stjInserted.ToString());
        });

        var released = await Run(releasedVersion, CustomNewtonsoftSettings, [
            Message("NewtonsoftDiscriminator", newtonsoftDiscriminator, "released"),
            Message("StjDiscriminator", stjDiscriminator, "released")
        ]);
        foreach (var message in released.Messages)
        {
            await TestContext.Out.WriteLineAsync($"{releasedVersion} {engine} {message.Saga} {message.CorrelationId}: {message}");
        }

        Assert.Multiple(() =>
        {
            AssertHandled(released.For(newtonsoftDiscriminator), NewtonsoftRead, "insert");
            AssertFailure(released.For(stjDiscriminator),
                "NServiceBus.Persistence.Sql.SerializationException",
                "Newtonsoft.Json.JsonSerializationException: Type specified in JSON 'circle' was not resolved.");
        });
        var afterReleased = await tables.Read("NewtonsoftDiscriminator", newtonsoftDiscriminator);
        var stjAfterReleased = await tables.Read("StjDiscriminator", stjDiscriminator);
        Assert.Multiple(() =>
        {
            Assert.That(afterReleased.Concurrency, Is.EqualTo(2), afterReleased.ToString());
            Assert.That(afterReleased.Metadata, Is.EqualTo(inserted.Metadata));
            Assert.That(afterReleased.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterReleased.ToString());
            Assert.That(stjAfterReleased, Is.EqualTo(stjInserted), "A failed load must leave the row unchanged.");
        });

        var current = await Run(Current, StjWithCustomNewtonsoftSettings, [Message("NewtonsoftDiscriminator", newtonsoftDiscriminator, "current")]);
        AssertHandled(current.Single(), NewtonsoftRead, "insert", "released");
        var afterCurrent = await tables.Read("NewtonsoftDiscriminator", newtonsoftDiscriminator);
        Assert.Multiple(() =>
        {
            Assert.That(afterCurrent.Concurrency, Is.EqualTo(3), afterCurrent.ToString());
            Assert.That(afterCurrent.Metadata, Is.EqualTo(inserted.Metadata), "A Newtonsoft.Json update must not touch Metadata.");
            Assert.That(afterCurrent.WrittenBy, Is.EqualTo(StoredRow.NewtonsoftJson), afterCurrent.ToString());
            Assert.That(afterCurrent.Data, Does.Contain("SqlPersistence.CompatibilityHarness.Dog, SqlPersistence.CompatibilityHarness"), afterCurrent.ToString());
        });
    }

    protected async Task<HarnessRun> Run(string variant, IEnumerable<string> options, HarnessMessage[] messages, CancellationToken cancellationToken = default)
    {
        var run = await CompatibilityHarness.Run(variant, engine, options, messages, cancellationToken);
        Assert.That(run.Messages.Select(message => message.Outcome), Is.All.AnyOf("Handled", "Failed"), run.Output);
        return run;
    }

    protected static HarnessMessage Message(string saga, Guid correlationId, string step) => new(saga, correlationId, step);

    static void AssertCurrentVersion(HarnessRun run) =>
        Assert.That(ReleasedVersions.Any(version => run.PersistenceInformationalVersion.StartsWith(version + "+", StringComparison.Ordinal)), Is.False, run.PersistenceInformationalVersion);

    static void AssertReleasedVersion(HarnessRun run, string releasedVersion) => Assert.Multiple(() =>
    {
        Assert.That(run.PersistenceInformationalVersion, Does.StartWith(releasedVersion + "+"));
        Assert.That(run.PersistenceFileVersion, Is.EqualTo(releasedVersion + ".0"));
    });

    static void AssertHandled(MessageResult result, string probeType, params string[] visitsBefore) => Assert.Multiple(() =>
    {
        Assert.That(result.Outcome, Is.EqualTo("Handled"), result.ToString());
        Assert.That(result.IsNew, Is.False, result.ToString());
        Assert.That(result.ProbeType, Is.EqualTo(probeType), "The probe type shows which serializer read the row. " + result);
        Assert.That(result.Mismatches, Is.Empty, result.ToString());
        Assert.That(result.VisitsBefore, Is.EqualTo(visitsBefore), result.ToString());
    });

    static void AssertLoss(MessageResult result, params string[] mismatches)
    {
        Assert.That(result.Outcome, Is.EqualTo("Handled"), result.ToString());
        Assert.That(result.ProbeType, Is.EqualTo(NewtonsoftRead), result.ToString());
        Assert.That(result.VisitsBefore, Is.EqualTo(new[] { "insert" }), result.ToString());
        Assert.That(result.Mismatches, Is.EqualTo(mismatches), result.ToString());
    }

    static void AssertFailure(MessageResult result, params string[] exceptionPrefixes)
    {
        Assert.That(result.Outcome, Is.EqualTo("Failed"), result.ToString());
        Assert.That(result.Exceptions, Has.Count.EqualTo(exceptionPrefixes.Length), result.ToString());
        for (var i = 0; i < Math.Min(result.Exceptions.Count, exceptionPrefixes.Length); i++)
        {
            Assert.That(result.Exceptions[i], Does.StartWith(exceptionPrefixes[i]), result.ToString());
        }
    }
}

[SqlServerTest]
public class SqlServerCompatibilityTests() : CompatibilityTests(BuildSqlDialect.MsSqlServer, "SqlServer");

[PostgreSqlTest]
public class PostgreSqlCompatibilityTests() : CompatibilityTests(BuildSqlDialect.PostgreSql, "PostgreSql");

[MySqlTest]
public class MySqlCompatibilityTests() : CompatibilityTests(BuildSqlDialect.MySql, "MySql")
{
    // Characterizes the MySQL json column, which stores numbers as double, for rows written by every serializer and version.
    [TestCaseSource(nameof(ReleasedVersions))]
    public async Task Json_column_reduces_a_high_precision_decimal_to_double_precision_for_every_writer(string releasedVersion)
    {
        var systemTextJson = Guid.NewGuid();
        var currentNewtonsoft = Guid.NewGuid();
        var released = Guid.NewGuid();

        await Run(Current, Stj, [Message("HighPrecisionDecimal", systemTextJson, "insert")]);
        await Run(Current, NoOptions, [Message("HighPrecisionDecimal", currentNewtonsoft, "insert")]);
        await Run(releasedVersion, NoOptions, [Message("HighPrecisionDecimal", released, "insert")]);

        var writers = new Dictionary<Guid, string>
        {
            [systemTextJson] = StoredRow.SystemTextJson,
            [currentNewtonsoft] = StoredRow.NewtonsoftJson,
            [released] = StoredRow.NewtonsoftJson
        };
        foreach (var (correlationId, writtenBy) in writers)
        {
            var row = await tables.Read("HighPrecisionDecimal", correlationId);
            await TestContext.Out.WriteLineAsync($"{writtenBy}: {row}");
            Assert.Multiple(() =>
            {
                Assert.That(row.WrittenBy, Is.EqualTo(writtenBy), row.ToString());
                Assert.That(row.Data, Does.Contain("\"Value\": 1.2345678901234567e19"), row.ToString());
            });
        }

        var read = await Run(Current, Stj, [.. writers.Keys.Select(correlationId => Message("HighPrecisionDecimal", correlationId, "read"))]);
        Assert.That(read.Messages.Select(message => message.Mismatches),
            Is.All.EqualTo(new[] { "Value: expected '12345678901234567890.123456789', actual '12345678901234567000'" }),
            string.Join(Environment.NewLine, read.Messages));
    }
}

[OracleTest]
public class OracleCompatibilityTests() : CompatibilityTests(BuildSqlDialect.Oracle, "Oracle");
