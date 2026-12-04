using System;
using System.Collections.Generic;
using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NServiceBus;
using NServiceBus.Extensibility;
using NServiceBus.Persistence.Sql;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NServiceBus.Sagas;
using NUnit.Framework;
using SerializationException = NServiceBus.Persistence.Sql.SerializationException;

public abstract partial class SagaPersisterTests
{
    const string NonAsciiText = "Zürich 日本 😀 <tag> & 'quoted' \"double\"";

    [Test]
    public async Task SystemTextJsonRowCarriesStampEqualToConcurrencyThroughUpdates()
    {
        var endpointName = "StjRoundTrip";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);

        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(id));
        var afterSave = await ReadStoredRow(endpointName, id);

        await LoadAndUpdate(persister, infoCache, dialect, id, data =>
        {
            data.SimpleProperty = "Updated";
            data.Shape = new SystemTextJsonSagas.Circle { Name = "updated", R = 3.5 };
        });
        var afterUpdate = await ReadStoredRow(endpointName, id);
        var loaded = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);

        await TestContext.Out.WriteLineAsync($"{sqlDialect} after Save: Concurrency={afterSave.Concurrency} Metadata={afterSave.Metadata} Data={afterSave.Data}");
        await TestContext.Out.WriteLineAsync($"{sqlDialect} after Update: Concurrency={afterUpdate.Concurrency} Metadata={afterUpdate.Metadata} Data={afterUpdate.Data}");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterSave.Concurrency, Is.EqualTo(1));
            Assert.That(DataFormatMarker(afterSave.Metadata), Is.EqualTo("SystemTextJson:1"));
            Assert.That(IsSystemTextJsonData(afterSave.Data), Is.True);
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(afterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(IsSystemTextJsonData(afterUpdate.Data), Is.True);
            Assert.That(MetadataValue(afterUpdate.Metadata, "Originator"), Is.EqualTo("theOriginator"));
            Assert.That(MetadataValue(afterUpdate.Metadata, "OriginalMessageId"), Is.EqualTo("theOriginalMessageId"));
            Assert.That(loaded.Version, Is.EqualTo(2));
            Assert.That(loaded.Row, Is.EqualTo(new StoredSagaRow(SagaDataFormat.SystemTextJson, "theOriginator", "theOriginalMessageId")));
            Assert.That(loaded.Data.Id, Is.EqualTo(id));
            Assert.That(loaded.Data.SimpleProperty, Is.EqualTo("Updated"));
            Assert.That(loaded.Data.Shape, Is.TypeOf<SystemTextJsonSagas.Circle>());
            Assert.That(((SystemTextJsonSagas.Circle)loaded.Data.Shape).R, Is.EqualTo(3.5));
        }
    }

    [Test]
    public async Task SystemTextJsonRowRoundTripsPolymorphicAndNonAsciiData()
    {
        var endpointName = "StjPolymorphic";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        var sagaData = NewSystemTextJsonSagaData(id);

        await SaveSystemTextJsonSaga(persister, infoCache, dialect, sagaData);
        var loaded = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);
        var stored = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded.Data.Text, Is.EqualTo(NonAsciiText));
            Assert.That(loaded.Data.Shape, Is.TypeOf<SystemTextJsonSagas.Circle>());
            Assert.That(loaded.Data.Shape.Name, Is.EqualTo("theCircle"));
            Assert.That(((SystemTextJsonSagas.Circle)loaded.Data.Shape).R, Is.EqualTo(2.5));
            Assert.That(loaded.Data.Items, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(stored.Data, Does.Contain("日本"));
        }
    }

    [Test]
    public async Task NewtonsoftRowOfSagaThatStoresNewInstancesWithSystemTextJsonStaysNewtonsoft()
    {
        var endpointName = "StjNjRowStaysNj";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var newtonsoftForNewInstances = SagaSerializationSettings.Create(null, SagaDataSerializer.Default, new Dictionary<Type, SagaDataSerializer>
        {
            [typeof(SystemTextJsonSagas.StjSaga)] = SagaDataSerializer.NewtonsoftJson
        });
        var (njPersister, njInfoCache, njDialect) = SetUpSystemTextJsonSagas(endpointName, newtonsoftForNewInstances);
        await SaveSystemTextJsonSaga(njPersister, njInfoCache, njDialect, NewNewtonsoftReadableSagaData(id));
        var afterSave = await ReadStoredRow(endpointName, id);

        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        Assert.That(infoCache.GetInfo(typeof(SystemTextJsonSagas.StjSaga.SagaData)).NewInstanceFormat, Is.EqualTo(SagaDataFormat.SystemTextJson));
        await LoadAndUpdate(persister, infoCache, dialect, id, data => data.SimpleProperty = "Updated");
        var afterUpdate = await ReadStoredRow(endpointName, id);
        var loaded = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(DataFormatMarker(afterSave.Metadata), Is.Null);
            Assert.That(IsSystemTextJsonData(afterSave.Data), Is.False);
            Assert.That(afterUpdate.Metadata, Is.EqualTo(afterSave.Metadata));
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(IsSystemTextJsonData(afterUpdate.Data), Is.False);
            Assert.That(loaded.Row, Is.SameAs(StoredSagaRow.Newtonsoft));
            Assert.That(loaded.Data.SimpleProperty, Is.EqualTo("Updated"));
        }
    }

    [Test]
    public async Task SystemTextJsonRowOfSagaThatStoresNewInstancesWithNewtonsoftStaysSystemTextJson()
    {
        var endpointName = "StjRowStaysStj";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (stjPersister, stjInfoCache, stjDialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(stjPersister, stjInfoCache, stjDialect, NewSystemTextJsonSagaData(id));

        var newtonsoftForNewInstances = SagaSerializationSettings.Create(null, SagaDataSerializer.Default, new Dictionary<Type, SagaDataSerializer>
        {
            [typeof(SystemTextJsonSagas.StjSaga)] = SagaDataSerializer.NewtonsoftJson
        });
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName, newtonsoftForNewInstances);
        await LoadAndUpdate(persister, infoCache, dialect, id, data => data.SimpleProperty = "Updated");
        var afterUpdate = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(afterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(IsSystemTextJsonData(afterUpdate.Data), Is.True);
        }
    }

    [Test]
    public async Task ReleasedVersionUpdateTurnsSystemTextJsonRowIntoNewtonsoftRow()
    {
        var endpointName = "StjReleasedUpdate";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewNewtonsoftReadableSagaData(id));
        var afterSave = await ReadStoredRow(endpointName, id);

        var loadedByReleasedVersion = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);
        loadedByReleasedVersion.Data.SimpleProperty = "UpdatedByReleasedVersion";
        var affected = await ExecuteReleasedVersionUpdate(endpointName, loadedByReleasedVersion.Data, loadedByReleasedVersion.Version);
        var afterReleasedUpdate = await ReadStoredRow(endpointName, id);

        var loaded = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);
        await LoadAndUpdate(persister, infoCache, dialect, id, data => data.SimpleProperty = "UpdatedAgain");
        var afterUpdate = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(affected, Is.EqualTo(1));
            Assert.That(afterReleasedUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(afterReleasedUpdate.Metadata, Is.EqualTo(afterSave.Metadata));
            Assert.That(DataFormatMarker(afterReleasedUpdate.Metadata), Is.EqualTo("SystemTextJson:1"));
            Assert.That(IsSystemTextJsonData(afterReleasedUpdate.Data), Is.False);
            Assert.That(loaded.Row, Is.SameAs(StoredSagaRow.Newtonsoft));
            Assert.That(loaded.Data.SimpleProperty, Is.EqualTo("UpdatedByReleasedVersion"));
            Assert.That(loaded.Data.Text, Is.EqualTo(NonAsciiText));
            Assert.That(loaded.Data.Originator, Is.EqualTo("theOriginator"));
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(3));
            Assert.That(afterUpdate.Metadata, Is.EqualTo(afterSave.Metadata));
            Assert.That(IsSystemTextJsonData(afterUpdate.Data), Is.False);
        }
    }

    [TestCase("{\"DataFormat\":\"FutureFormat:1\"}", "The data of saga 'SagaPersisterTests+SystemTextJsonSagas+StjSaga' with Id '{0}' is stored in the format 'FutureFormat', which this version of NServiceBus.Persistence.Sql cannot read. A newer version probably wrote it. Upgrade this endpoint instance.")]
    [TestCase("{\"DataFormat\":\"SystemTextJson\"}", "The saga row of 'SagaPersisterTests+SystemTextJsonSagas+StjSaga' with Id '{0}' has an unrecognized data format marker 'SystemTextJson' in its Metadata column.")]
    public async Task UnreadableDataFormatMarkerIsNotASerializationException(string metadata, string expectedMessage)
    {
        var endpointName = "StjUnreadableMarker";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await InsertSystemTextJsonSagaRow(endpointName, id, metadata);

        var exception = Assert.ThrowsAsync<Exception>(() => LoadSystemTextJsonSaga(persister, infoCache, dialect, id));

        Assert.That(exception.Message, Is.EqualTo(string.Format(expectedMessage, id)));
    }

    [Test]
    public async Task CorruptSystemTextJsonDataIsASerializationException()
    {
        var endpointName = "StjCorruptData";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await InsertSystemTextJsonSagaRow(endpointName, id, "{\"DataFormat\":\"SystemTextJson:1\"}", "{\"Items\":{\"NotAList\":1}}");

        Assert.ThrowsAsync<SerializationException>(() => LoadSystemTextJsonSaga(persister, infoCache, dialect, id));
    }

    [Test]
    public async Task ConcurrencyConflictOnSystemTextJsonUpdateLeavesRowUnchanged()
    {
        var endpointName = "StjConflict";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(id));
        var first = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);
        var second = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);

        first.Data.SimpleProperty = "First";
        await UpdateSystemTextJsonSaga(persister, infoCache, dialect, first);
        var afterFirst = await ReadStoredRow(endpointName, id);

        second.Data.SimpleProperty = "Second";
        var exception = Assert.ThrowsAsync<Exception>(() => UpdateSystemTextJsonSaga(persister, infoCache, dialect, second));
        var afterConflict = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Message, Does.StartWith("Optimistic concurrency violation"));
            Assert.That(afterConflict, Is.EqualTo(afterFirst));
            Assert.That(afterConflict.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(afterConflict.Metadata), Is.EqualTo("SystemTextJson:2"));
        }
    }

    [Test]
    public async Task HandlerAssignedMetadataIsNotPersistedOnSystemTextJsonUpdate()
    {
        var endpointName = "StjImmutableMetadata";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(id));

        await LoadAndUpdate(persister, infoCache, dialect, id, data =>
        {
            data.Originator = "changedOriginator";
            data.OriginalMessageId = "changedOriginalMessageId";
        });
        var afterUpdate = await ReadStoredRow(endpointName, id);
        var loaded = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MetadataValue(afterUpdate.Metadata, "Originator"), Is.EqualTo("theOriginator"));
            Assert.That(MetadataValue(afterUpdate.Metadata, "OriginalMessageId"), Is.EqualTo("theOriginalMessageId"));
            Assert.That(DataFormatMarker(afterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(loaded.Data.Originator, Is.EqualTo("theOriginator"));
            Assert.That(loaded.Data.OriginalMessageId, Is.EqualTo("theOriginalMessageId"));
        }
    }

    [Test]
    public async Task SystemTextJsonUpdateDropsUnknownMetadataKeys()
    {
        var endpointName = "StjUnknownMetadataKey";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await InsertSystemTextJsonSagaRow(endpointName, id, "{\"Originator\":\"theOriginator\",\"Unknown\":\"value\",\"DataFormat\":\"SystemTextJson:1\"}");

        await LoadAndUpdate(persister, infoCache, dialect, id, data => data.SimpleProperty = "Updated");
        var afterUpdate = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MetadataValue(afterUpdate.Metadata, "Unknown"), Is.Null);
            Assert.That(MetadataValue(afterUpdate.Metadata, "Originator"), Is.EqualTo("theOriginator"));
            Assert.That(DataFormatMarker(afterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
        }
    }

    [Test]
    public async Task CompleteDeletesSystemTextJsonRow()
    {
        var endpointName = "StjComplete";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(id));

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var sagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, context);
            await persister.Complete(sagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }

        var loaded = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id);

        Assert.That(loaded.Data, Is.Null);
    }

    [Test]
    public async Task CustomFinderLoadOfSystemTextJsonRowIsUpdatedAsSystemTextJson()
    {
        var endpointName = "StjCustomFinder";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(id));

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var sagaData = await SagaPersister.GetByWhereClause<SystemTextJsonSagas.StjSaga.SagaData>(
                WhereIdEquals(),
                storageSession,
                context,
                (parameterBuilder, append) =>
                {
                    var parameter = parameterBuilder();
                    dialect.AddParameter(parameter, "Id", id);
                    append(parameter);
                },
                infoCache);
            sagaData.SimpleProperty = "UpdatedThroughFinder";
            await persister.Update(sagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var afterUpdate = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(afterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(IsSystemTextJsonData(afterUpdate.Data), Is.True);
        }
    }

    [Test]
    public async Task NewtonsoftRowLoadedAfterSystemTextJsonRowOfAnotherSagaIsUpdatedAsNewtonsoft()
    {
        var endpointName = "StjContextReplace";
        PrepareSystemTextJsonTables(endpointName);
        var stjId = Guid.NewGuid();
        var njId = Guid.NewGuid();
        var newtonsoftForNewInstances = SagaSerializationSettings.Create(null, SagaDataSerializer.Default, new Dictionary<Type, SagaDataSerializer>
        {
            [typeof(SystemTextJsonSagas.StjSaga)] = SagaDataSerializer.NewtonsoftJson
        });
        var (njPersister, njInfoCache, njDialect) = SetUpSystemTextJsonSagas(endpointName, newtonsoftForNewInstances);
        await SaveSystemTextJsonSaga(njPersister, njInfoCache, njDialect, NewNewtonsoftReadableSagaData(njId));
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(stjId));
        var njRowAfterSave = await ReadStoredRow(endpointName, njId);

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            _ = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(stjId, storageSession, context);
            var njSagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(njId, storageSession, context);
            njSagaData.SimpleProperty = "Updated";
            await persister.Update(njSagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var njRowAfterUpdate = await ReadStoredRow(endpointName, njId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(njRowAfterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(njRowAfterUpdate.Metadata, Is.EqualTo(njRowAfterSave.Metadata));
            Assert.That(IsSystemTextJsonData(njRowAfterUpdate.Data), Is.False);
        }
    }

    [Test]
    public async Task NewtonsoftRowLoadedBeforeSystemTextJsonRowOfAnotherSagaIsUpdatedAsNewtonsoft()
    {
        var endpointName = "StjContextNjFirst";
        PrepareSystemTextJsonTables(endpointName);
        var njId = Guid.NewGuid();
        var stjId = Guid.NewGuid();
        var newtonsoftForNewInstances = SagaSerializationSettings.Create(null, SagaDataSerializer.Default, new Dictionary<Type, SagaDataSerializer>
        {
            [typeof(SystemTextJsonSagas.StjSaga)] = SagaDataSerializer.NewtonsoftJson
        });
        var (njPersister, njInfoCache, njDialect) = SetUpSystemTextJsonSagas(endpointName, newtonsoftForNewInstances);
        await SaveSystemTextJsonSaga(njPersister, njInfoCache, njDialect, NewNewtonsoftReadableSagaData(njId));
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(stjId));
        var njRowAfterSave = await ReadStoredRow(endpointName, njId);

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var njSagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(njId, storageSession, context);
            _ = await SagaPersister.GetByWhereClause<SystemTextJsonSagas.StjSaga.SagaData>(WhereIdEquals(), storageSession, context, AppendId(dialect, stjId), infoCache);
            njSagaData.SimpleProperty = "Updated";
            await persister.Update(njSagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var njRowAfterUpdate = await ReadStoredRow(endpointName, njId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(njRowAfterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(njRowAfterUpdate.Metadata, Is.EqualTo(njRowAfterSave.Metadata));
            Assert.That(IsSystemTextJsonData(njRowAfterUpdate.Data), Is.False);
        }
    }

    [Test]
    public async Task SystemTextJsonRowLoadedBeforeNewtonsoftRowOfAnotherSagaIsUpdatedAsSystemTextJson()
    {
        var endpointName = "StjContextStjFirst";
        PrepareSystemTextJsonTables(endpointName);
        var stjId = Guid.NewGuid();
        var njId = Guid.NewGuid();
        var newtonsoftForNewInstances = SagaSerializationSettings.Create(null, SagaDataSerializer.Default, new Dictionary<Type, SagaDataSerializer>
        {
            [typeof(SystemTextJsonSagas.StjSaga)] = SagaDataSerializer.NewtonsoftJson
        });
        var (njPersister, njInfoCache, njDialect) = SetUpSystemTextJsonSagas(endpointName, newtonsoftForNewInstances);
        await SaveSystemTextJsonSaga(njPersister, njInfoCache, njDialect, NewNewtonsoftReadableSagaData(njId));
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(stjId));

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var stjSagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(stjId, storageSession, context);
            _ = await SagaPersister.GetByWhereClause<SystemTextJsonSagas.StjSaga.SagaData>(WhereIdEquals(), storageSession, context, AppendId(dialect, njId), infoCache);
            stjSagaData.SimpleProperty = "Updated";
            await persister.Update(stjSagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var stjRowAfterUpdate = await ReadStoredRow(endpointName, stjId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stjRowAfterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(stjRowAfterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(IsSystemTextJsonData(stjRowAfterUpdate.Data), Is.True);
            Assert.That(MetadataValue(stjRowAfterUpdate.Metadata, "Originator"), Is.EqualTo("anotherOriginator"));
            Assert.That(MetadataValue(stjRowAfterUpdate.Metadata, "OriginalMessageId"), Is.EqualTo("anotherOriginalMessageId"));
        }
    }

    [Test]
    public async Task SystemTextJsonRowLoadedBeforeSystemTextJsonRowOfAnotherSagaKeepsItsOwnMetadata()
    {
        var endpointName = "StjContextTwoStj";
        PrepareSystemTextJsonTables(endpointName);
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(firstId));
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(secondId));

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var firstSagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(firstId, storageSession, context);
            _ = await SagaPersister.GetByWhereClause<SystemTextJsonSagas.StjSaga.SagaData>(WhereIdEquals(), storageSession, context, AppendId(dialect, secondId), infoCache);
            firstSagaData.SimpleProperty = "Updated";
            await persister.Update(firstSagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var firstRowAfterUpdate = await ReadStoredRow(endpointName, firstId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstRowAfterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(firstRowAfterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(MetadataValue(firstRowAfterUpdate.Metadata, "Originator"), Is.EqualTo("theOriginator"));
            Assert.That(MetadataValue(firstRowAfterUpdate.Metadata, "OriginalMessageId"), Is.EqualTo("theOriginalMessageId"));
        }
    }

    [Test]
    public async Task NewtonsoftRowLoadedBeforeSystemTextJsonRowOfAnotherSagaTypeWithTheSameIdIsUpdatedAsNewtonsoft()
    {
        var endpointName = "StjContextSameIdNjFirst";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(id));
        await SaveEndpointDefaultSaga(persister, infoCache, dialect, id);
        var njRowAfterSave = await ReadStoredRow(endpointName, id, typeof(SystemTextJsonSagas.EndpointDefaultSaga.SagaData));

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var njSagaData = await persister.Get<SystemTextJsonSagas.EndpointDefaultSaga.SagaData>(id, storageSession, context);
            _ = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, context);
            njSagaData.SimpleProperty = "Updated";
            await persister.Update(njSagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var njRowAfterUpdate = await ReadStoredRow(endpointName, id, typeof(SystemTextJsonSagas.EndpointDefaultSaga.SagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(njRowAfterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(njRowAfterUpdate.Metadata, Is.EqualTo(njRowAfterSave.Metadata));
            Assert.That(IsSystemTextJsonData(njRowAfterUpdate.Data), Is.False);
        }
    }

    [Test]
    public async Task SystemTextJsonRowLoadedBeforeNewtonsoftRowOfAnotherSagaTypeWithTheSameIdIsUpdatedAsSystemTextJson()
    {
        var endpointName = "StjContextSameIdStjFirst";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(id));
        await SaveEndpointDefaultSaga(persister, infoCache, dialect, id);

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var stjSagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, context);
            _ = await persister.Get<SystemTextJsonSagas.EndpointDefaultSaga.SagaData>(id, storageSession, context);
            stjSagaData.SimpleProperty = "Updated";
            await persister.Update(stjSagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var stjRowAfterUpdate = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stjRowAfterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(stjRowAfterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(IsSystemTextJsonData(stjRowAfterUpdate.Data), Is.True);
            Assert.That(MetadataValue(stjRowAfterUpdate.Metadata, "Originator"), Is.EqualTo("anotherOriginator"));
            Assert.That(MetadataValue(stjRowAfterUpdate.Metadata, "OriginalMessageId"), Is.EqualTo("anotherOriginalMessageId"));
        }
    }

    [Test]
    public async Task UpdateOfSagaNotLoadedInTheContextFailsWhenNewtonsoftJsonIsDisabled()
    {
        var endpointName = "StjContextSwitchOff";
        PrepareSystemTextJsonTables(endpointName);
        var loadedId = Guid.NewGuid();
        var updatedId = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(loadedId));
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(updatedId));
        var updatedSagaData = (await LoadSystemTextJsonSaga(persister, infoCache, dialect, updatedId)).Data;
        var rowBeforeUpdate = await ReadStoredRow(endpointName, updatedId);
        Exception exception;

        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);
        try
        {
            var (switchOffPersister, switchOffInfoCache, switchOffDialect) = SetUpSystemTextJsonSagas(endpointName, SagaSerializationSettings.Create(null, SagaDataSerializer.SystemTextJson, new Dictionary<Type, SagaDataSerializer>()));
            using (var connection = dbConnection())
            using (var storageSession = new StorageSession(new FakeConnectionManager(connection), switchOffInfoCache, switchOffDialect))
            {
                await storageSession.Open(null);
                var context = new ContextBag();
                _ = await switchOffPersister.Get<SystemTextJsonSagas.StjSaga.SagaData>(loadedId, storageSession, context);
                updatedSagaData.SimpleProperty = "Updated";
                exception = Assert.ThrowsAsync<Exception>(() => switchOffPersister.Update(updatedSagaData, storageSession, context));
            }
        }
        finally
        {
            AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);
        }
        var rowAfterUpdate = await ReadStoredRow(endpointName, updatedId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Message, Is.EqualTo($"Cannot update saga '{typeof(SystemTextJsonSagas.StjSaga).FullName}' with Id '{updatedId}' because no load in this context read it as a System.Text.Json row, and Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'. Load the saga with the same context before updating it."));
            Assert.That(rowAfterUpdate, Is.EqualTo(rowBeforeUpdate));
        }
    }

    [Test]
    public async Task UpdateOfSagaNotLoadedInTheContextFailsWhenNewtonsoftJsonWasDisabledAtStartup()
    {
        var endpointName = "StjContextSwitchOffAtStartup";
        PrepareSystemTextJsonTables(endpointName);
        var loadedId = Guid.NewGuid();
        var updatedId = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaDataOfAnotherOriginator(loadedId));
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(updatedId));
        var updatedSagaData = (await LoadSystemTextJsonSaga(persister, infoCache, dialect, updatedId)).Data;
        var rowBeforeUpdate = await ReadStoredRow(endpointName, updatedId);
        (SagaPersister Persister, SagaInfoCache InfoCache, SqlDialect Dialect) switchOff;
        Exception exception;

        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);
        try
        {
            switchOff = SetUpSystemTextJsonSagas(endpointName, SagaSerializationSettings.Create(null, SagaDataSerializer.SystemTextJson, new Dictionary<Type, SagaDataSerializer>()));
        }
        finally
        {
            AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);
        }
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), switchOff.InfoCache, switchOff.Dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            _ = await switchOff.Persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(loadedId, storageSession, context);
            updatedSagaData.SimpleProperty = "Updated";
            exception = Assert.ThrowsAsync<Exception>(() => switchOff.Persister.Update(updatedSagaData, storageSession, context));
        }
        var rowAfterUpdate = await ReadStoredRow(endpointName, updatedId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Message, Is.EqualTo($"Cannot update saga '{typeof(SystemTextJsonSagas.StjSaga).FullName}' with Id '{updatedId}' because no load in this context read it as a System.Text.Json row, and Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'. Load the saga with the same context before updating it."));
            Assert.That(rowAfterUpdate, Is.EqualTo(rowBeforeUpdate));
        }
    }

    [Test]
    public async Task SagaReloadedInTheContextIsUpdatedInTheFormatOfTheLaterLoad()
    {
        var endpointName = "StjContextReload";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewNewtonsoftReadableSagaData(id));
        var context = new ContextBag();

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var sagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, context);
            await storageSession.CompleteAsync();
            Assert.That(await ExecuteReleasedVersionUpdate(endpointName, sagaData, 1), Is.EqualTo(1));
        }
        var rowAfterReleasedUpdate = await ReadStoredRow(endpointName, id);

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var sagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, context);
            sagaData.SimpleProperty = "Updated";
            await persister.Update(sagaData, storageSession, context);
            await storageSession.CompleteAsync();
        }
        var rowAfterUpdate = await ReadStoredRow(endpointName, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rowAfterUpdate.Concurrency, Is.EqualTo(3));
            Assert.That(rowAfterUpdate.Metadata, Is.EqualTo(rowAfterReleasedUpdate.Metadata));
            Assert.That(IsSystemTextJsonData(rowAfterUpdate.Data), Is.False);
        }
    }

    [Test]
    public async Task SystemTextJsonUpdateWritesTransitionalCorrelationProperty()
    {
        var endpointName = "StjTransitional";
        PrepareSystemTextJsonTables(endpointName);
        var id = Guid.NewGuid();
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        var sagaData = new SystemTextJsonSagas.StjTransitionalSaga.SagaData
        {
            Id = id,
            CorrelationProperty = id.ToString(),
            TransitionalCorrelationProperty = "theTransitionalValue",
            SimpleProperty = "theSimpleProperty"
        };

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            await persister.Save(sagaData, storageSession, sagaData.CorrelationProperty);
            await storageSession.CompleteAsync();
        }

        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            var context = new ContextBag();
            var loaded = await persister.Get<SystemTextJsonSagas.StjTransitionalSaga.SagaData>(id, storageSession, context);
            loaded.SimpleProperty = "Updated";
            loaded.TransitionalCorrelationProperty = "theUpdatedTransitionalValue";
            await persister.Update(loaded, storageSession, context);
            await storageSession.CompleteAsync();
        }

        var afterUpdate = await ReadStoredRow(endpointName, id, typeof(SystemTextJsonSagas.StjTransitionalSaga.SagaData));
        SystemTextJsonSagas.StjTransitionalSaga.SagaData found;
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null);
            found = (await persister.Get<SystemTextJsonSagas.StjTransitionalSaga.SagaData>("CorrelationProperty", id.ToString(), storageSession)).Data;
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(DataFormatMarker(afterUpdate.Metadata), Is.EqualTo("SystemTextJson:2"));
            Assert.That(found.SimpleProperty, Is.EqualTo("Updated"));
            Assert.That(found.TransitionalCorrelationProperty, Is.EqualTo("theUpdatedTransitionalValue"));
        }
    }

    [Test]
    public async Task NewInstanceFormatFollowsPrecedence()
    {
        var endpointName = "StjPrecedence";
        PrepareSystemTextJsonTables(endpointName);
        var attributeId = Guid.NewGuid();
        var overriddenId = Guid.NewGuid();
        var endpointDefaultId = Guid.NewGuid();

        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(attributeId));
        await SaveEndpointDefaultSaga(persister, infoCache, dialect, endpointDefaultId);
        var attributeRow = await ReadStoredRow(endpointName, attributeId);
        var noEndpointDefaultRow = await ReadStoredRow(endpointName, endpointDefaultId, typeof(SystemTextJsonSagas.EndpointDefaultSaga.SagaData));

        PrepareSystemTextJsonTables(endpointName);
        var configured = SagaSerializationSettings.Create(null, SagaDataSerializer.SystemTextJson, new Dictionary<Type, SagaDataSerializer>
        {
            [typeof(SystemTextJsonSagas.StjSaga)] = SagaDataSerializer.NewtonsoftJson
        });
        (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName, configured);
        await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(overriddenId));
        await SaveEndpointDefaultSaga(persister, infoCache, dialect, endpointDefaultId);
        var overriddenRow = await ReadStoredRow(endpointName, overriddenId);
        var endpointDefaultRow = await ReadStoredRow(endpointName, endpointDefaultId, typeof(SystemTextJsonSagas.EndpointDefaultSaga.SagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(DataFormatMarker(attributeRow.Metadata), Is.EqualTo("SystemTextJson:1"));
            Assert.That(DataFormatMarker(noEndpointDefaultRow.Metadata), Is.Null);
            Assert.That(IsSystemTextJsonData(noEndpointDefaultRow.Data), Is.False);
            Assert.That(DataFormatMarker(overriddenRow.Metadata), Is.Null);
            Assert.That(IsSystemTextJsonData(overriddenRow.Data), Is.False);
            Assert.That(DataFormatMarker(endpointDefaultRow.Metadata), Is.EqualTo("SystemTextJson:1"));
            Assert.That(IsSystemTextJsonData(endpointDefaultRow.Data), Is.True);
        }
    }

    [Test]
    public Task ParallelUpdatesOfSystemTextJsonRowKeepStampAndDataConsistent() => RunParallelUpdates("StjParallel", 100);

    [Test]
    [Explicit("Falsifying experiment with many iterations; run on demand.")]
    public Task ParallelUpdatesOfSystemTextJsonRowKeepStampAndDataConsistentManyIterations() => RunParallelUpdates("StjParallelMany", 1000);

    async Task RunParallelUpdates(string endpointName, int iterations, CancellationToken cancellationToken = default)
    {
        PrepareSystemTextJsonTables(endpointName);
        var (persister, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        var firstWriterWins = 0;

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var againstReleasedVersion = iteration % 2 == 1;
            var id = Guid.NewGuid();
            await SaveSystemTextJsonSaga(persister, infoCache, dialect, NewSystemTextJsonSagaData(id), cancellationToken);
            var first = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id, cancellationToken);
            var second = await LoadSystemTextJsonSaga(persister, infoCache, dialect, id, cancellationToken);
            first.Data.SimpleProperty = "First";
            second.Data.SimpleProperty = "Second";

            var firstWriter = Task.Run(() => TryUpdateSystemTextJsonSaga(persister, infoCache, dialect, first, cancellationToken), cancellationToken);
            var secondWriter = againstReleasedVersion
                ? Task.Run(async () => await ExecuteReleasedVersionUpdate(endpointName, second.Data, second.Version, cancellationToken) == 1, cancellationToken)
                : Task.Run(() => TryUpdateSystemTextJsonSaga(persister, infoCache, dialect, second, cancellationToken), cancellationToken);
            var results = await Task.WhenAll(firstWriter, secondWriter);
            var stored = await ReadStoredRow(endpointName, id, cancellationToken: cancellationToken);
            firstWriterWins += results[0] ? 1 : 0;

            var stampMatchesConcurrency = DataFormatMarker(stored.Metadata) == $"SystemTextJson:{stored.Concurrency}";
            using (Assert.EnterMultipleScope())
            {
                Assert.That(results[0] ^ results[1], Is.True, $"Iteration {iteration}: exactly one writer must win.");
                Assert.That(stored.Concurrency, Is.EqualTo(2), $"Iteration {iteration}");
                Assert.That(IsSystemTextJsonData(stored.Data), Is.EqualTo(stampMatchesConcurrency), $"Iteration {iteration}: Metadata={stored.Metadata} Data={stored.Data}");
                Assert.That(IsSystemTextJsonData(stored.Data), Is.EqualTo(results[0] || !againstReleasedVersion), $"Iteration {iteration}: the stored format must be the winner's.");
            }
        }

        await TestContext.Out.WriteLineAsync($"{sqlDialect}: the first writer won {firstWriterWins} of {iterations} iterations.");
    }

    async Task<bool> TryUpdateSystemTextJsonSaga(SagaPersister persister, SagaInfoCache infoCache, SqlDialect dialect, SagaPersister.Concurrency<SystemTextJsonSagas.StjSaga.SagaData> loaded, CancellationToken cancellationToken = default)
    {
        try
        {
            await UpdateSystemTextJsonSaga(persister, infoCache, dialect, loaded, cancellationToken);
            return true;
        }
        catch (Exception exception) when (!exception.IsCausedBy(cancellationToken) && exception.Message.StartsWith("Optimistic concurrency violation"))
        {
            return false;
        }
    }

    (SagaPersister Persister, SagaInfoCache InfoCache, SqlDialect Dialect) SetUpSystemTextJsonSagas(string endpointName, SagaSerializationSettings serialization = null)
    {
        var runtimeSqlDialect = sqlDialect.Convert(schema);

        var sagaMetadataCollection = new SagaMetadataCollection();
        sagaMetadataCollection.AddRange(SagaMetadata.CreateMany([typeof(SystemTextJsonSagas.StjSaga), typeof(SystemTextJsonSagas.EndpointDefaultSaga), typeof(SystemTextJsonSagas.StjTransitionalSaga)]));

        var infoCache = new SagaInfoCache(
            versionSpecificSettings: null,
            jsonSerializer: Serializer.JsonSerializer,
            readerCreator: reader => new JsonTextReader(reader),
            writerCreator: writer => new JsonTextWriter(writer),
            tablePrefix: $"{endpointName}_",
            sqlDialect: runtimeSqlDialect,
            metadataCollection: sagaMetadataCollection,
            nameFilter: sagaName => sagaName,
            serialization: serialization);
        return (new SagaPersister(infoCache, runtimeSqlDialect), infoCache, runtimeSqlDialect);
    }

    void PrepareSystemTextJsonTables(string endpointName)
    {
        DropAndCreate(new SagaDefinition(
                tableSuffix: "StjSaga",
                name: "StjSaga",
                correlationProperty: new CorrelationProperty(name: "CorrelationProperty", type: CorrelationPropertyType.String)),
            endpointName,
            schema);
        DropAndCreate(new SagaDefinition(
                tableSuffix: "EndpointDefaultSaga",
                name: "EndpointDefaultSaga",
                correlationProperty: new CorrelationProperty(name: "CorrelationProperty", type: CorrelationPropertyType.String)),
            endpointName,
            schema);
        DropAndCreate(new SagaDefinition(
                tableSuffix: "StjTransitionalSaga",
                name: "StjTransitionalSaga",
                correlationProperty: new CorrelationProperty(name: "CorrelationProperty", type: CorrelationPropertyType.String),
                transitionalCorrelationProperty: new CorrelationProperty(name: "TransitionalCorrelationProperty", type: CorrelationPropertyType.String)),
            endpointName,
            schema);
    }

    static SystemTextJsonSagas.StjSaga.SagaData NewSystemTextJsonSagaData(Guid id) => new()
    {
        Id = id,
        Originator = "theOriginator",
        OriginalMessageId = "theOriginalMessageId",
        CorrelationProperty = id.ToString(),
        SimpleProperty = "theSimpleProperty",
        Text = NonAsciiText,
        Shape = new SystemTextJsonSagas.Circle { Name = "theCircle", R = 2.5 },
        Items = [1, 2, 3]
    };

    static SystemTextJsonSagas.StjSaga.SagaData NewSystemTextJsonSagaDataOfAnotherOriginator(Guid id)
    {
        var sagaData = NewSystemTextJsonSagaData(id);
        sagaData.Originator = "anotherOriginator";
        sagaData.OriginalMessageId = "anotherOriginalMessageId";
        return sagaData;
    }

    static ParameterAppender AppendId(SqlDialect dialect, Guid id) => (parameterBuilder, append) =>
    {
        var parameter = parameterBuilder();
        dialect.AddParameter(parameter, "Id", id);
        append(parameter);
    };

    // Released versions read only the Newtonsoft.Json-readable subset, which excludes System.Text.Json polymorphism.
    static SystemTextJsonSagas.StjSaga.SagaData NewNewtonsoftReadableSagaData(Guid id)
    {
        var sagaData = NewSystemTextJsonSagaData(id);
        sagaData.Shape = null;
        return sagaData;
    }

    async Task SaveSystemTextJsonSaga(SagaPersister persister, SagaInfoCache infoCache, SqlDialect dialect, SystemTextJsonSagas.StjSaga.SagaData sagaData, CancellationToken cancellationToken = default)
    {
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null, cancellationToken);
            await persister.Save(sagaData, storageSession, sagaData.CorrelationProperty, cancellationToken);
            await storageSession.CompleteAsync(cancellationToken);
        }
    }

    async Task SaveEndpointDefaultSaga(SagaPersister persister, SagaInfoCache infoCache, SqlDialect dialect, Guid id, CancellationToken cancellationToken = default)
    {
        var sagaData = new SystemTextJsonSagas.EndpointDefaultSaga.SagaData { Id = id, CorrelationProperty = id.ToString(), SimpleProperty = "theSimpleProperty" };
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null, cancellationToken);
            await persister.Save(sagaData, storageSession, sagaData.CorrelationProperty, cancellationToken);
            await storageSession.CompleteAsync(cancellationToken);
        }
    }

    async Task<SagaPersister.Concurrency<SystemTextJsonSagas.StjSaga.SagaData>> LoadSystemTextJsonSaga(SagaPersister persister, SagaInfoCache infoCache, SqlDialect dialect, Guid id, CancellationToken cancellationToken = default)
    {
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null, cancellationToken);
            var loaded = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, cancellationToken);
            await storageSession.CompleteAsync(cancellationToken);
            return loaded;
        }
    }

    async Task UpdateSystemTextJsonSaga(SagaPersister persister, SagaInfoCache infoCache, SqlDialect dialect, SagaPersister.Concurrency<SystemTextJsonSagas.StjSaga.SagaData> loaded, CancellationToken cancellationToken = default)
    {
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null, cancellationToken);
            await persister.Update(loaded.Data, storageSession, loaded.Version, loaded.Row, cancellationToken);
            await storageSession.CompleteAsync(cancellationToken);
        }
    }

    async Task LoadAndUpdate(SagaPersister persister, SagaInfoCache infoCache, SqlDialect dialect, Guid id, Action<SystemTextJsonSagas.StjSaga.SagaData> change, CancellationToken cancellationToken = default)
    {
        using (var connection = dbConnection())
        using (var storageSession = new StorageSession(new FakeConnectionManager(connection), infoCache, dialect))
        {
            await storageSession.Open(null, cancellationToken);
            var context = new ContextBag();
            var sagaData = await persister.Get<SystemTextJsonSagas.StjSaga.SagaData>(id, storageSession, context, cancellationToken);
            change(sagaData);
            await persister.Update(sagaData, storageSession, context, cancellationToken);
            await storageSession.CompleteAsync(cancellationToken);
        }
    }

    // The update statement that released versions run; it bumps Concurrency and leaves Metadata untouched.
    async Task<int> ExecuteReleasedVersionUpdate(string endpointName, SystemTextJsonSagas.StjSaga.SagaData sagaData, int concurrency, CancellationToken cancellationToken = default)
    {
        var (_, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        var sagaInfo = infoCache.GetInfo(typeof(SystemTextJsonSagas.StjSaga.SagaData));

        using (var connection = dbConnection())
        {
            await connection.OpenAsync(cancellationToken);
            using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
            using (var command = dialect.CreateCommand(connection))
            {
                command.Transaction = transaction;
                command.CommandText = sagaInfo.UpdateCommand;
                command.AddParameter("Id", sagaData.Id);
                command.AddParameter("PersistenceVersion", new Version(9, 1, 1));
                command.AddParameter("SagaTypeVersion", sagaInfo.CurrentVersion);
                command.AddJsonParameter("Data", sagaInfo.ToJson(sagaData));
                command.AddParameter("Concurrency", concurrency);
                var affected = await command.ExecuteNonQueryAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return affected;
            }
        }
    }

    async Task InsertSystemTextJsonSagaRow(string endpointName, Guid id, string metadata, string data = "{}", CancellationToken cancellationToken = default)
    {
        var (_, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        var sagaInfo = infoCache.GetInfo(typeof(SystemTextJsonSagas.StjSaga.SagaData));

        using (var connection = dbConnection())
        {
            await connection.OpenAsync(cancellationToken);
            using (var command = dialect.CreateCommand(connection))
            {
                command.CommandText = sagaInfo.SaveCommand;
                command.AddParameter("Id", id);
                command.AddParameter("Metadata", metadata);
                command.AddJsonParameter("Data", data);
                command.AddParameter("PersistenceVersion", StaticVersions.PersistenceVersion);
                command.AddParameter("SagaTypeVersion", sagaInfo.CurrentVersion);
                command.AddParameter("CorrelationId", id.ToString());
                await command.ExecuteNonQueryEx(cancellationToken);
            }
        }
    }

    async Task<StoredRow> ReadStoredRow(string endpointName, Guid id, Type sagaDataType = null, CancellationToken cancellationToken = default)
    {
        var (_, infoCache, dialect) = SetUpSystemTextJsonSagas(endpointName);
        var sagaInfo = infoCache.GetInfo(sagaDataType ?? typeof(SystemTextJsonSagas.StjSaga.SagaData));

        using (var connection = dbConnection())
        {
            await connection.OpenAsync(cancellationToken);
            using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
            using (var command = dialect.CreateCommand(connection))
            {
                command.Transaction = transaction;
                command.CommandText = sagaInfo.GetBySagaIdCommand;
                command.AddParameter("Id", id);
                using (var dataReader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow | CommandBehavior.SequentialAccess, cancellationToken))
                {
                    Assert.That(await dataReader.ReadAsync(cancellationToken), Is.True);
                    _ = await dataReader.GetGuidAsync(0, cancellationToken: cancellationToken);
                    _ = await dataReader.GetFieldValueAsync<string>(1, cancellationToken);
                    var concurrency = await dataReader.GetFieldValueAsync<int>(2, cancellationToken);
                    string metadata;
                    using (var textReader = dataReader.GetTextReader(3))
                    {
                        metadata = await textReader.ReadToEndAsync(cancellationToken);
                    }
                    using (var textReader = dataReader.GetTextReader(4))
                    {
                        return new StoredRow(metadata, await textReader.ReadToEndAsync(cancellationToken), concurrency);
                    }
                }
            }
        }
    }

    string WhereIdEquals() => sqlDialect switch
    {
        BuildSqlDialect.PostgreSql => "\"Id\" = @Id",
        BuildSqlDialect.Oracle => "Id = :Id",
        BuildSqlDialect.MsSqlServer => "Id = @Id",
        BuildSqlDialect.MySql => "Id = @Id",
        _ => throw new ArgumentOutOfRangeException(nameof(sqlDialect), sqlDialect, null)
    };

    static string DataFormatMarker(string metadata) => MetadataValue(metadata, "DataFormat");

    static string MetadataValue(string metadata, string key)
    {
        using var document = JsonDocument.Parse(metadata);
        return document.RootElement.TryGetProperty(key, out var value) ? value.GetString() : null;
    }

    // Newtonsoft.Json with the package settings omits the cleared Id, while System.Text.Json writes every member.
    static bool IsSystemTextJsonData(string data)
    {
        using var document = JsonDocument.Parse(data);
        return document.RootElement.TryGetProperty("Id", out _);
    }

    record StoredRow(string Metadata, string Data, int Concurrency);

    public static class SystemTextJsonSagas
    {
        [SqlSaga(NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
        public class StjSaga : Saga<StjSaga.SagaData>, IAmStartedByMessages<AMessage>
        {
            public class SagaData : ContainSagaData
            {
                public string CorrelationProperty { get; set; }
                public string SimpleProperty { get; set; }
                public string Text { get; set; }
                public Shape Shape { get; set; }
                public List<int> Items { get; set; } = [];
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.CorrelationProperty).ToMessage<AMessage>(m => m.StringId);

            public Task Handle(AMessage message, IMessageHandlerContext context) => Task.CompletedTask;
        }

        public class EndpointDefaultSaga : Saga<EndpointDefaultSaga.SagaData>, IAmStartedByMessages<AMessage>
        {
            public class SagaData : ContainSagaData
            {
                public string CorrelationProperty { get; set; }
                public string SimpleProperty { get; set; }
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.CorrelationProperty).ToMessage<AMessage>(m => m.StringId);

            public Task Handle(AMessage message, IMessageHandlerContext context) => Task.CompletedTask;
        }

        [SqlSaga(transitionalCorrelationProperty: "TransitionalCorrelationProperty", NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
        public class StjTransitionalSaga : Saga<StjTransitionalSaga.SagaData>, IAmStartedByMessages<AMessage>
        {
            public class SagaData : ContainSagaData
            {
                public string CorrelationProperty { get; set; }
                public string TransitionalCorrelationProperty { get; set; }
                public string SimpleProperty { get; set; }
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.CorrelationProperty).ToMessage<AMessage>(m => m.StringId);

            public Task Handle(AMessage message, IMessageHandlerContext context) => Task.CompletedTask;
        }

        // A one-letter member name makes jsonb and MySQL json move it in front of the "$type" discriminator.
        [JsonPolymorphic]
        [JsonDerivedType(typeof(Circle), "circle")]
        public abstract class Shape
        {
            public string Name { get; set; }
        }

        public class Circle : Shape
        {
            public double R { get; set; }
        }
    }
}
