namespace AnalyzerTests;

using Microsoft.CodeAnalysis;
using NServiceBus.Persistence.Sql;
using NServiceBus.Persistence.Sql.Analyzer;
using NUnit.Framework;
using Particular.AnalyzerTesting;

public class SagaMetadataGeneratorTests
{
    [SetUp]
    public void LoadDependencies()
    {
        // Force load of the assemblies, which are then available to all the tests
        MetadataReference.CreateFromFile(typeof(IMessage).Assembly.Location);
        MetadataReference.CreateFromFile(typeof(EndpointConfiguration).Assembly.Location);
        MetadataReference.CreateFromFile(typeof(SqlSagaAttribute).Assembly.Location);
    }

    [Test]
    [TestCase("string")]
    [TestCase("long")]
    [TestCase("ulong")]
    [TestCase("int")]
    [TestCase("uint")]
    [TestCase("short")]
    [TestCase("ushort")]
    [TestCase("Guid")]

    public void BasicSaga(string correlationType)
    {
        var usingSystem = correlationType == "Guid" ? "using System;" : "";
        var code = $$"""
                   {{usingSystem}}
                   using System.Threading.Tasks;
                   using NServiceBus;

                   namespace My.NameSpace;

                   public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                   {
                       protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                       {
                           mapper.MapSaga(saga => saga.OrderId)
                               .ToMessage<StartOrder>(message => message.OrderId);
                       }
                       public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                   }
                   public class OrderSagaData : ContainSagaData
                   {
                       public {{correlationType}} OrderId { get; set; }
                   }
                   public record class StartOrder({{correlationType}} OrderId);
                   """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .WithScenarioName(correlationType)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void BasicSagaWithCorrelationOnDataBaseClass()
    {
        var code = """
                   using System.Threading.Tasks;
                   using NServiceBus;

                   namespace My.NameSpace;

                   public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                   {
                       protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                       {
                           mapper.MapSaga(saga => saga.OrderId)
                               .ToMessage<StartOrder>(message => message.OrderId);
                       }
                       public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                   }
                   public class OrderSagaData : BaseSagaData { }
                   public class BaseSagaData : ContainSagaData
                   {
                       public string OrderId { get; set; }
                   }
                   public record class StartOrder(string OrderId);
                   """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void WithTransitionalCorrelationId()
    {
        var code = $$"""
                     using System.Threading.Tasks;
                     using NServiceBus;
                     using NServiceBus.Persistence.Sql;

                     [SqlSaga(transitionalCorrelationProperty: nameof(OrderSagaData.TransitionalId))]
                     public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                     {
                         protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                         {
                             mapper.MapSaga(saga => saga.OrderId)
                                 .ToMessage<StartOrder>(message => message.OrderId);
                         }
                         public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                     }
                     public class OrderSagaData : ContainSagaData
                     {
                         public string OrderId { get; set; }
                         public string TransitionalId { get; set; }
                     }
                     public record class StartOrder(string OrderId);
                     """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void WithTransitionalCorrelationIdOnBaseClass()
    {
        var code = $$"""
                     using System.Threading.Tasks;
                     using NServiceBus;
                     using NServiceBus.Persistence.Sql;

                     [SqlSaga(transitionalCorrelationProperty: nameof(OrderSagaDataBase.TransitionalId))]
                     public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                     {
                         protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                         {
                             mapper.MapSaga(saga => saga.OrderId)
                                 .ToMessage<StartOrder>(message => message.OrderId);
                         }
                         public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                     }
                     public class OrderSagaData : OrderSagaDataBase
                     {
                         public string OrderId { get; set; }
                     }
                     public class OrderSagaDataBase : ContainSagaData
                     {
                        public string TransitionalId { get; set; }
                     }
                     public record class StartOrder(string OrderId);
                     """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void WithCustomTableSuffix()
    {
        var code = $$"""
                     using System.Threading.Tasks;
                     using NServiceBus;
                     using NServiceBus.Persistence.Sql;

                     [SqlSaga(tableSuffix: "CustomTableName")]
                     public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                     {
                         protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                         {
                             mapper.MapSaga(saga => saga.OrderId)
                                 .ToMessage<StartOrder>(message => message.OrderId);
                         }
                         public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                     }
                     public class OrderSagaData : ContainSagaData
                     {
                         public string OrderId { get; set; }
                     }
                     public record class StartOrder(string OrderId);
                     """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void EverythingFullyQualified()
    {
        var code = $$"""
                     namespace User.NameSpace;

                     [NServiceBus.Persistence.Sql.SqlSaga(tableSuffix: "CustomTableName")]
                     public class OrderSaga : NServiceBus.Saga<OrderSagaData>, NServiceBus.IAmStartedByMessages<User.NameSpace.StartOrder>
                     {
                         protected override void ConfigureHowToFindSaga(NServiceBus.SagaPropertyMapper<OrderSagaData> mapper)
                         {
                             mapper.MapSaga(saga => saga.OrderId)
                                 .ToMessage<StartOrder>(message => message.OrderId);
                         }
                         public System.Threading.Tasks.Task Handle(User.NameSpace.StartOrder message, NServiceBus.IMessageHandlerContext context) => System.Threading.Tasks.Task.CompletedTask;
                     }
                     public class OrderSagaData : NServiceBus.ContainSagaData
                     {
                         public string OrderId { get; set; }
                     }
                     public record class StartOrder(string OrderId);
                     """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void OnlyFindersNoCorrelation()
    {
        var code = $$"""
                     using System.Threading;
                     using System.Threading.Tasks;
                     using NServiceBus;
                     using NServiceBus.Extensibility;
                     using NServiceBus.Persistence;
                     using NServiceBus.Sagas;

                     namespace My.NameSpace;

                     public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                     {
                         protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                         {
                             mapper.ConfigureFinderMapping<StartOrder, FindByStartOrder>();
                         }
                         public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                     }
                     public class OrderSagaData : ContainSagaData
                     {
                         public string OrderId { get; set; }
                     }
                     public record class StartOrder(string OrderId);
                     public class FindByStartOrder : ISagaFinder<OrderSagaData, StartOrder>
                     {
                         public Task<OrderSagaData> FindBy(StartOrder message, ISynchronizedStorageSession session, IReadOnlyContextBag context, CancellationToken cancellationToken = default)
                         {
                             // Completely invalid in real life but simple for the test
                             return Task.FromResult(new OrderSagaData());
                         }
                     }
                     """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    public void ExpressionBodiedMethod()
    {
        var code = $$"""
                     using System.Threading.Tasks;
                     using NServiceBus;

                     public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                     {
                         protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                            => mapper.MapSaga(saga => saga.OrderId).ToMessage<StartOrder>(message => message.OrderId);

                         public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                     }
                     public class OrderSagaData : ContainSagaData
                     {
                         public string OrderId { get; set; }
                     }
                     public record class StartOrder(string OrderId);
                     """;

        SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
            .WithSource(code)
            .Run()
            .Approve()
            .AssertRunsAreEqual();
    }

    [Test]
    [TestCase("positional", "SqlSaga(\"OrderId\", \"LegacyOrderId\", \"CustomTableName\"{0})", "SystemTextJson")]
    [TestCase("positional", "SqlSaga(\"OrderId\", \"LegacyOrderId\", \"CustomTableName\"{0})", "NewtonsoftJson")]
    [TestCase("namedColon", "SqlSaga(correlationProperty: \"OrderId\", transitionalCorrelationProperty: \"LegacyOrderId\", tableSuffix: \"CustomTableName\"{0})", "SystemTextJson")]
    [TestCase("namedColon", "SqlSaga(correlationProperty: \"OrderId\", transitionalCorrelationProperty: \"LegacyOrderId\", tableSuffix: \"CustomTableName\"{0})", "NewtonsoftJson")]
    [TestCase("namedEqualsOnly", "SqlSaga({0})", "SystemTextJson")]
    [TestCase("namedEqualsOnly", "SqlSaga({0})", "NewtonsoftJson")]
    [TestCase("mixed", "SqlSaga(\"OrderId\", tableSuffix: \"CustomTableName\"{0})", "SystemTextJson")]
    [TestCase("mixed", "SqlSaga(\"OrderId\", tableSuffix: \"CustomTableName\"{0})", "NewtonsoftJson")]
    public void NewInstanceSerializerDoesNotChangeOutput(string argumentForm, string attributeTemplate, string serializer)
    {
        var namedProperty = $"NewInstanceSerializer = SagaDataSerializer.{serializer}";
        var attributeWithProperty = attributeTemplate.Contains("({0})")
            ? string.Format(attributeTemplate, namedProperty)
            : string.Format(attributeTemplate, $", {namedProperty}");
        var attributeWithoutProperty = attributeTemplate.Contains("({0})")
            ? "SqlSaga"
            : string.Format(attributeTemplate, "");

        var withProperty = RunWithAttribute(attributeWithProperty)
            .WithScenarioName(argumentForm)
            .Run()
            .Approve()
            .AssertRunsAreEqual()
            .GetCompilationOutput();
        var withoutProperty = RunWithAttribute(attributeWithoutProperty)
            .Run()
            .GetCompilationOutput();

        Assert.That(withProperty, Is.EqualTo(withoutProperty));

        static SourceGeneratorTest RunWithAttribute(string attribute)
        {
            var code = $$"""
                         using System.Threading.Tasks;
                         using NServiceBus;
                         using NServiceBus.Persistence.Sql;

                         [{{attribute}}]
                         public class OrderSaga : Saga<OrderSagaData>, IAmStartedByMessages<StartOrder>
                         {
                             protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
                             {
                                 mapper.MapSaga(saga => saga.OrderId)
                                     .ToMessage<StartOrder>(message => message.OrderId);
                             }
                             public Task Handle(StartOrder message, IMessageHandlerContext context) => Task.CompletedTask;
                         }
                         public class OrderSagaData : ContainSagaData
                         {
                             public string OrderId { get; set; }
                             public string LegacyOrderId { get; set; }
                         }
                         public record class StartOrder(string OrderId);
                         """;

            return SourceGeneratorTest.ForIncrementalGenerator<SagaMetadataGenerator>()
                .WithSource(code);
        }
    }
}
