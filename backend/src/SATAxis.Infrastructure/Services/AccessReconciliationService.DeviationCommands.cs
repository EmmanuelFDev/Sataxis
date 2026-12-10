using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessReconciliationService
{
    private Task<AccessDeviation?> ApplyDeviationCommandAsync(Guid id, string status,
        AccessDeviationActionRequest request, bool assign, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            if (assign) await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            Validator.ValidateObject(request, new ValidationContext(request), true);
            OperationReasonRules.NormalizeAndValidate(request.Comment, OperationReasonMode.Required);
            if (!assign && (request.AssignedSysUserPublicId.HasValue || request.DueDate.HasValue))
                throw new ValidationException("La resolución no puede cambiar el responsable ni el vencimiento de la Desviación.");
            var deviation = await _db.AccessDeviations.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (deviation is null) return null;
            if (assign && await ManualBusinessActionService.OpenDecisions(_db, deviation).AnyAsync(ct))
                throw new InvalidOperationException("El Desvío tiene una resolución pendiente. Resuelva esa propuesta antes de enviarlo a revisión.");
            if (assign && await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted && x.EntityType == nameof(AccessDeviation) && x.EntityId == deviation.Id
                    && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                    && (x.Status == "Paused" || x.Status == "Queued" || x.Status == "Scheduled" || x.Status == "Running" || x.Status == "Retry" || x.Status == "Failed"), ct))
                throw new InvalidOperationException("El Desvío tiene una operación gobernada pendiente. Resuelva esa propuesta antes de enviarlo a revisión.");
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(deviation), ct);
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), deviation.RowVersion);
            if ((await AccessDeviationRemediationQuery.ReadAsync(_db, deviation, deviation.CertificationItemId, ct)).BlocksDecision)
                throw new InvalidOperationException("El hallazgo tiene una tarea de remediación pendiente. Consulte o finalice esa tarea antes de cambiar su resolución.");
            long? assignedId = deviation.AssignedSysUserId;
            if (assign)
            {
                assignedId = request.AssignedSysUserPublicId.HasValue
                    ? await _db.SysUsers.Where(x => x.PublicId == request.AssignedSysUserPublicId && !x.IsDeleted)
                        .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct) : null;
                if (request.AssignedSysUserPublicId.HasValue && assignedId is null)
                    throw new ValidationException("No se encontró el Usuario responsable de la Desviación.");
                if (assignedId is long recipient && deviation.PersonId is long personId && deviation.BusinessApplicationConnectorId is long relationshipId
                    && deviation.DeviationType is (AccessDeviationTypes.MissingRecipientAccount or AccessDeviationTypes.AmbiguousRecipientAccount)
                    && (await FormalLogicalAccountCause.ReadPendingAsync(_db, personId, relationshipId, ct)).Length > 0
                    && !await new LogicalAccountIncidentAssignment(_db).CanResolveAsync(recipient, ct))
                    throw new ValidationException("El Usuario seleccionado no está habilitado para resolver incidencias de Cuenta.");
            }
            var comment = request.Comment.Trim();
            var dueDate = assign ? request.DueDate : deviation.DueDate;
            if (deviation.Status == status && deviation.AssignedSysUserId == assignedId
                && deviation.DueDate == dueDate && deviation.ResolutionNotes == comment) return deviation;
            if (deviation.Status is AccessDeviationStatuses.Closed or AccessDeviationStatuses.Remediated or AccessDeviationStatuses.FalsePositive or AccessDeviationStatuses.AcceptedRisk)
                throw new InvalidOperationException("La Desviación ya está resuelta; este comando no permite reabrirla ni reemplazar su resolución.");
            var before = new { deviation.Status, deviation.AssignedSysUserId, deviation.DueDate, deviation.ResolutionNotes };
            deviation.Status = status; deviation.AssignedSysUserId = assignedId;
            deviation.DueDate = dueDate; deviation.ResolutionNotes = comment;
            await _db.SaveChangesAsync(ct);
            var action = assign ? "AccessDeviationInReview" : $"AccessDeviation{status}";
            var after = new { deviation.Status, deviation.AssignedSysUserId, deviation.DueDate,
                deviation.ResolutionNotes, BaseRowVersion = Convert.ToBase64String(request.RowVersion) };
            var message = assign ? "Se envió el Desvío a revisión." : "Se registró la resolución del Desvío.";
            if (request.InternalOperationReasonContext is { } reasonContext)
                await _audit.WriteOperationReasonAsync(action, nameof(AccessDeviation), deviation.PublicId, before, after,
                    comment, reasonContext, ct, module: "IAM", category: "Desviaciones", message: message);
            else
                await _audit.WriteCapturedOperationReasonAsync(action, nameof(AccessDeviation), deviation.PublicId,
                    before, after, justification: comment, required: true, cancellationToken: ct,
                    module: "IAM", category: "Desviaciones", message: message);
            await LogicalAccountRequirementNotice.CaptureAsync(_db, deviation, ct);
            if (request.InternalOperationReasonContext is null)
                await DeviationDecisionNotice.CaptureAsync(_db, deviation, assign ? null
                    : status == AccessDeviationStatuses.AcceptedRisk ? ExecutionOperationTypes.AcceptRisk : ExecutionOperationTypes.MarkFalsePositive,
                    ct, previousAssignee: before.AssignedSysUserId);
            return deviation;
        }, cancellationToken, IsolationLevel.Serializable);
}
