using NServiceBus.Persistence.Sql;

class SqlSagaTypeData
{
    public string TableSuffix;
    public string CorrelationProperty;
    public string TransitionalCorrelationProperty;
    public SagaDataSerializer NewInstanceSerializer;
}