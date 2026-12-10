using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure;

/// <summary>
/// Composition root mínimo para procesos de mantenimiento de base de datos.
/// Evita que el instalador SQL dependa de servicios propios de una solicitud HTTP,
/// autenticación JWT, correo, conectores o procesos batch.
/// </summary>
public static class DatabaseLifecycleDependencyInjection
{
    public static IServiceCollection AddSataxisDatabaseLifecycle(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var protectedOrPlainConnectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration["ConnectionStrings:DefaultConnection"]
            ?? "Server=localhost,1433;Database=SATAxis;Trusted_Connection=True;TrustServerCertificate=True";

        // Resolver secretos al solicitar el primer contexto, después de conectar
        // el host Windows con SCM. Una construcción fallida no queda cacheada.
        services.AddSingleton<IConfigurationSecretProtector>(_ => new ConfigurationSecretProtector(configuration));
        services.AddSingleton(provider => new RuntimeSqlConnection(new SqlConnectionStringBuilder(
            provider.GetRequiredService<IConfigurationSecretProtector>().Unprotect(protectedOrPlainConnectionString))
        {
            MultipleActiveResultSets = false
        }.ConnectionString));

        services.AddDbContext<SataxisDbContext>((provider, options) =>
            options.UseSqlServer(provider.GetRequiredService<RuntimeSqlConnection>().Value, sqlServer =>
            {
                sqlServer.CommandTimeout(300);
                sqlServer.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema);
                sqlServer.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorNumbersToAdd: null);
            }));
        services.AddScoped<IApplicationDataSession, EfApplicationDataSession>();
        services.AddScoped<IPasswordHasher, Pbkdf2PasswordHasher>();
        // Usar la configuración recibida también en la composición independiente
        // del instalador, sin exigir otro registro global de IConfiguration.

        services.AddScoped<DatabaseLifecycleService>();
        services.AddScoped<IDatabaseLifecycleService>(provider =>
            provider.GetRequiredService<DatabaseLifecycleService>());
        services.AddScoped<IPlatformInitializationService>(provider =>
            provider.GetRequiredService<DatabaseLifecycleService>());

        return services;
    }

    private sealed record RuntimeSqlConnection(string Value);
}
