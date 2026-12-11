using System;
using System.Collections.Concurrent;
using NServiceBus.Extensibility;

/// <summary>
/// Remembers which saga data types cannot use timeout management, as decided by the startup check, so the saga persister skips the timeout probe for them.
/// </summary>
sealed class SagaTimeoutState
{
    readonly ConcurrentDictionary<Type, string> unmanageable = new();

    public bool IsEnabled(Type sagaDataType) => !unmanageable.ContainsKey(sagaDataType);

    public void Enable(Type sagaDataType) => unmanageable.TryRemove(sagaDataType, out _);

    public void Disable(Type sagaDataType, string reason) => unmanageable[sagaDataType] = reason;

    // The seam does not pass the saga type to the timeout persister, so the saga persister leaves it on the context when it loads or saves the saga.
    internal sealed class LoadedSaga(Type sagaDataType, bool? hasTimeouts)
    {
        public Type SagaDataType { get; } = sagaDataType;
        public bool? HasTimeouts { get; set; } = hasTimeouts;
    }

    internal static string ContextKey(Guid sagaId) => $"NServiceBus.Persistence.Sql.Saga.{sagaId}";

    internal static void Record(ContextBag context, Guid sagaId, Type sagaDataType, bool? hasTimeouts)
    {
        // Tests pass a null context.
        context?.Set(ContextKey(sagaId), new LoadedSaga(sagaDataType, hasTimeouts));
    }
}
