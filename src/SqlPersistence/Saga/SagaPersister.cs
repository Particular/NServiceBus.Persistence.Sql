using System;
using NServiceBus;
using NServiceBus.Extensibility;
using NServiceBus.Sagas;

partial class SagaPersister : ISagaPersister
{
    SagaInfoCache sagaInfoCache;
    SqlDialect sqlDialect;
    SagaTimeoutState timeoutState;

    public SagaPersister(SagaInfoCache sagaInfoCache, SqlDialect sqlDialect, SagaTimeoutState timeoutState = null)
    {
        this.sagaInfoCache = sagaInfoCache;
        this.sqlDialect = sqlDialect;
        this.timeoutState = timeoutState;
    }

    static void AddTransitionalParameter(IContainSagaData sagaData, RuntimeSagaInfo sagaInfo, CommandWrapper command)
    {
        if (!sagaInfo.HasTransitionalCorrelationProperty)
        {
            return;
        }

        //TODO: validate non default for value types if TransitionalAccessor returns null
        var transitionalId = sagaInfo.TransitionalAccessor(sagaData) ?? throw new Exception($"Null transitionalCorrelationProperty is not allowed. SagaDataType: {sagaData.GetType().FullName}.");
        command.AddParameter("TransitionalCorrelationId", transitionalId);
    }

    static int GetConcurrency(ContextBag context)
    {
        if (!context.TryGet("NServiceBus.Persistence.Sql.Concurrency", out int concurrency))
        {
            throw new Exception("Cannot save saga because optimistic concurrency version is missing in the context.");
        }
        return concurrency;
    }

    internal readonly struct Concurrency<TSagaData>(TSagaData data, int version, bool? hasTimeouts = null) where TSagaData : IContainSagaData
    {
        public TSagaData Data { get; } = data;

        public int Version { get; } = version;

        internal bool? HasTimeouts { get; } = hasTimeouts;
    }
}