namespace NServiceBus.PersistenceTesting;

using NServiceBus.Persistence.Sql;

record SqlTestVariant(DatabaseEngine DatabaseEngine,
    TransactionMode TransactionMode,
    OutboxLockMode OutboxLockMode,
    SagaDataSerializer NewSagaInstanceSerializer = SagaDataSerializer.Default)
{
    public override string ToString() => NewSagaInstanceSerializer == SagaDataSerializer.Default
        ? $"{DatabaseEngine}-{TransactionMode}-{OutboxLockMode}"
        : $"{DatabaseEngine}-{TransactionMode}-{OutboxLockMode}-{NewSagaInstanceSerializer}";
}