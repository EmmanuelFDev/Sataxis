using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private static bool PreservesLegacyRoleDestination(TechnicalRoleModelReadModel? current, SaveTechnicalRoleModelRequest request)
    {
        if (current is not { AccessMechanismId: null, TechnicalAccessResourceId: not null }
            || current.Status == "Pending"
            || current.Action is not ("SqlCustomCommand" or "SqlEntitlementTable")
            || current.TechnicalAccessResourceId != request.TechnicalAccessResourceId)
            return false;

        var baseline = PutTechnicalRoleRequest.From(current).ToSaveRequest();
        if (request.Resource is not null
            && TechnicalResourceDefinition.From(request.Resource) != TechnicalResourceDefinition.From(baseline.Resource))
            return false;

        static TechnicalRoleDefinition Definition(SaveTechnicalRoleModelRequest value)
            => TechnicalRoleDefinition.From(value with
            {
                Code = value.Code.Trim(), Name = "", Description = "", Criticality = "", Resource = null,
                TechnicalPermissionIds = (value.TechnicalPermissionIds ?? []).Order().ToArray(),
                RoleRelations = (value.RoleRelations ?? []).OrderBy(x => x.ContributingTechnicalRoleId).ToArray(),
                Operations = (value.Operations ?? []).Select(PutTechnicalRoleOperationRequest.From)
                    .Where(x => !PutTechnicalRoleOperationRequest.IsInheritedDefault(x))
                    .OrderBy(x => x.OperationType, StringComparer.Ordinal).Select(x => x.ToModel()).ToArray()
            });

        // Comparar todos los campos técnicos y las colecciones antes de conservar el destino existente.
        return JsonSerializer.Serialize(Definition(baseline)) == JsonSerializer.Serialize(Definition(request));
    }

    private Task<TechnicalRoleModelReadModel> ApplyLegacyRoleProfileAsync(TechnicalRoleModelReadModel before,
        SaveTechnicalRoleModelRequest request, OperationReasonContinuation? operationReason, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            var appliedReason = operationReason ?? throw new InvalidOperationException("La aplicación del Rol Técnico no conserva la procedencia de Motivo.");
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var role = await _db.TechnicalRoles.SingleAsync(x => x.Id == before.InternalId, token);
            ApplyRowVersion(_db.Entry(role), request.RowVersion);
            role.Name = Required(request.Name, "Nombre", 180);
            role.Description = Clean(request.Description);
            role.Criticality = Clean(request.Criticality, "Medium");
            role.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(token);
            var after = await GetTechnicalRoleByInternalIdAsync(role.Id, token)
                ?? throw new InvalidOperationException("No se pudo recuperar el Rol Técnico aplicado.");
            await _audit.WriteOperationReasonAsync("UpdateTechnicalRoleModel", nameof(TechnicalRole), role.PublicId,
                before, after, appliedReason.Reason, appliedReason.Context, token,
                module: "Catálogo funcional", category: "Modelo de acceso", severity: "Information",
                eventType: "TechnicalRoleModelChanged", message: "Se actualizó el perfil del Rol Técnico conservando su destino.");
            return after;
        }, ct, IsolationLevel.Serializable);
}
