namespace NServiceBus.Persistence.Sql.Tests
{
    using System;
    using NServiceBus.Extensibility;
    using NServiceBus.Transport;
    using NUnit.Framework;

    [TestFixture]
    public class SagaTimeoutRoutingTests
    {
        [Test]
        public void GetRouting_returns_the_tenant_recorded_while_opening_a_connection()
        {
            var manager = new MultiTenantConnectionManager(_ => "tenant-a", _ => null);
            var context = new ContextBag();
            manager.Build(new IncomingMessage("id", [], Array.Empty<byte>()), context);

            Assert.That(new SagaTimeoutRouting().GetRouting(new ContextBag(context)), Is.EqualTo("sql-tenant:tenant-a"));
        }

        [Test]
        public void GetRouting_is_null_before_a_connection_was_opened()
        {
            Assert.That(new SagaTimeoutRouting().GetRouting(new ContextBag()), Is.Null);
        }

        [Test]
        public void ApplyRouting_selects_the_tenant_without_calling_the_callback()
        {
            string builtFor = null;
            var manager = new MultiTenantConnectionManager(_ => throw new InvalidOperationException("callback"), tenant =>
            {
                builtFor = tenant;
                return null;
            });
            var context = new ContextBag();

            new SagaTimeoutRouting().ApplyRouting("sql-tenant:tenant-b", context);
            manager.Build(new IncomingMessage("id", [], Array.Empty<byte>()), context);

            Assert.That(builtFor, Is.EqualTo("tenant-b"));
        }
    }
}
