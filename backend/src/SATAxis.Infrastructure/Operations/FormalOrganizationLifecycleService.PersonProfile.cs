using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class FormalOrganizationLifecycleService
{
    public Task ApplyPersonProfileByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != PersonProfileModelCommand.Variant)
                throw new InvalidOperationException("La tarea no contiene un cambio de atributos de Identidad.");
            var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea de Identidad no conserva la procedencia de Motivo.");
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(Person), task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Deactivate], ct);
            if (checkpoint.Applied) return;
            var person = await _db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted && !x.CreationPending, ct);
            await _db.Entry(person).ReloadAsync(ct);
            checkpoint.RequireVersion(person.RowVersion);
            var (_, proposed) = await GovernedUpdateCheckpoint.ReadAsync<PersonUpdateSnapshot>(_db, taskId, nameof(Person), person.Id,
                PersonUpdateSnapshot.ContractName, snapshot.AfterJson, ct);
            if (proposed is null) throw new InvalidOperationException("La tarea no conserva la ficha completa de la Identidad.");
            await PersonProfileModelCommand.RequireApprovalAsync(_db, taskId, snapshot, proposed, ct);
            GovernedUpdateCheckpoint.RequireOriginalVersion(person.RowVersion, proposed.RowVersion);
            await GovernedProfileUpdateValidation.ValidateAsync(_db, person, proposed, ct);
            await PersonLinkedUserLifecycle.ApplyAsync(_db, _audit, person, PersonLinkedUserLifecycle.Read(task.PayloadJson), ct);
            var linkedUserError = PersonUpdateSnapshot.ChangesUserProfile(proposed.UpdateIntent) ? await SysUserIdentityProfileSynchronization.ApplyAsync(_db, person.Id, proposed.Email,
                string.Join(' ', new[] { proposed.FirstName, proposed.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))), ct) : null;
            if (linkedUserError is not null) throw new InvalidOperationException(linkedUserError);
            proposed.ApplyTo(person);
            person.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteOperationReasonAsync(task.OperationType, nameof(Person), person.PublicId,
                JsonSerializer.Deserialize<JsonElement>(snapshot.BeforeJson), proposed,
                appliedReason.Reason, appliedReason.Context, ct, module: "IAM", category: "Identidades",
                message: "Se aplicó el cambio aprobado de la Identidad.");
            await checkpoint.CompleteAsync(_db, [], ct);
            var before = JsonSerializer.Deserialize<PersonUpdateSnapshot>(snapshot.BeforeJson)
                ?? throw new InvalidOperationException("El cambio no conserva la ficha anterior de Identidad.");
            await FormalCatalogNotice.CaptureAsync(_db, person, PersonProfileModelCommand.Operations(before, proposed), [], ct, taskId);
        }, cancellationToken, IsolationLevel.Serializable);
}
