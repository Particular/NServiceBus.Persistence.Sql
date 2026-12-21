#nullable enable

namespace NServiceBus.Persistence.Sql.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Data.Common;
    using NServiceBus.Extensibility;
    using NServiceBus.Transport;
    using NUnit.Framework;

    [TestFixture]
    public class MultiTenantConnectionManagerTests
    {
        const string RoutingKey = "NServiceBus.Persistence.Sql.Routing";

        [Test]
        public void Resolves_the_tenant_once_and_records_it_on_the_context()
        {
            var callbackCalls = 0;
            var built = new List<string>();
            var manager = new MultiTenantConnectionManager(_ =>
            {
                callbackCalls++;
                return "tenant-a";
            }, tenantId =>
            {
                built.Add(tenantId);
                return null!;
            });
            var context = new ContextBag();
            var message = new IncomingMessage("id", [], Array.Empty<byte>());

            manager.Build(message, context);
            manager.Build(message, context);

            Assert.Multiple(() =>
            {
                Assert.That(callbackCalls, Is.EqualTo(1));
                Assert.That(built, Is.EqualTo(new[] { "tenant-a", "tenant-a" }));
                Assert.That(context.Get<string>(RoutingKey), Is.EqualTo("sql-tenant:tenant-a"));
            });
        }

        [Test]
        public void Child_contexts_reuse_the_tenant_resolved_on_the_parent()
        {
            var callbackCalls = 0;
            var manager = new MultiTenantConnectionManager(_ =>
            {
                callbackCalls++;
                return "tenant-a";
            }, _ => null!);
            var parent = new ContextBag();
            var message = new IncomingMessage("id", [], Array.Empty<byte>());

            manager.Build(message, parent);
            manager.Build(message, new ContextBag(parent));

            Assert.That(callbackCalls, Is.EqualTo(1));
        }

        [Test]
        public void A_routing_value_on_the_context_selects_the_tenant_without_the_callback()
        {
            string? builtFor = null;
            var manager = new MultiTenantConnectionManager(_ => throw new InvalidOperationException("The callback must not run."), tenantId =>
            {
                builtFor = tenantId;
                return null!;
            });
            var context = new ContextBag();
            context.Set(RoutingKey, "sql-tenant:tenant-b");

            manager.Build(new IncomingMessage("id", [], Array.Empty<byte>()), context);

            Assert.That(builtFor, Is.EqualTo("tenant-b"));
        }

        [Test]
        public void A_routing_value_from_another_persistence_is_rejected()
        {
            var manager = new MultiTenantConnectionManager(_ => "tenant-a", _ => null!);
            var context = new ContextBag();
            context.Set(RoutingKey, "cosmos:partition");

            Assert.Throws<Exception>(() => manager.Build(new IncomingMessage("id", [], Array.Empty<byte>()), context));
        }

        [Test]
        public void A_missing_tenant_still_fails_and_records_nothing()
        {
            var manager = new MultiTenantConnectionManager(_ => null, _ => null!);
            var context = new ContextBag();

            Assert.Throws<Exception>(() => manager.Build(new IncomingMessage("id", [], Array.Empty<byte>()), context));
            Assert.That(context.TryGet<string>(RoutingKey, out _), Is.False);
        }

        [Test]
        public void Builds_without_a_context_as_before()
        {
            DbConnection? connection = null;
            var manager = new MultiTenantConnectionManager(_ => "tenant-a", _ => connection!);

            Assert.DoesNotThrow(() => manager.Build(new IncomingMessage("id", [], Array.Empty<byte>()), null!));
        }
    }
}
