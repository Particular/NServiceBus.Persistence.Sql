using System.Data.Common;
using NServiceBus.Extensibility;
using NServiceBus.Transport;

interface IConnectionManager
{
    DbConnection BuildNonContextual();
    DbConnection Build(IncomingMessage incomingMessage, ContextBag context);
}
