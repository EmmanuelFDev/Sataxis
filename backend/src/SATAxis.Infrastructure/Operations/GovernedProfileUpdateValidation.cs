using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class GovernedProfileUpdateValidation
{
    public static async Task ValidateAsync(SataxisDbContext db, Person current, PersonUpdateSnapshot proposal, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(proposal.FirstName) || string.IsNullOrWhiteSpace(proposal.LastName)
            || string.IsNullOrWhiteSpace(proposal.EmploymentStatus))
            throw new InvalidOperationException("La propuesta de la Identidad tiene datos obligatorios incompletos.");
        if (proposal.CompanyId.HasValue && !await db.Companies.AnyAsync(x => x.Id == proposal.CompanyId && !x.IsDeleted, ct))
            throw new InvalidOperationException("La Empresa de la propuesta ya no existe.");
        var remainsInactive = !string.IsNullOrWhiteSpace(proposal.EmploymentStatus)
            && !proposal.EmploymentStatus.Equals("Active", StringComparison.OrdinalIgnoreCase)
            && !proposal.EmploymentStatus.Equals("Activo", StringComparison.OrdinalIgnoreCase);
        if (await FormalOrganizationValidation.ValidatePersonCostCenterAsync(db, proposal.CompanyId, proposal.CostCenterId, ct,
            remainsInactive ? current.CostCenterId : null) is not null)
            throw new InvalidOperationException("El Centro de Costo de la propuesta ya no es válido para la Empresa indicada.");
    }

    public static async Task ValidateAsync(SataxisDbContext db, long id, OrganizationUnitUpdateSnapshot proposal, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(proposal.Code) || string.IsNullOrWhiteSpace(proposal.Name))
            throw new InvalidOperationException("Código y nombre de la Unidad Organizativa son obligatorios.");
        var typeStatus = await db.OrganizationUnitTypes.Where(x => x.Id == proposal.OrganizationUnitTypeId && !x.IsDeleted)
            .Select(x => x.Status).SingleOrDefaultAsync(ct);
        var currentTypeId = await db.OrganizationUnits.AsNoTracking().Where(x => x.Id == id && !x.IsDeleted)
            .Select(x => (long?)x.OrganizationUnitTypeId).SingleOrDefaultAsync(ct);
        if (typeStatus is null || (currentTypeId != proposal.OrganizationUnitTypeId
            && !(string.IsNullOrWhiteSpace(typeStatus) || new[] { "Active", "Enabled", "Activo", "Activa" }.Contains(typeStatus, StringComparer.OrdinalIgnoreCase))))
            throw new InvalidOperationException("El tipo de Unidad Organizativa de la propuesta ya no está vigente.");
        if (proposal.CompanyId.HasValue && !await db.Companies.AnyAsync(x => x.Id == proposal.CompanyId && !x.IsDeleted, ct))
            throw new InvalidOperationException("La Empresa de la propuesta ya no existe.");
        if (proposal.ResponsiblePersonId.HasValue && !await db.Persons.AnyAsync(x => x.Id == proposal.ResponsiblePersonId && !x.IsDeleted, ct))
            throw new InvalidOperationException("La Identidad responsable de la propuesta ya no existe.");
        if (await db.OrganizationUnits.AnyAsync(x => x.Id != id && !x.IsDeleted && x.CompanyId == proposal.CompanyId && x.Code == proposal.Code, ct))
            throw new InvalidOperationException("Ya existe una Unidad Organizativa vigente con ese código en el ámbito indicado.");
        var next = proposal.ParentOrganizationUnitId;
        var visited = new HashSet<long> { id };
        while (next.HasValue)
        {
            if (!visited.Add(next.Value))
                throw new InvalidOperationException("La unidad superior de la propuesta forma un ciclo en el árbol.");
            var parent = await db.OrganizationUnits.AsNoTracking().SingleOrDefaultAsync(x => x.Id == next && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("La unidad superior de la propuesta ya no existe.");
            next = parent.ParentOrganizationUnitId;
        }
    }
}
