using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorConsoleApplicationService
{
    public Task<UseCaseResponse> UpdateAsync(Guid id, PutConnectorRequest request, CancellationToken token = default)
        => UpdateFromApiAsync(id, _ => request, token);

    public Task<UseCaseResponse> PatchAsync(Guid id, JsonElement payload, CancellationToken token = default)
    {
        return UpdateFromApiAsync(id, current =>
        {
            var transport = RecipientRetentionReviewTransport.Read(payload);
            var request = PartialUpdateContract<PutConnectorRequest>.Apply(current,
                PartialUpdateContract<PutConnectorRequest>.Read(transport.Payload, ConsoleUpdateExecution.Json), ConsoleUpdateExecution.Json);
            request.ReviewExistingRecipients = transport.Review;
            request.RecipientRetentionGeneralVersion = transport.GeneralVersion;
            return request;
        }, token);
    }

    private async Task<UseCaseResponse> UpdateFromApiAsync(Guid id, Func<PutConnectorRequest, PutConnectorRequest> read, CancellationToken ct)
    {
        var result = await UpdateCoreAsync(id, read, ct, submissionKey: LocalModelChangeCatalog.SubmissionKey(_modelTasks));
        if (result.Value is not AccessChangeTaskDto local) return result;
        if (local.ApplicationStatus == ModelChangeRequestStatuses.Accepted)
            local = await LocalDescriptiveModelChange.CompleteAsync(_db, _modelTasks!, _audit, local, ct);
        var effective = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection).Include(x => x.TechnicalOwnerPerson)
            .SingleAsync(x => x.PublicId == id, ct);
        return LocalDescriptiveModelChange.WithReceipt(await ToConnectorDtoAsync(effective, ct), local);
    }

    private Task<UseCaseResponse> UpdateCoreAsync(Guid id, Func<PutConnectorRequest, PutConnectorRequest> read, CancellationToken token,
        long? applyingTaskId = null, Guid? submissionKey = null)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async (CancellationToken ct) =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var entity = await _db.Connectors.IgnoreQueryFilters().Include(value => value.TechnicalConnection).Include(value => value.TechnicalOwnerPerson)
                .SingleOrDefaultAsync(value => value.PublicId == id && !value.IsDeleted, ct);
            if (entity is null) return UseCaseResponse.NotFound();
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(entity), ct);
            var command = await TechnicalConfigurationModelCommand.ReadAsync(_db, applyingTaskId, nameof(Connector), entity.Id, ModelOperationVariant, ct);
            if (command?.Applied == true) return UseCaseResponse.Ok(await ToConnectorDtoAsync(entity, ct));
            var noticeBefore = entity.CreationPending ? null : await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct);
            if (command?.IsCreation == true && (!entity.CreationPending || entity.Status != "Inactive"))
                throw new InvalidOperationException("El alta no conserva su reserva inactiva de Conector.");
            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(Connector), entity.Id, applyingTaskId, ct))
                return UseCaseResponse.Conflict("El Conector tiene un cambio pendiente o fallido. Resuelva esa tarea antes de modificar su definición.");

            if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(Connector), entity.Id, ct))
                return UseCaseResponse.Conflict("El Conector tiene una eliminación pendiente.");
            var before = ToPut(entity, legacyBaseDn: await LoadLegacyLdapBaseDnAsync(entity.TechnicalConnection, ct));
            var request = read(before);
            ConsoleUpdateExecution.Validate(request, entity.RowVersion);
            var retentionDefaults = await RecipientRetentionPolicyResolver.ReadDefaultsAsync(_db, ct);
            if (command is null && request.RecipientRetentionGeneralVersion is { } expectedRetentionVersion
                && expectedRetentionVersion != retentionDefaults.Version)
                return UseCaseResponse.Conflict("La regla general de vínculos cambió. Revise el comportamiento efectivo antes de guardar.");
            var beforeRetention = AccountRecipientRetentionPolicy.Resolve(before.Configuration.RecipientRetentionMode, retentionDefaults);
            var afterRetention = AccountRecipientRetentionPolicy.Resolve(request.Configuration.RecipientRetentionMode, retentionDefaults);
            if (command is null && before.Configuration.RecipientRetentionMode != request.Configuration.RecipientRetentionMode
                && (before.Configuration.RecipientRetentionMode == AccountRecipientRetentionPolicy.Inherit
                    || request.Configuration.RecipientRetentionMode == AccountRecipientRetentionPolicy.Inherit)
                && request.RecipientRetentionGeneralVersion is null)
                return UseCaseResponse.Conflict("Vuelva a consultar la regla general antes de cambiar la herencia del Conector.");
            var changesToRetire = beforeRetention.EffectiveMode == AccountRecipientRetentionPolicy.Keep && afterRetention.CanRetire;
            var retentionIntent = command?.RetentionReview
                ?? new RecipientRetentionReviewIntent(request.ReviewExistingRecipients && changesToRetire, entity.Id,
                    request.ReviewExistingRecipients && changesToRetire ? await _db.ApplicationConnectorAccountRecipients.AsNoTracking()
                        .Where(x => !x.IsDeleted && x.BusinessApplicationConnector.ConnectorId == entity.Id)
                        .Select(x => (long?)x.Id).MaxAsync(ct) ?? 0 : 0);
            var requestedProperties = request.RequestedProperties;
            var operationService = new ConnectorOperationConfigurationService(_db, _audit);
            var currentOperations = await _db.ConnectorOperationConfigurations.AsNoTracking()
                .Where(x => x.ConnectorId == entity.Id).OrderBy(x => x.OperationType).ToArrayAsync(ct);
            var nativeOperations = currentOperations.Select(x => new PutConnectorOperationRequest { OperationType = x.OperationType,
                ExecutionMode = x.ExecutionMode, CommandTemplate = x.CommandTemplate, TimeoutSeconds = x.TimeoutSeconds,
                MaxRetries = x.MaxRetries, IdempotencyMode = x.IdempotencyMode, Status = x.Status }).ToArray();
            before = WithNativeOperations(before, nativeOperations);
            request = WithNativeOperations(request, request.Configuration.NativeOperations ?? nativeOperations);
            ConsoleUpdateExecution.Validate(request, entity.RowVersion);
            var owner = request.TechnicalOwnerPersonId.HasValue
                ? await _db.Persons.SingleOrDefaultAsync(person => person.PublicId == request.TechnicalOwnerPersonId, ct) : null;
            if (request.TechnicalOwnerPersonId.HasValue && owner is null)
                return UseCaseResponse.BadRequest("La Persona responsable técnico no existe.");
            var connectionId = await ResolveTechnicalConnectionIdAsync(JsonSerializer.SerializeToElement(new { technicalConnectionId = request.TechnicalConnectionId }), ct);
            if (!connectionId.HasValue) return UseCaseResponse.BadRequest("La Conexión Técnica no existe o tiene una eliminación pendiente.");
            if (connectionId.Value != entity.TechnicalConnectionId && await HasConnectorDependenciesAsync(entity.Id, ct))
                return UseCaseResponse.Conflict("La Conexión Técnica del Conector no puede cambiarse porque el Conector ya tiene dependencias operativas o históricas.");
            var connection = await _db.TechnicalConnections.SingleAsync(value => value.Id == connectionId.Value, ct);
            operationService.ValidateModelOperations(connection.Type, request.Configuration.NativeOperations!);
            var configurationError = ConnectorAccountConfigurationValidator.Validate(connection.Type, request.Configuration);
            if (configurationError is not null) return UseCaseResponse.BadRequest(configurationError);
            if ((request.Configuration.AccountNamePolicyMode == "Global" || AccountPolicyChanged(before.Configuration, request.Configuration))
                && await ValidateAccountPolicyAsync(request.Configuration, ct) is { } policyError)
                return UseCaseResponse.BadRequest(policyError);
            foreach (var previous in before.Configuration.Mechanisms)
            {
                var proposed = request.Configuration.Mechanisms.SingleOrDefault(value => value.Id == previous.Id);
                if ((proposed is null || previous.Kind != proposed.Kind)
                    && (await _db.TechnicalPermissions.IgnoreQueryFilters().AnyAsync(value => value.ConnectorId == entity.Id && value.AccessMechanismId == previous.Id, ct)
                        || await _db.TechnicalRoles.IgnoreQueryFilters().AnyAsync(value => value.ConnectorId == entity.Id && value.AccessMechanismId == previous.Id, ct)))
                    return UseCaseResponse.Conflict("El mecanismo conserva referencias actuales o históricas. Puede editar sus parámetros o deshabilitarlo, pero no eliminarlo ni cambiar su tipo.");
            }
            var configurationDefinition = ConnectorConfigurationDefinition.From(request.Configuration);
            if (command is null && ConnectorAccessMechanisms.Equivalent(before.Configuration.Mechanisms, configurationDefinition.Mechanisms))
                configurationDefinition = configurationDefinition with { Mechanisms = before.Configuration.Mechanisms };
            var normalized = new PutConnectorRequest
            {
                RowVersion = request.RowVersion, Code = request.Code.Trim(), Name = request.Name.Trim(),
                TechnicalConnectionId = request.TechnicalConnectionId, Status = request.Status,
                Description = request.Description, ReadOnlyMode = request.ReadOnlyMode,
                SupportsRemediation = !request.ReadOnlyMode && request.SupportsRemediation,
                Configuration = configurationDefinition.ToRequest()
                , TechnicalOwnerPersonId = request.TechnicalOwnerPersonId
            };
            var intent = PartialUpdateContract<PutConnectorRequest>.Describe(ConnectorDefinition.From(before).ToRequest(entity.RowVersion), ConnectorDefinition.From(normalized).ToRequest(entity.RowVersion), ConsoleUpdateExecution.Json, requestedProperties);
            if (intent.ChangedProperties.Count == 0 && !entity.CreationPending) return UseCaseResponse.Ok(await ToConnectorDtoAsync(entity, ct));
            if (command is null) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(Connector), entity.Id, ct, intent);
            var physicalBefore = JsonSerializer.SerializeToNode(before.Configuration, ConsoleUpdateExecution.Json)!.AsObject();
            var physicalAfter = JsonSerializer.SerializeToNode(normalized.Configuration, ConsoleUpdateExecution.Json)!.AsObject();
            physicalBefore.Remove(AccountRecipientRetentionPolicy.ConfigurationKey);
            physicalAfter.Remove(AccountRecipientRetentionPolicy.ConfigurationKey);
            var physicalConfigurationChanged = intent.ChangedProperties.Contains("configuration") && !JsonNode.DeepEquals(physicalBefore, physicalAfter);
            if ((physicalConfigurationChanged || intent.ChangedProperties.Contains("technicalConnectionId")
                || intent.ChangedProperties.Contains("status") || intent.ChangedProperties.Contains("readOnlyMode") || intent.ChangedProperties.Contains("supportsRemediation"))
                && await ConnectorConfigurationMaintenance.HasRunningWorkAsync(_db, entity.TechnicalConnectionId, entity.Id, ct))
                return UseCaseResponse.Conflict(ConnectorConfigurationMaintenance.RunningWorkMessage);
            IReadOnlyList<string> operations = entity.CreationPending ? [ExecutionOperationTypes.Create] : ModelChangeOperations.ForUpdate(intent, normalized.Status);
            var changesNativeOperations = !JsonNode.DeepEquals(
                JsonSerializer.SerializeToNode(before.Configuration.NativeOperations, ConsoleUpdateExecution.Json),
                JsonSerializer.SerializeToNode(normalized.Configuration.NativeOperations, ConsoleUpdateExecution.Json));
            var permissionOperations = operations.AsEnumerable();
            if (changesNativeOperations)
            {
                var beforeProfile = (JsonObject)physicalBefore.DeepClone();
                var afterProfile = (JsonObject)physicalAfter.DeepClone();
                beforeProfile.Remove("nativeOperations");
                afterProfile.Remove("nativeOperations");
                if (!entity.CreationPending && intent.ChangedProperties.All(property => property is "configuration" or "status")
                    && beforeRetention.ConfiguredMode == afterRetention.ConfiguredMode
                    && !request.ReviewExistingRecipients && JsonNode.DeepEquals(beforeProfile, afterProfile))
                    permissionOperations = permissionOperations.Where(operation => operation != ExecutionOperationTypes.UpdateAttributes);
                permissionOperations = permissionOperations.Append("ConfigureOperations");
            }
            var required = command is null ? await CatalogResourcePermissions.RequireAsync(_permissions, nameof(Connector),
                permissionOperations, ct) : null;
            var requirements = command is null ? await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(Connector), operation)).ToArray(), false, ct) : null;
            var reusedReason = command?.OperationReason;
            string? reason = reusedReason?.Reason;
            if (requirements is not null)
            {
                try { reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode); }
                catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            }
            var templateDependency = command is null && submissionKey.HasValue && intent.ChangedProperties.Contains("code")
                && await TechnicalTemplateDependency.UsesAsync(_db, entity.Id, "connectorCode", ct);
            physicalBefore.Remove("mode");
            physicalAfter.Remove("mode");
            var localConfiguration = !request.ReviewExistingRecipients && JsonNode.DeepEquals(physicalBefore, physicalAfter);
            if (command is null && !entity.CreationPending && !retentionIntent.Requested && submissionKey is Guid key
                && (!intent.ChangedProperties.Contains("configuration") || localConfiguration)
                && LocalDescriptiveModelChange.Matches(nameof(Connector), intent) && !templateDependency)
                return UseCaseResponse.Ok(await LocalDescriptiveModelChange.PrepareConnectorProfileAsync(_db, _modelTasks!, _audit, entity,
                    normalized.Code, normalized.Name, normalized.Description, normalized.TechnicalOwnerPersonId,
                    localConfiguration && beforeRetention.ConfiguredMode != afterRetention.ConfiguredMode ? afterRetention : null,
                    localConfiguration && before.Configuration.Mode != normalized.Configuration.Mode ? normalized.Configuration.Mode : null,
                    normalized.ReadOnlyMode, normalized.SupportsRemediation, intent, reason, key, ct));
            var context = await ModelContextAsync(entity, normalized.TechnicalOwnerPersonId, connectionId.Value, ct);
            if (command is not null) command.Require(entity.RowVersion, before, normalized, operations, context, ConnectorDefinition.From);
            else if (templateDependency || await TechnicalConfigurationModelCommand.RequiresGovernanceAsync(_db, nameof(Connector), operations, ct))
                return await TechnicalConfigurationModelCommand.PrepareAsync(_db, _modelTasks, _audit, entity, ModelOperationVariant,
                    entity.CreationPending ? null : ConnectorDefinition.From(before), ConnectorDefinition.From(normalized), entity.CreationPending ? null : intent, operations, context, await ToConnectorDtoAsync(entity, ct), ct, reason: reason,
                    retentionReview: retentionIntent, requiredPermissions: required);
            if (before.TechnicalConnectionId != request.TechnicalConnectionId)
            {
                // La clave alternativa protege la conexión de las identidades. EF no permite
                // editar claves seguidas; el cambio sin dependientes se aplica dentro de esta
                // misma transacción serializable y conserva el control de versión.
                var changed = await _db.Connectors.Where(value => value.Id == entity.Id && value.RowVersion == request.RowVersion)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.TechnicalConnectionId, connectionId.Value)
                        .SetProperty(value => value.AccountSourceRevision, Guid.NewGuid()), ct);
                if (changed != 1) throw new ResourceVersionConflictException("El Conector cambió. Recargue sus datos.");
                _db.Entry(entity).State = EntityState.Detached;
                entity = await _db.Connectors.Include(value => value.TechnicalConnection).SingleAsync(value => value.PublicId == id, ct);
            }
            entity.Code = normalized.Code; entity.Name = normalized.Name; entity.Description = normalized.Description;
            entity.TechnicalOwnerPerson = owner;
            entity.TechnicalOwnerPersonId = owner?.Id;
            entity.Status = normalized.Status; entity.ReadOnlyMode = normalized.ReadOnlyMode; entity.SupportsRemediation = normalized.SupportsRemediation;
            entity.CreationPending = false;
            if (intent.ChangedProperties.Contains("configuration"))
            {
                // Los campos operativos internos, fuera del editor, no se reconstruyen con datos de lectura.
                var configuration = ReadConfig(entity.OperationalConfigurationJson);
                if (AccountPolicyChanged(before.Configuration, normalized.Configuration))
                    configuration["accountNamePolicyRevision"] = Guid.NewGuid().ToString("N");
                foreach (var pair in JsonSerializer.SerializeToElement(normalized.Configuration, ConsoleUpdateExecution.Json).EnumerateObject())
                    if (pair.Name is not ("nativeOperations" or "nativeOperationsReason")) configuration[pair.Name] = pair.Value.Clone();
                if (connection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap)
                {
                    configuration["baseDn"] = normalized.Configuration.BaseDn?.Trim() ?? before.Configuration.BaseDn ?? "";
                    configuration["userFilter"] = ConnectorLdapSearchConfiguration.UserFilter;
                }
                entity.OperationalConfigurationJson = JsonSerializer.Serialize(configuration);
            }
            if (changesNativeOperations)
                await operationService.SaveAsync(entity.PublicId,
                    new(normalized.Configuration.NativeOperations!.Select(x => x.ToModel()).ToArray(),
                        reason, intent, Convert.ToBase64String(request.RowVersion),
                        requirements?.EffectiveMode == OperationReasonMode.Required), ct,
                    reusedReason is null ? null : OperationAuditReason.Reused(reusedReason));
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            _db.Entry(entity).Property(value => value.RowVersion).OriginalValue = entity.RowVersion;
            await _db.SaveChangesAsync(ct);
            RecipientRetentionReviewReceipt? retentionReceipt = null;
            if (retentionIntent.Requested && retentionIntent.ConnectorId == entity.Id && afterRetention.CanRetire)
                retentionReceipt = await AccountRecipientRetentionReviewService.QueueAsync(_db, _retentionQueue, [entity.Id], ct,
                    retentionIntent.MaximumRecipientId, command?.RequestedBySysUserId);
            var auditBefore = ConnectorDefinition.From(before);
            var auditAfter = ConnectorDefinition.From(normalized);
            var auditContext = new { UpdateIntent = intent, BaseRowVersion = Convert.ToBase64String(request.RowVersion) };
            if (reusedReason is null)
                await _audit.WriteCapturedChangeAsync("Update", nameof(Connector), entity.PublicId,
                    auditBefore, auditAfter, auditContext, reason ?? string.Empty,
                    requirements!.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct, module: "Conectores", category: "Configuración", message: "Se actualizó el Conector.");
            else
                await _audit.WriteOperationChangeAsync("Update", nameof(Connector), entity.PublicId,
                    auditBefore, auditAfter, auditContext, reusedReason.Reason, reusedReason.Context, ct,
                    module: "Conectores", category: "Configuración", message: "Se actualizó el Conector.");
            if (command is not null) await command.CompleteAsync(_db, ct);
            await FormalCatalogNotice.CaptureAsync(_db, entity, operations, [], ct, applyingTaskId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                    await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct), ct),
                beforeValues: auditBefore, afterValues: auditAfter);
            var response = await ToConnectorDtoAsync(entity, ct);
            if (retentionReceipt is null) return UseCaseResponse.Ok(response);
            var responseNode = JsonSerializer.SerializeToNode(response, ConsoleUpdateExecution.Json)!.AsObject();
            responseNode["recipientRetentionReview"] = JsonSerializer.SerializeToNode(retentionReceipt, ConsoleUpdateExecution.Json);
            return UseCaseResponse.Ok(responseNode);
        }, token);

    private static PutConnectorRequest WithNativeOperations(PutConnectorRequest request, PutConnectorOperationRequest[] operations)
    {
        var value = JsonSerializer.SerializeToNode(request, ConsoleUpdateExecution.Json)!;
        value["configuration"]!["nativeOperations"] = JsonSerializer.SerializeToNode(operations.OrderBy(x => x.OperationType).ToArray(), ConsoleUpdateExecution.Json);
        return value.Deserialize<PutConnectorRequest>(ConsoleUpdateExecution.Json)!;
    }

    private static PutConnectorRequest ToPut(Connector entity, Guid? connectionPublicId = null, TechnicalConnection? connection = null, string? legacyBaseDn = null)
    {
        var configuration = ReadConfig(entity.OperationalConfigurationJson);
        connection ??= entity.TechnicalConnection;
        return new()
        {
            RowVersion = entity.RowVersion, Code = entity.Code.Trim(), Name = entity.Name.Trim(),
            TechnicalConnectionId = connectionPublicId ?? connection.PublicId, Status = entity.Status, Description = entity.Description ?? "",
            ReadOnlyMode = entity.ReadOnlyMode, SupportsRemediation = entity.SupportsRemediation,
            TechnicalOwnerPersonId = entity.TechnicalOwnerPerson?.PublicId,
            Configuration = new()
            {
                Mode = NormalizeMode(GetConfigString(configuration, "mode") ?? "Production"),
                ApplicationCode = GetConfigString(configuration, "applicationCode") ?? "",
                BaseDn = connection?.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
                    ? ConnectorLdapSearchConfiguration.ResolveBaseDn(entity, legacyBaseDn ?? FirstConfig(ReadConfig(connection.ConfigurationJson), "baseDn", "searchBaseDn", "searchBase")) : null,
                UserFilter = connection?.Type == TechnicalConnectionTypes.ActiveDirectoryLdap ? ConnectorLdapSearchConfiguration.UserFilter : null,
                AccessQuery = GetConfigString(configuration, "accessQuery") ?? "",
                ScopedAccessQuery = GetConfigString(configuration, "scopedAccessQuery") ?? "",
                Mechanisms = ConnectorAccessMechanisms.Read(entity),
                AccountSource = GetConfigString(configuration, "accountSource") ?? "Native",
                ExternalAccountIdType = GetConfigString(configuration, "externalAccountIdType") ?? "ExternalId",
                AccountNamePolicyMode = GetConfigString(configuration, "accountNamePolicyMode") ?? "Global",
                RecipientRetentionMode = AccountRecipientRetentionPolicy.ReadConnectorMode(entity.OperationalConfigurationJson),
                AccountNamePolicyExpression = GetConfigString(configuration, "accountNamePolicyExpression") ?? "",
                AccountNamePolicyCaseSensitive = bool.TryParse(GetConfigString(configuration, "accountNamePolicyCaseSensitive"), out var caseSensitive) && caseSensitive,
                AccountEnumerationQuery = GetConfigString(configuration, "accountEnumerationQuery") ?? "",
                LookupByExternalIdCommandTemplate = GetConfigString(configuration, "lookupByExternalIdCommandTemplate") ?? "",
                LookupByNameCommandTemplate = GetConfigString(configuration, "lookupByNameCommandTemplate") ?? "",
                AccountTableSchema = GetConfigString(configuration, "accountTableSchema") ?? "dbo",
                AccountTable = GetConfigString(configuration, "accountTable") ?? "",
                AccountIdColumn = GetConfigString(configuration, "accountIdColumn") ?? "Id",
                AccountNameColumn = GetConfigString(configuration, "accountNameColumn") ?? "UserName"
            }
        };
    }
}
