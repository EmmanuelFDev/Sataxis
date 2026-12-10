using SATAxis.Application.Auth;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalConnectionConsoleApplicationService
{
    // Retención interna del escenario: no es un endpoint de edición ni acepta datos del cliente.
    internal async Task ProtectStoredConfigurationAsync(TechnicalConnection connection, CancellationToken token)
    {
        var values = ApplyConfiguration(connection, JsonSerializer.SerializeToElement(new { }));
        await UpsertSecretsAsync(connection.Id, values, token);
        await _db.SaveChangesAsync(token);
    }

    public Task<UseCaseResponse> UpdateAsync(Guid id, PutTechnicalConnectionRequest request, CancellationToken token = default)
        => UpdateFromApiAsync(id, _ => request, token);

    public Task<UseCaseResponse> PatchAsync(Guid id, JsonElement payload, CancellationToken token = default)
        => UpdateFromApiAsync(id, current => PartialUpdateContract<PutTechnicalConnectionRequest>.Apply(current,
            PartialUpdateContract<PutTechnicalConnectionRequest>.Read(payload, ConsoleUpdateExecution.Json), ConsoleUpdateExecution.Json), token);

    private async Task<UseCaseResponse> UpdateFromApiAsync(Guid id, Func<PutTechnicalConnectionRequest, PutTechnicalConnectionRequest> read, CancellationToken ct)
    {
        var result = await UpdateCoreAsync(id, read, ct, submissionKey: LocalModelChangeCatalog.SubmissionKey(_modelTasks));
        if (result.Value is not AccessChangeTaskDto local) return result;
        if (local.ApplicationStatus == ModelChangeRequestStatuses.Accepted)
            local = await LocalDescriptiveModelChange.CompleteAsync(_db, _modelTasks!, _audit, local, ct);
        var effective = await _db.TechnicalConnections.AsNoTracking().SingleAsync(x => x.PublicId == id, ct);
        return LocalDescriptiveModelChange.WithReceipt(await ToDtoAsync(effective, ct), local);
    }

    private async Task<UseCaseResponse> UpdateCoreAsync(Guid id, Func<PutTechnicalConnectionRequest, PutTechnicalConnectionRequest> read, CancellationToken token,
        long? applyingTaskId = null, Guid? submissionKey = null)
    {
        var selected = await ExternalDirectoryConfiguration.IsSelectedAsync(_db, id, token);
        var preview = await _db.TechnicalConnections.IgnoreQueryFilters().AsNoTracking().Include(value => value.TechnicalPlatform)
            .SingleOrDefaultAsync(value => value.PublicId == id && !value.IsDeleted, token);
        if (preview is null) return UseCaseResponse.NotFound();
        PutTechnicalConnectionRequest proposed;
        try { proposed = read(ToPut(preview)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return UseCaseResponse.BadRequest("La edición de la Conexión Técnica contiene valores no válidos."); }
        catch (JsonException) { return UseCaseResponse.BadRequest("La edición contiene propiedades o valores no admitidos."); }
        if (proposed.Configuration.ValueKind != JsonValueKind.Object)
            return UseCaseResponse.BadRequest("La configuración de la Conexión Técnica debe ser un objeto válido.");
        var technicalEdit = proposed.Type != preview.Type || proposed.Status != preview.Status || proposed.Credentials is { Count: > 0 }
            || proposed.Configuration.GetRawText() != ToPut(preview).Configuration.GetRawText();
        await using var lease = selected && technicalEdit ? await ExternalDirectoryChangeLock.AcquireAsync(_db, true, token) : null;
        return await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            // Comparte la frontera de registro con propuestas gobernadas y descubrimiento.
            // Se toma antes de leer filas para mantener el mismo orden de locks.
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            if (lease is not null) await ExternalDirectoryChangeLock.EnsureHeldAsync(_db, true, ct);
            if (selected != await ExternalDirectoryConfiguration.IsSelectedAsync(_db, id, ct))
                return UseCaseResponse.Conflict("La selección de Directorio externo cambió. Recargue la Conexión Técnica.");
            var entity = await _db.TechnicalConnections.IgnoreQueryFilters().Include(value => value.TechnicalPlatform)
                .SingleOrDefaultAsync(value => value.PublicId == id && !value.IsDeleted, ct);
            if (entity is null) return UseCaseResponse.NotFound();
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(entity), ct);
            var command = await TechnicalConfigurationModelCommand.ReadAsync(_db, applyingTaskId, nameof(TechnicalConnection), entity.Id, ModelOperationVariant, ct);
            if (command?.Applied == true) return UseCaseResponse.Ok(await ToDtoAsync(entity, ct));
            var noticeBefore = entity.CreationPending ? null : await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct);
            if (command?.IsCreation == true && (!entity.CreationPending || entity.Status != "Inactive"))
                throw new InvalidOperationException("El alta no conserva su reserva inactiva de Conexión Técnica.");
            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(TechnicalConnection), entity.Id, applyingTaskId, ct))
                return UseCaseResponse.Conflict("La Conexión Técnica tiene un cambio pendiente o fallido. Resuelva esa tarea antes de modificar su definición.");

            if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(TechnicalConnection), entity.Id, ct))
                return UseCaseResponse.Conflict("La Conexión Técnica tiene una eliminación pendiente.");
            var originalConfiguration = entity.ConfigurationJson;
            var originalType = entity.Type;
            var before = ToPut(entity);
            var request = read(before);
            var requestedProperties = request.RequestedProperties;
            ConsoleUpdateExecution.Validate(request, entity.RowVersion);
            var platform = await _db.TechnicalPlatforms.SingleOrDefaultAsync(value => value.PublicId == request.TechnicalPlatformId && !value.IsDeleted, ct);
            if (platform is null || platform.CreationPending || await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(TechnicalPlatform), platform.Id, ct))
                return UseCaseResponse.BadRequest("La Plataforma Técnica no existe o tiene una eliminación pendiente.");
            if (request.Type != entity.Type)
            {
                var inUse = await _db.Connectors.IgnoreQueryFilters().AnyAsync(value => value.TechnicalConnectionId == entity.Id, ct)
                    || await _db.AccountTechnicalConnections.IgnoreQueryFilters().AnyAsync(value => value.TechnicalConnectionId == entity.Id, ct)
                    || await _db.ConnectorRuns.IgnoreQueryFilters().AnyAsync(value => value.TechnicalConnectionId == entity.Id, ct)
                    || await _db.TechnicalAccessResources.IgnoreQueryFilters().AnyAsync(value => value.TechnicalConnectionId == entity.Id, ct);
                if (inUse) return UseCaseResponse.Conflict("El tipo no puede cambiarse porque la Conexión Técnica ya tiene dependencias operativas o históricas.");
            }
            var isOdbc = request.Type == TechnicalConnectionTypes.GenericOdbc;
            var existingCredentials = isOdbc || request.Credentials is { Count: > 0 }
                ? await _db.TechnicalConnectionParameters.Where(x => x.TechnicalConnectionId == entity.Id && x.IsSensitive).ToArrayAsync(ct) : [];
            foreach (var parameter in existingCredentials)
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(parameter), ct);
            if (isOdbc)
            {
                var options = ReadConfig(request.Configuration.GetRawText());
                var effectiveSecrets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (entity.Type == request.Type)
                    foreach (var parameter in existingCredentials.Where(parameter => parameter.Key.Equals(OdbcConnectorTransport.ConnectionStringKey, StringComparison.OrdinalIgnoreCase)
                        || parameter.Key.Equals(OdbcConnectorTransport.PasswordKey, StringComparison.OrdinalIgnoreCase)))
                        effectiveSecrets[parameter.Key] = _secrets.Unprotect(parameter.Value);
                foreach (var pair in request.Credentials ?? []) effectiveSecrets[pair.Key] = pair.Value;
                if (ValidateOdbcCredentials(options, effectiveSecrets) is { } invalidOdbc)
                    return invalidOdbc;
            }
            var changedCredentials = (request.Credentials ?? []).Where(pair => !existingCredentials.Any(x =>
                x.Key.Equals(pair.Key, StringComparison.OrdinalIgnoreCase) && _secrets.Unprotect(x.Value) == pair.Value))
                .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
            before = WithCredentials(before, changedCredentials.Keys.ToDictionary(key => key,
                key => existingCredentials.Any(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ? "[CONFIGURED]" : "[NOT_CONFIGURED]"));
            var normalized = new PutTechnicalConnectionRequest
            {
                RowVersion = request.RowVersion, Code = request.Code.Trim(), Name = request.Name.Trim(), Type = request.Type,
                TechnicalPlatformId = request.TechnicalPlatformId, Status = request.Status, Description = request.Description,
                Configuration = TechnicalConnectionUpdateConfiguration.Normalize(request.Configuration, entity.Type, request.Type),
                Credentials = changedCredentials.Keys.ToDictionary(key => key, _ => "[REPLACEMENT_PENDING]")
            };
            var intent = PartialUpdateContract<PutTechnicalConnectionRequest>.Describe(before, normalized, ConsoleUpdateExecution.Json, requestedProperties);
            if (intent.ChangedProperties.Count == 0 && !entity.CreationPending) return UseCaseResponse.Ok(await ToDtoAsync(entity, ct));
            if (!applyingTaskId.HasValue) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(TechnicalConnection), entity.Id, ct, intent);
            if ((intent.ChangedProperties.Contains("configuration") || intent.ChangedProperties.Contains("type")
                || intent.ChangedProperties.Contains("status") || changedCredentials.Count > 0)
                && await ConnectorConfigurationMaintenance.HasRunningWorkAsync(_db, entity.Id, null, ct))
                return UseCaseResponse.Conflict(ConnectorConfigurationMaintenance.RunningWorkMessage);
            if (platform.Id != entity.TechnicalPlatformId)
            {
                if (!applyingTaskId.HasValue)
                    await ModelChangeAdmissionGuard.RequireConnectionMoveAsync(_db, entity.Id, ct);
                var preflight = await ValidatePlatformChangeAsync(entity, platform.Id, applyingTaskId, ct);
                if (preflight.Blocked is not null) return preflight.Blocked;
            }
            var operations = entity.CreationPending ? new List<string> { ExecutionOperationTypes.Create }
                : ModelChangeOperations.ForUpdate(intent, normalized.Status).ToList();
            if (!entity.CreationPending && intent.ChangedProperties.Contains("credentials"))
            {
                if (intent.ChangedProperties.All(property => property is "credentials" or "status"))
                    operations.Remove(ExecutionOperationTypes.UpdateAttributes);
                operations.Add(ExecutionOperationTypes.RotateCredentials);
            }
            var required = command is null ? await CatalogResourcePermissions.RequireAsync(_permissions, nameof(TechnicalConnection), operations, ct) : null;
            var requirements = command is null ? await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(TechnicalConnection), operation)).ToArray(), false, ct) : null;
            string? reason = null;
            if (requirements is not null)
            {
                try { reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode); }
                catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            }
            if (command is null && !entity.CreationPending && changedCredentials.Count == 0 && submissionKey is Guid key
                && LocalDescriptiveModelChange.Matches(nameof(TechnicalConnection), intent))
                return UseCaseResponse.Ok(await LocalDescriptiveModelChange.PrepareAsync(_db, _modelTasks!, _audit, entity,
                    normalized.Name, normalized.Description, intent, reason, key, ct, code: normalized.Code));
            var protectedCredentials = command?.ProtectedCredentials
                ?? (changedCredentials.Count == 0 ? null : _secrets.Protect(JsonSerializer.Serialize(changedCredentials)));
            var context = await ModelContextAsync(entity.Id, entity.PublicId, platform.Id, protectedCredentials, ct);
            if (command is not null) command.Require(entity.RowVersion, before, normalized, operations, context, TechnicalConnectionDefinition.From);
            else if (await TechnicalConfigurationModelCommand.RequiresGovernanceAsync(_db, nameof(TechnicalConnection), operations, ct))
            {
                var proposal = new TechnicalConnection { Id = entity.Id, PublicId = entity.PublicId, Type = normalized.Type,
                    Status = normalized.Status, ConfigurationJson = BuildUpdatedConfiguration(entity, normalized) };
                var changesAuthentication = await ValidateDirectoryChangeAsync(proposal,
                    intent.ChangedProperties.Contains("configuration") || intent.ChangedProperties.Contains("type") || changedCredentials.Count > 0,
                    changedCredentials, originalConfiguration, originalType, ct, validateOnly: true);
                return await TechnicalConfigurationModelCommand.PrepareAsync(_db, _modelTasks, _audit, entity, ModelOperationVariant,
                    entity.CreationPending ? null : TechnicalConnectionDefinition.From(before), TechnicalConnectionDefinition.From(normalized), entity.CreationPending ? null : intent, operations, context, await ToDtoAsync(entity, ct), ct, protectedCredentials, reason,
                    requiredPermissions: changesAuthentication ? [.. required ?? [], TechnicalConnectionPermissions.UpdateAuthenticationConnection] : required);
            }
            Account[] movedAccounts = [];
            var previousPlatformId = entity.TechnicalPlatform!.PublicId;
            if (platform.Id != entity.TechnicalPlatformId)
            {
                var movement = await ValidatePlatformChangeAsync(entity, platform.Id, applyingTaskId, ct);
                if (movement.Blocked is not null) return movement.Blocked;
                movedAccounts = movement.Accounts;
                foreach (var account in movedAccounts)
                {
                    account.TechnicalPlatformId = platform.Id;
                    account.IdentityRevision = Guid.NewGuid();
                }
            }
            if (intent.ChangedProperties.Contains("configuration") || intent.ChangedProperties.Contains("type"))
            {
                entity.ConfigurationJson = BuildUpdatedConfiguration(entity, normalized);
            }
            entity.Code = normalized.Code; entity.Name = normalized.Name; entity.Description = normalized.Description;
            entity.Status = normalized.Status; entity.Type = normalized.Type; entity.TechnicalPlatformId = platform.Id;
            entity.CreationPending = false;
            await ValidateDirectoryChangeAsync(entity,
                intent.ChangedProperties.Contains("configuration") || intent.ChangedProperties.Contains("type") || changedCredentials.Count > 0,
                changedCredentials, originalConfiguration, originalType, ct, authorizedModelApplication: command is not null);
            if (changedCredentials.Count > 0) await UpsertSecretsAsync(entity.Id, changedCredentials, ct);
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            _db.Entry(entity).Property(value => value.RowVersion).OriginalValue = request.RowVersion;
            await _db.SaveChangesAsync(ct);
            var auditBefore = TechnicalConnectionDefinition.From(before);
            var auditAfter = TechnicalConnectionDefinition.From(normalized);
            var auditContext = new { UpdateIntent = intent, BaseRowVersion = Convert.ToBase64String(request.RowVersion),
                PreviousTechnicalPlatformId = previousPlatformId, TechnicalPlatformId = platform.PublicId,
                ReclassifiedAccountIds = movedAccounts.Select(x => x.PublicId).ToArray() };
            if (command is null)
                await _audit.WriteCapturedChangeAsync("Update", nameof(TechnicalConnection), entity.PublicId,
                    auditBefore, auditAfter, auditContext, reason ?? string.Empty,
                    requirements!.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct, module: "Conectores", category: "Configuración", message: "Se actualizó la Conexión Técnica.");
            else
            {
                var reusedReason = command.OperationReason;
                await _audit.WriteOperationChangeAsync("Update", nameof(TechnicalConnection), entity.PublicId,
                    auditBefore, auditAfter, auditContext, reusedReason.Reason, reusedReason.Context, ct,
                    module: "Conectores", category: "Configuración", message: "Se actualizó la Conexión Técnica.");
            }
            if (command is not null) await command.CompleteAsync(_db, ct);
            await FormalCatalogNotice.CaptureAsync(_db, entity, operations, [], ct, applyingTaskId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                    await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct), ct),
                beforeValues: auditBefore, afterValues: auditAfter);
            return UseCaseResponse.Ok(await ToDtoAsync(entity, ct));
        }, token);
    }

    public Task<UseCaseResponse> ReplaceCredentialsAsync(Guid id, ReplaceTechnicalConnectionCredentialsRequest request, CancellationToken token = default)
        => UpdateCoreAsync(id, current =>
        {
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            var value = JsonSerializer.SerializeToNode(current, ConsoleUpdateExecution.Json)!;
            value["rowVersion"] = Convert.ToBase64String(request.RowVersion);
            value["credentials"] = JsonSerializer.SerializeToNode(request.Values, ConsoleUpdateExecution.Json);
            value["operationReason"] = JsonSerializer.SerializeToNode(request.OperationReason, ConsoleUpdateExecution.Json);
            return value.Deserialize<PutTechnicalConnectionRequest>(ConsoleUpdateExecution.Json)!;
        }, token);

    private static PutTechnicalConnectionRequest WithCredentials(PutTechnicalConnectionRequest request, Dictionary<string, string> credentials)
    {
        var value = JsonSerializer.SerializeToNode(request, ConsoleUpdateExecution.Json)!;
        value["credentials"] = JsonSerializer.SerializeToNode(credentials, ConsoleUpdateExecution.Json);
        return value.Deserialize<PutTechnicalConnectionRequest>(ConsoleUpdateExecution.Json)!;
    }

    private static string BuildUpdatedConfiguration(TechnicalConnection entity, PutTechnicalConnectionRequest request)
    {
        var configuration = ReadConfig(entity.ConfigurationJson);
        foreach (var key in configuration.Keys.Where(key => TechnicalConnectionUpdateConfiguration.IsEditable(entity.Type, key)
            || TechnicalConnectionUpdateConfiguration.IsEditable(request.Type, key)).ToArray()) configuration.Remove(key);
        if (request.Type != TechnicalConnectionTypes.ActiveDirectoryLdap)
            foreach (var key in new[] { "baseDn", "searchBaseDn", "searchBase", "userFilter" }) configuration.Remove(key);
        else configuration.Remove("server"); // El editor AD administra ldapServer; no conservar un destino alternativo obsoleto.
        foreach (var pair in request.Configuration.EnumerateObject()) configuration[pair.Name] = pair.Value.Clone();
        return JsonSerializer.Serialize(configuration);
    }

    private static PutTechnicalConnectionRequest ToPut(TechnicalConnection entity) => new()
    {
        RowVersion = entity.RowVersion, Code = entity.Code.Trim(), Name = entity.Name.Trim(), Type = entity.Type,
        TechnicalPlatformId = entity.TechnicalPlatform!.PublicId, Status = entity.Status, Description = entity.Description ?? "",
        Credentials = [], Configuration = TechnicalConnectionUpdateConfiguration.Project(entity.Type, entity.ConfigurationJson)
    };

}
