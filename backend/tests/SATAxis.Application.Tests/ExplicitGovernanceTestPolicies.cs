using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

/// <summary>Declara el modo directo de fixtures que prueban otros contratos, sin cambiar los defaults del producto.</summary>
internal static class ExplicitGovernanceTestPolicies
{
    internal static async Task ImmediateAsync(SataxisDbContext db, params string[] entities)
    {
        var configured = await db.ActionGovernancePolicies.Select(x => new { x.EntityType, x.OperationType }).ToArrayAsync();
        var scopes = ModelActionExecutionPolicies.Defaults.Where(x => x.AllowedModes.Contains(ActionExecutionModes.Immediate)
            && entities.Any(entity => Matches(entity, x))).Select(x => new ModelChangePolicyScope(x.PolicyEntityType ?? x.EntityType,
                x.PolicyOperationType ?? x.OperationType)).DistinctBy(x => x.Key);
        foreach (var scope in scopes.Where(x => !configured.Any(y => y.EntityType == x.EntityType && y.OperationType == x.OperationType)))
            db.Add(new ActionGovernancePolicy { Code = "FIXTURE_DIRECT_" + scope.EntityType + scope.OperationType,
                Name = "Operación directa explícita del fixture", EntityType = scope.EntityType, OperationType = scope.OperationType,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
    }

    private static bool Matches(string entity, ActionExecutionPolicyDto action)
    {
        if (entity == action.EntityType) return true;
        return entity switch
        {
            nameof(PositionLaborRole) => action.EntityType == nameof(Position) && action.OperationType is "AddLaborRole" or "RemoveLaborRole",
            nameof(OrganizationUnitPosition) => action.EntityType == nameof(OrganizationUnit)
                && action.OperationType is "AddPosition" or "RemovePosition" or "AddContextualLaborRole" or "RemoveContextualLaborRole",
            nameof(OrganizationUnitPositionLaborRole) => action.EntityType == nameof(OrganizationUnit)
                && action.OperationType is "AddContextualLaborRole" or "RemoveContextualLaborRole",
            nameof(PersonAdditionalLaborRoleAssignment) => action.EntityType == nameof(Person)
                && action.OperationType is "AddAdditionalLaborRole" or "RemoveAdditionalLaborRole",
            nameof(PersonOrganizationalAssignment) => action.EntityType == nameof(Person)
                && action.OperationType is "AssignOrganizationalPosition" or "MoveOrganizationalPosition" or "RemoveOrganizationalAssignment"
                    or "UpdatePrimaryOrganizationalPosition" or "CancelOrganizationalSchedule",
            nameof(PersonAgileRoleAssignment) => action.EntityType == nameof(Person)
                && (action.OperationType.StartsWith("AssignAgileRoleIn", StringComparison.Ordinal)
                    || action.OperationType.StartsWith("RemoveAgileAssignmentIn", StringComparison.Ordinal)
                    || action.OperationType.StartsWith("ExtendAgileAssignmentIn", StringComparison.Ordinal)),
            nameof(AgileStructureRoleConfiguration) => action.EntityType == nameof(AgileRole)
                && action.OperationType is "AssignStructureRole" or "RemoveStructureRole" or "ActivateStructureRole"
                    or "DeactivateStructureRole" or "UpdateStructureRoleValidity" or "ChangeTechnicalComposition",
            nameof(BusinessApplicationConnector) => action.EntityType == nameof(BusinessApplication)
                && action.OperationType is "UpdateConnectors" or "UpdateExternalIdentifier",
            _ => false
        };
    }
}
