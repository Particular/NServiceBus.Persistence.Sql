using NServiceBus.Extensibility;
using NServiceBus.Sagas;

/// <summary>
/// Exposes the tenant that <see cref="MultiTenantConnectionManager"/> recorded on the context, and lets Core preset it for control commands.
/// </summary>
sealed class SagaTimeoutRouting : ISagaTimeoutRouting
{
    public string GetRouting(ContextBag context) =>
        context.TryGet(MultiTenantConnectionManager.RoutingContextKey, out string routing) ? routing : null;

    public void ApplyRouting(string routing, ContextBag context) =>
        context.Set(MultiTenantConnectionManager.RoutingContextKey, routing);
}
