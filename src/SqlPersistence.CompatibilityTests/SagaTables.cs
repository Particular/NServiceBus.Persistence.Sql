using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NUnit.Framework;

// Table names and the prefix must match the [SqlSaga] attributes and TablePrefix in SqlPersistence.CompatibilityHarness.
public class SagaTables(BuildSqlDialect dialect)
{
    const string TablePrefix = "Compat";

    public static readonly Dictionary<string, string> TableSuffixes = new()
    {
        ["Subset"] = "S11_Subset",
        ["HighPrecisionDecimal"] = "S11_HighPrecisionDecimal",
        ["RenamedProperty"] = "S11_RenamedProperty",
        ["NonPublicMember"] = "S11_NonPublicMember",
        ["Initializer"] = "S11_Initializer",
        ["NamingPolicy"] = "S11_NamingPolicy",
        ["StjDiscriminator"] = "S11_StjDiscriminator",
        ["NewtonsoftDiscriminator"] = "S11_NjDiscriminator"
    };

    public void Recreate()
    {
        using var connection = Connect();
        connection.Open();
        foreach (var (saga, tableSuffix) in TableSuffixes)
        {
            var definition = new SagaDefinition(tableSuffix, saga + "Saga", new CorrelationProperty("CorrelationId", CorrelationPropertyType.Guid));
            connection.ExecuteCommand(SagaScriptBuilder.BuildDropScript(definition, dialect), TablePrefix);
            connection.ExecuteCommand(SagaScriptBuilder.BuildCreateScript(definition, dialect), TablePrefix);
        }
    }

    public async Task<StoredRow> Read(string saga, Guid correlationId, CancellationToken cancellationToken = default)
    {
        var tableSuffix = TableSuffixes[saga];
        await using var connection = Connect();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var parameter = command.CreateParameter();
        parameter.ParameterName = "CorrelationId";
        (command.CommandText, parameter.Value) = dialect switch
        {
            BuildSqlDialect.MsSqlServer => ($"select Id, Metadata, Data, Concurrency, PersistenceVersion from [dbo].[{TablePrefix}_{tableSuffix}] where Correlation_CorrelationId = @CorrelationId", correlationId),
            BuildSqlDialect.PostgreSql => ($"select \"Id\", \"Metadata\", \"Data\", \"Concurrency\", \"PersistenceVersion\" from \"public\".\"{TablePrefix}_{tableSuffix}\" where \"Correlation_CorrelationId\" = @CorrelationId", correlationId),
            BuildSqlDialect.MySql => ($"select Id, Metadata, Data, Concurrency, PersistenceVersion from `{TablePrefix}_{tableSuffix}` where Correlation_CorrelationId = @CorrelationId", correlationId.ToString()),
            BuildSqlDialect.Oracle => ($"select Id, Metadata, Data, Concurrency, PersistenceVersion from \"{tableSuffix.ToUpperInvariant()}\" where CORR_CORRELATIONID = :CorrelationId", (object)correlationId.ToString()),
            _ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, null)
        };
        command.Parameters.Add(parameter);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<StoredRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new StoredRow(
                Convert.ToString(reader.GetValue(0)),
                reader.GetString(1),
                reader.GetString(2),
                Convert.ToInt32(reader.GetValue(3)),
                reader.GetString(4)));
        }

        Assert.That(rows, Has.Count.EqualTo(1), $"Expected one {saga} row for correlation {correlationId}.");
        return rows[0];
    }

    DbConnection Connect() => dialect switch
    {
        BuildSqlDialect.MsSqlServer => MsSqlMicrosoftDataClientConnectionBuilder.Build(),
        BuildSqlDialect.PostgreSql => PostgreSqlConnectionBuilder.Build(),
        BuildSqlDialect.MySql => MySqlConnectionBuilder.Build(),
        BuildSqlDialect.Oracle => OracleConnectionBuilder.Build(),
        _ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, null)
    };
}

public record StoredRow(string Id, string Metadata, string Data, int Concurrency, string PersistenceVersion)
{
    public const string SystemTextJson = "SystemTextJson";
    public const string NewtonsoftJson = "NewtonsoftJson";

    public Dictionary<string, string> MetadataValues =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Metadata).ToDictionary(pair => pair.Key, pair => pair.Value.ToString());

    public string DataFormatMarker => MetadataValues.GetValueOrDefault("DataFormat");

    public Dictionary<string, string> MetadataWithoutMarker => MetadataValues.Where(pair => pair.Key != "DataFormat").ToDictionary();

    // The saga data's FormatProbe is 1.0; Newtonsoft.Json writes "1.0" and System.Text.Json writes "1".
    public string WrittenBy
    {
        get
        {
            using var document = JsonDocument.Parse(Data);
            var probe = document.RootElement.EnumerateObject()
                .Single(property => string.Equals(property.Name.Replace("_", ""), "FormatProbe", StringComparison.OrdinalIgnoreCase))
                .Value.GetRawText();
            return probe switch
            {
                "1" => SystemTextJson,
                "1.0" => NewtonsoftJson,
                _ => $"unknown ({probe})"
            };
        }
    }

    public override string ToString() => $"Concurrency={Concurrency} PersistenceVersion={PersistenceVersion} Metadata={Metadata} Data={Data}";
}
