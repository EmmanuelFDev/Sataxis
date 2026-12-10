using SATAxis.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Autoriza y registra un paso. El despacho y los efectos pertenecen a los servicios de cada solicitud.</summary>
public sealed class ApprovalWorkflowService(SataxisDbContext db, ICurrentSysUserService? current = null)
{
    public const string RequesterSelfApprovalBlockReason =
        "En espera de un aprobador elegible. No puede decidir esta solicitud porque es el solicitante y la autoaprobación está deshabilitada.";

    public async Task<bool> CanDecideAsync(string sourceType, Guid sourceId, long userId, CancellationToken ct)
        => (await DecisionStateAsync(sourceType, sourceId, userId, ct)).CanDecide;

    public async Task<ApprovalDecisionStateDto> DecisionStateAsync(
        string sourceType,
        Guid sourceId,
        long userId,
        CancellationToken ct)
    {
        var workflows = await db.ApprovalWorkflows.AsNoTracking()
            .Where(x => x.SourceType == sourceType && x.SourceId == sourceId && x.IsCurrent)
            .OrderBy(x => x.Id)
            .ToListAsync(ct);
        ApprovalDecisionStateDto? blocked = null;
        foreach (var workflow in workflows)
        {
            var state = await DecisionStateAsync(workflow, userId, ct);
            if (state.CanDecide) return state;
            blocked ??= state;
        }
        return blocked ?? new(false, "No hay un flujo de aprobación vigente para esta solicitud.");
    }

    public async Task<bool> IsEligibleAsync(ApprovalWorkflow workflow, long userId, CancellationToken ct)
        => (await DecisionStateAsync(workflow, userId, ct)).CanDecide;

    public async Task<ApprovalDecisionStateDto> DecisionStateAsync(ApprovalWorkflow workflow, long userId, CancellationToken ct)
    {
        var previous = db.ApprovalWorkflowDecisions.Local.FirstOrDefault(x => !x.IsDeleted
            && x.ApprovalWorkflowId == workflow.Id && x.SysUserId == userId)?.Decision
            ?? await db.ApprovalWorkflowDecisions.AsNoTracking().Where(x => x.ApprovalWorkflowId == workflow.Id && x.SysUserId == userId)
                .Select(x => x.Decision).FirstOrDefaultAsync(ct);
        ApprovalDecisionStateDto Denied(string reason) => new(false, reason, previous);
        if (!workflow.IsCurrent) return Denied("El flujo corresponde a una versión anterior de la solicitud.");
        if (workflow.Status != "Pending") return Denied(workflow.Status switch
        {
            "Approved" => "Este flujo ya está aprobado.", "Rejected" => "La propuesta fue rechazada.",
            "Cancelled" => "Este flujo fue cancelado; ya no admite decisiones.",
            _ => "Este flujo ya no admite decisiones."
        });
        if (workflow.CurrentLevel < 1 || workflow.CurrentLevel > workflow.Levels.Count)
            return Denied("No hay un nivel de aprobación pendiente válido.");
        if (workflow.SourceType == ModelChangeApprovalGate.RequestSource)
        {
            // Al publicar el primer aviso, solicitud y flujo aún comparten el SaveChanges de alta.
            // Para votos posteriores comprobar siempre la versión persistida.
            var request = db.ChangeTracker.Entries<ModelChangeRequest>()
                .FirstOrDefault(x => x.State == EntityState.Added && x.Entity.PublicId == workflow.SourceId)?.Entity
                ?? await db.ModelChangeRequests.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == workflow.SourceId, ct);
            if (request is not { Status: ModelChangeRequestStatuses.PendingApproval, ApprovalStatus: ModelChangeApprovalStatuses.Pending }
                || workflow.ProposalHash != AccessChangeTaskApprovalState.ComputePayloadHash(request.PayloadJson))
                return Denied("La propuesta ya no corresponde al cambio pendiente de aprobación.");
        }
        if (workflow.SourceType == "Model")
        {
            var proposal = await ModelProposalAsync(workflow.SourceId, ct);
            if (proposal is null || proposal.Status != ExecutionQueueStatuses.Paused)
                return Denied("La propuesta ya no está pendiente de aprobación.");
            if (workflow.OperationType.Length > 0 && workflow.ProposalHash != AccessChangeTaskApprovalState.ComputePayloadHash(proposal.Payload))
                return Denied("La propuesta cambió; este flujo ya no corresponde a su versión vigente.");
        }
        if (workflow.SourceType == "Access")
        {
            var local = db.ChangeTracker.Entries<AccessRemediationTask>().SingleOrDefault(x => x.Entity.PublicId == workflow.SourceId);
            if (local?.State == EntityState.Deleted || local?.Entity.IsDeleted == true)
                return Denied("La operación de acceso ya no está pendiente de aprobación.");
            var source = local is not null && (local.State == EntityState.Added
                    || local.Property(x => x.Status).IsModified
                    || local.Property(x => x.GovernancePolicyIds).IsModified
                    || local.Property(x => x.RequiredApprovalCount).IsModified
                    || local.Property(x => x.RequiresJustification).IsModified
                    || local.Property(x => x.RequiresEvidence).IsModified)
                ? AccessApprovalPolicyState.From(local.Entity)
                : await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().Where(x => x.PublicId == workflow.SourceId && !x.IsDeleted)
                    .Select(x => new AccessApprovalPolicyState(x.Status, x.GovernancePolicyIds, x.RequiredApprovalCount,
                        x.RequiresJustification, x.RequiresEvidence, x.RemediationType.Contains("Revoke") ? "Revoke" : "Grant",
                        x.TechnicalRoleId, x.TechnicalPermissionId)).SingleOrDefaultAsync(ct);
            if (source is null || source.Status is not (AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval))
                return Denied("La operación de acceso ya no está pendiente de aprobación.");
            if (await AccessApprovalPolicyValidity.CheckAsync(db, source, workflow, ct) is { } reason)
                return Denied(reason);
        }
        if (!await NotificationResourceState.ExistsAsync(db, workflow.ResourceType, workflow.ResourceInternalId, workflow.ResourceId, ct))
            return Denied("El recurso de la solicitud ya no está disponible.");
        if (!workflow.AllowRequesterSelfApproval && workflow.RequesterSysUserId == userId)
            return Denied(RequesterSelfApprovalBlockReason);
        if (previous is not null && workflow.Resolution is null) return Denied(previous == "Approved"
            ? "Ya registró su aprobación en este flujo. Otra persona debe completar los niveles pendientes."
            : "Ya registró una decisión en este flujo.");
        var user = await ReadDecisionUserAsync(userId, ct);
        if (user is null || !user.IsActive || user.IsDeleted)
            return Denied("El Usuario del Sistema no está activo.");
        if (!await ApprovalWorkflowCapacity.HasActiveIdentityAsync(db, user.PersonId, ct))
            return Denied("La Identidad vinculada al Usuario del Sistema no está activa.");
        if (workflow.Resolution?.BlockReason is { } blocked) return Denied(blocked);
        var level = workflow.Levels[workflow.CurrentLevel - 1];
        if (workflow.Resolution is { } resolution)
        {
            var pending = await EligibleObligationsAsync(workflow, user, resolution, ct);
            return pending.Count > 0 ? new(true, "") { ObligationIds = pending.Select(x => x.Id).ToArray() }
                : Denied("No tiene una responsabilidad pendiente que pueda decidir en este nivel.");
        }
        if (await ReadLegacyLevelBlockAsync(workflow, ct) is { } unavailable) return Denied(unavailable);
        if (level.UserId.HasValue) return level.UserId.Value == user.PublicId ? new(true, "")
            : Denied("El nivel pendiente está asignado a otra persona.");
        if (level.GroupId is not Guid groupId) return Denied("El nivel pendiente no tiene un aprobador válido.");
        var group = await ReadActiveGroupAsync(groupId, ct);
        if (group is null) return Denied("El grupo aprobador ya no está activo.");
        return await HasMembershipAsync(user, group, ct) ? new(true, "") : Denied("No pertenece al grupo del nivel pendiente.");
    }

    internal async Task<string?> ReadLegacyLevelBlockAsync(ApprovalWorkflow workflow, CancellationToken ct)
    {
        if (workflow.Resolution is not null || workflow.Status != "Pending" || workflow.CurrentLevel < 1
            || workflow.CurrentLevel > workflow.Levels.Count) return null;
        var used = (await ReadDecisionsAsync(workflow.Id, ct)).Select(x => x.SysUserId).ToHashSet();
        var level = workflow.Levels[workflow.CurrentLevel - 1];
        var candidates = await ApprovalWorkflowCapacity.ReadEligibleAsync(db, workflow.SourceType, [level], workflow.RequesterSysUserId,
            workflow.AllowRequesterSelfApproval, used, ct);
        return candidates[0].Length > 0 ? null
            : $"Nivel {workflow.CurrentLevel}: {level.Label} no tiene un Usuario habilitado para aprobar.";
    }

    // Una consulta anterior en esta sesión no prueba que el usuario o su grupo sigan habilitados.
    // Sobre la lectura actual sólo superponemos los cambios locales de autorización aún sin guardar.
    private async Task<SysUser?> ReadDecisionUserAsync(long userId, CancellationToken ct)
    {
        var pending = db.ChangeTracker.Entries<SysUser>().SingleOrDefault(x => x.Entity.Id == userId
            && x.State != EntityState.Unchanged);
        if (pending?.State == EntityState.Deleted) return null;
        if (pending?.State == EntityState.Added) return pending.Entity;
        var user = await db.SysUsers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user is null || pending is null) return user;
        if (pending.Property(x => x.IsDeleted).IsModified) user.IsDeleted = pending.Entity.IsDeleted;
        if (pending.Property(x => x.IsActive).IsModified) user.IsActive = pending.Entity.IsActive;
        if (pending.Property(x => x.PersonId).IsModified) user.PersonId = pending.Entity.PersonId;
        return user;
    }

    private async Task<SysGroup?> ReadActiveGroupAsync(Guid groupId, CancellationToken ct)
    {
        var pending = db.ChangeTracker.Entries<SysGroup>().SingleOrDefault(x => x.Entity.PublicId == groupId
            && x.State != EntityState.Unchanged);
        if (pending?.State == EntityState.Deleted) return null;
        var group = pending?.State == EntityState.Added ? pending.Entity
            : await db.SysGroups.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == groupId, ct);
        if (group is null) return null;
        if (pending?.Property(x => x.IsDeleted).IsModified == true) group.IsDeleted = pending.Entity.IsDeleted;
        if (pending?.Property(x => x.IsActive).IsModified == true) group.IsActive = pending.Entity.IsActive;
        if (pending?.Property(x => x.ExternalAccountName).IsModified == true) group.ExternalAccountName = pending.Entity.ExternalAccountName;
        return group.IsActive && !group.IsDeleted ? group : null;
    }

    private async Task<bool> HasMembershipAsync(SysUser user, SysGroup group, CancellationToken ct)
    {
        if (group.GroupSource == SysGroupSources.ActiveDirectory)
        {
            var accounts = await DirectoryAuthorizationSessions.ForActorAsync(db, user, current, ct);
            return AuthService.MatchesExternalGroup(group, accounts.ToHashSet(StringComparer.OrdinalIgnoreCase));
        }

        var userId = user.Id;
        var groupId = group.Id;
        var changed = db.ChangeTracker.Entries<SysUserGroup>()
            .Where(x => x.Entity.SysUserId == userId && x.Entity.SysGroupId == groupId
                && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
        if (changed.Any(x => x.State != EntityState.Deleted && !x.Entity.IsDeleted && x.Entity.Source == SysGroupSources.Internal)) return true;
        var removed = changed.Select(x => x.Entity.Id).ToArray();
        return await db.SysUserGroups.AnyAsync(x => x.SysUserId == userId && x.SysGroupId == groupId && x.Source == SysGroupSources.Internal && !removed.Contains(x.Id), ct);
    }

    private async Task<IReadOnlyList<ApprovalObligation>> EligibleObligationsAsync(
        ApprovalWorkflow workflow, SysUser user, ApprovalResolution resolution, CancellationToken ct)
    {
        var votes = await ReadDecisionsAsync(workflow.Id, ct);
        var previousVotes = votes.Where(x => x.SysUserId == user.Id).ToArray();
        if (previousVotes.Length > 0 && (!resolution.AllowMultipleFunctions || previousVotes.Any(vote =>
            resolution.Obligations.SingleOrDefault(x => x.Id == vote.ObligationId)?.Responsibilities.Count is null or 0))) return [];
        var voted = votes.Where(x => x.Decision == "Approved").Select(x => x.ObligationId).OfType<Guid>().ToHashSet();
        var pending = resolution.Remaining(voted).Where(x => x.Level == workflow.CurrentLevel
            && (previousVotes.Length == 0 || x.Responsibilities.Count > 0)).ToArray();
        var eligible = new List<ApprovalObligation>();
        foreach (var obligation in pending)
        {
            if (obligation.UserId == user.PublicId
                || (obligation.GroupId is Guid groupId && await ReadActiveGroupAsync(groupId, ct) is { } group
                    && await HasMembershipAsync(user, group, ct)))
                eligible.Add(obligation);
        }
        return eligible;
    }

    private async Task<IReadOnlyList<ApprovalWorkflowDecision>> ReadDecisionsAsync(long id, CancellationToken ct)
    {
        var stored = await db.ApprovalWorkflowDecisions.AsNoTracking().Where(vote => vote.ApprovalWorkflowId == id).ToListAsync(ct);
        stored.AddRange(db.ChangeTracker.Entries<ApprovalWorkflowDecision>().Where(entry => entry.State == EntityState.Added
            && entry.Entity.ApprovalWorkflowId == id).Select(entry => entry.Entity));
        return stored;
    }

    private async Task<ModelProposal?> ModelProposalAsync(Guid sourceId, CancellationToken ct)
    {
        var pending = db.ChangeTracker.Entries<ExecutionQueueItem>().SingleOrDefault(entry => entry.Entity.PublicId == sourceId);
        if (pending is not null)
        {
            if (pending.State == EntityState.Deleted || pending.Entity.IsDeleted) return null;
            if (pending.State == EntityState.Added) return new(pending.Entity.Status, pending.Entity.PayloadJson);
        }
        // Una copia local sin cambios no oculta cambios concurrentes. Las lecturas de
        // dependencia no retienen bloqueos operativos mientras se publica el aviso.
        var stored = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(item => item.PublicId == sourceId && !item.IsDeleted)
            .Select(item => new ModelProposal(item.Status, item.PayloadJson)).SingleOrDefaultAsync(ct);
        if (stored is null) return null;
        return new(pending?.Property(x => x.Status).IsModified == true ? pending.Entity.Status : stored.Status,
            pending?.Property(x => x.PayloadJson).IsModified == true ? pending.Entity.PayloadJson : stored.Payload);
    }

    private sealed record ModelProposal(string Status, string Payload);

    public async Task<ApprovalWorkflow> DecideAsync(string sourceType, Guid sourceId, ICurrentSysUserService current, bool approve, string? comment, CancellationToken ct, Guid? workflowId = null, int? expectedLevel = null, Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null)
    {
        var userId = current.SysUserId ?? await db.SysUsers.Where(x => x.PublicId == current.SysUserPublicId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (!userId.HasValue) throw new InvalidOperationException("No se pudo identificar al Usuario del Sistema que decide la solicitud.");
        var candidates = await db.ApprovalWorkflows.Where(x => x.SourceType == sourceType && x.SourceId == sourceId && x.IsCurrent
            && (!workflowId.HasValue || x.PublicId == workflowId.Value)).OrderBy(x => x.Id).ToListAsync(ct);
        ApprovalWorkflow workflow;
        if (workflowId.HasValue)
        {
            if (candidates.Count != 1) throw new InvalidOperationException("El flujo indicado ya no está vigente para esta solicitud.");
            workflow = candidates[0];
            var state = await DecisionStateAsync(workflow, userId.Value, ct);
            if (!state.CanDecide) throw new InvalidOperationException(state.BlockReason);
        }
        else
        {
            var eligible = new List<ApprovalWorkflow>();
            foreach (var candidate in candidates)
                if (await IsEligibleAsync(candidate, userId.Value, ct)) eligible.Add(candidate);
            if (eligible.Count == 0) throw new InvalidOperationException("No está habilitado para decidir un nivel pendiente de esta solicitud.");
            if (approve && eligible.Count > 1) throw new InvalidOperationException("Hay varias políticas pendientes. Apruebe una política por vez.");
            // Rechazar tiene un único efecto sobre el modelo: descartar toda la propuesta.
            // El anclaje de auditoría es el primer flujo vigente que el usuario puede decidir.
            workflow = eligible[0];
        }
        if (expectedLevel.HasValue && (!workflowId.HasValue || expectedLevel.Value < 1 || expectedLevel.Value != workflow.CurrentLevel))
            throw new ResourceVersionConflictException("El nivel de aprobación cambió. Actualice la solicitud antes de decidir.");
        if (!approve && string.IsNullOrWhiteSpace(comment)) throw new InvalidOperationException("Debe indicar el motivo del rechazo.");
        if ((comment?.Length ?? 0) > 2000) throw new InvalidOperationException("El comentario no puede superar los 2000 caracteres.");
        ApprovalObligation? chosen = null;
        var remainingAtLevel = false;
        List<ApprovalWorkflowDecision>? contextualVotes = null;
        if (workflow.Resolution is { } resolution)
        {
            if (!obligationId.HasValue || workflowId != workflow.PublicId || cycleId != workflow.ReportCycleId
                || rowVersion != Convert.ToBase64String(workflow.RowVersion))
                throw new ResourceVersionConflictException("Seleccione la responsabilidad del ciclo vigente antes de decidir.");
            var user = await ReadDecisionUserAsync(userId.Value, ct);
            if (user is not { IsActive: true, IsDeleted: false })
                throw new InvalidOperationException("El Usuario del Sistema no está activo.");
            chosen = (await EligibleObligationsAsync(workflow, user, resolution, ct)).SingleOrDefault(x => x.Id == obligationId);
            if (chosen is null) throw new InvalidOperationException("La responsabilidad indicada no está pendiente para este Usuario.");
            var votes = (await ReadDecisionsAsync(workflow.Id, ct)).ToList();
            foreach (var vote in votes)
                vote.ResolutionIsFixed = resolution.Obligations.FirstOrDefault(x => x.Id == vote.ObligationId)?.Responsibilities.Count is null or 0;
            var completed = votes.Where(vote => vote.Decision == "Approved").Select(vote => vote.ObligationId).OfType<Guid>().ToHashSet();
            var previouslyPending = resolution.Remaining(completed).ToArray();
            if (approve) completed.Add(chosen.Id);
            var remaining = resolution.Remaining(completed).ToArray();
            remainingAtLevel = remaining.Any(x => x.Level == workflow.CurrentLevel);
            if (approve)
            {
                var prospective = new ApprovalWorkflowDecision
                {
                    SysUserId = user.Id, ObligationId = chosen.Id, Level = chosen.Level, Decision = "Approved",
                    ResolutionIsFixed = chosen.Responsibilities.Count == 0
                };
                var viable = await ContextualApproverResolver.ReadViableObligationsAsync(db, workflow.SourceType, previouslyPending,
                    workflow.RequesterSysUserId, workflow.AllowRequesterSelfApproval, resolution.AllowMultipleFunctions, votes, ct);
                var eligibleBefore = await ContextualApproverResolver.CanCompleteAsync(db, workflow.SourceType,
                    previouslyPending.Where(x => viable.Contains(x.Id)).ToArray(),
                    workflow.RequesterSysUserId, workflow.AllowRequesterSelfApproval, resolution.AllowMultipleFunctions, votes, ct,
                    resolution.AnyLevels);
                votes.Add(prospective);
                if (eligibleBefore)
                    await ContextualApproverResolver.RequireCapacityAsync(db, workflow.SourceType,
                        remaining.Where(x => viable.Contains(x.Id)).ToArray(), workflow.RequesterSysUserId,
                        workflow.AllowRequesterSelfApproval, resolution.AllowMultipleFunctions, votes, ct, resolution.AnyLevels);
                contextualVotes = votes;
            }
        }
        else if (obligationId.HasValue)
                throw new InvalidOperationException("El flujo indicado no tiene aprobadores resueltos.");
        else if (approve && workflow.CurrentLevel < workflow.Levels.Count)
        {
            var usedUserIds = (await db.ApprovalWorkflowDecisions.AsNoTracking()
                .Where(x => x.ApprovalWorkflowId == workflow.Id).Select(x => x.SysUserId).ToArrayAsync(ct)).ToHashSet();
            usedUserIds.UnionWith(db.ApprovalWorkflowDecisions.Local.Where(x => !x.IsDeleted
                && x.ApprovalWorkflowId == workflow.Id).Select(x => x.SysUserId));
            var laterLevels = workflow.Levels.Skip(workflow.CurrentLevel).ToArray();
            var eligibleBefore = await ApprovalWorkflowCapacity.ReadEligibleAsync(db, workflow.SourceType, laterLevels,
                workflow.RequesterSysUserId, workflow.AllowRequesterSelfApproval, usedUserIds, ct);
            if (ApprovalWorkflowCapacity.CanAssignDistinct(eligibleBefore.Where(level => level.Length > 0).ToArray()))
            {
                usedUserIds.Add(userId.Value);
                await ApprovalWorkflowCapacity.RequireCompletableAsync(db, workflow.SourceType,
                    laterLevels.Where((_, index) => eligibleBefore[index].Length > 0).ToArray(), workflow.RequesterSysUserId,
                    workflow.AllowRequesterSelfApproval, usedUserIds, ct);
            }
        }
        var decidingUser = (await ReportUserPresentation.ReadAsync(db, [userId.Value], ct: ct)).Single();
        db.ApprovalWorkflowDecisions.Add(new ApprovalWorkflowDecision
        {
            ApprovalWorkflowId = workflow.Id, Level = workflow.CurrentLevel, ObligationId = chosen?.Id, SysUserId = userId.Value,
            Username = decidingUser.Username, Decision = approve ? "Approved" : "Rejected",
            UserPublicId = decidingUser.Id, UserDisplayName = decidingUser.PersonName, UserEmail = decidingUser.Email,
            Comment = comment?.Trim() ?? string.Empty, DecidedAt = DateTimeOffset.UtcNow
        });
        if (!approve) workflow.Status = "Rejected";
        else if (!remainingAtLevel)
        {
            if (workflow.CurrentLevel == workflow.Levels.Count) workflow.Status = "Approved";
            else workflow.CurrentLevel++;
        }
        if (contextualVotes is not null && workflow.Resolution is { } activeResolution)
            workflow.Resolution = await ContextualApproverResolver.WithCurrentLevelDiagnosticAsync(db, workflow.SourceType,
                activeResolution, workflow.CurrentLevel, workflow.RequesterSysUserId, workflow.AllowRequesterSelfApproval, contextualVotes, ct);
        workflow.UpdatedAt = DateTimeOffset.UtcNow;
        if (workflow.Status != "Pending") workflow.ResolvedAt = DateTimeOffset.UtcNow;
        // El llamador guarda el paso junto a la decisión de negocio. RowVersion y los índices
        // únicos impiden completar el paso o utilizar la misma persona dos veces en una carrera.
        return workflow;
    }

    internal static async Task ValidateLevelsAsync(SataxisDbContext db, List<ApprovalLevelDefinition> levels, int required, CancellationToken ct,
        bool requireActiveIdentity = false, IReadOnlyList<ApprovalLevelDefinition>? previous = null)
    {
        if (levels.Count > ApprovalWorkflowRules.MaximumLevels || required > ApprovalWorkflowRules.MaximumLevels)
            throw new InvalidOperationException($"No se pueden configurar más de {ApprovalWorkflowRules.MaximumLevels} niveles de aprobación.");
        if (levels.Count == 0 && required > 0)
            throw new InvalidOperationException("Debe configurar los niveles y sus aprobadores cuando se requiere aprobación.");
        for (var index = 0; index < levels.Count; index++)
        {
            var level = levels[index];
            if (level is null) throw new InvalidOperationException("Un nivel de aprobación no puede estar vacío.");
            if (level.DecisionMode is not (null or ApprovalDecisionModes.All or ApprovalDecisionModes.Any)
                || (level.Approvers is not null && (level.Approvers.Count == 0 || CountConfigured(level) > 0)))
                throw new InvalidOperationException("Cada nivel debe tener aprobadores y una modalidad de decisión válida.");
            var approvers = new List<ApprovalAssigneeDefinition>();
            foreach (var approver in level.ReadApprovers())
            {
                if (approver is null || CountConfigured(approver) != 1 || approver.UserId == Guid.Empty || approver.GroupId == Guid.Empty)
                    throw new InvalidOperationException("Cada aprobador debe ser un Usuario, Grupo o Responsable.");
                var label = approver.Label;
                var existing = previous?.ElementAtOrDefault(index)?.ReadApprovers().Any(value =>
                    ApprovalPolicyFlowValidation.AssigneeKey(value) == ApprovalPolicyFlowValidation.AssigneeKey(approver)) == true;
                if (approver.UserId.HasValue)
                {
                    var user = await db.SysUsers.Where(x => x.PublicId == approver.UserId)
                        .Select(x => new { Label = x.DisplayName == "" ? x.Username : x.DisplayName, x.PersonId, x.IsActive }).SingleOrDefaultAsync(ct);
                    label = user?.Label ?? (existing ? approver.Label : null);
                    if (requireActiveIdentity && !existing && user is not null && (!user.IsActive || !await ApprovalWorkflowCapacity.HasActiveIdentityAsync(db, user.PersonId, ct)))
                        throw new InvalidOperationException($"El aprobador directo del nivel {index + 1} o su Identidad vinculada no está activo.");
                }
                else if (approver.GroupId.HasValue)
                    label = await db.SysGroups.Where(x => x.PublicId == approver.GroupId).Select(x => x.Name).SingleOrDefaultAsync(ct)
                        ?? (existing ? approver.Label : null);
                if (label is null)
                    throw new InvalidOperationException("Un aprobador seleccionado ya no existe. Revise los niveles.");
                approvers.Add(approver with { Label = label });
            }
            if (approvers.Select(ApprovalPolicyFlowValidation.AssigneeKey).Distinct().Count() != approvers.Count)
                throw new InvalidOperationException("El nivel tiene aprobadores repetidos.");
            levels[index] = ApprovalPolicyFlowValidation.WithApprovers(level, approvers);
        }

        static int CountConfigured(ApprovalAssigneeDefinition approver) => (approver.UserId.HasValue ? 1 : 0)
            + (approver.GroupId.HasValue ? 1 : 0) + (approver.SourceId is not null ? 1 : 0)
            + (approver.SourcesByStructureType is not null ? 1 : 0);
    }
}
