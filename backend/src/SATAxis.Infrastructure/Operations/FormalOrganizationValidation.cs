using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class FormalOrganizationValidation
{
    public static async Task<UseCaseResponse?> ValidatePersonCostCenterAsync(
        SataxisDbContext db,
        long? companyId,
        long? costCenterId,
        CancellationToken cancellationToken,
        long? retainedInactiveCostCenterId = null
    )
    {
        if (!costCenterId.HasValue)
        {
            return null;
        }
        var costCenter = await db.CostCenters.IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == costCenterId.Value && !x.IsDeleted, cancellationToken);
        if (costCenter is null)
        {
            return UseCaseResponse.Conflict("El centro de costo seleccionado está eliminado o no existe.");
        }
        if (costCenter.CreationPending || (costCenter.Status != "Active" && costCenter.Id != retainedInactiveCostCenterId))
        {
            return UseCaseResponse.Conflict("El centro de costo seleccionado no está activo.");
        }
        return null;
    }
}
