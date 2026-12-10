using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Hitos del cambio de modelo aplicado y sus consecuencias causales.</summary>
internal static partial class FormalCatalogNotice
{
    private const string ContextKey = "formalCatalogNotice";
    internal static readonly string[] EntityTypes = [nameof(OrganizationUnit), nameof(Position), nameof(OrganizationUnitPosition), nameof(LaborRole),
        nameof(PositionLaborRole), nameof(OrganizationUnitPositionLaborRole), nameof(Person), nameof(Account), nameof(TechnicalRole), nameof(TechnicalPermission),
        nameof(BusinessApplication), nameof(TechnicalPlatform), nameof(TechnicalConnection), nameof(Connector),
        nameof(AgileTribe), nameof(AgileSquad), nameof(AgileChapter), nameof(AgileGuild), nameof(AgileRole),
        nameof(AgileStructureRoleConfiguration), nameof(BusinessApplicationConnector), nameof(AccessGovernancePolicy), nameof(SoDRule), nameof(AccessPolicyException),
        nameof(CertificationCampaign), nameof(SecurityMatrix), nameof(MatrixGroup), nameof(MatrixTemplate), nameof(ReportDefinition), nameof(ScheduledJob), nameof(AccessDeviation),
        nameof(OrganizationUnitType), nameof(CostCenter), nameof(BusinessProcess), nameof(Company), nameof(ActionGovernancePolicy), nameof(SysGroup), nameof(SysRole), nameof(SysUser)];
    private static readonly string[] ContinuationEntityTypes = [nameof(PersonOrganizationalAssignment),
        nameof(PersonAdditionalLaborRoleAssignment), nameof(PersonAgileRoleAssignment)];

    private sealed record AppliedContext(string ResourceType, long InternalId, Guid ResourceId, string Name,
        string Label, string[] Operations, long[] People, DateTimeOffset AppliedAt,
        long? UnitId, long[] PositionIds, bool ResponsibilityChanged, long? PreviousResponsibleId, long? AppliedResponsibleId,
        Dictionary<long, string>? ControlRecipients = null, long[]? ScopeRootIds = null, Guid? OperationId = null,
        long? RequesterId = null, long[]? RetirementRecipientIds = null, bool ProcessOnly = false, string? ActionEntityType = null,
        Dictionary<long, string>? ContextualRecipients = null, string[]? ActionLabels = null, bool Temporal = false,
        int AccountCount = 1, bool AccountFinalOnly = false, string? FactTitle = null, AccountReference[]? Accounts = null);

    internal static async Task CaptureAsync(SataxisDbContext db, PublicEntity entity, IEnumerable<string> operations,
        IReadOnlyCollection<long> people, CancellationToken ct, long? taskId = null,
        bool responsibilityChanged = false, long? previousResponsibleId = null, long[]? relatedPositionIds = null, BaseEntity? relationship = null,
        IReadOnlyCollection<long>? scopeTaskIds = null, long[]? retirementRecipientIds = null, bool processOnly = false, bool accountPlan = false,
        Dictionary<long, string>? contextualRecipients = null, IReadOnlyCollection<ModelChangePolicyScope>? noticeActions = null,
        string? temporalAction = null, string? appliedActionLabel = null, int accountCount = 1, bool accountFinalOnly = false,
        string? factTitle = null, AccountReference[]? accounts = null, object? beforeValues = null,
        ModelChangeRequest? request = null, object? afterValues = null)
    {
        if (NotificationPublicationScope.IsSuppressed) return;
        if (entity is AccessPolicyException && taskId.HasValue)
        {
            var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId.Value]).AsNoTracking().SingleAsync(ct);
            if (await CertificationExceptionBatchNotice.OwnsAsync(db, origin, ct)) return;
        }
        var actions = operations.Distinct(StringComparer.Ordinal).ToArray();
        if (actions.Length == 0) return;
        if (processOnly && (!taskId.HasValue || !actions.SequenceEqual([ExecutionOperationTypes.SynchronizeAccess])
                || entity is not (Person or Account)))
            throw new InvalidOperationException("El proceso de sincronización no conserva su operación y recurso explícitos.");
        if (accountPlan && (entity is not Person || actions.Any(action => action is not (ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateConnectors))))
            throw new InvalidOperationException("El plan de Cuentas no conserva su Identidad y operaciones explícitas.");
        if (accountFinalOnly && !accountPlan && (entity is not Account || !actions.SequenceEqual([ExecutionOperationTypes.UpdateConnectors])))
            throw new InvalidOperationException("La vinculación sin accesos no conserva su Cuenta y operación explícitas.");
        var (type, name, label, unitId, positionIds, responsible) = entity switch
        {
            OrganizationUnitType value => (nameof(OrganizationUnitType), value.Name, "Tipo de Unidad Organizativa", (long?)null, Array.Empty<long>(), (long?)null),
            CostCenter value => (nameof(CostCenter), value.Name, "Centro de Costo", (long?)null, Array.Empty<long>(), (long?)null),
            BusinessProcess value => (nameof(BusinessProcess), value.Name, "Proceso de Negocio", (long?)null, Array.Empty<long>(), (long?)null),
            Company value => (nameof(Company), value.Name, "Empresa", (long?)null, Array.Empty<long>(), (long?)null),
            ActionGovernancePolicy value => (nameof(ActionGovernancePolicy), value.Name, "Política de Cambio", (long?)null, Array.Empty<long>(), (long?)null),
            SysGroup value => (nameof(SysGroup), value.Name, "Grupo de acceso del Sistema", (long?)null, Array.Empty<long>(), (long?)null),
            SysRole value => (nameof(SysRole), value.Name, "Rol de acceso del Sistema", (long?)null, Array.Empty<long>(), (long?)null),
            SysUser value => (nameof(SysUser), value.Username, "Usuario del Sistema", (long?)null, Array.Empty<long>(), (long?)null),
            OrganizationUnit unit => (nameof(OrganizationUnit), unit.Name, "Unidad Organizativa", (long?)unit.Id,
                relatedPositionIds ?? [], unit.ResponsiblePersonId),
            Position position => (nameof(Position), position.Name, "Posición Laboral", (long?)null,
                relatedPositionIds ?? [position.Id], position.ResponsiblePersonId),
            LaborRole role => (nameof(LaborRole), role.Name, "Rol Laboral", (long?)null, Array.Empty<long>(), (long?)null),
            OrganizationUnitPosition pair => (nameof(OrganizationUnitPosition), await PairNameAsync(db, pair, ct),
                "pareja Unidad–Posición", (long?)pair.OrganizationUnitId, new[] { pair.PositionId }, (long?)null),
            Person person => (nameof(Person), person.FullName, "Identidad", (long?)null, Array.Empty<long>(), (long?)null),
            Account account => (nameof(Account), account.Username, "Cuenta lógica", (long?)null, Array.Empty<long>(), (long?)null),
            TechnicalRole role => (nameof(TechnicalRole), role.Name, "Rol Técnico", (long?)null, Array.Empty<long>(), (long?)null),
            TechnicalPermission permission => (nameof(TechnicalPermission), permission.Name, "Permiso Técnico", (long?)null, Array.Empty<long>(), (long?)null),
            BusinessApplication application => (nameof(BusinessApplication), application.Name, "Aplicación", (long?)null, Array.Empty<long>(), (long?)null),
            TechnicalPlatform platform => (nameof(TechnicalPlatform), platform.Name, "Plataforma Técnica", (long?)null, Array.Empty<long>(), (long?)null),
            TechnicalConnection connection => (nameof(TechnicalConnection), connection.Name, "Conexión Técnica", (long?)null, Array.Empty<long>(), (long?)null),
            Connector connector => (nameof(Connector), connector.Name, "Conector", (long?)null, Array.Empty<long>(), (long?)null),
            AgileTribe tribe => (nameof(AgileTribe), tribe.Name, "Tribe", (long?)null, Array.Empty<long>(), (long?)null),
            AgileSquad squad => (nameof(AgileSquad), squad.Name, "Squad", (long?)null, Array.Empty<long>(), (long?)null),
            AgileChapter chapter => (nameof(AgileChapter), chapter.Name, "Chapter", (long?)null, Array.Empty<long>(), (long?)null),
            AgileGuild guild => (nameof(AgileGuild), guild.Name, "Guild", (long?)null, Array.Empty<long>(), (long?)null),
            AgileRole role => (nameof(AgileRole), role.Name, "Rol Agile", (long?)null, Array.Empty<long>(), (long?)null),
            AgileStructureRoleConfiguration configuration => (nameof(AgileStructureRoleConfiguration),
                await AgileCatalogNotice.ConfigurationNameAsync(db, configuration, ct), "configuración de Rol Agile", (long?)null, Array.Empty<long>(), (long?)null),
            AccessGovernancePolicy policy => (nameof(AccessGovernancePolicy), policy.Name, "Política de Acceso", (long?)null, Array.Empty<long>(), (long?)null),
            SoDRule rule => (nameof(SoDRule), rule.Name, "Regla de segregación de funciones", (long?)null, Array.Empty<long>(), (long?)null),
            AccessPolicyException exception => (nameof(AccessPolicyException), "Excepción de acceso " + exception.PublicId.ToString("D"),
                "Excepción de Acceso", (long?)null, Array.Empty<long>(), (long?)null),
            CertificationCampaign campaign => (nameof(CertificationCampaign), campaign.Name, "Campaña de Certificación", (long?)null, Array.Empty<long>(), (long?)null),
            SecurityMatrix matrix => (nameof(SecurityMatrix), matrix.Name, "Matriz de Seguridad", (long?)null, Array.Empty<long>(), (long?)null),
            MatrixGroup group => (nameof(MatrixGroup), group.Name, "Grupo de Matrices", (long?)null, Array.Empty<long>(), (long?)null),
            MatrixTemplate template => (nameof(MatrixTemplate), template.Name, "Plantilla de Matriz", (long?)null, Array.Empty<long>(), (long?)null),
            ReportDefinition report => (nameof(ReportDefinition), report.Name, "Definición de Reporte", (long?)null, Array.Empty<long>(), (long?)null),
            ScheduledJob job => (nameof(ScheduledJob), job.Name, "Proceso Programado", (long?)null, Array.Empty<long>(), (long?)null),
            AccessDeviation deviation => (nameof(AccessDeviation), deviation.DeviationNumber, "Desvío de Acceso", (long?)null, Array.Empty<long>(), (long?)null),
            _ => throw new InvalidOperationException("La entidad no corresponde a un catálogo formal notificable.")
        };
        if (accountPlan) label = "Cuentas lógicas de Identidad";
        var context = new AppliedContext(type, entity.Id, entity.PublicId, name, label, actions, people.Distinct().ToArray(),
            DateTimeOffset.UtcNow, unitId, positionIds, responsibilityChanged, previousResponsibleId, responsible,
            RetirementRecipientIds: retirementRecipientIds, ProcessOnly: processOnly, ActionEntityType: accountPlan ? nameof(Account) : null,
            ContextualRecipients: contextualRecipients, Temporal: temporalAction is not null, AccountCount: accountCount,
            AccountFinalOnly: accountFinalOnly,
            Accounts: accounts,
            FactTitle: factTitle ?? (temporalAction is not null || processOnly || accountPlan ? null
                : await FactTitleAsync(db, entity, type, label, name, actions, relationship, ct)),
            ActionLabels: temporalAction is not null ? [temporalAction] : appliedActionLabel is not null ? [appliedActionLabel] : noticeActions?.Select(action => ModelBusinessActionCatalog.Find(action.EntityType, action.OperationType)?.OperationLabel
                ?? throw new InvalidOperationException("El comando no conserva las operaciones de negocio que se están notificando.")).Distinct().ToArray());
        ExecutionQueueItem? task = null;
        if (taskId.HasValue)
        {
            task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId.Value]).AsNoTracking().SingleAsync(ct);
            var expected = relationship switch
            {
                null => (Type: type, Id: entity.Id),
                PositionLaborRole link when entity is Position position && link.PositionId == position.Id => (Type: nameof(PositionLaborRole), Id: link.Id),
                OrganizationUnitPositionLaborRole link when entity is OrganizationUnitPosition pair && link.OrganizationUnitPositionId == pair.Id
                    => (Type: nameof(OrganizationUnitPositionLaborRole), Id: link.Id),
                PersonAdditionalLaborRoleAssignment link when entity is Person person && link.PersonId == person.Id
                    => (Type: nameof(PersonAdditionalLaborRoleAssignment), Id: link.Id),
                PersonAgileRoleAssignment link when entity is Person person && link.PersonId == person.Id
                    => (Type: nameof(PersonAgileRoleAssignment), Id: link.Id),
                BusinessApplicationConnector link when entity is BusinessApplication application && link.BusinessApplicationId == application.Id
                    => (Type: nameof(BusinessApplicationConnector), Id: link.Id),
                _ => throw new InvalidOperationException("La relación no pertenece al catálogo formal que se está notificando.")
            };
            if (scopeTaskIds is { Count: > 0 })
            {
                if (entity is not Person || !scopeTaskIds.Contains(task.Id))
                    throw new InvalidOperationException("El alcance conjunto no corresponde al cambio de Identidad.");
                var roots = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, scopeTaskIds.ToArray()).AsNoTracking().ToArrayAsync(ct);
                if (roots.Length != scopeTaskIds.Distinct().Count() || roots.Any(root =>
                    !(root.RequestSource == PersonDefinitionContinuation.Source && ContinuationEntityTypes.Contains(root.EntityType, StringComparer.Ordinal)
                        && IsPersonContinuation(root, entity.Id))
                    && !(roots.Length == 1 && IsAppliedPersonReconciliation(root, entity.Id))))
                    throw new InvalidOperationException("Las continuaciones no conservan el alcance de la Identidad.");
                context = context with { ScopeRootIds = roots.Select(root => root.Id).ToArray(), OperationId = task.PublicId };
            }
            else if (temporalAction is not null ? !TemporalCatalogNotice.Matches(task, expected.Type, expected.Id)
                : (task.EntityType != expected.Type || task.EntityId != expected.Id)
                && !(processOnly && entity is Account account && await IsAccountSynchronizationAsync(db, task, account, ct)))
                throw new InvalidOperationException("La tarea no corresponde al cambio formal aplicado.");
            context = context with { RequesterId = task.RequestedBySysUserId,
                ControlRecipients = await RecipientsAsync(db, context, task.RequestedBySysUserId, ct) };
            foreach (var rootId in context.ScopeRootIds ?? [task.Id])
            {
                var snapshot = db.AccessChangeEntitySnapshots.Local.FirstOrDefault(row => row.ExecutionQueueItemId == rootId)
                    ?? await db.AccessChangeEntitySnapshots.SingleOrDefaultAsync(row => row.ExecutionQueueItemId == rootId, ct);
                if (snapshot is null)
                {
                    var appliedPersonDeactivation = entity is Person person && person.EmploymentStatus is not ("Active" or "Activo")
                        && task.EntityType == nameof(Person) && task.EntityId == person.Id
                        && task.JobType == ExecutionQueueTypes.AgilePersonLifecycle && task.Status == ExecutionQueueStatuses.Running
                        && task.OperationType == ExecutionOperationTypes.Deactivate && actions.SequenceEqual([ExecutionOperationTypes.Deactivate]);
                    if (context.ScopeRootIds is null && !processOnly && !appliedPersonDeactivation && temporalAction is null && !CatalogModelNotice.IsBrief(type))
                        throw new InvalidOperationException("El cambio no conserva su fotografía.");
                    var root = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [rootId]).AsNoTracking().SingleAsync(ct);
                    // La causa compuesta sigue completa en la cola y su checkpoint.
                    // Este contexto temporal no autoriza una modificación del modelo.
                    snapshot = new AccessChangeEntitySnapshot { ExecutionQueueItemId = rootId,
                        EntityType = temporalAction is not null ? nameof(TemporalCatalogNotice) : root.EntityType,
                        EntityId = root.EntityId!.Value, BeforeJson = "{}", AfterJson = "{}",
                        AppliedAt = context.AppliedAt, Status = AccessChangeSnapshotStatuses.Applied };
                    db.AccessChangeEntitySnapshots.Add(snapshot);
                }
                if (Read(snapshot.ApplicationCheckpointJson) is not null) return;
                // No escribir el payload de cola: su heartbeat usa otra conexión.
                var checkpoint = string.IsNullOrWhiteSpace(snapshot.ApplicationCheckpointJson) ? new JsonObject()
                    : JsonNode.Parse(snapshot.ApplicationCheckpointJson)!.AsObject();
                checkpoint[ContextKey] = JsonSerializer.SerializeToNode(context);
                snapshot.ApplicationCheckpointJson = checkpoint.ToJsonString();
            }
        }
        if (request is not null)
        {
            var matches = relationship switch
            {
                null => request.EntityType == type && request.EntityId == entity.Id,
                BusinessApplicationConnector link when entity is BusinessApplication application => link.BusinessApplicationId == application.Id
                    && request.EntityType == nameof(BusinessApplicationConnector) && request.EntityId == link.Id
                    && request.OperationType == ExecutionOperationTypes.Delete,
                _ => false
            };
            if (!matches || task is not null || context.People.Length != 0 || processOnly || accountPlan)
                throw new InvalidOperationException("La solicitud no corresponde al cambio de catálogo aplicado.");
        }
        var operationId = request?.PublicId ?? task?.PublicId ?? Guid.NewGuid();
        var requester = request?.RequestedBySysUserId ?? task?.RequestedBySysUserId;
        if (task is null && request is null)
        {
            requester = db.CurrentActorId;
            if (!requester.HasValue && db.CurrentAuditActor?.SysUserPublicId is { } publicActor)
                requester = await db.SysUsers.Where(user => user.PublicId == publicActor).Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);
        }
        if (task is null || context.People.Length > 0 && !context.AccountFinalOnly)
            await PublishAsync(db, context, operationId, task?.PublicId, requester,
                context.People.Length > 0 ? "started" : "applied", "Completed", false, context.AppliedAt, ct,
                publicContext: task is null ? await NotificationCatalogContext.CaptureAsync(db, entity, name, actions, requester,
                    beforeValues, ct, request, afterValues) : null);
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<bool> OwnsTaskAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
        => (EntityTypes.Contains(task.EntityType, StringComparer.Ordinal) || ContinuationEntityTypes.Contains(task.EntityType, StringComparer.Ordinal)
                || TemporalCatalogNotice.IsTask(task))
            && await ReadAsync(db, task.Id, ct) is not null;

    internal static async Task PublishChangesAsync(SataxisDbContext db, IEnumerable<ExecutionQueueItem> tasks, CancellationToken ct)
    {
        var changed = tasks.ToArray();
        var accountOrigins = await OrganizationalNoticeService.ReadAccountPreparationOriginsAsync(db, changed, ct);
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, changed.Concat(accountOrigins).ToArray(), ct);
        foreach (var task in ancestors.Values.Where(task => !task.IsDeleted && (EntityTypes.Contains(task.EntityType, StringComparer.Ordinal)
                     || ContinuationEntityTypes.Contains(task.EntityType, StringComparer.Ordinal) || TemporalCatalogNotice.IsTask(task))).OrderBy(task => task.Id))
        {
            var context = await ReadAsync(db, task.Id, ct);
            if (context is null) continue;
            if (db.DeferOrganizationalResults)
            {
                db.DeferredOrganizationalResultTasks.Add(task.PublicId);
                continue;
            }
            var operationId = context.OperationId ?? task.PublicId;
            var key = CatalogModelNotice.Key(operationId);
            if (db.NotificationOccurrences.Local.Any(notice => notice.EventKey == key)
                || await db.NotificationOccurrences.AnyAsync(notice => notice.EventKey == key, ct)) continue;
            // Serializar también la decisión de que todavía falta trabajo. Si dos
            // hijos leen simultáneamente el estado anterior del otro, ambos pueden
            // terminar sin publicar el único final que corresponde a su raíz.
            if (db.Database.CurrentTransaction is not null)
                await RegistrationSqlLock.AcquireAsync(db, "SATAxis.CatalogResultNotice:" + operationId.ToString("D"), ct);
            var scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, task, context.People, ct, context.ScopeRootIds);
            if (scope.Outcome == ExecutionQueueStatuses.Completed && context.RetirementRecipientIds is { Length: > 0 } retirements
                && await HasPendingRetirementsAsync(db, retirements, ct))
                scope = scope with { Pending = true };
            if (scope.Pending || !await OperationFinalNotice.CanPublishAsync(db, operationId, scope.Outcome, scope.Warnings, ct)) continue;
            var phase = scope.Outcome == "Completed" ? "applied" : $"result:{scope.Outcome}:1";
            await PublishAsync(db, context, operationId, operationId, context.RequesterId ?? task.RequestedBySysUserId,
                phase, scope.Outcome, scope.Warnings, DateTimeOffset.UtcNow, ct, scope.AccessSummary, metrics: scope.Metrics,
                resolutions: scope.Resolutions);
            var eventKey = $"{CatalogModelNotice.Prefix}{operationId:D}:{phase}";
            var evidence = db.NotificationOccurrences.Local.FirstOrDefault(notice => notice.EventKey == eventKey)
                ?? await db.NotificationOccurrences.AsNoTracking().SingleAsync(notice => notice.EventKey == eventKey, ct);
            await NotificationFollowUpPersistence.GovernedResultAsync(db, evidence, scope.Outcome, ct);
        }
    }

    private static AppliedContext? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || !json.Contains('"' + ContextKey + '"', StringComparison.Ordinal)) return null;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty(ContextKey, out var value)
            ? value.Deserialize<AppliedContext>() ?? throw new InvalidOperationException("El contexto del cambio formal está incompleto.") : null;
    }

    private static bool IsPersonContinuation(ExecutionQueueItem task, long personId)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        return payload.RootElement.TryGetProperty("personIds", out var people)
            && people.ValueKind == JsonValueKind.Array && people.GetArrayLength() == 1
            && people[0].TryGetInt64(out var id) && id == personId;
    }

    private static async Task<bool> IsAccountSynchronizationAsync(SataxisDbContext db, ExecutionQueueItem task, Account account, CancellationToken ct)
    {
        if (task.EntityType != nameof(Person) || task.EntityId != account.PersonId
            || task.RequestSource != ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource) return false;
        var scope = (await ModelReconciliationCheckpointReader.ReadAsync(db, task, ct))?.PersonScopes.GetValueOrDefault(account.PersonId!.Value);
        return scope?.AccountIds is { Count: 1 } accounts && accounts.Contains(account.Id)
            && scope.SynchronizationTargets is { Count: > 0 } targets && targets.All(target => target.AccountId == account.Id);
    }

    private static bool IsAppliedPersonReconciliation(ExecutionQueueItem task, long personId)
    {
        if (task.RequestSource != ApplicationConnectorAccountRecipientAccessService.DirectScopedReconciliationSource
            || task.EntityType != nameof(Person) || task.EntityId != personId
            || task.JobType != ExecutionQueueTypes.AccessModelReconciliation
            || task.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed)) return false;
        var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
        return scope is { PopulationResolved: true } && scope.EntityType == nameof(Person) && scope.EntityId == personId
            && scope.PersonScopes.Count == 1 && scope.PersonScopes.ContainsKey(personId);
    }

    private static async Task<bool> HasPendingRetirementsAsync(SataxisDbContext db, long[] ids, CancellationToken ct)
    {
        var pending = (await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AsNoTracking()
            .Where(row => ids.Contains(row.Id) && !row.IsDeleted && row.Status == RecipientRetirementSnapshot.Retiring)
            .Select(row => row.Id).ToArrayAsync(ct)).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<ApplicationConnectorAccountRecipient>().Where(entry => ids.Contains(entry.Entity.Id)))
            if (entry.State == EntityState.Deleted || entry.Entity.IsDeleted || entry.Entity.Status != RecipientRetirementSnapshot.Retiring)
                pending.Remove(entry.Entity.Id);
            else pending.Add(entry.Entity.Id);
        return pending.Count > 0;
    }

    private static async Task<AppliedContext?> ReadAsync(SataxisDbContext db, long taskId, CancellationToken ct)
    {
        var local = db.AccessChangeEntitySnapshots.Local.FirstOrDefault(row => row.ExecutionQueueItemId == taskId);
        return Read(local is not null ? local.ApplicationCheckpointJson
            : await db.AccessChangeEntitySnapshots.AsNoTracking().Where(row => row.ExecutionQueueItemId == taskId)
                .Select(row => row.ApplicationCheckpointJson).SingleOrDefaultAsync(ct));
    }

    private static async Task<string> PairNameAsync(SataxisDbContext db, OrganizationUnitPosition pair, CancellationToken ct)
    {
        var unit = await db.OrganizationUnits.IgnoreQueryFilters().Where(row => row.Id == pair.OrganizationUnitId).Select(row => row.Name).SingleAsync(ct);
        var position = await db.Positions.IgnoreQueryFilters().Where(row => row.Id == pair.PositionId).Select(row => row.Name).SingleAsync(ct);
        return unit + " / " + position;
    }

    private static async Task<Dictionary<long, string>> RecipientsAsync(SataxisDbContext db, AppliedContext context,
        long? requester, CancellationToken ct)
    {
        if (CatalogModelNotice.IsBrief(context.ResourceType) && context.ContextualRecipients is { } briefRecipients) return briefRecipients;
        var reasons = new Dictionary<long, HashSet<string>>();
        void Add(long id, string reason)
        {
            if (!reasons.TryGetValue(id, out var values)) reasons[id] = values = new(StringComparer.Ordinal);
            values.Add(reason);
        }
        if (requester.HasValue) Add(requester.Value, "Solicitante del cambio");
        if (context.ContextualRecipients is { } capturedRecipients)
            foreach (var recipient in capturedRecipients)
                foreach (var reason in recipient.Value.Split("; ", StringSplitOptions.RemoveEmptyEntries)) Add(recipient.Key, reason);
        var owners = new List<(long PersonId, string Reason)>();
        if (context.ResponsibilityChanged)
        {
            if (context.PreviousResponsibleId.HasValue) owners.Add((context.PreviousResponsibleId.Value, "Responsable anterior de " + context.Label));
            if (context.AppliedResponsibleId.HasValue) owners.Add((context.AppliedResponsibleId.Value, "Nuevo responsable de " + context.Label));
        }
        if (context.UnitId.HasValue && !(context.ResponsibilityChanged && context.ResourceType == nameof(OrganizationUnit)))
        {
            var unit = await db.OrganizationUnits.IgnoreQueryFilters().Where(unit => unit.Id == context.UnitId)
                .Select(unit => new { unit.Name, unit.ResponsiblePersonId }).SingleOrDefaultAsync(ct);
            if (unit?.ResponsiblePersonId is { } owner) owners.Add((owner, "Responsable de Unidad Organizativa: " + unit.Name));
        }
        var positions = context.ResponsibilityChanged && context.ResourceType == nameof(Position) ? [] : context.PositionIds;
        foreach (var position in await db.Positions.IgnoreQueryFilters().Where(position => positions.Contains(position.Id) && position.ResponsiblePersonId.HasValue)
                     .Select(position => new { position.Name, PersonId = position.ResponsiblePersonId!.Value }).ToArrayAsync(ct))
            owners.Add((position.PersonId, "Responsable de Posición Laboral: " + position.Name));
        var personIds = owners.Select(owner => owner.PersonId).Distinct().ToArray();
        var publisher = new NotificationPublisher(db);
        foreach (var personId in personIds)
            foreach (var user in await publisher.UsersForPersonAsync(personId, ct))
                foreach (var owner in owners.Where(owner => owner.PersonId == personId)) Add(user, owner.Reason);
        return reasons.ToDictionary(pair => pair.Key, pair => string.Join("; ", pair.Value));
    }

    private static async Task PublishAsync(SataxisDbContext db, AppliedContext context, Guid operationId, Guid? executionId,
        long? requester, string phase, string outcome, bool warnings, DateTimeOffset at, CancellationToken ct, string accessSummary = "", string? publicContext = null,
        IReadOnlyList<SATAxis.Application.Notifications.NotificationMetricGroupDto>? metrics = null,
        IReadOnlyList<SATAxis.Application.Notifications.NotificationAccessResolutionDto>? resolutions = null)
    {
        var started = phase == "started";
        var recipients = await RecipientsAsync(db, context, requester, ct);
        var actionEntity = context.ActionEntityType ?? (context.ResourceType == nameof(OrganizationUnitPosition) ? nameof(OrganizationUnit) : context.ResourceType);
        var actions = string.Join(", ", context.ActionLabels ?? context.Operations.Select(operation => ModelBusinessActionCatalog.Find(actionEntity, operation)?.OperationLabel
            ?? throw new InvalidOperationException("La operación formal notificada no pertenece al catálogo de negocio.")).ToArray());
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            ContextJson = NotificationResultMetricsStorage.Capture(publicContext, metrics, resolutions, $"Operaciones aplicadas: {actions}. " + AccountSummary(context.Accounts)),
            EventKey = $"{CatalogModelNotice.Prefix}{operationId:D}:{phase}", Kind = started ? CatalogModelNotice.StartedKind : CatalogModelNotice.Kind,
            SourceType = CatalogModelNotice.SourceType, SourceId = operationId, ExecutionId = executionId, OccurredAt = at,
            Title = context.ActionEntityType == nameof(Account)
                ? NotificationEventTitles.AccountPlan(context.Operations.Contains(ExecutionOperationTypes.Create, StringComparer.Ordinal),
                    context.AccountCount, context.AccountFinalOnly, started, context.People.Length > 0, outcome, warnings)
                : context.Temporal ? NotificationEventTitles.Temporal(context.FactTitle ?? context.ActionLabels?.FirstOrDefault() ?? "Transición de vigencia",
                    started, context.People.Length > 0, outcome, warnings)
                : context.ProcessOnly ? NotificationEventTitles.Synchronization(context.ResourceType == nameof(Account),
                    started, context.People.Length > 0, outcome, warnings)
                : NotificationEventTitles.Change(context.FactTitle ?? NotificationEventTitles.ModelFact(context.ResourceType, context.Label, context.Name, context.Operations),
                    started, context.People.Length > 0, outcome, warnings),
            Summary = context.AccountFinalOnly ? AccountPreparationSummary(context, outcome, warnings)
                : NotificationProcessText.ForChange(context.ResourceType, context.Operations.FirstOrDefault(), context.Name,
                    started, outcome, warnings, applied: !context.ProcessOnly),
            Severity = started ? "Information" : outcome == "Failed" ? "Error" : outcome != "Completed" || warnings ? "Warning" : "Success",
            ResourceType = context.ResourceType, ResourceId = context.ResourceId, Reference = context.Name[..Math.Min(context.Name.Length, 512)], PermissionModule = "access-change-tasks"
        }, recipients.Keys, "Participante del cambio", ct, recipients);
    }

    private static string AccountPreparationSummary(AppliedContext context, string outcome, bool warnings)
    {
        var created = context.Operations.Contains(ExecutionOperationTypes.Create, StringComparer.Ordinal);
        var plural = context.AccountCount > 1;
        var fact = plural ? $"Las Cuentas lógicas quedaron {(created ? "creadas" : "vinculadas")} en SATAxis."
            : $"La Cuenta lógica quedó {(created ? "creada" : "vinculada")} en SATAxis.";
        var check = outcome switch
        {
            ExecutionQueueStatuses.Failed => "No se pudo completar la comprobación de identidad externa. Consultá el trabajo de comprobación para revisar el diagnóstico; el resultado no acredita efectos externos correctos.",
            ExecutionQueueStatuses.Rejected => "La comprobación de identidad externa terminó con rechazos.",
            ExecutionQueueStatuses.Cancelled => "La comprobación de identidad externa terminó con cancelaciones; no acredita una reversión de efectos externos.",
            _ => warnings ? "La comprobación de identidad externa terminó con advertencias." : "La comprobación de identidad externa finalizó."
        };
        return fact + " " + check;
    }

}
