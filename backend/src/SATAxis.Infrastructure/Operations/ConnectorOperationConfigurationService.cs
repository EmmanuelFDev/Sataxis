using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorOperationConfigurationService : IConnectorOperationConfigurationService
{
    private static readonly IReadOnlyList<string> ConfigurationPermissions = [ConnectorPermissions.Read, ConnectorPermissions.ConfigureOperations];

    public async Task<UseCaseResponse> ReplaceAsync(Guid connectorPublicId, PutConnectorOperationsRequest request, CancellationToken cancellationToken = default)
    {
        var response = await ReplaceCoreAsync(connectorPublicId, request, null, cancellationToken);
        if (response.Value is not ModelChangeRequest proposal) return response;
        var tasks = (AccessChangeTaskApplicationService)_modelTasks!;
        if (proposal.Status == ModelChangeRequestStatuses.Accepted)
            proposal = await tasks.ApplyAtSaveAsync(proposal, ApplyLocalOperationsAsync, cancellationToken);
        var version = await _db.Connectors.AsNoTracking().Where(x => x.Id == proposal.EntityId)
            .Select(x => x.RowVersion).SingleAsync(cancellationToken);
        return UseCaseResponse.Ok(new { rowVersion = Convert.ToBase64String(version),
            operations = await GetAsync(connectorPublicId, cancellationToken),
            governedTask = await tasks.LocalDetailAsync(proposal, cancellationToken) });
    }

    private Task<UseCaseResponse> ReplaceCoreAsync(Guid connectorPublicId, PutConnectorOperationsRequest request, long? applyingTaskId, CancellationToken cancellationToken,
        ModelChangeRequest? local = null)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var connector = await _db.Connectors.SingleOrDefaultAsync(value => value.PublicId == connectorPublicId && !value.IsDeleted, ct);
            if (connector is null) return UseCaseResponse.NotFound();
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(connector), ct);
            if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(Connector), connector.Id, ct))
                return UseCaseResponse.Conflict("El Conector tiene una eliminación pendiente.");
            var command = await TechnicalConfigurationModelCommand.ReadAsync(_db, applyingTaskId, nameof(Connector), connector.Id, ModelOperationVariant, ct);
            if (command?.Applied == true) return UseCaseResponse.Ok(new { rowVersion = Convert.ToBase64String(connector.RowVersion), operations = await GetAsync(connectorPublicId, ct) });
            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(Connector), connector.Id, applyingTaskId, ct))
                return UseCaseResponse.Conflict("El Conector tiene un cambio pendiente o fallido.");
            ConsoleUpdateExecution.Validate(request, connector.RowVersion);
            var before = await GetAsync(connectorPublicId, ct);
            var normalized = request.Operations.Select(operation => operation.ToModel()).ToArray();
            // Validar el conjunto común antes de cambiar una fila.
            try
            {
                ValidateCompleteSet(normalized);
                foreach (var operation in normalized)
                {
                    NormalizeConnectorExecutionMode(operation.ExecutionMode);
                    NormalizeCommandTemplate(connector.TechnicalConnection.Type, operation.CommandTemplate);
                    ValidateRetryConfiguration(operation.MaxRetries, operation.IdempotencyMode);
                    NormalizeIdempotencyMode(operation.IdempotencyMode);
                }
            }
            catch (InvalidOperationException) { return UseCaseResponse.BadRequest("La configuración de operaciones no es válida para el Conector."); }
            var same = normalized.Length == 0 ? before.All(operation => operation.Source == "ConnectorType") : System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.JsonSerializer.SerializeToNode(before.Select(PutConnectorOperationRequest.From).OrderBy(value => value.OperationType), ConsoleUpdateExecution.Json),
                System.Text.Json.JsonSerializer.SerializeToNode(request.Operations.OrderBy(value => value.OperationType), ConsoleUpdateExecution.Json));
            if (command is null && local is null && !same)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(Connector), connector.Id, ct);
            if (!same && await ConnectorConfigurationMaintenance.HasRunningWorkAsync(_db, connector.TechnicalConnectionId, connector.Id, ct))
                return UseCaseResponse.Conflict(ConnectorConfigurationMaintenance.RunningWorkMessage);
            OperationReasonRequirements? requirements = null;
            var reason = request.Reason;
            if (command is null && local is null && !same)
            {
                requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(Connector), ExecutionOperationTypes.UpdateAttributes)], false, ct);
                try { reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode); }
                catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            }
            var intent = new SATAxis.Application.Common.UpdateIntent(["operations"], ["operations"]);
            var previous = new PutConnectorOperationsRequest { RowVersion = connector.RowVersion, Reason = reason,
                Operations = before.Select(PutConnectorOperationRequest.From).OrderBy(x => x.OperationType).ToArray() };
            var proposed = new PutConnectorOperationsRequest { RowVersion = request.RowVersion, Reason = reason,
                Operations = request.Operations.OrderBy(x => x.OperationType).ToArray() };
            var context = await ModelContextAsync(connector, ct);
            if (command is not null) command.Require(connector.RowVersion, previous, proposed, [ExecutionOperationTypes.UpdateAttributes], context, ConnectorOperationsDefinition.From, "reason");
            else if (local is not null)
            {
                var evidence = ModelDefinitionApplication.FromRequest(local);
                evidence.RequireVersion(connector.RowVersion);
                using var payload = JsonDocument.Parse(local.PayloadJson);
                evidence.RequireOperations(payload.RootElement, [ExecutionOperationTypes.UpdateAttributes]);
                GovernedModelUpdateIntent.RequireSameJson(context, payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
                GovernedModelUpdateIntent.RequireSameJson(OperationsJson(previous), evidence.BeforeJson);
                GovernedModelUpdateIntent.RequireSameJson(OperationsJson(proposed), evidence.AfterJson);
            }
            else if (!same && LocalModelChangeCatalog.SubmissionKey(_modelTasks) is Guid key)
            {
                var tasks = (AccessChangeTaskApplicationService)_modelTasks!;
                var proposal = await tasks.RegisterLocalAsync(connector, new(nameof(Connector), connector.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle, ExecutionOperationTypes.UpdateAttributes,
                    "Guardar operaciones del Conector", reason, OperationsJson(previous), OperationsJson(proposed), [],
                    OperationVariant: ModelOperationVariant, ModelDefinitionJson: context, UpdateIntent: intent,
                    BaseRowVersion: Convert.ToBase64String(connector.RowVersion), RequiredResourcePermissionKeys: ConfigurationPermissions), key, ct);
                return UseCaseResponse.Ok(proposal);
            }
            else if (!same && await TechnicalConfigurationModelCommand.RequiresGovernanceAsync(_db, nameof(Connector), [ExecutionOperationTypes.UpdateAttributes], ct))
                return await TechnicalConfigurationModelCommand.PrepareAsync(_db, _modelTasks, _audit, connector, ModelOperationVariant,
                    ConnectorOperationsDefinition.From(previous), ConnectorOperationsDefinition.From(proposed), intent, [ExecutionOperationTypes.UpdateAttributes], context,
                    new { rowVersion = Convert.ToBase64String(connector.RowVersion), operations = before }, ct, reason: reason,
                    requiredPermissions: ConfigurationPermissions);
            var operations = same ? before : await SaveAsync(connectorPublicId,
                new(normalized, reason, intent, Convert.ToBase64String(request.RowVersion),
                    requirements?.EffectiveMode == OperationReasonMode.Required), ct,
                local is not null ? OperationAuditReason.Reused(ModelDefinitionApplication.FromRequest(local).OperationReason)
                    : command is null ? null : OperationAuditReason.Reused(command.OperationReason));
            if (command is not null) await command.CompleteAsync(_db, ct);
            if (!same)
                await FormalCatalogNotice.CaptureAsync(_db, connector, [ExecutionOperationTypes.UpdateAttributes], [], ct, applyingTaskId,
                    contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null,
                        await CatalogResponsibilityNotice.ReadAsync(_db, connector, ct), ct),
                    factTitle: "Configuración de operaciones del " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Conector", connector.Name) + " actualizada",
                    beforeValues: ConnectorOperationsDefinition.From(previous), request: local,
                    afterValues: ConnectorOperationsDefinition.From(new PutConnectorOperationsRequest
                    {
                        RowVersion = connector.RowVersion,
                        Operations = operations.Select(PutConnectorOperationRequest.From).OrderBy(value => value.OperationType).ToArray()
                    }));
            return UseCaseResponse.Ok(new { rowVersion = Convert.ToBase64String(connector.RowVersion), operations });
        }, cancellationToken);

    internal void ValidateModelOperations(string connectionType, PutConnectorOperationRequest[] operations)
    {
        var requested = operations.Select(x => x.ToModel()).ToArray();
        ValidateCompleteSet(requested);
        foreach (var operation in requested)
        {
            NormalizeConnectorExecutionMode(operation.ExecutionMode);
            NormalizeCommandTemplate(connectionType, operation.CommandTemplate);
            ValidateRetryConfiguration(operation.MaxRetries, operation.IdempotencyMode);
            NormalizeIdempotencyMode(operation.IdempotencyMode);
        }
    }

    private static readonly string[] RequiredOperationTypes =
    {
        TechnicalPermissionOperationTypes.Query,
        TechnicalPermissionOperationTypes.Grant,
        TechnicalPermissionOperationTypes.Revoke,
        TechnicalPermissionOperationTypes.Verify,
        TechnicalPermissionOperationTypes.Rollback
    };

    private static readonly IReadOnlyDictionary<string, string[]> SupportedActionsByConnectorType =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [TechnicalConnectionTypes.ActiveDirectoryLdap] = ["AdGroupMembership"],
            [TechnicalConnectionTypes.SqlServer] = ["SqlEntitlementTable", "SqlDatabaseRole", "SqlObjectGrant", "SqlCustomCommand"],
            [TechnicalConnectionTypes.GenericOdbc] = ["SqlCustomCommand"],
            [TechnicalConnectionTypes.TestData] = ["AdGroupMembership", "SqlEntitlementTable", "SqlDatabaseRole", "SqlObjectGrant", "SqlCustomCommand"],
            [TechnicalConnectionTypes.PowerShell] = ["PlatformPermission"],
            [TechnicalConnectionTypes.CommandLine] = ["PlatformPermission"],
            [TechnicalConnectionTypes.SapRoles] = ["SapRoleProfile"],
            [TechnicalConnectionTypes.SapHana] = ["SapRoleProfile"],
            [TechnicalConnectionTypes.AS400Adapter] = ["IbmIObjectAuthority", "IbmIGroupMembership", "IbmIAuthorizationList"]
        };

    private readonly SataxisDbContext _db;
    private readonly IAccessChangeTaskApplicationService? _modelTasks;
    private readonly IAuditWriter _audit;

    public ConnectorOperationConfigurationService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService? modelTasks = null
    )
    {
        _db = db;
        _modelTasks = modelTasks;
        _audit = audit;
    }

    public async Task<IReadOnlyList<ConnectorOperationConfigurationModel>> GetAsync(
        Guid connectorPublicId,
        CancellationToken cancellationToken = default
    )
    {
        var connector = await FindConnectorAsync(connectorPublicId, cancellationToken);
        var rows = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                && x.ConnectorId == connector.Id)
            .OrderBy(x => x.OperationType)
            .ToListAsync(cancellationToken);
        return RequiredOperationTypes
            .Select(type => ToModel(
                connector,
                type,
                rows.FirstOrDefault(x => x.OperationType == type)))
            .ToArray();
    }

    public async Task<ConnectorTechnicalCapabilitiesModel> GetCapabilitiesAsync(
        Guid connectorPublicId,
        CancellationToken cancellationToken = default
    )
    {
        var connector = await FindConnectorAsync(connectorPublicId, cancellationToken);
        using var configuration = JsonDocument.Parse(connector.OperationalConfigurationJson);
        return new ConnectorTechnicalCapabilitiesModel(
            connector.TechnicalConnection.Type,
            ExecutorKind(connector.TechnicalConnection.Type),
            connector.TechnicalConnection.Type is TechnicalConnectionTypes.ActiveDirectoryLdap or TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc or TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine or TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana,
            SupportsCommandTemplate(connector.TechnicalConnection.Type),
            SupportedActions(connector.TechnicalConnection.Type),
            RequiredOperationTypes,
            [ConnectorOperationTargetKinds.TechnicalPermission, ConnectorOperationTargetKinds.TechnicalRole])
        {
            Mechanisms = ConnectorAccessMechanisms.Read(connector),
            OperationDefaults = await GetAsync(connectorPublicId, cancellationToken),
            AccountSource = configuration.RootElement.TryGetProperty("accountSource", out var source)
                ? source.GetString() ?? "Native" : "Native"
        };
    }

    internal async Task<IReadOnlyList<ConnectorOperationConfigurationModel>> SaveAsync(
        Guid connectorPublicId,
        SaveConnectorOperationConfigurationsRequest request,
        CancellationToken cancellationToken = default,
        OperationAuditReason? auditReason = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Operations);
        var requested = request.Operations.ToArray();
        ValidateCompleteSet(requested);
        var connector = await FindConnectorAsync(connectorPublicId, cancellationToken);
        var before = await GetAsync(connectorPublicId, cancellationToken);

        foreach (var operation in requested)
        {
            NormalizeConnectorExecutionMode(operation.ExecutionMode);
            NormalizeCommandTemplate(connector.TechnicalConnection.Type, operation.CommandTemplate);
            NormalizeIdempotencyMode(operation.IdempotencyMode);
            ValidateRetryConfiguration(operation.MaxRetries, operation.IdempotencyMode);
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            if (await ConnectorConfigurationMaintenance.HasRunningWorkAsync(_db, connector.TechnicalConnectionId, connector.Id, ct))
                throw new InvalidOperationException(ConnectorConfigurationMaintenance.RunningWorkMessage);
            var existing = await _db.ConnectorOperationConfigurations.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ConnectorId == connector.Id)
                .OrderBy(x => x.Id)
                .ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            if (requested.Length == 0)
            {
                // Retirar la personalización conserva su historia y vuelve al contrato nativo.
                foreach (var row in existing)
                {
                    row.IsDeleted = true;
                    row.DeletedAt = now;
                    row.Status = "Inactive";
                    row.UpdatedAt = now;
                }
            }
            foreach (var item in requested)
            {
                var operationType = NormalizeOperationType(item.OperationType);
                var candidates = existing.Where(x => x.OperationType == operationType).OrderBy(x => x.Id).ToList();
                var row = candidates.FirstOrDefault() ?? new ConnectorOperationConfiguration();
                if (row.Id == 0)
                {
                    _db.ConnectorOperationConfigurations.Add(row);
                }
                row.ConnectorId = connector.Id;
                row.OperationType = operationType;
                row.ExecutionMode = NormalizeConnectorExecutionMode(item.ExecutionMode);
                row.CommandTemplate = NormalizeCommandTemplate(connector.TechnicalConnection.Type, item.CommandTemplate);
                row.TimeoutSeconds = Math.Clamp(item.TimeoutSeconds, 5, 3600);
                row.MaxRetries = Math.Clamp(item.MaxRetries, 0, 10);
                row.IdempotencyMode = NormalizeIdempotencyMode(item.IdempotencyMode);
                ValidateRetryConfiguration(row.MaxRetries, row.IdempotencyMode);
                row.Status = string.IsNullOrWhiteSpace(item.Status) ? "Active" : item.Status.Trim();
                row.UpdatedAt = now;
                foreach (var duplicate in candidates.Skip(1))
                {
                    duplicate.IsDeleted = true;
                    duplicate.DeletedAt = now;
                    duplicate.Status = "Inactive";
                }
            }
            connector.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            var reason = auditReason ?? OperationAuditReason.Captured(request.Reason, request.ReasonRequired);
            var values = new { Operations = requested.Select(PutConnectorOperationRequest.From), request.UpdateIntent, request.BaseRowVersion };
            var message = $"Se actualizaron las operaciones predeterminadas del Conector {connector.Name}.";
            if (reason.Context is { } context)
                await _audit.WriteOperationReasonAsync("UpdateConnectorOperationConfiguration", nameof(Connector), connector.PublicId,
                    before, values, reason.Reason, context, ct, module: "Conectores", category: "Operaciones", message: message);
            else
                await _audit.WriteCapturedOperationReasonAsync(
                "UpdateConnectorOperationConfiguration",
                nameof(Connector),
                connector.PublicId,
                before,
                values,
                justification: reason.Reason,
                required: reason.Required,
                cancellationToken: ct,
                module: "Conectores",
                category: "Operaciones",
                message: message);
        }, cancellationToken);

        return await GetAsync(connectorPublicId, cancellationToken);
    }

    internal static ConnectorOperationConfigurationModel Resolve(
        Connector connector,
        ConnectorOperationConfiguration? connectorOperation,
        TechnicalPermissionOperation operation,
        Guid? mechanismId = null
    )
    {
        var connectorModel = ToModel(
            connector,
            operation.OperationType,
            connectorOperation);
        connectorModel = ApplyMechanism(connector, mechanismId, connectorModel);
        if (IsMechanismDisabled(connector, mechanismId)) return connectorModel;
        var inherits = operation.ExecutionMode.Equals(TechnicalPermissionExecutionModes.InheritConnector, StringComparison.OrdinalIgnoreCase);
        // Cambiar sólo el modo no elimina el comando configurado para ese mecanismo.
        var inheritsCommand = inherits || string.IsNullOrWhiteSpace(operation.CommandTemplate);
        var supportsCommand = SupportsCommandTemplate(connector.TechnicalConnection.Type);
        return ApplyExecutionPolicy(connector, mechanismId, connectorModel with
        {
            InternalId = operation.Id,
            ExecutionMode = inherits ? connectorModel.ExecutionMode : operation.ExecutionMode,
            CommandTemplate = supportsCommand
                ? inheritsCommand ? connectorModel.CommandTemplate : operation.CommandTemplate
                : null,
            TimeoutSeconds = inherits ? connectorModel.TimeoutSeconds : operation.TimeoutSeconds ?? connectorModel.TimeoutSeconds,
            MaxRetries = inherits ? connectorModel.MaxRetries : operation.MaxRetries ?? (string.IsNullOrWhiteSpace(operation.CommandTemplate) ? connectorModel.MaxRetries : 0),
            IdempotencyMode = inherits ? connectorModel.IdempotencyMode : operation.IdempotencyMode ?? (string.IsNullOrWhiteSpace(operation.CommandTemplate) ? connectorModel.IdempotencyMode : "None"),
            Status = operation.Status,
            Source = inherits ? connectorModel.Source : "Override"
        });
    }

    internal static ConnectorOperationConfigurationModel Resolve(
        Connector connector,
        ConnectorOperationConfiguration? connectorOperation,
        TechnicalRoleOperation operation,
        Guid? mechanismId = null
    )
    {
        var connectorModel = ToModel(
            connector,
            operation.OperationType,
            connectorOperation);
        connectorModel = ApplyMechanism(connector, mechanismId, connectorModel);
        var source = TechnicalRoleOperationConfigurationSources.Normalize(operation.ConfigurationSource);
        if (source == TechnicalRoleOperationConfigurationSources.Disabled)
        {
            return connectorModel with
            {
                InternalId = operation.Id,
                ExecutionMode = TechnicalPermissionExecutionModes.Unavailable,
                CommandTemplate = null,
                MaxRetries = 0,
                Status = operation.Status,
                Source = TechnicalRoleOperationConfigurationSources.Disabled
            };
        }

        if (IsMechanismDisabled(connector, mechanismId)) return connectorModel;
        var inherits = source == TechnicalRoleOperationConfigurationSources.Inherited;
        return ApplyExecutionPolicy(connector, mechanismId, connectorModel with
        {
            InternalId = operation.Id,
            ExecutionMode = inherits
                ? connectorModel.ExecutionMode
                : operation.ExecutionMode ?? TechnicalPermissionExecutionModes.Unavailable,
            CommandTemplate = SupportsCommandTemplate(connector.TechnicalConnection.Type)
                ? inherits ? connectorModel.CommandTemplate : operation.CommandTemplate
                : null,
            TimeoutSeconds = inherits ? connectorModel.TimeoutSeconds : operation.TimeoutSeconds ?? connectorModel.TimeoutSeconds,
            MaxRetries = inherits ? connectorModel.MaxRetries : operation.MaxRetries ?? (string.IsNullOrWhiteSpace(operation.CommandTemplate) ? connectorModel.MaxRetries : 0),
            IdempotencyMode = inherits ? connectorModel.IdempotencyMode : operation.IdempotencyMode ?? (string.IsNullOrWhiteSpace(operation.CommandTemplate) ? connectorModel.IdempotencyMode : "None"),
            Status = operation.Status,
            Source = inherits ? connectorModel.Source : "Override"
        });
    }

    private static bool IsMechanismDisabled(Connector connector, Guid? mechanismId) =>
        ConnectorAccessMechanisms.Resolve(connector, mechanismId, null, requireEnabled: false)?.Enabled == false;

    private static ConnectorOperationConfigurationModel ApplyExecutionPolicy(Connector connector, Guid? mechanismId, ConnectorOperationConfigurationModel model)
    {
        if (connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc)
            return model with { MaxRetries = 0, IdempotencyMode = "None" };
        if (connector.TechnicalConnection.Type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana)
            return model with { ExecutionMode = model.OperationType == "Rollback" ? "Unavailable" : model.ExecutionMode,
                MaxRetries = 0, IdempotencyMode = "None", CommandTemplate = null };
        if (model.ExecutionMode == "Unavailable" || connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap && model.OperationType == "Rollback")
            return model with { ExecutionMode = "Unavailable", MaxRetries = 0 };
        return connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
            ? model with { IdempotencyMode = "Executor" }
            : model with { MaxRetries = model.IdempotencyMode == "Executor" ? model.MaxRetries : 0 };
    }

    private static ConnectorOperationConfigurationModel ApplyMechanism(Connector connector, Guid? mechanismId,
        ConnectorOperationConfigurationModel inherited)
    {
        var mechanism = ConnectorAccessMechanisms.Resolve(connector, mechanismId, null, requireEnabled: false);
        if (mechanism is null) return inherited;
        // Las configuraciones tienen valores estándar propios, sin una segunda capa editable oculta.
        inherited = ToModel(connector, inherited.OperationType, null);
        if (!mechanism.Enabled)
            return inherited with { ExecutionMode = "Unavailable", CommandTemplate = null, MaxRetries = 0, Source = "Mechanism" };
        var configured = mechanism.Operations.SingleOrDefault(value => value.OperationType == inherited.OperationType);
        // Cada instancia define sus comandos. No toma SQL de otra tabla o mecanismo.
        if (configured is null) return inherited with
        {
            CommandTemplate = null, Source = "Mechanism",
            MaxRetries = mechanism.Kind is "SqlCustomCommand" or "PlatformPermission" || mechanism.Kind == "SqlEntitlementTable" && inherited.OperationType == "Rollback" ? 0 : inherited.MaxRetries,
            ExecutionMode = mechanism.Kind is "SqlCustomCommand" or "PlatformPermission"
                || (mechanism.Kind == "SqlEntitlementTable" && inherited.OperationType == "Rollback") ? "Unavailable" : inherited.ExecutionMode
        };
        return inherited with
        {
            ExecutionMode = configured.ExecutionMode, CommandTemplate = configured.CommandTemplate,
            TimeoutSeconds = configured.TimeoutSeconds, MaxRetries = configured.ExecutionMode == "Unavailable" || configured.IdempotencyMode != "Executor" ? 0 : configured.MaxRetries,
            IdempotencyMode = configured.IdempotencyMode, Source = "Mechanism"
        };
    }

    internal static bool SupportsCommandTemplate(
        string connectorType
    )
    {
        return connectorType is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc or TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine;
    }

    internal static string ExecutorKind(
        string connectorType
    )
    {
        return connectorType switch
        {
            TechnicalConnectionTypes.ActiveDirectoryLdap => "ActiveDirectoryLdap",
            TechnicalConnectionTypes.SqlServer => "SqlServer",
            TechnicalConnectionTypes.GenericOdbc => "Odbc",
            TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana => "SapRoles",
            TechnicalConnectionTypes.PowerShell => "PowerShell",
            TechnicalConnectionTypes.CommandLine => "CommandLine",
            _ => "Unavailable"
        };
    }

    internal static IReadOnlyList<string> SupportedActions(
        string connectorType
    )
    {
        return SupportedActionsByConnectorType.TryGetValue(connectorType, out var actions)
            ? actions
            : ["PlatformPermission"];
    }

    internal static string NormalizePermissionAction(
        string connectorType,
        string? value
    )
    {
        var actions = SupportedActions(connectorType);
        if (string.IsNullOrWhiteSpace(value) && actions.Count == 1)
        {
            return actions[0];
        }
        return actions.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException($"La acción '{value}' no es compatible con el tipo de Conector '{connectorType}'.");
    }

    private static ConnectorOperationConfigurationModel ToModel(
        Connector connector,
        string operationType,
        ConnectorOperationConfiguration? row
    )
    {
        var model = new ConnectorOperationConfigurationModel(
            row?.Id,
            operationType,
            connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap && operationType == "Rollback" ? "Unavailable" : row?.ExecutionMode ?? DefaultExecutionMode(connector.TechnicalConnection.Type),
            SupportsCommandTemplate(connector.TechnicalConnection.Type) ? row?.CommandTemplate : null,
            row?.TimeoutSeconds ?? 60,
            connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap && operationType == "Rollback" ? 0 : row?.MaxRetries ?? DefaultMaxRetries(connector.TechnicalConnection.Type),
            row?.IdempotencyMode ?? DefaultIdempotencyMode(connector.TechnicalConnection.Type),
            row?.Status ?? "Active",
            SupportsCommandTemplate(connector.TechnicalConnection.Type),
            ExecutorKind(connector.TechnicalConnection.Type),
            row is null ? "ConnectorType" : "Connector");
        return connector.TechnicalConnection.Type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana
            ? ApplyExecutionPolicy(connector, null, model) : model;
    }

    private async Task<Connector> FindConnectorAsync(
        Guid publicId,
        CancellationToken cancellationToken
    )
    {
        return await _db.Connectors.IgnoreQueryFilters().FirstOrDefaultAsync(x => !x.IsDeleted && x.PublicId == publicId, cancellationToken)
           ?? throw new InvalidOperationException("No se encontró el Conector seleccionado.");
    }

    private static void ValidateCompleteSet(
        IReadOnlyList<ConnectorOperationConfigurationModel> operations
    )
    {
        if (operations.Count == 0) return;
        var types = operations.Select(x => NormalizeOperationType(x.OperationType)).ToArray();
        if (types.GroupBy(x => x).Any(x => x.Count() > 1))
        {
            throw new InvalidOperationException("Las operaciones del Conector no pueden estar duplicadas.");
        }
        var missing = RequiredOperationTypes.Except(types, StringComparer.OrdinalIgnoreCase).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"Faltan operaciones obligatorias del Conector: {string.Join(", ", missing)}.");
        }
    }

    private static string NormalizeOperationType(
        string? value
    )
    {
        return RequiredOperationTypes.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
           ?? throw new InvalidOperationException($"Tipo de operación del Conector no válido: {value}.");
    }

    private static string NormalizeConnectorExecutionMode(
        string? value
    )
    {
        var modes = new[] { TechnicalPermissionExecutionModes.Automatic, TechnicalPermissionExecutionModes.Unavailable };
        return modes.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException("El modo de una operación del Conector debe ser Automático o No disponible.");
    }

    internal static string NormalizeIdempotencyMode(
        string? value
    )
    {
        var requested = string.IsNullOrWhiteSpace(value)
            ? TechnicalPermissionIdempotencyModes.None
            : value.Trim();
        var modes = new[]
        {
            TechnicalPermissionIdempotencyModes.None,
            TechnicalPermissionIdempotencyModes.Executor
        };
        return modes.FirstOrDefault(x => x.Equals(requested, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException("El modo de idempotencia debe ser None o Executor.");
    }

    internal static void ValidateRetryConfiguration(
        int maxRetries,
        string? idempotencyMode
    )
    {
        if (maxRetries > 0
            && !TechnicalPermissionIdempotencyModes.Executor.Equals(idempotencyMode, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Los reintentos sólo pueden habilitarse cuando la idempotencia está garantizada por el ejecutor.");
        }
    }

    internal static string? NormalizeCommandTemplate(
        string connectorType,
        string? value
    )
    {
        if (!SupportsCommandTemplate(connectorType) && !string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("El tipo de Conector seleccionado utiliza un ejecutor nativo y no admite plantillas de comandos.");
        }
        var clean = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (clean is null)
        {
            return null;
        }
        if (connectorType is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine
            && clean.Contains("{{", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("PowerShell y CommandLine reciben la entrada estructurada mediante SATAXIS_OPERATION_INPUT y no admiten interpolación {{...}}.");
        }
        if (connectorType == TechnicalConnectionTypes.CommandLine)
        {
            ValidateCommandLineDefinition(clean);
        }
        return clean;
    }

    private static void ValidateCommandLineDefinition(
        string value
    )
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("La definición CommandLine debe ser un objeto JSON.");
            }
            var allowed = new HashSet<string>(["executable", "arguments", "workingDirectory", "successExitCodes"], StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!allowed.Contains(property.Name))
                {
                    throw new InvalidOperationException($"La propiedad CommandLine '{property.Name}' no está permitida.");
                }
            }
            if (!document.RootElement.TryGetProperty("executable", out var executable)
                || executable.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(executable.GetString()))
            {
                throw new InvalidOperationException("La definición CommandLine requiere executable.");
            }
            if (document.RootElement.TryGetProperty("arguments", out var arguments)
                && (arguments.ValueKind != JsonValueKind.Array || arguments.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String)))
            {
                throw new InvalidOperationException("arguments debe ser un arreglo de textos separados.");
            }
            if (document.RootElement.TryGetProperty("successExitCodes", out var codes)
                && (codes.ValueKind != JsonValueKind.Array || codes.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.Number || !x.TryGetInt32(out _))))
            {
                throw new InvalidOperationException("successExitCodes debe ser un arreglo de números enteros.");
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("La definición CommandLine no es JSON válido: " + ex.Message, ex);
        }
    }

    private static string DefaultExecutionMode(
        string connectorType
    )
    {
        return connectorType is TechnicalConnectionTypes.ActiveDirectoryLdap or TechnicalConnectionTypes.SqlServer
            or TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana
            ? TechnicalPermissionExecutionModes.Automatic
            : TechnicalPermissionExecutionModes.Unavailable;
    }

    private static int DefaultMaxRetries(
        string connectorType
    )
    {
        return connectorType is TechnicalConnectionTypes.ActiveDirectoryLdap or TechnicalConnectionTypes.SqlServer ? 1 : 0;
    }

    private static string DefaultIdempotencyMode(
        string connectorType
    )
    {
        return connectorType is TechnicalConnectionTypes.ActiveDirectoryLdap or TechnicalConnectionTypes.SqlServer
            ? TechnicalPermissionIdempotencyModes.Executor
            : TechnicalPermissionIdempotencyModes.None;
    }

    private static string Required(
        string? value,
        string label,
        int maximum
    )
    {
        var clean = value?.Trim() ?? string.Empty;
        if (clean.Length == 0)
        {
            throw new InvalidOperationException($"{label} es obligatoria.");
        }
        if (clean.Length > maximum)
        {
            throw new InvalidOperationException($"{label} no puede superar {maximum} caracteres.");
        }
        return clean;
    }
}
