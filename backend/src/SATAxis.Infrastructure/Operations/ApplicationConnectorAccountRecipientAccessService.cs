using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService : IApplicationConnectorAccountRecipientAccessService, IAccountModelService
{
    private sealed record InternalSaveApplicationConnectorAccountRecipientAccessRequest(
        long AccountId,
        IReadOnlyList<long> BusinessApplicationConnectorIds,
        string Reason,
        string SelectionSource,
        long? AccessDeviationId = null,
        string? ResolutionNotes = null,
        bool PrepareOnly = false,
        OperationReasonContext? InternalReason = null
    );

    internal static readonly string[] ActiveEntityStatuses = ["", "Active", "Activo", "Approved", "Aprobado"];

    internal static bool IsActiveEntityStatus(string status) => ActiveEntityStatuses.Contains(status);
    private static readonly string[] ActiveTaskStatuses =
    [
        AccessRemediationStatuses.Created,
        AccessRemediationStatuses.PendingApproval,
        AccessRemediationStatuses.Approved,
        AccessRemediationStatuses.PendingExecution,
        AccessRemediationStatuses.Running,
        AccessRemediationStatuses.VerificationPending
    ];
    private static readonly string[] ActiveQueueStatuses =
    [
        ExecutionQueueStatuses.Queued,
        ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Retry,
        ExecutionQueueStatuses.Paused
    ];
    private static readonly string[] ActiveRecipientAccountDeviationStatuses =
    [
        AccessDeviationStatuses.Open,
        AccessDeviationStatuses.InReview,
        AccessDeviationStatuses.PendingRemediation
    ];
    private static readonly string[] RecipientAccountDeviationTypes =
    [
        AccessDeviationTypes.MissingRecipientAccount,
        AccessDeviationTypes.AmbiguousRecipientAccount
    ];

    private readonly ICurrentSysUserService? _requester;
    private readonly SataxisDbContext _db;
    private readonly IEffectiveAccessCalculationService _effectiveAccess;
    private readonly IAccessGovernancePolicyService _governancePolicies;
    private readonly IAuditWriter _audit;
    private readonly IExecutionQueueService? _executionQueue;
    private readonly TechnicalAccessAssignmentStateService _assignmentState;
    private readonly AutomaticAccessRemediationDispatcher _automaticRemediation;
    private readonly IAccessChangeTaskApplicationService? _modelTasks;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly ISoDActivationGuard _sodActivationGuard;
    private readonly IConfigurationSecretProtector? _secrets;

    private sealed record ExpectedPhysicalTarget(
        string TargetKind,
        long TargetId,
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> AssignmentSources,
        TechnicalRoleResolution? RoleResolution = null,
        TechnicalRoleResolvedTarget? ResolvedRoleTarget = null
    );

    private sealed record ExpectedPhysicalAccessPlan(
        IReadOnlyDictionary<long, ExpectedPhysicalTarget> Roles,
        IReadOnlyDictionary<long, ExpectedPhysicalTarget> Permissions
    )
    {
        public bool HasTargets => Roles.Count > 0 || Permissions.Count > 0;
    }

    private sealed record PlannedTechnicalOperation(
        Connector Connector,
        string SnapshotJson,
        string SnapshotHash,
        bool CanExecute
    );

    private sealed record PermissionReconciliationTarget(
        long PermissionId,
        long BusinessApplicationId,
        long ConnectorId,
        Guid BusinessApplicationPublicId,
        Guid ConnectorPublicId
    );

    public ApplicationConnectorAccountRecipientAccessService(
        SataxisDbContext db,
        IEffectiveAccessCalculationService effectiveAccess,
        IAccessGovernancePolicyService governancePolicies,
        IAuditWriter audit,
        IExecutionQueueService? executionQueue = null,
        TechnicalAccessAssignmentStateService? assignmentState = null,
        IAccessChangeTaskApplicationService? modelTasks = null,
        ISoDActivationGuard? sodActivationGuard = null,
        ICurrentSysUserService? requester = null,
        IConfigurationSecretProtector? secrets = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _requester = requester;
        _db = db;
        _effectiveAccess = effectiveAccess;
        _governancePolicies = governancePolicies;
        _audit = audit;
        _sodActivationGuard = sodActivationGuard ?? new SoDActivationGuard(db);
        _executionQueue = executionQueue;
        _assignmentState = assignmentState ?? new TechnicalAccessAssignmentStateService(db);
        _automaticRemediation = new AutomaticAccessRemediationDispatcher(db, audit, executionQueue);
        _modelTasks = modelTasks;
        _secrets = secrets;
        _permissions = permissions;
    }

    public async Task<UseCaseResponse> GetAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var internalPersonId = await ResolvePersonIdAsync(personId, cancellationToken);
        return internalPersonId.HasValue
            ? await GetByInternalIdAsync(internalPersonId.Value, cancellationToken)
            : UseCaseResponse.NotFound("No se encontró la Identidad.");
    }

    public async Task<UseCaseResponse> GetByInternalIdAsync(
        long internalPersonId,
        CancellationToken cancellationToken = default
    )
    {
        var personId = internalPersonId;
        if (!await _db.Persons.AsNoTracking().AnyAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken))
        {
            return UseCaseResponse.NotFound("No se encontró la Identidad.");
        }

        var workspace = await BuildWorkspaceAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        return UseCaseResponse.Ok(workspace with
        {
            PreparationTargets = await ReadAccountPreparationTargetsAsync(personId, cancellationToken)
        });
    }

    public async Task<UseCaseResponse> UpdateAccountAsync(
        Guid personId,
        Guid accountId,
        PutAccountRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await ResolveAccountIdsAsync(personId, accountId, cancellationToken);
        return ids is null
            ? UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.")
            : await UpdateAccountByInternalIdsAsync(ids.Value.PersonId, ids.Value.AccountId, request, cancellationToken);
    }


    public Task<UseCaseResponse> AddConnectorAsync(Guid personId, Guid accountId,
        AddPersonAccountConnectorRequest request, CancellationToken cancellationToken = default)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var account = await _db.Accounts.SingleOrDefaultAsync(x => x.PublicId == accountId && !x.IsDeleted
                && x.Person != null && x.Person.PublicId == personId && !x.Person.IsDeleted, ct);
            if (account is null) return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
            var model = AccountModelRequest(account, request.Reason);
            model.AddedConnectorIds = [request.ConnectorId];
            return await SaveAccountModelCoreAsync(account, model, null, ct);
        }, cancellationToken);
    private async Task<UseCaseResponse> ApplyRecipientAssignmentsAsync(
        long personId,
        InternalSaveApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default,
        long? modelTaskId = null,
        bool applyingModel = false
    )
    {
        if (request.AccountId <= 0
            || request.BusinessApplicationConnectorIds is null
            || request.BusinessApplicationConnectorIds.Count == 0
            || request.BusinessApplicationConnectorIds.Any(x => x <= 0))
        {
            return UseCaseResponse.BadRequest("Debe seleccionar una Cuenta y al menos una vinculación Aplicación-Conector válida.");
        }

        var requestedConnectorIds = request.BusinessApplicationConnectorIds.Distinct().ToArray();
        var reasonContext = request.InternalReason ?? await AccountReasonContextAsync(modelTaskId, request.Reason, cancellationToken);

        var person = await _db.Persons.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Identidad.");
        }

        var account = await _db.Accounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == request.AccountId && !x.IsDeleted && x.PersonId == personId, cancellationToken);
        if (account is null)
        {
            return UseCaseResponse.BadRequest("La Cuenta no pertenece a la Identidad indicada.");
        }
        if (await ValidateAccountMutationAsync(account.Id, cancellationToken, modelTaskId, applyingModel) is { } blocked)
        {
            return blocked;
        }
        if (!ActiveEntityStatuses.Contains(account.Status))
        {
            return UseCaseResponse.Conflict("La Cuenta debe estar activa para definirla como receptora.");
        }

        var targets = await (
            from relation in _db.BusinessApplicationConnectors.IgnoreQueryFilters()
            join application in _db.BusinessApplications.IgnoreQueryFilters() on relation.BusinessApplicationId equals application.Id
            join connector in _db.Connectors.IgnoreQueryFilters() on relation.ConnectorId equals connector.Id
            where requestedConnectorIds.Contains(relation.Id)
                  && !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                  && application.Status == "Active"
                  && ActiveEntityStatuses.Contains(connector.Status)
            select new { Relation = relation, Application = application, Connector = connector })
            .ToListAsync(cancellationToken);
        if (targets.Count != requestedConnectorIds.Length)
        {
            return UseCaseResponse.BadRequest("Una o más vinculaciones Aplicación-Conector no existen o no están activas.");
        }
        if (targets.Any(x => x.Connector.TechnicalConnection.TechnicalPlatformId != account.TechnicalPlatformId))
        {
            return UseCaseResponse.BadRequest("Todos los Conectores seleccionados deben pertenecer a la Plataforma Técnica de la Cuenta.");
        }
        if (!request.PrepareOnly)
        {
            var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
            if (calculation is null)
            {
                return UseCaseResponse.BadRequest("No se pudo calcular el acceso esperado de la Identidad.");
            }
            foreach (var target in targets)
            {
                if (request.AccessDeviationId.HasValue && await HasPendingLogicalAccountCauseAsync(personId, target.Relation.Id, cancellationToken))
                    continue;
                if (!(await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, target.Application.Id,
                    account.TechnicalPlatformId, target.Connector.Id, account.Id,
                    TechnicalPermissionOperationTypes.Grant, cancellationToken)).HasTargets)
                {
                    return UseCaseResponse.BadRequest($"La Identidad no tiene objetivos físicos esperados para {target.Application.Name} mediante el Conector {target.Connector.Name}.");
                }
            }
        }

        try
        {
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                // Las validaciones previas no protegen la titularidad entre lectura y escritura.
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(account), ct);
                if (!await _db.Persons.AsNoTracking().AnyAsync(x => x.Id == personId && !x.IsDeleted, ct))
                    throw new InvalidOperationException("La Identidad seleccionada ya no está disponible.");
                if (await ValidateAccountMutationAsync(account.Id, ct, modelTaskId, applyingModel) is not null)
                    throw new InvalidOperationException("La Cuenta tiene un cambio pendiente que impide seleccionar receptores.");
                foreach (var target in targets)
                {
                    await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(target.Relation), ct);
                    await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(target.Application), ct);
                    await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(target.Connector), ct);
                }
                var savedLinks = new List<ApplicationConnectorAccountRecipient>();
                var existingLinks = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                    .Include(x => x.AccountTechnicalConnection)
                    .Include(x => x.BusinessApplicationConnector)
                    .Where(x => !x.IsDeleted && x.PersonId == personId && requestedConnectorIds.Contains(x.BusinessApplicationConnectorId))
                    .ToListAsync(ct);
                var existingLinksByConnector = existingLinks
                    .GroupBy(x => x.BusinessApplicationConnectorId)
                    .ToDictionary(x => x.Key, x => x.First());
                if (existingLinks.Any(x => x.Status == RecipientRetirementSnapshot.Retiring))
                    throw new InvalidOperationException("La Aplicación tiene un receptor en retiro. No puede sustituirse ni reactivarse hasta finalizar sus revocaciones.");

                foreach (var target in targets)
                {
                    await EnsureNoOtherPolicyReceiverAsync(
                        personId,
                        target.Relation.Id,
                        existingLinksByConnector.GetValueOrDefault(target.Relation.Id)?.Id,
                        ct);
                }

                foreach (var target in targets)
                {
                    var accountTechnicalConnection = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(x => !x.IsDeleted && x.AccountId == account.Id && x.ConnectorId == target.Connector.Id, ct);
                    if ((request.PrepareOnly || request.AccessDeviationId.HasValue) && accountTechnicalConnection is not null
                        && (accountTechnicalConnection.TechnicalConnectionId != target.Connector.TechnicalConnectionId
                            || accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict))
                    {
                        throw new InvalidOperationException("La Cuenta conserva una identidad incompatible o en conflicto para ese Conector.");
                    }
                    if (accountTechnicalConnection is null)
                    {
                        accountTechnicalConnection = new AccountTechnicalConnection
                        {
                            AccountId = account.Id,
                            TechnicalConnectionId = target.Connector.TechnicalConnectionId,
                            ConnectorId = target.Connector.Id,
                            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                            Source = "Manual SATAxis"
                        };
                        _db.AccountTechnicalConnections.Add(accountTechnicalConnection);
                        await _db.SaveChangesAsync(ct);
                    }

                    if (!existingLinksByConnector.TryGetValue(target.Relation.Id, out var saved))
                    {
                        saved = new ApplicationConnectorAccountRecipient
                        {
                            PersonId = personId,
                            BusinessApplicationConnectorId = target.Relation.Id,
                            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
                            Status = "Active",
                            SelectionSource = request.SelectionSource,
                            BusinessApplicationConnector = target.Relation,
                            AccountTechnicalConnection = accountTechnicalConnection
                        };
                        _db.ApplicationConnectorAccountRecipients.Add(saved);
                    }
                    else if (saved.AccountTechnicalConnection.AccountId != account.Id)
                    {
                        throw new InvalidOperationException("La vinculación Aplicación-Conector ya tiene otra Cuenta receptora para la Identidad.");
                    }
                    saved.Status = "Active";
                    saved.SelectionSource = request.SelectionSource;
                    savedLinks.Add(saved);
                }

                var deviationsToClose = request.PrepareOnly ? [] : await _db.AccessDeviations.IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && x.PersonId == personId
                                && x.BusinessApplicationConnectorId.HasValue
                                && requestedConnectorIds.Contains(x.BusinessApplicationConnectorId!.Value)
                                && RecipientAccountDeviationTypes.Contains(x.DeviationType)
                                && ActiveRecipientAccountDeviationStatuses.Contains(x.Status))
                    .ToListAsync(ct);
                if (request.AccessDeviationId.HasValue
                    && deviationsToClose.All(x => x.Id != request.AccessDeviationId.Value))
                {
                    throw new InvalidOperationException("La incidencia de Cuenta receptora ya no se encuentra vigente.");
                }
                foreach (var item in deviationsToClose)
                {
                    item.Status = AccessDeviationStatuses.Closed;
                    item.AccountId = account.Id;
                    item.ResolutionNotes = request.ResolutionNotes ?? (request.AccessDeviationId.HasValue
                        ? request.Reason.Trim()
                        : $"La Cuenta receptora fue seleccionada desde la ficha de la Identidad. Motivo: {request.Reason.Trim()}");
                    item.UpdatedAt = DateTimeOffset.UtcNow;
                }
                await _db.SaveChangesAsync(ct);

                foreach (var saved in savedLinks)
                {
                    await EnsureIdentityResolutionForManualRecipientAsync(person, account, saved,
                        request.Reason.Trim(), reasonContext, modelTaskId, ct);
                    if (!request.PrepareOnly && !await ContinueFormalLogicalAccountAsync(
                            person, account, saved, modelTaskId, request.Reason.Trim(), reasonContext, ct))
                    {
                        var accessOriginId = await AccountAssignmentAccessOriginAsync(modelTaskId, ct);
                        var workScope = await AccountModelWorkScopeAsync(accessOriginId, person.Id, ct);
                        await GenerateTasksAsync(person, account, saved, request.Reason.Trim(), ct,
                            originExecutionQueueItemId: accessOriginId, reconciliationScope: workScope.Affected,
                            removalCandidates: workScope.Removed, reasonContext: reasonContext);
                    }
                }
                await _db.SaveChangesAsync(ct);
                await _audit.WriteOperationReasonAsync(
                    "ApplicationConnectorAccountRecipientAccessSaved", nameof(Account), account.PublicId,
                    null, new { personId, AccountId = account.Id, BusinessApplicationConnectorIds = requestedConnectorIds,
                        request.SelectionSource, request.AccessDeviationId, request.PrepareOnly },
                    request.Reason, reasonContext, ct, module: "IAM", category: "Gobierno de accesos",
                    message: "Receptores Aplicación-Conector actualizados en una única operación");
                foreach (var incident in deviationsToClose)
                    await LogicalAccountRequirementNotice.CaptureAsync(_db, incident, ct);
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (InvalidOperationException ex)
        {
            return UseCaseResponse.Conflict(ex.Message);
        }
        catch (DbUpdateException)
        {
            return UseCaseResponse.Conflict("Otra operación definió una Cuenta receptora para la misma vinculación Aplicación-Conector. Actualice los datos e intente nuevamente.");
        }

        return UseCaseResponse.Ok(await BuildWorkspaceAsync(personId, DateTimeOffset.UtcNow, cancellationToken));
    }

    public async Task<UseCaseResponse> UnlinkAsync(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await ResolveApplicationConnectorAccountRecipientIdsAsync(personId, accountId, businessApplicationId, connectorId, cancellationToken, includeRetired: true);
        return ids is null
            ? UseCaseResponse.NotFound("No se encontró el receptor Aplicación-Conector de la Identidad.")
            : await UnlinkByInternalIdsAsync(ids.Value.PersonId, ids.Value.ApplicationConnectorAccountRecipientId, request, cancellationToken);
    }

    public async Task<UseCaseResponse> UnlinkByInternalIdsAsync(
        long internalPersonId,
        long internalApplicationConnectorAccountRecipientId,
        SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default)
    {
        var context = await (
            from link in _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            join applicationConnector in _db.BusinessApplicationConnectors.IgnoreQueryFilters() on link.BusinessApplicationConnectorId equals applicationConnector.Id
            join accountTechnicalConnection in _db.AccountTechnicalConnections.IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join account in _db.Accounts.IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
            join person in _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending) on link.PersonId equals person.Id
            where link.Id == internalApplicationConnectorAccountRecipientId && !applicationConnector.IsDeleted
                  && !accountTechnicalConnection.IsDeleted && !account.IsDeleted && !person.IsDeleted
                  && person.Id == internalPersonId && account.PersonId == person.Id
            select new { Link = link, ApplicationConnector = applicationConnector,
                AccountTechnicalConnection = accountTechnicalConnection, Account = account, Person = person })
            .FirstOrDefaultAsync(cancellationToken);
        if (context is null || (context.Link.IsDeleted && RecipientRetirementSnapshot.Read(context.Link.RetirementSnapshotJson) is null))
            return UseCaseResponse.NotFound("No se encontró el receptor Aplicación-Conector.");
        if (!context.Link.IsDeleted && context.Link.Status != RecipientRetirementSnapshot.Retiring
            && await ValidateAccountMutationAsync(context.Account.Id, cancellationToken) is { } blocked)
            return blocked;
        try
        {
            if (!context.Link.IsDeleted && context.Link.Status != RecipientRetirementSnapshot.Retiring)
            {
                var response = await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
                {
                    await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                    await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.Account), ct);
                    await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.Link), ct);
                    var model = AccountModelRequest(context.Account, request.Reason);
                    var applicationId = await _db.BusinessApplications.Where(x => x.Id == context.ApplicationConnector.BusinessApplicationId).Select(x => x.PublicId).SingleAsync(ct);
                    var connectorId = await _db.Connectors.Where(x => x.Id == context.ApplicationConnector.ConnectorId).Select(x => x.PublicId).SingleAsync(ct);
                    model.RemovedRecipients = [new(applicationId, connectorId, context.Link.RowVersion)];
                    return await SaveAccountModelCoreAsync(context.Account, model, null, ct);
                }, cancellationToken);
                if (response.Status == UseCaseHttpStatus.Ok && response.Value is AccountModelSaveResponse { Changed: true, Task: null } saved)
                {
                    var currentLink = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AsNoTracking()
                        .SingleAsync(link => link.Id == context.Link.Id, cancellationToken);
                    return UseCaseResponse.Ok(saved with
                    {
                        Retirement = await BuildRetirementResultAsync(currentLink, cancellationToken)
                    });
                }
                return response;
            }
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.Person), ct);
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.Account), ct);
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.AccountTechnicalConnection), ct);
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.ApplicationConnector), ct);
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(context.Link), ct);
                context.Link.BusinessApplicationConnector = context.ApplicationConnector;
                context.Link.AccountTechnicalConnection = context.AccountTechnicalConnection;
                await TryCompleteRetirementAsync(context.Link, context.Account, ct);
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (InvalidOperationException ex) { return UseCaseResponse.Conflict(ex.Message); }
        return UseCaseResponse.Ok(new AccountModelSaveResponse(context.Account.PublicId, true, null,
            await BuildRetirementResultAsync(context.Link, cancellationToken)));
    }

    public async Task<UseCaseResponse> SynchronizeAsync(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await ResolveApplicationConnectorAccountRecipientIdsAsync(personId, accountId, businessApplicationId, connectorId, cancellationToken);
        return ids is null
            ? UseCaseResponse.NotFound("No se encontró el receptor Aplicación-Conector de la Identidad.")
            : await SynchronizeByInternalIdsAsync(ids.Value.PersonId, ids.Value.ApplicationConnectorAccountRecipientId, request, cancellationToken);
    }

    public async Task<UseCaseResponse> SynchronizeByInternalIdsAsync(
        long internalPersonId,
        long internalApplicationConnectorAccountRecipientId,
        SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var personId = internalPersonId;
        var applicationConnectorAccountRecipientId = internalApplicationConnectorAccountRecipientId;
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return UseCaseResponse.BadRequest("Debe indicar el motivo de la sincronización.");
        }

        var context = await (
            from link in _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            join applicationConnector in _db.BusinessApplicationConnectors.IgnoreQueryFilters() on link.BusinessApplicationConnectorId equals applicationConnector.Id
            join accountTechnicalConnection in _db.AccountTechnicalConnections.IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join account in _db.Accounts.IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
            join person in _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending) on link.PersonId equals person.Id
            where link.Id == applicationConnectorAccountRecipientId && !link.IsDeleted && !applicationConnector.IsDeleted
                  && !accountTechnicalConnection.IsDeleted && !account.IsDeleted && !person.IsDeleted
                  && person.Id == personId && account.PersonId == person.Id
            select new { Link = link, ApplicationConnector = applicationConnector, AccountTechnicalConnection = accountTechnicalConnection, Account = account, Person = person })
            .FirstOrDefaultAsync(cancellationToken);
        if (context is null)
        {
            return UseCaseResponse.NotFound("No se encontró el receptor Aplicación-Conector.");
        }
        if (await ValidateAccountMutationAsync(context.Account.Id, cancellationToken) is { } blocked)
        {
            return blocked;
        }
        context.Link.BusinessApplicationConnector = context.ApplicationConnector;
        context.Link.AccountTechnicalConnection = context.AccountTechnicalConnection;
        if (!ActiveEntityStatuses.Contains(context.Account.Status))
        {
            return UseCaseResponse.Conflict("La Cuenta debe estar activa para sincronizar su acceso esperado.");
        }
        if (_executionQueue is null)
        {
            throw new InvalidOperationException("La cola de ejecución no está disponible para solicitar la sincronización física de la Aplicación.");
        }

        AccessRemediationTask? synchronizationTask = null;
        ExecutionQueueItemDto? queueItem = null;
        var alreadyQueued = false;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            synchronizationTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted
                                          && x.ApplicationConnectorAccountRecipientId == context.Link.Id
                                          && x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
                                          && ActiveTaskStatuses.Contains(x.Status), ct);
            if (synchronizationTask is null)
            {
                synchronizationTask = new AccessRemediationTask
                {
                    TaskNumber = $"AAS-{context.Link.Id}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                    RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization",
                    RecommendedAction = "Consultar el acceso físico de la Cuenta y reconciliar la Aplicación",
                    TechnicalPlatformId = context.Account.TechnicalPlatformId,
                    BusinessApplicationId = context.ApplicationConnector.BusinessApplicationId,
                    PersonId = context.Person.Id,
                    AccountId = context.Account.Id,
                    ApplicationConnectorAccountRecipientId = context.Link.Id,
                    ConnectorId = context.ApplicationConnector.ConnectorId,
                    AccountTechnicalConnectionId = context.AccountTechnicalConnection.Id,
                    Status = AccessRemediationStatuses.PendingExecution,
                    Comment = request.Reason.Trim(),
                    Justification = request.Reason.Trim(),
                    OperationReasonContextJson = OperationReasonContextStorage.Write(
                        (await AccountReasonContextAsync(null, request.Reason, ct)) with { Required = true }),
                    RequiredApprovalCount = 0,
                    ApprovalCount = 0,
                    IsAutomatic = true,
                    IsDryRunOnly = false
                };
                synchronizationTask.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
                _db.AccessRemediationTasks.Add(synchronizationTask);
                await _db.SaveChangesAsync(ct);
            }

            var activeQueueStatuses = new[]
            {
                ExecutionQueueStatuses.Queued,
                ExecutionQueueStatuses.Scheduled,
                ExecutionQueueStatuses.Running,
                ExecutionQueueStatuses.Retry,
                ExecutionQueueStatuses.Paused
            };
            alreadyQueued = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted
                               && x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                               && x.EntityType == nameof(AccessRemediationTask)
                               && x.EntityId == synchronizationTask.Id
                               && activeQueueStatuses.Contains(x.Status), ct);
            if (alreadyQueued)
            {
                return;
            }

            queueItem = await _executionQueue.EnqueueAsync(new EnqueueExecutionRequest(
                ExecutionQueueTypes.AccessRemediationExecution,
                QueueName: ExecutionQueueNames.IamAccess,
                PayloadJson: JsonSerializer.Serialize(new
                {
                    accessRemediationTaskId = synchronizationTask.Id,
                    isDryRun = false
                }),
                Priority: "High",
                PriorityWeight: 35,
                RequestSource: "ApplicationConnectorAccountRecipientSynchronization",
                EntityType: nameof(AccessRemediationTask),
                InternalEntityId: synchronizationTask.Id), ct);
        }, cancellationToken, IsolationLevel.Serializable);

        var workspace = await BuildWorkspaceAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        var message = alreadyQueued
            ? "La Aplicación ya tiene una sincronización física activa en el Worker."
            : "La sincronización física fue enviada al Worker. Las diferencias se generarán después de consultar la plataforma.";
        await _audit.WriteCapturedOperationReasonAsync(
            "ApplicationConnectorAccountRecipientSynchronizationQueued",
            nameof(ApplicationConnectorAccountRecipient),
            context.Account.PublicId,
            newValues: new
            {
                personId,
                applicationConnectorAccountRecipientId,
                accessRemediationTaskId = synchronizationTask!.Id,
                executionQueueItemId = queueItem?.Id,
                alreadyQueued
            },
            justification: request.Reason.Trim(),
            required: true,
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Gobierno de accesos",
            message: message);
        return UseCaseResponse.Ok(workspace with
        {
            Synchronization = new ApplicationConnectorAccountRecipientSynchronizationRequestResult(
                synchronizationTask!.PublicId,
                synchronizationTask.TaskNumber,
                queueItem?.PublicId,
                !alreadyQueued,
                message)
        });
    }

    public async Task<ApplicationConnectorAccountRecipientPlatformSynchronizationResult?> CompletePlatformSynchronizationByInternalIdsAsync(
        long internalPersonId,
        long internalApplicationConnectorAccountRecipientId,
        string reason,
        int queriedRoleCount,
        int presentRoleCount,
        int absentRoleCount,
        int queriedPermissionCount,
        int presentPermissionCount,
        int absentPermissionCount,
        CancellationToken cancellationToken = default,
            PolicyAccessReconciliationScope? reconciliationScope = null,
            long? internalOriginExecutionQueueItemId = null,
            OperationReasonContext? operationReasonContext = null
    )
    {
        var personId = internalPersonId;
        var applicationConnectorAccountRecipientId = internalApplicationConnectorAccountRecipientId;
        var context = await (
            from link in _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            join applicationConnector in _db.BusinessApplicationConnectors.IgnoreQueryFilters() on link.BusinessApplicationConnectorId equals applicationConnector.Id
            join accountTechnicalConnection in _db.AccountTechnicalConnections.IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join account in _db.Accounts.IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
            join person in _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending) on link.PersonId equals person.Id
            where link.Id == applicationConnectorAccountRecipientId && !link.IsDeleted && !applicationConnector.IsDeleted
                  && !accountTechnicalConnection.IsDeleted && !account.IsDeleted && !person.IsDeleted
                  && person.Id == personId && account.PersonId == person.Id
            select new { Link = link, ApplicationConnector = applicationConnector, AccountTechnicalConnection = accountTechnicalConnection, Account = account, Person = person })
            .FirstOrDefaultAsync(cancellationToken);
        if (context is null)
        {
            return null;
        }
        context.Link.BusinessApplicationConnector = context.ApplicationConnector;
        context.Link.AccountTechnicalConnection = context.AccountTechnicalConnection;

        var generatedTasks = 0;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var explicitOriginId = await FindExplicitSynchronizationOriginAsync(internalOriginExecutionQueueItemId, ct);
            var affected = reconciliationScope is null ? null
                : await ResolveReconciliationScopeAsync(reconciliationScope, null, ct);
            var removed = reconciliationScope is null ? null : reconciliationScope.ReconcileRemovedTargets ? affected
                : await ResolveReconciliationScopeAsync(new(reconciliationScope.RemovedRequestedTechnicalRoleIds ?? [],
                    reconciliationScope.RemovedTechnicalRoleIds ?? [], reconciliationScope.RemovedTechnicalPermissionIds ?? []), null, ct);
            if (removed is not null)
            {
                // La sincronización ya consultó estos destinos. Sólo la presencia confirmada
                // puede producir una revocación; el delta del modelo no prueba presencia.
                var removableRoleIds = removed.RoleIds;
                var removablePermissionIds = removed.PermissionIds;
                removed = removed with
                {
                    RoleIds = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                        .Where(x => !x.IsDeleted && x.AccountId == context.Account.Id
                            && removableRoleIds.Contains(x.TechnicalRoleId)
                            && x.ObservedState == TechnicalAccessAssignmentStates.Present)
                        .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(ct),
                    PermissionIds = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                        .Where(x => !x.IsDeleted && x.AccountId == context.Account.Id
                            && removablePermissionIds.Contains(x.TechnicalPermissionId)
                            && x.ObservedState == TechnicalAccessAssignmentStates.Present)
                        .Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(ct)
                };
            }
            generatedTasks = await GenerateTasksAsync(context.Person, context.Account, context.Link, reason, ct,
                originExecutionQueueItemId: explicitOriginId ?? internalOriginExecutionQueueItemId,
                reconciliationScope: affected, removalCandidates: removed, reasonContext: operationReasonContext);
            context.AccountTechnicalConnection.LastReconciledAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
        }, cancellationToken);

        var auditValues = new
        {
            personId,
            applicationConnectorAccountRecipientId,
            queriedRoleCount,
            presentRoleCount,
            absentRoleCount,
            queriedPermissionCount,
            presentPermissionCount,
            absentPermissionCount,
            generatedTasks
        };
        const string auditMessage = "Acceso físico de la Cuenta consultado y diferencias gobernadas calculadas";
        if (operationReasonContext is { } reasonContext)
            await _audit.WriteOperationReasonAsync("ApplicationConnectorAccountRecipientPlatformSynchronized",
                nameof(ApplicationConnectorAccountRecipient), context.Account.PublicId,
                null, auditValues, reason, reasonContext, cancellationToken,
                module: "IAM", category: "Gobierno de accesos", message: auditMessage);
        else
            await _audit.WriteAsync("ApplicationConnectorAccountRecipientPlatformSynchronized",
                nameof(ApplicationConnectorAccountRecipient), context.Account.PublicId,
                newValues: auditValues, justification: reason, cancellationToken: cancellationToken,
                module: "IAM", category: "Gobierno de accesos", message: auditMessage);

        return new ApplicationConnectorAccountRecipientPlatformSynchronizationResult(
            queriedRoleCount,
            presentRoleCount,
            absentRoleCount,
            queriedPermissionCount,
            presentPermissionCount,
            absentPermissionCount,
            generatedTasks);
    }

    public async Task<UseCaseResponse> ActivateAccountAsync(
        Guid personId,
        Guid accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await ResolveAccountIdsAsync(personId, accountId, cancellationToken);
        return ids is null
            ? UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.")
            : await ActivateAccountByInternalIdsAsync(ids.Value.PersonId, ids.Value.AccountId, request, cancellationToken);
    }

    public async Task<UseCaseResponse> ActivateAccountByInternalIdsAsync(
        long internalPersonId,
        long internalAccountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    )
        => await SaveAccountStatusModelAsync(internalPersonId, internalAccountId, "Active", request.Reason, cancellationToken);

    private async Task<UseCaseResponse> ApplyAccountActivationAsync(long internalPersonId, long internalAccountId,
        ChangePersonAccountStatusRequest request, CancellationToken cancellationToken, long? modelTaskId = null, bool validateActive = false, bool applyingModel = false)
    {
        var personId = internalPersonId;
        var accountId = internalAccountId;

        var context = await LoadAccountLifecycleContextAsync(personId, accountId, cancellationToken);
        if (context is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
        }
        if (await ValidateAccountMutationAsync(context.Account.Id, cancellationToken, modelTaskId, applyingModel) is { } blocked)
        {
            return blocked;
        }
        if (ActiveEntityStatuses.Contains(context.Account.Status) && !validateActive)
        {
            return UseCaseResponse.Ok(await BuildWorkspaceAsync(personId, DateTimeOffset.UtcNow, cancellationToken));
        }
        var activeLinks = context.Links.Where(x => ActiveEntityStatuses.Contains(x.Status)).ToArray();
        if (activeLinks.Length == 0)
        {
            return UseCaseResponse.Conflict("La Cuenta no puede activarse porque no tiene Aplicaciones activas asociadas.");
        }

        var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        if (calculation is null)
        {
            return UseCaseResponse.BadRequest("No se pudo calcular el acceso esperado de la Identidad.");
        }
        foreach (var link in activeLinks)
        {
            var hasExecutableExpectedAccess = (await ResolveExpectedPhysicalAccessForConnectorAsync(
                calculation,
                link.BusinessApplicationConnector.BusinessApplicationId,
                context.Account.TechnicalPlatformId,
                link.BusinessApplicationConnector.ConnectorId,
                context.Account.Id,
                TechnicalPermissionOperationTypes.Grant,
                cancellationToken)).HasTargets;
            if (!hasExecutableExpectedAccess)
            {
                return UseCaseResponse.Conflict("La Cuenta no puede activarse porque una de sus Aplicaciones ya no tiene objetivos físicos esperados para la Identidad.");
            }
        }

        try
        {
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                foreach (var link in activeLinks)
                {
                    await EnsureNoOtherPolicyReceiverAsync(
                        personId,
                        link.BusinessApplicationConnectorId,
                        link.Id,
                        ct);
                }
                var currentCalculation = await _effectiveAccess.CalculateAsync(
                    personId,
                    DateTimeOffset.UtcNow,
                    ct)
                    ?? throw new InvalidOperationException("No se pudo recalcular el acceso esperado de la Identidad antes de activar la Cuenta.");
                var prospectiveRoleIds = new HashSet<long>();
                var prospectivePermissionIds = new HashSet<long>();
                foreach (var link in activeLinks)
                {
                    var prospective = await ResolveExpectedPhysicalAccessForConnectorAsync(
                        currentCalculation,
                        link.BusinessApplicationConnector.BusinessApplicationId,
                        context.Account.TechnicalPlatformId,
                        link.BusinessApplicationConnector.ConnectorId,
                        context.Account.Id,
                        TechnicalPermissionOperationTypes.Grant,
                        ct);
                    prospectiveRoleIds.UnionWith(prospective.Roles.Keys);
                    prospectivePermissionIds.UnionWith(prospective.Permissions.Keys);
                }
                await _sodActivationGuard.EnsureAccountActivationAllowedAsync(
                    personId,
                    context.Account.Id,
                    prospectiveRoleIds,
                    prospectivePermissionIds,
                    ct);
                context.Account.Status = "Active";
                await _db.SaveChangesAsync(ct);
                var workScope = await AccountModelWorkScopeAsync(modelTaskId, personId, ct);
                foreach (var link in activeLinks)
                {
                    await GenerateTasksAsync(context.Person, context.Account, link, request.Reason.Trim(), ct,
                        originExecutionQueueItemId: modelTaskId, reconciliationScope: workScope.Affected, removalCandidates: workScope.Removed,
                        reasonContext: await AccountReasonContextAsync(modelTaskId, request.Reason, ct));
                }
                await _db.SaveChangesAsync(ct);
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (InvalidOperationException ex)
        {
            return UseCaseResponse.Conflict(ex.Message);
        }

        await WriteAccountLifecycleAuditAsync(
            "AccountActivated",
            context.Account,
            request.Reason,
            "Cuenta activada y acceso esperado recalculado",
            modelTaskId,
            cancellationToken);
        return UseCaseResponse.Ok(await BuildWorkspaceAsync(personId, DateTimeOffset.UtcNow, cancellationToken));
    }

    public async Task<UseCaseResponse> DeactivateAccountAsync(
        Guid personId,
        Guid accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await ResolveAccountIdsAsync(personId, accountId, cancellationToken);
        return ids is null
            ? UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.")
            : await DeactivateAccountByInternalIdsAsync(ids.Value.PersonId, ids.Value.AccountId, request, cancellationToken);
    }

    public async Task<UseCaseResponse> DeactivateAccountByInternalIdsAsync(
        long internalPersonId,
        long internalAccountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    )
        => await SaveAccountStatusModelAsync(internalPersonId, internalAccountId, "Inactive", request.Reason, cancellationToken);

    private async Task<UseCaseResponse> ApplyAccountDeactivationAsync(long internalPersonId, long internalAccountId,
        ChangePersonAccountStatusRequest request, CancellationToken cancellationToken, long? modelTaskId = null, bool applyingModel = false)
    {
        var personId = internalPersonId;
        var accountId = internalAccountId;

        var context = await LoadAccountLifecycleContextAsync(personId, accountId, cancellationToken);
        if (context is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
        }
        if (await ValidateAccountMutationAsync(context.Account.Id, cancellationToken, modelTaskId, applyingModel) is { } blocked)
        {
            return blocked;
        }
        var accountWasActive = ActiveEntityStatuses.Contains(context.Account.Status);

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            if (accountWasActive)
            {
                context.Account.Status = "Inactive";
                await _db.SaveChangesAsync(ct);
            }
            var connectorIds = await ActiveAccountTechnicalConnectionIdsAsync(context.Account.Id, ct);
            await CancelPendingGrantTasksForInactiveAccountAsync(context.Account.Id, connectorIds, ct);
            var workScope = await AccountModelWorkScopeAsync(modelTaskId, personId, ct);
            foreach (var link in context.Links.Where(x => ActiveEntityStatuses.Contains(x.Status)))
            {
                await GenerateTasksAsync(context.Person, context.Account, link, request.Reason.Trim(), ct,
                    originExecutionQueueItemId: modelTaskId, reconciliationScope: workScope.Affected, removalCandidates: workScope.Removed,
                    reasonContext: await AccountReasonContextAsync(modelTaskId, request.Reason, ct));
            }
            await _db.SaveChangesAsync(ct);
        }, cancellationToken, IsolationLevel.Serializable);

        if (accountWasActive)
        {
            await WriteAccountLifecycleAuditAsync(
                "AccountDeactivated",
                context.Account,
                request.Reason,
                "Cuenta desactivada y revocaciones de Permisos Técnicos generadas",
                modelTaskId,
                cancellationToken);
        }
        return UseCaseResponse.Ok(await BuildWorkspaceAsync(personId, DateTimeOffset.UtcNow, cancellationToken));
    }

    public async Task<UseCaseResponse> DeleteAccountAsync(
        Guid personId,
        Guid accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var ids = await ResolveAccountIdsAsync(personId, accountId, cancellationToken);
        if (ids is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
        }
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(Account), ExecutionOperationTypes.Delete)], false, cancellationToken);
        string reason;
        try { reason = OperationReasonRules.NormalizeAndValidate(request.Reason, requirements.EffectiveMode) ?? string.Empty; }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        request = request with { Reason = reason };
        var tasks = RequireModelTasks();
        var mode = await tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.AccountEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteAccountAsync(ids.Value.AccountId, null, request.Reason, cancellationToken)
            : await PrepareGovernedAccountDeleteAsync(ids.Value.PersonId, ids.Value.AccountId, request, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyDeleteAccountByInternalIdAsync(
        long internalAccountId,
        long internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteAccountAsync(
            internalAccountId,
            internalExecutionQueueItemId,
            string.Empty,
            cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedAccountDeleteAsync(
        long personId,
        long accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var context = await LoadAccountLifecycleContextAsync(personId, accountId, ct);
            if (context is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
            }
            var pendingTaskId = await PendingAccountDeletionTaskIdAsync(accountId, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingAccountDelete(context.Account.PublicId, pendingTaskId.Value);
            }
            if (await PendingAccountModelTaskAsync(accountId, null, ct))
                return UseCaseResponse.Conflict("La Cuenta tiene una propuesta pendiente. Debe resolverse antes de eliminarla.");
            var blockers = await ValidateAccountDeleteBlockersAsync(context, ct);
            if (blockers is not null)
            {
                return blockers;
            }

            var connectorIds = await ActiveAccountTechnicalConnectionIdsAsync(accountId, ct);
            var linkIds = context.Links.Select(x => x.Id).OrderBy(x => x).ToArray();
            var before = AccountSnapshot(context.Account, linkIds, connectorIds, false);
            var after = before with { IsDeleted = true, OwnedRelationsDeleted = true };
            return await RequireModelTasks().PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.AccountEntityType,
                    accountId,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Cuenta",
                    request.Reason.Trim(),
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    new[] { personId },
                    Execute: true,
                    DryRun: false,
                    BaseRowVersion: Convert.ToBase64String(context.Account.RowVersion)),
                ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteAccountAsync(
        long accountId,
        long? executionQueueItemId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        AccountDeleteSnapshot? previous = null;
        Guid accountPublicId = Guid.Empty;
        long personId = 0;
        var response = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var approval = executionQueueItemId.HasValue
                ? await RequireAccountDeletionApprovalAsync(accountId, executionQueueItemId.Value, ct)
                : null;
            if (approval is not null) reason = approval.Reason;
            if (approval?.Snapshot.AppliedAt.HasValue == true)
                return UseCaseResponse.Ok(new { deleted = false, executionQueueItemId, reason = "already-applied" });
            var account = await _db.Accounts.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == accountId, ct);
            if (account is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Cuenta.");
            }
            accountPublicId = account.PublicId;
            if (account.IsDeleted)
            {
                if (approval is not null)
                    return UseCaseResponse.Conflict("La Cuenta cambió después de solicitar su eliminación.");
                return UseCaseResponse.Ok(new { deleted = false, id = account.PublicId, executionQueueItemId, reason = "already-deleted" });
            }
            if (!account.PersonId.HasValue)
            {
                return UseCaseResponse.Conflict("La Cuenta no pertenece a una Identidad y no puede eliminarse desde este flujo.");
            }
            personId = account.PersonId.Value;
            if (await PendingAccountModelTaskAsync(accountId, executionQueueItemId, ct))
                return UseCaseResponse.Conflict("La Cuenta tiene una propuesta pendiente. Debe resolverse antes de eliminarla.");
            if (approval is not null)
                SATAxis.Application.Common.UpdateVersion.RequireMatch(approval.BaseRowVersion, account.RowVersion);
            if (!executionQueueItemId.HasValue)
            {
                var pendingTaskId = await PendingAccountDeletionTaskIdAsync(accountId, ct);
                if (pendingTaskId.HasValue)
                {
                    return PendingAccountDelete(account.PublicId, pendingTaskId.Value);
                }
            }

            var context = await LoadAccountLifecycleContextAsync(personId, accountId, ct);
            if (context is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
            }
            var blockers = await ValidateAccountDeleteBlockersAsync(context, ct);
            if (blockers is not null)
            {
                return blockers;
            }

            var connectors = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == accountId)
                .OrderBy(x => x.Id)
                .ToListAsync(ct);
            var links = context.Links.OrderBy(x => x.Id).ToList();
            previous = AccountSnapshot(
                account,
                links.Select(x => x.Id).ToArray(),
                connectors.Select(x => x.Id).ToArray(),
                false);
            if (approval is not null && !SameAccountDeletionSnapshot(previous, approval.Before))
                throw new InvalidOperationException("La Cuenta o sus vínculos cambiaron después de solicitar su eliminación.");

            var deletedAt = DateTimeOffset.UtcNow;
            foreach (var link in links)
            {
                link.IsDeleted = true;
                link.DeletedAt = deletedAt;
                link.UpdatedAt = deletedAt;
            }
            foreach (var connector in connectors)
            {
                connector.IsDeleted = true;
                connector.DeletedAt = deletedAt;
                connector.UpdatedAt = deletedAt;
            }
            account.IsDeleted = true;
            account.DeletedAt = deletedAt;
            account.UpdatedAt = deletedAt;
            if (approval is not null)
            {
                approval.Snapshot.AppliedAt = DateTimeOffset.UtcNow;
                approval.Snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(approval.Snapshot.AfterJson);
            }
            await _db.SaveChangesAsync(ct);
            await WriteAccountLifecycleAuditAsync("AccountDeleted", accountPublicId, previous,
                previous with { IsDeleted = true, OwnedRelationsDeleted = true }, reason, executionQueueItemId, ct,
                approval?.ReasonContext);
            await FormalCatalogNotice.CaptureAsync(_db, account, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new { deleted = true, id = account.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
        return response;
    }

    public async Task<int> SynchronizePolicyAccountsByInternalIdAsync(
        long internalPersonId,
        string reason,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
        long? internalOriginExecutionQueueItemId = null,
        IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
        PolicyAccessReconciliationScope? reconciliationScope = null
    )
        => (await ReconcilePolicyAccountsByInternalIdAsync(internalPersonId, reason, cancellationToken,
            removedTechnicalPermissionIds, internalOriginExecutionQueueItemId, affectedTechnicalPermissionIds,
            reconciliationScope)).GeneratedTasks;

    public async Task<PolicyAccessReconciliationResult> ReconcilePolicyAccountsByInternalIdAsync(
        long internalPersonId,
        string reason,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
        long? internalOriginExecutionQueueItemId = null,
        IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
        PolicyAccessReconciliationScope? reconciliationScope = null,
        bool synchronizePhysicalState = false,
        AccountAccessSynchronizationSelection? synchronizationSelection = null,
        OperationReasonContext? operationReasonContext = null
    )
    {
        var personId = internalPersonId;
        var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
            .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            throw new InvalidOperationException("No se encontró la Identidad que debe reconciliarse.");
        }

        if (synchronizationSelection is not null)
        {
            if (!synchronizePhysicalState || internalOriginExecutionQueueItemId.HasValue || reconciliationScope is not null)
                throw new InvalidOperationException("La selección de sincronización requiere una solicitud explícita nueva.");
            return await QueueSelectedSynchronizationAsync(person, reason, synchronizationSelection, cancellationToken);
        }

        if (internalOriginExecutionQueueItemId.HasValue)
        {
            if (reconciliationScope is null)
            {
                if (affectedTechnicalPermissionIds is null)
                    throw new InvalidOperationException("El origen del cambio no declara su alcance; no puede reconciliar todo el acceso de la Identidad.");
                var affected = await ResolveReconciliationScopeAsync(null, affectedTechnicalPermissionIds, cancellationToken);
                var removed = await ResolveReconciliationScopeAsync(null, removedTechnicalPermissionIds ?? [], cancellationToken);
                if (removed.PermissionIds.Except(affected.PermissionIds).Any())
                    throw new InvalidOperationException("Los destinos a retirar no pertenecen al alcance del cambio.");
                reconciliationScope = new([], [], affected.PermissionIds, RemovedTechnicalPermissionIds: removed.PermissionIds,
                    GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: affected.PermissionIds.Except(removed.PermissionIds).ToArray());
            }
            reconciliationScope = await ReadOrCaptureOriginScopeAsync(personId,
                internalOriginExecutionQueueItemId.Value, reconciliationScope, cancellationToken);
            affectedTechnicalPermissionIds = null;
            removedTechnicalPermissionIds = null;
        }
        var progress = new PolicyAccessReconciliationProgress();
        PolicyAccessReconciliationResult? reconciliationResult = null;
        var effectiveAt = DateTimeOffset.UtcNow;
        var hasScope = reconciliationScope is not null || affectedTechnicalPermissionIds is not null;
        var scopedAccountIds = reconciliationScope?.AccountIds?.ToArray();
        var reconcileAccountSelection = reconciliationScope?.ReconcileAccountSelection == true;
        // El alcance proviene de la operación autorizada. Un parámetro global no puede ampliarlo.
        var limitToAffectedAccess = hasScope;
        var resolvedScope = hasScope
            ? await ResolveReconciliationScopeAsync(reconciliationScope, affectedTechnicalPermissionIds, cancellationToken)
            : null;
        var removalScope = reconciliationScope?.ReconcileRemovedTargets == true ? resolvedScope
            : reconciliationScope is null ? hasScope
                ? await ResolveReconciliationScopeAsync(null, removedTechnicalPermissionIds ?? [], cancellationToken) : null
            : await ResolveReconciliationScopeAsync(new PolicyAccessReconciliationScope(
                reconciliationScope.RemovedRequestedTechnicalRoleIds ?? [], reconciliationScope.RemovedTechnicalRoleIds ?? [],
                reconciliationScope.RemovedTechnicalPermissionIds ?? []), null, cancellationToken);
        if (limitToAffectedAccess && resolvedScope!.RoleIds.Length == 0 && resolvedScope.PermissionIds.Length == 0)
            return progress.Build(person, 0, emptyScope: true);
        var hasGrantCandidates = !hasScope
            || (resolvedScope!.GrantRoleIds?.Count ?? resolvedScope.RoleIds.Length) > 0
            || (resolvedScope.GrantPermissionIds?.Count ?? resolvedScope.PermissionIds.Length) > 0;
        var calculation = await _effectiveAccess.CalculateAsync(personId, effectiveAt, cancellationToken)
            ?? new EffectiveAccessCalculation(personId, effectiveAt, false, [], []);
        var workspace = await BuildWorkspaceAsync(personId, effectiveAt, cancellationToken, calculation);
        var affectedPermissionIds = resolvedScope?.PermissionIds ?? [];
        var affectedRoleIds = resolvedScope?.RoleIds ?? [];
        var affectedTargets = limitToAffectedAccess
            ? await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && affectedPermissionIds.Contains(x.Id))
                .Select(x => new PermissionReconciliationTarget(x.Id, x.BusinessApplicationId, x.ConnectorId,
                    x.BusinessApplication!.PublicId, x.Connector!.PublicId))
                .ToListAsync(cancellationToken)
            : [];
        var grantTargetKeys = new HashSet<(long BusinessApplicationId, long ConnectorId)>();
        if (limitToAffectedAccess)
        {
            grantTargetKeys.UnionWith(affectedTargets
                .Where(x => resolvedScope!.GrantPermissionIds?.Contains(x.PermissionId) ?? true)
                .Select(x => (x.BusinessApplicationId, x.ConnectorId)));
            var affectedRoles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && affectedRoleIds.Contains(x.Id)
                    && x.BusinessApplicationId.HasValue && x.ConnectorId.HasValue)
                .Select(x => new PermissionReconciliationTarget(x.Id, x.BusinessApplicationId!.Value, x.ConnectorId!.Value,
                    x.BusinessApplication!.PublicId, x.Connector!.PublicId))
                .ToListAsync(cancellationToken);
            grantTargetKeys.UnionWith(affectedRoles
                .Where(x => resolvedScope!.GrantRoleIds?.Contains(x.PermissionId) ?? true)
                .Select(x => (x.BusinessApplicationId, x.ConnectorId)));
            affectedTargets.AddRange(affectedRoles);
        }
        var affectedTargetKeys = affectedTargets
            .Select(x => (x.BusinessApplicationId, x.ConnectorId))
            .ToHashSet();

        var generatedTasks = 0;
        var closureCandidateIds = new HashSet<long>();
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await AccessExclusionRules.ConsolidateAsync(_db, personId, effectiveAt, ct);
            ExecutionQueueItem? synchronousOrigin = null;
            if (synchronizePhysicalState)
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            if (!internalOriginExecutionQueueItemId.HasValue && hasScope)
            {
                var frozen = new PolicyAccessReconciliationScope([], affectedRoleIds, affectedPermissionIds,
                    AccountIds: scopedAccountIds, ReconcileAccountSelection: reconcileAccountSelection,
                    RemovedTechnicalRoleIds: removalScope?.RoleIds ?? [], RemovedTechnicalPermissionIds: removalScope?.PermissionIds ?? [],
                    GrantTechnicalRoleIds: resolvedScope!.GrantRoleIds ?? affectedRoleIds,
                    GrantTechnicalPermissionIds: resolvedScope.GrantPermissionIds ?? affectedPermissionIds);
                var payload = JsonSerializer.SerializeToNode(new
                { action = "Reconciliación directa acotada", personIds = new[] { person.Id }, reason, execute = true, dryRun = false })!.AsObject();
                if (operationReasonContext is not null)
                    payload["reasonContext"] = JsonSerializer.SerializeToNode(operationReasonContext, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var requester = operationReasonContext is { InitiatorKind: "Human", InitiatorUserId: Guid initiator }
                    ? await _db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => x.PublicId == initiator)
                        .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct) : _db.CurrentActorId;
                synchronousOrigin = new ExecutionQueueItem
                {
                    QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    OperationType = ExecutionOperationTypes.UpdateAttributes, Status = ExecutionQueueStatuses.Running,
                    EntityType = nameof(Person), EntityId = person.Id, RequestSource = DirectScopedReconciliationSource,
                    StartedAt = effectiveAt, RequestedBySysUserId = requester, PayloadJson = payload.ToJsonString(),
                    ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                        new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = frozen }).Write("{}")
                };
                await ExecutionQueueModelRegistration.RegisterNewAsync(_db, synchronousOrigin, [person.Id],
                    declaredResources: null, baseSnapshotJson: "{}", ct);
                internalOriginExecutionQueueItemId = synchronousOrigin.Id;
            }
            progress.OriginExecutionQueueItemId = internalOriginExecutionQueueItemId;
            var activeAccounts = await _db.Accounts.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.PersonId == personId
                            && ActiveEntityStatuses.Contains(x.Status))
                .ToListAsync(ct);
            var recipientAccountDeviations = await _db.AccessDeviations.IgnoreQueryFilters()
                .Where(x => x.PersonId == personId
                            && RecipientAccountDeviationTypes.Contains(x.DeviationType))
                .ToListAsync(ct);
            var requirementOrigin = !synchronizePhysicalState && internalOriginExecutionQueueItemId is long originId
                ? synchronousOrigin ?? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == originId && !item.IsDeleted, ct)
                : null;
            var formalRequirementOrigin = requirementOrigin;
            if (requirementOrigin?.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                && requirementOrigin.ParentExecutionQueueItemId is long parentOriginId)
                formalRequirementOrigin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [parentOriginId])
                    .AsNoTracking().SingleOrDefaultAsync(item => !item.IsDeleted, ct);
            var formalAccountCauses = new List<(AccessDeviation Incident, FormalLogicalAccountCause Cause, LogicalAccountRequirementStatus Status)>();
            var manualAccountRequirements = new HashSet<long>();
            var sourceType = formalRequirementOrigin is null ? null : FormalLogicalAccountCause.ReadAssignmentType(formalRequirementOrigin);
            if (sourceType is nameof(TechnicalRole) or nameof(TechnicalPermission))
            {
                var appliedResult = await ModelReconciliationCheckpointReader.ReadResultAsync(_db, formalRequirementOrigin!, ct);
                if (JsonNode.Parse(appliedResult)?[TemporalAccessDestinationBinding.ResultProperty] is null)
                    sourceType = null;
            }
            var validityTargets = sourceType is not null && !FormalLogicalAccountCause.IsAssignment(sourceType)
                ? await new LogicalAccountRequirementPlanner(_db).ReadCurrentAssignmentGrantTargetsAsync(personId,
                    sourceType, formalRequirementOrigin!.EntityId!.Value, effectiveAt, ct)
                : null;
            var explicitAccountDecisions = ReadExplicitAccountDecisions(formalRequirementOrigin);
            var unattendedAutomatic = explicitAccountDecisions is null && sourceType is not null
                && await IsAutomaticAccountResolutionEnabledAsync(ct);
            var automaticExistingLink = await LogicalAccountCandidates.AutomaticLinkEnabledAsync(_db, ct);
            var incidentAssignment = new LogicalAccountIncidentAssignment(_db);
            var independentUnits = await FormalDirectPermissionPartition.ReadAsync(_db, formalRequirementOrigin, reconciliationScope, ct);
            var unappliedReturn = await UnappliedFormalReturnCompensation.ReadAsync(_db, personId, formalRequirementOrigin, reconciliationScope, ct);
            if (unappliedReturn is not null)
                await CloseObsoleteLogicalAccountCausesForReturnAsync(personId, unappliedReturn, calculation, ct);

            var expectedInternalKeys = new HashSet<long>();
            var recipientTargets = new Dictionary<long, (BusinessApplicationConnector Relation, BusinessApplication Application, Connector Connector)>();
            foreach (var expected in workspace.ExpectedAccess)
            {
                var target = await (
                    from relation in _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                    join application in _db.BusinessApplications.IgnoreQueryFilters() on relation.BusinessApplicationId equals application.Id
                    join connector in _db.Connectors.IgnoreQueryFilters() on relation.ConnectorId equals connector.Id
                    where application.PublicId == expected.BusinessApplicationId
                          && connector.PublicId == expected.ConnectorId
                          && !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                          && connector.TechnicalConnectionId > 0
                    select new { Relation = relation, Application = application, Connector = connector })
                    .FirstOrDefaultAsync(ct);
                if (target is null)
                {
                    if (!limitToAffectedAccess)
                    {
                        progress.RecordUnavailableRecipient((expected.BusinessApplicationId, expected.ConnectorId),
                            "Un destino esperado no tiene una relación Aplicación–Conector operable.");
                    }
                    continue;
                }
                if (limitToAffectedAccess
                    && !affectedTargetKeys.Contains((target.Application.Id, target.Connector.Id)))
                {
                    continue;
                }
                recipientTargets.TryAdd(target.Relation.Id, (target.Relation, target.Application, target.Connector));
            }

            if (limitToAffectedAccess && affectedTargetKeys.Count > 0)
            {
                var affectedApplicationIds = affectedTargets.Select(x => x.BusinessApplicationId).Distinct().ToArray();
                var affectedConnectorIds = affectedTargets.Select(x => x.ConnectorId).Distinct().ToArray();
                var removedOrAddedTargets = await (
                    from relation in _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                    join application in _db.BusinessApplications.IgnoreQueryFilters() on relation.BusinessApplicationId equals application.Id
                    join connector in _db.Connectors.IgnoreQueryFilters() on relation.ConnectorId equals connector.Id
                    where affectedApplicationIds.Contains(relation.BusinessApplicationId)
                          && affectedConnectorIds.Contains(relation.ConnectorId)
                          && !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                          && connector.TechnicalConnectionId > 0
                    select new { Relation = relation, Application = application, Connector = connector })
                    .ToListAsync(ct);
                foreach (var target in removedOrAddedTargets.Where(x =>
                             affectedTargetKeys.Contains((x.Application.Id, x.Connector.Id))))
                {
                    recipientTargets.TryAdd(target.Relation.Id, (target.Relation, target.Application, target.Connector));
                }
                var resolvedKeys = recipientTargets.Values.Select(x => (x.Application.Id, x.Connector.Id)).ToHashSet();
                foreach (var missing in affectedTargets.Where(x => !resolvedKeys.Contains((x.BusinessApplicationId, x.ConnectorId))))
                {
                    progress.RecordUnavailableRecipient((missing.BusinessApplicationPublicId, missing.ConnectorPublicId),
                        "Un destino afectado no tiene una relación Aplicación–Conector operable.");
                }
            }

            foreach (var target in recipientTargets.Values)
            {
                // Un vencimiento de una Cuenta no cambia la selección receptora de la Persona.
                // Sus asignaciones ya identifican la Cuenta y la relación que deben reconciliarse.
                if (!hasGrantCandidates || limitToAffectedAccess && scopedAccountIds is not null && !reconcileAccountSelection)
                    continue;
                if (limitToAffectedAccess && !grantTargetKeys.Contains((target.Application.Id, target.Connector.Id)))
                    continue;
                var expectedForTarget = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation,
                    target.Application.Id, target.Connector.TechnicalConnection.TechnicalPlatformId,
                    target.Connector.Id, accountId: null, TechnicalPermissionOperationTypes.Grant, ct);
                if (!HasGrantTargetsInScope(expectedForTarget, resolvedScope))
                    continue;
                expectedInternalKeys.Add(target.Relation.Id);
                var technicalPlatformId = target.Connector.TechnicalConnection.TechnicalPlatformId;
                var recipientKey = (target.Application.PublicId, target.Connector.PublicId);
                var decision = explicitAccountDecisions?.GetValueOrDefault(recipientKey);
                async Task<bool> RecordRequirementAsync(LogicalAccountRequirementStatus status, int candidateCount, string issue, bool requireCause = false)
                {
                    var unit = independentUnits?.GetValueOrDefault((target.Application.Id, target.Connector.Id));
                    var cause = requirementOrigin is null ? null
                        : await ReadFormalLogicalAccountCauseAsync(sourceType is not null ? formalRequirementOrigin : null, requirementOrigin.Id, personId,
                            target.Relation, target.Connector, expectedForTarget,
                            unit is null ? resolvedScope : new([], unit.TechnicalPermissionIds.ToArray(), [], unit.GrantTechnicalPermissionIds),
                            unit is null ? removalScope : new([], unit.RemovedTechnicalPermissionIds?.ToArray() ?? []),
                            validityTargets, effectiveAt, canContinueWholeScope: unit is null, ct);
                    if (requireCause && cause is null) return false;
                    progress.RecordUnavailableRecipient(recipientKey, issue);
                    var preservePending = cause is not null || (recipientAccountDeviations.Any(incident => !incident.IsDeleted
                        && incident.BusinessApplicationConnectorId == target.Relation.Id
                        && ActiveRecipientAccountDeviationStatuses.Contains(incident.Status))
                        && await HasPendingLogicalAccountCauseAsync(personId, target.Relation.Id, ct));
                    var deviation = RegisterRecipientAccountDeviation(recipientAccountDeviations, personId, technicalPlatformId,
                        target.Application.Id, target.Relation.Id, candidateCount, effectiveAt, status, preservePending);
                    progress.Record(deviation, await ReadLogicalAccountRequirementEvidenceAsync(requirementOrigin?.PublicId,
                        target.Application, target.Connector, status, expectedForTarget, resolvedScope, effectiveAt, ct));
                    if (cause is not null)
                        formalAccountCauses.Add((deviation, cause with { Partitioned = unit is not null, Decision = decision }, status));
                    else if (decision is not null)
                        await incidentAssignment.AssignAsync(deviation, target.Application, target.Connector, ct, decision);
                    return cause is not null;
                }

                var selectedReceiver = await (
                    from recipient in _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                    join existingAccountTechnicalConnection in _db.AccountTechnicalConnections.IgnoreQueryFilters() on recipient.AccountTechnicalConnectionId equals existingAccountTechnicalConnection.Id
                    join account in _db.Accounts.IgnoreQueryFilters() on existingAccountTechnicalConnection.AccountId equals account.Id
                    where !recipient.IsDeleted
                          && recipient.PersonId == personId
                          && recipient.BusinessApplicationConnectorId == target.Relation.Id
                    select new
                    {
                        RecipientStatus = recipient.Status,
                        AccountTechnicalConnectionIsDeleted = existingAccountTechnicalConnection.IsDeleted,
                        existingAccountTechnicalConnection.TechnicalConnectionId,
                        existingAccountTechnicalConnection.ConnectorId,
                        existingAccountTechnicalConnection.ResolutionStatus,
                        AccountIsDeleted = account.IsDeleted,
                        AccountStatus = account.Status
                    }).FirstOrDefaultAsync(ct);
                if (selectedReceiver is not null)
                {
                    var receiverIsOperable = !selectedReceiver.AccountTechnicalConnectionIsDeleted
                                             && selectedReceiver.ConnectorId == target.Connector.Id
                                             && selectedReceiver.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict
                                             && selectedReceiver.TechnicalConnectionId == target.Connector.TechnicalConnectionId
                                             && !selectedReceiver.AccountIsDeleted
                                             && ActiveEntityStatuses.Contains(selectedReceiver.AccountStatus)
                                             && ActiveEntityStatuses.Contains(selectedReceiver.RecipientStatus);
                    if (receiverIsOperable)
                    {
                        if (!recipientAccountDeviations.Any(deviation => !deviation.IsDeleted
                                && deviation.BusinessApplicationConnectorId == target.Relation.Id
                                && ActiveRecipientAccountDeviationStatuses.Contains(deviation.Status))
                            || !await HasPendingLogicalAccountCauseAsync(personId, target.Relation.Id, ct))
                            CloseRecipientAccountDeviations(
                                recipientAccountDeviations,
                                target.Relation.Id,
                                "La Cuenta receptora ya se encuentra asociada y activa.",
                                effectiveAt);
                    }
                    else
                    {
                        await RecordRequirementAsync(LogicalAccountRequirementStatus.UnavailableRecipient, 0,
                            $"La Cuenta receptora de {target.Application.Name} / {target.Connector.Name} no está operable.");
                    }
                    continue;
                }

                if (await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => x.IsDeleted
                    && x.PersonId == personId && x.BusinessApplicationConnectorId == target.Relation.Id
                    && x.RetirementSnapshotJson != "{}", ct))
                {
                    await RecordRequirementAsync(LogicalAccountRequirementStatus.UnavailableRecipient, 0,
                        $"El receptor de {target.Application.Name} / {target.Connector.Name} fue retirado y necesita una selección explícita.");
                    continue;
                }
                var compatibleAccountIds = activeAccounts
                    .Where(x => x.AccountType == "Named" && (scopedAccountIds is null || scopedAccountIds.Contains(x.Id)))
                    .Select(x => x.Id)
                    .ToArray();
                var candidateAccountTechnicalConnections = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && compatibleAccountIds.Contains(x.AccountId)
                                && x.ConnectorId == target.Connector.Id
                                && x.TechnicalConnectionId == target.Connector.TechnicalConnectionId)
                    .ToListAsync(ct);
                var hasConflictingIdentity = candidateAccountTechnicalConnections.Any(x => x.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict);
                candidateAccountTechnicalConnections.RemoveAll(x => x.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict);
                if (candidateAccountTechnicalConnections.Count != 1)
                {
                    var status = candidateAccountTechnicalConnections.Count > 1 ? LogicalAccountRequirementStatus.AmbiguousAccount
                        : hasConflictingIdentity ? LogicalAccountRequirementStatus.UnavailableRecipient
                        : LogicalAccountRequirementStatus.MissingAccount;
                    await RecordRequirementAsync(status, candidateAccountTechnicalConnections.Count,
                        $"No se pudo determinar una única Cuenta receptora para {target.Application.Name} / {target.Connector.Name}.");
                    continue;
                }

                var accountTechnicalConnection = candidateAccountTechnicalConnections[0];
                if (accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict)
                {
                    await RecordRequirementAsync(LogicalAccountRequirementStatus.UnavailableRecipient, 0,
                        $"La Cuenta candidata de {target.Application.Name} / {target.Connector.Name} tiene un conflicto de identidad.");
                    continue;
                }

                var waitingForSelection = recipientAccountDeviations.Any(incident => !incident.IsDeleted
                    && incident.BusinessApplicationConnectorId == target.Relation.Id
                    && ActiveRecipientAccountDeviationStatuses.Contains(incident.Status))
                    && await HasPendingLogicalAccountCauseAsync(personId, target.Relation.Id, ct);
                var selectionIssue = $"La Cuenta compatible de {target.Application.Name} / {target.Connector.Name} está pendiente de vincular como receptora.";
                var candidateAccount = activeAccounts.Single(account => account.Id == accountTechnicalConnection.AccountId);
                if (candidateAccount.TechnicalPlatformId != technicalPlatformId)
                {
                    await RecordRequirementAsync(LogicalAccountRequirementStatus.UnavailableRecipient, 0,
                        "La Cuenta del Conector tiene una Plataforma almacenada incompatible con su Conexión Técnica.");
                    continue;
                }
                if (waitingForSelection)
                {
                    await RecordRequirementAsync(LogicalAccountRequirementStatus.UnlinkedAccount, 0, selectionIssue);
                    continue;
                }
                if (decision is not null)
                {
                    await RecordRequirementAsync(LogicalAccountRequirementStatus.UnlinkedAccount, 1, selectionIssue);
                    continue;
                }
                if (automaticExistingLink && await RecordRequirementAsync(LogicalAccountRequirementStatus.UnlinkedAccount, 1, selectionIssue, requireCause: true))
                    continue;
                if (!automaticExistingLink || !LogicalAccountCandidates.CanLinkAutomatically(candidateAccount, personId))
                {
                    await RecordRequirementAsync(LogicalAccountRequirementStatus.UnlinkedAccount, 1,
                        "La vinculación de la Cuenta existente requiere una resolución explícita según Gobierno.");
                    continue;
                }

                var expectedForAccount = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation,
                    target.Application.Id, technicalPlatformId, target.Connector.Id,
                    accountTechnicalConnection.AccountId, TechnicalPermissionOperationTypes.Grant, ct);
                if (!HasGrantTargetsInScope(expectedForAccount, resolvedScope))
                    continue;

                _db.ApplicationConnectorAccountRecipients.Add(new ApplicationConnectorAccountRecipient
                {
                    PersonId = personId,
                    BusinessApplicationConnectorId = target.Relation.Id,
                    AccountTechnicalConnectionId = accountTechnicalConnection.Id,
                    Status = "Active",
                    SelectionSource = ApplicationConnectorAccountRecipientSelectionSources.AutomaticUniqueCandidate
                });
                CloseRecipientAccountDeviations(
                    recipientAccountDeviations,
                    target.Relation.Id,
                    "La única identidad asociada al Conector fue seleccionada automáticamente.",
                    effectiveAt);
            }
            foreach (var deviation in recipientAccountDeviations.Where(x =>
                         !limitToAffectedAccess
                         && !x.IsDeleted
                         && ActiveRecipientAccountDeviationStatuses.Contains(x.Status)
                          && (!x.BusinessApplicationConnectorId.HasValue
                              || !expectedInternalKeys.Contains(x.BusinessApplicationConnectorId.Value))))
            {
                deviation.Status = AccessDeviationStatuses.Closed;
                deviation.ResolutionNotes = "El acceso que originó la incidencia ya no forma parte del acceso esperado de la Identidad.";
                deviation.UpdatedAt = effectiveAt;
            }
            await _db.SaveChangesAsync(ct);
            foreach (var (incident, cause, status) in formalAccountCauses)
            {
                var target = recipientTargets[cause.RelationshipId];
                var assignment = await incidentAssignment.AssignAsync(incident, target.Application, target.Connector, ct, cause.Decision);
                var registered = await (cause with { Assignment = assignment }).RegisterAsync(_db, formalRequirementOrigin!, incident, ct);
                var canResolve = cause.Decision?.Mode is LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Reuse
                    ? status != LogicalAccountRequirementStatus.UnavailableRecipient
                    : (cause.Decision?.Mode == LogicalAccountDecisionMode.Automatic
                        || cause.Decision is null && (status == LogicalAccountRequirementStatus.MissingAccount && unattendedAutomatic
                            || status == LogicalAccountRequirementStatus.UnlinkedAccount && automaticExistingLink))
                        && status is (LogicalAccountRequirementStatus.MissingAccount or LogicalAccountRequirementStatus.UnlinkedAccount);
                // Sólo una causa recién registrada puede iniciar la resolución. Una
                // necesidad anterior diferida no invalida la elección de la nueva causa.
                // La continuación revalida por separado el alcance de cada origen.
                if (registered && canResolve)
                    await ScheduleLogicalAccountResolutionAsync(cause, formalRequirementOrigin!, requirementOrigin!, incident, ct);
                if (!canResolve) manualAccountRequirements.Add(incident.Id);
            }
            if (formalAccountCauses.Count > 0)
                await _db.SaveChangesAsync(ct);
            foreach (var incident in formalAccountCauses.Select(x => x.Incident).DistinctBy(x => x.Id))
                await LogicalAccountRequirementNotice.CaptureAsync(_db, incident, ct, manualAccountRequirements.Contains(incident.Id));
            foreach (var incident in recipientAccountDeviations.Where(x => !ActiveRecipientAccountDeviationStatuses.Contains(x.Status)))
                await LogicalAccountRequirementNotice.CaptureAsync(_db, incident, ct);

            var contexts = await (
                from link in _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                join applicationConnector in _db.BusinessApplicationConnectors.IgnoreQueryFilters() on link.BusinessApplicationConnectorId equals applicationConnector.Id
                join accountTechnicalConnection in _db.AccountTechnicalConnections.IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
                join account in _db.Accounts.IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
                where !link.IsDeleted && !applicationConnector.IsDeleted && !accountTechnicalConnection.IsDeleted && !account.IsDeleted
                      && link.PersonId == personId && account.PersonId == personId
                      && ActiveEntityStatuses.Contains(account.Status)
                      && ActiveEntityStatuses.Contains(link.Status)
                select new { Link = link, ApplicationConnector = applicationConnector, AccountTechnicalConnection = accountTechnicalConnection, Account = account })
                .ToListAsync(ct);

            var preflight = new TechnicalRolePackagePreflightService(_db);
            var packageIssues = new List<TechnicalRolePackageIssue>();
            var conflicts = await ExclusionIncident.RefreshAsync(_db, personId, calculation, ct);
            packageIssues.AddRange(conflicts.Select(message => new TechnicalRolePackageIssue(message)));
            var partitioned = independentUnits is not null && formalAccountCauses.Any(item => item.Cause.Partitioned);
            var readyUnits = new Dictionary<(long ApplicationId, long ConnectorId), PolicyAccessReconciliationScope>();
            if (partitioned)
            {
                foreach (var (key, unit) in independentUnits!)
                {
                    var issues = await preflight.ValidateFrozenScopeAsync(personId, unit, false, ct);
                    packageIssues.AddRange(issues);
                    if (issues.Count == 0 && conflicts.Count == 0) readyUnits.Add(key, unit);
                }
            }
            else
            {
                packageIssues.AddRange(await PreflightRolePackagesAsync(personId, resolvedScope, ct));
                if (resolvedScope is not null)
                    packageIssues.AddRange(await preflight.ValidateFrozenScopeAsync(personId,
                        new PolicyAccessReconciliationScope([], resolvedScope.RoleIds, resolvedScope.PermissionIds,
                            AccountIds: scopedAccountIds, RemovedTechnicalRoleIds: (removalScope?.RoleIds ?? []).Except(unappliedReturn?.RoleIds ?? []).ToArray(),
                            RemovedTechnicalPermissionIds: (removalScope?.PermissionIds ?? []).Except(unappliedReturn?.PermissionIds ?? []).ToArray(),
                            GrantTechnicalRoleIds: resolvedScope.GrantRoleIds, GrantTechnicalPermissionIds: resolvedScope.GrantPermissionIds)
                        { PreparedAccounts = reconciliationScope?.PreparedAccounts ?? [] }, false, ct));
            }
            foreach (var issue in packageIssues)
            {
                if (issue.UnavailableRecipient is { } recipient)
                    progress.RecordUnavailableRecipient(recipient, issue.Message);
                else
                    progress.Issues.Add(issue.Message);
            }
            if (synchronizePhysicalState)
            {
                if (_executionQueue is null)
                    throw new InvalidOperationException("La cola no está disponible para sincronizar el acceso físico.");
                if (packageIssues.Count == 0 && progress.MissingRecipients == 0)
                {
                    foreach (var context in contexts)
                    {
                        context.Link.BusinessApplicationConnector = context.ApplicationConnector;
                        context.Link.AccountTechnicalConnection = context.AccountTechnicalConnection;
                    }
                    var selected = contexts.Where(context => !limitToAffectedAccess
                            || affectedTargetKeys.Contains((context.ApplicationConnector.BusinessApplicationId,
                                context.ApplicationConnector.ConnectorId)))
                        .Where(context => scopedAccountIds is null || scopedAccountIds.Contains(context.Account.Id))
                        .ToArray();
                    generatedTasks = await QueueExplicitSynchronizationAsync(person,
                        selected.Select(context => context.Link).ToArray(), reason, reconciliationScope,
                        internalOriginExecutionQueueItemId, progress, ct);
                }
            }
            var executableContexts = contexts.Where(context => !synchronizePhysicalState
                && (partitioned
                    ? readyUnits.ContainsKey((context.ApplicationConnector.BusinessApplicationId, context.ApplicationConnector.ConnectorId))
                    : packageIssues.Count == 0)
                && (!limitToAffectedAccess || affectedTargetKeys.Contains((context.ApplicationConnector.BusinessApplicationId,
                    context.ApplicationConnector.ConnectorId)))
                && (reconciliationScope is null || reconciliationScope.AllowsAccount(context.Account.Id)
                    || reconciliationScope.AllowsPreparedRecipient(context.Account.Id, context.Link.BusinessApplicationConnectorId, context.Link.Id))).ToArray();
            // Las mismas unidades habilitadas se usan para reservar el lote y generar sus hijos.
            var resources = executableContexts.Select(context => AccessRemediationQueueResources.ForConnection(context.AccountTechnicalConnection.Id))
                .Select(resource => new ExecutionQueueResourceDescriptor(resource.ResourceKey, resource.SafeDescription));
            if (executableContexts.Length > 0)
                await ExecutionQueueModelRegistration.ReserveDeclaredResourcesAsync(_db, resources, ct);
            foreach (var context in executableContexts)
            {
                var unit = readyUnits.GetValueOrDefault((context.ApplicationConnector.BusinessApplicationId, context.ApplicationConnector.ConnectorId));
                var prepared = reconciliationScope is not null && !reconciliationScope.AllowsAccount(context.Account.Id)
                    ? reconciliationScope.PreparedAccounts.Single(binding => binding.AccountId == context.Account.Id
                        && binding.RecipientId == context.Link.Id)
                    : null;
                context.Link.BusinessApplicationConnector = context.ApplicationConnector;
                context.Link.AccountTechnicalConnection = context.AccountTechnicalConnection;
                generatedTasks += await GenerateTasksAsync(
                    person,
                    context.Account,
                    context.Link,
                    reason,
                    ct,
                    removedTechnicalPermissionIds,
                    internalOriginExecutionQueueItemId,
                    reconciliationScope: prepared is not null
                        ? new(prepared.RoleIds.ToArray(), prepared.PermissionIds.ToArray(), prepared.RoleIds, prepared.PermissionIds)
                        : unit is not null ? new([], unit.TechnicalPermissionIds.ToArray(), [], unit.GrantTechnicalPermissionIds) : resolvedScope,
                    removalCandidates: prepared is not null ? new([], [])
                        : unit is not null ? new([], unit.RemovedTechnicalPermissionIds?.ToArray() ?? []) : removalScope,
                    progress: progress);
                closureCandidateIds.Add(context.Link.Id);
            }
            await _db.SaveChangesAsync(ct);
            await AgileDerivedPermissionCounter.RefreshPersonAsync(_db, personId, ct);
            reconciliationResult = progress.Build(person, generatedTasks,
                pendingLogicalAccountResolution: formalAccountCauses.Count > 0
                    && formalAccountCauses.Count == progress.MissingRecipients
                    && progress.OnlyRecipientIssues, appliedChange: formalAccountCauses.Count > 0);
            if (unappliedReturn is not null)
                reconciliationResult = reconciliationResult with
                {
                    Message = reconciliationResult.Message + $" Se omitieron {unappliedReturn.RoleIds.Length + unappliedReturn.PermissionIds.Length} compensaciones de otorgamientos no despachados en la ida; esto no acredita presencia ni ausencia física."
                };
            if (synchronizePhysicalState && progress.Issues.Count == 0 && generatedTasks > 0)
                reconciliationResult = reconciliationResult with
                {
                    Message = $"Se enviaron {generatedTasks} consultas físicas y {reconciliationResult.GeneratedIdentityTasks} verificaciones de identidad al Worker. Los cambios vigentes continuarán después de completar todas las consultas."
                };
            if (synchronousOrigin is not null)
            {
                var blocked = reconciliationResult.IsBlocked;
                synchronousOrigin.Status = blocked ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed;
                synchronousOrigin.ErrorMessage = blocked ? reconciliationResult.Message : string.Empty;
                synchronousOrigin.FinishedAt = DateTimeOffset.UtcNow;
                synchronousOrigin.ProgressPercent = blocked ? 0 : 100;
                synchronousOrigin.ProgressCurrent = blocked ? 0 : 1;
                synchronousOrigin.ProgressTotal = 1;
                synchronousOrigin.LastProgressAt = synchronousOrigin.FinishedAt;
                synchronousOrigin.ProgressMessage = reconciliationResult.Message;
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(synchronousOrigin.ResultJson)
                    ?? throw new InvalidOperationException("La reconciliación directa no conservó su alcance.");
                synchronousOrigin.ResultJson = checkpoint.Write(
                    JsonSerializer.Serialize(new { success = !blocked, reconciliation = reconciliationResult }));
                await _db.SaveChangesAsync(ct);
            }
        }, cancellationToken, IsolationLevel.Serializable);
        if (reconciliationResult is { IsBlocked: false } && !synchronizePhysicalState)
            foreach (var recipientId in closureCandidateIds)
                await TryCloseUnusedRecipientAsync(recipientId, cancellationToken, internalOriginExecutionQueueItemId);
        return reconciliationResult
               ?? throw new InvalidOperationException("La reconciliación no produjo un resultado persistible.");
    }

    private Task<long?> ResolvePersonIdAsync(
        Guid personId,
        CancellationToken cancellationToken
    )
    {
        return _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending)
            .Where(x => x.PublicId == personId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<(long PersonId, long AccountId)?> ResolveAccountIdsAsync(
        Guid personId,
        Guid accountId,
        CancellationToken cancellationToken
    )
    {
        var ids = await (
            from account in _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            join person in _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending) on account.PersonId equals person.Id
            where person.PublicId == personId && !person.IsDeleted
                  && account.PublicId == accountId && !account.IsDeleted
            select new { PersonId = person.Id, AccountId = account.Id })
            .FirstOrDefaultAsync(cancellationToken);
        return ids is null ? null : (ids.PersonId, ids.AccountId);
    }

    private async Task<(long PersonId, long ApplicationConnectorAccountRecipientId)?> ResolveApplicationConnectorAccountRecipientIdsAsync(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        CancellationToken cancellationToken,
        bool includeRetired = false
    )
    {
        var ids = await (
            from link in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters() on link.BusinessApplicationConnectorId equals applicationConnector.Id
            join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
            join person in _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending) on link.PersonId equals person.Id
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on applicationConnector.BusinessApplicationId equals application.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on applicationConnector.ConnectorId equals connector.Id
            where person.PublicId == personId && !person.IsDeleted
                  && account.PublicId == accountId && !account.IsDeleted
                  && application.PublicId == businessApplicationId && !application.IsDeleted
                  && connector.PublicId == connectorId && !connector.IsDeleted
                  && !applicationConnector.IsDeleted && !accountTechnicalConnection.IsDeleted
                  && (!link.IsDeleted || (includeRetired && link.RetirementSnapshotJson != "{}"))
                  && account.PersonId == person.Id
            select new { PersonId = person.Id, ApplicationConnectorAccountRecipientId = link.Id })
            .OrderByDescending(x => x.ApplicationConnectorAccountRecipientId).FirstOrDefaultAsync(cancellationToken);
        return ids is null ? null : (ids.PersonId, ids.ApplicationConnectorAccountRecipientId);
    }

    private AccessDeviation RegisterRecipientAccountDeviation(
        List<AccessDeviation> deviations,
        long personId,
        long technicalPlatformId,
        long businessApplicationId,
        long businessApplicationConnectorId,
        int candidateAccountCount,
        DateTimeOffset detectedAt,
        LogicalAccountRequirementStatus requirementStatus,
        bool preservePending
    )
    {
        var isMissing = candidateAccountCount <= 1;
        var deviationType = isMissing
            ? AccessDeviationTypes.MissingRecipientAccount
            : AccessDeviationTypes.AmbiguousRecipientAccount;
        var deviationNumber = $"CTA-REC-{personId}-{businessApplicationConnectorId}-{(isMissing ? "SIN" : "MULTIPLE")}";
        var deviation = deviations.FirstOrDefault(x => x.DeviationNumber == deviationNumber);
        var carryReview = preservePending && deviation is { IsDeleted: false }
            && ActiveRecipientAccountDeviationStatuses.Contains(deviation.Status);
        if (deviation is null)
        {
            deviation = new AccessDeviation { DeviationNumber = deviationNumber };
            deviations.Add(deviation);
            _db.AccessDeviations.Add(deviation);
        }

        deviation.IsDeleted = false;
        deviation.DeletedAt = null;
        deviation.DeviationType = deviationType;
        if (!carryReview)
            deviation.Status = AccessDeviationStatuses.Open;
        deviation.Severity = "Medium";
        deviation.PersonId = personId;
        deviation.AccountId = null;
        deviation.TechnicalPlatformId = technicalPlatformId;
        deviation.BusinessApplicationId = businessApplicationId;
        deviation.BusinessApplicationConnectorId = businessApplicationConnectorId;
        deviation.TechnicalPermissionId = null;
        deviation.Description = requirementStatus switch
        {
            LogicalAccountRequirementStatus.AmbiguousAccount =>
                $"La Identidad tiene acceso esperado para la vinculación Aplicación-Conector y existen {candidateAccountCount} Cuentas candidatas. Se requiere una selección explícita.",
            LogicalAccountRequirementStatus.UnavailableRecipient =>
                "La vinculación Aplicación-Conector tiene un receptor retirado o no operable y requiere revisión.",
            LogicalAccountRequirementStatus.UnlinkedAccount when candidateAccountCount == 1 =>
                "Existe una única Cuenta compatible para el Conector y está pendiente aplicar su vínculo receptor en la Aplicación.",
            LogicalAccountRequirementStatus.UnlinkedAccount =>
                "La selección de Cuenta receptora del Conector está pendiente dentro del alcance del cambio.",
            _ => "La Identidad tiene acceso esperado para la vinculación Aplicación-Conector y todavía no tiene una Cuenta candidata asociada al Conector y Conexión Técnica de destino."
        };
        deviation.RecommendedAction = isMissing
            ? "Active o vincule una Cuenta compatible y selecciónela desde la Identidad o desde esta incidencia."
            : "Seleccione de forma explícita una Cuenta receptora desde la Identidad o desde esta incidencia.";
        if (!carryReview)
        {
            deviation.ResolutionNotes = string.Empty;
            deviation.UpdatedAt = detectedAt;
            deviation.SourceDetectedAt = detectedAt;
            deviation.SourceEvidenceAt = detectedAt;
        }

        CloseRecipientAccountDeviations(
            deviations.Where(x => x.DeviationType != deviationType).ToList(),
            businessApplicationConnectorId,
            "La condición anterior cambió y fue reemplazada por una nueva incidencia de Cuenta receptora.",
            detectedAt);
        return deviation;
    }

    private static void CloseRecipientAccountDeviations(
        IReadOnlyList<AccessDeviation> deviations,
        long businessApplicationConnectorId,
        string resolution,
        DateTimeOffset resolvedAt,
        long? accountId = null
    )
    {
        foreach (var deviation in deviations.Where(x =>
                     !x.IsDeleted
                     && x.BusinessApplicationConnectorId == businessApplicationConnectorId
                     && ActiveRecipientAccountDeviationStatuses.Contains(x.Status)))
        {
            deviation.Status = AccessDeviationStatuses.Closed;
            if (accountId.HasValue)
            {
                deviation.AccountId = accountId;
            }
            deviation.ResolutionNotes = resolution;
            deviation.UpdatedAt = resolvedAt;
        }
    }

    private async Task EnsureIdentityResolutionForManualRecipientAsync(
        Person person, Account account, ApplicationConnectorAccountRecipient link,
        string reason, OperationReasonContext reasonContext, long? originExecutionQueueItemId,
        CancellationToken cancellationToken)
    {
        var relation = link.AccountTechnicalConnection;
        var definition = link.BusinessApplicationConnector;
        if (relation is null || definition is null
            || relation.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.PendingResolution)
            return;

        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection)
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == definition.ConnectorId, cancellationToken);
        if (connector is null)
            throw new InvalidOperationException("El Conector de la Cuenta no está disponible para verificar su identidad.");

        var hasAutomaticResolution = ConnectorAccountIdentification.CanResolve(connector);
        var existingTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                && x.AccountTechnicalConnectionId == relation.Id
                && x.RemediationType == "GovernedAccountResolveOrLink"
                && ActiveTaskStatuses.Contains(x.Status), cancellationToken);
        if (existingTask is not null)
        {
            AdvanceAutomaticTaskWithSatisfiedApprovals(existingTask);
            return;
        }

        var task = new AccessRemediationTask
        {
            TaskNumber = $"AAR-{relation.Id}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            RemediationType = "GovernedAccountResolveOrLink",
            RecommendedAction = "Resolver y vincular la Cuenta externa existente en el Conector",
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = definition.BusinessApplicationId,
            PersonId = person.Id,
            AccountId = account.Id,
            ApplicationConnectorAccountRecipientId = link.Id,
            ConnectorId = connector.Id,
            AccountTechnicalConnectionId = relation.Id,
            Status = ResolveInitialTaskStatus(hasAutomaticResolution, requiredApprovalCount: 0),
            Comment = "La identidad externa se verifica aunque no exista todavía una diferencia de permisos.",
            Justification = reason,
            OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext),
            IsAutomatic = hasAutomaticResolution,
            IsDryRunOnly = !hasAutomaticResolution
        };
        task.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
        _db.AccessRemediationTasks.Add(task);
        await _db.SaveChangesAsync(cancellationToken);
        await AccessRemediationTaskOriginRecorder.RecordAsync(_db, task, originExecutionQueueItemId, cancellationToken);
        if (hasAutomaticResolution)
        {
            await _automaticRemediation.TryQueueAsync(task,
                "ApplicationConnectorAccountRecipientAccess.IdentityResolution", cancellationToken,
                shouldResolveUndecided: true, originExecutionQueueItemId: originExecutionQueueItemId);
        }
    }

    private async Task<int> GenerateTasksAsync(
        Person person,
        Account account,
        ApplicationConnectorAccountRecipient link,
        string reason,
        CancellationToken cancellationToken,
        IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
        long? originExecutionQueueItemId = null,
        IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
        ResolvedReconciliationScope? reconciliationScope = null,
        ResolvedReconciliationScope? removalCandidates = null,
        PolicyAccessReconciliationProgress? progress = null,
        OperationReasonContext? reasonContext = null
    )
    {
        var effectiveAt = DateTimeOffset.UtcNow;
        var affectedPublicIds = affectedTechnicalPermissionIds?
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToArray() ?? [];
        var scopedPermissionIds = reconciliationScope?.PermissionIds ?? [];
        var scopedRoleIds = reconciliationScope?.RoleIds ?? [];
        var limitToAffectedAccess = reconciliationScope is not null || affectedTechnicalPermissionIds is not null;
        var affectedPermissionIds = limitToAffectedAccess
            ? await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && (affectedPublicIds.Contains(x.PublicId) || scopedPermissionIds.Contains(x.Id))
                            && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                            && x.ConnectorId == link.BusinessApplicationConnector.ConnectorId)
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken)
            : [];
        var affectedRoleIds = limitToAffectedAccess
            ? await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && scopedRoleIds.Contains(x.Id)
                            && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                            && x.ConnectorId == link.BusinessApplicationConnector.ConnectorId)
                .Select(x => x.Id).ToArrayAsync(cancellationToken)
            : [];
        if (limitToAffectedAccess && affectedPermissionIds.Length == 0 && affectedRoleIds.Length == 0)
        {
            return 0;
        }
        var affectedPermissionIdSet = affectedPermissionIds.ToHashSet();
        if (progress is not null) progress.EvaluatedRecipients++;
        var affectedRoleIdSet = affectedRoleIds.ToHashSet();
        if (reconciliationScope is null
            || (reconciliationScope.GrantRoleIds?.Count ?? affectedRoleIds.Length) > 0
            || (reconciliationScope.GrantPermissionIds?.Count ?? affectedPermissionIds.Length) > 0)
            await AlignKnownIdentityTaskForReconciliationAsync(
                link.AccountTechnicalConnection,
                originExecutionQueueItemId,
                cancellationToken);
        var calculation = await _effectiveAccess.CalculateAsync(person.Id, effectiveAt, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado de la Identidad.");
        var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(
            calculation,
            link.BusinessApplicationConnector.BusinessApplicationId,
            account.TechnicalPlatformId,
            link.BusinessApplicationConnector.ConnectorId,
            account.Id,
            TechnicalPermissionOperationTypes.Grant,
            cancellationToken);
        var linkAcceptsDesiredAccess = ActiveEntityStatuses.Contains(account.Status)
                                       && ActiveEntityStatuses.Contains(link.Status);
        HashSet<long> desiredRoleIds = linkAcceptsDesiredAccess
            ? expected.Roles.Keys.Where(x => !limitToAffectedAccess || affectedRoleIdSet.Contains(x)).ToHashSet()
            : [];
        HashSet<long> desiredPermissionIds = linkAcceptsDesiredAccess
            ? expected.Permissions.Keys
                .Where(x => !limitToAffectedAccess || affectedPermissionIdSet.Contains(x))
                .ToHashSet()
            : [];
        var observedPermissionAssignmentsQuery =
            from assignment in _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
            join permission in _db.TechnicalPermissions.IgnoreQueryFilters() on assignment.TechnicalPermissionId equals permission.Id
            join connector in _db.Connectors.IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
            where !assignment.IsDeleted && assignment.AccountId == account.Id
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && !permission.IsDeleted && !connector.IsDeleted
                  && permission.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                  && permission.ConnectorId == link.BusinessApplicationConnector.ConnectorId
                  && connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId
            select assignment;
        if (limitToAffectedAccess)
        {
            observedPermissionAssignmentsQuery = observedPermissionAssignmentsQuery
                .Where(x => affectedPermissionIds.Contains(x.TechnicalPermissionId));
        }
        var observedPermissionAssignments = await observedPermissionAssignmentsQuery.ToListAsync(cancellationToken);
        List<AccountTechnicalRoleAssignment> observedRoleAssignments = [];
        {
            observedRoleAssignments = await (
                from assignment in _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
                join role in _db.TechnicalRoles.IgnoreQueryFilters() on assignment.TechnicalRoleId equals role.Id
                join connector in _db.Connectors.IgnoreQueryFilters() on role.ConnectorId equals connector.Id
                where !assignment.IsDeleted && assignment.AccountId == account.Id
                      && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                      && !role.IsDeleted && !connector.IsDeleted
                      && role.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                      && role.ConnectorId == link.BusinessApplicationConnector.ConnectorId
                      && connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId
                select assignment).ToListAsync(cancellationToken);
            if (limitToAffectedAccess)
                observedRoleAssignments = observedRoleAssignments.Where(x => affectedRoleIdSet.Contains(x.TechnicalRoleId)).ToList();
        }
        var observedPermissionIds = observedPermissionAssignments.Select(x => x.TechnicalPermissionId).Distinct().ToHashSet();
        var observedRoleIds = observedRoleAssignments.Select(x => x.TechnicalRoleId).Distinct().ToHashSet();

        if (linkAcceptsDesiredAccess)
        {
            foreach (var target in expected.Roles.Values.Where(x => !limitToAffectedAccess || affectedRoleIdSet.Contains(x.TargetId)))
            {
                await _assignmentState.SynchronizeRoleJustificationsAsync(
                    account.Id,
                    link.Id,
                    target.TargetId,
                    target.AssignmentSources.Where(x => TechnicalAccessAssignmentStateService.IsModelManagedSourceType(x.SourceType)).ToArray(),
                    "La ruta causal dejó de formar parte del acceso esperado de la Identidad.",
                    cancellationToken);
            }
            foreach (var target in expected.Permissions.Values.Where(x =>
                         !limitToAffectedAccess || affectedPermissionIdSet.Contains(x.TargetId)))
            {
                await _assignmentState.SynchronizePermissionJustificationsAsync(
                    account.Id,
                    link.Id,
                    target.TargetId,
                    target.AssignmentSources.Where(x => TechnicalAccessAssignmentStateService.IsModelManagedSourceType(x.SourceType)).ToArray(),
                    "La ruta causal dejó de formar parte del acceso esperado de la Identidad.",
                    cancellationToken);
            }
        }
        var roleIdsToPreserve = desiredRoleIds;
        if (limitToAffectedAccess)
        {
            var unrelatedRoleIds = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == account.Id
                            && x.ApplicationConnectorAccountRecipientId == link.Id
                            && !affectedRoleIds.Contains(x.TechnicalRoleId))
                .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
            roleIdsToPreserve = unrelatedRoleIds.Concat(desiredRoleIds).ToHashSet();
        }
        await _assignmentState.CloseMissingModelManagedRoleJustificationsAsync(
            account.Id, link.Id, roleIdsToPreserve,
            "El Rol Técnico físico dejó de formar parte del acceso esperado de la Identidad.", cancellationToken);
        var permissionIdsToPreserve = desiredPermissionIds;
        if (limitToAffectedAccess)
        {
            var unrelatedAssignmentIds = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.AccountId == account.Id
                            && x.ApplicationConnectorAccountRecipientId == link.Id
                            && !affectedPermissionIds.Contains(x.TechnicalPermissionId))
                .Select(x => x.TechnicalPermissionId)
                .Distinct()
                .ToArrayAsync(cancellationToken);
            permissionIdsToPreserve = unrelatedAssignmentIds.Concat(desiredPermissionIds).ToHashSet();
        }
        await _assignmentState.CloseMissingModelManagedPermissionJustificationsAsync(
            account.Id,
            link.Id,
            permissionIdsToPreserve,
            "El Permiso Técnico físico dejó de formar parte del acceso esperado de la Identidad.",
            cancellationToken);

        var pendingTasks = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ApplicationConnectorAccountRecipientId == link.Id
                        && (x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue)
                        && (ActiveTaskStatuses.Contains(x.Status) || x.Status == AccessRemediationStatuses.Failed))
            .ToListAsync(cancellationToken);
        foreach (var pendingTask in pendingTasks)
        {
            if (limitToAffectedAccess
                && !(pendingTask.TechnicalPermissionId.HasValue
                     && affectedPermissionIdSet.Contains(pendingTask.TechnicalPermissionId.Value))
                && !(pendingTask.TechnicalRoleId.HasValue
                     && affectedRoleIdSet.Contains(pendingTask.TechnicalRoleId.Value)))
            {
                continue;
            }
            var targetDesired = pendingTask.TechnicalRoleId.HasValue
                ? desiredRoleIds.Contains(pendingTask.TechnicalRoleId.Value)
                : pendingTask.TechnicalPermissionId.HasValue
                  && desiredPermissionIds.Contains(pendingTask.TechnicalPermissionId.Value);
            var isGrant = pendingTask.RemediationType.EndsWith("Grant", StringComparison.OrdinalIgnoreCase);
            var isRevoke = pendingTask.RemediationType.EndsWith("Revoke", StringComparison.OrdinalIgnoreCase);
            var operationAllowed = isGrant
                ? pendingTask.TechnicalRoleId.HasValue
                    ? reconciliationScope?.GrantRoleIds is null || reconciliationScope.GrantRoleIds.Contains(pendingTask.TechnicalRoleId.Value)
                    : reconciliationScope?.GrantPermissionIds is null || reconciliationScope.GrantPermissionIds.Contains(pendingTask.TechnicalPermissionId!.Value)
                : isRevoke && (!limitToAffectedAccess || (pendingTask.TechnicalRoleId.HasValue
                    ? removalCandidates?.RoleIds.Contains(pendingTask.TechnicalRoleId.Value) == true
                    : removalCandidates?.PermissionIds.Contains(pendingTask.TechnicalPermissionId!.Value) == true));
            if ((isGrant && !targetDesired) || (isRevoke && targetDesired))
            {
                await TryCancelAccessRemediationTaskBeforePlatformAsync(
                    pendingTask,
                    "Cancelada porque cambió el acceso esperado.",
                    originExecutionQueueItemId,
                    cancellationToken);
            }
            else if (pendingTask.Status != AccessRemediationStatuses.Failed && operationAllowed && progress is not null && (isGrant || isRevoke)
                     && (isGrant
                         ? (pendingTask.TechnicalRoleId.HasValue
                             ? reconciliationScope?.GrantRoleIds is null || reconciliationScope.GrantRoleIds.Contains(pendingTask.TechnicalRoleId.Value)
                             : reconciliationScope?.GrantPermissionIds is null || reconciliationScope.GrantPermissionIds.Contains(pendingTask.TechnicalPermissionId!.Value))
                         : !limitToAffectedAccess || (pendingTask.TechnicalRoleId.HasValue
                             ? removalCandidates?.RoleIds.Contains(pendingTask.TechnicalRoleId.Value) == true
                             : removalCandidates?.PermissionIds.Contains(pendingTask.TechnicalPermissionId!.Value) == true)))
            {
                var targetName = pendingTask.TechnicalRoleId.HasValue
                    ? await _db.TechnicalRoles.IgnoreQueryFilters().Where(x => x.Id == pendingTask.TechnicalRoleId)
                        .Select(x => x.Name).SingleAsync(cancellationToken)
                    : await _db.TechnicalPermissions.IgnoreQueryFilters().Where(x => x.Id == pendingTask.TechnicalPermissionId)
                        .Select(x => x.Name).SingleAsync(cancellationToken);
                progress.Record(pendingTask, targetName, isGrant ? "Grant" : "Revoke", created: false);
                await AccessRemediationTaskOriginRecorder.RecordAsync(_db, pendingTask, originExecutionQueueItemId, cancellationToken);
            }
        }
        await _db.SaveChangesAsync(cancellationToken);

        var roleGrants = desiredRoleIds.Except(observedRoleIds)
            .Where(x => reconciliationScope?.GrantRoleIds is null || reconciliationScope.GrantRoleIds.Contains(x)).ToArray();
        var permissionGrants = desiredPermissionIds.Except(observedPermissionIds)
            .Where(x => reconciliationScope?.GrantPermissionIds is null || reconciliationScope.GrantPermissionIds.Contains(x)).ToArray();
        var roleRevocations = observedRoleAssignments
            .Where(x => x.DesiredState == TechnicalAccessAssignmentStates.Absent
                        && (!limitToAffectedAccess || removalCandidates?.RoleIds.Contains(x.TechnicalRoleId) == true))
            .ToArray();
        var permissionRevocations = observedPermissionAssignments
            .Where(x => x.DesiredState == TechnicalAccessAssignmentStates.Absent
                        && (!limitToAffectedAccess || removalCandidates?.PermissionIds.Contains(x.TechnicalPermissionId) == true))
            .ToArray();
        // El delta gobernado es candidato a consulta, no evidencia de presencia ni ausencia.
        var removedPublicIds = removedTechnicalPermissionIds?.ToArray() ?? [];
        var candidatePermissionIds = removalCandidates?.PermissionIds ?? [];
        var candidateRoleIds = removalCandidates?.RoleIds ?? [];
        var removedPermissionIds = await _db.TechnicalPermissions.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (removedPublicIds.Contains(x.PublicId) || candidatePermissionIds.Contains(x.Id))
                        && (!limitToAffectedAccess || affectedPermissionIds.Contains(x.Id))
                        && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                        && x.ConnectorId == link.BusinessApplicationConnector.ConnectorId)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var removedPermissionAssignments = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccountId == account.Id && removedPermissionIds.Contains(x.TechnicalPermissionId))
            .ToDictionaryAsync(x => x.TechnicalPermissionId, cancellationToken);
        var satisfiedPermissionRevocations = removedPermissionAssignments.Values.Where(x =>
            link.Status != RecipientRetirementSnapshot.Retiring
            && x.ObservedState == TechnicalAccessAssignmentStates.Absent
            && (x.LastObservedAt.HasValue || x.LastVerifiedAt.HasValue)).ToArray();
        foreach (var assignment in satisfiedPermissionRevocations)
            await RecordSatisfiedRevocationOriginAsync(account.Id, link.Id, null,
                assignment.TechnicalPermissionId, originExecutionQueueItemId, cancellationToken);
        var unobservedRevocations = removedPermissionIds
            .Except(desiredPermissionIds)
            .Except(permissionRevocations.Select(x => x.TechnicalPermissionId))
            .Except(satisfiedPermissionRevocations.Select(x => x.TechnicalPermissionId))
            .ToArray();
        var removedRoleIds = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && candidateRoleIds.Contains(x.Id)
                        && (!limitToAffectedAccess || affectedRoleIds.Contains(x.Id))
                        && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                        && x.ConnectorId == link.BusinessApplicationConnector.ConnectorId)
            .Select(x => x.Id).ToArrayAsync(cancellationToken);
        var removedRoleAssignments = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccountId == account.Id && removedRoleIds.Contains(x.TechnicalRoleId))
            .ToDictionaryAsync(x => x.TechnicalRoleId, cancellationToken);
        var satisfiedRoleRevocations = removedRoleAssignments.Values.Where(x =>
            link.Status != RecipientRetirementSnapshot.Retiring
            && x.ObservedState == TechnicalAccessAssignmentStates.Absent
            && (x.LastObservedAt.HasValue || x.LastVerifiedAt.HasValue)).ToArray();
        foreach (var assignment in satisfiedRoleRevocations)
            await RecordSatisfiedRevocationOriginAsync(account.Id, link.Id,
                assignment.TechnicalRoleId, null, originExecutionQueueItemId, cancellationToken);
        var unobservedRoleRevocations = removedRoleIds.Except(desiredRoleIds)
            .Except(roleRevocations.Select(x => x.TechnicalRoleId))
            .Except(satisfiedRoleRevocations.Select(x => x.TechnicalRoleId)).ToArray();
        var roleIds = roleGrants.Concat(roleRevocations.Select(x => x.TechnicalRoleId))
            .Concat(unobservedRoleRevocations).Distinct().ToArray();
        var permissionIds = permissionGrants.Concat(permissionRevocations.Select(x => x.TechnicalPermissionId))
            .Concat(unobservedRevocations).Distinct().ToArray();
        var roles = await _db.TechnicalRoles.IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.IgnoreQueryFilters()
            .Where(x => permissionIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var generatedTasks = 0;
        foreach (var roleId in roleGrants)
        {
            if (roles.TryGetValue(roleId, out var role))
            {
                generatedTasks += await AddRoleTaskIfMissingAsync(
                    person,
                    account,
                    link,
                    role,
                    "Grant",
                    reason,
                    expected.Roles[roleId],
                    cancellationToken, originExecutionQueueItemId, progress, reasonContext) ? 1 : 0;
            }
        }
        foreach (var permissionId in permissionGrants)
        {
            if (permissions.TryGetValue(permissionId, out var permission))
            {
                generatedTasks += await AddTaskIfMissingAsync(
                    person,
                    account,
                    link,
                    permission,
                    "Grant",
                    reason,
                    expected.Permissions[permissionId],
                    cancellationToken, originExecutionQueueItemId, progress, reasonContext) ? 1 : 0;
            }
        }
        foreach (var assignment in roleRevocations)
        {
            if (roles.TryGetValue(assignment.TechnicalRoleId, out var role))
            {
                var sources = link.Status == RecipientRetirementSnapshot.Retiring
                    ? [] : await LoadRoleRevocationSourcesAsync(assignment.Id, cancellationToken);
                generatedTasks += await AddRoleTaskIfMissingAsync(
                    person,
                    account,
                    link,
                    role,
                    "Revoke",
                    reason,
                    new ExpectedPhysicalTarget(TechnicalRoleResolvedKinds.TechnicalRole, role.Id, sources),
                    cancellationToken, originExecutionQueueItemId, progress, reasonContext) ? 1 : 0;
            }
        }
        foreach (var assignment in permissionRevocations)
        {
            if (permissions.TryGetValue(assignment.TechnicalPermissionId, out var permission))
            {
                var sources = link.Status == RecipientRetirementSnapshot.Retiring
                    ? [] : await LoadPermissionRevocationSourcesAsync(assignment.Id, cancellationToken);
                generatedTasks += await AddTaskIfMissingAsync(
                    person,
                    account,
                    link,
                    permission,
                    "Revoke",
                    reason,
                    new ExpectedPhysicalTarget(TechnicalRoleResolvedKinds.TechnicalPermission, permission.Id, sources),
                    cancellationToken, originExecutionQueueItemId, progress, reasonContext) ? 1 : 0;
            }
        }
        foreach (var permissionId in unobservedRevocations)
        {
            if (permissions.TryGetValue(permissionId, out var permission))
            {
                var sources = link.Status != RecipientRetirementSnapshot.Retiring
                    && removedPermissionAssignments.TryGetValue(permissionId, out var assignment)
                    ? await LoadPermissionRevocationSourcesAsync(assignment.Id, cancellationToken) : [];
                generatedTasks += await AddTaskIfMissingAsync(
                    person, account, link, permission, "Revoke", reason,
                    new ExpectedPhysicalTarget(TechnicalRoleResolvedKinds.TechnicalPermission, permission.Id, sources),
                    cancellationToken, originExecutionQueueItemId, progress, reasonContext) ? 1 : 0;
            }
        }
        foreach (var roleId in unobservedRoleRevocations)
        {
            if (roles.TryGetValue(roleId, out var role))
            {
                var sources = link.Status != RecipientRetirementSnapshot.Retiring
                    && removedRoleAssignments.TryGetValue(roleId, out var assignment)
                    ? await LoadRoleRevocationSourcesAsync(assignment.Id, cancellationToken) : [];
                generatedTasks += await AddRoleTaskIfMissingAsync(
                    person, account, link, role, "Revoke", reason,
                    new ExpectedPhysicalTarget(TechnicalRoleResolvedKinds.TechnicalRole, role.Id, sources),
                    cancellationToken, originExecutionQueueItemId, progress, reasonContext) ? 1 : 0;
            }
        }
        return generatedTasks;
    }

    private async Task<bool> AddTaskIfMissingAsync(
        Person person,
        Account account,
        ApplicationConnectorAccountRecipient link,
        TechnicalPermission permission,
        string operation,
        string reason,
        ExpectedPhysicalTarget expectedTarget,
        CancellationToken cancellationToken,
        long? originExecutionQueueItemId = null,
        PolicyAccessReconciliationProgress? progress = null,
        OperationReasonContext? reasonContext = null
    )
    {
        if (operation == TechnicalPermissionOperationTypes.Revoke
            && !(await _assignmentState.EvaluatePermissionRevocationAsync(
                account.Id, permission.Id, expectedTarget.AssignmentSources, cancellationToken)).PhysicalRevokeRequired)
        {
            await RecordSatisfiedRevocationOriginAsync(account.Id, link.Id, null, permission.Id,
                originExecutionQueueItemId, cancellationToken);
            return false;
        }

        var connectorLink = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                                      && x.ConnectorId == permission.ConnectorId, cancellationToken);
        if (connectorLink is null)
        {
            throw new InvalidOperationException($"El Conector del Permiso Técnico {permission.Name} no está habilitado para la Aplicación seleccionada.");
        }

        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection)
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == permission.ConnectorId, cancellationToken)
            ?? throw new InvalidOperationException($"El Conector del Permiso Técnico {permission.Name} no existe o fue eliminado.");
        var accountTechnicalConnection = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ConnectorId == connector.Id, cancellationToken);
        if (accountTechnicalConnection is null)
        {
            accountTechnicalConnection = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ConnectorId = connector.Id,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "Acceso esperado"
            };
            _db.AccountTechnicalConnections.Add(accountTechnicalConnection);
            await _db.SaveChangesAsync(cancellationToken);
        }

        var hasAutomaticResolution = ConnectorAccountIdentification.CanResolve(connector);
        var activeIdentityTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountTechnicalConnectionId == accountTechnicalConnection.Id
                                      && x.RemediationType == "GovernedAccountResolveOrLink"
                                      && ActiveTaskStatuses.Contains(x.Status), cancellationToken);
        var identityTaskCreated = false;
        if (activeIdentityTask is not null)
        {
            AdvanceAutomaticTaskWithSatisfiedApprovals(activeIdentityTask);
            await AlignIdentityTaskWithKnownResolutionAsync(
                activeIdentityTask,
                accountTechnicalConnection,
                cancellationToken);
        }
        if (accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution
            && activeIdentityTask is null)
        {
            activeIdentityTask = new AccessRemediationTask
            {
                TaskNumber = $"AAR-{accountTechnicalConnection.Id}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                RemediationType = "GovernedAccountResolveOrLink",
                RecommendedAction = "Resolver y vincular la Cuenta externa existente en el Conector",
                TechnicalPlatformId = account.TechnicalPlatformId,
                BusinessApplicationId = link.BusinessApplicationConnector.BusinessApplicationId,
                PersonId = person.Id,
                AccountId = account.Id,
                ApplicationConnectorAccountRecipientId = link.Id,
                ConnectorId = permission.ConnectorId,
                AccountTechnicalConnectionId = accountTechnicalConnection.Id,
                Status = ResolveInitialTaskStatus(hasAutomaticResolution, requiredApprovalCount: 0),
                Comment = "La Cuenta externa debe existir y quedar vinculada a una identidad verificada antes de modificar sus Permisos Técnicos. SATAxis no creará la Cuenta física.",
                Justification = reason,
                OperationReasonContextJson = reasonContext is null ? string.Empty : OperationReasonContextStorage.Write(reasonContext),
                IsAutomatic = hasAutomaticResolution,
                IsDryRunOnly = !hasAutomaticResolution
            };
            activeIdentityTask.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
            _db.AccessRemediationTasks.Add(activeIdentityTask);
            identityTaskCreated = true;
        }

        if (activeIdentityTask is not null)
        {
            await _db.SaveChangesAsync(cancellationToken);
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, activeIdentityTask, originExecutionQueueItemId, cancellationToken);
            progress?.Record(activeIdentityTask, account.Username, "ResolveIdentity", identityTaskCreated);
            if (hasAutomaticResolution
                && accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution)
            {
                await _automaticRemediation.TryQueueAsync(
                    activeIdentityTask,
                    "ApplicationConnectorAccountRecipientAccess.IdentityResolution",
                    cancellationToken,
                    shouldResolveUndecided: true,
                    originExecutionQueueItemId: originExecutionQueueItemId);
            }
        }

        var remediationType = operation == "Revoke" ? "GovernedPermissionRevoke" : "GovernedPermissionGrant";
        var operationType = operation == "Revoke"
            ? TechnicalPermissionOperationTypes.Revoke
            : TechnicalPermissionOperationTypes.Grant;
        var basePolicy = await _governancePolicies.ResolveForTechnicalPermissionAsync(
            permission.Id, operationType, cancellationToken);
        var effectivePolicy = basePolicy;
        var operationPlan = await PlanPermissionOperationAsync(
            permission,
            connector,
            operationType,
            expectedTarget,
            cancellationToken);
        AccessRemediationTask? existingTask;
        while ((existingTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.ApplicationConnectorAccountRecipientId == link.Id
                                      && x.TechnicalPermissionId == permission.Id
                                      && x.RemediationType == remediationType
                                      && ActiveTaskStatuses.Contains(x.Status), cancellationToken)) is not null)
        {
            var refreshed = await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(_db, existingTask, async ct =>
            {
                existingTask.ApprovalOriginExecutionQueueItemId = originExecutionQueueItemId;
                if (reasonContext is not null && string.IsNullOrWhiteSpace(existingTask.OperationReasonContextJson)
                    && string.Equals(existingTask.Justification.Trim(), reason.Trim(), StringComparison.Ordinal))
                    existingTask.OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext);
                if (operationType == TechnicalPermissionOperationTypes.Revoke)
                {
                    var historical = await new AccessGovernancePolicyService(_db).ResolveForHistoricalTaskAsync(
                        existingTask, expectedTarget.AssignmentSources, person.Id, originExecutionQueueItemId, ct);
                    expectedTarget = expectedTarget with { AssignmentSources = historical.Sources };
                    effectivePolicy = historical.Policy;
                }
                else
                    effectivePolicy = basePolicy;
                await RefreshTaskPlanAsync(existingTask, effectivePolicy, expectedTarget, operationPlan.SnapshotJson,
                    operationPlan.SnapshotHash, operationPlan.CanExecute, ct);
            }, cancellationToken);
            if (refreshed is null) continue;
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, existingTask, originExecutionQueueItemId, cancellationToken);
            if (refreshed.Value) await _automaticRemediation.TryQueueAsync(
                existingTask,
                "ApplicationConnectorAccountRecipientAccess",
                cancellationToken,
                shouldResolveUndecided: false, originExecutionQueueItemId: originExecutionQueueItemId);
            progress?.Record(existingTask, permission.Name, operation, created: false);
            return false;
        }

        var operationSnapshot = (Json: operationPlan.SnapshotJson, Hash: operationPlan.SnapshotHash);
        if (operationPlan.CanExecute)
            operationSnapshot = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, operationSnapshot, cancellationToken);
        var permissionTask = new AccessRemediationTask
        {
            ApprovalOriginExecutionQueueItemId = originExecutionQueueItemId,
            TaskNumber = $"AAP-{link.Id}-{permission.Id}-{operation}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            RemediationType = remediationType,
            RecommendedAction = operation == "Revoke"
                ? "Revocar el Permiso Técnico de la Cuenta"
                : "Asignar el Permiso Técnico a la Cuenta",
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = link.BusinessApplicationConnector.BusinessApplicationId,
            PersonId = person.Id,
            AccountId = account.Id,
            ApplicationConnectorAccountRecipientId = link.Id,
            ConnectorId = permission.ConnectorId,
            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
            TechnicalPermissionId = permission.Id,
            EffectiveOperationSnapshotJson = operationSnapshot.Json,
            EffectiveOperationHash = operationSnapshot.Hash,
            Status = ResolveInitialTaskStatus(operationPlan.CanExecute, effectivePolicy.RequiredApprovalCount),
            Comment = reason,
            Justification = reason,
            OperationReasonContextJson = reasonContext is null ? string.Empty : OperationReasonContextStorage.Write(reasonContext),
            AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(expectedTarget.AssignmentSources),
            IsAutomatic = operationPlan.CanExecute,
            IsDryRunOnly = !operationPlan.CanExecute
        };
        ApplyGovernance(permissionTask, effectivePolicy);
        permissionTask.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
        _db.AccessRemediationTasks.Add(permissionTask);
        await _db.SaveChangesAsync(cancellationToken);
        await AccessRemediationTaskOriginRecorder.RecordAsync(_db, permissionTask, originExecutionQueueItemId, cancellationToken);
        await _automaticRemediation.TryQueueAsync(
            permissionTask,
            "ApplicationConnectorAccountRecipientAccess",
            cancellationToken,
            shouldResolveUndecided: true, originExecutionQueueItemId: originExecutionQueueItemId);
        progress?.Record(permissionTask, permission.Name, operation, created: true);
        return true;
    }

    private async Task AlignKnownIdentityTaskForReconciliationAsync(
        AccountTechnicalConnection accountTechnicalConnection,
        long? originExecutionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        if (accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution)
        {
            return;
        }

        var activeIdentityTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountTechnicalConnectionId == accountTechnicalConnection.Id
                                      && x.RemediationType == "GovernedAccountResolveOrLink"
                                      && ActiveTaskStatuses.Contains(x.Status), cancellationToken);
        if (activeIdentityTask is null)
        {
            return;
        }

        AdvanceAutomaticTaskWithSatisfiedApprovals(activeIdentityTask);
        if (!await AlignIdentityTaskWithKnownResolutionAsync(
                activeIdentityTask,
                accountTechnicalConnection,
                cancellationToken))
        {
            return;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await AccessRemediationTaskOriginRecorder.RecordAsync(
            _db,
            activeIdentityTask,
            originExecutionQueueItemId,
            cancellationToken);
    }

    private async Task<bool> AlignIdentityTaskWithKnownResolutionAsync(
        AccessRemediationTask task,
        AccountTechnicalConnection accountTechnicalConnection,
        CancellationToken cancellationToken
    )
    {
        if (accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution)
        {
            return false;
        }

        var hasActiveQueueItem = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                           && x.EntityType == nameof(AccessRemediationTask)
                           && x.EntityId == task.Id
                           && ActiveQueueStatuses.Contains(x.Status), cancellationToken);
        if (hasActiveQueueItem)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (accountTechnicalConnection.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified
            or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
        {
            task.Status = AccessRemediationStatuses.Verified;
            task.ErrorMessage = string.Empty;
            task.ResultSummary = "La identidad externa ya se encuentra verificada para esta Cuenta.";
            task.ExecutedAt ??= accountTechnicalConnection.LastReconciledAt ?? now;
            task.VerifiedAt ??= accountTechnicalConnection.LastReconciledAt ?? now;
            task.UpdatedAt = now;
            return true;
        }

        if (!string.Equals(
                accountTechnicalConnection.LastOperationStatus,
                "IdentityResolutionBlocked",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var failureCode = AccessRemediationFailureCodes.ForIdentity(
            accountTechnicalConnection.ResolutionStatus);
        var cause = failureCode switch
        {
            AccessRemediationFailureCodes.IdentityNotFound =>
                "La última consulta no encontró la Cuenta externa dentro del alcance del Conector.",
            AccessRemediationFailureCodes.IdentityQueryFailed =>
                "La última consulta de identidad externa falló técnicamente; no demuestra que la Cuenta no exista.",
            AccessRemediationFailureCodes.IdentityConflict =>
                "La vinculación de identidad externa tiene un conflicto.",
            AccessRemediationFailureCodes.IdentityRecreated =>
                "La identidad externa cambió; no se reemplazará automáticamente la vinculación anterior.",
            AccessRemediationFailureCodes.IdentityConfigurationMissing =>
                "La vinculación externa sigue sin resolverse; revise su configuración.",
            _ => "La identidad externa no quedó verificada de forma inequívoca."
        };
        var message = cause
                      + " No se realizó una nueva consulta ni una modificación externa en este trabajo."
                      + " Corrija la causa y reintente manualmente.";
        task.Status = AccessRemediationStatuses.Failed;
        task.ErrorMessage = message;
        task.ResultSummary = JsonSerializer.Serialize(new
        {
            failureCode,
            externalMutationStarted = false,
            phase = "AntesDePlataforma",
            resolutionStatus = accountTechnicalConnection.ResolutionStatus,
            observedAt = accountTechnicalConnection.LastReconciledAt,
            message
        });
        task.UpdatedAt = now;
        return true;
    }

    private async Task<bool> AddRoleTaskIfMissingAsync(
        Person person,
        Account account,
        ApplicationConnectorAccountRecipient link,
        TechnicalRole role,
        string operation,
        string reason,
        ExpectedPhysicalTarget expectedTarget,
        CancellationToken cancellationToken,
        long? originExecutionQueueItemId = null,
        PolicyAccessReconciliationProgress? progress = null,
        OperationReasonContext? reasonContext = null
    )
    {
        if (operation == TechnicalPermissionOperationTypes.Revoke
            && !(await _assignmentState.EvaluateRoleRevocationAsync(
                account.Id, role.Id, expectedTarget.AssignmentSources, cancellationToken)).PhysicalRevokeRequired)
        {
            await RecordSatisfiedRevocationOriginAsync(account.Id, link.Id, role.Id, null,
                originExecutionQueueItemId, cancellationToken);
            return false;
        }

        var connectorLink = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                                      && x.ConnectorId == role.ConnectorId, cancellationToken);
        if (connectorLink is null)
        {
            throw new InvalidOperationException($"El Conector del Rol Técnico {role.Name} no está habilitado para la Aplicación seleccionada.");
        }
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection)
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == role.ConnectorId, cancellationToken)
            ?? throw new InvalidOperationException($"El Conector del Rol Técnico {role.Name} no existe o fue eliminado.");

        var accountTechnicalConnection = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountId == account.Id
                                      && x.ConnectorId == connector.Id, cancellationToken);
        if (accountTechnicalConnection is null)
        {
            accountTechnicalConnection = new AccountTechnicalConnection
            {
                AccountId = account.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ConnectorId = connector.Id,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "Acceso esperado"
            };
            _db.AccountTechnicalConnections.Add(accountTechnicalConnection);
            await _db.SaveChangesAsync(cancellationToken);
        }

        var hasAutomaticResolution = ConnectorAccountIdentification.CanResolve(connector);
        var activeIdentityTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.AccountTechnicalConnectionId == accountTechnicalConnection.Id
                                      && x.RemediationType == "GovernedAccountResolveOrLink"
                                      && ActiveTaskStatuses.Contains(x.Status), cancellationToken);
        var identityTaskCreated = false;
        if (activeIdentityTask is not null)
        {
            AdvanceAutomaticTaskWithSatisfiedApprovals(activeIdentityTask);
            await AlignIdentityTaskWithKnownResolutionAsync(
                activeIdentityTask,
                accountTechnicalConnection,
                cancellationToken);
        }
        if (accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution
            && activeIdentityTask is null)
        {
            activeIdentityTask = new AccessRemediationTask
            {
                TaskNumber = $"AAR-{accountTechnicalConnection.Id}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                RemediationType = "GovernedAccountResolveOrLink",
                RecommendedAction = "Resolver y vincular la Cuenta externa existente en el Conector",
                TechnicalPlatformId = account.TechnicalPlatformId,
                BusinessApplicationId = link.BusinessApplicationConnector.BusinessApplicationId,
                PersonId = person.Id,
                AccountId = account.Id,
                ApplicationConnectorAccountRecipientId = link.Id,
                ConnectorId = role.ConnectorId,
                AccountTechnicalConnectionId = accountTechnicalConnection.Id,
                Status = ResolveInitialTaskStatus(hasAutomaticResolution, requiredApprovalCount: 0),
                Comment = "La Cuenta externa debe existir y quedar vinculada a una identidad verificada antes de modificar sus Roles Técnicos. SATAxis no creará la Cuenta física.",
                Justification = reason,
                OperationReasonContextJson = reasonContext is null ? string.Empty : OperationReasonContextStorage.Write(reasonContext),
                IsAutomatic = hasAutomaticResolution,
                IsDryRunOnly = !hasAutomaticResolution
            };
            activeIdentityTask.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
            _db.AccessRemediationTasks.Add(activeIdentityTask);
            identityTaskCreated = true;
        }

        if (activeIdentityTask is not null)
        {
            await _db.SaveChangesAsync(cancellationToken);
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, activeIdentityTask, originExecutionQueueItemId, cancellationToken);
            progress?.Record(activeIdentityTask, account.Username, "ResolveIdentity", identityTaskCreated);
            if (hasAutomaticResolution
                && accountTechnicalConnection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution)
            {
                await _automaticRemediation.TryQueueAsync(
                    activeIdentityTask,
                    "ApplicationConnectorAccountRecipientAccess.IdentityResolution",
                    cancellationToken,
                    shouldResolveUndecided: true,
                    originExecutionQueueItemId: originExecutionQueueItemId);
            }
        }

        var operationType = operation == "Revoke"
            ? TechnicalPermissionOperationTypes.Revoke
            : TechnicalPermissionOperationTypes.Grant;

        var remediationType = operation == "Revoke" ? "GovernedRoleRevoke" : "GovernedRoleGrant";
        var operationPlan = await PlanRoleOperationAsync(
            role,
            connector,
            operationType,
            expectedTarget,
            cancellationToken);
        var basePolicy = await ResolveRoleGovernancePolicyAsync(
            role.Id,
            operationPlan.RoleResolution,
            operationType,
            cancellationToken);
        var effectivePolicy = basePolicy;

        AccessRemediationTask? existingTask;
        while ((existingTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted
                                      && x.ApplicationConnectorAccountRecipientId == link.Id
                                      && x.TechnicalRoleId == role.Id
                                      && x.RemediationType == remediationType
                                      && ActiveTaskStatuses.Contains(x.Status), cancellationToken)) is not null)
        {
            var refreshed = await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(_db, existingTask, async ct =>
            {
                existingTask.ApprovalOriginExecutionQueueItemId = originExecutionQueueItemId;
                if (reasonContext is not null && string.IsNullOrWhiteSpace(existingTask.OperationReasonContextJson)
                    && string.Equals(existingTask.Justification.Trim(), reason.Trim(), StringComparison.Ordinal))
                    existingTask.OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext);
                if (operationType == TechnicalPermissionOperationTypes.Revoke)
                {
                    var historical = await new AccessGovernancePolicyService(_db).ResolveForHistoricalTaskAsync(
                        existingTask, expectedTarget.AssignmentSources, person.Id, originExecutionQueueItemId, ct);
                    expectedTarget = expectedTarget with { AssignmentSources = historical.Sources };
                    effectivePolicy = historical.Policy;
                }
                else
                    effectivePolicy = basePolicy;
                await RefreshTaskPlanAsync(existingTask, effectivePolicy, expectedTarget, operationPlan.SnapshotJson,
                    operationPlan.SnapshotHash, operationPlan.CanExecute, ct);
            }, cancellationToken);
            if (refreshed is null) continue;
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, existingTask, originExecutionQueueItemId, cancellationToken);
            if (refreshed.Value) await _automaticRemediation.TryQueueAsync(
                existingTask,
                "ApplicationConnectorAccountRecipientAccess",
                cancellationToken,
                shouldResolveUndecided: false, originExecutionQueueItemId: originExecutionQueueItemId);
            progress?.Record(existingTask, role.Name, operation, created: false);
            return false;
        }

        var operationSnapshot = (Json: operationPlan.SnapshotJson, Hash: operationPlan.SnapshotHash);
        if (operationPlan.CanExecute)
            operationSnapshot = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, operationSnapshot, cancellationToken);
        var roleTask = new AccessRemediationTask
        {
            ApprovalOriginExecutionQueueItemId = originExecutionQueueItemId,
            TaskNumber = $"AARL-{link.Id}-{role.Id}-{operation}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            RemediationType = remediationType,
            RecommendedAction = operation == "Revoke"
                ? "Revocar el Rol Técnico de la Cuenta"
                : "Asignar el Rol Técnico a la Cuenta",
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = link.BusinessApplicationConnector.BusinessApplicationId,
            PersonId = person.Id,
            AccountId = account.Id,
            ApplicationConnectorAccountRecipientId = link.Id,
            ConnectorId = role.ConnectorId,
            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
            TechnicalRoleId = role.Id,
            EffectiveOperationSnapshotJson = operationSnapshot.Json,
            EffectiveOperationHash = operationSnapshot.Hash,
            Status = ResolveInitialTaskStatus(operationPlan.CanExecute, effectivePolicy.RequiredApprovalCount),
            Comment = reason,
            Justification = reason,
            OperationReasonContextJson = reasonContext is null ? string.Empty : OperationReasonContextStorage.Write(reasonContext),
            AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(expectedTarget.AssignmentSources),
            IsAutomatic = operationPlan.CanExecute,
            IsDryRunOnly = !operationPlan.CanExecute
        };
        ApplyGovernance(roleTask, effectivePolicy);
        roleTask.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, cancellationToken);
        _db.AccessRemediationTasks.Add(roleTask);
        await _db.SaveChangesAsync(cancellationToken);
        await AccessRemediationTaskOriginRecorder.RecordAsync(_db, roleTask, originExecutionQueueItemId, cancellationToken);
        await _automaticRemediation.TryQueueAsync(
            roleTask,
            "ApplicationConnectorAccountRecipientAccess",
            cancellationToken,
            shouldResolveUndecided: true, originExecutionQueueItemId: originExecutionQueueItemId);
        progress?.Record(roleTask, role.Name, operation, created: true);
        return true;
    }

    private async Task RecordSatisfiedRevocationOriginAsync(
        long accountId,
        long recipientId,
        long? technicalRoleId,
        long? technicalPermissionId,
        long? originExecutionQueueItemId,
        CancellationToken cancellationToken)
    {
        if (!originExecutionQueueItemId.HasValue) return;

        var observed = technicalPermissionId.HasValue
            ? await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == accountId
                    && x.TechnicalPermissionId == technicalPermissionId.Value
                    && x.ObservedState == TechnicalAccessAssignmentStates.Absent)
                .Select(x => new { x.EvidenceReference, x.LastVerifiedAt })
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        var roleObserved = technicalRoleId.HasValue
            ? await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == accountId
                    && x.TechnicalRoleId == technicalRoleId.Value
                    && x.ObservedState == TechnicalAccessAssignmentStates.Absent)
                .Select(x => new { x.EvidenceReference, x.LastVerifiedAt })
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        var evidenceReference = observed?.EvidenceReference ?? roleObserved?.EvidenceReference;
        var verifiedAt = observed?.LastVerifiedAt ?? roleObserved?.LastVerifiedAt;
        if (string.IsNullOrWhiteSpace(evidenceReference) || !verifiedAt.HasValue) return;

        var satisfiedTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccountId == accountId
                && x.ApplicationConnectorAccountRecipientId == recipientId
                && x.TechnicalRoleId == technicalRoleId
                && x.TechnicalPermissionId == technicalPermissionId
                && x.Status == AccessRemediationStatuses.Verified
                && x.RemediationType == (technicalRoleId.HasValue ? "GovernedRoleRevoke" : "GovernedPermissionRevoke")
                && x.EvidenceReference == evidenceReference
                && x.VerifiedAt == verifiedAt)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (satisfiedTask is not null)
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, satisfiedTask,
                originExecutionQueueItemId, cancellationToken);
    }

    private async Task<PlannedTechnicalOperation> PlanPermissionOperationAsync(
        TechnicalPermission permission,
        Connector connector,
        string operationType,
        ExpectedPhysicalTarget expectedTarget,
        CancellationToken cancellationToken
    )
    {
        var operations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active" && x.TechnicalPermissionId == permission.Id)
            .ToListAsync(cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var command = AccessImpactService.BuildRuntimeCommand(permission, operations, operationType, connector, connectorOperations);
        var requiresIndependentVerification = AccessImpactService.RequiresIndependentPermissionVerification(connector);
        var query = requiresIndependentVerification
            ? AccessImpactService.BuildRuntimeCommand(permission, operations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations)
            : null;
        var verification = requiresIndependentVerification
            ? AccessImpactService.BuildRuntimeCommand(permission, operations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations)
            : null;
        var rollback = requiresIndependentVerification
            ? AccessImpactService.BuildRuntimeCommand(permission, operations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations)
            : null;
        // El retiro conserva la procedencia en AssignmentSourcesSnapshotJson, pero ejecuta
        // el destino físico histórico aunque ya no pertenezca a la composición vigente.
        var isRevoke = operationType == TechnicalPermissionOperationTypes.Revoke;
        var roleResolution = isRevoke ? null : expectedTarget.RoleResolution;
        var resolvedTarget = isRevoke ? null : expectedTarget.ResolvedRoleTarget;
        var requestedRoleIds = expectedTarget.AssignmentSources
            .Where(_ => !isRevoke)
            .Where(x => x.RequestedTechnicalRoleId.HasValue)
            .Select(x => x.RequestedTechnicalRoleId!.Value)
            .Distinct()
            .ToArray();
        if (roleResolution is null && requestedRoleIds.Length > 0)
        {
            roleResolution = await ResolveRoleResolutionAsync(
                requestedRoleIds,
                permission.BusinessApplicationId,
                connector.TechnicalConnection.TechnicalPlatformId,
                operationType,
                cancellationToken);
            resolvedTarget = roleResolution?.Targets.FirstOrDefault(x =>
                x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && x.TargetId == permission.Id);
        }
        var snapshot = roleResolution is not null && resolvedTarget is not null && command is not null
            ? AccessImpactService.BuildResolvedRoleEffectiveOperationSnapshot(
                command,
                operationType,
                query,
                verification,
                rollback,
                requiresIndependentVerification,
                roleResolution,
                resolvedTarget)
            : AccessImpactService.BuildEffectiveOperationSnapshot(
                command,
                operationType,
                query,
                verification,
                rollback,
                requiresIndependentVerification);
        var canExecute = command is not null
                         && command.ExecutionMode == TechnicalPermissionExecutionModes.Automatic
                         && AccessImpactService.HasProductivePermissionImplementation(connector, command, operationType)
                         && connector.SupportsRemediation
                         && !connector.ReadOnlyMode
                         && (requestedRoleIds.Length == 0 || resolvedTarget is not null);
        return new PlannedTechnicalOperation(connector, snapshot.Json, snapshot.Hash, canExecute);
    }

    private async Task<(PlannedTechnicalOperation Plan, TechnicalRoleResolution? RoleResolution)> PlanRoleOperationCoreAsync(
        TechnicalRole role,
        Connector connector,
        string operationType,
        ExpectedPhysicalTarget expectedTarget,
        CancellationToken cancellationToken
    )
    {
        var operations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active" && x.TechnicalRoleId == role.Id)
            .ToListAsync(cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var command = AccessImpactService.BuildRuntimeCommand(role, operations, operationType, connector, connectorOperations);
        var query = AccessImpactService.BuildRuntimeCommand(role, operations, TechnicalPermissionOperationTypes.Query, connector, connectorOperations);
        var verification = AccessImpactService.BuildRuntimeCommand(role, operations, TechnicalPermissionOperationTypes.Verify, connector, connectorOperations);
        var rollback = AccessImpactService.BuildRuntimeCommand(role, operations, TechnicalPermissionOperationTypes.Rollback, connector, connectorOperations);
        var requiresIndependentVerification = AccessImpactService.RequiresIndependentPermissionVerification(connector);
        var isRevoke = operationType == TechnicalPermissionOperationTypes.Revoke;
        var roleResolution = isRevoke ? null : expectedTarget.RoleResolution;
        var resolvedTarget = isRevoke ? null : expectedTarget.ResolvedRoleTarget;
        var requestedRoleIds = expectedTarget.AssignmentSources
            .Where(_ => !isRevoke)
            .Where(x => x.RequestedTechnicalRoleId.HasValue)
            .Select(x => x.RequestedTechnicalRoleId!.Value)
            .Distinct()
            .DefaultIfEmpty(role.Id)
            .ToArray();
        if (roleResolution is null)
        {
            roleResolution = await ResolveRoleResolutionAsync(
                requestedRoleIds,
                role.BusinessApplicationId ?? throw new InvalidOperationException("El destino físico del Rol Técnico requiere Aplicación."),
                connector.TechnicalConnection.TechnicalPlatformId,
                operationType,
                cancellationToken);
            resolvedTarget = roleResolution?.Targets.FirstOrDefault(x =>
                x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && x.TargetId == role.Id);
        }
        var snapshot = roleResolution is not null && resolvedTarget is not null
            ? AccessImpactService.BuildResolvedRoleEffectiveOperationSnapshot(
                command,
                operationType,
                query,
                verification,
                rollback,
                requiresIndependentVerification,
                roleResolution,
                resolvedTarget)
            : AccessImpactService.BuildEffectiveOperationSnapshot(
                command,
                operationType,
                query,
                verification,
                rollback,
                requiresIndependentVerification);
        var canExecute = resolvedTarget is not null
                         && command.ExecutionMode == TechnicalPermissionExecutionModes.Automatic
                         && AccessImpactService.HasProductivePermissionImplementation(connector, command, operationType)
                         && connector.SupportsRemediation
                         && !connector.ReadOnlyMode;
        return (new PlannedTechnicalOperation(connector, snapshot.Json, snapshot.Hash, canExecute), roleResolution);
    }

    private async Task<(Connector Connector, string SnapshotJson, string SnapshotHash, bool CanExecute, TechnicalRoleResolution? RoleResolution)> PlanRoleOperationAsync(
        TechnicalRole role,
        Connector connector,
        string operationType,
        ExpectedPhysicalTarget expectedTarget,
        CancellationToken cancellationToken
    )
    {
        var result = await PlanRoleOperationCoreAsync(role, connector, operationType, expectedTarget, cancellationToken);
        return (result.Plan.Connector, result.Plan.SnapshotJson, result.Plan.SnapshotHash, result.Plan.CanExecute, result.RoleResolution);
    }

    private async Task<EffectiveAccessGovernancePolicyDto> ResolveRoleGovernancePolicyAsync(
        long technicalRoleId,
        TechnicalRoleResolution? resolution,
        string operationType,
        CancellationToken cancellationToken
    )
    {
        return await _governancePolicies.ResolveForTechnicalRoleAsync(technicalRoleId, operationType, cancellationToken);
    }

    private static string ResolveInitialTaskStatus(
        bool isAutomatic,
        int requiredApprovalCount
    )
    {
        return requiredApprovalCount > 0
            ? AccessRemediationStatuses.PendingApproval
            : isAutomatic ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Created;
    }

    private static void AdvanceAutomaticTaskWithSatisfiedApprovals(
        AccessRemediationTask task
    )
    {
        if (!task.IsAutomatic
            || task.Status != AccessRemediationStatuses.PendingApproval
            || task.ApprovalCount < task.RequiredApprovalCount)
        {
            return;
        }

        task.Status = AccessRemediationStatuses.PendingExecution;
        task.ErrorMessage = string.Empty;
        task.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static void AlignTaskStatusWithGovernance(
        AccessRemediationTask task
    )
    {
        if (task.RequiredApprovalCount > task.ApprovalCount
            && task.Status is AccessRemediationStatuses.Created
                or AccessRemediationStatuses.Approved
                or AccessRemediationStatuses.PendingExecution)
        {
            task.Status = AccessRemediationStatuses.PendingApproval;
            task.UpdatedAt = DateTimeOffset.UtcNow;
            return;
        }

        AdvanceAutomaticTaskWithSatisfiedApprovals(task);
    }

    private async Task InvalidateApprovalsAsync(
        AccessRemediationTask task,
        CancellationToken cancellationToken
    )
    {
        await ApprovalWorkflowPersistence.SupersedeAsync(_db, "Access", task.PublicId, cancellationToken);
        if (OperationReasonContextStorage.Read(task.OperationReasonContextJson) is { } context)
            task.OperationReasonContextJson = OperationReasonContextStorage.Write(context with
            {
                DeferredApprovalLevels = null,
                DeferredApprovalResolution = null
            });
        if (task.Id > 0)
        {
            var approvals = await _db.AccessRemediationApprovals.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccessRemediationTaskId == task.Id)
                .ToListAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;
            foreach (var approval in approvals)
            {
                approval.IsDeleted = true;
                approval.DeletedAt = now;
                approval.UpdatedAt = now;
            }
        }

        task.ApprovalCount = 0;
        task.WorkerDispatchMetadataJson = "{}";
        if (task.RequiredApprovalCount > 0)
        {
            task.Status = AccessRemediationStatuses.PendingApproval;
        }
        task.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task RefreshTaskPlanAsync(AccessRemediationTask task, EffectiveAccessGovernancePolicyDto policy,
        ExpectedPhysicalTarget target, string snapshotJson, string snapshotHash, bool canExecute, CancellationToken ct)
    {
        (snapshotJson, snapshotHash) = OdbcOperationDestination.Preserve(task.EffectiveOperationSnapshotJson, (snapshotJson, snapshotHash));
        var workflow = await ApprovalWorkflowPersistence.ReadCurrentAccessAsync(_db, task, ct);
        var reasonContext = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
        var levels = workflow?.Levels ?? reasonContext?.DeferredApprovalLevels;
        var currentLevels = policy.ApprovalLevels ?? [];
        var resolution = workflow?.Resolution ?? reasonContext?.DeferredApprovalResolution;
        var intentChanged = !AccessOperationAuthorization.HasSameIntent(task.EffectiveOperationSnapshotJson, snapshotJson);
        var hasCompletedApproval = workflow?.Status == "Approved";
        var policyChanged = !hasCompletedApproval && (task.GovernancePolicyIds != string.Join(",", policy.PolicyIds)
            || task.RequiresJustification != policy.RequiresJustification
            || (levels?.Count ?? task.RequiredApprovalCount) != policy.RequiredApprovalCount
            || task.RequiresEvidence != policy.RequiresEvidence
            || levels is not null && !ApprovalPolicyFlowValidation.SameLevels(levels, currentLevels));
        var changed = intentChanged || policyChanged;
        if (changed && levels is { Count: > 0 }
            && (resolution is not null || ContextualApproverResolver.RequiresResolution(currentLevels)))
        {
            var changedIntent = intentChanged || resolution?.Diagnostic?.Code == "OperationChanged";
            var blocked = (resolution ?? new ApprovalResolution(false, [])) with
            {
                BlockReason = changedIntent
                    ? "Cambió la operación original. Retire la solicitud y presente una nueva."
                    : "La política aplicable cambió y la solicitud pendiente no conserva el mismo flujo de aprobación.",
                Diagnostic = new(changedIntent ? "OperationChanged" : "PolicyChanged")
            };
            if (workflow is not null) workflow.Resolution = blocked;
            else if (reasonContext is not null)
                task.OperationReasonContextJson = OperationReasonContextStorage.Write(reasonContext with { DeferredApprovalResolution = blocked });
            task.Status = AccessRemediationStatuses.Created;
            task.ErrorMessage = blocked.BlockReason!;
            task.UpdatedAt = DateTimeOffset.UtcNow;
            return;
        }

        var previousHash = task.EffectiveOperationHash;
        task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(target.AssignmentSources);
        task.EffectiveOperationSnapshotJson = snapshotJson;
        task.EffectiveOperationHash = snapshotHash;
        task.IsAutomatic = canExecute;
        task.IsDryRunOnly = !canExecute;
        if (changed)
        {
            ApplyGovernance(task, policy);
            await InvalidateApprovalsAsync(task, ct);
        }
        if (resolution?.BlockReason is null && !AccessRemediationReasonPending.IsPending(task))
            AlignTaskStatusWithGovernance(task);
        if (!changed && previousHash != snapshotHash)
            await AuditTechnicalPlanRefreshAsync(task, previousHash, ct);
    }

    private static void ApplyGovernance(
        AccessRemediationTask task,
        EffectiveAccessGovernancePolicyDto effectivePolicy
    )
    {
        task.EffectiveGovernancePolicyName = effectivePolicy.EffectivePolicyName;
        task.GovernancePolicyIds = string.Join(",", effectivePolicy.PolicyIds);
        task.RequiresJustification = effectivePolicy.RequiresJustification;
        task.RequiredApprovalCount = effectivePolicy.RequiredApprovalCount;
        task.ApprovalLevelsForNewWorkflow = effectivePolicy.ApprovalLevels?.ToList();
        task.RequiresEvidence = effectivePolicy.RequiresEvidence;
    }

    private async Task<ExpectedPhysicalAccessPlan> ResolveExpectedPhysicalAccessAsync(
        EffectiveAccessCalculation calculation,
        long businessApplicationId,
        long technicalPlatformId,
        long? accountId,
        string operationType,
        CancellationToken cancellationToken,
        long? connectorId = null,
        RecipientWorkspaceAccessCatalog? readCatalog = null
    )
    {
        var requestedRoleAccess = calculation.Roles
            .Where(x => PolicyOrigins(x, accountId, directOnly: true).Any())
            .GroupBy(x => x.AccessId)
            .Select(x => x.First())
            .ToDictionary(x => x.AccessId);
        var directPermissionAccess = calculation.Permissions
            .Where(x => x.BusinessApplicationId == businessApplicationId
                        && x.TechnicalPlatformId == technicalPlatformId
                        && PolicyOrigins(x, accountId, directOnly: true).Any())
            .GroupBy(x => x.AccessId)
            .Select(x => x.First())
            .ToDictionary(x => x.AccessId);
        var targets = new Dictionary<(string Kind, long Id), ExpectedPhysicalTarget>();

        var roleResolution = await ResolveRoleResolutionAsync(
            requestedRoleAccess.Keys,
            businessApplicationId,
            technicalPlatformId,
            operationType,
            cancellationToken,
            connectorId, readCatalog);
        if (roleResolution is not null)
        {
            foreach (var resolvedTarget in roleResolution.Targets)
            {
                var sources = new List<TechnicalAccessAssignmentSourceContext>();
                foreach (var requestedRoleId in resolvedTarget.Paths
                             .Where(path => path.Count > 0)
                             .Select(path => path[0].TechnicalRoleId)
                             .Distinct()
                             .Where(requestedRoleAccess.ContainsKey))
                {
                    foreach (var origin in PolicyOrigins(requestedRoleAccess[requestedRoleId], accountId, directOnly: true))
                    {
                        var paths = resolvedTarget.Paths
                            .Where(path => path.Count > 0 && path[0].TechnicalRoleId == requestedRoleId
                                && AccessExclusionRules.AllowsTargetPath(origin, resolvedTarget, path))
                            .ToArray();
                        if (paths.Length == 0) continue;
                        sources.AddRange(TechnicalAccessAssignmentSourceMapper.FromEffectiveOrigins(
                            [origin], sourceRouteKey: $"role:{requestedRoleId}",
                            requestedTechnicalRoleId: requestedRoleId,
                            resolutionFingerprint: roleResolution.ResolutionFingerprint,
                            resolutionPathsJson: JsonSerializer.Serialize(paths)));
                    }
                }

                if (sources.Count > 0)
                {
                    MergeExpectedTarget(
                        targets,
                        new ExpectedPhysicalTarget(
                            resolvedTarget.TargetKind,
                            resolvedTarget.TargetId,
                            DeduplicateSources(sources),
                            roleResolution,
                            resolvedTarget));
                }
            }
        }

        if (directPermissionAccess.Count > 0)
        {
            var activeDirectPermissionIds = readCatalog is null || !RecipientWorkspaceAccessCatalog.FitsLookup(directPermissionAccess.Count) ? await (
                from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
                where directPermissionAccess.Keys.Contains(permission.Id)
                      && !permission.IsDeleted && !connector.IsDeleted
                      && permission.BusinessApplicationId == businessApplicationId
                      && connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId
                      && ActiveEntityStatuses.Contains(permission.Status)
                      && ActiveEntityStatuses.Contains(connector.Status)
                select permission.Id).Distinct().ToListAsync(cancellationToken)
                : (await readCatalog.ReadAsync(false, directPermissionAccess.Keys, cancellationToken))
                    .Where(x => !x.ConnectorDeleted && x.ApplicationId == businessApplicationId
                        && x.PlatformId == technicalPlatformId && x.ActivePermissionGrant)
                    .Select(x => x.Id).ToList();
            foreach (var permissionId in activeDirectPermissionIds)
            {
                var sources = TechnicalAccessAssignmentSourceMapper.FromEffectiveOrigins(
                    PolicyOrigins(directPermissionAccess[permissionId], accountId, directOnly: true),
                    sourceRouteKey: $"permission:{permissionId}");
                if (!accountId.HasValue || sources.Count > 0)
                {
                    MergeExpectedTarget(
                        targets,
                        new ExpectedPhysicalTarget(
                            TechnicalRoleResolvedKinds.TechnicalPermission,
                            permissionId,
                            sources));
                }
            }
        }

        if (accountId.HasValue)
            await AddDirectAssignmentTargetsAsync(calculation, targets, businessApplicationId,
                technicalPlatformId, accountId.Value, connectorId, cancellationToken);

        return new ExpectedPhysicalAccessPlan(
            targets.Values
                .Where(x => x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole)
                .ToDictionary(x => x.TargetId),
            targets.Values
                .Where(x => x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission)
                .ToDictionary(x => x.TargetId));
    }

    internal async Task<bool> HasExpectedRecipientAccessAsync(
        EffectiveAccessCalculation calculation,
        long businessApplicationId,
        long technicalPlatformId,
        long connectorId,
        long accountId,
        CancellationToken cancellationToken = default
    ) => (await ResolveExpectedPhysicalAccessForConnectorAsync(
        calculation, businessApplicationId, technicalPlatformId, connectorId, accountId,
        TechnicalPermissionOperationTypes.Grant, cancellationToken)).HasTargets;

    private async Task<ExpectedPhysicalAccessPlan> ResolveExpectedPhysicalAccessForConnectorAsync(
        EffectiveAccessCalculation calculation,
        long businessApplicationId,
        long technicalPlatformId,
        long connectorId,
        long? accountId,
        string operationType,
        CancellationToken cancellationToken,
        RecipientWorkspaceAccessCatalog? readCatalog = null
    )
    {
        // Expandir antes de seleccionar las raíces que aportan destinos a este receptor.
        // Un contenedor transversal conserva su origen; otro Rol sin aportes queda fuera.
        var plan = await ResolveExpectedPhysicalAccessAsync(
            calculation,
            businessApplicationId,
            technicalPlatformId,
            accountId,
            operationType,
            cancellationToken,
            connectorId, readCatalog);
        if (!plan.HasTargets)
        {
            return plan;
        }

        var roleIds = readCatalog is null || !RecipientWorkspaceAccessCatalog.FitsLookup(plan.Roles.Count) ? await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connectorId && plan.Roles.Keys.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken)
            : (await readCatalog.ReadAsync(true, plan.Roles.Keys, cancellationToken))
                .Where(x => x.ConnectorId == connectorId).Select(x => x.Id).ToList();
        var permissionIds = readCatalog is null || !RecipientWorkspaceAccessCatalog.FitsLookup(plan.Permissions.Count) ? await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connectorId && plan.Permissions.Keys.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken)
            : (await readCatalog.ReadAsync(false, plan.Permissions.Keys, cancellationToken))
                .Where(x => x.ConnectorId == connectorId).Select(x => x.Id).ToList();
        return new ExpectedPhysicalAccessPlan(
            plan.Roles.Where(x => roleIds.Contains(x.Key)).ToDictionary(),
            plan.Permissions.Where(x => permissionIds.Contains(x.Key)).ToDictionary());
    }

    private async Task<TechnicalRoleResolution?> ResolveRoleResolutionAsync(
        IEnumerable<long> requestedRoleIds,
        long businessApplicationId,
        long technicalPlatformId,
        string operationType,
        CancellationToken cancellationToken,
        long? connectorId = null,
        RecipientWorkspaceAccessCatalog? readCatalog = null
    )
    {
        return await new PolicyAccessReconciliationScopeMaterializer(_db).ResolveRolesAsync(
            requestedRoleIds.Where(x => x > 0), businessApplicationId, technicalPlatformId,
            NormalizeTechnicalOperation(operationType), cancellationToken, connectorId: connectorId, readCatalog: readCatalog);
    }

    private static IEnumerable<EffectiveAccessOrigin> PolicyOrigins(
        EffectiveTechnicalAccess access,
        long? accountId,
        bool directOnly
    )
    {
        return access.ExpectedOrigins.Where(origin =>
            IsPolicyOrigin(origin)
            && (!directOnly || !origin.ParentTechnicalRoleId.HasValue)
            && (!accountId.HasValue || !origin.AccountId.HasValue || origin.AccountId == accountId));
    }

    private static void MergeExpectedTarget(
        IDictionary<(string Kind, long Id), ExpectedPhysicalTarget> targets,
        ExpectedPhysicalTarget candidate
    )
    {
        var key = (candidate.TargetKind, candidate.TargetId);
        if (!targets.TryGetValue(key, out var current))
        {
            targets.Add(key, candidate with { AssignmentSources = DeduplicateSources(candidate.AssignmentSources) });
            return;
        }

        targets[key] = current with
        {
            AssignmentSources = DeduplicateSources(current.AssignmentSources.Concat(candidate.AssignmentSources)),
            RoleResolution = current.RoleResolution ?? candidate.RoleResolution,
            ResolvedRoleTarget = current.ResolvedRoleTarget ?? candidate.ResolvedRoleTarget
        };
    }

    private static IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> DeduplicateSources(
        IEnumerable<TechnicalAccessAssignmentSourceContext> sources
    )
    {
        return sources
            .GroupBy(x => $"{x.SourceCategory}\u001f{x.SourceType}\u001f{x.SourceReference}\u001f{x.SourceRouteKey}", StringComparer.Ordinal)
            .Select(x => x.First())
            .ToArray();
    }

    private async Task<IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>> LoadRoleRevocationSourcesAsync(
        long assignmentId,
        CancellationToken cancellationToken
    )
    {
        var sources = await _db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountTechnicalRoleAssignmentId == assignmentId
                        && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                        && x.ClosedAt.HasValue)
            .OrderByDescending(x => x.ClosedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var lastClosure = sources.FirstOrDefault()?.ClosedAt;
        return sources.Where(x => x.ClosedAt == lastClosure).Select(ToSourceContext).ToArray();
    }

    private async Task<IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>> LoadPermissionRevocationSourcesAsync(
        long assignmentId,
        CancellationToken cancellationToken
    )
    {
        var sources = await _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccountTechnicalPermissionAssignmentId == assignmentId
                        && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                        && x.ClosedAt.HasValue)
            .OrderByDescending(x => x.ClosedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var lastClosure = sources.FirstOrDefault()?.ClosedAt;
        return sources.Where(x => x.ClosedAt == lastClosure).Select(ToSourceContext).ToArray();
    }

    private static TechnicalAccessAssignmentSourceContext ToSourceContext(
        AccountTechnicalRoleAssignmentSource source
    )
    {
        return new(
            source.SourceCategory,
            source.SourceType,
            source.SourceReference,
            source.SourceName,
            source.ClosureReason,
            source.ValidUntil,
            source.CorrelationId,
            source.EvidenceReference,
            source.SourceRouteKey,
            source.RequestedTechnicalRoleId,
            source.ResolutionFingerprint,
            source.ResolutionPathsJson);
    }

    private static TechnicalAccessAssignmentSourceContext ToSourceContext(
        AccountTechnicalPermissionAssignmentSource source
    )
    {
        return new(
            source.SourceCategory,
            source.SourceType,
            source.SourceReference,
            source.SourceName,
            source.ClosureReason,
            source.ValidUntil,
            source.CorrelationId,
            source.EvidenceReference,
            source.SourceRouteKey,
            source.RequestedTechnicalRoleId,
            source.ResolutionFingerprint,
            source.ResolutionPathsJson);
    }

    private static string NormalizeTechnicalOperation(
        string operationType
    )
    {
        return operationType.Trim() switch
        {
            var value when value.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Query,
            var value when value.Equals(TechnicalPermissionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Grant,
            var value when value.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Revoke,
            var value when value.Equals(TechnicalPermissionOperationTypes.Verify, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Verify,
            var value when value.Equals(TechnicalPermissionOperationTypes.Rollback, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Rollback,
            _ => throw new InvalidOperationException("La operación técnica indicada no es válida.")
        };
    }

    private async Task<ApplicationConnectorAccountRecipientAccessWorkspace> BuildWorkspaceAsync(
        long personId,
        DateTimeOffset effectiveAt,
        CancellationToken cancellationToken,
        EffectiveAccessCalculation? effectiveCalculation = null
    )
    {
        var personPublicId = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending)
            .Where(x => x.Id == personId && !x.IsDeleted)
            .Select(x => x.PublicId)
            .FirstAsync(cancellationToken);
        var availableCalculation = effectiveCalculation ?? await _effectiveAccess.CalculateAsync(personId, effectiveAt, cancellationToken);
        var calculation = availableCalculation ?? new EffectiveAccessCalculation(personId, effectiveAt, false, [], []);
        var readCatalog = new RecipientWorkspaceAccessCatalog(_db);
        await readCatalog.PrimeAsync(calculation.Roles.Select(x => x.AccessId),
            calculation.Permissions.Select(x => x.AccessId), cancellationToken);
        var contexts = await (
            from link in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters() on link.BusinessApplicationConnectorId equals applicationConnector.Id
            join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on applicationConnector.BusinessApplicationId equals application.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on applicationConnector.ConnectorId equals connector.Id
            join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnection.TechnicalPlatformId equals platform.Id
            where !link.IsDeleted && !applicationConnector.IsDeleted && !accountTechnicalConnection.IsDeleted
                  && !account.IsDeleted && !application.IsDeleted && !connector.IsDeleted && !platform.IsDeleted
                  && link.PersonId == personId && account.PersonId == personId
                  && accountTechnicalConnection.TechnicalConnectionId == connector.TechnicalConnectionId
            orderby application.Name, connector.Name, account.Username
            select new
            {
                Link = link,
                ApplicationConnector = applicationConnector,
                AccountTechnicalConnection = accountTechnicalConnection,
                Account = account,
                Application = application,
                Connector = connector,
                Platform = platform
            })
            .ToListAsync(cancellationToken);

        var accountIds = contexts.Select(context => context.Account.Id).Distinct().ToArray();
        var pendingDeletionRows = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.AccountEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId.HasValue
                        && accountIds.Contains(x.EntityId.Value)
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => new { x.EntityId, x.PublicId })
            .ToListAsync(cancellationToken);
        var pendingDeletionByAccount = pendingDeletionRows
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key!.Value, x => x.First().PublicId);

        var presentationRead = await ReadRecipientPresentationContextAsync(personId, accountIds, effectiveAt, cancellationToken);
        var items = new List<ApplicationConnectorAccountRecipientAccessItem>();
        foreach (var context in contexts)
        {
            var accountReceivesAccess = ActiveEntityStatuses.Contains(context.Account.Status)
                                        && ActiveEntityStatuses.Contains(context.Link.Status);
            var expected = accountReceivesAccess
                ? await ResolveExpectedPhysicalAccessForConnectorAsync(
                    calculation,
                    context.Application.Id,
                    context.Platform.Id,
                    context.Connector.Id,
                    context.Account.Id,
                    TechnicalPermissionOperationTypes.Grant,
                    cancellationToken, readCatalog)
                : new ExpectedPhysicalAccessPlan(
                    new Dictionary<long, ExpectedPhysicalTarget>(),
                    new Dictionary<long, ExpectedPhysicalTarget>());
            var permissionObservations = await (
                from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                join permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters() on assignment.TechnicalPermissionId equals permission.Id
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
                where !assignment.IsDeleted && assignment.AccountId == context.Account.Id
                      && !permission.IsDeleted && !connector.IsDeleted
                      && permission.BusinessApplicationId == context.Application.Id
                      && permission.ConnectorId == context.Connector.Id
                      && connector.TechnicalConnection.TechnicalPlatformId == context.Platform.Id
                select new { permission.Id, assignment.ObservedState, assignment.LastObservedAt, assignment.LastVerifiedAt }).ToListAsync(cancellationToken);
            var roleObservations = await (
                from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                join role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters() on assignment.TechnicalRoleId equals role.Id
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id
                where !assignment.IsDeleted && assignment.AccountId == context.Account.Id
                      && !role.IsDeleted && !connector.IsDeleted
                      && role.BusinessApplicationId == context.Application.Id
                      && role.ConnectorId == context.Connector.Id
                      && connector.TechnicalConnection.TechnicalPlatformId == context.Platform.Id
                select new { role.Id, assignment.ObservedState, assignment.LastObservedAt, assignment.LastVerifiedAt }).ToListAsync(cancellationToken);
            var observedPermissionIds = permissionObservations
                .Where(x => x.ObservedState == TechnicalAccessAssignmentStates.Present).Select(x => x.Id).Distinct().ToArray();
            var observedRoleIds = roleObservations
                .Where(x => x.ObservedState == TechnicalAccessAssignmentStates.Present).Select(x => x.Id).Distinct().ToArray();
            var identityResolved = context.AccountTechnicalConnection.ResolutionStatus is
                AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified;
            var absentPermissionIds = identityResolved
                ? permissionObservations.Where(x => x.ObservedState == TechnicalAccessAssignmentStates.Absent
                    && (x.LastObservedAt.HasValue || x.LastVerifiedAt.HasValue))
                    .Select(x => x.Id).Distinct().ToArray()
                : [];
            var absentRoleIds = identityResolved
                ? roleObservations.Where(x => x.ObservedState == TechnicalAccessAssignmentStates.Absent
                    && (x.LastObservedAt.HasValue || x.LastVerifiedAt.HasValue))
                    .Select(x => x.Id).Distinct().ToArray()
                : [];
            var access = await BuildPhysicalAccessItemsAsync(
                expected,
                observedRoleIds,
                observedPermissionIds,
                absentRoleIds,
                absentPermissionIds,
                context.Application.Id,
                context.Platform.Id,
                cancellationToken, readCatalog);
            if (availableCalculation is null)
                access = access.Select(item => item with { Classification = EffectiveAccessClassifications.Unknown }).ToArray();
            var pendingTasks = await AccessRemediationDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => !x.IsDeleted
                                 && x.ApplicationConnectorAccountRecipientId == context.Link.Id
                                 && ActiveTaskStatuses.Contains(x.Status), cancellationToken);
            var remediationTasks = await AccessRemediationDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ApplicationConnectorAccountRecipientId == context.Link.Id)
                .OrderByDescending(x => x.UpdatedAt)
                .ThenByDescending(x => x.Id)
                .Take(20)
                .Select(x => new ApplicationConnectorAccountRecipientRemediationTaskItem(
                    x.PublicId,
                    x.TaskNumber,
                    x.RemediationType,
                    x.TechnicalRoleId.HasValue
                        ? _db.TechnicalRoles.Where(role => role.Id == x.TechnicalRoleId.Value)
                            .Select(role => (Guid?)role.PublicId).FirstOrDefault()
                        : null,
                    x.TechnicalPermissionId.HasValue
                        ? _db.TechnicalPermissions.Where(permission => permission.Id == x.TechnicalPermissionId.Value)
                            .Select(permission => (Guid?)permission.PublicId).FirstOrDefault()
                        : null,
                    x.Status,
                    x.ApprovalCount,
                    x.RequiredApprovalCount,
                    x.ResultSummary,
                    x.ErrorMessage,
                    x.CreatedAt,
                    x.ExecutedAt,
                    x.VerifiedAt))
                .ToListAsync(cancellationToken);
            var connectorIdentities = new[]
            {
                new ApplicationConnectorAccountRecipientConnectorIdentityItem(
                    context.Connector.PublicId,
                    context.Connector.Code,
                    context.Connector.Name,
                    context.Connector.TechnicalConnection.Type,
                    context.AccountTechnicalConnection.ExternalAccountId,
                    context.AccountTechnicalConnection.ExternalAccountIdType,
                    context.AccountTechnicalConnection.ExternalScope,
                    context.AccountTechnicalConnection.ObservedAccountName,
                    context.AccountTechnicalConnection.ObservedStatus,
                    context.AccountTechnicalConnection.ResolutionStatus,
                    context.AccountTechnicalConnection.Source,
                    context.AccountTechnicalConnection.LastReconciledAt,
                    context.AccountTechnicalConnection.LastOperationStatus)
            };

            items.Add(new ApplicationConnectorAccountRecipientAccessItem(
                context.Account.PublicId,
                context.Account.Username,
                context.Application.PublicId,
                context.Application.Name,
                context.Connector.PublicId,
                context.Connector.Code,
                context.Connector.Name,
                context.Platform.PublicId,
                context.Platform.Name,
                context.Account.Status,
                pendingDeletionByAccount.ContainsKey(context.Account.Id),
                pendingDeletionByAccount.GetValueOrDefault(context.Account.Id),
                context.Link.Status,
                context.Link.SelectionSource,
                pendingTasks,
                connectorIdentities,
                access,
                remediationTasks,
                await BuildRetirementResultAsync(context.Link, cancellationToken), context.Link.RowVersion)
            {
                Presentation = await BuildRecipientPresentationAsync(context.Link, context.Account,
                    context.AccountTechnicalConnection, context.ApplicationConnector, context.Application.Name,
                    context.Connector.PublicId, context.Connector.Name, access, availableCalculation is not null,
                    roleObservations.Select(x => x.LastObservedAt).Concat(permissionObservations.Select(x => x.LastObservedAt)).Max(),
                    context.Connector.OperationalConfigurationJson, presentationRead, cancellationToken)
            });
        }

        var expectedKeys = calculation.Roles
            .Concat(calculation.Permissions)
            .Where(x => x.BusinessApplicationId.HasValue && x.TechnicalPlatformId.HasValue
                        && PolicyOrigins(x, accountId: null, directOnly: false).Any())
            .Select(x => (TechnicalPlatformId: x.TechnicalPlatformId!.Value, BusinessApplicationId: x.BusinessApplicationId!.Value))
            .Distinct()
            .OrderBy(x => x.TechnicalPlatformId)
            .ThenBy(x => x.BusinessApplicationId)
            .ToArray();
        var expectedAccess = new List<ApplicationConnectorAccountRecipientExpectedAccessItem>();
        foreach (var key in expectedKeys)
        {
            var allExpected = await ResolveExpectedPhysicalAccessAsync(
                calculation,
                key.BusinessApplicationId,
                key.TechnicalPlatformId,
                accountId: null,
                TechnicalPermissionOperationTypes.Grant,
                cancellationToken, readCatalog: readCatalog);
            if (!allExpected.HasTargets)
            {
                continue;
            }
            var expectedRoleIds = allExpected.Roles.Keys.ToArray();
            var expectedPermissionIds = allExpected.Permissions.Keys.ToArray();
            var roleConnectorIds = RecipientWorkspaceAccessCatalog.FitsLookup(expectedRoleIds.Length)
                ? (await readCatalog.ReadAsync(true, expectedRoleIds, cancellationToken)).Select(x => x.ConnectorId)
                : await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && expectedRoleIds.Contains(x.Id)).Select(x => x.ConnectorId).ToListAsync(cancellationToken);
            var permissionConnectorIds = RecipientWorkspaceAccessCatalog.FitsLookup(expectedPermissionIds.Length)
                ? (await readCatalog.ReadAsync(false, expectedPermissionIds, cancellationToken)).Select(x => x.ConnectorId)
                : (await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && expectedPermissionIds.Contains(x.Id)).Select(x => x.ConnectorId).ToListAsync(cancellationToken)).Select(x => (long?)x);
            foreach (var connectorId in roleConnectorIds.Concat(permissionConnectorIds).OfType<long>().Distinct())
            {
                var target = await (
                    from relation in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on relation.BusinessApplicationId equals application.Id
                    join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on relation.ConnectorId equals connector.Id
                    join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnection.TechnicalPlatformId equals platform.Id
                    where relation.BusinessApplicationId == key.BusinessApplicationId
                          && relation.ConnectorId == connectorId
                          && connector.TechnicalConnection.TechnicalPlatformId == key.TechnicalPlatformId
                          && !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted && !platform.IsDeleted
                    select new
                    {
                        ApplicationId = application.PublicId,
                        ApplicationName = application.Name,
                        ConnectorId = connector.PublicId,
                        ConnectorCode = connector.Code,
                        ConnectorName = connector.Name,
                        PlatformId = platform.PublicId,
                        PlatformName = platform.Name
                    })
                    .FirstOrDefaultAsync(cancellationToken);
                if (target is null)
                {
                    continue;
                }
                var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(
                    calculation,
                    key.BusinessApplicationId,
                    key.TechnicalPlatformId,
                    connectorId,
                    accountId: null,
                    TechnicalPermissionOperationTypes.Grant,
                    cancellationToken, readCatalog);
                if (!expected.HasTargets)
                {
                    continue;
                }
                expectedAccess.Add(new ApplicationConnectorAccountRecipientExpectedAccessItem(
                    target.PlatformId,
                    target.PlatformName,
                    target.ApplicationId,
                    target.ApplicationName,
                    target.ConnectorId,
                    target.ConnectorCode,
                    target.ConnectorName,
                    await BuildPhysicalAccessItemsAsync(
                        expected,
                        [],
                        [],
                        [],
                        [],
                        key.BusinessApplicationId,
                        key.TechnicalPlatformId,
                        cancellationToken, readCatalog)));
            }
        }

        var accountReuseParameter = await _db.SystemParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Key == AccountCreationParameters.AllowAccountReuseOnReplication)
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);

        var personOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, nameof(Person),
            new Dictionary<long, Guid> { [personId] = personPublicId }, cancellationToken);
        return new ApplicationConnectorAccountRecipientAccessWorkspace(
            personPublicId,
            effectiveAt,
            items,
            expectedAccess,
            AccountCreationParameters.IsAccountReuseOnReplicationEnabled(accountReuseParameter),
            DefaultMainAccountOnCreate: !await _db.Accounts.IgnoreQueryFilters().AnyAsync(x => x.PersonId == personId, cancellationToken),
            CreationOperations: (personOperations.GetValueOrDefault(personId) ?? [])
                .Where(x => x.OperationType == ExecutionOperationTypes.Create && x.JobType == ExecutionQueueTypes.AccessModelReconciliation).ToArray())
        { ExpectedCalculationAvailable = availableCalculation is not null,
          Associations = items.Select(x => x.Presentation!).Concat(
            await ReadObservedAssociationsWithoutRecipientAsync(personId, items, availableCalculation, cancellationToken)).ToArray() };
    }

    private async Task<IReadOnlyList<ApplicationConnectorAccountRecipientTechnicalAccessItem>> BuildPhysicalAccessItemsAsync(
        ExpectedPhysicalAccessPlan expected,
        IReadOnlyCollection<long> observedRoleIds,
        IReadOnlyCollection<long> observedPermissionIds,
        IReadOnlyCollection<long> absentRoleIds,
        IReadOnlyCollection<long> absentPermissionIds,
        long businessApplicationId,
        long technicalPlatformId,
        CancellationToken cancellationToken,
        RecipientWorkspaceAccessCatalog? readCatalog = null
    )
    {
        var roleIds = expected.Roles.Keys.Concat(observedRoleIds).Distinct().ToArray();
        var permissionIds = expected.Permissions.Keys.Concat(observedPermissionIds).Distinct().ToArray();
        if (readCatalog is not null)
        {
            var roleRows = await readCatalog.ReadAsync(true, roleIds, cancellationToken);
            var permissionRows = await readCatalog.ReadAsync(false, permissionIds, cancellationToken);
            ApplicationConnectorAccountRecipientTechnicalAccessItem Present(RecipientWorkspaceAccessCatalog.Entry row, bool role)
            {
                var targets = role ? expected.Roles : expected.Permissions;
                return BuildCatalogAccessItem(role ? TechnicalRoleResolvedKinds.TechnicalRole : TechnicalRoleResolvedKinds.TechnicalPermission,
                    row.PublicId, row.Code, row.Name, targets.ContainsKey(row.Id),
                    (role ? observedRoleIds : observedPermissionIds).Contains(row.Id),
                    (role ? absentRoleIds : absentPermissionIds).Contains(row.Id),
                    targets.TryGetValue(row.Id, out var target) ? target.AssignmentSources.Select(x => x.Reason) : []);
            }
            return roleRows.Where(InScope).Select(x => Present(x, true))
                .Concat(permissionRows.Where(InScope).Select(x => Present(x, false)))
                .OrderBy(x => x.AccessType == TechnicalRoleResolvedKinds.TechnicalRole ? 0 : 1)
                .ThenBy(x => x.Name).ToArray();

            bool InScope(RecipientWorkspaceAccessCatalog.Entry row) => row.ConnectorId.HasValue && !row.ConnectorDeleted
                && row.ApplicationId == businessApplicationId && row.PlatformId == technicalPlatformId;
        }
        var roles = roleIds.Length == 0
            ? new List<TechnicalRole>()
            : await (
                from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id
                where !role.IsDeleted
                      && !connector.IsDeleted
                      && roleIds.Contains(role.Id)
                      && role.BusinessApplicationId == businessApplicationId
                      && connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId
                select role).ToListAsync(cancellationToken);
        var permissions = permissionIds.Length == 0
            ? new List<TechnicalPermission>()
            : await (
                from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
                where !permission.IsDeleted && !connector.IsDeleted
                      && permissionIds.Contains(permission.Id)
                      && permission.BusinessApplicationId == businessApplicationId
                      && connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId
                select permission).ToListAsync(cancellationToken);

        return roles.Select(role =>
                BuildCatalogAccessItem(
                    TechnicalRoleResolvedKinds.TechnicalRole,
                    role.PublicId,
                    role.Code,
                    role.Name,
                    expected.Roles.ContainsKey(role.Id),
                    observedRoleIds.Contains(role.Id),
                    absentRoleIds.Contains(role.Id),
                    expected.Roles.TryGetValue(role.Id, out var target)
                        ? target.AssignmentSources.Select(x => x.Reason)
                        : []))
            .Concat(permissions.Select(permission =>
                BuildCatalogAccessItem(
                    TechnicalRoleResolvedKinds.TechnicalPermission,
                    permission.PublicId,
                    permission.Code,
                    permission.Name,
                    expected.Permissions.ContainsKey(permission.Id),
                    observedPermissionIds.Contains(permission.Id),
                    absentPermissionIds.Contains(permission.Id),
                    expected.Permissions.TryGetValue(permission.Id, out var target)
                        ? target.AssignmentSources.Select(x => x.Reason)
                        : [])))
            .OrderBy(x => x.AccessType == TechnicalRoleResolvedKinds.TechnicalRole ? 0 : 1)
            .ThenBy(x => x.Name)
            .ToArray();
    }

    internal static ApplicationConnectorAccountRecipientTechnicalAccessItem BuildCatalogAccessItem(
        string accessType,
        Guid accessId,
        string code,
        string name,
        bool isDesired,
        bool isObserved,
        bool isConfirmedAbsent,
        IEnumerable<string> origins
    )
    {
        var classification = isDesired && isObserved
            ? EffectiveAccessClassifications.Ok
            : isDesired
                ? isConfirmedAbsent ? EffectiveAccessClassifications.Missing : EffectiveAccessClassifications.Unknown
                : isObserved
                    ? EffectiveAccessClassifications.Excess
                    : "NotSelected";
        return new ApplicationConnectorAccountRecipientTechnicalAccessItem(
            accessType,
            accessId,
            code,
            name,
            isDesired,
            isDesired,
            isObserved,
            classification,
            origins.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private async Task EnsureNoOtherPolicyReceiverAsync(
        long personId,
        long businessApplicationConnectorId,
        long? excludedLinkId,
        CancellationToken cancellationToken
    )
    {
        var existingReceiver = await (
            from link in _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            join accountTechnicalConnection in _db.AccountTechnicalConnections.IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join account in _db.Accounts.IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
            where !link.IsDeleted
                  && (!excludedLinkId.HasValue || link.Id != excludedLinkId.Value)
                  && link.PersonId == personId
                  && link.BusinessApplicationConnectorId == businessApplicationConnectorId
            select account.Username).FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(existingReceiver))
        {
            throw new InvalidOperationException($"La vinculación Aplicación-Conector ya tiene asociada la Cuenta {existingReceiver}. Debe desvincularla antes de seleccionar otra.");
        }
    }

    private IAccessChangeTaskApplicationService RequireModelTasks()
    {
        return _modelTasks ?? throw new InvalidOperationException("El gobierno de cambios no está disponible para administrar el modelo de Cuenta.");
    }

    private async Task<Guid?> PendingAccountDeletionTaskIdAsync(
        long accountId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.AccountEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == accountId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<UseCaseResponse?> ValidateAccountMutationAsync(
        long accountId,
        CancellationToken cancellationToken,
        long? modelTaskId = null,
        bool allowRetirement = false
    )
    {
        var taskId = await PendingAccountDeletionTaskIdAsync(accountId, cancellationToken);
        if (await PendingAccountModelTaskAsync(accountId, modelTaskId, cancellationToken))
            return UseCaseResponse.Conflict("La Cuenta tiene un cambio de modelo pendiente. Espere su resolución antes de modificarla.");
        var accountPersonId = await _db.Accounts.Where(x => x.Id == accountId).Select(x => x.PersonId).SingleOrDefaultAsync(cancellationToken);
        if (accountPersonId.HasValue && await HasPendingAccountCreationAsync(accountPersonId.Value, modelTaskId, cancellationToken))
            return UseCaseResponse.Conflict("La Identidad tiene un plan de Cuentas pendiente. Espere su resolución antes de modificar sus Cuentas.");
        if (!allowRetirement && await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.AccountTechnicalConnection.AccountId == accountId && x.Status == RecipientRetirementSnapshot.Retiring, cancellationToken))
            return UseCaseResponse.Conflict("La Cuenta tiene un receptor en retiro. Su identidad y configuración deben conservarse hasta verificar las revocaciones.");
        return taskId.HasValue
            ? UseCaseResponse.Conflict("La Cuenta tiene una eliminación pendiente y no puede modificarse ni iniciar nuevas operaciones.")
            : null;
    }

    private async Task<long[]> ActiveAccountTechnicalConnectionIdsAsync(
        long accountId,
        CancellationToken cancellationToken
    )
    {
        return await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccountId == accountId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    private async Task CancelPendingGrantTasksForInactiveAccountAsync(
        long accountId,
        IReadOnlyCollection<long> accountTechnicalConnectionIds,
        CancellationToken cancellationToken
    )
    {
        var pendingGrants = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && ActiveTaskStatuses.Contains(x.Status)
                        && x.RemediationType.EndsWith("Grant")
                        && (x.AccountId == accountId
                            || (x.AccountTechnicalConnectionId.HasValue
                                && accountTechnicalConnectionIds.Contains(x.AccountTechnicalConnectionId.Value))))
            .ToListAsync(cancellationToken);
        var changed = false;
        foreach (var pendingGrant in pendingGrants)
        {
            changed |= await TryCancelAccessRemediationTaskBeforePlatformAsync(
                pendingGrant,
                "Cancelada porque la Cuenta fue desactivada antes de ejecutar el otorgamiento.",
                originExecutionQueueItemId: null,
                cancellationToken);
        }
        if (changed)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<bool> TryCancelAccessRemediationTaskBeforePlatformAsync(
        AccessRemediationTask task,
        string reason,
        long? originExecutionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        if (originExecutionQueueItemId.HasValue && task.AccountId.HasValue
            && (task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue))
        {
            var personId = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == task.AccountId && !x.IsDeleted).Select(x => x.PersonId).SingleOrDefaultAsync(cancellationToken);
            if (!personId.HasValue) return false;
            var error = await new PolicyAccessReconciliationExecutionScopeService(_db)
                .ValidateAsync(task, personId.Value, "Cancel", cancellationToken, originExecutionQueueItemId);
            if (error is not null) return false;
        }
        var activeQueueStatuses = new[]
        {
            ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Running,
            ExecutionQueueStatuses.Retry,
            ExecutionQueueStatuses.Paused,
            ExecutionQueueStatuses.Failed
        };
        var queueItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == nameof(AccessRemediationTask)
                        && x.EntityId == task.Id
                        && activeQueueStatuses.Contains(x.Status))
            .ToListAsync(cancellationToken);
        if (task.Status is AccessRemediationStatuses.Running or AccessRemediationStatuses.VerificationPending
            || (!task.IsDryRunOnly && task.ExecutedAt.HasValue && !task.VerifiedAt.HasValue)
            || AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, task.ResultSummary, task.IsDryRunOnly, task.RemediationType) is not null
            || queueItems.Any(x => x.Status == ExecutionQueueStatuses.Running
                || AccessRemediationExecutionPolicy.GetCancelBlockReason(x.JobType, x.Status, x.Attempts, x.ResultJson) is not null))
        {
            return false;
        }

        await AccessRemediationTaskOriginRecorder.RecordAsync(
            _db,
            task,
            originExecutionQueueItemId,
            cancellationToken, cancellation: true);
        var now = DateTimeOffset.UtcNow;
        task.Status = AccessRemediationStatuses.Cancelled;
        task.Comment = $"{task.Comment} | {reason}".Trim(' ', '|');
        task.UpdatedAt = now;
        foreach (var queueItem in queueItems)
            await new ExecutionQueueService(_db, audit: _audit, recipientAccess: () => this)
                .CancelByInternalIdAsync(queueItem.Id, reason, cancellationToken);
        return true;
    }

    private async Task<UseCaseResponse?> ValidateAccountDeleteBlockersAsync(
        AccountLifecycleContext context,
        CancellationToken cancellationToken
    )
    {
        if (ActiveEntityStatuses.Contains(context.Account.Status))
        {
            return UseCaseResponse.Conflict("Primero debe desactivar la Cuenta y completar sus revocaciones gobernadas.");
        }

        var connectorIds = await ActiveAccountTechnicalConnectionIdsAsync(context.Account.Id, cancellationToken);
        await CancelPendingGrantTasksForInactiveAccountAsync(context.Account.Id, connectorIds, cancellationToken);
        var pendingTaskCount = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && ActiveTaskStatuses.Contains(x.Status)
                             && (x.AccountId == context.Account.Id
                                 || (x.AccountTechnicalConnectionId.HasValue && connectorIds.Contains(x.AccountTechnicalConnectionId.Value))),
                cancellationToken);
        var activePermissionCount = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.AccountId == context.Account.Id
                             && x.ObservedState == TechnicalAccessAssignmentStates.Present,
                cancellationToken);
        var activeRoleCount = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.AccountId == context.Account.Id
                             && x.ObservedState == TechnicalAccessAssignmentStates.Present,
                cancellationToken);
        var blockers = new List<AccountLifecycleBlocker>();
        if (pendingTaskCount > 0)
        {
            blockers.Add(new(nameof(AccessRemediationTask), nameof(AccessRemediationTask.AccountId), pendingTaskCount));
        }
        if (activePermissionCount > 0)
        {
            blockers.Add(new(nameof(AccountTechnicalPermissionAssignment), nameof(AccountTechnicalPermissionAssignment.AccountId), activePermissionCount));
        }
        if (activeRoleCount > 0)
        {
            blockers.Add(new(nameof(AccountTechnicalRoleAssignment), nameof(AccountTechnicalRoleAssignment.AccountId), activeRoleCount));
        }
        return blockers.Count == 0
            ? null
            : new UseCaseResponse(
                UseCaseHttpStatus.Conflict,
                new
                {
                    code = "account-has-operational-dependencies",
                    entity = nameof(Account),
                    blockers,
                    message = "La Cuenta tiene tareas gobernadas pendientes o acceso técnico observado activo y todavía no puede eliminarse."
                });
    }

    private static UseCaseResponse PendingAccountDelete(
        Guid accountId,
        Guid taskId
    )
    {
        return new(
            UseCaseHttpStatus.Conflict,
            new
            {
                code = "entity-delete-pending",
                entity = nameof(Account),
                id = accountId,
                deletionTaskId = taskId,
                message = "La Cuenta ya tiene una eliminación pendiente."
            });
    }

    private static AccountDeleteSnapshot AccountSnapshot(
        Account account,
        IReadOnlyList<long> recipientIds,
        IReadOnlyList<long> connectorIds,
        bool wereOwnedRelationsDeleted
    )
    {
        return new(
            account.Id,
            account.PublicId,
            account.PersonId,
            account.TechnicalPlatformId,
            account.Username,
            account.Domain,
            account.AccountType,
            account.Status,
            account.IsPrivileged,
            account.Source,
            account.Notes,
            recipientIds,
            connectorIds,
            account.IsDeleted,
            wereOwnedRelationsDeleted);
    }

    private async Task<AccountLifecycleContext?> LoadAccountLifecycleContextAsync(
        long personId,
        long accountId,
        CancellationToken cancellationToken
    )
    {
        var account = await _db.Accounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == accountId && !x.IsDeleted && x.PersonId == personId, cancellationToken);
        if (account is null)
        {
            return null;
        }
        var person = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
            .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            return null;
        }
        var links = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Include(x => x.BusinessApplicationConnector)
            .Include(x => x.AccountTechnicalConnection)
            .Where(x => !x.IsDeleted
                        && x.PersonId == personId
                        && x.AccountTechnicalConnection.AccountId == accountId)
            .ToListAsync(cancellationToken);
        return new AccountLifecycleContext(person, account, links);
    }

    private async Task WriteAccountLifecycleAuditAsync(
        string eventType,
        Account account,
        string reason,
        string message,
        long? modelTaskId,
        CancellationToken cancellationToken
    )
    {
        var reasonContext = await AccountReasonContextAsync(modelTaskId, reason, cancellationToken);
        await _audit.WriteOperationReasonAsync(eventType, nameof(Account), account.PublicId,
            null, new { account.Id, account.Status }, reason.Trim(), reasonContext,
            cancellationToken, module: "IAM", category: "Gobierno de accesos", message: message);
    }

    private Task WriteAccountLifecycleAuditAsync(
        string eventType,
        Guid accountPublicId,
        AccountDeleteSnapshot oldValues,
        AccountDeleteSnapshot newValues,
        string reason,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        OperationReasonContext? reasonContext = null
    )
    {
        return reasonContext is null
            ? _audit.WriteCapturedOperationReasonAsync(eventType, nameof(Account), accountPublicId, oldValues,
                new { snapshot = newValues, executionQueueItemId }, reason.Trim(), cancellationToken: cancellationToken,
                module: "IAM", category: "Gobierno de accesos",
                message: "Cuenta eliminada lógicamente después de completar sus accesos gobernados")
            : _audit.WriteOperationReasonAsync(eventType, nameof(Account), accountPublicId, oldValues,
                new { snapshot = newValues, executionQueueItemId }, reason.Trim(), reasonContext,
                cancellationToken: cancellationToken, module: "IAM", category: "Gobierno de accesos",
                message: "Cuenta eliminada lógicamente después de completar sus accesos gobernados");
    }

    private static bool IsPolicyExpected(
        EffectiveTechnicalAccess access,
        long applicationId,
        long technicalPlatformId
    )
    {
        return access.BusinessApplicationId == applicationId
           && access.TechnicalPlatformId == technicalPlatformId
           && access.ExpectedOrigins.Any(IsPolicyOrigin);
    }

    private static bool IsDirectPolicyExpected(
        EffectiveTechnicalAccess access,
        long applicationId,
        long technicalPlatformId
    )
    {
        return access.BusinessApplicationId == applicationId
           && access.TechnicalPlatformId == technicalPlatformId
           && access.ExpectedOrigins.Any(origin => IsPolicyOrigin(origin) && !origin.ParentTechnicalRoleId.HasValue);
    }

    internal static bool IsPolicyOrigin(
        EffectiveAccessOrigin origin
    )
    {
        return origin.SourceType.StartsWith("Formal", StringComparison.OrdinalIgnoreCase)
           || origin.SourceType.Equals("PersonAgileRoleAssignment", StringComparison.OrdinalIgnoreCase)
           || (origin.SourceType.Equals("AuthorizedException", StringComparison.OrdinalIgnoreCase)
               && origin.AccountId is > 0);
    }

    private sealed record AccountLifecycleContext(
        Person Person,
        Account Account,
        IReadOnlyList<ApplicationConnectorAccountRecipient> Links
    );

    private sealed record AccountLifecycleBlocker(
        string Entity,
        string Field,
        int Count
    );

    private sealed record AccountDeleteSnapshot(
        long Id,
        Guid PublicId,
        long? PersonId,
        long TechnicalPlatformId,
        string Username,
        string? Domain,
        string AccountType,
        string Status,
        bool IsPrivileged,
        string Source,
        string Notes,
        IReadOnlyList<long> RecipientIds,
        IReadOnlyList<long> ConnectorIds,
        bool IsDeleted,
        bool OwnedRelationsDeleted
    );

}
