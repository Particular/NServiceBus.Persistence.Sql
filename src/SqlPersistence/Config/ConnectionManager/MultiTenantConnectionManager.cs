using System;
using System.Data.Common;
using NServiceBus.Extensibility;
using NServiceBus.Transport;

class MultiTenantConnectionManager : IConnectionManager
{
    Func<IncomingMessage, string> captureTenantId;
    Func<string, DbConnection> buildConnectionFromTenantData;

    public MultiTenantConnectionManager(Func<IncomingMessage, string> captureTenantId, Func<string, DbConnection> buildConnectionFromTenantData)
    {
        this.captureTenantId = captureTenantId;
        this.buildConnectionFromTenantData = buildConnectionFromTenantData;
    }

    public DbConnection BuildNonContextual()
    {
        throw new NotImplementedException();
    }

    public DbConnection Build(IncomingMessage incomingMessage, ContextBag context)
    {
        // A routing value that is already on the context wins, so control commands select the tenant without the callback.
        // The callback otherwise runs once per message, and the outbox and the storage session reuse its result.
        if (context != null && context.TryGet(RoutingContextKey, out string routing))
        {
            return buildConnectionFromTenantData(ParseRouting(routing));
        }

        var tenantId = captureTenantId(incomingMessage);

        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new Exception(@"This endpoint attempted to process a message in multi-tenant mode and was unable to determine the tenant id from the incoming message. As a result SQL Persistence cannot determine which tenant database to use. Either: 1) The message lacks a tenant id and is invalid. 2) The lambda provided to determine the tenant id from an incoming message contains a bug. 3) Either this endpoint or another upstream endpoint is not configured to use a custom behavior for relaying tenant information from incoming to outgoing messages, or that behavior contains a bug.");
        }

        context?.Set(RoutingContextKey, RoutingPrefix + tenantId);

        return buildConnectionFromTenantData(tenantId);
    }

    static string ParseRouting(string routing)
    {
        if (routing.StartsWith(RoutingPrefix, StringComparison.Ordinal) && routing.Length > RoutingPrefix.Length)
        {
            return routing.Substring(RoutingPrefix.Length);
        }

        throw new Exception($"The routing value '{routing}' was not produced by SQL Persistence multi-tenancy, so SQL Persistence cannot determine which tenant database to use.");
    }

    // Opaque to everything except this class. The prefix identifies the persistence that produced the value.
    internal const string RoutingContextKey = "NServiceBus.Persistence.Sql.Routing";
    internal const string RoutingPrefix = "sql-tenant:";
}