using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Las listas internas consultan el vínculo, nunca el resumen completo de su otro extremo.</summary>
internal static class FormalRelationshipPendingOperationQuery
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
    {
        var subjects = new List<RelatedOperationSubject>();
        if (type == nameof(OrganizationUnitPosition)) await UnitPositionsAsync(db, owners, subjects, ct);
        else await AssignmentsAsync(db, owners, subjects, ct);
        return await RelatedOperationSummaryQuery.LoadAsync(db, type, subjects, ct);
    }

    private static async Task UnitPositionsAsync(SataxisDbContext db, IReadOnlyDictionary<long, Guid> owners,
        List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        var pairs = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking()
            .Where(pair => owners.Keys.Contains(pair.Id))
            .Select(pair => new { pair.Id, pair.OrganizationUnitId, pair.Position!.PublicId }).ToArrayAsync(ct);
        subjects.AddRange(await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(link => owners.Keys.Contains(link.OrganizationUnitPositionId))
            .Select(link => new RelatedOperationSubject(link.OrganizationUnitPositionId,
                nameof(OrganizationUnitPositionLaborRole), link.Id, null, "Rol laboral contextual", "Rol laboral contextual")).ToArrayAsync(ct));
        var unitIds = pairs.Select(pair => pair.OrganizationUnitId).Distinct().ToArray();
        var proposals = await ProposalsAsync(db, nameof(OrganizationUnit), unitIds, ct);
        var units = await db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking().Where(unit => unitIds.Contains(unit.Id))
            .Select(unit => new { unit.Id, unit.PublicId, unit.Name }).ToDictionaryAsync(unit => unit.Id, ct);
        foreach (var proposal in proposals)
        {
            if (Read<Payload>(proposal.Payload)?.OperationVariant != "OrganizationUnitModel"
                || !RelatedProposalVisibility.OnlyProperty(proposal.Before, proposal.After, "Positions")) continue;
            var before = Read<OrganizationUnitModelDefinition>(proposal.Before);
            var after = Read<OrganizationUnitModelDefinition>(proposal.After);
            if (before?.Positions is null || after?.Positions is null) continue;
            foreach (var pair in pairs.Where(pair => pair.OrganizationUnitId == proposal.EntityId))
            {
                var previous = before.Positions.SingleOrDefault(position => position.PositionId == pair.PublicId);
                var proposed = after.Positions.SingleOrDefault(position => position.PositionId == pair.PublicId);
                if ((previous is null) == (proposed is null)
                    && (previous?.LaborRoleIds ?? []).Order().SequenceEqual((proposed?.LaborRoleIds ?? []).Order())) continue;
                var unit = units[proposal.EntityId];
                subjects.Add(new(pair.Id, nameof(OrganizationUnit), unit.Id, unit.PublicId, "Posición en Unidad", "Unidad " + unit.Name)
                    { OnlyTaskId = proposal.Id });
            }
        }
    }

    private static async Task AssignmentsAsync(SataxisDbContext db, IReadOnlyDictionary<long, Guid> owners,
        List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        var assignments = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(assignment => owners.Keys.Contains(assignment.Id))
            .Select(assignment => new { assignment.Id, assignment.PublicId, assignment.PersonId }).ToArrayAsync(ct);
        var movements = await db.PersonOrganizationalMovements.IgnoreQueryFilters().AsNoTracking()
            .Where(movement => owners.Keys.Contains(movement.SourceAssignmentId) || owners.Keys.Contains(movement.TargetAssignmentId))
            .Select(movement => new { movement.Id, movement.PublicId, movement.SourceAssignmentId, movement.TargetAssignmentId }).ToArrayAsync(ct);
        foreach (var movement in movements)
            foreach (var owner in new[] { movement.SourceAssignmentId, movement.TargetAssignmentId }.Distinct().Where(owners.ContainsKey))
                subjects.Add(new(owner, nameof(PersonOrganizationalMovement), movement.Id, movement.PublicId,
                    "Movimiento de Posición", "Movimiento de Posición"));
        var personIds = assignments.Select(assignment => assignment.PersonId).Distinct().ToArray();
        var proposals = await ProposalsAsync(db, nameof(Person), personIds, ct);
        var people = await db.Persons.IgnoreQueryFilters().AsNoTracking().Where(person => personIds.Contains(person.Id))
            .Select(person => new { person.Id, person.PublicId }).ToDictionaryAsync(person => person.Id, ct);
        foreach (var proposal in proposals)
        {
            if (Read<Payload>(proposal.Payload)?.OperationVariant != PersonDefinitionModelCommand.PrimaryAssignment) continue;
            var before = Read<OrganizationalAssignmentPrimaryDefinition>(proposal.Before)?.Periods ?? [];
            var after = Read<OrganizationalAssignmentPrimaryDefinition>(proposal.After)?.Periods ?? [];
            var changed = before.Except(after).Concat(after.Except(before)).Select(period => period.Id).ToHashSet();
            foreach (var assignment in assignments.Where(assignment => assignment.PersonId == proposal.EntityId && changed.Contains(assignment.PublicId)))
                subjects.Add(new(assignment.Id, nameof(Person), proposal.EntityId, people[proposal.EntityId].PublicId,
                    "Posición", "Asignación de Posición") { OnlyTaskId = proposal.Id });
        }
    }

    private sealed record Payload(string? OperationVariant);
    private sealed record Proposal(long Id, long EntityId, string Before, string After, string Payload);
    private static async Task<Proposal[]> ProposalsAsync(SataxisDbContext db, string type, long[] ids, CancellationToken ct)
    {
        var jobs = GovernedExecutionQueueJobTypes.All.ToArray();
        return await (from task in ExecutionQueueDependencyQuery.ReadCommittedForEntities(db, type, ids).IgnoreQueryFilters().AsNoTracking()
            join snapshot in db.AccessChangeEntitySnapshots.IgnoreQueryFilters() on task.Id equals snapshot.ExecutionQueueItemId
            where !task.IsDeleted && !snapshot.IsDeleted && jobs.Contains(task.JobType)
                && snapshot.EntityId == task.EntityId && snapshot.EntityType == task.EntityType
            select new Proposal(task.Id, snapshot.EntityId, snapshot.BeforeJson, snapshot.AfterJson, task.PayloadJson)).ToArrayAsync(ct);
    }
    private static T? Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }
}
