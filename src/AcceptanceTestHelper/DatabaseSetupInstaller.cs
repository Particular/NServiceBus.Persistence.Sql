using System;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Configuration.AdvancedExtensibility;
using NServiceBus.Installation;
using NServiceBus.Settings;

public class DatabaseSetupInstaller(IReadOnlySettings settings) : INeedToInstallSomething
{
    const string SettingsKey = "AcceptanceTests.DatabaseSetup";

    public static void Register(EndpointConfiguration configuration, Func<IReadOnlySettings, SetupAndTeardownDatabase> factory)
    {
        configuration.GetSettings().Set(SettingsKey, factory);
        configuration.AddInstaller<DatabaseSetupInstaller>();
        configuration.EnableInstallers();
    }

    public Task Install(string identity, CancellationToken cancellationToken = default) =>
        settings.Get<Func<IReadOnlySettings, SetupAndTeardownDatabase>>(SettingsKey)(settings).Setup(cancellationToken);
}
