namespace NServiceBus
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using Configuration.AdvancedExtensibility;

    public static partial class SqlPersistenceConfig
    {
        internal const string SagaTimeoutsForMultiTenancySettingsKey = "SqlPersistence.SagaTimeoutsForMultiTenancy";

        /// <summary>
        /// Allows sagas to use timeout management when the endpoint uses <c>MultiTenantConnectionBuilder</c>.
        /// </summary>
        /// <remarks>
        /// SQL Persistence cannot check the tenant databases at startup. Before calling this method, deploy the saga scripts to every tenant database,
        /// because the timeouts tables are read whenever a saga is loaded.
        /// </remarks>
        [Experimental("NSBEXP0001")]
        public static void EnableSagaTimeoutManagementForMultiTenancy(this PersistenceExtensions<SqlPersistence> configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            configuration.GetSettings().Set(SagaTimeoutsForMultiTenancySettingsKey, true);
        }
    }
}
