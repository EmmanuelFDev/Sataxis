using SATAxis.Infrastructure.Services;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ManualBusinessActionService
{
    public Task<ScheduledJobRunDto?> RequestJobExecutionAsync(Guid jobId, CancellationToken cancellationToken = default, string? operationReason = null)
        => TransactionAsync<ScheduledJobRunDto?>(async ct =>
        {
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(permissions, nameof(ScheduledJob),
                [ExecutionOperationTypes.RunManually], ct);
            var job = await db.ScheduledJobs.SingleOrDefaultAsync(x => x.PublicId == jobId && !x.IsDeleted, ct);
            if (job is null) return null;
            var reportPermissions = ReportService.ScheduledReportPermissions(job);
            if (reportPermissions.Count > 0)
            {
                await permissions.RequireAsync(reportPermissions, ct);
                requiredPermissions = requiredPermissions is null ? reportPermissions
                    : requiredPermissions.Concat(reportPermissions).Distinct(StringComparer.Ordinal).ToArray();
            }
            if (job.CreationPending) throw new InvalidOperationException("El alta del proceso programado todavía no fue aplicada; no puede ejecutarse.");
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                [new(nameof(ScheduledJob), ExecutionOperationTypes.RunManually)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var command = JobExecutionCommand(job);
            var after = new { job.Name, job.Code, job.JobType, RequestedOperation = "Ejecución manual" };
            var before = new { job.Name, job.Code, job.JobType, RequestedOperation = "Sin solicitar" };
            var proposal = await PrepareAsync(job, ExecutionOperationTypes.RunManually, reason ?? string.Empty,
                before, after, command, [], ct, requiredPermissions: requiredPermissions);
            if (proposal is not null)
                return new(Guid.Empty, jobId, proposal.Status, PendingMessage(proposal), "{}", proposal);
            var run = await jobs.RunNowAsync(jobId, ct);
            if (run is not null)
                await audit.WriteCapturedOperationReasonAsync("RunScheduledJobManually", nameof(ScheduledJob), job.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return run;
        }, cancellationToken);

    private async Task<ManualBusinessActionExecutionResult> ApplyJobAsync(ExecutionQueueItem task, string definition, CancellationToken ct)
    {
        var job = await db.ScheduledJobs.SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted && !x.CreationPending, ct);
        await db.Entry(job).ReloadAsync(ct);
        var command = JsonSerializer.Deserialize<JobExecutionDefinition>(definition, Json)
            ?? throw new InvalidOperationException("La tarea no conserva el proceso aprobado para ejecución manual.");
        if (task.OperationType != ExecutionOperationTypes.RunManually || command.JobId != job.PublicId
            || JsonSerializer.Serialize(command, Json) != JsonSerializer.Serialize(JobExecutionCommand(job), Json))
            throw new InvalidOperationException("Cambió la definición del proceso que se autorizó ejecutar. Su cursor operativo no modifica esta autorización.");
        var result = await jobs.RunAuthorizedByInternalTaskIdAsync(job.PublicId, task.Id, ct)
            ?? throw new InvalidOperationException("No se encontró el proceso programado autorizado.");
        using var details = JsonDocument.Parse(result.DetailsJson);
        return new(result.ResultMessage, ExecutionQueueItemId: details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());
    }

    // Sólo definición de ejecución: horarios, cursor, resultados y mantenimiento del Conector no invalidan la intención aprobada.
    private static JobExecutionDefinition JobExecutionCommand(ScheduledJob job)
        => new(job.PublicId, job.Code, job.JobType, job.ParametersJson, job.NotificationRecipientUserIds.Order().ToArray());
    private sealed record JobExecutionDefinition(Guid JobId, string Code, string JobType, string ParametersJson, IReadOnlyList<Guid> NotificationRecipientUserIds);
}
