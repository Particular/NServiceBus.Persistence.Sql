using NServiceBus.Persistence.Sql.ScriptBuilder;

interface ISagaScriptWriter
{
    void Initialize();
    void WriteTableNameVariable();
    void WriteDropTable();
    void WritePurgeObsoleteProperties();
    void WriteCreateTable();
    void WriteCreateTimeoutsTable();
    void AddProperty(CorrelationProperty sagaCorrelationProperty);
    void VerifyColumnType(CorrelationProperty sagaCorrelationProperty);
    void WriteCreateIndex(CorrelationProperty sagaCorrelationProperty);
    void WritePurgeObsoleteIndex();
    void CreateComplete();
}