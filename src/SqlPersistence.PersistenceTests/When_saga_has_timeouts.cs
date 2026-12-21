#pragma warning disable PS0018 // Test helpers do not need cancellation
#pragma warning disable PS0013

namespace NServiceBus.PersistenceTesting.Sagas
{
    using System;
    using System.Collections.Generic;
    using System.Data.Common;
    using System.Linq;
    using System.Threading.Tasks;
    using Extensibility;
    using NServiceBus.Persistence;
    using NServiceBus.Sagas;
    using NUnit.Framework;

    public class When_saga_has_timeouts(TestVariant param) : SagaPersisterTests(param)
    {
        static readonly DateTimeOffset Due = new DateTimeOffset(2031, 5, 6, 7, 8, 9, TimeSpan.Zero).AddTicks(1234560);

        PersistenceTestsConfiguration Config => (PersistenceTestsConfiguration)configuration;

        ISagaTimeoutPersister Timeouts => Config.SagaTimeoutStorage;

        [Test]
        public async Task Request_stores_every_field_unchanged()
        {
            var sagaId = await SaveNewSaga();
            var payload = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();
            var headers = new Dictionary<string, string> { ["A"] = "1", ["Ünï"] = "çödé \" \\ {}", ["Empty"] = "" };
            var timeout = NewTimeout(sagaId, "t1", Due, payload, headers);

            await InSession(sagaId, async (session, context) => await Timeouts.Request(timeout, session, context));

            var stored = await InSession(sagaId, (session, context) => Timeouts.Get(typeof(TimeoutSagaData), sagaId, "t1", session, context).AsTask());

            Assert.That(stored, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(stored.TimeoutId, Is.EqualTo("t1"));
                Assert.That(stored.SagaId, Is.EqualTo(sagaId));
                Assert.That(stored.MessageId, Is.EqualTo(timeout.MessageId));
                Assert.That(stored.Version, Is.EqualTo(1));
                Assert.That(stored.TypeName, Is.EqualTo(timeout.TypeName));
                Assert.That(stored.DueAt, Is.EqualTo(Due));
                Assert.That(stored.DueAt.Offset, Is.EqualTo(TimeSpan.Zero));
                Assert.That(stored.ContentType, Is.EqualTo("application/json"));
                Assert.That(stored.Payload.ToArray(), Is.EqualTo(payload));
                Assert.That(stored.Headers, Is.EquivalentTo(headers));
            });
        }

        [Test]
        public async Task Empty_payload_comes_back_empty()
        {
            var sagaId = await SaveNewSaga();

            await InSession(sagaId, async (session, context) => await Timeouts.Request(NewTimeout(sagaId, "t1", Due, []), session, context));

            var stored = await InSession(sagaId, (session, context) => Timeouts.Get(typeof(TimeoutSagaData), sagaId, "t1", session, context).AsTask());

            Assert.That(stored.Payload.ToArray(), Is.Empty);
        }

        [Test]
        public async Task Get_returns_null_for_unknown_timeout()
        {
            var sagaId = await SaveNewSaga();

            var stored = await InSession(sagaId, (session, context) => Timeouts.Get(typeof(TimeoutSagaData), sagaId, "unknown", session, context).AsTask());

            Assert.That(stored, Is.Null);
        }

        [Test]
        public async Task HasTimeouts_reflects_stored_timeouts()
        {
            var sagaId = await SaveNewSaga();

            var before = await InSession(sagaId, (session, context) => Timeouts.HasTimeouts(typeof(TimeoutSagaData), sagaId, session, context).AsTask());
            await InSession(sagaId, async (session, context) => await Timeouts.Request(NewTimeout(sagaId, "t1", Due), session, context));
            var after = await InSession(sagaId, (session, context) => Timeouts.HasTimeouts(typeof(TimeoutSagaData), sagaId, session, context).AsTask());

            Assert.Multiple(() =>
            {
                Assert.That(before, Is.False);
                Assert.That(after, Is.True);
            });
        }

        [Test]
        public async Task Saga_load_answers_HasTimeouts_without_another_round_trip()
        {
            if (!Config.Dialect.SupportsBatchedTimeoutProbe)
            {
                Assert.Ignore("The probe is a separate query on this database.");
            }

            var withTimeouts = await SaveNewSaga();
            var withoutTimeouts = await SaveNewSaga();
            await InSession(withTimeouts, async (session, context) => await Timeouts.Request(NewTimeout(withTimeouts, "t1", Due), session, context));

            foreach (var (sagaId, expected) in new[] { (withTimeouts, true), (withoutTimeouts, false) })
            {
                var byId = Config.GetContextBagForSagaStorage();
                await using (var session = configuration.CreateStorageSession())
                {
                    await session.Open(byId);
                    await configuration.SagaStorage.Get<TimeoutSagaData>(sagaId, session, byId);
                    await session.CompleteAsync();
                }

                var byCorrelation = Config.GetContextBagForSagaStorage();
                await using (var session = configuration.CreateStorageSession())
                {
                    await session.Open(byCorrelation);
                    var data = await configuration.SagaStorage.Get<TimeoutSagaData>(sagaId, session, byCorrelation);
                    await configuration.SagaStorage.Get<TimeoutSagaData>(nameof(TimeoutSagaData.Correlated), data.Correlated, session, byCorrelation);
                    await session.CompleteAsync();
                }

                Assert.Multiple(() =>
                {
                    Assert.That(LoadedHasTimeouts(byId, sagaId), Is.EqualTo(expected), "by id");
                    Assert.That(LoadedHasTimeouts(byCorrelation, sagaId), Is.EqualTo(expected), "by correlation property");
                });
            }
        }

        [Test]
        public async Task Enumerate_pushes_the_filter_down_and_orders_by_due_time()
        {
            var sagaId = await SaveNewSaga();
            var otherSagaId = await SaveNewSaga();
            await InSession(sagaId, async (session, context) =>
            {
                await Timeouts.Request(NewTimeout(sagaId, "c", Due.AddHours(3), typeName: "TypeB"), session, context);
                await Timeouts.Request(NewTimeout(sagaId, "a", Due.AddHours(1), typeName: "TypeA"), session, context);
                await Timeouts.Request(NewTimeout(sagaId, "b", Due.AddHours(2), typeName: "TypeA"), session, context);
            });
            await InSession(otherSagaId, async (session, context) => await Timeouts.Request(NewTimeout(otherSagaId, "other", Due, typeName: "TypeA"), session, context));

            async Task<string[]> Find(SagaTimeoutFilter filter) =>
                await InSession(sagaId, async (session, context) =>
                {
                    var ids = new List<string>();
                    await foreach (var timeout in Timeouts.Enumerate(typeof(TimeoutSagaData), sagaId, filter, session, context))
                    {
                        ids.Add(timeout.TimeoutId);
                    }
                    return ids.ToArray();
                });

            Assert.Multiple(async () =>
            {
                Assert.That(await Find(new SagaTimeoutFilter()), Is.EqualTo(new[] { "a", "b", "c" }));
                Assert.That(await Find(new SagaTimeoutFilter(TypeName: "TypeA")), Is.EqualTo(new[] { "a", "b" }));
                Assert.That(await Find(new SagaTimeoutFilter(DueFrom: Due.AddHours(2))), Is.EqualTo(new[] { "b", "c" }));
                Assert.That(await Find(new SagaTimeoutFilter(DueTo: Due.AddHours(2))), Is.EqualTo(new[] { "a", "b" }));
                Assert.That(await Find(new SagaTimeoutFilter("TypeA", Due.AddHours(2), Due.AddHours(2))), Is.EqualTo(new[] { "b" }));
                Assert.That(await Find(new SagaTimeoutFilter("Nothing")), Is.Empty);
            });
        }

        [Test]
        public async Task Enumerate_streams_a_saga_with_many_timeouts()
        {
            const int count = 3000;
            var sagaId = await SaveNewSaga();
            await InSession(sagaId, async (session, context) =>
            {
                for (var i = 0; i < count; i++)
                {
                    await Timeouts.Request(NewTimeout(sagaId, $"t{i:D5}", Due.AddSeconds(i)), session, context);
                }
            });

            var seen = await InSession(sagaId, async (session, context) =>
            {
                var n = 0;
                await foreach (var timeout in Timeouts.Enumerate(typeof(TimeoutSagaData), sagaId, new SagaTimeoutFilter(), session, context))
                {
                    Assert.That(timeout.TimeoutId, Is.EqualTo($"t{n:D5}"));
                    n++;
                }
                return n;
            });

            Assert.That(seen, Is.EqualTo(count));
        }

        [Test]
        public async Task Reschedule_replaces_message_id_version_due_payload_and_headers()
        {
            var sagaId = await SaveNewSaga();
            await InSession(sagaId, async (session, context) => await Timeouts.Request(NewTimeout(sagaId, "t1", Due, [1, 2, 3]), session, context));

            var rescheduled = NewTimeout(sagaId, "t1", Due.AddDays(1), [9, 8, 7, 0, 255], new Dictionary<string, string> { ["New"] = "header" }) with
            {
                MessageId = "message-2",
                Version = 2,
                ContentType = "text/plain"
            };
            await InSession(sagaId, async (session, context) => await Timeouts.Reschedule(rescheduled, session, context));

            var stored = await InSession(sagaId, (session, context) => Timeouts.Get(typeof(TimeoutSagaData), sagaId, "t1", session, context).AsTask());

            Assert.Multiple(() =>
            {
                Assert.That(stored.MessageId, Is.EqualTo("message-2"));
                Assert.That(stored.Version, Is.EqualTo(2));
                Assert.That(stored.DueAt, Is.EqualTo(Due.AddDays(1)));
                Assert.That(stored.ContentType, Is.EqualTo("text/plain"));
                Assert.That(stored.Payload.ToArray(), Is.EqualTo(new byte[] { 9, 8, 7, 0, 255 }));
                Assert.That(stored.Headers, Is.EquivalentTo(new Dictionary<string, string> { ["New"] = "header" }));
            });
        }

        [Test]
        public async Task Reschedule_of_an_unknown_timeout_fails()
        {
            var sagaId = await SaveNewSaga();

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await InSession(sagaId, async (session, context) => await Timeouts.Reschedule(NewTimeout(sagaId, "unknown", Due), session, context)));
        }

        [Test]
        public async Task Cancel_and_MarkFired_remove_only_that_timeout()
        {
            var sagaId = await SaveNewSaga();
            await InSession(sagaId, async (session, context) =>
            {
                await Timeouts.Request(NewTimeout(sagaId, "a", Due), session, context);
                await Timeouts.Request(NewTimeout(sagaId, "b", Due), session, context);
                await Timeouts.Request(NewTimeout(sagaId, "c", Due), session, context);
            });

            await InSession(sagaId, async (session, context) =>
            {
                await Timeouts.Cancel(typeof(TimeoutSagaData), sagaId, "a", session, context);
                await Timeouts.MarkFired(typeof(TimeoutSagaData), sagaId, "b", session, context);
                // Removing what is already gone is not an error.
                await Timeouts.Cancel(typeof(TimeoutSagaData), sagaId, "a", session, context);
            });

            Assert.That(await TimeoutIds(sagaId), Is.EqualTo(new[] { "c" }));
        }

        [Test]
        public async Task Timeouts_commit_and_roll_back_with_the_saga_session()
        {
            var sagaId = await SaveNewSaga();

            var context = Config.GetContextBagForSagaStorage();
            await using (var session = configuration.CreateStorageSession())
            {
                await session.Open(context);
                await configuration.SagaStorage.Get<TimeoutSagaData>(sagaId, session, context);
                await Timeouts.Request(NewTimeout(sagaId, "rolled-back", Due), session, context);
                // Not completed, so the transaction rolls back.
            }

            Assert.That(await TimeoutIds(sagaId), Is.Empty);
        }

        [Test]
        public async Task Completing_the_saga_removes_its_timeouts()
        {
            var sagaId = await SaveNewSaga();
            var otherSagaId = await SaveNewSaga();
            await InSession(sagaId, async (session, context) =>
            {
                await Timeouts.Request(NewTimeout(sagaId, "a", Due), session, context);
                await Timeouts.Request(NewTimeout(sagaId, "b", Due), session, context);
            });
            await InSession(otherSagaId, async (session, context) => await Timeouts.Request(NewTimeout(otherSagaId, "keep", Due), session, context));

            var context = Config.GetContextBagForSagaStorage();
            await using (var session = configuration.CreateStorageSession())
            {
                await session.Open(context);
                var saga = await configuration.SagaStorage.Get<TimeoutSagaData>(sagaId, session, context);
                await configuration.SagaStorage.Complete(saga, session, context);
                await session.CompleteAsync();
            }

            Assert.Multiple(async () =>
            {
                Assert.That(await CountRows(sagaId), Is.Zero);
                Assert.That(await CountRows(otherSagaId), Is.EqualTo(1));
            });
        }

        [Test]
        public async Task Works_for_a_saga_that_was_not_loaded_through_the_saga_persister()
        {
            var sagaId = await SaveNewSaga();
            var context = Config.GetContextBagForSagaStorage();
            await using var session = configuration.CreateStorageSession();
            await session.Open(context);

            await Timeouts.Request(NewTimeout(sagaId, "t1", Due), session, context);
            var has = await Timeouts.HasTimeouts(typeof(TimeoutSagaData), sagaId, session, context);
            await session.CompleteAsync();

            Assert.That(has, Is.True);
        }

        [Test]
        public async Task Startup_check_opts_out_a_saga_without_a_timeouts_table_and_does_not_create_it()
        {
            var info = Config.SagaInfoCache.GetInfo(typeof(TimeoutSagaData));
            var sagaId = await SaveNewSaga();

            await DropTimeoutsTable(info);
            try
            {
                var report = await FindUnmanageable();
                var disabled = !Config.SagaTimeoutState.IsEnabled(typeof(TimeoutSagaData));
                var tableExists = await TimeoutsTableExists(info);
                var hasTimeouts = await InSession(sagaId, (session, context) => Timeouts.HasTimeouts(typeof(TimeoutSagaData), sagaId, session, context).AsTask());

                Assert.Multiple(() =>
                {
                    Assert.That(report, Does.ContainKey(typeof(TimeoutSagaData)));
                    Assert.That(report[typeof(TimeoutSagaData)], Does.Contain(info.TimeoutsTableName));
                    Assert.That(disabled, Is.True);
                    Assert.That(tableExists, Is.False, "The startup check only reads the schema.");
                    Assert.That(hasTimeouts, Is.False, "An opted-out saga reports no timeouts without querying the missing table.");
                });
            }
            finally
            {
                // The fixture shares the state and the schema between tests.
                Config.SagaTimeoutState.Enable(typeof(TimeoutSagaData));
                await CreateTimeoutsTable();
            }
        }

        [Test]
        public async Task Startup_check_keeps_timeout_management_when_the_installer_created_the_timeouts_table()
        {
            var info = Config.SagaInfoCache.GetInfo(typeof(TimeoutSagaData));
            var sagaId = await SaveNewSaga();

            await DropTimeoutsTable(info);
            await CreateTimeoutsTable();

            var report = await FindUnmanageable();

            Assert.That(report, Is.Empty);
            Assert.That(Config.SagaTimeoutState.IsEnabled(typeof(TimeoutSagaData)), Is.True);
            await InSession(sagaId, async (session, context) => await Timeouts.Request(NewTimeout(sagaId, "t1", Due), session, context));
            Assert.That(await TimeoutIds(sagaId), Is.EqualTo(new[] { "t1" }));
        }

        async Task<IReadOnlyDictionary<Type, string>> FindUnmanageable()
        {
            var variant = (SqlTestVariant)Config.Variant.Values[0];
            var check = new SagaTimeoutStartupCheck(
                Config.SagaInfoCache,
                Config.Dialect,
                Config.SagaTimeoutState,
                PersistenceTestsConfiguration.TablePrefix,
                new SagaTimeoutStartupCheck.Inputs
                {
                    ConnectionManager = new ConnectionManager(() => variant.Open())
                });
            return await check.FindUnmanageableSagas([typeof(TimeoutSagaData)]);
        }

        async Task<bool> TimeoutsTableExists(RuntimeSagaInfo info)
        {
            var (commandText, tableName) = Config.Dialect.BuildTimeoutsTableExistsCommand(PersistenceTestsConfiguration.TablePrefix, info.TableSuffix);
            await using var connection = Config.OpenConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = commandText;
            var parameter = command.CreateParameter();
            Config.Dialect.AddParameter(parameter, "name", tableName);
            command.Parameters.Add(parameter);
            return Convert.ToBoolean(await command.ExecuteScalarAsync());
        }

        async Task DropTimeoutsTable(RuntimeSagaInfo info)
        {
            await using var connection = Config.OpenConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"drop table {info.TimeoutsTableName}";
            await command.ExecuteNonQueryAsync();
        }

        async Task CreateTimeoutsTable()
        {
            await using var connection = Config.OpenConnection();
            await connection.OpenAsync();
            connection.ExecuteCommand(Config.CreateScriptFor(typeof(TimeoutSagaData)), "PersistenceTests");
        }

        static bool? LoadedHasTimeouts(ContextBag context, Guid sagaId) =>
            context.TryGet(SagaTimeoutState.ContextKey(sagaId), out SagaTimeoutState.LoadedSaga loaded) ? loaded.HasTimeouts : null;

        async Task<Guid> SaveNewSaga()
        {
            var saga = new TimeoutSagaData { Correlated = Guid.NewGuid().ToString() };
            await SaveSaga(saga);
            return saga.Id;
        }

        async Task InSession(Guid sagaId, Func<ICompletableSynchronizedStorageSession, ContextBag, Task> work) =>
            await InSession<object>(sagaId, async (session, context) =>
            {
                await work(session, context);
                return null;
            });

        async Task<T> InSession<T>(Guid sagaId, Func<ICompletableSynchronizedStorageSession, ContextBag, Task<T>> work)
        {
            var context = Config.GetContextBagForSagaStorage();
            await using var session = configuration.CreateStorageSession();
            await session.Open(context);
            await configuration.SagaStorage.Get<TimeoutSagaData>(sagaId, session, context);
            var result = await work(session, context);
            await session.CompleteAsync();
            return result;
        }

        async Task<string[]> TimeoutIds(Guid sagaId) =>
            await InSession(sagaId, async (session, context) =>
            {
                var ids = new List<string>();
                await foreach (var timeout in Timeouts.Enumerate(typeof(TimeoutSagaData), sagaId, new SagaTimeoutFilter(), session, context))
                {
                    ids.Add(timeout.TimeoutId);
                }
                return ids.ToArray();
            });

        async Task<long> CountRows(Guid sagaId)
        {
            var info = Config.SagaInfoCache.GetInfo(typeof(TimeoutSagaData));
            await using var connection = Config.OpenConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            var parameterName = Config.Dialect.ParameterPrefix + "id";
            command.CommandText = $"select count(*) from {info.TimeoutsTableName} where {Config.Dialect.Column("SagaId")} = {parameterName}";
            var parameter = command.CreateParameter();
            Config.Dialect.AddParameter(parameter, "id", sagaId);
            command.Parameters.Add(parameter);
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }

        static SagaTimeoutRecord NewTimeout(Guid sagaId, string timeoutId, DateTimeOffset due, byte[] payload = null, Dictionary<string, string> headers = null, string typeName = "Some.Timeout") =>
            new(timeoutId, sagaId, typeof(TimeoutSagaData), $"message-{timeoutId}", 1, typeName, due, "application/json", payload ?? [1, 2, 3], headers ?? new Dictionary<string, string> { ["h"] = "v" });

        public class TimeoutSaga : Saga<TimeoutSagaData>, IAmStartedByMessages<StartMessage>
        {
            public Task Handle(StartMessage message, IMessageHandlerContext context) => throw new NotImplementedException();

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<TimeoutSagaData> mapper) => mapper.MapSaga(s => s.Correlated).ToMessage<StartMessage>(msg => msg.SomeId);
        }

        public class TimeoutSagaData : ContainSagaData
        {
            public string Correlated { get; set; }
        }

        public class StartMessage
        {
            public string SomeId { get; set; }
        }
    }
}
