# Saga timeout storage

SQL Persistence stores the timeouts of a saga in a table of their own, so that Core can find, reschedule, and cancel them (`ISagaTimeoutPersister`). The API is experimental (`NSBEXP0001`).

## Tables

Each saga table `<prefix><saga>` has a sibling `<prefix><saga>_Timeouts`. The per-saga create script creates it next to the saga table. The script stays idempotent: every dialect checks for the table before creating it.

| Column | Meaning |
|---|---|
| `SagaId` | The saga that owns the timeout. Foreign key to the saga table with `on delete cascade`. |
| `TimeoutId` | Stable identity of the timeout. Primary key with `SagaId`. |
| `MessageId`, `Version` | The timeout message allowed to fire the timeout, and the per-timeout version. |
| `TypeName` | Full name of the timeout message type. |
| `DueUtc` | The due time in UTC. Precision is 100 ns on SQL Server and Oracle, and 1 µs on PostgreSQL and MySQL. |
| `ContentType`, `Payload` | The serialized timeout message, stored as bytes (`varbinary(max)`, `bytea`, `longblob`, `blob`) and returned unchanged. |
| `Headers` | The outgoing headers of the timeout message as a JSON object. |

The saga table and its `Metadata` column are not changed, so earlier versions load and complete sagas that have timeouts. Completing a saga deletes its timeouts through the foreign key. The drop script drops the timeouts table before the saga table, because the foreign key blocks dropping the saga table first.

The primary key starts with `SagaId`, which serves the lookups by saga and the cascade, so there is no extra index.

### Identifier length limits

The timeouts table name is the saga table name plus `_Timeouts`. When that exceeds the database limit, the script does not create the table and the startup check opts the saga out for SQL Server (128 characters), PostgreSQL (63 bytes) and MySQL (64 characters).

On SQL Server the script measures the name at execution time, because the table prefix is not known when the script is generated. The count covers the prefix, the saga table suffix and `_Timeouts`, not the schema. The create and drop scripts skip the timeouts table and still create or drop the saga table. The startup check applies the same limit before it reads the database, so an opted-out saga loads without the timeout probe.

Oracle saga table names ignore the table prefix and the pre-12.2 limit of 30 characters applies. When `<saga table>_TIMEOUTS` is longer, the table is named with the first 18 characters of the saga table name, `_T`, and 8 hexadecimal digits of the SHA-1 hash of the saga table name.

## Operations

All operations use the connection and transaction of the saga session, so timeout changes commit with the saga. Core calls `ISagaPersister.Update` for every saga it changes, which covers the timeouts with the saga's own concurrency control.

Every operation receives the saga data type, which selects the saga's timeouts table.

`HasTimeouts` is answered from the saga load. When SQL Persistence loads a saga by ID or by correlation property, it appends an `exists` query to the same command and reads the second result set. The probe is a separate query on Oracle, which cannot return two result sets from one command, and for sagas loaded by a custom finder.

`Enumerate` pushes the type name and the due range into the `where` clause and streams the reader. Finish the enumeration before running another command on the same session unless the connection allows multiple active result sets.

## Startup check

At startup `ISagaTimeoutStartupCheck` looks for the timeouts table of each saga. The check only reads the schema. It creates no tables.

1. With installers enabled, the saga installer creates the missing timeouts tables when Core runs the installers, before the check.
2. A table that is still missing, or a name over the length limit: the saga is opted out with a reason, and keeps today's behavior. A table deployed later is used after the next restart.

Core fails the endpoint only for sagas that use the timeout management APIs, which the Core saga generator flags. An opted-out saga that does not use them starts as before. With installers disabled, deploy the saga scripts before starting an endpoint with a flagged saga.

Opted-out sagas skip the probe on load, report no timeouts, and find no timeout when Core runs its firing check.

### Multi-tenancy

SQL Persistence cannot check each tenant database at startup. With `MultiTenantConnectionBuilder`, every saga is opted out until the endpoint calls `EnableSagaTimeoutManagementForMultiTenancy()`. Deploy the saga scripts to every tenant database first, because the probe reads the timeouts table whenever a saga loads. A saga whose timeouts table name is over the length limit stays opted out after that call.

With multi-tenancy, SQL Persistence registers `ISagaTimeoutRouting`. Core writes `GetRouting` to the routing header of timeout events and applies the header of a control command with `ApplyRouting` when the message arrives, before the outbox or the storage session opens a connection, so the tenant callback does not run for control commands.

The tenant ID is resolved once per message. The first connection that opens for a message stores `sql-tenant:<tenant id>` on the `ContextBag` under `NServiceBus.Persistence.Sql.Routing`, and later connections of the same message reuse it. The tenant callback therefore runs once per message instead of once per connection. When the context already holds a routing value, the callback is not called, which is how control commands select the tenant. Tenant IDs can be business identifiers, and whoever reports routing values to ServiceControl stores them there.
