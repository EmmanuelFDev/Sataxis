namespace SATAxis.Application.Notifications;

public interface INotificationRetentionService
{
    Task<int> PurgeAsync(CancellationToken ct);
}
