using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class ContextualApproverResolver(SataxisDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static bool HasContextualLevels(IEnumerable<ApprovalLevelDefinition> levels) =>
        levels.SelectMany(level => level.ReadApprovers()).Any(approver => approver.SourceId is not null || approver.SourcesByStructureType is not null);

    internal static bool RequiresResolution(IEnumerable<ApprovalLevelDefinition> levels) =>
        levels.Any(level => level.Approvers is not null || level.SourceId is not null || level.SourcesByStructureType is not null);

    internal Task<ApprovalResolution> ResolveFixedModelAsync(IReadOnlyList<ApprovalLevelDefinition> levels, long? requester,
        bool selfApproval, CancellationToken ct) => ResolveAsync(new Context("", 0), levels, "Model", requester, selfApproval, ct);

    private sealed record ModelSource(string EntityType, long? EntityId, string PayloadJson, long? RequesterId);

    internal Task<ApprovalResolution> ResolveModelAsync(ExecutionQueueItem item, ModelChangeApprovalRequirement requirement,
        CancellationToken ct) => ResolveModelAsync(new ModelSource(item.EntityType, item.EntityId, item.PayloadJson,
            item.RequestedBySysUserId ?? item.CreatedBySysUserId), requirement, ct);

    internal Task<ApprovalResolution> ResolveRequestAsync(ModelChangeRequest request, ModelChangeApprovalRequirement requirement,
        CancellationToken ct) => ResolveModelAsync(new ModelSource(request.EntityType, request.EntityId, request.PayloadJson,
            request.RequestedBySysUserId), requirement, ct);

    private async Task<ApprovalResolution> ResolveModelAsync(ModelSource item, ModelChangeApprovalRequirement requirement,
        CancellationToken ct)
    {
        using var document = JsonDocument.Parse(item.PayloadJson);
        var payload = document.RootElement;
        var context = new Context(item.EntityType, item.EntityId.GetValueOrDefault());
        if ((item.EntityType == nameof(BusinessApplication) && JsonVariant(payload) == BusinessApplicationManagementService.ModelVariant
                && requirement.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission))
            || (item.EntityType == nameof(Person) && JsonVariant(payload) == ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant
                && requirement.EntityType == nameof(Account)))
        {
            var captured = payload.TryGetProperty("approvalTargetScopes", out var targetScopes) && targetScopes.ValueKind == JsonValueKind.Array
                ? targetScopes.Deserialize<ModelApprovalTargetScope[]>(Json) : null;
            var targets = captured?.SingleOrDefault(x => x.Scope.Key == requirement.FlowKey)?.Targets ?? [];
            context.Targets = targets.Select(x => new Target(x.ApplicationId, x.ConnectorId, null)).ToArray();
            context.AccountPlan = requirement.EntityType == nameof(Account);
        }
        if (requirement.OperationType == ExecutionOperationTypes.Create)
        {
            if (item.EntityType == nameof(TechnicalPlatform) && JsonVariant(payload) == TechnicalPlatformModelService.OperationVariant)
                context.PlatformDefinition = Read<TechnicalPlatformDefinition>(payload, "afterJson");
            if (item.EntityType == nameof(Connector))
            {
                context.ConnectorDefinition = Read<ConnectorDefinition>(payload, "afterJson");
                if (context.ConnectorDefinition is { } connector)
                    context.PlatformId = await db.TechnicalConnections.Where(connection => connection.PublicId == connector.TechnicalConnectionId)
                        .Select(connection => (long?)connection.TechnicalPlatformId).SingleOrDefaultAsync(ct);
            }
            if (item.EntityType == nameof(TechnicalConnection)
                && Read<TechnicalConnectionDefinition>(payload, "afterJson") is { } technicalConnection)
                context.PlatformId = await db.TechnicalPlatforms.Where(platform => platform.PublicId == technicalConnection.TechnicalPlatformId)
                    .Select(platform => (long?)platform.Id).SingleOrDefaultAsync(ct);
        }
        if (item.EntityType is nameof(PersonOrganizationalAssignment))
        {
            var assignment = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == context.EntityId, ct);
            context.PersonId = assignment?.PersonId;
            context.BeforePairId = assignment?.OrganizationUnitPositionId;
            if (requirement.OperationType == "MoveOrganizationalPosition")
            {
                if (JsonVariant(payload) == OrganizationalPlanOperations.CompensateMovement)
                {
                    var movementId = Read<OrganizationalPlanCancellation>(payload, "modelDefinitionJson")?.MovementId;
                    context.AfterPairId = await (from movement in db.PersonOrganizationalMovements.AsNoTracking()
                        join source in db.PersonOrganizationalAssignments.AsNoTracking() on movement.SourceAssignmentId equals source.Id
                        where movement.Id == movementId && movement.TargetAssignmentId == context.EntityId
                        select (long?)source.OrganizationUnitPositionId).SingleOrDefaultAsync(ct);
                }
                else
                    context.AfterPairId = Read<OrganizationalMovementProposal>(payload, "modelDefinitionJson")?.TargetOrganizationUnitPositionId;
            }
            if (requirement.OperationType == "AssignOrganizationalPosition")
                context.AfterPairId = assignment?.OrganizationUnitPositionId;
            if (requirement.OperationType == "UpdatePrimaryOrganizationalPosition")
            {
                var before = Read<OrganizationalAssignmentPrimaryDefinition>(payload, "beforeJson");
                var proposed = Read<OrganizationalAssignmentPrimaryDefinition>(payload, "afterJson");
                context.BeforePairId = await FindPrimaryPairAsync(before, ct);
                context.AfterPairId = await FindPrimaryPairAsync(proposed, ct);
            }
        }
        if (item.EntityType == nameof(Person)) context.PersonId = context.EntityId;
        if (requirement.OperationType == "SynchronizeAccess" && item.EntityType is nameof(Person) or nameof(Account))
        {
            var command = Read<SynchronizationScope>(payload, "modelDefinitionJson");
            if (command is not null)
            {
                context.PersonId = command.PersonId;
                context.Targets = command.Targets.Select(target => new Target(target.BusinessApplicationId, target.ConnectorId, null))
                    .Distinct().ToArray();
            }
        }
        if (item.EntityType == nameof(Person) && requirement.OperationType == "AssignOrganizationalPosition")
        {
            var proposed = JsonVariant(payload) == PersonDefinitionModelCommand.Creation
                ? Read<CreateIntegralPersonRequest>(payload, "afterJson")?.OrganizationalAssignments?.Select(x => x.OrganizationUnitPositionId).Distinct().ToArray() ?? []
                : Read<OrganizationalAssignmentCreationDefinition>(payload, "afterJson")?.Assignment is { } assignment
                    ? [assignment.OrganizationUnitPositionId] : [];
            context.AfterPairIds = await db.OrganizationUnitPositions.AsNoTracking().Where(x => proposed.Contains(x.PublicId))
                .Select(x => x.Id).ToArrayAsync(ct);
            if (context.AfterPairIds.Length != proposed.Length) context.AfterPairIds = [];
        }
        if (item.EntityType == nameof(PersonAdditionalLaborRoleAssignment))
        {
            var assignment = await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == context.EntityId)
                .Select(x => new { x.PersonId, PairId = x.PersonOrganizationalAssignment == null
                    ? (long?)null : x.PersonOrganizationalAssignment.OrganizationUnitPositionId }).SingleOrDefaultAsync(ct);
            context.PersonId = assignment?.PersonId;
            context.BeforePairId = assignment?.PairId;
        }
        if (item.EntityType == nameof(SysUser))
            context.PersonId = await db.SysUsers.Where(x => x.Id == context.EntityId).Select(x => x.PersonId).SingleOrDefaultAsync(ct);
        if (requirement.EntityType == nameof(SysUser) && requirement.OperationType == ExecutionOperationTypes.UpdateSystemAssignments)
        {
            if (item.EntityType == nameof(SysGroup))
                context.AffectedUserIds = ChangedIds(Read<SysGroupDefinition>(payload, "beforeJson")?.SysUserIds,
                    Read<SysGroupDefinition>(payload, "afterJson")?.SysUserIds);
            if (item.EntityType == nameof(SysRole))
                context.AffectedUserIds = ChangedIds(Read<SysRoleDefinition>(payload, "beforeJson")?.SysUserIds,
                    Read<SysRoleDefinition>(payload, "afterJson")?.SysUserIds);
        }
        if (item.EntityType == nameof(Account))
        {
            if (requirement.OperationType == ExecutionOperationTypes.UpdateOwnership)
                context.ProposedPersonId = Read<AccountHolderSnapshot>(payload, "afterJson")?.PersonId;
            if (requirement.ApprovalLevels.SelectMany(level => level.ReadApprovers())
                .Any(approver => approver.SourceId?.StartsWith("Targets.", StringComparison.Ordinal) == true))
                await ReadAccountContextAsync(context, requirement.OperationType, payload, ct);
        }
        if (item.EntityType == nameof(Account) && requirement.OperationType == "UpdateConnectors")
        {
            var before = Read<AccountConnectorSnapshot>(payload, "beforeJson");
            var after = Read<AccountConnectorSnapshot>(payload, "afterJson");
            var original = before?.Recipients ?? [];
            var proposed = after?.Recipients ?? [];
            var changed = before?.Incident is { } incident
                ? proposed.Where(x => x.RelationshipId == incident.RelationshipId).ToArray()
                : original.Except(proposed).Concat(proposed.Except(original)).ToArray();
            var applications = changed.Select(x => x.ApplicationId).Distinct().ToArray();
            var connectors = changed.Select(x => x.ConnectorId).Distinct().ToArray();
            var appIds = await db.BusinessApplications.Where(x => applications.Contains(x.PublicId))
                .ToDictionaryAsync(x => x.PublicId, x => x.Id, ct);
            var connectorIds = await db.Connectors.Where(x => connectors.Contains(x.PublicId))
                .ToDictionaryAsync(x => x.PublicId, x => x.Id, ct);
            context.Targets = appIds.Count == applications.Length && connectorIds.Count == connectors.Length
                ? changed.Select(x => new Target(appIds[x.ApplicationId], connectorIds[x.ConnectorId], null)).Distinct().ToArray() : [];
        }
        if (item.EntityType == nameof(BusinessApplication) && requirement.EntityType == nameof(BusinessApplication)
            && requirement.OperationType is "Create" or "UpdateConnectors" or "UpdateExternalIdentifier")
        {
            var definition = Read<ApplicationSnapshot>(payload, "afterJson");
            context.ApplicationDefinition = definition?.Definition?.Application;
            var connectorIds = requirement.OperationType switch
            {
                "UpdateConnectors" => ChangedIds(definition?.Baseline?.Connectors.Select(x => x.ConnectorId), context.ApplicationDefinition?.ConnectorIds),
                "UpdateExternalIdentifier" => ChangedExternalIdentifiers(definition),
                _ => []
            };
            if (connectorIds.Length > 0)
            {
                var connectors = await db.Connectors.Where(x => connectorIds.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct);
                context.Targets = connectors.Length == connectorIds.Length ? connectors.Select(id => new Target(context.EntityId, id, null)).ToArray() : [];
            }
        }
        if (item.EntityType == nameof(BusinessApplicationConnector))
        {
            var link = await db.BusinessApplicationConnectors.Where(x => x.Id == context.EntityId)
                .Select(x => new { x.BusinessApplicationId, x.ConnectorId }).SingleOrDefaultAsync(ct);
            if (link is not null)
            {
                context.ApplicationId = link.BusinessApplicationId;
                context.Targets = [new(link.BusinessApplicationId, link.ConnectorId, null)];
            }
        }
        if (item.EntityType == nameof(AccessPolicyException))
        {
            var reference = Read<AccessPolicyExceptionChangeSnapshot>(payload,
                requirement.OperationType == "Grant" ? "afterJson" : "beforeJson");
            context.CampaignId = reference?.CertificationCampaignId;
            context.DeviationId = reference?.AccessDeviationId;
            context.CertificationItemId = reference?.CertificationItemId;
        }
        if (item.EntityType == nameof(AccessDeviation) || context.DeviationId.HasValue)
        {
            var deviationId = context.DeviationId ?? context.EntityId;
            var deviation = await db.AccessDeviations.Where(x => x.Id == deviationId)
                .Select(x => new { x.PersonId, x.ConnectorId, x.BusinessApplicationId, x.TechnicalPlatformId, x.TechnicalPermissionId, x.TechnicalRoleId, x.CertificationCampaignId })
                .SingleOrDefaultAsync(ct);
            context.PersonId = deviation?.PersonId;
            context.CampaignId ??= deviation?.CertificationCampaignId;
            if (deviation?.ConnectorId is long connectorId)
                context.Targets = [new(deviation.BusinessApplicationId, connectorId, deviation.TechnicalPlatformId)];
            else
            {
                if (deviation?.TechnicalPermissionId is long permissionId) context.PermissionIds = [permissionId];
                if (deviation?.TechnicalRoleId is long roleId) context.RoleIds = [roleId];
            }
        }
        if (item.EntityType == nameof(CertificationItem) && requirement.EntityType == nameof(AccessDeviation)
            || context.DeviationId is null && context.CertificationItemId.HasValue)
        {
            var itemId = context.CertificationItemId ?? context.EntityId;
            var target = await db.CertificationItems.Where(x => x.Id == itemId)
                .Select(x => new { x.PersonId, x.TechnicalPermissionId, x.TechnicalRoleId, x.CertificationCampaignId }).SingleOrDefaultAsync(ct);
            context.PersonId = target?.PersonId;
            context.CampaignId ??= target?.CertificationCampaignId;
            if (target?.TechnicalPermissionId is long permissionId) context.PermissionIds = [permissionId];
            if (target?.TechnicalRoleId is long roleId) context.RoleIds = [roleId];
        }
        if (item.EntityType == nameof(Position) && requirement.OperationType == "Create")
        {
            var proposed = Read<PositionLaborRoleModelSnapshot>(payload, "afterJson");
            context.ProposedPersonId = proposed?.ResponsiblePersonId;
            context.ProposedPositionName = proposed?.Name;
        }
        if (item.EntityType == nameof(OrganizationUnit))
            context.UnitDefinition = Read<OrganizationUnitModelDefinition>(payload, "afterJson");
        if (item.EntityType == nameof(PositionLaborRole))
        {
            var snapshot = Read<PositionRoleLink>(payload, requirement.OperationType == "RemoveLaborRole" ? "beforeJson" : "afterJson");
            context.PositionId = snapshot?.PositionId > 0 ? snapshot.PositionId : 0;
        }
        if (item.EntityType is nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole))
        {
            var pairId = item.EntityType == nameof(OrganizationUnitPosition)
                ? context.EntityId
                : await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == context.EntityId)
                    .Select(x => x.OrganizationUnitPositionId).SingleOrDefaultAsync(ct);
            var pair = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == pairId)
                .Select(x => new { x.PositionId, x.OrganizationUnitId }).SingleOrDefaultAsync(ct);
            context.UnitId = pair?.OrganizationUnitId ?? 0;
        }
        if (item.EntityType is nameof(AgileStructureRoleConfiguration) or nameof(PersonAgileRoleAssignment))
        {
            var before = Read<StructureSnapshot>(payload, "beforeJson");
            var after = Read<StructureSnapshot>(payload, "afterJson");
            var structure = before?.AffectedStructureId is > 0 ? before : after;
            context.StructureType = structure?.StructureType;
            context.StructureId = structure?.AffectedStructureId;
            context.PersonId = structure?.PersonId;
            var beforeRoles = before?.TechnicalRoleIds ?? [];
            var afterRoles = after?.TechnicalRoleIds ?? [];
            var beforePermissions = before?.TechnicalPermissionIds ?? [];
            var afterPermissions = after?.TechnicalPermissionIds ?? [];
            context.RoleIds = beforeRoles.Except(afterRoles).Concat(afterRoles.Except(beforeRoles)).ToArray();
            context.PermissionIds = beforePermissions.Except(afterPermissions).Concat(afterPermissions.Except(beforePermissions)).ToArray();
        }
        if (item.EntityType == nameof(Person) && JsonVariant(payload) == PersonDefinitionModelCommand.Creation
            && requirement.OperationType.StartsWith("AssignAgileRoleIn", StringComparison.Ordinal))
        {
            context.StructureType = requirement.OperationType["AssignAgileRoleIn".Length..];
            var structures = Read<CreateIntegralPersonRequest>(payload, "afterJson")?.AgileRoleAssignments?
                .Where(x => x.StructureType.Equals(context.StructureType, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.StructureId).Distinct().ToArray() ?? [];
            var ids = context.StructureType switch
            {
                "Tribe" => await db.AgileTribes.Where(x => structures.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct),
                "Squad" => await db.AgileSquads.Where(x => structures.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct),
                "Chapter" => await db.AgileChapters.Where(x => structures.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct),
                "Guild" => await db.AgileGuilds.Where(x => structures.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct),
                _ => []
            };
            context.StructureIds = ids.Length == structures.Length ? ids : [];
        }
        if (item.EntityType == nameof(TechnicalRole)) context.RoleIds = [context.EntityId];
        if (item.EntityType == nameof(TechnicalPermission)) context.PermissionIds = [context.EntityId];
        if (requirement.OperationType == "ChangeTechnicalComposition")
        {
            if (item.EntityType == nameof(TechnicalRole))
            {
                var before = Read<TechnicalRoleSnapshot>(payload, "beforeJson");
                var after = Read<TechnicalRoleSnapshot>(payload, "afterJson");
                context.RoleIds = ChangedIds(before?.RoleRelations?.Select(r => r.ContributingTechnicalRoleId), after?.RoleRelations?.Select(r => r.ContributingTechnicalRoleId));
                context.PermissionIds = ChangedIds(before?.TechnicalPermissionIds, after?.TechnicalPermissionIds);
            }
            if (item.EntityType == nameof(LaborRole))
            {
                var before = Read<LaborRoleSnapshot>(payload, "beforeJson");
                var after = Read<LaborRoleSnapshot>(payload, "afterJson");
                var roleIds = ChangedIds(before?.TechnicalRoleIds, after?.TechnicalRoleIds);
                var permissionIds = ChangedIds(before?.TechnicalPermissionIds, after?.TechnicalPermissionIds);
                context.RoleIds = await db.TechnicalRoles.Where(role => roleIds.Contains(role.PublicId)).Select(role => role.Id).ToArrayAsync(ct);
                context.PermissionIds = await db.TechnicalPermissions.Where(permission => permissionIds.Contains(permission.PublicId)).Select(permission => permission.Id).ToArrayAsync(ct);
                if (roleIds.Length != context.RoleIds.Length || permissionIds.Length != context.PermissionIds.Length)
                    context.Targets = [];
            }
        }
        if (requirement.OperationType == "Create" && item.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission))
        {
            var destination = Read<TechnicalRoleSnapshot>(payload, "afterJson");
            if (destination?.ConnectorId is long connectorId && (item.EntityType == nameof(TechnicalPermission)
                || destination.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement))
                context.Targets = [new(destination.BusinessApplicationId, connectorId, null)];
            else if (item.EntityType == nameof(TechnicalRole) && destination is not null)
            {
                context.RoleIds = destination.RoleRelations?.Select(relation => relation.ContributingTechnicalRoleId).Distinct().ToArray() ?? [];
                context.PermissionIds = destination.TechnicalPermissionIds?.Distinct().ToArray() ?? [];
            }
        }
        return await ResolveAsync(context, requirement.ApprovalLevels, "Model", item.RequesterId,
            requirement.AllowRequesterSelfApproval, ct);
    }

    internal Task<ApprovalResolution> ResolveAccessAsync(AccessRemediationTask task, IReadOnlyList<ApprovalLevelDefinition> levels,
        long? requester, CancellationToken ct) => ResolveAccessAsync([task], levels, requester, ct);

    internal Task<ApprovalResolution> ResolveAccessAsync(IReadOnlyList<AccessRemediationTask> destinations,
        IReadOnlyList<ApprovalLevelDefinition> levels, long? requester, CancellationToken ct)
    {
        var task = destinations[0];
        return ResolveAsync(new Context(nameof(Account), task.AccountId.GetValueOrDefault())
        {
            PersonId = task.PersonId,
            Targets = destinations.Where(destination => destination.ConnectorId.HasValue)
                .Select(destination => new Target(destination.BusinessApplicationId, destination.ConnectorId!.Value, destination.TechnicalPlatformId))
                .Distinct().ToArray()
        }, levels, "Access", requester, task.AllowRequesterSelfApproval, ct);
    }

    private async Task<ApprovalResolution> ResolveAsync(Context context, IReadOnlyList<ApprovalLevelDefinition> levels,
        string kind, long? requester, bool selfApproval, CancellationToken ct)
    {
        var allowMultiple = HasContextualLevels(levels) && await PersonFunctionPolicyPersistence.ReadAllowMultipleAsync(db, ct);
        var obligations = new List<ApprovalObligation>();
        var usedResponsibilities = new Dictionary<string, int>(StringComparer.Ordinal);
        var anyLevels = ApprovalPolicyFlowValidation.AnyLevels(levels);
        for (var index = 0; index < levels.Count; index++)
        {
            var level = index + 1;
            foreach (var (approver, designation) in levels[index].ReadApprovers().Select((value, slot) => (value, slot)))
            {
                if (approver.UserId.HasValue || approver.GroupId.HasValue)
                {
                    obligations.Add(new(Guid.NewGuid(), level, approver.UserId, approver.GroupId, null, approver.Label, [])
                        { Designation = designation });
                    continue;
                }
                var source = approver.SourceId ?? (context.StructureType switch
                {
                    "Tribe" => approver.SourcesByStructureType?.Tribe,
                    "Squad" => approver.SourcesByStructureType?.Squad,
                    "Chapter" => approver.SourcesByStructureType?.Chapter,
                    "Guild" => approver.SourcesByStructureType?.Guild,
                    _ => null
                });
                var responsibilities = source is null ? [] : await FindAsync(context, source, ct);
                var label = source is null ? approver.Label : ApprovalResponsibilityCatalog.Label(source);
                if (responsibilities.Count == 0)
                {
                    obligations.Add(Unavailable([], label, "MissingTarget", $"el cambio no identifica un destino para {label}."));
                    continue;
                }
                var personIds = responsibilities.Select(r => r.PersonId).OfType<long>().Distinct().ToArray();
                var users = await db.SysUsers.AsNoTracking().Where(u => u.PersonId.HasValue && personIds.Contains(u.PersonId.Value)
                    && u.Person != null && !u.Person.IsDeleted && !u.Person.CreationPending)
                    .Select(u => new { u.Id, u.PublicId, u.PersonId, u.IsActive, PersonPublicId = u.Person!.PublicId })
                    .ToDictionaryAsync(u => u.PersonId!.Value, ct);
                var grouped = responsibilities.GroupBy(r => allowMultiple || r.PersonId is null
                    ? r.Key : r.PersonId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                foreach (var group in grouped)
                {
                    var first = group.First();
                    var names = group.Select(r => r.EntityName).Distinct().ToArray();
                    var obligationLabel = $"{label} · {string.Join(", ", names)}";
                    var keys = group.Where(r => usedResponsibilities.TryAdd(r.Key, level)).Select(r => r.Key).ToArray();
                    if (keys.Length == 0)
                    {
                        if (group.Any(r => usedResponsibilities[r.Key] != level))
                            obligations.Add(Unavailable(group.Select(r => r.Key).ToArray(), obligationLabel, "RepeatedResponsibility",
                                "la misma responsabilidad ya fue exigida en otro nivel.", names));
                        continue;
                    }

                    if (first.PersonId is not long personId)
                        obligations.Add(Unavailable(keys, obligationLabel, "UnassignedResponsibility", $"falta asignar {obligationLabel}.", names));
                    else if (!await ApprovalWorkflowCapacity.HasActiveIdentityAsync(db, personId, ct))
                        obligations.Add(Unavailable(keys, obligationLabel, "InactiveIdentity", $"la Identidad asignada como {obligationLabel} no está activa.", names));
                    else if (!users.TryGetValue(personId, out var user) || !user.IsActive)
                        obligations.Add(Unavailable(keys, obligationLabel, user is null ? "MissingSystemUser" : "InactiveSystemUser",
                            $"{obligationLabel} requiere un Usuario del Sistema activo.", names));
                    else if (!selfApproval && requester == user.Id)
                        obligations.Add(Unavailable(keys, obligationLabel, "RequesterExcluded",
                            $"{obligationLabel} corresponde al solicitante y la autoaprobación está deshabilitada.", names));
                    else
                    {
                        var existing = allowMultiple ? -1 : obligations.FindIndex(x => x.Level == level
                            && x.UserId == user.PublicId && x.Responsibilities.Count > 0);
                        if (existing < 0)
                            obligations.Add(new(Guid.NewGuid(), level, user.PublicId, null, user.PersonPublicId, obligationLabel, keys)
                                { Designation = designation });
                        else
                            obligations[existing] = obligations[existing] with
                            {
                                Label = $"{obligations[existing].Label}; {obligationLabel}",
                                Responsibilities = obligations[existing].Responsibilities.Concat(keys).ToArray()
                            };
                    }
                }

                ApprovalObligation Unavailable(IReadOnlyList<string> keys, string displayLabel, string code, string reason,
                    IReadOnlyList<string>? resources = null) => new(Guid.NewGuid(), level, null, null, null, displayLabel, keys)
                {
                    Designation = designation, UnavailableReason = $"Nivel {level}: {reason}",
                    Diagnostic = new(code, level, source, resources)
                };
            }
        }

        var resolution = new ApprovalResolution(allowMultiple, obligations) { AnyLevels = anyLevels.Length == 0 ? null : anyLevels };
        return await WithCurrentLevelDiagnosticAsync(db, kind, resolution, 1, requester, selfApproval, [], ct);
    }

    internal static async Task<ApprovalResolution> WithCurrentLevelDiagnosticAsync(SataxisDbContext db, string kind,
        ApprovalResolution resolution, int level, long? requester, bool selfApproval, IReadOnlyCollection<ApprovalWorkflowDecision> decisions,
        CancellationToken ct)
    {
        var voted = decisions.Where(x => x.Decision == "Approved").Select(x => x.ObligationId).OfType<Guid>().ToHashSet();
        var pending = resolution.Remaining(voted).Where(x => x.Level == level).ToArray();
        var history = decisions.Select(vote => new ApprovalWorkflowDecision
        {
            SysUserId = vote.SysUserId, ResolutionIsFixed =
                resolution.Obligations.FirstOrDefault(x => x.Id == vote.ObligationId)?.Responsibilities.Count is null or 0
        }).ToArray();
        if (await CanCompleteAsync(db, kind, pending, requester, selfApproval, resolution.AllowMultipleFunctions, history, ct,
                resolution.AnyLevels))
            return resolution with { BlockReason = null, Diagnostic = null };
        var unavailable = pending.FirstOrDefault(x => x.UnavailableReason is not null);
        var viable = await ReadViableObligationsAsync(db, kind, pending, requester, selfApproval,
            resolution.AllowMultipleFunctions, history, ct);
        var missing = pending.FirstOrDefault(x => !viable.Contains(x.Id));
        var missingReason = missing is null ? null : $"Nivel {level}: {missing.Label} no tiene un Usuario del Sistema habilitado para aprobar.";
        return resolution with
        {
            BlockReason = unavailable?.UnavailableReason ?? missingReason
                ?? $"Nivel {level}: no hay aprobadores disponibles para completar este nivel. Revise usuarios, grupos y permisos.",
            Diagnostic = unavailable?.Diagnostic ?? new("InsufficientEligibleApprovers", level)
        };
    }

    internal static async Task<HashSet<Guid>> ReadViableObligationsAsync(SataxisDbContext db, string kind,
        IReadOnlyList<ApprovalObligation> pending, long? requester, bool selfApproval, bool multiple,
        IReadOnlyCollection<ApprovalWorkflowDecision> decisions, CancellationToken ct)
    {
        var used = decisions.Where(decision => !multiple || decision.ResolutionIsFixed).Select(decision => decision.SysUserId).ToHashSet();
        var approvers = pending.Select(x => new ApprovalAssigneeDefinition { UserId = x.UserId, GroupId = x.GroupId }).ToArray();
        var candidates = await ApprovalWorkflowCapacity.ReadEligibleAsync(db, kind, approvers, requester, selfApproval, used, ct);
        return pending.Where((_, index) => candidates[index].Length > 0).Select(x => x.Id).ToHashSet();
    }

    internal static async Task<bool> CanCompleteAsync(SataxisDbContext db, string kind, IReadOnlyList<ApprovalObligation> pending,
        long? requester, bool selfApproval, bool multiple, IReadOnlyCollection<ApprovalWorkflowDecision> decisions, CancellationToken ct,
        IReadOnlyCollection<int>? anyLevels = null)
    {
        try
        {
            await RequireCapacityAsync(db, kind, pending, requester, selfApproval, multiple, decisions, ct, anyLevels);
            return true;
        }
        catch (InvalidOperationException error) when (error.Message.StartsWith("No hay aprobadores elegibles", StringComparison.Ordinal))
        {
            return false;
        }
    }

    internal static async Task RequireCapacityAsync(SataxisDbContext db, string kind, IReadOnlyList<ApprovalObligation> pending,
        long? requester, bool selfApproval, bool multiple, IReadOnlyCollection<ApprovalWorkflowDecision> decisions, CancellationToken ct,
        IReadOnlyCollection<int>? anyLevels = null)
    {
        var used = decisions.Where(decision => !multiple || decision.ResolutionIsFixed).Select(decision => decision.SysUserId).ToHashSet();
        var approvers = pending.Select(x => new ApprovalAssigneeDefinition { UserId = x.UserId, GroupId = x.GroupId }).ToArray();
        var candidates = await ApprovalWorkflowCapacity.ReadEligibleAsync(db, kind, approvers, requester, selfApproval, used, ct);
        // Todos necesita un candidato para cada obligación; Uno puede usar cualquiera del nivel.
        var fixedSlots = new List<long[]>();
        var alternatives = new List<(long[] Fixed, long[] Responsible)>();
        var reserved = decisions.Select(x => x.SysUserId).ToHashSet();
        foreach (var level in pending.Select((obligation, index) => (obligation, index)).GroupBy(x => x.obligation.Level))
        {
            var requiresAny = anyLevels?.Contains(level.Key) == true;
            if (requiresAny)
            {
                var fixedCandidates = level.Where(x => !multiple || x.obligation.Responsibilities.Count == 0)
                    .SelectMany(x => candidates[x.index]).Distinct().ToArray();
                var responsible = level.Where(x => multiple && x.obligation.Responsibilities.Count > 0)
                    .SelectMany(x => candidates[x.index]).Distinct().ToArray();
                if (responsible.Length == 0) fixedSlots.Add(fixedCandidates);
                else alternatives.Add((fixedCandidates, responsible));
                continue;
            }
            foreach (var (obligation, index) in level)
            {
                if (multiple && obligation.Responsibilities.Count > 0)
                {
                    if (candidates[index].Length == 0) throw ApprovalWorkflowCapacity.InsufficientApprovers();
                    reserved.Add(candidates[index].Single());
                }
                else fixedSlots.Add(candidates[index]);
            }
        }
        if (!CanComplete(0)) throw ApprovalWorkflowCapacity.InsufficientApprovers();

        bool CanComplete(int index)
        {
            if (!ApprovalWorkflowCapacity.CanAssignDistinct(fixedSlots
                .Select(slot => slot.Where(user => !reserved.Contains(user)).ToArray()).ToArray())) return false;
            if (index == alternatives.Count) return true;
            var (fixedCandidates, responsible) = alternatives[index];
            if (responsible.Any(reserved.Contains)) return CanComplete(index + 1);
            if (fixedCandidates.Length > 0)
            {
                fixedSlots.Add(fixedCandidates);
                var completes = CanComplete(index + 1);
                fixedSlots.RemoveAt(fixedSlots.Count - 1);
                if (completes) return true;
            }
            foreach (var user in responsible)
            {
                reserved.Add(user);
                var completes = CanComplete(index + 1);
                reserved.Remove(user);
                if (completes) return true;
            }
            return false;
        }
    }

    private async Task<IReadOnlyList<Candidate>> FindAsync(Context context, string source, CancellationToken ct)
    {
        if (source.StartsWith("Targets.", StringComparison.Ordinal)) return await FindTargetsAsync(context, source, ct);
        if (source.StartsWith("Unit.", StringComparison.Ordinal) || source.StartsWith("Position.", StringComparison.Ordinal))
            return await FindOrganizationAsync(context, source, ct);
        var id = context.EntityId;
        if (context.StructureId is long structureId) id = structureId;
        var structureIds = context.StructureIds ?? (context.EntityType is nameof(AgileStructureRoleConfiguration) or nameof(PersonAgileRoleAssignment)
            && context.StructureId is null ? [] : [id]);
        Candidate Single(long entityId, string name, long? person) => new($"{source}:{entityId}", name, person);
        switch (source)
        {
            case "Application.Functional.Proposed": case "Application.Technical.Proposed":
                var proposed = source == "Application.Functional.Proposed"
                    ? context.ApplicationDefinition?.FunctionalOwnerPersonId : context.ApplicationDefinition?.TechnicalOwnerPersonId;
                var proposedPerson = await db.Persons.Where(x => x.PublicId == proposed).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
                return context.ApplicationDefinition is { } definition
                    ? [new($"{source[..^9]}:{id}", definition.Name, proposedPerson)] : [];
            case "Application.Functional": case "Application.Technical":
                id = context.EntityType switch
                {
                    nameof(SecurityMatrix) => await db.SecurityMatrices.Where(x => x.Id == id).Select(x => x.BusinessApplicationId ?? 0).SingleOrDefaultAsync(ct),
                    nameof(MatrixTemplate) => await db.MatrixTemplates.Where(x => x.Id == id).Select(x => x.BusinessApplicationId ?? 0).SingleOrDefaultAsync(ct),
                    nameof(SoDRule) => await db.SoDRules.Where(x => x.Id == id).Select(x => x.BusinessApplicationId ?? 0).SingleOrDefaultAsync(ct),
                    _ => context.ApplicationId ?? id
                };
                return await db.BusinessApplications.Where(x => x.Id == id).Select(x => new Candidate(source + ":" + x.Id, x.Name,
                    source == "Application.Functional" ? x.FunctionalOwnerPersonId : x.TechnicalOwnerPersonId)).ToArrayAsync(ct);
            case "Platform.Technical.Proposed": case "Platform.Functional.Proposed": case "Platform.Security.Proposed":
                if (context.PlatformDefinition is not { } platform) return [];
                var platformOwner = source switch
                {
                    "Platform.Technical.Proposed" => platform.TechnicalOwnerPersonId,
                    "Platform.Functional.Proposed" => platform.FunctionalOwnerPersonId,
                    _ => platform.SecurityOwnerPersonId
                };
                return [new($"{source[..^9]}:{id}", platform.Name, await FindPersonIdAsync(platformOwner, ct))];
            case "Connector.Technical.Proposed":
                return context.ConnectorDefinition is { } connector
                    ? [new($"Connector.Technical:{id}", connector.Name, await FindPersonIdAsync(connector.TechnicalOwnerPersonId, ct))]
                    : [];
            case "Connector.Technical":
                return await db.Connectors.Where(x => x.Id == id).Select(x => new Candidate(source + ":" + x.Id, x.Name, x.TechnicalOwnerPersonId)).ToArrayAsync(ct);
            case "Platform.Technical": case "Platform.Functional": case "Platform.Security":
                if (context.AccountPlan)
                    return await FindTargetsAsync(context, "Targets." + source.Replace("Platform.", "Platform", StringComparison.Ordinal), ct);
                var platformId = context.PlatformId ?? (context.EntityType switch
                {
                    nameof(TechnicalConnection) => await db.TechnicalConnections.Where(x => x.Id == id).Select(x => x.TechnicalPlatformId).SingleOrDefaultAsync(ct),
                    nameof(Connector) => await db.Connectors.Where(x => x.Id == id).Select(x => x.TechnicalConnection.TechnicalPlatformId).SingleOrDefaultAsync(ct),
                    nameof(Account) => await db.Accounts.Where(x => x.Id == id).Select(x => x.TechnicalPlatformId).SingleOrDefaultAsync(ct),
                    nameof(SecurityMatrix) => await db.SecurityMatrices.Where(x => x.Id == id).Select(x => x.TechnicalPlatformId ?? 0).SingleOrDefaultAsync(ct),
                    nameof(MatrixTemplate) => await db.MatrixTemplates.Where(x => x.Id == id).Select(x => x.TechnicalPlatformId ?? 0).SingleOrDefaultAsync(ct),
                    nameof(SoDRule) => await db.SoDRules.Where(x => x.Id == id).Select(x => x.TechnicalPlatformId ?? 0).SingleOrDefaultAsync(ct),
                    _ => id
                });
                return await PlatformCandidatesAsync([platformId], source, ct);
            case "Tribe.Owner":
                return await db.AgileTribes.Where(x => structureIds.Contains(x.Id)).Select(x => new Candidate(source + ":" + x.Id, x.Name, x.TribeOwnerPersonId)).ToArrayAsync(ct);
            case "Tribe.SquadOwner":
                return await (from squad in db.AgileSquads.AsNoTracking()
                    join tribe in db.AgileTribes.AsNoTracking() on squad.TribeId equals tribe.Id into tribes
                    from tribe in tribes.DefaultIfEmpty()
                    where structureIds.Contains(squad.Id)
                    select new Candidate(tribe == null ? "Tribe.SquadOwner:" + squad.Id : "Tribe.Owner:" + tribe.Id,
                        tribe == null ? squad.Name : tribe.Name, tribe == null ? null : tribe.TribeOwnerPersonId)).Distinct().ToArrayAsync(ct);
            case "Squad.Technical": case "Squad.Functional": case "Squad.Product":
                return await db.AgileSquads.Where(x => structureIds.Contains(x.Id)).Select(x => new Candidate(source + ":" + x.Id, x.Name,
                    source == "Squad.Technical" ? x.TechnicalLeadPersonId : source == "Squad.Functional" ? x.FunctionalOwnerPersonId : x.ProductOwnerPersonId)).ToArrayAsync(ct);
            case "Chapter.Lead":
                return await db.AgileChapters.Where(x => structureIds.Contains(x.Id)).Select(x => new Candidate(source + ":" + x.Id, x.Name, x.ChapterLeadPersonId)).ToArrayAsync(ct);
            case "Guild.Lead":
                return await db.AgileGuilds.Where(x => structureIds.Contains(x.Id)).Select(x => new Candidate(source + ":" + x.Id, x.Name, x.CommunityLeadPersonId)).ToArrayAsync(ct);
            case "Matrix.Owner":
                var matrix = await db.SecurityMatrices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
                return matrix is null ? [] : [Single(id, matrix.Name, matrix.OwnerPersonId)];
            case "Campaign.Verifier":
                if (context.EntityType == nameof(AccessPolicyException)) id = context.CampaignId ?? 0;
                var campaign = await db.CertificationCampaigns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
                return campaign is null ? [] : [Single(id, campaign.Name, campaign.OwnerPersonId)];
            default: return [];
        }
    }

    private Task<long?> FindPersonIdAsync(Guid? id, CancellationToken ct) => db.Persons.AsNoTracking()
        .Where(person => person.PublicId == id).Select(person => (long?)person.Id).SingleOrDefaultAsync(ct);

    private async Task<IReadOnlyList<Candidate>> FindOrganizationAsync(Context context, string source, CancellationToken ct)
    {
        var id = context.EntityId;
        if (source == "Position.LaborRoleAssignments")
            return await FindLaborRolePositionOwnersAsync(id, ct);
        if ((source is "Unit.Primary" or "Position.Primary") && context.AffectedUserIds is { } affectedUsers)
            return await FindMembershipPrimariesAsync(affectedUsers, source == "Position.Primary", ct);
        if (source == "Unit.TribeSponsor")
        {
            var tribes = context.StructureIds ?? [context.StructureId ?? id];
            return await (from tribe in db.AgileTribes.AsNoTracking()
                join unit in db.OrganizationUnits.AsNoTracking() on tribe.SponsorOrganizationUnitId equals (long?)unit.Id into units
                from unit in units.DefaultIfEmpty()
                where tribes.Contains(tribe.Id)
                select new Candidate(unit == null ? "Unit.TribeSponsor:" + tribe.Id : "Unit.Responsible:" + unit.Id,
                    unit == null ? tribe.Name : unit.Name, unit == null ? null : unit.ResponsiblePersonId)).Distinct().ToArrayAsync(ct);
        }
        if (source == "Unit.MatrixScope")
            id = await db.SecurityMatrices.Where(x => x.Id == id).Select(x => x.OrganizationUnitId ?? 0).SingleOrDefaultAsync(ct);
        if (source.EndsWith(".Destination", StringComparison.Ordinal) && context.AfterPairIds is { } destinations)
        {
            if (source.StartsWith("Position.", StringComparison.Ordinal))
                return await (from pair in db.OrganizationUnitPositions
                    join position in db.Positions on pair.PositionId equals position.Id
                    where destinations.Contains(pair.Id)
                    select new Candidate("Position.Responsible:" + position.Id, position.Name, position.ResponsiblePersonId)).Distinct().ToArrayAsync(ct);
            return await (from pair in db.OrganizationUnitPositions
                join unit in db.OrganizationUnits on pair.OrganizationUnitId equals unit.Id
                where destinations.Contains(pair.Id)
                select new Candidate("Unit.Responsible:" + unit.Id, unit.Name, unit.ResponsiblePersonId)).Distinct().ToArrayAsync(ct);
        }
        if (source == "Unit.PositionAssignments")
        {
            id = context.PositionId ?? id;
            var unitIds = await db.OrganizationUnitPositions.AsNoTracking().Where(pair => pair.PositionId == id && !pair.IsDeleted)
                .Select(pair => pair.OrganizationUnitId).Distinct().ToArrayAsync(ct);
            var units = await db.OrganizationUnits.AsNoTracking().Where(unit => unitIds.Contains(unit.Id))
                .Select(unit => new Candidate("Unit.Responsible:" + unit.Id, unit.Name, unit.ResponsiblePersonId)).ToArrayAsync(ct);
            return units.Length == unitIds.Length ? units : [];
        }
        if (source == "Unit.Proposed")
        {
            var responsibleId = context.UnitDefinition?.ResponsiblePersonId;
            var person = await db.Persons.AsNoTracking().Where(p => p.PublicId == responsibleId)
                .Select(p => (long?)p.Id).SingleOrDefaultAsync(ct);
            return context.UnitDefinition is { } unit ? [new($"Unit.Responsible:{id}", unit.Name, person)] : [];
        }
        if (source is "Unit.Primary" or "Position.Primary" or "Unit.NewAccountHolder" or "Position.NewAccountHolder"
            or "Unit.LinkedAssignment" or "Position.LinkedAssignment" || source.EndsWith(".Origin", StringComparison.Ordinal)
            || source.EndsWith(".Destination", StringComparison.Ordinal) || source.EndsWith(".Removed", StringComparison.Ordinal))
        {
            var pairId = context.BeforePairId;
            if (source.EndsWith(".Destination", StringComparison.Ordinal)) pairId = context.AfterPairId;
            if (source.EndsWith(".Primary", StringComparison.Ordinal) || source.EndsWith(".NewAccountHolder", StringComparison.Ordinal))
            {
                var personId = context.PersonId;
                if (personId is null && context.EntityType == nameof(Account))
                    personId = await db.Accounts.Where(a => a.Id == id).Select(a => a.PersonId).SingleOrDefaultAsync(ct);
                if (source.EndsWith(".NewAccountHolder", StringComparison.Ordinal))
                    personId = await db.Persons.Where(person => person.PublicId == context.ProposedPersonId)
                        .Select(person => (long?)person.Id).SingleOrDefaultAsync(ct);
                var now = DateTimeOffset.UtcNow;
                pairId = await db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(db, now)
                    .Where(a => a.PersonId == personId && a.IsPrimary).OrderByDescending(a => a.ValidFrom).ThenByDescending(a => a.Id)
                    .Select(a => (long?)a.OrganizationUnitPositionId).FirstOrDefaultAsync(ct);
            }
            var pair = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == pairId, ct);
            if (pair is null) return [];
            id = source.StartsWith("Unit.", StringComparison.Ordinal) ? pair.OrganizationUnitId : pair.PositionId;
        }
        if (source.StartsWith("Position.", StringComparison.Ordinal))
        {
            if (source == "Position.Proposed")
            {
                var proposed = await db.Persons.Where(x => x.PublicId == context.ProposedPersonId)
                    .Select(p => (long?)p.Id).SingleOrDefaultAsync(ct);
                return [new($"Position.Responsible:{id}", context.ProposedPositionName ?? "Posición propuesta", proposed)];
            }
            id = context.PositionId ?? id;
            var position = await db.Positions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (position is null) return [];
            return [new($"Position.Responsible:{id}", position.Name, position.ResponsiblePersonId)];
        }
        if (source == "Unit.ParentDestination")
        {
            var parentId = context.UnitDefinition?.ParentId;
            id = await db.OrganizationUnits.Where(x => x.PublicId == parentId).Select(x => x.Id).SingleOrDefaultAsync(ct);
        }
        else if (context.UnitId is long unitId) id = unitId;
        if (source is "Unit.Parent" or "Unit.ParentOrigin")
            id = await db.OrganizationUnits.Where(x => x.Id == id).Select(x => x.ParentOrganizationUnitId ?? 0).SingleOrDefaultAsync(ct);
        return await db.OrganizationUnits.Where(x => x.Id == id)
            .Select(x => new Candidate("Unit.Responsible:" + x.Id, x.Name, x.ResponsiblePersonId)).ToArrayAsync(ct);
    }

    private async Task<IReadOnlyList<Candidate>> FindMembershipPrimariesAsync(Guid[] affectedUsers, bool position, CancellationToken ct)
    {
        var assignments = db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(db, DateTimeOffset.UtcNow)
            .Where(assignment => assignment.IsPrimary);
        var users = await db.SysUsers.AsNoTracking().Where(user => affectedUsers.Contains(user.PublicId))
            .Select(user => new
            {
                user.Username,
                PairId = assignments.Where(assignment => assignment.PersonId == user.PersonId)
                    .OrderByDescending(assignment => assignment.ValidFrom).ThenByDescending(assignment => assignment.Id)
                    .Select(assignment => (long?)assignment.OrganizationUnitPositionId).FirstOrDefault()
            }).ToArrayAsync(ct);
        if (users.Length != affectedUsers.Length) return [];
        var pairIds = users.Select(user => user.PairId).OfType<long>().Distinct().ToArray();
        var pairs = db.OrganizationUnitPositions.AsNoTracking().Where(pair => pairIds.Contains(pair.Id));
        var results = position
            ? await pairs.Select(pair => new { pair.Id, Candidate = new Candidate("Position.Responsible:" + pair.PositionId,
                pair.Position!.Name, pair.Position.ResponsiblePersonId) }).ToDictionaryAsync(pair => pair.Id, pair => pair.Candidate, ct)
            : await pairs.Select(pair => new { pair.Id, Candidate = new Candidate("Unit.Responsible:" + pair.OrganizationUnitId,
                pair.OrganizationUnit!.Name, pair.OrganizationUnit.ResponsiblePersonId) }).ToDictionaryAsync(pair => pair.Id, pair => pair.Candidate, ct);
        return users.Select(user => user.PairId is long pairId && results.TryGetValue(pairId, out var responsible)
            ? responsible : new Candidate(string.Empty, user.Username, null)).Distinct().ToArray();
    }

    private async Task<IReadOnlyList<Candidate>> FindTargetsAsync(Context context, string source, CancellationToken ct)
    {
        if (context.Targets is null)
        {
            var roles = await new TechnicalRoleGraphResolutionService(db).ResolveDestinationsAsync(context.RoleIds, ct);
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => context.PermissionIds.Contains(x.Id))
                .Select(x => new { x.BusinessApplicationId, x.ConnectorId }).ToArrayAsync(ct);
            if (permissions.Length != context.PermissionIds.Length || context.RoleIds.Any(id => !roles.TryGetValue(id, out var destinations) || destinations.Count == 0))
                return [];
            context.Targets = context.RoleIds.SelectMany(id => roles[id]).Select(x => new Target(x.ApplicationId, x.ConnectorId, null))
                .Concat(permissions.Select(x => new Target(x.BusinessApplicationId, x.ConnectorId, null))).Distinct().ToArray();
        }
        var appIds = context.Targets.Select(x => x.ApplicationId).OfType<long>().Distinct().ToArray();
        var connectorIds = context.Targets.Select(x => x.ConnectorId).Concat(context.AccountConnectorIds).Distinct().ToArray();
        if (source is "Targets.ApplicationFunctional" or "Targets.ApplicationTechnical")
        {
            if (context.Targets.Any(x => x.ApplicationId is null)) return [];
            var key = source == "Targets.ApplicationFunctional" ? "Application.Functional:" : "Application.Technical:";
            var result = await db.BusinessApplications.IgnoreQueryFilters().Where(x => !x.IsDeleted && appIds.Contains(x.Id))
                .Select(x => new Candidate(key + x.Id, x.Name, source == "Targets.ApplicationFunctional" ? x.FunctionalOwnerPersonId : x.TechnicalOwnerPersonId)).ToArrayAsync(ct);
            return result.Length == appIds.Length ? result : [];
        }
        if (source == "Targets.ConnectorTechnical")
        {
            var result = await db.Connectors.Where(x => connectorIds.Contains(x.Id))
                .Select(x => new Candidate("Connector.Technical:" + x.Id, x.Name, x.TechnicalOwnerPersonId)).ToArrayAsync(ct);
            return result.Length == connectorIds.Length ? result : [];
        }
        var platforms = await db.Connectors.Where(x => connectorIds.Contains(x.Id)).Select(x => new { x.Id, x.TechnicalConnection.TechnicalPlatformId }).ToArrayAsync(ct);
        if (platforms.Length != connectorIds.Length || context.Targets.Any(x => x.PlatformId is long p && !platforms.Any(c => c.Id == x.ConnectorId && c.TechnicalPlatformId == p))) return [];
        var platformSource = source switch { "Targets.PlatformFunctional" => "Platform.Functional", "Targets.PlatformSecurity" => "Platform.Security", _ => "Platform.Technical" };
        return await PlatformCandidatesAsync(platforms.Select(x => x.TechnicalPlatformId).Distinct().ToArray(), platformSource, ct);
    }

    private async Task<IReadOnlyList<Candidate>> PlatformCandidatesAsync(long[] ids, string source, CancellationToken ct)
    {
        var platforms = await db.TechnicalPlatforms.Where(x => ids.Contains(x.Id)).Select(x => new Candidate(source + ":" + x.Id,
            x.Name, source == "Platform.Functional" ? x.FunctionalOwnerPersonId : source == "Platform.Security" ? x.SecurityOwnerPersonId : x.TechnicalOwnerPersonId)).ToArrayAsync(ct);
        return platforms.Length == ids.Length ? platforms : [];
    }

    private Task<long?> FindPairAsync(Guid? id, CancellationToken ct) =>
        db.OrganizationUnitPositions.AsNoTracking().Where(x => x.PublicId == id)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);

    private Task<long?> FindPrimaryPairAsync(OrganizationalAssignmentPrimaryDefinition? definition, CancellationToken ct)
    {
        var effectiveAt = definition?.Change.EffectiveAt;
        var primary = definition?.Periods.Where(period => period.IsPrimary && period.ValidFrom <= effectiveAt
            && (period.ValidTo is null || period.ValidTo > effectiveAt)).OrderByDescending(period => period.ValidFrom).FirstOrDefault();
        return FindPairAsync(primary?.OrganizationUnitPositionId, ct);
    }

    private static T? Read<T>(JsonElement payload, string field) where T : class => payload.TryGetProperty(field, out var node)
        && node.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(node.GetString()) ? JsonSerializer.Deserialize<T>(node.GetString()!, Json) : null;

    private static string? JsonVariant(JsonElement payload) => payload.TryGetProperty("operationVariant", out var variant)
        && variant.ValueKind == JsonValueKind.String ? variant.GetString() : null;

    private static T[] ChangedIds<T>(IEnumerable<T>? before, IEnumerable<T>? after)
    {
        var changed = new HashSet<T>(before ?? []);
        changed.SymmetricExceptWith(after ?? []);
        return changed.Order().ToArray();
    }

    private sealed record Candidate(string Key, string EntityName, long? PersonId);
    private sealed record Target(long? ApplicationId, long ConnectorId, long? PlatformId);
    private sealed record StructureSnapshot(string? StructureType, long StructureId, long? PersonId, long[]? TechnicalRoleIds, long[]? TechnicalPermissionIds,
        long? TribeId, long? SquadId, long? ChapterId, long? GuildId)
    {
        public long? AffectedStructureId => StructureId > 0 ? StructureId : StructureType switch
        {
            "Tribe" => TribeId, "Squad" => SquadId, "Chapter" => ChapterId, "Guild" => GuildId, _ => null
        };
    }
    private sealed record TechnicalRoleSnapshot(long? BusinessApplicationId, long? ConnectorId, long[]? TechnicalPermissionIds, RoleContribution[]? RoleRelations,
        string? MaterializationMode);
    private sealed record RoleContribution(long ContributingTechnicalRoleId);
    private sealed record LaborRoleSnapshot(Guid[]? TechnicalRoleIds, Guid[]? TechnicalPermissionIds);
    private sealed record PositionRoleLink(long PositionId);
    private sealed record AccountConnectorSnapshot(AccountRecipientScope[]? Recipients, AccountIncidentScope? Incident);
    private sealed record AccountIncidentScope(long RelationshipId);
    private sealed record AccountRecipientScope(long RelationshipId, Guid ApplicationId, Guid ConnectorId, string Status);
    private sealed record SynchronizationScope(long PersonId, IReadOnlyList<AccountAccessSynchronizationTarget> Targets);
    private sealed record ApplicationSnapshot(ApplicationBaseline? Baseline, BusinessApplicationDefinition? Definition);
    private sealed record ApplicationBaseline(ApplicationConnectorSnapshot[] Connectors);
    private sealed record ApplicationConnectorSnapshot(Guid ConnectorId, string ExternalApplicationIdentifier);

    private static Guid[] ChangedExternalIdentifiers(ApplicationSnapshot? snapshot)
    {
        if (snapshot?.Baseline is not { } baseline || snapshot.Definition?.ConnectorConfigurations is not { } proposed) return [];
        var previous = baseline.Connectors.ToDictionary(x => x.ConnectorId, x => x.ExternalApplicationIdentifier);
        return proposed.Where(x => previous.TryGetValue(x.ConnectorId, out var original) && original != x.ExternalApplicationIdentifier)
            .Select(x => x.ConnectorId).Distinct().ToArray();
    }

    private sealed class Context(string entityType, long entityId)
    {
        public string EntityType { get; } = entityType;
        public long EntityId { get; } = entityId;
        public long? PersonId { get; set; }
        public long? CampaignId { get; set; }
        public long? DeviationId { get; set; }
        public long? CertificationItemId { get; set; }
        public long? BeforePairId { get; set; }
        public long? AfterPairId { get; set; }
        public long[]? AfterPairIds { get; set; }
        public Guid? ProposedPersonId { get; set; }
        public string? ProposedPositionName { get; set; }
        public OrganizationUnitModelDefinition? UnitDefinition { get; set; }
        public BusinessApplicationProfileDefinition? ApplicationDefinition { get; set; }
        public TechnicalPlatformDefinition? PlatformDefinition { get; set; }
        public ConnectorDefinition? ConnectorDefinition { get; set; }
        public long? PlatformId { get; set; }
        public bool AccountPlan { get; set; }
        public long? ApplicationId { get; set; }
        public long? PositionId { get; set; }
        public long? UnitId { get; set; }
        public string? StructureType { get; set; }
        public long? StructureId { get; set; }
        public long[]? StructureIds { get; set; }
        public Guid[]? AffectedUserIds { get; set; }
        public long[] RoleIds { get; set; } = [];
        public long[] PermissionIds { get; set; } = [];
        public long[] AccountConnectorIds { get; set; } = [];
        public Target[]? Targets { get; set; }
    }
}
