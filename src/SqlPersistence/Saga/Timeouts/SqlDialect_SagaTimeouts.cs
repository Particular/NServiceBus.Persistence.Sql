namespace NServiceBus
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.Reflection;
    using System.Text;

    public partial class SqlDialect
    {
        internal enum TimeoutParameter
        {
            DueUtc,
            Payload,
            LongText
        }

        internal abstract string GetSagaTimeoutsTableName(string tablePrefix, string tableSuffix);

        // The command text is built once per saga, so the statements below stay plain strings.
        internal virtual SagaTimeoutCommands BuildSagaTimeoutCommands(string timeoutsTableName) =>
            new(timeoutsTableName, this);

        internal abstract string BuildTimeoutProbeStatement(string timeoutsTableName, string sagaTableName, string sagaCondition);

        internal virtual bool SupportsBatchedTimeoutProbe => true;

        internal virtual string Column(string name) => name;

        internal virtual string ParameterPrefix => "@";

        internal virtual bool TimeoutsTableNameIsTooLong(string tablePrefix, string tableSuffix) => false;

        internal abstract (string CommandText, string TableName) BuildTimeoutsTableExistsCommand(string tablePrefix, string tableSuffix);

        internal virtual void ConfigureTimeoutParameter(DbParameter parameter, TimeoutParameter kind)
        {
        }

        internal sealed class SagaTimeoutCommands
        {
            public SagaTimeoutCommands(string tableName, SqlDialect dialect)
            {
                var p = dialect.ParameterPrefix;
                string C(string name) => dialect.Column(name);

                const string selectColumns = "TimeoutId, MessageId, Version, TypeName, DueUtc, ContentType, Headers, Payload";
                var select = "select " + string.Join(", ", Array.ConvertAll(selectColumns.Split(", "), C)) + $" from {tableName}";
                var sagaIs = $"{C("SagaId")} = {p}SagaId";

                Probe = dialect.BuildTimeoutProbeStatement(tableName, null, null);
                Get = $"{select} where {sagaIs} and {C("TimeoutId")} = {p}TimeoutId";
                Insert = $"insert into {tableName} ({C("SagaId")}, {C("TimeoutId")}, {C("MessageId")}, {C("Version")}, {C("TypeName")}, {C("DueUtc")}, {C("ContentType")}, {C("Payload")}, {C("Headers")}) " +
                         $"values ({p}SagaId, {p}TimeoutId, {p}MessageId, {p}Version, {p}TypeName, {p}DueUtc, {p}ContentType, {p}Payload, {p}Headers)";
                Update = $"update {tableName} set {C("MessageId")} = {p}MessageId, {C("Version")} = {p}Version, {C("DueUtc")} = {p}DueUtc, {C("ContentType")} = {p}ContentType, {C("Payload")} = {p}Payload, {C("Headers")} = {p}Headers " +
                         $"where {sagaIs} and {C("TimeoutId")} = {p}TimeoutId";
                Delete = $"delete from {tableName} where {sagaIs} and {C("TimeoutId")} = {p}TimeoutId";
                enumerate = (select, sagaIs, p, C);
            }

            public string Probe { get; }
            public string Get { get; }
            public string Insert { get; }
            public string Update { get; }
            public string Delete { get; }

            public string BuildEnumerate(bool typeName, bool dueFrom, bool dueTo)
            {
                var (select, sagaIs, p, c) = enumerate;
                var builder = new StringBuilder(select).Append(" where ").Append(sagaIs);
                if (typeName)
                {
                    builder.Append($" and {c("TypeName")} = {p}TypeName");
                }
                if (dueFrom)
                {
                    builder.Append($" and {c("DueUtc")} >= {p}DueFrom");
                }
                if (dueTo)
                {
                    builder.Append($" and {c("DueUtc")} <= {p}DueTo");
                }
                return builder.Append($" order by {c("DueUtc")}, {c("TimeoutId")}").ToString();
            }

            readonly (string Select, string SagaIs, string Prefix, Func<string, string> Column) enumerate;
        }

        public partial class MsSqlServer
        {
            internal override string GetSagaTimeoutsTableName(string tablePrefix, string tableSuffix) =>
                $"[{Schema}].[{tablePrefix}{tableSuffix}_Timeouts]";

            internal override bool TimeoutsTableNameIsTooLong(string tablePrefix, string tableSuffix) =>
                $"{tablePrefix}{tableSuffix}_Timeouts".Length > 128;

            internal override string BuildTimeoutProbeStatement(string timeoutsTableName, string sagaTableName, string sagaCondition) =>
                sagaTableName is null
                    ? $"select case when exists (select 1 from {timeoutsTableName} where SagaId = @SagaId) then 1 else 0 end"
                    : $"select case when exists (select 1 from {timeoutsTableName} where SagaId in (select Id from {sagaTableName} where {sagaCondition})) then 1 else 0 end";

            internal override (string CommandText, string TableName) BuildTimeoutsTableExistsCommand(string tablePrefix, string tableSuffix) =>
                ("select case when object_id(@name, 'U') is not null then 1 else 0 end", $"[{Schema}].[{tablePrefix}{tableSuffix}_Timeouts]");

            internal override void ConfigureTimeoutParameter(DbParameter parameter, TimeoutParameter kind)
            {
                switch (kind)
                {
                    // Without this SqlClient infers datetime, which rounds to 3 milliseconds.
                    case TimeoutParameter.DueUtc:
                        parameter.DbType = DbType.DateTime2;
                        break;
                    case TimeoutParameter.Payload:
                        parameter.DbType = DbType.Binary;
                        parameter.Size = -1;
                        break;
                    case TimeoutParameter.LongText:
                        parameter.DbType = DbType.String;
                        parameter.Size = -1;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
                }
            }
        }

        public partial class PostgreSql
        {
            internal override string GetSagaTimeoutsTableName(string tablePrefix, string tableSuffix) =>
                $"\"{Schema}\".\"{tablePrefix}{tableSuffix}_Timeouts\"";

            internal override string Column(string name) => $"\"{name}\"";

            internal override string BuildTimeoutProbeStatement(string timeoutsTableName, string sagaTableName, string sagaCondition) =>
                sagaTableName is null
                    ? $"select exists (select 1 from {timeoutsTableName} where \"SagaId\" = @SagaId)"
                    : $"select exists (select 1 from {timeoutsTableName} where \"SagaId\" in (select \"Id\" from {sagaTableName} where {sagaCondition}))";

            // PostgreSQL truncates longer identifiers, which would make the name collide with the saga table.
            internal override bool TimeoutsTableNameIsTooLong(string tablePrefix, string tableSuffix) =>
                Encoding.UTF8.GetByteCount($"{tablePrefix}{tableSuffix}_Timeouts") > 63;

            internal override (string CommandText, string TableName) BuildTimeoutsTableExistsCommand(string tablePrefix, string tableSuffix) =>
                ("select to_regclass(@name) is not null", $"\"{Schema}\".\"{tablePrefix}{tableSuffix}_Timeouts\"");
        }

        public partial class MySql
        {
            internal override string GetSagaTimeoutsTableName(string tablePrefix, string tableSuffix) =>
                $"`{tablePrefix}{tableSuffix}_Timeouts`";

            internal override string BuildTimeoutProbeStatement(string timeoutsTableName, string sagaTableName, string sagaCondition) =>
                sagaTableName is null
                    ? $"select exists (select 1 from {timeoutsTableName} where SagaId = @SagaId)"
                    : $"select exists (select 1 from {timeoutsTableName} where SagaId in (select Id from {sagaTableName} where {sagaCondition}))";

            internal override bool TimeoutsTableNameIsTooLong(string tablePrefix, string tableSuffix) =>
                $"{tablePrefix}{tableSuffix}_Timeouts".Length > 64;

            internal override (string CommandText, string TableName) BuildTimeoutsTableExistsCommand(string tablePrefix, string tableSuffix) =>
                ("select count(*) from information_schema.tables where table_schema = database() and table_name = @name", $"{tablePrefix}{tableSuffix}_Timeouts");
        }

        public partial class Oracle
        {
            volatile PropertyInfo oracleDbTypeProperty;

            internal override string GetSagaTimeoutsTableName(string tablePrefix, string tableSuffix) =>
                $"{SchemaPrefix}\"{TimeoutsTableNameWithoutSchema(tableSuffix)}\"";

            // Mirrors OracleSagaScriptWriter: names that exceed the 30 character limit of Oracle before 12.2 are shortened with a hash.
            static string TimeoutsTableNameWithoutSchema(string tableSuffix)
            {
                var tableName = tableSuffix.ToUpper();
                var name = tableName + "_TIMEOUTS";
                if (name.Length <= 30)
                {
                    return name;
                }

                var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(tableName)), 0, 4);
                return $"{tableName.Substring(0, 18)}_T{hash}";
            }

            internal override string ParameterPrefix => ":";

            // Oracle cannot return two result sets from one command text, so the probe is a separate round trip.
            internal override bool SupportsBatchedTimeoutProbe => false;

            internal override string BuildTimeoutProbeStatement(string timeoutsTableName, string sagaTableName, string sagaCondition) =>
                $"select count(*) from {timeoutsTableName} where SagaId = :SagaId and rownum = 1";

            internal override (string CommandText, string TableName) BuildTimeoutsTableExistsCommand(string tablePrefix, string tableSuffix) =>
                ("select count(*) from all_tables where owner = " + (Schema != null ? $"'{Schema.ToUpper().Replace("'", "''")}'" : "sys_context('USERENV','CURRENT_SCHEMA')") + " and table_name = :name",
                    TimeoutsTableNameWithoutSchema(tableSuffix));

            internal override void ConfigureTimeoutParameter(DbParameter parameter, TimeoutParameter kind)
            {
                // The Oracle provider infers RAW, DATE and VARCHAR2 from these .NET types, which truncate bytes, fractions of a second and long text.
                oracleDbTypeProperty ??= parameter.GetType().GetProperty("OracleDbType")
                    ?? throw new Exception($"Could not find the property 'OracleDbType' on '{parameter.GetType().AssemblyQualifiedName}'.");
                var typeName = kind switch
                {
                    TimeoutParameter.DueUtc => "TimeStamp",
                    TimeoutParameter.Payload => "Blob",
                    TimeoutParameter.LongText => "Clob",
                    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
                };
                oracleDbTypeProperty.SetValue(parameter, Enum.Parse(oracleDbTypeProperty.PropertyType, typeName));
            }
        }
    }
}
