namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using static ReflectionDisabledSagas;

static class SourceGeneratedSagaRoundTrip
{
    public static async Task Run(PostgreSqlSagaStore store, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        await store.Save(new ContextSaga.SagaData
        {
            Id = id,
            Originator = "theOriginator",
            OriginalMessageId = "theOriginalMessageId",
            CorrelationProperty = id.ToString(),
            Name = "Zürich",
            Count = 1,
            Items = ["first"],
            Address = new Address { Street = "Main", City = "Bern" }
        }, id.ToString(), cancellationToken);
        var afterSave = await store.ReadRow(typeof(ContextSaga.SagaData), id, cancellationToken);

        await store.GetAndUpdate<ContextSaga.SagaData>(id, sagaData =>
        {
            sagaData.Count++;
            sagaData.Items.Add("second");
            sagaData.Address.City = "Basel";
        }, cancellationToken);
        var afterUpdate = await store.ReadRow(typeof(ContextSaga.SagaData), id, cancellationToken);
        var loaded = await store.Get<ContextSaga.SagaData>(id, cancellationToken);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterSave.DataFormat, Is.EqualTo("SystemTextJson:1"));
            Assert.That(afterSave.Concurrency, Is.EqualTo(1));
            Assert.That(afterUpdate.DataFormat, Is.EqualTo("SystemTextJson:2"));
            Assert.That(afterUpdate.Concurrency, Is.EqualTo(2));
            Assert.That(loaded.Id, Is.EqualTo(id));
            Assert.That(loaded.Originator, Is.EqualTo("theOriginator"));
            Assert.That(loaded.OriginalMessageId, Is.EqualTo("theOriginalMessageId"));
            Assert.That(loaded.CorrelationProperty, Is.EqualTo(id.ToString()));
            Assert.That(loaded.Name, Is.EqualTo("Zürich"));
            Assert.That(loaded.Count, Is.EqualTo(2));
            Assert.That(loaded.Items, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(loaded.Address.City, Is.EqualTo("Basel"));
        }
    }
}
