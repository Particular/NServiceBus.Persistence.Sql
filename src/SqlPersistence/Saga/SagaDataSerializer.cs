namespace NServiceBus.Persistence.Sql
{
    /// <summary>
    /// Selects the serializer that stores the data of new saga instances.
    /// Existing instances keep the serializer that wrote them, whatever this value is.
    /// </summary>
    public enum SagaDataSerializer
    {
        /// <summary>
        /// No choice at this level. The next level in the precedence order decides:
        /// the per-saga setting in <see cref="SagaSettings"/>, then <see cref="SqlSagaAttribute.NewInstanceSerializer"/>,
        /// then the endpoint default in <see cref="SagaSettings"/>. When no level chooses, Newtonsoft.Json is used.
        /// </summary>
        Default = 0,

        /// <summary>
        /// Newtonsoft.Json with the settings configured through <see cref="SagaSettings.JsonSettings"/>
        /// and the related Newtonsoft.Json hooks.
        /// </summary>
        NewtonsoftJson = 1,

        /// <summary>
        /// System.Text.Json with the options configured through <see cref="SagaSettings.SystemTextJsonOptions"/>.
        /// </summary>
        SystemTextJson = 2
    }
}
