using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Notifications;

namespace SATAxis.Worker;

public sealed class NotificationRetentionWorker(IServiceScopeFactory scopes, ILogger<NotificationRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var removed = await scope.ServiceProvider.GetRequiredService<INotificationRetentionService>().PurgeAsync(stoppingToken);
                if (removed > 0) logger.LogInformation("Se retiraron {Count} avisos vencidos del centro de notificaciones.", removed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning(error, "No se pudo completar la conservación de avisos. Se volverá a intentar en el próximo ciclo."); }
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }
}
