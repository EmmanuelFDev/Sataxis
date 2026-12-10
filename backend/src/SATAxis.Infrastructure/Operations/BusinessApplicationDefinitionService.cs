using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class BusinessApplicationDefinitionService(SataxisDbContext db,
    IBusinessApplicationManagementService applications, ITechnicalAccessModelService models,
    ITechnicalCatalogLifecycleService lifecycle) : IBusinessApplicationDefinitionService
{
    public Task<ApprovalPreviewDto> PreviewApprovalsAsync(Guid? id, SaveBusinessApplicationDefinitionRequest request,
        Guid requester, CancellationToken cancellationToken = default) =>
        applications is BusinessApplicationManagementService management
            ? management.PreviewDefinitionApprovalsAsync(id, request, models, lifecycle, requester, cancellationToken)
            : throw new InvalidOperationException("No está disponible el coordinador de gobierno de Aplicaciones.");

    public async Task<BusinessApplicationDefinitionSaveResult> SaveAsync(Guid? id,
        SaveBusinessApplicationDefinitionRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            if (db.ApplicationDefinitionExecution is not null) return await SaveInTransactionAsync(id, request, cancellationToken);
            if (applications is not BusinessApplicationManagementService management)
                throw new InvalidOperationException("No está disponible el coordinador de gobierno de Aplicaciones.");
            return await management.SaveDefinitionModelAsync(id, request, models, lifecycle, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ResourceVersionConflictException("La definición cambió. Recargue y revise la edición.");
        }
    }

    private Task<BusinessApplicationDefinitionSaveResult> SaveInTransactionAsync(Guid? id,
        SaveBusinessApplicationDefinitionRequest request, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync<BusinessApplicationDefinitionSaveResult>(db, async ct =>
        {
            if (request.Application is null || request.Permissions is null || request.Roles is null
                || request.Permissions.Any(x => x is null) || request.Roles.Any(x => x is null))
                throw new InvalidOperationException("Debe enviar una Aplicación y listas de cambios técnicos válidas.");
            if (request.Permissions.Count + request.Roles.Count > 1000)
                throw new InvalidOperationException("El borrador admite como máximo 1000 cambios técnicos.");
            var reason = request.Reason?.Trim() ?? "";
            if (reason.Length > 4000)
                throw new InvalidOperationException("El motivo no puede superar los 4000 caracteres.");
            var oldConnectors = id.HasValue
                ? (await applications.GetConnectorsAsync(id.Value, ct)
                    ?? throw new InvalidOperationException("No se encontró la Aplicación.")).Select(x => x.ConnectorId).ToArray()
                : Array.Empty<Guid>();
            var connectorIds = request.Application.ConnectorIds?.ToArray() ?? (id.HasValue ? oldConnectors
                : throw new InvalidOperationException("Debe enviar la selección de Conectores de la Aplicación."));
            if (id.HasValue && request.Application.ConnectorIds is not null && (request.OriginalConnectorIds is null
                || !oldConnectors.Order().SequenceEqual(request.OriginalConnectorIds.Order())))
                throw new ResourceVersionConflictException("Los Conectores de la Aplicación cambiaron. Recargue y revise la selección.");
            if (connectorIds.Contains(Guid.Empty) || connectorIds.Distinct().Count() != connectorIds.Length)
                throw new InvalidOperationException("La selección de Conectores contiene identificadores inválidos o repetidos.");
            var configurations = request.ConnectorConfigurations ?? [];
            if (configurations.Any(x => x is null || !connectorIds.Contains(x.ConnectorId))
                || configurations.Select(x => x.ConnectorId).Distinct().Count() != configurations.Count)
                throw new InvalidOperationException("La configuración debe corresponder a Conectores asociados y no repetidos.");
            var keys = request.Permissions.Select(x => x.Key).Concat(request.Roles.Select(x => x.Key)).ToArray();
            if (keys.Contains(Guid.Empty) || keys.Distinct().Count() != keys.Length)
                throw new InvalidOperationException("Los accesos del borrador deben tener identificadores únicos.");
            foreach (var change in request.Permissions)
            {
                ValidateChange(change.Key, change.Id, change.Operation, change.Definition is not null);
                if (change.Definition is not null && !connectorIds.Contains(change.Definition.ConnectorId))
                    throw new InvalidOperationException("El Permiso usa un Conector que no está seleccionado en la Aplicación.");
                if (change.Id.HasValue)
                {
                    var current = await models.GetTechnicalPermissionAsync(change.Id.Value, ct)
                        ?? throw new InvalidOperationException("No se encontró un Permiso del borrador.");
                    EnsureOwnedAndCurrent(id, current.BusinessApplicationId, change.RowVersion, current.RowVersion);
                    EnsureSuccess(await lifecycle.ValidateTechnicalPermissionMutationAsync(change.Id.Value, ct));
                }
            }
            foreach (var change in request.Roles)
            {
                ValidateChange(change.Key, change.Id, change.Operation, change.Definition is not null);
                if (change.Definition is not null && (!change.Definition.ConnectorId.HasValue || !connectorIds.Contains(change.Definition.ConnectorId.Value)))
                    throw new InvalidOperationException("El Rol usa un Conector que no está seleccionado en la Aplicación.");
                if (change.Id.HasValue)
                {
                    var current = await models.GetTechnicalRoleAsync(change.Id.Value, ct)
                        ?? throw new InvalidOperationException("No se encontró un Rol del borrador.");
                    EnsureOwnedAndCurrent(id, current.BusinessApplicationId, change.RowVersion, current.RowVersion);
                    EnsureSuccess(await lifecycle.ValidateTechnicalRoleMutationAsync(change.Id.Value, ct));
                }
            }
            SATAxis.Domain.Entities.BusinessApplication application;
            if (id.HasValue)
            {
                EnsureSuccess(await lifecycle.ValidateBusinessApplicationMutationAsync(id.Value, ct));
                var current = await applications.GetAsync(id.Value, ct)
                    ?? throw new InvalidOperationException("No se encontró la Aplicación.");
                if (Convert.ToBase64String(current.RowVersion) != request.RowVersion)
                    throw new ResourceVersionConflictException("La Aplicación cambió. Recargue y revise la edición.");
                if (db.ApplicationDefinitionExecution is { Applying: true } && applications is BusinessApplicationManagementService management)
                    await management.RequireStableApplicationCodeAsync(current, request.Application.Code, ct, request);
                var profile = request.Application;
                application = await applications.UpdateAsync(id.Value, new PutBusinessApplicationRequest {
                    Code = profile.Code, Name = profile.Name, Description = profile.Description ?? "",
                    Criticality = profile.Criticality ?? "Medium", Status = profile.Status ?? "Active",
                    CertificationFrequency = profile.CertificationFrequency ?? current.CertificationFrequency,
                    FunctionalOwnerPersonId = profile.FunctionalOwnerPersonId,
                    TechnicalOwnerPersonId = profile.TechnicalOwnerPersonId,
                    BusinessProcessIds = profile.BusinessProcessIds?.ToArray() ?? [], RowVersion = current.RowVersion
                }, ct) ?? throw new InvalidOperationException("No se encontró la Aplicación.");
                foreach (var connectorId in connectorIds.Except(oldConnectors))
                    await applications.CreateConnectorAsync(id.Value, new(connectorId), ct);
            }
            else application = await applications.CreateAsync(request.Application, ct);

            foreach (var configuration in configurations)
                await applications.ConfigureConnectorAsync(application.PublicId, configuration,
                    !oldConnectors.Contains(configuration.ConnectorId), ct);

            var pending = (await models.SaveApplicationDraftsAsync(application.PublicId, request.Permissions, request.Roles, reason, ct)).Count;
            if (request.Application.Status is not null && application.Status != request.Application.Status) pending++;
            foreach (var change in request.Roles.Where(x => x.Operation == "Delete"))
                pending += EnsureSuccess(await lifecycle.DeleteTechnicalRoleAsync(change.Id!.Value, ct, reason));
            foreach (var change in request.Permissions.Where(x => x.Operation == "Delete"))
                pending += EnsureSuccess(await lifecycle.DeleteTechnicalPermissionAsync(change.Id!.Value, ct, reason));
            var removedConnectors = oldConnectors.Except(connectorIds).ToArray();
            Guid? deletionBatchId = removedConnectors.Length > 1 ? Guid.NewGuid() : null;
            foreach (var connectorId in removedConnectors)
                pending += EnsureSuccess(await lifecycle.DeleteBusinessApplicationConnectorAsync(
                    application.PublicId, connectorId, ct, deletionBatchId, reason));
            application = await applications.GetAsync(application.PublicId, ct)
                ?? throw new InvalidOperationException("No se pudo recuperar la Aplicación guardada.");
            return new BusinessApplicationDefinitionSaveResult(application, pending);
        }, cancellationToken, IsolationLevel.Serializable);

    private static void ValidateChange(Guid key, Guid? id, string operation, bool hasDefinition)
    {
        if ((id.HasValue && id.Value != key) || operation is not ("Save" or "Delete")
            || (operation == "Save" && !hasDefinition) || (operation == "Delete" && (!id.HasValue || hasDefinition)))
            throw new InvalidOperationException("El cambio técnico del borrador no es válido.");
    }

    private static void EnsureOwnedAndCurrent(Guid? applicationId, Guid? owner, string? version, string currentVersion)
    {
        if (!applicationId.HasValue || owner != applicationId.Value)
            throw new InvalidOperationException("El acceso técnico no pertenece a esta Aplicación.");
        if (string.IsNullOrEmpty(version) || version != currentVersion)
            throw new ResourceVersionConflictException("Un acceso técnico cambió. Recargue y revise la edición.");
    }

    internal static int EnsureSuccess(UseCaseResponse? response)
    {
        if (response is null) return 0;
        var value = System.Text.Json.JsonSerializer.SerializeToElement(response.Value);
        if ((int)response.Status >= 400)
        {
            var message = value.ValueKind == System.Text.Json.JsonValueKind.Object && value.TryGetProperty("message", out var text)
                ? text.GetString() : "No se pudo completar un cambio del borrador. Revise sus dependencias.";
            throw new InvalidOperationException(message);
        }
        if (response.Value is AccessChangeTaskDto) return 1;
        return value.ValueKind == System.Text.Json.JsonValueKind.Object && value.TryGetProperty("deleted", out var deleted)
            && deleted.ValueKind == System.Text.Json.JsonValueKind.False ? 1 : 0;
    }
}
