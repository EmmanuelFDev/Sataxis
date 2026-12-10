using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Batch;

public sealed class ScheduledJobExecutionProcessor : IScheduledJobExecutionProcessor
{
    private readonly SataxisDbContext _db;
    private readonly IReportService _reports;
    private readonly IExecutionQueueService _queue;
    private readonly IConnectorCaptureService _connectorCapture;

    public ScheduledJobExecutionProcessor(
        SataxisDbContext db,
        IReportService reports,
        IExecutionQueueService queue,
        IConnectorCaptureService connectorCapture
    )
    {
        _db = db;
        _reports = reports;
        _queue = queue;
        _connectorCapture = connectorCapture;
    }

    public async Task<ScheduledJobExecutionResult> ExecuteAsync(
        ScheduledJobExecutionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var reportCode = Normalize(request.ReportCode, "CERTIFICATION_EXECUTIVE_SUMMARY");
        var format = Normalize(request.Format, "PDF");
        var filtersJson = NormalizeJson(request.FiltersJson);
        var scheduledJob = await _db.ScheduledJobs
            .FirstOrDefaultAsync(x => x.Id == request.ScheduledJobId && !x.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró el proceso programado solicitado.");
        reportCode = Normalize(scheduledJob.Code, reportCode);
        filtersJson = string.IsNullOrWhiteSpace(scheduledJob.ParametersJson)
            ? filtersJson
            : NormalizeJson(scheduledJob.ParametersJson);
        scheduledJob.Status = "Running";
        scheduledJob.LastRunAt = DateTimeOffset.UtcNow;

        var run = new ScheduledJobRun
        {
            ScheduledJobId = scheduledJob.Id,
            StartedAt = DateTimeOffset.UtcNow,
            Status = "Running",
            DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = request.ExecutionQueueItemPublicId, input = request.RawPayload })
        };
        _db.ScheduledJobRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);

        Guid? reportRunPublicId = null;
        try
        {
            if (string.Equals(scheduledJob.JobType, ExecutionQueueTypes.ConnectorRead, StringComparison.OrdinalIgnoreCase))
            {
                return await ExecuteConnectorReadAsync(scheduledJob, run, request, cancellationToken);
            }

            if (!string.Equals(scheduledJob.JobType, "Report", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"El tipo de proceso programado {scheduledJob.JobType} no tiene un ejecutor habilitado.");
            }

            var report = await _reports.GenerateAsync(
                new GenerateReportRequest(reportCode, format, null, null, filtersJson),
                cancellationToken);

            reportRunPublicId = report.Id;
            if (report.Status == "Cancelled")
                throw new OperationCanceledException("La generación del reporte fue cancelada.", cancellationToken);
            if (!string.Equals(report.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"El reporte {report.RunNumber} terminó en estado {report.Status}. {report.Error}".Trim());
            run.Status = "Completed";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.ResultMessage = report.RunNumber;
            run.DetailsJson = JsonSerializer.Serialize(new
            {
                executionQueueItemPublicId = request.ExecutionQueueItemPublicId,
                reportRunId = report.Id,
                reportRun = report.RunNumber,
                reportCode = report.ReportCode,
                reportStatus = report.Status,
                format = report.Format
            });

            scheduledJob.Status = "Idle";
            scheduledJob.LastResultMessage = report.RunNumber;
            scheduledJob.NextRunAt = NextRunAfterCompletion(scheduledJob, DateTimeOffset.UtcNow);

            await _db.SaveChangesAsync(cancellationToken);

            return new ScheduledJobExecutionResult(
                true,
                scheduledJob.Id,
                run.Id,
                report.RunNumber,
                report.ReportCode,
                report.Status);
        }
        catch (OperationCanceledException)
        {
            run.Status = "Cancelled";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.ResultMessage = "Cancelado";
            run.DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = request.ExecutionQueueItemPublicId,
                reportRunId = reportRunPublicId, message = "La ejecución programada fue cancelada." });
            scheduledJob.Status = "Idle";
            scheduledJob.LastResultMessage = "La ejecución programada fue cancelada.";
            scheduledJob.NextRunAt = NextRunAfterCompletion(scheduledJob, DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            run.Status = "Failed";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.ResultMessage = "Error";
            run.DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = request.ExecutionQueueItemPublicId,
                reportRunId = reportRunPublicId, error = ex.Message, context = request.RawPayload });
            scheduledJob.Status = "Failed";
            scheduledJob.LastResultMessage = ex.Message;
            scheduledJob.NextRunAt = NextRunAfterCompletion(scheduledJob, DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<ScheduledJobExecutionResult> ExecuteConnectorReadAsync(
        ScheduledJob scheduledJob,
        ScheduledJobRun run,
        ScheduledJobExecutionRequest request,
        CancellationToken cancellationToken
    )
    {
        var connectorId = ScheduledJobQueueRequestFactory.RequireConnectorId(
            scheduledJob.ParametersJson,
            scheduledJob.Code);
        var connectorExists = await _db.Connectors.AsNoTracking()
            .AnyAsync(x => x.PublicId == connectorId && !x.IsDeleted, cancellationToken);
        if (!connectorExists)
        {
            throw new InvalidOperationException("El Conector configurado para la sincronización ya no existe.");
        }

        var test = await _connectorCapture.TestAsync(connectorId, cancellationToken);
        if (!test.Success)
        {
            throw new InvalidOperationException($"No se pudo validar el Conector: {test.Message}");
        }

        var connectorRun = await _connectorCapture.CaptureAsync(
                connectorId,
                new RunConnectorRequest(false, $"Programación:{scheduledJob.Code}"),
                cancellationToken)
            ?? throw new InvalidOperationException("El Conector dejó de existir antes de iniciar la sincronización.");

        run.Status = connectorRun.Status;
        run.FinishedAt = DateTimeOffset.UtcNow;
        run.ResultMessage = connectorRun.Summary;
        run.DetailsJson = JsonSerializer.Serialize(new
        {
            executionQueueItemPublicId = request.ExecutionQueueItemPublicId,
            connectorId,
            connectorRunId = connectorRun.RunId,
            connectorRunNumber = connectorRun.RunNumber,
            connectorRun.Status,
            connectorRun.RecordsRead,
            connectorRun.RecordsNormalized,
            connectorRun.ErrorCount,
            connectorRun.WarningCount,
            connectorRun.Summary
        });
        scheduledJob.Status = "Idle";
        scheduledJob.LastResultMessage = connectorRun.Summary;
        scheduledJob.NextRunAt = NextRunAfterCompletion(scheduledJob, DateTimeOffset.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);

        return new ScheduledJobExecutionResult(
            true,
            scheduledJob.Id,
            run.Id,
            connectorRun.RunNumber,
            scheduledJob.Code,
            connectorRun.Status);
    }

    private static DateTimeOffset? NextRunAfterCompletion(
        ScheduledJob job,
        DateTimeOffset reference
    )
    {
        return job.NextRunAt.HasValue && job.NextRunAt.Value > reference
            ? job.NextRunAt
            : ComputeNextRun(job, reference);
    }

    private static DateTimeOffset? ComputeNextRun(
        ScheduledJob job,
        DateTimeOffset reference
    )
    {
        if (!job.IsEnabled)
        {
            return null;
        }
        var type = (job.ScheduleType ?? string.Empty).Trim().ToLowerInvariant();
        return type switch
        {
            "hourly" or "cada hora" => reference.AddHours(1),
            "daily" or "diario" => reference.AddDays(1),
            "weekly" or "semanal" => reference.AddDays(7),
            "monthly" or "mensual" => reference.AddMonths(1),
            _ => job.NextRunAt
        };
    }

    private static string Normalize(
        string? value,
        string fallback
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static string NormalizeJson(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "{}";
        }
        try
        {
            using var _ = JsonDocument.Parse(value);
            return value;
        }
        catch (JsonException)
        {
            return "{}";
        }
    }
}
