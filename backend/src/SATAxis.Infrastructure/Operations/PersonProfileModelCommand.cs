using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonProfileModelCommand
{
    internal const string Variant = "PersonProfileModel";

    internal static IReadOnlyList<string> Operations(PersonUpdateSnapshot before, PersonUpdateSnapshot after)
    {
        var changed = GovernedProfileUpdateIntent.Describe(before, after, null).ChangedProperties;
        var stateChanged = StateChanged(before, after);
        var operations = new List<string>();
        if (stateChanged)
            operations.Add(PersonEmploymentStatuses.IsActive(after.EmploymentStatus) ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate);
        if (changed.Any(x => !stateChanged || x != "employmentStatus"))
            operations.Add(ExecutionOperationTypes.UpdateAttributes);
        return operations;
    }

    internal static async Task RequireApprovalAsync(SataxisDbContext db, long taskId,
        AccessChangeEntitySnapshot snapshot, PersonUpdateSnapshot proposed, CancellationToken ct)
    {
        var before = JsonSerializer.Deserialize<PersonUpdateSnapshot>(snapshot.BeforeJson)
            ?? throw new InvalidOperationException("La propuesta no conserva la ficha original de la Identidad.");
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        if (task.EntityType != nameof(Person) || task.EntityId != snapshot.EntityId || snapshot.ExecutionQueueItemId != taskId)
            throw new InvalidOperationException("La tarea no corresponde a la ficha de la Identidad.");
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var linkedUser = PersonLinkedUserLifecycle.Read(task.PayloadJson);
        var scopes = Scopes(Operations(before, proposed), linkedUser);
        ModelChangeOperations.RequireCoverage(payload.RootElement, scopes.Select(scope => scope.OperationType).Distinct().ToArray(), task.OperationType);
        if (linkedUser is { MutatesUser: true } && !ModelChangeApprovalRequirements.Read(task.PayloadJson).Any(x =>
            x.EntityType == nameof(SysUser) && x.OperationType == linkedUser.Operation))
            throw new InvalidOperationException("La propuesta no conserva la autorización para operar sobre el Usuario vinculado.");
        await ModelChangeApprovalGate.RequireAsync(db, taskId, ct);
    }

    internal static bool StateChanged(PersonUpdateSnapshot before, PersonUpdateSnapshot after) =>
        (!PersonEmploymentStatuses.IsActive(before.EmploymentStatus) || !PersonEmploymentStatuses.IsActive(after.EmploymentStatus))
        && !PersonEmploymentStatuses.Aliases(before.EmploymentStatus).Contains(after.EmploymentStatus.Trim(), StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlyList<ModelChangePolicyScope> Scopes(IReadOnlyList<string> operations, PersonLinkedUserLifecycle? linkedUser)
    {
        var scopes = operations.Select(operation => new ModelChangePolicyScope(nameof(Person), operation)).ToList();
        if (linkedUser is { MutatesUser: true }) scopes.Add(new(nameof(SysUser), linkedUser.Operation));
        return scopes;
    }
}
