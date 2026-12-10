using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class SecurityMatrixDefinitionProjection
{
    internal static async Task<SecurityMatrixHeaderDefinition> CurrentAsync(SataxisDbContext db, SecurityMatrix matrix, CancellationToken ct)
    {
        var draft = matrix.CurrentVersionId.HasValue ? await db.SecurityMatrixVersions.AsNoTracking()
            .Where(x => x.Id == matrix.CurrentVersionId && x.SecurityMatrixId == matrix.Id
                && x.Status != SecurityMatrixVersionStatuses.Published && x.Status != SecurityMatrixVersionStatuses.Archived)
            .Select(x => x.DefinitionJson).SingleOrDefaultAsync(ct) : null;
        return string.IsNullOrWhiteSpace(draft) ? await EffectiveAsync(db, matrix, ct)
            : GovernedModelDefinitionJson.Read<SecurityMatrixHeaderDefinition>(draft, "El borrador no conserva su cabecera de Matriz.", GovernedCatalogCommand.Json);
    }

    internal static SecurityMatrixResponse Overlay(SecurityMatrixResponse response, string definitionJson, bool draft)
    {
        if (!draft || string.IsNullOrWhiteSpace(definitionJson)) return response with { EditingDraft = draft };
        var value = GovernedModelDefinitionJson.Read<SecurityMatrixHeaderDefinition>(definitionJson, "El borrador no conserva su cabecera de Matriz.", GovernedCatalogCommand.Json);
        if (value.MatrixGroupId != response.MatrixGroupId) throw new InvalidOperationException("La cabecera del borrador no pertenece al Grupo de la Matriz.");
        return response with
        {
            Code = value.Code, Name = value.Name, Description = value.Description, MatrixType = value.MatrixType,
            TechnicalPlatformId = value.TechnicalPlatformId, BusinessApplicationId = value.BusinessApplicationId,
            OrganizationUnitId = value.OrganizationUnitId, OwnerPersonId = value.OwnerPersonId,
            EffectiveFrom = value.EffectiveFrom, EffectiveTo = value.EffectiveTo, Notes = value.Notes, EditingDraft = true
        };
    }

    internal static async Task<SecurityMatrixHeaderDefinition> EffectiveAsync(SataxisDbContext db, SecurityMatrix matrix, CancellationToken ct)
    {
        async Task<Guid?> Id<T>(long? id) where T : PublicEntity => id.HasValue
            ? await db.Set<T>().IgnoreQueryFilters().Where(x => x.Id == id.Value).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null;
        return new((await Id<MatrixGroup>(matrix.MatrixGroupId))!.Value, matrix.Code, matrix.Name, matrix.Description, matrix.MatrixType,
            await Id<TechnicalPlatform>(matrix.TechnicalPlatformId), await Id<BusinessApplication>(matrix.BusinessApplicationId),
            await Id<OrganizationUnit>(matrix.OrganizationUnitId), await Id<Person>(matrix.OwnerPersonId), matrix.EffectiveFrom, matrix.EffectiveTo, matrix.Notes);
    }

    internal static void Apply(SecurityMatrix target, SecurityMatrix value)
    {
        target.Code = value.Code; target.Name = value.Name; target.Description = value.Description; target.MatrixType = value.MatrixType;
        target.TechnicalPlatformId = value.TechnicalPlatformId; target.BusinessApplicationId = value.BusinessApplicationId;
        target.OrganizationUnitId = value.OrganizationUnitId; target.OwnerPersonId = value.OwnerPersonId;
        target.EffectiveFrom = value.EffectiveFrom; target.EffectiveTo = value.EffectiveTo; target.Notes = value.Notes;
    }
}
