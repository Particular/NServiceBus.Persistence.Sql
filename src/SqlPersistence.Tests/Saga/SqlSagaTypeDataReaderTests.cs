using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using NUnit.Framework;

[TestFixture]
public class SqlSagaTypeDataReaderTests
{
    [Test]
    public void Should_default_new_instance_serializer_without_attribute() =>
        Assert.That(Read<NoAttributeSaga>().NewInstanceSerializer, Is.EqualTo(SagaDataSerializer.Default));

    [Test]
    public void Should_default_new_instance_serializer_when_attribute_leaves_it_unset() =>
        Assert.That(Read<PositionalSaga>().NewInstanceSerializer, Is.EqualTo(SagaDataSerializer.Default));

    [Test]
    public void Should_read_new_instance_serializer_next_to_positional_arguments()
    {
        var typeData = Read<PositionalWithNamedSaga>();

        Assert.Multiple(() =>
        {
            Assert.That(typeData.NewInstanceSerializer, Is.EqualTo(SagaDataSerializer.SystemTextJson));
            Assert.That(typeData.CorrelationProperty, Is.EqualTo(nameof(TestSagaData.Correlation)));
            Assert.That(typeData.TableSuffix, Is.EqualTo("Positional"));
        });
    }

    [Test]
    public void Should_read_new_instance_serializer_next_to_named_colon_arguments()
    {
        var typeData = Read<NamedColonSaga>();

        Assert.Multiple(() =>
        {
            Assert.That(typeData.NewInstanceSerializer, Is.EqualTo(SagaDataSerializer.NewtonsoftJson));
            Assert.That(typeData.CorrelationProperty, Is.EqualTo(nameof(TestSagaData.Correlation)));
            Assert.That(typeData.TableSuffix, Is.EqualTo("NamedColon"));
        });
    }

    [Test]
    public void Should_read_new_instance_serializer_set_alone()
    {
        var typeData = Read<NamedEqualsOnlySaga>();

        Assert.Multiple(() =>
        {
            Assert.That(typeData.NewInstanceSerializer, Is.EqualTo(SagaDataSerializer.SystemTextJson));
            Assert.That(typeData.TableSuffix, Is.EqualTo(nameof(NamedEqualsOnlySaga)));
        });
    }

    static SqlSagaTypeData Read<TSaga>() where TSaga : Saga =>
        SqlSagaTypeDataReader.GetTypeData(SagaMetadata.Create<TSaga>());

    class TestSagaData : ContainSagaData
    {
        public string Correlation { get; set; }
    }

    class TestMessage
    {
        public string Correlation { get; set; }
    }

    abstract class TestSaga : Saga<TestSagaData>, IAmStartedByMessages<TestMessage>
    {
        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<TestSagaData> mapper) =>
            mapper.MapSaga(saga => saga.Correlation).ToMessage<TestMessage>(message => message.Correlation);

        public System.Threading.Tasks.Task Handle(TestMessage message, IMessageHandlerContext context) =>
            System.Threading.Tasks.Task.CompletedTask;
    }

    class NoAttributeSaga : TestSaga;

    [SqlSaga(nameof(TestSagaData.Correlation), tableSuffix: "Positional")]
    class PositionalSaga : TestSaga;

    [SqlSaga(nameof(TestSagaData.Correlation), null, "Positional", NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
    class PositionalWithNamedSaga : TestSaga;

    [SqlSaga(correlationProperty: nameof(TestSagaData.Correlation), tableSuffix: "NamedColon", NewInstanceSerializer = SagaDataSerializer.NewtonsoftJson)]
    class NamedColonSaga : TestSaga;

    [SqlSaga(NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
    class NamedEqualsOnlySaga : TestSaga;
}
