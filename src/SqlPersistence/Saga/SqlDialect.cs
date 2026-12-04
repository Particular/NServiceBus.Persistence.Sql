namespace NServiceBus
{
    using System;

    public partial class SqlDialect
    {
        internal abstract string GetSagaTableName(string tablePrefix, string tableSuffix);

        internal abstract Func<string, string> BuildSelectFromCommand(string tableName);

        internal abstract string BuildCompleteCommand(string tableName);

        internal abstract string BuildGetBySagaIdCommand(string tableName);

        internal abstract string BuildSaveCommand(string correlationProperty, string transitionalCorrelationProperty, string tableName);

        internal abstract string BuildGetByPropertyCommand(string correlationProperty, string tableName);

        internal abstract string BuildUpdateCommand(string transitionalCorrelationProperty, string tableName);

        internal abstract string BuildUpdateWithMetadataCommand(string transitionalCorrelationProperty, string tableName);

        internal const int InitialConcurrency = 1;

        internal virtual object BuildSagaData(CommandWrapper command, RuntimeSagaInfo sagaInfo, IContainSagaData sagaData, SagaDataFormat format)
        {
            return sagaInfo.Serialize(sagaData, format);
        }

        internal virtual void ValidateJsonSettings(Newtonsoft.Json.JsonSerializer jsonSerializer)
        {

        }
    }
}