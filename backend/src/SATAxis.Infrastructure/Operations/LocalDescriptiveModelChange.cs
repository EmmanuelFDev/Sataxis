using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Aplica los campos descriptivos admitidos de cada catálogo.</summary>
internal static class LocalDescriptiveModelChange
{
    internal const string Variant = "DescriptiveCatalogEdit";
    private sealed record ConnectorRetentionDefinition(string RecipientRetentionMode, string? EffectiveMode, string GeneralVersion)
    {
        internal static ConnectorRetentionDefinition From(RecipientRetentionPolicyState policy) =>
            new(policy.ConfiguredMode, policy.EffectiveMode, policy.GeneralVersion);
    }

    private sealed record Definition(string? Name, string? Description, string? Notes = null,
        Guid? ResponsiblePersonId = null, Guid? OwnerPersonId = null, Guid? TechnicalOwnerPersonId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Criticality = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConnectorRetentionDefinition? Configuration = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mode = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ReadOnlyMode = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SupportsRemediation = null);

    internal static bool Matches(string entityType, UpdateIntent? intent)
        => intent is { ChangedProperties.Count: > 0 } && entityType switch
        {
            nameof(Account) => intent.ChangedProperties.SequenceEqual(["notes"]),
            nameof(Position) => intent.ChangedProperties.All(property => property is "code" or "name" or "description" or "criticality" or "responsiblePersonId"),
            nameof(LaborRole) => intent.ChangedProperties.All(property => property is "code" or "name" or "description" or "criticality"),
            nameof(AgileChapter) or nameof(AgileGuild) => intent.ChangedProperties.All(property => property is "code" or "name" or "description" or "ownerPersonId"),
            nameof(Connector) => intent.ChangedProperties.All(property => property is "code" or "name" or "description"
                or "technicalOwnerPersonId" or "configuration" or "readOnlyMode" or "supportsRemediation"),
            nameof(TechnicalConnection) => intent.ChangedProperties.All(property => property is "code" or "name" or "description"),
            nameof(TechnicalRole) or nameof(TechnicalPermission) => intent.ChangedProperties.All(property => property is "name" or "description" or "criticality"),
            nameof(AgileRole) => intent.ChangedProperties.All(property => property is "name" or "description"),
            _ => false
        };

    internal static Task<AccessChangeTaskDto> PrepareAsync<TEntity>(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, TEntity entity, string name, string? description, UpdateIntent intent, string? reason,
        Guid submissionKey, CancellationToken ct, string? code = null, string? criticality = null) where TEntity : PublicEntity
        => PrepareAsync(db, tasks, audit, entity, new Definition(name, description, Code: code, Criticality: criticality), intent, reason, submissionKey, ct);

    internal static Task<AccessChangeTaskDto> PrepareNotesAsync<TEntity>(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, TEntity entity, string notes, UpdateIntent intent, string? reason,
        Guid submissionKey, CancellationToken ct) where TEntity : PublicEntity
        => PrepareAsync(db, tasks, audit, entity, new Definition(null, null, notes), intent, reason, submissionKey, ct);

    internal static Task<AccessChangeTaskDto> PreparePositionAsync(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, Position entity, string code, string name, string? description, string criticality, Guid? responsible, UpdateIntent intent,
        string? reason, Guid submissionKey, CancellationToken ct, IReadOnlyList<string>? requiredPermissions)
        => PrepareAsync(db, tasks, audit, entity, new Definition(name, description, ResponsiblePersonId: responsible,
            Code: code, Criticality: criticality), intent, reason, submissionKey, ct, requiredPermissions);

    internal static Task<AccessChangeTaskDto> PrepareLaborRoleAsync(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, LaborRole entity, string code, string name, string? description, string criticality,
        UpdateIntent intent, string? reason, Guid submissionKey, CancellationToken ct, IReadOnlyList<string>? requiredPermissions = null)
        => PrepareAsync(db, tasks, audit, entity, new Definition(name, description, Code: code, Criticality: criticality),
            intent, reason, submissionKey, ct, requiredPermissions);

    internal static Task<AccessChangeTaskDto> PrepareAgileProfileAsync<TEntity>(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, TEntity entity, string code, string name, string description, Guid? owner, UpdateIntent intent, string? reason,
        Guid submissionKey, CancellationToken ct) where TEntity : PublicEntity
        => PrepareAsync(db, tasks, audit, entity, new Definition(name, description, OwnerPersonId: owner, Code: code),
            intent, reason, submissionKey, ct);

    internal static Task<AccessChangeTaskDto> PrepareConnectorProfileAsync(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, Connector entity, string code, string name, string description, Guid? owner,
        RecipientRetentionPolicyState? retention, string? mode, bool readOnly, bool supportsRemediation, UpdateIntent intent, string? reason,
        Guid submissionKey, CancellationToken ct)
        => PrepareAsync(db, tasks, audit, entity, new Definition(name, description, TechnicalOwnerPersonId: owner, Code: code,
            Configuration: retention is null ? null : ConnectorRetentionDefinition.From(retention), Mode: mode,
            ReadOnlyMode: intent.ChangedProperties.Contains("readOnlyMode") ? readOnly : null,
            SupportsRemediation: intent.ChangedProperties.Contains("supportsRemediation") ? supportsRemediation : null),
            intent, reason, submissionKey, ct);

    private static async Task<AccessChangeTaskDto> PrepareAsync<TEntity>(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, TEntity entity, Definition proposed, UpdateIntent intent, string? reason,
        Guid submissionKey, CancellationToken ct, IReadOnlyList<string>? requiredPermissions = null) where TEntity : PublicEntity
    {
        var type = typeof(TEntity).Name;
        if (!Matches(type, intent)) throw new InvalidOperationException("La edición incluye campos que no admiten aplicación directa.");
        if (intent.ChangedProperties.Contains("configuration") && proposed.Configuration is null && proposed.Mode is null)
            throw new InvalidOperationException("La edición local del Conector requiere conservar la configuración aprobable.");
        var before = await ReadAsync(db, entity, intent, ct, proposed);
        var after = new Definition(intent.ChangedProperties.Contains("name") ? proposed.Name : before.Name,
            intent.ChangedProperties.Contains("description") ? proposed.Description : before.Description,
            intent.ChangedProperties.Contains("notes") ? proposed.Notes : before.Notes,
            intent.ChangedProperties.Contains("responsiblePersonId") ? proposed.ResponsiblePersonId : before.ResponsiblePersonId,
            intent.ChangedProperties.Contains("ownerPersonId") ? proposed.OwnerPersonId : before.OwnerPersonId,
            intent.ChangedProperties.Contains("technicalOwnerPersonId") ? proposed.TechnicalOwnerPersonId : before.TechnicalOwnerPersonId,
            intent.ChangedProperties.Contains("code") ? proposed.Code : before.Code,
            intent.ChangedProperties.Contains("criticality") ? proposed.Criticality : before.Criticality,
            proposed.Configuration, proposed.Mode, proposed.ReadOnlyMode, proposed.SupportsRemediation);
        var service = (AccessChangeTaskApplicationService)tasks;
        var proposal = await service.RegisterLocalAsync(entity, new(type, entity.Id, ExecutionQueueTypes.OperationalCatalogLifecycle,
            ExecutionOperationTypes.UpdateAttributes, $"Actualizar datos de {before.Name}", reason,
            Serialize(before), Serialize(after), [], OperationVariant: Variant, UpdateIntent: intent,
            BaseRowVersion: Convert.ToBase64String(entity.RowVersion), RequiredResourcePermissionKeys: requiredPermissions), submissionKey, ct);
        var receipt = await service.LocalDetailAsync(proposal, ct);
        await audit.WriteCapturedChangeAsync("RequestModelChange", type, entity.PublicId, before, after,
            context: new { TaskId = receipt.Id }, justification: OperationReasonContextStorage.ReadReason(proposal.PayloadJson) ?? "",
            required: OperationReasonContextStorage.ReadReused(proposal.PayloadJson, proposal.PublicId)?.Required == true,
            cancellationToken: ct);
        return receipt;
    }

    internal static Task<AccessChangeTaskDto> CompleteAsync(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, AccessChangeTaskDto receipt, CancellationToken ct) =>
        GovernedCatalogCommand.ApplyAcceptedAsync(db, tasks, receipt, (request, token) => ApplyAsync(db, audit, request, token), ct);

    internal static UseCaseResponse WithReceipt(object model, AccessChangeTaskDto task)
    {
        var dto = JsonSerializer.SerializeToNode(model, GovernedCatalogCommand.Json)?.AsObject()
            ?? throw new InvalidOperationException("No se pudo proyectar la definición vigente.");
        dto["governedTask"] = JsonSerializer.SerializeToNode(task, GovernedCatalogCommand.Json);
        return UseCaseResponse.Ok(dto);
    }

    internal static async Task<string> ApplyAsync(SataxisDbContext db, IAuditWriter audit, ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var intent = payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>();
        if (request.OperationType != ExecutionOperationTypes.UpdateAttributes || !Matches(request.EntityType, intent)
            || payload.RootElement.GetProperty("operationVariant").GetString() != Variant)
            throw new InvalidOperationException("La solicitud no corresponde a una edición descriptiva.");
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
        var entity = await FindAsync(db, request, ct);
        var change = ModelDefinitionApplication.FromRequest(request);
        var delta = ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(entity.RowVersion);
        else if (!ModelFieldDelta.MatchesProfileContext(db, entity, payload.RootElement.GetProperty("profileContext").GetString()))
            throw new ResourceVersionConflictException("Cambió el contexto de la ficha aprobada.");
        var after = JsonSerializer.Deserialize<Definition>(change.AfterJson, GovernedCatalogCommand.Json)
            ?? throw new InvalidOperationException("La solicitud no conserva la definición aprobada.");
        var before = await ReadAsync(db, entity, intent!, ct, after);
        var responsibilityBefore = await ReadAudienceAsync(db, entity, ct);
        if (before.Configuration is { } currentRetention && after.Configuration is { } approvedRetention
            && currentRetention.GeneralVersion != approvedRetention.GeneralVersion)
            throw new ResourceVersionConflictException("Cambió la regla general de vínculos. Revise el comportamiento efectivo antes de aplicar.");
        if (delta) after = ModelFieldDelta.MergeProfile(change.BeforeJson, after, before, intent!, GovernedCatalogCommand.Json, request.EntityType);
        else GovernedModelUpdateIntent.RequireSameJson(Serialize(before), change.BeforeJson);
        var changed = new List<string>();
        if (before.Name != after.Name) changed.Add("name");
        if (before.Description != after.Description) changed.Add("description");
        if (before.Notes != after.Notes) changed.Add("notes");
        if (before.ResponsiblePersonId != after.ResponsiblePersonId) changed.Add("responsiblePersonId");
        if (before.OwnerPersonId != after.OwnerPersonId) changed.Add("ownerPersonId");
        if (before.TechnicalOwnerPersonId != after.TechnicalOwnerPersonId) changed.Add("technicalOwnerPersonId");
        if (before.Code != after.Code) changed.Add("code");
        if (before.Criticality != after.Criticality) changed.Add("criticality");
        if (before.Configuration != after.Configuration || before.Mode != after.Mode) changed.Add("configuration");
        if (before.ReadOnlyMode != after.ReadOnlyMode) changed.Add("readOnlyMode");
        if (before.SupportsRemediation != after.SupportsRemediation) changed.Add("supportsRemediation");
        // Esta fotografía sirve a varios PUT, cada uno con su propio orden de propiedades.
        if (intent!.ChangedProperties.Count != changed.Count || !changed.ToHashSet(StringComparer.Ordinal).SetEquals(intent.ChangedProperties))
            throw new InvalidOperationException("Los cambios efectivos del modelo no coinciden con la intención aprobada.");
        var templateInput = entity switch
        {
            TechnicalRole role when changed.Contains("name") => (role.ConnectorId, "roleName"),
            TechnicalPermission permission when changed.Contains("name") => ((long?)permission.ConnectorId, "permissionName"),
            Connector value when changed.Contains("code") => ((long?)value.Id, "connectorCode"),
            _ => ((long?)null, "")
        };
        if (await TechnicalTemplateDependency.UsesAsync(db, templateInput.Item1, templateInput.Item2, ct))
            throw new ResourceVersionConflictException("Una plantilla técnica usa el nombre o código aprobado. Revise el destino antes de registrar el cambio.");
        var entry = db.Entry(entity);
        if (changed.Contains("code"))
            entry.Property<string>(nameof(Definition.Code)).CurrentValue = after.Code
                ?? throw new InvalidOperationException("La solicitud no conserva el código aprobado.");
        if (changed.Contains("criticality"))
            entry.Property<string>(nameof(Definition.Criticality)).CurrentValue = after.Criticality
                ?? throw new InvalidOperationException("La solicitud no conserva la criticidad aprobada.");
        if (changed.Contains("name"))
            entry.Property<string?>(nameof(Definition.Name)).CurrentValue = after.Name;
        if (changed.Contains("description"))
            entry.Property<string?>(nameof(Definition.Description)).CurrentValue = after.Description;
        if (changed.Contains("notes"))
            entry.Property<string>(nameof(Definition.Notes)).CurrentValue = after.Notes
                ?? throw new InvalidOperationException("La solicitud no conserva las notas aprobadas.");
        var oldResponsible = (entity as Position)?.ResponsiblePersonId ?? ReadAgileOwner(entity);
        if (entity is Position position && changed.Contains("responsiblePersonId"))
            position.ResponsiblePersonId = await PositionLaborRoleModelService.ResolveResponsibleAsync(db,
                after.ResponsiblePersonId, before.ResponsiblePersonId, ct);
        if (entity is Connector connector && changed.Contains("technicalOwnerPersonId"))
            connector.TechnicalOwnerPersonId = after.TechnicalOwnerPersonId is Guid technicalOwner
                ? await db.Persons.Where(row => row.PublicId == technicalOwner && !row.CreationPending).Select(row => row.Id).SingleAsync(ct)
                : null;
        if (entity is Connector operationalConnector)
            await ApplyConnectorSettingsAsync(db, operationalConnector, before, after, ct);
        if (changed.Contains("ownerPersonId"))
        {
            var owner = after.OwnerPersonId is Guid ownerId
                ? await db.Persons.IgnoreQueryFilters().SingleAsync(row => row.PublicId == ownerId && !row.IsDeleted && !row.CreationPending, ct)
                : null;
            if (entity is AgileChapter chapter)
            {
                chapter.ChapterLeadPersonId = owner?.Id;
                chapter.ChapterLeadDisplayName = owner?.FullName;
            }
            if (entity is AgileGuild guild)
            {
                guild.CommunityLeadPersonId = owner?.Id;
                guild.CommunityLeadDisplayName = owner?.FullName;
            }
        }
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        var reason = OperationReasonContinuation.FromPayload(request.PayloadJson, request.PublicId)
            ?? throw new InvalidOperationException("La solicitud no conserva la procedencia del Motivo.");
        var (action, module, category, severity, eventType) = entity switch
        {
            TechnicalRole => ("UpdateTechnicalRoleModel", "Catálogo funcional", "Modelo de acceso", "Information", "TechnicalRoleModelChanged"),
            TechnicalPermission permission => ("UpdateTechnicalPermissionModel", "Catálogo funcional", "Implementación técnica",
                TechnicalAccessModelService.IsCritical(permission.Criticality) ? "Warning" : "Information", "TechnicalPermissionModelChanged"),
            _ => (request.OperationType, null, null, null, null)
        };
        await audit.WriteOperationChangeAsync(action, request.EntityType, entity.PublicId,
            before, after, new { UpdateIntent = intent }, reason.Reason ?? "", reason.Context, ct,
            module: module, category: category, severity: severity, eventType: eventType,
            message: "Se aplicó la edición descriptiva.");
        var recipients = responsibilityBefore is null ? await ReadTechnicalRecipientsAsync(db, entity, ct)
            : await CatalogResponsibilityNotice.RecipientsAsync(db, responsibilityBefore,
                (await ReadAudienceAsync(db, entity, ct))!, ct);
        var effective = await ReadAsync(db, entity, intent!, ct, after);
        await FormalCatalogNotice.CaptureAsync(db, entity, [request.OperationType], [], ct,
            responsibilityChanged: changed.Contains("responsiblePersonId") || changed.Contains("ownerPersonId"), previousResponsibleId: oldResponsible,
            beforeValues: before, request: request, afterValues: effective,
            contextualRecipients: recipients);
        return Serialize(effective);
    }

    private static async Task ApplyConnectorSettingsAsync(SataxisDbContext db, Connector connector, Definition before, Definition after,
        CancellationToken ct)
    {
        if ((before.Mode != after.Mode || before.ReadOnlyMode != after.ReadOnlyMode || before.SupportsRemediation != after.SupportsRemediation)
            && await ConnectorConfigurationMaintenance.HasRunningWorkAsync(db, connector.TechnicalConnectionId, connector.Id, ct))
            throw new ResourceVersionConflictException(ConnectorConfigurationMaintenance.RunningWorkMessage);
        if (after.ReadOnlyMode.HasValue) connector.ReadOnlyMode = after.ReadOnlyMode.Value;
        if (after.SupportsRemediation.HasValue) connector.SupportsRemediation = after.SupportsRemediation.Value;
        if (connector.ReadOnlyMode && connector.SupportsRemediation && (after.ReadOnlyMode.HasValue || after.SupportsRemediation.HasValue))
            throw new InvalidOperationException("Un Conector de sólo lectura no puede admitir remediación.");
        if (after.Mode is null && after.Configuration is null) return;
        var configuration = JsonNode.Parse(connector.OperationalConfigurationJson)?.AsObject()
            ?? throw new InvalidOperationException("El Conector no conserva una configuración válida.");
        if (after.Mode is { } mode)
        {
            if (mode is not ("QA" or "Production"))
                throw new InvalidOperationException("El modo aprobado del Conector no es válido.");
            configuration["mode"] = mode;
        }
        if (after.Configuration is { } approved)
        {
            var defaults = await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, ct);
            if (!AccountRecipientRetentionPolicy.IsConnectorMode(approved.RecipientRetentionMode)
                || ConnectorRetentionDefinition.From(AccountRecipientRetentionPolicy.Resolve(approved.RecipientRetentionMode, defaults)) != approved)
                throw new ResourceVersionConflictException("Cambió la regla general de vínculos o la regla aprobada no es válida.");
            configuration[AccountRecipientRetentionPolicy.ConfigurationKey] = approved.RecipientRetentionMode;
        }
        connector.OperationalConfigurationJson = configuration.ToJsonString();
    }

    private static async Task<CatalogResponsibilityNotice.Snapshot?> ReadAudienceAsync(
        SataxisDbContext db, PublicEntity entity, CancellationToken ct) => entity switch
    {
        AgileRole or AgileChapter or AgileGuild => await AgileCatalogNotice.ReadAudienceAsync(db, entity, ct),
        Connector or TechnicalConnection => await CatalogResponsibilityNotice.ReadAsync(db, entity, ct),
        _ => null
    };

    private static async Task<Definition> ReadAsync(SataxisDbContext db, PublicEntity entity, UpdateIntent intent, CancellationToken ct,
        Definition projection)
    {
        if (entity is Account account) return new(account.Username, null, account.Notes);
        var personId = (entity as Position)?.ResponsiblePersonId ?? (entity as Connector)?.TechnicalOwnerPersonId ?? ReadAgileOwner(entity);
        var responsible = personId.HasValue ? await db.Persons.IgnoreQueryFilters().Where(row => row.Id == personId)
            .Select(row => (Guid?)row.PublicId).SingleAsync(ct) : null;
        var entry = db.Entry(entity);
        return new(entry.Property<string>(nameof(Definition.Name)).CurrentValue!,
            entity is AgileRole role ? role.Description ?? string.Empty : entry.Property<string?>(nameof(Definition.Description)).CurrentValue,
            ResponsiblePersonId: entity is Position ? responsible : null,
            OwnerPersonId: entity is AgileChapter or AgileGuild ? responsible : null,
            TechnicalOwnerPersonId: entity is Connector ? responsible : null,
            Code: intent.ChangedProperties.Contains("code") ? entry.Property<string>(nameof(Definition.Code)).CurrentValue : null,
            Criticality: intent.ChangedProperties.Contains("criticality") ? entry.Property<string>(nameof(Definition.Criticality)).CurrentValue : null,
            Configuration: entity is Connector connector && projection.Configuration is not null
                ? ConnectorRetentionDefinition.From(AccountRecipientRetentionPolicy.Resolve(
                    AccountRecipientRetentionPolicy.ReadConnectorMode(connector.OperationalConfigurationJson),
                    await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, ct))) : null,
            Mode: entity is Connector modeConnector && projection.Mode is not null
                ? ConnectorConsoleApplicationService.NormalizeMode(JsonNode.Parse(modeConnector.OperationalConfigurationJson)?["mode"]?.GetValue<string>() ?? "Production") : null,
            ReadOnlyMode: entity is Connector readOnly && projection.ReadOnlyMode.HasValue ? readOnly.ReadOnlyMode : null,
            SupportsRemediation: entity is Connector remediation && projection.SupportsRemediation.HasValue ? remediation.SupportsRemediation : null);
    }

    private static long? ReadAgileOwner(PublicEntity entity) => entity switch
    {
        AgileChapter chapter => chapter.ChapterLeadPersonId,
        AgileGuild guild => guild.CommunityLeadPersonId,
        _ => null
    };

    private static async Task<Dictionary<long, string>?> ReadTechnicalRecipientsAsync(SataxisDbContext db, PublicEntity entity, CancellationToken ct)
    {
        if (entity is TechnicalRole role)
        {
            var destinations = await new TechnicalAccessCatalogService(db).ReadRoleDestinationsAsync([role.Id], ct);
            var pairs = destinations[role.Id].Select(row => (row.BusinessApplicationId, row.ConnectorId)).ToList();
            if (role is { BusinessApplicationId: long applicationId, ConnectorId: long connectorId })
                pairs.Add(await ReadDestinationAsync(applicationId, connectorId));
            return await TechnicalCatalogNotice.RecipientsAsync(db, pairs, ct);
        }
        if (entity is TechnicalPermission permission)
            return await TechnicalCatalogNotice.RecipientsAsync(db,
                [await ReadDestinationAsync(permission.BusinessApplicationId, permission.ConnectorId)], ct);
        return null;

        async Task<(Guid, Guid)> ReadDestinationAsync(long applicationId, long connectorId) =>
            await (from application in db.BusinessApplications.IgnoreQueryFilters()
                   from connector in db.Connectors.IgnoreQueryFilters()
                   where application.Id == applicationId && connector.Id == connectorId
                   select new ValueTuple<Guid, Guid>(application.PublicId, connector.PublicId)).SingleAsync(ct);
    }

    private static string Serialize(Definition value) => JsonSerializer.Serialize(value, GovernedCatalogCommand.Json);

    private static Task<PublicEntity> FindAsync(SataxisDbContext db, ModelChangeRequest request, CancellationToken ct)
    {
        async Task<PublicEntity> ReadEntityAsync<TEntity>() where TEntity : PublicEntity =>
            await db.Set<TEntity>().SingleAsync(x => x.Id == request.EntityId && !x.IsDeleted, ct);

        return request.EntityType switch
        {
            nameof(Account) => ReadEntityAsync<Account>(),
            nameof(Position) => ReadEntityAsync<Position>(),
            nameof(LaborRole) => ReadEntityAsync<LaborRole>(),
            nameof(AgileChapter) => ReadEntityAsync<AgileChapter>(),
            nameof(AgileGuild) => ReadEntityAsync<AgileGuild>(),
            nameof(AgileRole) => ReadEntityAsync<AgileRole>(),
            nameof(TechnicalRole) => ReadEntityAsync<TechnicalRole>(),
            nameof(TechnicalPermission) => ReadEntityAsync<TechnicalPermission>(),
            nameof(Connector) => ReadEntityAsync<Connector>(),
            nameof(TechnicalConnection) => ReadEntityAsync<TechnicalConnection>(),
            _ => throw new InvalidOperationException("El catálogo no admite edición descriptiva directa.")
        };
    }
}
