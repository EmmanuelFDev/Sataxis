using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class ScheduledJobQueueRequestFactory
{
    internal static EnqueueExecutionRequest Create(
        ScheduledJob job,
        string requestSource
    )
    {
        if (string.Equals(job.JobType, ExecutionQueueTypes.ConnectorRead, StringComparison.OrdinalIgnoreCase))
        {
            RequireConnectorId(job.ParametersJson, job.Code);
        }

        var payload = JsonSerializer.Serialize(new
        {
            scheduledJobId = job.Id,
            reportCode = string.IsNullOrWhiteSpace(job.Code)
                ? "CERTIFICATION_EXECUTIVE_SUMMARY"
                : job.Code,
            format = "PDF",
            filtersJson = string.IsNullOrWhiteSpace(job.ParametersJson)
                ? "{}"
                : job.ParametersJson,
            notify = string.Equals(job.JobType, "Report", StringComparison.OrdinalIgnoreCase),
            templateKey = string.Equals(job.JobType, "Report", StringComparison.OrdinalIgnoreCase)
                ? "report"
                : "scheduled-process"
        });

        return new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.ScheduledJob,
            QueueName: ExecutionQueueNames.Scheduled,
            PayloadJson: payload,
            Priority: "Normal",
            PriorityWeight: 90,
            RequestSource: requestSource,
            EntityType: nameof(ScheduledJob),
            InternalEntityId: job.Id,
            MaxAttempts: 3);
    }

    internal static Guid RequireConnectorId(
        string? parametersJson,
        string jobCode
    )
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(parametersJson) ? "{}" : parametersJson);
            if (document.RootElement.TryGetProperty("connectorId", out var connectorIdElement)
                && Guid.TryParse(connectorIdElement.GetString(), out var connectorId))
            {
                return connectorId;
            }
        }
        catch (JsonException)
        {
        }

        throw new InvalidOperationException(
            $"El proceso programado {jobCode} debe indicar un connectorId público válido.");
    }
}
