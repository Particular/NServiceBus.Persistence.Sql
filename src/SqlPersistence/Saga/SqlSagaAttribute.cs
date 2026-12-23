namespace NServiceBus.Persistence.Sql
{
    using System;

    /// <summary>
    /// Exposes extra configuration options for storing <see cref="Saga{TSagaData}"/>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SqlSagaAttribute : Attribute
    {
        /// <summary>
        /// Provides a means to identify the Saga correlation property if it cannot be determined by inspecting the ConfigureHowToFindSaga method.
        /// Specifying the CorrelationProperty using this attribute will skip the inspection of the ConfigureHowToFindSaga method altogether.
        /// </summary>
        public string CorrelationProperty { get; }

        /// <summary>
        /// Used to transition between different properties for saga correlation.
        /// </summary>
        public string TransitionalCorrelationProperty { get; }

        /// <summary>
        /// The name of the table to use when storing the current <see cref="Saga{TSagaData}"/>.
        /// Will be appended to the value specified in <see cref="SqlPersistenceConfig.TablePrefix"/>.
        /// </summary>
        public string TableSuffix { get; }

        /// <summary>
        /// The serializer that stores the data of new instances of this saga.
        /// <see cref="SagaDataSerializer.Default"/> (the default) leaves the choice to the endpoint default in <see cref="SagaSettings"/>.
        /// A per-saga setting in <see cref="SagaSettings"/> overrides this value.
        /// Instances that already exist keep the serializer that wrote them.
        /// </summary>
        public SagaDataSerializer NewInstanceSerializer { get; set; }

        /// <summary>
        /// Exposes extra configuration options for storing <see cref="Saga{TSagaData}"/>.
        /// </summary>
        /// <param name="correlationProperty">Identifies the Saga correlation property if it cannot be determined by inspecting the ConfigureHowToFindSaga method.</param>
        /// <param name="transitionalCorrelationProperty">Used to transition between different properties for saga correlation.</param>
        /// <param name="tableSuffix">
        /// The name of the table to use when storing the current <see cref="Saga{TSagaData}"/>.
        /// Will be appended to the value specified in <see cref="SqlPersistenceConfig.TablePrefix"/>.
        /// </param>
        public SqlSagaAttribute(
            string correlationProperty = null,
            string transitionalCorrelationProperty = null,
            string tableSuffix = null)
        {
            CorrelationProperty = correlationProperty;
            TransitionalCorrelationProperty = transitionalCorrelationProperty;
            TableSuffix = tableSuffix;
        }
    }
}