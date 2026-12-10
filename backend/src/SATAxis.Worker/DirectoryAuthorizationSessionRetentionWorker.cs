using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker;

public sealed class DirectoryAuthorizationSessionRetentionWorker(
    IServiceScopeFactory scopes, ILogger<DirectoryAuthorizationSessionRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var retention = scope.ServiceProvider.GetRequiredService<IDirectoryAuthorizationSessionRetention>();
                await retention.RemoveExpiredAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                logger.LogWarning(error, "No se pudieron retirar las sesiones vencidas del Directorio Externo.");
            }

            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}
