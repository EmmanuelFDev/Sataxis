using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationRelatedOperationSummaryQuery
{
    private sealed record PersonCenterReference(long? CostCenterId, bool IsDeleted);
    private sealed record UnitDeletionReference(long? ParentOrganizationUnitId, long OrganizationUnitTypeId, bool IsDeleted);
    private sealed record PositionDeletionReference(bool IsDeleted, PositionRoleReference[]? LaborRoles);
    private sealed record PositionRoleReference(long LaborRoleId);
    private sealed record ApplicationProcessEnvelope(ApplicationProcessBaseline? Baseline, ApplicationProcessDefinition? Definition);
    private sealed record ApplicationProcessBaseline(ApplicationProcessProfile? Profile);
    private sealed record ApplicationProcessDefinition(ApplicationProcessProfile? Application);
    private sealed record ApplicationProcessProfile(Guid[]? BusinessProcessIds);

    private static async Task AddFormalProposalsAsync(SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners,
        Proposal[] proposals, List<ProposalLink> links, CancellationToken ct)
    {
        if (type is not (nameof(OrganizationUnit) or nameof(Position) or nameof(LaborRole) or nameof(CostCenter)
            or nameof(OrganizationUnitType) or nameof(BusinessProcess))) return;
        var publicOwners = owners.ToDictionary(pair => pair.Value, pair => pair.Key);
        void Link(Proposal proposal, long id, string label)
        {
            if (owners.ContainsKey(id) && !(type == proposal.EntityType && id == proposal.EntityId)) links.Add(new(id, proposal, label));
        }
        void PublicLink(Proposal proposal, Guid? id, string label)
        {
            if (id.HasValue && publicOwners.TryGetValue(id.Value, out var internalId)) Link(proposal, internalId, label);
        }
        var pairRequests = new List<(Proposal Proposal, Guid? PublicId, long? InternalId, string TypeLabel)>();
        var cancellations = new List<(Proposal Proposal, long MovementId)>();
        foreach (var proposal in proposals)
        {
            var payload = Read<ProposalPayload>(proposal.Payload);
            if (proposal.EntityType == nameof(OrganizationUnit))
            {
                if (payload?.OperationVariant == OrganizationTreeAdministrationService.ModelOperationVariant)
                {
                    var before = Read<OrganizationUnitModelDefinition>(proposal.Before);
                    var after = Read<OrganizationUnitModelDefinition>(proposal.After);
                    if (type == nameof(OrganizationUnitType))
                        foreach (var id in Changed(new[] { before?.OrganizationUnitTypeId ?? Guid.Empty }, new[] { after?.OrganizationUnitTypeId ?? Guid.Empty }))
                            PublicLink(proposal, id, "Unidad");
                    if (type == nameof(OrganizationUnit) && before?.ParentId != after?.ParentId)
                    {
                        PublicLink(proposal, before?.ParentId, "Unidad hija"); PublicLink(proposal, after?.ParentId, "Unidad hija");
                    }
                    var oldPositions = (before?.Positions ?? []).ToDictionary(position => position.PositionId);
                    var newPositions = (after?.Positions ?? []).ToDictionary(position => position.PositionId);
                    foreach (var positionId in oldPositions.Keys.Union(newPositions.Keys))
                    {
                        var oldRoles = oldPositions.GetValueOrDefault(positionId)?.LaborRoleIds ?? [];
                        var newRoles = newPositions.GetValueOrDefault(positionId)?.LaborRoleIds ?? [];
                        var roles = Changed(oldRoles, newRoles).ToArray();
                        if (type == nameof(Position) && RelatedProposalVisibility.OnlyProperty(proposal.Before, proposal.After, "Positions")
                            && (oldPositions.ContainsKey(positionId) != newPositions.ContainsKey(positionId) || roles.Length > 0))
                            PublicLink(proposal, positionId, "Posición en Unidad");
                        if (type == nameof(LaborRole)) foreach (var role in roles) PublicLink(proposal, role, "Rol laboral contextual");
                    }
                }
                else if (proposal.OperationType == ExecutionOperationTypes.Delete)
                {
                    var before = Read<UnitDeletionReference>(proposal.Before);
                    if (type == nameof(OrganizationUnit) && before?.ParentOrganizationUnitId is { } parent) Link(proposal, parent, "Unidad hija");
                    if (type == nameof(OrganizationUnitType) && before is not null) Link(proposal, before.OrganizationUnitTypeId, "Unidad");
                }
            }
            if (proposal.EntityType == nameof(Position) && type == nameof(LaborRole))
            {
                if (proposal.OperationType == ExecutionOperationTypes.Delete)
                    foreach (var role in Read<PositionDeletionReference>(proposal.Before)?.LaborRoles ?? []) Link(proposal, role.LaborRoleId, "Posición");
                else
                    foreach (var id in Changed(Read<PositionLaborRoleModelSnapshot>(proposal.Before)?.LaborRoleIds,
                        Read<PositionLaborRoleModelSnapshot>(proposal.After)?.LaborRoleIds)) PublicLink(proposal, id, "Posición");
            }
            if (proposal.EntityType == nameof(Person) || proposal.EntityType == nameof(PersonOrganizationalAssignment)
                || proposal.EntityType == nameof(PersonAdditionalLaborRoleAssignment))
            {
                switch (payload?.OperationVariant)
                {
                    case PersonDefinitionModelCommand.Creation:
                        var creation = Read<CreateIntegralPersonRequest>(proposal.After);
                        if (type == nameof(CostCenter)) PublicLink(proposal, creation?.Person?.CostCenterId, "Identidad");
                        if (type == nameof(LaborRole)) foreach (var id in creation?.LaborRoleIds ?? []) PublicLink(proposal, id, "Rol laboral adicional");
                        foreach (var assignment in creation?.OrganizationalAssignments ?? []) pairRequests.Add((proposal, assignment.OrganizationUnitPositionId, null,
                            assignment.IsPrimary ? "Posición principal" : "Posición secundaria"));
                        break;
                    case PersonDefinitionModelCommand.OrganizationalAssignment:
                        var definition = Read<OrganizationalAssignmentCreationDefinition>(proposal.After);
                        if (definition?.Assignment is { } newAssignment) pairRequests.Add((proposal, newAssignment.OrganizationUnitPositionId, null,
                            newAssignment.IsPrimary ? "Posición principal" : "Posición secundaria"));
                        break;
                    case PersonDefinitionModelCommand.PrimaryAssignment:
                        var oldPeriods = Read<OrganizationalAssignmentPrimaryDefinition>(proposal.Before)?.Periods ?? [];
                        var newPeriods = Read<OrganizationalAssignmentPrimaryDefinition>(proposal.After)?.Periods ?? [];
                        foreach (var period in oldPeriods.Except(newPeriods).Concat(newPeriods.Except(oldPeriods)))
                            pairRequests.Add((proposal, period.OrganizationUnitPositionId, null, "Posición"));
                        break;
                    case PersonDefinitionModelCommand.AdditionalRole:
                        if (type == nameof(LaborRole)) PublicLink(proposal, Read<AdditionalLaborRoleCreationDefinition>(proposal.After)?.LaborRoleId, "Rol laboral adicional");
                        break;
                    case OrganizationalPlanOperations.Move:
                        var move = Read<OrganizationalMovementProposal>(payload.ModelDefinitionJson ?? "{}");
                        if (move is not null) pairRequests.Add((proposal, null, move.TargetOrganizationUnitPositionId, "Posición principal"));
                        break;
                    case OrganizationalPlanOperations.CancelMovement:
                    case OrganizationalPlanOperations.CompensateMovement:
                    case OrganizationalPlanOperations.CancelReturn:
                    case OrganizationalPlanOperations.CancelClosure:
                        var cancellation = Read<OrganizationalPlanCancellation>(payload.ModelDefinitionJson ?? "{}");
                        foreach (var movementId in new[] { cancellation?.MovementId, cancellation?.ClosureMovementPlan?.MovementId }
                            .Where(id => id.HasValue).Select(id => id!.Value).Distinct()) cancellations.Add((proposal, movementId));
                        break;
                    default:
                        if (type == nameof(CostCenter) && proposal.EntityType == nameof(Person))
                        {
                            var before = Read<PersonCenterReference>(proposal.Before);
                            var after = Read<PersonCenterReference>(proposal.After);
                            var from = before?.IsDeleted == true ? null : before?.CostCenterId;
                            var to = after?.IsDeleted == true ? null : after?.CostCenterId;
                            if (from != to)
                            {
                                if (from.HasValue) Link(proposal, from.Value, "Identidad");
                                if (to.HasValue) Link(proposal, to.Value, "Identidad");
                            }
                        }
                        break;
                }
            }
            if (type == nameof(BusinessProcess) && proposal.EntityType == nameof(BusinessApplication)
                && payload?.OperationVariant == "BusinessApplicationModel"
                && RelatedProposalVisibility.OnlyApplicationProcesses(proposal.After))
            {
                var after = Read<ApplicationProcessEnvelope>(proposal.After);
                foreach (var id in Changed(after?.Baseline?.Profile?.BusinessProcessIds, after?.Definition?.Application?.BusinessProcessIds))
                    PublicLink(proposal, id, "Aplicación");
            }
        }
        if (type is not (nameof(OrganizationUnit) or nameof(Position))) return;
        if (cancellations.Count > 0)
        {
            var ids = cancellations.Select(item => item.MovementId).Distinct().ToArray();
            var endpoints = await (from movement in db.PersonOrganizationalMovements.IgnoreQueryFilters().AsNoTracking()
                join source in db.PersonOrganizationalAssignments.IgnoreQueryFilters() on movement.SourceAssignmentId equals source.Id
                join target in db.PersonOrganizationalAssignments.IgnoreQueryFilters() on movement.TargetAssignmentId equals target.Id
                where ids.Contains(movement.Id)
                select new { movement.Id, From = source.OrganizationUnitPositionId, To = target.OrganizationUnitPositionId }).ToDictionaryAsync(item => item.Id, ct);
            foreach (var cancellation in cancellations)
                if (endpoints.TryGetValue(cancellation.MovementId, out var pair))
                { pairRequests.Add((cancellation.Proposal, null, pair.From, "Posición principal")); pairRequests.Add((cancellation.Proposal, null, pair.To, "Posición principal")); }
        }
        var publicIds = pairRequests.Where(item => item.PublicId.HasValue).Select(item => item.PublicId!.Value).Distinct().ToArray();
        var internalIds = pairRequests.Where(item => item.InternalId.HasValue).Select(item => item.InternalId!.Value).Distinct().ToArray();
        var pairs = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking()
            .Where(pair => publicIds.Contains(pair.PublicId) || internalIds.Contains(pair.Id))
            .Select(pair => new { pair.Id, pair.PublicId, pair.OrganizationUnitId, pair.PositionId }).ToArrayAsync(ct);
        var byPublic = pairs.ToDictionary(pair => pair.PublicId);
        var byInternal = pairs.ToDictionary(pair => pair.Id);
        foreach (var request in pairRequests)
        {
            var pair = request.PublicId.HasValue ? byPublic.GetValueOrDefault(request.PublicId.Value) : byInternal.GetValueOrDefault(request.InternalId!.Value);
            if (pair is not null) Link(request.Proposal, type == nameof(Position) ? pair.PositionId : pair.OrganizationUnitId, request.TypeLabel);
        }
    }
}
