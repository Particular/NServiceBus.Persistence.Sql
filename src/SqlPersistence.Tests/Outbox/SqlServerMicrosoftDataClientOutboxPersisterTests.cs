namespace SqlServerMicrosoftData
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Linq;
    using System.Threading.Tasks;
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
