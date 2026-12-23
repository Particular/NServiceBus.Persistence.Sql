namespace NServiceBus
{
    using System;
    using System.Text;
    using Logging;
    using Newtonsoft.Json;
    using Persistence.Sql;
    using LogManager = LogManager;

    public partial class SqlDialect
    {
        public partial class PostgreSql
        {
            static ILog log = LogManager.GetLogger<PostgreSql>();

            internal override string GetSagaTableName(string tablePrefix, string tableSuffix)
            {
                return $"\"{Schema}\".\"{tablePrefix}{tableSuffix}\"";
            }

            internal override void ValidateJsonSettings(JsonSerializer jsonSerializer)
            {
                if (!IsTypeNameHandlingCorrect(jsonSerializer))
                {
                    throw new SerializationException("PostgreSQL does not guarantee that properties are stored in order. As such, when using any TypeNameHandling other than 'None', then the MetadataPropertyHandling must be set to 'ReadAhead'.");
                }
            }

            static bool IsTypeNameHandlingCorrect(JsonSerializer jsonSerializer)
            {
                if (jsonSerializer.TypeNameHandling == TypeNameHandling.None)
                {
                    return true;
                }
                if (jsonSerializer.MetadataPropertyHandling == MetadataPropertyHandling.ReadAhead)
                {
                    return true;
                }
                return false;
            }

            internal override string BuildSaveCommand(string correlationProperty, string transitionalCorrelationProperty, string tableName)
            {
                var valuesBuilder = new StringBuilder();
                var insertBuilder = new StringBuilder();

                if (correlationProperty != null)
                {
                    insertBuilder.Append($",{Environment.NewLine}    \"Correlation_{correlationProperty}\"");
                    valuesBuilder.Append($",{Environment.NewLine}    @CorrelationId");
                }
                if (transitionalCorrelationProperty != null)
                {
                    insertBuilder.Append($",{Environment.NewLine}    \"Correlation_{transitionalCorrelationProperty}\"");
                    valuesBuilder.Append($",{Environment.NewLine}    @TransitionalCorrelationId");
                }

                return $@"
insert into {tableName}
(
    ""Id"",
    ""Metadata"",
    ""Data"",
    ""PersistenceVersion"",
    ""SagaTypeVersion"",
    ""Concurrency""{insertBuilder}
)
values
(
    @Id,
    @Metadata,
    @Data,
    @PersistenceVersion,
    @SagaTypeVersion,
    1{valuesBuilder}
)";
            }

            internal override string BuildUpdateCommand(string transitionalCorrelationProperty, string tableName)
            {
                // no need to set CorrelationProperty since it is immutable
                var correlationSet = "";
                if (transitionalCorrelationProperty != null)
                {
                    correlationSet = $",{Environment.NewLine}    \"Correlation_{transitionalCorrelationProperty}\" = @TransitionalCorrelationId";
                }

                return $@"
update {tableName}
set
    ""Data"" = @Data,
    ""PersistenceVersion"" = @PersistenceVersion,
    ""SagaTypeVersion"" = @SagaTypeVersion,
    ""Concurrency"" = @Concurrency + 1{correlationSet}
where
    ""Id"" = @Id and ""Concurrency"" = @Concurrency
";
            }

            internal override string BuildUpdateWithMetadataCommand(string transitionalCorrelationProperty, string tableName)
            {
                // no need to set CorrelationProperty since it is immutable
                var correlationSet = "";
                if (transitionalCorrelationProperty != null)
                {
                    correlationSet = $",{Environment.NewLine}    \"Correlation_{transitionalCorrelationProperty}\" = @TransitionalCorrelationId";
                }

                return $@"
update {tableName}
set
    ""Data"" = @Data,
    ""Metadata"" = @Metadata,
    ""PersistenceVersion"" = @PersistenceVersion,
    ""SagaTypeVersion"" = @SagaTypeVersion,
    ""Concurrency"" = @Concurrency + 1{correlationSet}
where
    ""Id"" = @Id and ""Concurrency"" = @Concurrency
";
            }

            internal override string BuildGetBySagaIdCommand(string tableName)
            {
                return $@"
select
    ""Id"",
    ""SagaTypeVersion"",
    ""Concurrency"",
    ""Metadata"",
    ""Data""
from {tableName}
where ""Id"" = @Id
for update
";
            }

            internal override string BuildGetByPropertyCommand(string propertyName, string tableName)
            {
                return $@"
select
    ""Id"",
    ""SagaTypeVersion"",
    ""Concurrency"",
    ""Metadata"",
    ""Data""
from {tableName}
where ""Correlation_{propertyName}"" = @propertyValue
for update
";
            }

            internal override string BuildCompleteCommand(string tableName)
            {
                return $@"
delete from {tableName}
where ""Id"" = @Id and ""Concurrency"" = @Concurrency
";
            }

            internal override Func<string, string> BuildSelectFromCommand(string tableName)
            {
                return whereClause => $@"
select
    ""Id"",
    ""SagaTypeVersion"",
    ""Concurrency"",
    ""Metadata"",
    ""Data""
from {tableName}
where {whereClause}
for update
";
            }
        }
    }
}