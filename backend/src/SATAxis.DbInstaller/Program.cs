using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure;
using SATAxis.DbInstaller;

static string? GetArg(
    string[] args,
    string name
)
{
    for (var i = 0; i < args.Length; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        {
            return args[i + 1];
        }
    }

    return null;
}

static bool IsRecreateMode(
    string mode
)
{
    return string.Equals(mode, "clean", StringComparison.OrdinalIgnoreCase)
           || string.Equals(mode, "recreate", StringComparison.OrdinalIgnoreCase)
           || string.Equals(mode, "RecreateDatabase", StringComparison.OrdinalIgnoreCase);
}

static async Task<int> RunAsync(
    string[] args
)
{
    var verifySignalR = args.Contains("--verify-signalr", StringComparer.OrdinalIgnoreCase);
    var requestedMode = GetArg(args, "--mode") ?? "install";
    var seedCatalog = args.Contains("--seed-catalog", StringComparer.OrdinalIgnoreCase);
    var recoverAdministrator = args.Contains("--recover-administrator", StringComparer.OrdinalIgnoreCase);
    if (recoverAdministrator && (verifySignalR || seedCatalog || args.Contains("--mode", StringComparer.OrdinalIgnoreCase)))
    {
        Console.Error.WriteLine("La recuperación administrativa se ejecuta por separado de la instalación y la carga inicial.");
        return 2;
    }
    if (verifySignalR)
        return await InstallerSignalRProbe.RunAsync(GetArg(args, "--api-url"), GetArg(args, "--iis-host"));
    var connectionString = GetArg(args, "--connection")
        ?? Environment.GetEnvironmentVariable("SATAXIS_INSTALL_CONNECTION");

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        Console.Error.WriteLine("Falta la conexión SQL del instalador.");
        return 2;
    }

    var configurationValues = new Dictionary<string, string?>
    {
        ["ConnectionStrings:DefaultConnection"] = connectionString
    };

    if (seedCatalog)
    {
        var seedPassword = Environment.GetEnvironmentVariable("SATAXIS_INSTALL_SEED_PASSWORD");
        if (string.IsNullOrWhiteSpace(seedPassword))
        {
            Console.Error.WriteLine("Falta la contraseña del administrador inicial para cargar el catálogo.");
            return 3;
        }

        configurationValues["SATAxis:SeedPassword"] = seedPassword;
        configurationValues["SATAxis:SeedAdmin:Username"] = Environment.GetEnvironmentVariable("SATAXIS_INSTALL_SEED_ADMIN_USERNAME");
        configurationValues["SATAxis:SeedAdmin:Email"] = Environment.GetEnvironmentVariable("SATAXIS_INSTALL_SEED_ADMIN_EMAIL");
        configurationValues["SATAxis:SeedAdmin:DisplayName"] = Environment.GetEnvironmentVariable("SATAXIS_INSTALL_SEED_ADMIN_DISPLAY_NAME");
        configurationValues["SATAxis:Worker:Threads"] = Environment.GetEnvironmentVariable("SATAXIS_INSTALL_SEED_WORKER_THREADS");
        configurationValues["SATAxis:Worker:PollIntervalSeconds"] = Environment.GetEnvironmentVariable("SATAXIS_INSTALL_SEED_WORKER_POLL_SECONDS");
    }

    var configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(configurationValues)
        .Build();

    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(configuration);
    services.AddLogging(builder =>
    {
        builder.ClearProviders();
        builder.SetMinimumLevel(LogLevel.Information);
    });
    services.AddSataxisDatabaseLifecycle(configuration);

    await using var provider = services.BuildServiceProvider(
        new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    await using var scope = provider.CreateAsyncScope();

    if (recoverAdministrator)
        return await InstallerAdministrativeRecovery.RunAsync(scope.ServiceProvider);

    var lifecycle = scope.ServiceProvider.GetRequiredService<IDatabaseLifecycleService>();
    var recreate = IsRecreateMode(requestedMode);

    Console.WriteLine(recreate
        ? "Instalador SQL SATAxis: recreación explícita. Se eliminará la base existente."
        : "Instalador SQL SATAxis: actualización del esquema con conservación de los datos existentes.");

    try
    {
        // El ciclo de vida es el único responsable de crear o recrear la base.
        // La base puede no existir todavía; por eso no se exige CanConnect
        // antes de ejecutar la operación.
        if (recreate)
        {
            Console.WriteLine("Instalador SQL SATAxis: recreando el esquema con la cadena de migraciones.");
            await lifecycle.RecreateSchemaAsync();
        }
        else
        {
            Console.WriteLine("Instalador SQL SATAxis: aplicando migraciones pendientes y verificando tablas, columnas e índices.");
            await lifecycle.EnsureSchemaAsync();
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Instalador SQL SATAxis: falló la operación de esquema.");
        var depth = 0;
        for (var current = ex; current is not null; current = current.InnerException)
        {
            Console.Error.WriteLine($"[{depth}] {current.GetType().FullName}: {current.Message}");
            depth++;
        }
        Console.Error.WriteLine(ex.ToString());
        return 10;
    }

    if (!await lifecycle.CanConnectAsync())
    {
        Console.Error.WriteLine("Instalador SQL SATAxis: no se pudo conectar a la base después de la operación de esquema.");
        return 4;
    }

    var tableCount = await lifecycle.CountUserTablesAsync();
    if (tableCount <= 0)
    {
        Console.Error.WriteLine("Instalador SQL SATAxis: no se detectaron tablas de usuario después de la operación de esquema.");
        return 5;
    }

    Console.WriteLine($"Instalador SQL SATAxis: esquema listo. Tablas de usuario detectadas: {tableCount}.");
    Console.WriteLine(recreate
        ? "Instalador SQL SATAxis: creación del esquema vacío completada."
        : "Instalador SQL SATAxis: migraciones, tablas, columnas e índices verificados correctamente.");

    if (seedCatalog)
    {
        try
        {
            Console.WriteLine("Instalador SQL SATAxis: cargando el catálogo inicial antes de iniciar la API.");
            var initializer = scope.ServiceProvider.GetRequiredService<IPlatformInitializationService>();
            await initializer.InitializeAsync();
            Console.WriteLine("Instalador SQL SATAxis: catálogo inicial listo.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Instalador SQL SATAxis: falló la carga del catálogo inicial.");
            Console.Error.WriteLine(ex.ToString());
            return 11;
        }
    }

    return 0;
}

return await RunAsync(args);
