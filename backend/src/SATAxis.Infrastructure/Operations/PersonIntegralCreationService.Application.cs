using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonIntegralCreationService
{
    private static void CopyReservation(Person input, Person reservation)
    {
        reservation.FirstName = input.FirstName; reservation.LastName = input.LastName; reservation.Email = input.Email;
        reservation.DocumentNumber = input.DocumentNumber; reservation.EmploymentType = input.EmploymentType;
        reservation.EmploymentStatus = input.EmploymentStatus; reservation.HireDate = input.HireDate;
        reservation.TerminationDate = input.TerminationDate; reservation.CompanyId = input.CompanyId;
        reservation.CostCenterId = input.CostCenterId;
        reservation.Notes = input.Notes; reservation.CreationPending = input.CreationPending;
    }

    private static CreateIntegralPersonRequest NormalizeDefinition(CreateIntegralPersonRequest request)
    {
        var now = DateTimeOffset.UtcNow;
        return request with { LaborRoleIds = request.LaborRoleIds?.Distinct().Order().ToArray() ?? [],
            OrganizationalAssignments = request.OrganizationalAssignments?.ToArray() ?? [],
            AgileRoleAssignments = request.AgileRoleAssignments?.Select(x => x with {
                ValidFrom = x.ValidFrom ?? now,
                ValidTo = string.IsNullOrWhiteSpace(x.AssignmentMode) || x.AssignmentMode.Equals("Permanente", StringComparison.OrdinalIgnoreCase)
                    ? null : x.ValidTo }).ToArray() ?? [] };
    }

    private static IReadOnlyList<ModelChangePolicyScope> CreationScopes(CreateIntegralPersonRequest request)
    {
        return [new(nameof(Person), ExecutionOperationTypes.Create)];
    }

    public Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != PersonDefinitionModelCommand.Creation)
                throw new InvalidOperationException("La tarea no contiene el alta completa de Identidad.");
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(Person), task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Create], ct);
            if (checkpoint.Applied) return;
            var appliedReason = checkpoint.OperationReason;
            var person = await _db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted, ct);
            await _db.Entry(person).ReloadAsync(ct);
            checkpoint.RequireVersion(person.RowVersion);
            if (!person.CreationPending || person.EmploymentStatus != "Inactive" || snapshot.BeforeJson != "{}")
                throw new InvalidOperationException("El alta no conserva su reserva inerte de Identidad.");
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, person.Id, ct, taskId);
            var request = JsonSerializer.Deserialize<CreateIntegralPersonRequest>(snapshot.AfterJson, PersonDefinitionModelCommand.Json)
                ?? throw new InvalidOperationException("El alta no conserva la definición aprobada.");
            var operationReason = payload.RootElement.TryGetProperty("reason", out var savedReason)
                && savedReason.ValueKind == JsonValueKind.String ? savedReason.GetString() : null;
            PersonDefinitionModelCommand.RequireScopes(payload.RootElement, CreationScopes(request));
            checkpoint.RequireOperations(CreationScopes(request).Select(x => x.OperationType).Distinct().ToArray());
            var modelDefinition = payload.RootElement.GetProperty("modelDefinitionJson").GetString() ?? "{}";
            var accountDecisions = PersonDefinitionDependencies.ReadCreationAccountDecisions(modelDefinition);
            GovernedModelUpdateIntent.RequireSameJson(await PersonDefinitionDependencies.CreationAsync(_db, request, ct, accountDecisions), modelDefinition);
            var resolved = await _personBoundary.ResolveWriteAsync(request.Person, ct);
            if (resolved.Error is not null) throw new InvalidOperationException("Las referencias de la Identidad ya no están disponibles.");
            var validation = await _lifecycle.ValidatePersonCostCenterAsync(resolved.Person!.CompanyId, resolved.Person.CostCenterId, ct);
            if (validation is not null) throw new InvalidOperationException("La Empresa y el Centro de Costo ya no permiten aplicar el alta.");
            using var authority = new PersonDefinitionExecution(_db, person.Id, applying: true, taskId, integralAccountDecisions: accountDecisions);
            person.CreationPending = false;
            person.EmploymentStatus = request.Person.EmploymentStatus;
            await _db.SaveChangesAsync(ct);
            await ApplyAssignmentsAsync(person, request, operationReason, ct);
            await _audit.WriteOperationReasonAsync("ApplyPersonCreation", nameof(Person), person.PublicId,
                null, request, appliedReason.Reason, appliedReason.Context, ct,
                message: "Se aplicó el alta de Identidad con todas sus asignaciones iniciales y todas las aprobaciones requeridas.");
            await checkpoint.CompleteAsync(_db, [person.Id], ct);
            await FormalCatalogNotice.CaptureAsync(_db, person, [ExecutionOperationTypes.Create],
                authority.ContinuationTaskIds.Count > 0 ? [person.Id] : [], ct, taskId);
        }, cancellationToken, IsolationLevel.Serializable);
}
