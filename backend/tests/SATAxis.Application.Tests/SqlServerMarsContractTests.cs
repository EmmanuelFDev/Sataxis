using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Infrastructure;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SqlServerMarsContractTests
{
    [Fact]
    public void InternalDatabaseCompositionDisablesMarsEvenWhenConfigurationEnablesIt()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=localhost;Database=SATAxisMarsContract;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSataxisDatabaseLifecycle(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        using var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
        var effectiveConnection = new SqlConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString);

        Assert.False(effectiveConnection.MultipleActiveResultSets);
        Assert.Equal("SATAxisMarsContract", effectiveConnection.InitialCatalog);
        Assert.True(effectiveConnection.IntegratedSecurity);
    }

    [Fact]
    public void InternalConnectionStringProducersKeepMarsDisabled()
    {
        var root = FindRepositoryRoot();
        var development = ReadDefaultConnection(root, "appsettings.json");
        var production = ReadDefaultConnection(root, "appsettings.Production.json");
        var installer = Read(root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var runtimeManager = Read(root, "scripts", "utilities", "administration", "Manage-SATAxisRuntime.ps1");

        Assert.False(new SqlConnectionStringBuilder(development).MultipleActiveResultSets);
        Assert.False(new SqlConnectionStringBuilder(production).MultipleActiveResultSets);
        Assert.Contains("$builder['MultipleActiveResultSets'] = $false", installer, StringComparison.Ordinal);
        Assert.Contains("$builder['MultipleActiveResultSets'] = $false", runtimeManager, StringComparison.Ordinal);
        Assert.DoesNotContain("MultipleActiveResultSets=True", installer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("$builder['MultipleActiveResultSets'] = $true", runtimeManager, StringComparison.Ordinal);
    }

    private static string ReadDefaultConnection(
        string root,
        string fileName
    )
    {
        using var document = JsonDocument.Parse(Read(
            root,
            "backend",
            "src",
            "SATAxis.Api",
            fileName));
        return document.RootElement
            .GetProperty("ConnectionStrings")
            .GetProperty("DefaultConnection")
            .GetString()
            ?? throw new InvalidOperationException($"Falta ConnectionStrings:DefaultConnection en {fileName}.");
    }

    private static string Read(
        string root,
        params string[] parts
    )
    {
        var path = Path.Combine(new[] { root }.Concat(parts).ToArray());
        Assert.True(File.Exists(path), $"Falta archivo del contrato MARS: {path}");
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "installer", "internal")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo localizar la raíz completa del repositorio SATAxis.");
    }
}
