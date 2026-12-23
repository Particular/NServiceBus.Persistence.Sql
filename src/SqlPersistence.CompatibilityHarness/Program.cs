namespace SqlPersistence.CompatibilityHarness;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Npgsql;
using NpgsqlTypes;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Pipeline;
using Oracle.ManagedDataAccess.Client;

// Hosts one endpoint, sends each --message to itself, waits until the saga row is committed or the message reaches the error queue, and writes what happened to --result.
public static class Program
{
    const string TablePrefix = "Compat_";

    public static async Task<int> Main(string[] args)
    {
        var options = HarnessOptions.Parse(args);
        var storageDirectory = Path.Combine(Path.GetTempPath(), "SqlPersistence.CompatibilityHarness", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageDirectory);

        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Services.Configure<RollingLoggerProviderOptions>(logging => logging.Directory = storageDirectory);
            builder.Services.AddNServiceBusEndpoint(CreateConfiguration(options, storageDirectory));

            using var host = builder.Build();
            await host.StartAsync();
            var result = CreateResult();

            try
            {
                var session = host.Services.GetRequiredService<IMessageSession>();
                foreach (var message in options.Messages)
                {
                    result.Messages.Add(await Send(session, message, CancellationToken.None));
                }
            }
            finally
            {
                await host.StopAsync();
            }

            await File.WriteAllTextAsync(options.ResultPath, System.Text.Json.JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        finally
        {
            TryDelete(storageDirectory);
        }
    }

    static EndpointConfiguration CreateConfiguration(HarnessOptions options, string storageDirectory)
    {
        var configuration = new EndpointConfiguration("SqlPersistenceCompatibility");
        configuration.UseSerialization<SystemJsonSerializer>();
        configuration.UseTransport(new LearningTransport { StorageDirectory = storageDirectory });
        configuration.CustomDiagnosticsWriter((_, _) => Task.CompletedTask);
        configuration.Pipeline.Register(new CommittedBehavior(), "Signals the harness after the saga row is committed");

        var recoverability = configuration.Recoverability();
        recoverability.Immediate(immediate => immediate.NumberOfRetries(0));
        recoverability.Delayed(delayed => delayed.NumberOfRetries(0));
        recoverability.Failed(failed => failed.OnMessageSentToErrorQueue((message, _) =>
        {
            SagaObserver.Failed(message.Headers[Headers.MessageId], message.Exception);
            return Task.CompletedTask;
        }));

        var persistence = configuration.UsePersistence<SqlPersistence>();
        persistence.TablePrefix(TablePrefix);
        persistence.DisableInstaller();

        switch (options.Engine)
        {
            case "SqlServer":
                persistence.SqlDialect<SqlDialect.MsSqlServer>();
                persistence.ConnectionBuilder(() => new SqlConnection(ConnectionString("SQLServerConnectionString")));
                break;
            case "PostgreSql":
                var postgreSql = persistence.SqlDialect<SqlDialect.PostgreSql>();
                postgreSql.JsonBParameterModifier(parameter => ((NpgsqlParameter)parameter).NpgsqlDbType = NpgsqlDbType.Jsonb);
                persistence.ConnectionBuilder(() => new NpgsqlConnection(ConnectionString("PostgreSqlConnectionString")));
                break;
            case "MySql":
                persistence.SqlDialect<SqlDialect.MySql>();
                persistence.ConnectionBuilder(() => new MySqlConnection(ConnectionString("MySQLConnectionString")));
                break;
            case "Oracle":
                persistence.SqlDialect<SqlDialect.Oracle>();
                persistence.ConnectionBuilder(() => new OracleConnection(ConnectionString("OracleConnectionString")));
                break;
            default:
                throw new ArgumentException($"Unknown engine '{options.Engine}'.");
        }

        var sagaSettings = persistence.SagaSettings();
        if (options.CustomNewtonsoftSettings)
        {
            sagaSettings.JsonSettings(new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.Auto,
                MetadataPropertyHandling = MetadataPropertyHandling.ReadAhead,
                Converters = [new StringEnumConverter()]
            });
        }

#if SQL_PERSISTENCE_PROJECT
        if (options.SystemTextJson)
        {
            sagaSettings.NewInstanceSerializer(SagaDataSerializer.SystemTextJson);
        }

        if (options.NamingPolicy != null)
        {
            sagaSettings.SystemTextJsonOptions(new JsonSerializerOptions
            {
                PropertyNamingPolicy = options.NamingPolicy switch
                {
                    "camel" => JsonNamingPolicy.CamelCase,
                    "snake" => JsonNamingPolicy.SnakeCaseLower,
                    _ => throw new ArgumentException($"Unknown naming policy '{options.NamingPolicy}'.")
                }
            });
        }
#else
        if (options.SystemTextJson || options.NamingPolicy != null)
        {
            throw new ArgumentException("A released package has no System.Text.Json saga data settings.");
        }
#endif

        return configuration;
    }

    static async Task<MessageResult> Send(IMessageSession session, HarnessMessage message, CancellationToken cancellationToken)
    {
        var messageId = Guid.NewGuid().ToString();
        var completion = SagaObserver.Expect(messageId, new MessageResult { Saga = message.Saga, CorrelationId = message.CorrelationId, Step = message.Step });

        var sendOptions = new SendOptions();
        sendOptions.RouteToThisEndpoint();
        sendOptions.SetMessageId(messageId);
        await session.Send(CreateMessage(message), sendOptions, cancellationToken);

        try
        {
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
        }
        catch (TimeoutException)
        {
            return new MessageResult { Saga = message.Saga, CorrelationId = message.CorrelationId, Step = message.Step, Outcome = "TimedOut" };
        }
    }

    static CompatMessage CreateMessage(HarnessMessage message)
    {
        CompatMessage compatMessage = message.Saga switch
        {
            "Subset" => new SubsetMessage(),
            "HighPrecisionDecimal" => new HighPrecisionDecimalMessage(),
            "RenamedProperty" => new RenamedPropertyMessage(),
            "NonPublicMember" => new NonPublicMemberMessage(),
            "Initializer" => new InitializerMessage(),
            "NamingPolicy" => new NamingPolicyMessage(),
            "StjDiscriminator" => new StjDiscriminatorMessage(),
            "NewtonsoftDiscriminator" => new NewtonsoftDiscriminatorMessage(),
            _ => throw new ArgumentException($"Unknown saga '{message.Saga}'.")
        };
        compatMessage.CorrelationId = message.CorrelationId;
        compatMessage.Step = message.Step;
        return compatMessage;
    }

    static HarnessResult CreateResult()
    {
        var persistenceAssembly = typeof(SqlPersistence).Assembly;
        return new HarnessResult
        {
            PersistenceAssemblyLocation = persistenceAssembly.Location,
            PersistenceInformationalVersion = persistenceAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            PersistenceFileVersion = FileVersionInfo.GetVersionInfo(persistenceAssembly.Location).FileVersion,
            NewtonsoftJsonVersion = typeof(JsonConvert).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        };
    }

    static string ConnectionString(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : throw new InvalidOperationException($"Environment variable {variable} is not set.");

    static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    sealed class CommittedBehavior : Behavior<ITransportReceiveContext>
    {
        public override async Task Invoke(ITransportReceiveContext context, Func<Task> next)
        {
            await next();
            SagaObserver.Handled(context.Message.MessageId);
        }
    }
}

public sealed record HarnessMessage(string Saga, Guid CorrelationId, string Step);

public sealed class HarnessOptions
{
    public string Engine { get; private set; }
    public string ResultPath { get; private set; }
    public bool SystemTextJson { get; private set; }
    public string NamingPolicy { get; private set; }
    public bool CustomNewtonsoftSettings { get; private set; }
    public List<HarnessMessage> Messages { get; } = [];

    public static HarnessOptions Parse(string[] args)
    {
        var options = new HarnessOptions();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--engine":
                    options.Engine = args[++i];
                    break;
                case "--result":
                    options.ResultPath = args[++i];
                    break;
                case "--stj":
                    options.SystemTextJson = true;
                    break;
                case "--stj-naming":
                    options.NamingPolicy = args[++i];
                    break;
                case "--nj-settings-custom":
                    options.CustomNewtonsoftSettings = true;
                    break;
                case "--message":
                    var parts = args[++i].Split(':');
                    options.Messages.Add(new HarnessMessage(parts[0], Guid.Parse(parts[1]), parts[2]));
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[i]}'.");
            }
        }

        if (options.Engine is null || options.ResultPath is null)
        {
            throw new ArgumentException("--engine and --result are required.");
        }

        return options;
    }
}
