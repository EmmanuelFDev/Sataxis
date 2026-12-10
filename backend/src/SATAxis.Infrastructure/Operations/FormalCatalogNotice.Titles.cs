using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class FormalCatalogNotice
{
    // Se guarda junto al alcance aplicado: los finales no reconstruyen nombres desde el catálogo vigente.
    private static async Task<string> FactTitleAsync(SataxisDbContext db, PublicEntity entity, string entityType, string label,
        string name, string[] operations, BaseEntity? relationship, CancellationToken ct)
    {
        if (entity is Person person && relationship is PersonAdditionalLaborRoleAssignment additional)
        {
            var role = await db.LaborRoles.IgnoreQueryFilters().Where(x => x.Id == additional.LaborRoleId)
                .Select(x => x.Name).SingleOrDefaultAsync(ct);
            return NotificationEventTitles.AdditionalRole(role, person.FullName,
                operations.Contains(ExecutionOperationTypes.RemoveAdditionalLaborRole, StringComparer.Ordinal));
        }
        if (entity is Position position && relationship is PositionLaborRole link && operations.Length == 1)
        {
            var role = await db.LaborRoles.IgnoreQueryFilters().Where(x => x.Id == link.LaborRoleId)
                .Select(x => x.Name).SingleOrDefaultAsync(ct);
            return NotificationEventTitles.Text($"{NotificationEventTitles.Named("Rol Laboral", role)} "
                + (operations[0] == ExecutionOperationTypes.RemoveLaborRole ? "retirado de" : "agregado a")
                + $" la {NotificationEventTitles.Named("Posición", position.Name)}");
        }
        if (entity is OrganizationUnitPosition pair)
        {
            if (operations.SequenceEqual([ExecutionOperationTypes.RemovePosition]))
            {
                var unitName = await db.OrganizationUnits.IgnoreQueryFilters().Where(x => x.Id == pair.OrganizationUnitId).Select(x => x.Name).SingleOrDefaultAsync(ct);
                var positionName = await db.Positions.IgnoreQueryFilters().Where(x => x.Id == pair.PositionId).Select(x => x.Name).SingleOrDefaultAsync(ct);
                return NotificationEventTitles.Text($"{NotificationEventTitles.Named("Posición", positionName)} retirada de la {NotificationEventTitles.Named("Unidad", unitName)}");
            }
            if (relationship is OrganizationUnitPositionLaborRole contextual && operations.Length == 1)
            {
                var role = await db.LaborRoles.IgnoreQueryFilters().Where(x => x.Id == contextual.LaborRoleId).Select(x => x.Name).SingleOrDefaultAsync(ct);
                return NotificationEventTitles.Text($"{NotificationEventTitles.Named("Rol Laboral", role)} "
                    + (operations[0] == ExecutionOperationTypes.RemoveContextualLaborRole ? "retirado de" : "agregado a")
                    + $" {NotificationEventTitles.Text(name, 180)}");
            }
            return NotificationEventTitles.Text($"Roles Laborales de {NotificationEventTitles.Text(name, 180)} actualizados");
        }
        if (entity is AgileStructureRoleConfiguration configuration)
        {
            var role = await db.AgileRoles.IgnoreQueryFilters().Where(x => x.Id == configuration.AgileRoleId).Select(x => x.Name).SingleOrDefaultAsync(ct);
            var structure = await AgileCatalogNotice.StructureAsync(db, configuration.StructureType, configuration.StructureId, ct);
            var structureName = (await CatalogResponsibilityNotice.ReadAsync(db, structure, ct)).Name;
            var target = NotificationEventTitles.Named("Rol Agile", role) + $" en {NotificationEventTitles.Text(structureName, 120)}";
            if (operations.Length != 1) return NotificationEventTitles.Text("Configuración del " + target + " actualizada");
            return NotificationEventTitles.Text(operations[0] switch
            {
                ExecutionOperationTypes.AssignStructureRole => NotificationEventTitles.Named("Rol Agile", role) + $" configurado en {NotificationEventTitles.Text(structureName, 120)}",
                ExecutionOperationTypes.RemoveStructureRole => NotificationEventTitles.Named("Rol Agile", role) + $" retirado de {NotificationEventTitles.Text(structureName, 120)}",
                ExecutionOperationTypes.ActivateStructureRole => "Configuración del " + target + " activada",
                ExecutionOperationTypes.DeactivateStructureRole => "Configuración del " + target + " desactivada",
                ExecutionOperationTypes.ChangeTechnicalComposition => "Composición del " + target + " actualizada",
                ExecutionOperationTypes.UpdateStructureRoleValidity => "Vigencia del " + target + " modificada",
                _ => "Configuración del " + target + " actualizada"
            });
        }
        return NotificationEventTitles.ModelFact(entityType, label, name, operations,
            entity is Account account && account.IsMainAccount);
    }
}
