using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

internal static class ApplicationModelSqlTestPolicies
{
    // Los escenarios de contratos inmediatos eligen su modo dentro de su propia base temporal.
    public static async Task UseImmediateAsync(SataxisDbContext db)
    {
        foreach (var (entity, operation) in new[] { (nameof(BusinessApplication), "Create"), (nameof(BusinessApplication), "UpdateAttributes"),
                     (nameof(BusinessApplicationConnector), "AssignRelation"), (nameof(BusinessApplicationConnector), "UpdateAttributes") })
        {
            var scope = ModelBusinessActionScopes.Resolve(new(entity, operation));
            if (await db.ActionGovernancePolicies.AnyAsync(x => x.EntityType == scope.EntityType && x.OperationType == scope.OperationType)) continue;
            db.Add(new ActionGovernancePolicy { Code = scope.EntityType + scope.OperationType, Name = "Contrato inmediato de prueba", EntityType = scope.EntityType,
                OperationType = scope.OperationType, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        }
        await db.SaveChangesAsync();
    }
}
