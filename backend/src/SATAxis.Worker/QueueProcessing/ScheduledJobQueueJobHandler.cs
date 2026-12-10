using SATAxis.Application.Batch;
using SATAxis.Domain.Entities;

namespace SATAxis.Worker.QueueProcessing;

public sealed class ScheduledJobQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly IScheduledJobExecutionProcessor _processor;

    public ScheduledJobQueueJobHandler(
        IScheduledJobExecutionProcessor processor
    )
    {
        _processor = processor;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, ExecutionQueueTypes.ScheduledJob, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        await context.UpdateProgressAsync(10, 1, 5, "Leyendo proceso programado", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var request = new ScheduledJobExecutionRequest(
            ScheduledJobId: context.Payload.GetLong("scheduledJobId"),
            ReportCode: context.Payload.GetString("reportCode", "CERTIFICATION_EXECUTIVE_SUMMARY"),
            Format: context.Payload.GetString("format", "PDF"),
            FiltersJson: context.Payload.GetString("filtersJson", "{}"),
            Notify: context.Payload.GetBool("notify", true),
            NotifyChannel: context.Payload.GetString("notifyChannel", "Email"),
            NotifyTo: context.Payload.GetString("notifyTo", string.Empty),
            ParentExecutionQueueItemId: context.Item.Id,
            RawPayload: context.Payload.Raw,
            ExecutionQueueItemPublicId: context.Item.PublicId);

        await context.UpdateProgressAsync(35, 2, 5, "Preparando parámetros del proceso", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var result = await _processor.ExecuteAsync(request, cancellationToken);

        return result;
    }
}
