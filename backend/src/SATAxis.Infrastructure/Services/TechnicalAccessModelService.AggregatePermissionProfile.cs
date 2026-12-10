using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private async Task<TechnicalPermissionModelReadModel> ApplyAggregatePermissionProfileAsync(long id,
        SaveTechnicalPermissionModelRequest request, OperationReasonContinuation? operationReason, CancellationToken ct)
    {
        var before = await GetTechnicalPermissionByInternalIdAsync(id, ct)
            ?? throw new InvalidOperationException("No se encontró el Permiso Técnico de la propuesta.");
        var reason = operationReason
            ?? throw new InvalidOperationException("La aplicación del Permiso Técnico no conserva la procedencia de Motivo.");
        var name = Required(request.Name, "Nombre", 180);
        var description = Clean(request.Description);
        var criticality = Clean(request.Criticality, "Medium");
        if (before.Name == name && before.Description == description && before.Criticality == criticality) return before;

        var permission = await _db.TechnicalPermissions.SingleAsync(x => x.Id == id, ct);
        ApplyRowVersion(_db.Entry(permission), request.RowVersion);
        permission.Name = name;
        permission.Description = description;
        permission.Criticality = criticality;
        permission.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        var after = await GetTechnicalPermissionByInternalIdAsync(id, ct)
            ?? throw new InvalidOperationException("No se pudo recuperar el Permiso Técnico aplicado.");
        await _audit.WriteOperationReasonAsync("UpdateTechnicalPermissionModel", nameof(TechnicalPermission), permission.PublicId,
            before, after, reason.Reason, reason.Context, ct, module: "Catálogo funcional", category: "Implementación técnica",
            severity: IsCritical(criticality) ? "Warning" : "Information", eventType: "TechnicalPermissionModelChanged",
            message: "Se actualizó el perfil del Permiso Técnico conservando su destino.");
        return after;
    }
}
