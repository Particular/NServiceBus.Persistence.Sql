using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus;
using NServiceBus.AcceptanceTesting;
using NServiceBus.AcceptanceTesting.Support;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NServiceBus.Settings;
using NUnit.Framework;

public class ConfigureEndpointSqlPersistence : IConfigureEndpointTestExecution
{
    SetupAndTeardownDatabase setupFeature;

    public Task Configure(string endpointName, EndpointConfiguration configuration, RunSettings settings, PublisherMetadata publisherMetadata)
    {
        if (configuration.IsSendOnly())
        {
            return Task.CompletedTask;
        }

        var tablePrefix = TestTableNameCleaner.Clean(endpointName, 24);
        Console.WriteLine($"Using EndpointName='{endpointName}', TablePrefix='{tablePrefix}'");
        // Runs as an installer so the tables exist before the saga timeout startup check looks for them.
        DatabaseSetupInstaller.Register(configuration, installerSettings => setupFeature = new SetupAndTeardownDatabase(
                TestContext.CurrentContext.Test.ID,
                installerSettings,
                tablePrefix,
                OracleConnectionBuilder.Build,
                BuildSqlDialect.Oracle));

        var persistence = configuration.UsePersistence<SqlPersistence>();
        persistence.SqlDialect<SqlDialect.Oracle>();
        persistence.ConnectionBuilder(OracleConnectionBuilder.Build);
        persistence.TablePrefix($"{tablePrefix}_");
        var subscriptions = persistence.SubscriptionSettings();
        subscriptions.DisableCache();
        persistence.DisableInstaller();

        var sagaSettings = persistence.SagaSettings();
        sagaSettings.NameFilter(OracleSagaTableNames.ForEndpoint(OracleSagaTableNames.AcceptanceTestsPrefix, endpointName));

        return Task.CompletedTask;
    }

    public Task Cleanup() => setupFeature != null ? setupFeature.ManualStop(CancellationToken.None) : Task.CompletedTask;
}