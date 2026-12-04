namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

static class ReflectionDisabledSagas
{
    [SqlSaga(NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
    public class ContextSaga : Saga<ContextSaga.SagaData>, IAmStartedByMessages<StartMessage>
    {
        public class SagaData : ContainSagaData
        {
            public string CorrelationProperty { get; set; }
            public string Name { get; set; }
            public int Count { get; set; }
            public List<string> Items { get; set; } = [];
            public Address Address { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.CorrelationProperty).ToMessage<StartMessage>(m => m.CorrelationProperty);

        public Task Handle(StartMessage message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    [SqlSaga(NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
    public class MissingFromContextSaga : Saga<MissingFromContextSaga.SagaData>, IAmStartedByMessages<StartMessage>
    {
        public class SagaData : ContainSagaData
        {
            public string CorrelationProperty { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.CorrelationProperty).ToMessage<StartMessage>(m => m.CorrelationProperty);

        public Task Handle(StartMessage message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public class NewtonsoftJsonSaga : Saga<NewtonsoftJsonSaga.SagaData>, IAmStartedByMessages<StartMessage>
    {
        public class SagaData : ContainSagaData
        {
            public string CorrelationProperty { get; set; }
            public string Name { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.CorrelationProperty).ToMessage<StartMessage>(m => m.CorrelationProperty);

        public Task Handle(StartMessage message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public class Address
    {
        public string Street { get; set; }
        public string City { get; set; }
    }

    public class StartMessage : IMessage
    {
        public string CorrelationProperty { get; set; }
    }
}

[JsonSerializable(typeof(ReflectionDisabledSagas.ContextSaga.SagaData))]
partial class ReflectionDisabledSagaDataContext : JsonSerializerContext;
