using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus;
using NServiceBus.AcceptanceTesting;
using NServiceBus.AcceptanceTesting.Customization;
using NServiceBus.AcceptanceTests;
using NServiceBus.AcceptanceTests.EndpointTemplates;
using NServiceBus.Configuration.AdvancedExtensibility;
using NServiceBus.Features;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NServiceBus.Transport;
using NUnit.Framework;

[TestFixture]
public class When_controlling_saga_timeouts_with_multi_tenant : NServiceBusAcceptanceTest
{
    const string Tenant = "TenantTimeouts";
    const string TenantHeader = "TenantId";
    const string RoutingHeader = "NServiceBus.SagaTimeouts.Routing";

    [OneTimeSetUp]
    public void SetUpTenantDatabase() => MsSqlMicrosoftDataClientConnectionBuilder.MultiTenant.Setup(Tenant);

    [OneTimeTearDown]
    public void TearDownTenantDatabase() => MsSqlMicrosoftDataClientConnectionBuilder.MultiTenant.TearDown(Tenant);

    [Test]
    public async Task A_control_command_should_reach_the_tenant_database_of_the_saga_through_the_routing_header()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<TenantEndpoint>(b => b.When(session =>
            {
                var options = new SendOptions();
                options.SetHeader(TenantHeader, Tenant);
                options.RouteToThisEndpoint();
                return session.Send(new StartSaga { CorrelationId = Guid.NewGuid() }, options);
            }))
            .Done(c => c.FiredName != null && c.Events.Any(e => e.Type.EndsWith("TimeoutRescheduled")))
            .Run();

        var requested = context.Events.Single(e => e.Type.EndsWith("TimeoutRequested"));
        var rescheduled = context.Events.Single(e => e.Type.EndsWith("TimeoutRescheduled"));

        Assert.Multiple(() =>
        {
            Assert.That(requested.Body["routing"]!.GetValue<string>(), Is.EqualTo($"sql-tenant:{Tenant}"));
            Assert.That(rescheduled.Body["routing"]!.GetValue<string>(), Is.EqualTo($"sql-tenant:{Tenant}"));
            Assert.That(context.FiredName, Is.EqualTo("edited"));
            Assert.That(context.FiredDatabase, Is.EqualTo("nservicebus_tenanttimeouts"));
            Assert.That(context.TenantCallbackMessages, Does.Not.Contain("NServiceBus.SagaTimeouts.RescheduleTimeout"),
                "A control command selects the tenant from the routing header, so the tenant callback does not run for it");
        });
    }

    public record ReceivedEvent(string Type, JsonNode Body);

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<ReceivedEvent> EventQueue { get; } = new();
        public ReceivedEvent[] Events => [.. EventQueue];
        public ConcurrentQueue<string> CallbackQueue { get; } = new();
        public string[] TenantCallbackMessages => [.. CallbackQueue];
        public string FiredName { get; set; }
        public string FiredDatabase { get; set; }
        public IMessageDispatcher Dispatcher { get; set; }
        public int Sent;
    }

    public class FakeTimeoutManagement : EndpointConfigurationBuilder
    {
        public FakeTimeoutManagement() => EndpointSetup<DefaultServer>((c, r) => c.Pipeline.Register(new Capture((Context)r.ScenarioContext), "Captures platform messages"));

        class Capture(Context testContext) : Behavior<IIncomingPhysicalMessageContext>
        {
            public override async Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
            {
                var type = context.MessageHeaders[Headers.EnclosedMessageTypes];
                var body = JsonNode.Parse(context.Message.Body.Span)!;
                testContext.EventQueue.Enqueue(new ReceivedEvent(type, body));

                if (type.EndsWith("TimeoutRequested") && Interlocked.Exchange(ref testContext.Sent, 1) == 0)
                {
                    await SendReschedule(testContext, body);
                }
            }

            static async Task SendReschedule(Context testContext, JsonNode requested)
            {
                var payload = Convert.FromBase64String(requested["payload"]!["bytes"]!.GetValue<string>());
                var edited = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(payload).Replace("reported", "edited"));
                var command = new JsonObject
                {
                    ["operationId"] = "op-1",
                    ["sagaType"] = requested["sagaType"]!.GetValue<string>(),
                    ["sagaId"] = requested["sagaId"]!.GetValue<string>(),
                    ["timeoutId"] = requested["timeoutId"]!.GetValue<string>(),
                    ["expectedVersion"] = 1,
                    ["dueUtc"] = DateTimeOffset.UtcNow.AddSeconds(1),
                    ["payload"] = new JsonObject
                    {
                        ["contentType"] = requested["payload"]!["contentType"]!.GetValue<string>(),
                        ["bytes"] = Convert.ToBase64String(edited)
                    }
                };
                var headers = new Dictionary<string, string>
                {
                    [Headers.EnclosedMessageTypes] = "NServiceBus.SagaTimeouts.RescheduleTimeout",
                    [Headers.ContentType] = "application/vnd.particular.control+json",
                    ["NServiceBus.SagaTimeouts.Protocol"] = "saga-timeouts/1.0",
                    ["NServiceBus.InfrastructureMessage"] = "true",
                    // ServiceControl sends back the routing value it stored with the timeout.
                    [RoutingHeader] = requested["routing"]!.GetValue<string>()
                };
                var message = new OutgoingMessage(Guid.NewGuid().ToString(), headers, Encoding.UTF8.GetBytes(command.ToJsonString()));
                await testContext.Dispatcher.Dispatch(new TransportOperations(new TransportOperation(message, new UnicastAddressTag(requested["controlQueue"]!.GetValue<string>()))), new TransportTransaction());
            }
        }
    }

    public class TenantEndpoint : EndpointConfigurationBuilder
    {
        public TenantEndpoint() => EndpointSetup<DefaultServer>((c, r) =>
        {
            var testContext = (Context)r.ScenarioContext;
            var persistence = c.UsePersistence<SqlPersistence>();
            persistence.MultiTenantConnectionBuilder(message =>
            {
                testContext.CallbackQueue.Enqueue(message.Headers.GetValueOrDefault(Headers.EnclosedMessageTypes) ?? "");
                // Timeout messages sent by the saga carry the routing header instead of the user's tenant header.
                if (message.Headers.TryGetValue(TenantHeader, out var tenant))
                {
                    return tenant;
                }

                return message.Headers.TryGetValue(RoutingHeader, out var routing) ? routing["sql-tenant:".Length..] : null;
            }, tenantId => MsSqlMicrosoftDataClientConnectionBuilder.MultiTenant.Build(tenantId));
            persistence.EnableSagaTimeoutManagementForMultiTenancy();

            c.ReportSagaTimeoutsToServiceControl(NServiceBus.AcceptanceTesting.Customization.Conventions.EndpointNamingConvention(typeof(FakeTimeoutManagement)));
            c.GetSettings().Set("ControlTestContext", testContext);
            c.EnableFeature<CaptureDispatcher>();

            var tablePrefix = c.GetSettings().EndpointName().Replace(".", "_");
            c.RegisterStartupTask(sp => new CreateTenantTables(tablePrefix));
        });

        class CreateTenantTables(string tablePrefix) : FeatureStartupTask
        {
            protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
            {
                using var connection = MsSqlMicrosoftDataClientConnectionBuilder.MultiTenant.Build(Tenant);
                connection.Open();
                var definition = new SagaDefinition(
                    tableSuffix: nameof(TenantSaga),
                    name: nameof(TenantSaga),
                    correlationProperty: new CorrelationProperty(nameof(TenantSaga.TenantSagaData.CorrelationId), CorrelationPropertyType.Guid));
                connection.ExecuteCommand(SagaScriptBuilder.BuildDropScript(definition, BuildSqlDialect.MsSqlServer), tablePrefix);
                connection.ExecuteCommand(SagaScriptBuilder.BuildCreateScript(definition, BuildSqlDialect.MsSqlServer), tablePrefix);
                return Task.CompletedTask;
            }

            protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }

        class CaptureDispatcher : Feature
        {
            protected override void Setup(FeatureConfigurationContext context)
            {
                var testContext = context.Settings.Get<Context>("ControlTestContext");
                context.RegisterStartupTask(sp => new Capture(testContext, sp.GetRequiredService<IMessageDispatcher>()));
            }

            class Capture(Context testContext, IMessageDispatcher dispatcher) : FeatureStartupTask
            {
                protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
                {
                    testContext.Dispatcher = dispatcher;
                    return Task.CompletedTask;
                }

                protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
            }
        }

        [Saga]
        public class TenantSaga(Context testContext) : Saga<TenantSaga.TenantSagaData>, IAmStartedByMessages<StartSaga>, IHandleTimeouts<TenantTimeout>
        {
            public async Task Handle(StartSaga message, IMessageHandlerContext context) =>
                _ = await ScheduleTimeout(context, TimeSpan.FromHours(1), new TenantTimeout { Name = "reported" });

            public Task Timeout(TenantTimeout state, IMessageHandlerContext context)
            {
                testContext.FiredDatabase = context.SynchronizedStorageSession.SqlPersistenceSession().Connection.Database;
                testContext.FiredName = state.Name;
                return Task.CompletedTask;
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<TenantSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId);

            public class TenantSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class StartSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class TenantTimeout
    {
        public string Name { get; set; }
    }
}
