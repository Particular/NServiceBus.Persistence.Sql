using System;

// The rows that the loads in one context read, recorded from the first System.Text.Json row on, so that Update writes each saga with its own row state.
sealed class StoredSagaRows(Type sagaDataType, Guid sagaId, StoredSagaRow row, StoredSagaRows earlierLoads)
{
    public const string ContextKey = "NServiceBus.Persistence.Sql.StoredSagaRows";

    readonly Type sagaDataType = sagaDataType;
    readonly Guid sagaId = sagaId;
    readonly StoredSagaRow row = row;
    readonly StoredSagaRows earlierLoads = earlierLoads;

    public StoredSagaRow Find(Type dataType, Guid id)
    {
        for (var load = this; load != null; load = load.earlierLoads)
        {
            if (load.sagaId == id && load.sagaDataType == dataType)
            {
                return load.row;
            }
        }
        return null;
    }
}
