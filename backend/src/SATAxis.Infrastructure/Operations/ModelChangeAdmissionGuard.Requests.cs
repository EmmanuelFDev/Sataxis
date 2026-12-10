using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    private static readonly string[] OpenRequestStates =
    [
        ModelChangeRequestStatuses.PendingReason, ModelChangeRequestStatuses.PendingApproval,
        ModelChangeRequestStatuses.Accepted, ModelChangeRequestStatuses.Failed, ModelChangeRequestStatuses.Scheduled
    ];

    internal static IQueryable<ModelChangeRequest> OpenRequests(SataxisDbContext db)
        => db.ModelChangeRequests.AsNoTracking().Where(x => !x.IsDeleted && OpenRequestStates.Contains(x.Status));

    // El registro y los cambios inversos comparten la misma exclusión transaccional.
    // La FK de programación no concede al llamador permiso para ignorar una propuesta.
    private static async Task RequireCompatibleRequestsAsync(SataxisDbContext db,
        Proposal proposal, IReadOnlyList<ModelChangeAdmissionScope> requested,
        HashSet<(Guid Connector, string Value)>? applicationClaims, CancellationToken ct)
    {
        var pending = await OpenRequests(db)
            .Select(x => new { x.PublicId, x.EntityType, x.EntityId, x.PayloadJson, x.Status, x.ExecutionQueueItemId })
            .ToDictionaryAsync(x => x.PublicId, ct);
        foreach (var entry in db.ChangeTracker.Entries<ModelChangeRequest>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var row = entry.Entity;
            pending.Remove(row.PublicId);
            if (entry.State != EntityState.Deleted && !row.IsDeleted && OpenRequestStates.Contains(row.Status))
                pending.Add(row.PublicId, new { row.PublicId, row.EntityType, row.EntityId, row.PayloadJson, row.Status, row.ExecutionQueueItemId });
        }

        foreach (var row in pending.Values)
        {
            ModelChangeAdmissionEvidence evidence;
            try
            {
                evidence = ReadEvidence(row.PayloadJson, row.EntityType, row.EntityId)
                    ?? throw new ResourceVersionConflictException("La solicitud pendiente no conserva el alcance del cambio.");
            }
            catch (ResourceVersionConflictException) when (
                row.EntityType is nameof(Company) or nameof(BusinessProcess) or nameof(OrganizationUnitType) or nameof(CostCenter)
                && !PotentiallyRelevant(row.EntityType, requested))
            {
                // Sólo contratos con extremos acotados. Una referencia ilegible
                // de Proceso puede incluir Empresa, nunca una plantilla o un informe.
                continue;
            }
            var independent = row.EntityType == proposal.EntityType && row.EntityId == proposal.EntityId
                && row.ExecutionQueueItemId is null && row.Status is ModelChangeRequestStatuses.PendingApproval or ModelChangeRequestStatuses.Accepted
                && (proposal.OperationType == ExecutionOperationTypes.UpdateAttributes && CanShareLocalProfile(row.PayloadJson, proposal)
                    || IsNotesBeforeAccountPlan(row.PayloadJson, proposal));
            if ((row.EntityType == nameof(BusinessApplication) && row.EntityId != proposal.EntityId
                && applicationClaims is { Count: > 0 }
                && applicationClaims.Overlaps(ApplicationClaims(Read<Proposal>(row.PayloadJson) with { EntityType = row.EntityType }) ?? []))
                || requested.Any(current => !(independent && current.EntityType == proposal.EntityType && current.EntityId == proposal.EntityId)
                && evidence.Scopes.Any(prior => prior.EntityType == current.EntityType
                    && prior.EntityId == current.EntityId && Conflicts(prior, current))))
                throw new ResourceVersionConflictException(ConflictMessage, "IncompatibleProposal",
                    new(row.PublicId, "model", row.Status));
        }
    }

    private static HashSet<(Guid Connector, string Value)>? ApplicationClaims(Proposal proposal)
        => proposal.EntityType == nameof(BusinessApplication)
            ? BusinessApplicationManagementService.ReadUniqueClaims(proposal.OperationVariant, proposal.BeforeJson, proposal.AfterJson)
            : null;

    private static bool IsNotesBeforeAccountPlan(string payload, Proposal proposal)
    {
        if (proposal.EntityType != nameof(Person)
            || proposal.OperationVariant != ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant
            || !ApplicationConnectorAccountRecipientAccessService.HasPersonInputs(proposal.AfterJson)) return false;
        var previous = Read<Proposal>(payload);
        return previous.OperationVariant == AccessChangeTaskApplicationService.LocalPersonProfileVariant
            && previous.UpdateIntent?.ChangedProperties is ["notes"];
    }

    private static bool CanShareLocalProfile(string payload, Proposal proposal) => proposal.EntityType switch
    {
        nameof(Company) => proposal.SupportsDelta && ModelFieldDelta.Independent(payload, proposal.UpdateIntent, CompanyFields),
        nameof(MatrixTemplate) => proposal.SupportsDelta && ModelFieldDelta.IndependentTemplate(payload, proposal.UpdateIntent),
        nameof(Person) => proposal.SupportsDelta && proposal.OperationVariant == AccessChangeTaskApplicationService.LocalPersonProfileVariant
            && ModelFieldDelta.IndependentPersonProfile(payload, proposal.UpdateIntent),
        var entity when proposal.SupportsDelta && entity != nameof(BusinessApplication) && ModelFieldDelta.ProfileFields(entity) is { } fields =>
            ModelFieldDelta.Independent(payload, proposal.UpdateIntent, fields),
        nameof(OrganizationUnit) => IndependentResponsibilityChange.CanShare(payload, proposal.UpdateIntent,
            OrganizationTreeAdministrationService.LocalProfileVariant, OrganizationTreeAdministrationService.UnitOwnerFields),
        nameof(BusinessApplication) => proposal.SupportsDelta && ModelFieldDelta.Independent(payload, proposal.UpdateIntent,
                ModelFieldDelta.ProfileFields(nameof(BusinessApplication))!)
            || IndependentResponsibilityChange.CanShare(payload, proposal.UpdateIntent,
            BusinessApplicationManagementService.LocalProfileVariant, BusinessApplicationManagementService.ModelOwnerFields),
        _ => false
    };
}
