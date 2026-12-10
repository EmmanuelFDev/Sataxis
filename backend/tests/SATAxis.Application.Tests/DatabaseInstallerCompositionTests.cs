using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DatabaseInstallerCompositionTests
{
    [Fact]
    public void DatabaseLifecycleCompositionBuildsWithFullValidation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=localhost;Database=SATAxisCompositionTest;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(builder => builder.ClearProviders());
        services.AddSataxisDatabaseLifecycle(configuration);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDatabaseLifecycleService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPlatformInitializationService>());
        Assert.Null(scope.ServiceProvider.GetService<ICurrentSysUserService>());
        Assert.Null(scope.ServiceProvider.GetService<IJwtTokenFactory>());
    }

    [Fact]
    public void DatabaseInstallerUsesOnlyTheLifecycleCompositionRoot()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.DbInstaller", "Program.cs"));

        Assert.Contains("AddSataxisDatabaseLifecycle(configuration)", source, StringComparison.Ordinal);
        Assert.Contains("GetRequiredService<IPlatformInitializationService>()", source, StringComparison.Ordinal);
        Assert.Contains("--seed-catalog", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AddSataxisInfrastructure(configuration)", source, StringComparison.Ordinal);
        Assert.Contains("ValidateOnBuild = true", source, StringComparison.Ordinal);
    }

    [Fact]
    public void EnterpriseInstallerSeedsBeforeStartingApiWithoutPersistingBootstrapPassword()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1"));

        var lifecycleIndex = source.IndexOf("Invoke-ApiDbInit -cfg $cfg -ApiDst $apiDst", StringComparison.Ordinal);
        var startIndex = lifecycleIndex < 0
            ? -1
            : source.IndexOf("Start-SATAxisApiService", lifecycleIndex, StringComparison.Ordinal);
        var settingsStart = source.IndexOf("$appsettings = [ordered]@{", StringComparison.Ordinal);
        var settingsEnd = settingsStart < 0
            ? -1
            : source.IndexOf("$appsettingsJson =", settingsStart, StringComparison.Ordinal);

        Assert.True(lifecycleIndex >= 0 && startIndex > lifecycleIndex);
        Assert.Contains("'--seed-catalog'", source, StringComparison.Ordinal);
        Assert.Contains("SATAXIS_INSTALL_SEED_PASSWORD", source, StringComparison.Ordinal);
        Assert.True(settingsStart >= 0 && settingsEnd > settingsStart);
        Assert.DoesNotContain("SeedPassword", source[settingsStart..settingsEnd], StringComparison.Ordinal);
        Assert.DoesNotContain("AdminPassword", source[settingsStart..settingsEnd], StringComparison.Ordinal);
        Assert.Contains("Clear-SATAxisBootstrapSecrets -ApiDst $apiDst", source, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio SATAxis.");
    }
}
