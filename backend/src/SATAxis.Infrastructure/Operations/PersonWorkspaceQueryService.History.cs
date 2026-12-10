using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonWorkspaceQueryService
{
    public Task<UseCaseResponse> GetOrganizationalAssignmentHistoryAsync(Guid personId, Guid assignmentId,
        GovernedOperationHistoryQuery query, CancellationToken cancellationToken = default)
        => ReadAssignmentHistoryAsync(personId, assignmentId, false, query, cancellationToken);

    public Task<UseCaseResponse> GetOrganizationalMovementHistoryAsync(Guid personId, Guid movementId,
        GovernedOperationHistoryQuery query, CancellationToken cancellationToken = default)
        => ReadAssignmentHistoryAsync(personId, movementId, true, query, cancellationToken);

    private Task<UseCaseResponse> ReadAssignmentHistoryAsync(Guid personId, Guid resourceId, bool movement,
        GovernedOperationHistoryQuery query, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async ct =>
        {
            var person = await _db.Persons.AsNoTracking().Where(item=>item.PublicId==personId&&!item.IsDeleted)
                .Select(item=>new {item.Id}).FirstOrDefaultAsync(ct);
            if (person is null) return UseCaseResponse.NotFound();
            long[] selectedIds = []; long[] completeIds = []; Guid? sourceTask = null;
            if (movement)
            {
                var selected = await (from item in _db.PersonOrganizationalMovements.AsNoTracking().IgnoreQueryFilters()
                    join task in _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters() on item.PreparationQueueItemId equals task.Id
                    where !item.IsDeleted && item.PersonId == person.Id && item.PublicId == resourceId
                    select new { item.SourceAssignmentId, item.TargetAssignmentId, item.ReturnAssignmentId, TaskId = task.PublicId })
                    .SingleOrDefaultAsync(ct);
                if (selected is null) return UseCaseResponse.NotFound();
                selectedIds = new[] { selected.SourceAssignmentId, selected.TargetAssignmentId }
                    .Concat(selected.ReturnAssignmentId.HasValue ? [selected.ReturnAssignmentId.Value] : []).Distinct().ToArray();
                completeIds = selectedIds.Where(id => id == selected.TargetAssignmentId || id == selected.ReturnAssignmentId).ToArray();
                sourceTask = selected.TaskId;
            }
            // Mismo alcance y orden de las asignaciones presentadas por la ficha.
            // Las entidades relacionadas retiradas conservan sus etiquetas históricas.
            var assignments = from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
                join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
                join unitType in _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters() on unit.OrganizationUnitTypeId equals unitType.Id
                join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
                where !assignment.IsDeleted && assignment.PersonId == person.Id
                    && (movement ? selectedIds.Contains(assignment.Id) : assignment.PublicId == resourceId)
                orderby assignment.IsPrimary descending, unit.Name, position.Name, assignment.Id
                select new { assignment.Id, assignment.PublicId };
            var rows = await assignments.ToListAsync(ct);
            if (!movement && rows.Count == 0) return UseCaseResponse.NotFound();
            var entities = rows.ToDictionary(item => item.Id, item => item.PublicId);
            if (!movement) completeIds = entities.Keys.ToArray();
            return UseCaseResponse.Ok(await GovernedOperationSummaryQuery.HistoryPageAsync(_db,
                ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType, entities, completeIds,
                sourceTask, movement, query, ct));
        }, cancellationToken);
}
