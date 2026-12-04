namespace SqlPersistence.CompatibilityHarness;

using System;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Persistence.Sql;

public abstract class CompatMessage : ICommand
{
    public Guid CorrelationId { get; set; }
    public string Step { get; set; }
}

public class SubsetMessage : CompatMessage;
public class HighPrecisionDecimalMessage : CompatMessage;
public class RenamedPropertyMessage : CompatMessage;
public class NonPublicMemberMessage : CompatMessage;
public class InitializerMessage : CompatMessage;
public class NamingPolicyMessage : CompatMessage;
public class StjDiscriminatorMessage : CompatMessage;
public class NewtonsoftDiscriminatorMessage : CompatMessage;

public abstract class CompatSaga<TSagaData, TMessage> : Saga<TSagaData>, IAmStartedByMessages<TMessage>
    where TSagaData : CompatSagaData, new()
    where TMessage : CompatMessage
{
    protected override void ConfigureHowToFindSaga(SagaPropertyMapper<TSagaData> mapper) =>
        mapper.MapSaga(saga => saga.CorrelationId).ToMessage<TMessage>(message => message.CorrelationId);

    public Task Handle(TMessage message, IMessageHandlerContext context)
    {
        SagaObserver.Visit(Data, message.Step, context.MessageId);
        return Task.CompletedTask;
    }
}

[SqlSaga(tableSuffix: "S11_Subset")]
public class SubsetSaga : CompatSaga<SubsetSagaData, SubsetMessage>;

[SqlSaga(tableSuffix: "S11_HighPrecisionDecimal")]
public class HighPrecisionDecimalSaga : CompatSaga<HighPrecisionDecimalSagaData, HighPrecisionDecimalMessage>;

[SqlSaga(tableSuffix: "S11_RenamedProperty")]
public class RenamedPropertySaga : CompatSaga<RenamedPropertySagaData, RenamedPropertyMessage>;

[SqlSaga(tableSuffix: "S11_NonPublicMember")]
public class NonPublicMemberSaga : CompatSaga<NonPublicMemberSagaData, NonPublicMemberMessage>;

[SqlSaga(tableSuffix: "S11_Initializer")]
public class InitializerSaga : CompatSaga<InitializerSagaData, InitializerMessage>;

[SqlSaga(tableSuffix: "S11_NamingPolicy")]
public class NamingPolicySaga : CompatSaga<NamingPolicySagaData, NamingPolicyMessage>;

[SqlSaga(tableSuffix: "S11_StjDiscriminator")]
public class StjDiscriminatorSaga : CompatSaga<StjDiscriminatorSagaData, StjDiscriminatorMessage>;

[SqlSaga(tableSuffix: "S11_NjDiscriminator")]
public class NewtonsoftDiscriminatorSaga : CompatSaga<NewtonsoftDiscriminatorSagaData, NewtonsoftDiscriminatorMessage>;
