// What Get read from a saga row and Update needs to write it back in the same format.
sealed record StoredSagaRow(SagaDataFormat Format, string Originator, string OriginalMessageId)
{
    public const string ContextKey = "NServiceBus.Persistence.Sql.StoredSagaRow";

    public static readonly StoredSagaRow Newtonsoft = new(SagaDataFormat.NewtonsoftJson, null, null);
}
