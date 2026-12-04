using System;

// The rows that the loads in one context read, recorded from the first System.Text.Json row on, so that Update writes each saga with its own row state.
sealed class StoredSagaRows(Guid sagaId, StoredSagaRow row, StoredSagaRows earlierLoads)
{
    public const string ContextKey = "NServiceBus.Persistence.Sql.StoredSagaRows";

    readonly Guid sagaId = sagaId;
    readonly StoredSagaRow row = row;
    readonly StoredSagaRows earlierLoads = earlierLoads;

    public StoredSagaRow Find(Guid id)
    {
        for (var load = this; load != null; load = load.earlierLoads)
        {
            if (load.sagaId == id)
            {
                return load.row;
            }
        }
        return null;
    }
}
