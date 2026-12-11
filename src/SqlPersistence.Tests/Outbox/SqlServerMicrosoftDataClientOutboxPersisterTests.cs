namespace SqlServerMicrosoftData
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Transactions;
    using Microsoft.Data.SqlClient;
    using NServiceBus.Persistence.Sql.ScriptBuilder;
    using NUnit.Framework;

    [TestFixture(false, false)]
    [TestFixture(true, false)]
    [TestFixture(false, true)]
    [TestFixture(true, true)]
    [SqlServerTest]
    public class SqlServerMicrosoftDataClientOutboxPersisterTests : OutboxPersisterTests
    {
        const string Schema = "schema_name";

        public SqlServerMicrosoftDataClientOutboxPersisterTests(bool pessimistic, bool transactionScope)
            : base(BuildSqlDialect.MsSqlServer, Schema, pessimistic, transactionScope)
        {
        }

        protected override Func<string, DbConnection> GetConnection()
        {
            return x => MsSqlMicrosoftDataClientConnectionBuilder.Build();
        }

        // https://github.com/Particular/NServiceBus.Persistence.Sql/issues/2221
        [Test]
        public async Task Cleanup_succeeds_when_the_pooled_session_was_left_at_serializable()
        {
            // A pool of one session, so the cleanup is guaranteed to reuse the session the scope used
            var connectionString = new SqlConnectionStringBuilder(MsSqlMicrosoftDataClientConnectionBuilder.Build().ConnectionString)
            {
                MaxPoolSize = 1,
                ApplicationName = nameof(Cleanup_succeeds_when_the_pooled_session_was_left_at_serializable)
            }.ConnectionString;
            var persister = Build(Schema, () => new SqlConnection(connectionString)).Persister;
            await Store(0, persister);

            // A default TransactionScope is Serializable, and SqlClient does not reset the isolation level when the session goes back to the pool
            using (var scope = new TransactionScope())
            using (var connection = new SqlConnection(connectionString))
            {
                connection.Open();
                scope.Complete();
            }

            await persister.RemoveEntriesOlderThan(DateTime.UtcNow.AddMinutes(1));

            Assert.That(await persister.Get("MessageId0", null), Is.Null);
        }

        [Test]
        public async Task Cleanup_skips_rows_locked_by_a_competing_cleanup_instead_of_waiting()
        {
            var setup = Build(Schema);
            for (var i = 0; i < 10; i++)
            {
                await Store(i, setup.Persister);
            }
            var dispatchedBefore = DateTime.UtcNow.AddMinutes(1);

            // Another endpoint instance's cleanup batch, still in flight
            using var competing = MsSqlMicrosoftDataClientConnectionBuilder.Build();
            await competing.OpenAsync();
            using var competingTransaction = competing.BeginTransaction(System.Data.IsolationLevel.ReadCommitted);
            using (var command = new SqlCommand(setup.Commands.Cleanup, competing, competingTransaction))
            {
                command.Parameters.Add("BatchSize", SqlDbType.Int).Value = 3;
                command.Parameters.Add("DispatchedBefore", SqlDbType.DateTime).Value = dispatchedBefore;
                Assert.That(await command.ExecuteNonQueryAsync(), Is.EqualTo(3));
            }

            var cleanup = setup.Persister.RemoveEntriesOlderThan(dispatchedBefore);
            var finishedWithoutWaiting = await Task.WhenAny(cleanup, Task.Delay(TimeSpan.FromSeconds(10))) == cleanup;
            competingTransaction.Rollback();
            await cleanup;

            var remaining = 0;
            foreach (var i in Enumerable.Range(0, 10))
            {
                if (await setup.Persister.Get("MessageId" + i, null) != null)
                {
                    remaining++;
                }
            }
            Assert.Multiple(() =>
            {
                Assert.That(finishedWithoutWaiting, Is.True, "The cleanup waited for the rows the competing cleanup holds");
                Assert.That(remaining, Is.EqualTo(3), "Only the rows the competing cleanup held should be left");
            });
        }
    }
}
