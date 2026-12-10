using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ManualBusinessActionService
{
    public Task<UseCaseResponse> RequestPersonSynchronizationAsync(Guid personId, string reason,
        AccountAccessSynchronizationSelection selection, CancellationToken cancellationToken = default)
        => TransactionAsync(ct => ReadOrRequestPersonSynchronizationAsync(personId, reason, selection, null, ct), cancellationToken);

    public async Task<UseCaseResponse> PreviewPersonSynchronizationAsync(Guid personId, AccountAccessSynchronizationSelection selection, Guid requester, CancellationToken ct)
        => await ReadOrRequestPersonSynchronizationAsync(personId, string.Empty, selection,
            await ApprovalPreviewPresentation.RequireRequesterAsync(db, requester, ct), ct);

    private async Task<UseCaseResponse> ReadOrRequestPersonSynchronizationAsync(Guid personId, string reason,
        AccountAccessSynchronizationSelection selection, long? previewRequester, CancellationToken ct)
    {
        var person = await db.Persons.SingleOrDefaultAsync(x => x.PublicId == personId && !x.IsDeleted && !x.CreationPending, ct);
        if (person is null) return UseCaseResponse.NotFound("No se encontró la Identidad.");
        if (!previewRequester.HasValue)
        {
            try { reason = await ReadSynchronizationReasonAsync(nameof(Person), reason, ct); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        }
        var targets = await recipients.GetSynchronizationTargetsByInternalIdAsync(person.Id, selection, ct);
        var command = await SynchronizationCommandAsync(person, targets, selection.ApplicationScope, reason, null, ct);
        if (previewRequester is long requester)
            return await PreviewSynchronizationAsync(nameof(Person), person.Id, command, requester, ct);
        var recoveryOrigins = await recipients.GetSynchronizationRecoveryOriginsByInternalIdAsync(person.Id, targets, ct);
        var after = await SynchronizationReviewAsync(person, null, command, ct);
        var before = after with { RequestedOperation = "Sin solicitar", AccountIds = [], Destinations = [] };
        var proposal = targets.Count == 0 ? null : await PrepareAsync(person, ExecutionOperationTypes.SynchronizeAccess,
            reason, before, after, command, [person.Id], ct, recoveryOrigins: recoveryOrigins);
        if (proposal is not null)
        {
            var requestId = await db.ExecutionQueueItems.Where(x => x.PublicId == proposal.Id).Select(x => x.Id).SingleAsync(ct);
            await recipients.RecoverSynchronizationOperabilityByInternalIdAsync(person.Id, targets, requestId, recoveryOrigins, ct);
            return UseCaseResponse.Ok(new AccessImpactResultDto(true, PendingMessage(proposal), [],
                new Dictionary<string, object?>(), ModelChangeTask: proposal));
        }
        var result = await recipients.QueueAuthorizedSynchronizationByInternalIdAsync(person.Id, targets,
            selection.ApplicationScope, reason, null, ct);
        if (result.InternalOriginExecutionQueueItemId is { } originId)
            await FormalCatalogNotice.CaptureAsync(db, person, [ExecutionOperationTypes.SynchronizeAccess], [person.Id], ct, originId, processOnly: true);
        return UseCaseResponse.Ok(new AccessImpactResultDto(result.Outcome != "NeedsAttention", result.Message, [],
            new Dictionary<string, object?>(), Reconciliation: result));
    }

    public Task<UseCaseResponse> RequestAccountSynchronizationAsync(Guid personId, Guid accountId, Guid? applicationId,
        Guid? connectorId, string reason, CancellationToken cancellationToken = default)
        => TransactionAsync(ct => ReadOrRequestAccountSynchronizationAsync(personId, accountId, applicationId, connectorId, reason, null, ct), cancellationToken);

    public async Task<UseCaseResponse> PreviewAccountSynchronizationAsync(Guid personId, Guid accountId, Guid? applicationId,
        Guid? connectorId, Guid requester, CancellationToken ct)
        => await ReadOrRequestAccountSynchronizationAsync(personId, accountId, applicationId, connectorId, string.Empty,
            await ApprovalPreviewPresentation.RequireRequesterAsync(db, requester, ct), ct);

    private async Task<UseCaseResponse> ReadOrRequestAccountSynchronizationAsync(Guid personId, Guid accountId, Guid? applicationId,
        Guid? connectorId, string reason, long? previewRequester, CancellationToken ct)
    {
        if (applicationId.HasValue != connectorId.HasValue) return UseCaseResponse.BadRequest("Debe indicar Aplicación y Conector juntos.");
        var person = await db.Persons.SingleOrDefaultAsync(x => x.PublicId == personId && !x.IsDeleted && !x.CreationPending, ct);
        if (person is null) return UseCaseResponse.NotFound("No se encontró la Identidad.");
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.PublicId == accountId && x.PersonId == person.Id && !x.IsDeleted, ct);
        if (account is null) return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
        if (!previewRequester.HasValue)
        {
            try { reason = await ReadSynchronizationReasonAsync(nameof(Account), reason, ct); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        }
        if (account.Status is not ("" or "Active" or "Activo" or "Approved" or "Aprobado")) return UseCaseResponse.Conflict("La Cuenta debe estar activa para sincronizar sus accesos.");
        var targets = await recipients.GetSynchronizationTargetsByInternalIdAsync(person.Id,
            new(AccountIds: [account.PublicId]), ct);
        if (applicationId.HasValue)
        {
            var app = await db.BusinessApplications.AsNoTracking().Where(x => x.PublicId == applicationId).Select(x => x.Id).SingleOrDefaultAsync(ct);
            var connector = await db.Connectors.AsNoTracking().Where(x => x.PublicId == connectorId).Select(x => x.Id).SingleOrDefaultAsync(ct);
            targets = targets.Where(x => x.BusinessApplicationId == app && x.ConnectorId == connector).ToArray();
            if (targets.Count != 1) return UseCaseResponse.NotFound("No se encontró un receptor único para la Cuenta, Aplicación y Conector.");
        }
        var command = await SynchronizationCommandAsync(person, targets, AccountAccessSynchronizationSelection.LinkedApplications,
            reason, account.Id, ct);
        if (previewRequester is long requester)
            return await PreviewSynchronizationAsync(nameof(Account), account.Id, command, requester, ct);
        var recoveryOrigins = await recipients.GetSynchronizationRecoveryOriginsByInternalIdAsync(person.Id, targets, ct);
        var after = await SynchronizationReviewAsync(person, account, command, ct);
        var before = after with { RequestedOperation = "Sin solicitar", AccountIds = [], Destinations = [] };
        var proposal = targets.Count == 0 ? null : await PrepareAsync(account, ExecutionOperationTypes.SynchronizeAccess,
            reason, before, after, command, [person.Id], ct, recoveryOrigins: recoveryOrigins);
        if (proposal is not null)
        {
            var requestId = await db.ExecutionQueueItems.Where(x => x.PublicId == proposal.Id).Select(x => x.Id).SingleAsync(ct);
            await recipients.RecoverSynchronizationOperabilityByInternalIdAsync(person.Id, targets, requestId, recoveryOrigins, ct);
        }
        var workspaceResponse = await recipients.GetAsync(person.PublicId, ct);
        if (workspaceResponse.Value is not ApplicationConnectorAccountRecipientAccessWorkspace workspace) return workspaceResponse;
        if (proposal is not null) return UseCaseResponse.Ok(workspace with
        {
            Synchronization = new(null, "", null, false, PendingMessage(proposal), proposal)
        });
        var result = await recipients.QueueAuthorizedSynchronizationByInternalIdAsync(person.Id, targets,
            command.ApplicationScope, command.Reason, null, ct);
        if (result.InternalOriginExecutionQueueItemId is { } originId)
            await FormalCatalogNotice.CaptureAsync(db, account, [ExecutionOperationTypes.SynchronizeAccess], [person.Id], ct, originId, processOnly: true);
        return UseCaseResponse.Ok(workspace with { Synchronization = new(null, "", null, true, result.Message) });
    }

    private async Task<string> ReadSynchronizationReasonAsync(string entityType, string reason, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            [new(entityType, ExecutionOperationTypes.SynchronizeAccess)], false, ct);
        return OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode)?.Trim() ?? string.Empty;
    }

    private async Task<UseCaseResponse> PreviewSynchronizationAsync(string entityType, long entityId,
        SynchronizationCommand command, long requester, CancellationToken ct)
    {
        if (command.Targets.Count == 0) return UseCaseResponse.Ok(new ApprovalPreviewDto([]));
        var item = new ExecutionQueueItem
        {
            EntityType = entityType, EntityId = entityId, JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
            OperationType = ExecutionOperationTypes.SynchronizeAccess,
            RequestedBySysUserId = requester,
            PayloadJson = JsonSerializer.Serialize(new { modelDefinitionJson = JsonSerializer.Serialize(command, Json) })
        };
        return UseCaseResponse.Ok(await new ModelApprovalPreview(db).ReadAsync(item,
            [new(entityType, ExecutionOperationTypes.SynchronizeAccess)], ct));
    }

    private async Task<ManualBusinessActionExecutionResult> ApplySynchronizationAsync(ExecutionQueueItem task, string definition, CancellationToken ct)
    {
        var command = JsonSerializer.Deserialize<SynchronizationCommand>(definition, Json)
            ?? throw new InvalidOperationException("La tarea no conserva el alcance aprobado de sincronización.");
        if (task.OperationType != ExecutionOperationTypes.SynchronizeAccess
            || task.EntityType == nameof(Person) && (command.AccountId.HasValue || task.EntityId != command.PersonId)
            || task.EntityType == nameof(Account) && (task.EntityId != command.AccountId || command.Targets.Any(x => x.AccountId != command.AccountId)))
            throw new InvalidOperationException("La sincronización no corresponde a la entidad aprobada.");
        var current = await recipients.GetSynchronizationTargetsByInternalIdAsync(command.PersonId,
            new(command.ApplicationScope, command.AccountPublicIds), ct);
        if (command.Targets.Count == 0 || command.Targets.Any(x => !current.Contains(x)))
            throw new InvalidOperationException("Una Cuenta o destino aprobado cambió de titularidad o dejó de estar disponible. No se ampliará ni sustituirá el alcance.");
        // Las Cuentas y destinos son los aprobados. La configuración técnica vigente puede corregirse sin perder esta autorización.
        var result = await recipients.QueueAuthorizedSynchronizationByInternalIdAsync(command.PersonId,
            command.Targets, command.ApplicationScope, command.Reason, task.Id, ct);
        return new(result.Message, GeneratedTasks: result.GeneratedTasks);
    }

    private async Task<SynchronizationCommand> SynchronizationCommandAsync(Person person,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, string applicationScope, string reason, long? accountId, CancellationToken ct)
    {
        var ids = targets.Select(x => x.AccountId).Distinct().ToArray();
        var publicIds = await db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.Id))
            .OrderBy(x => x.Id).Select(x => x.PublicId).ToArrayAsync(ct);
        return new(person.Id, accountId, publicIds, applicationScope, reason, targets.OrderBy(x => x.AccountId)
            .ThenBy(x => x.ConnectorId).ThenBy(x => x.BusinessApplicationId).ToArray());
    }

    private async Task<SynchronizationReview> SynchronizationReviewAsync(Person person, Account? account,
        SynchronizationCommand command, CancellationToken ct)
    {
        var destinations = new List<SynchronizationDestinationReview>();
        foreach (var target in command.Targets)
        {
            var accountRow = await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == target.AccountId, ct);
            var application = await db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == target.BusinessApplicationId, ct);
            var connector = await db.Connectors.AsNoTracking().SingleAsync(x => x.Id == target.ConnectorId, ct);
            destinations.Add(new($"{accountRow.Username} · {application.Name} · {connector.Name}", accountRow.PublicId, application.PublicId, connector.PublicId));
        }
        return new(account?.Username ?? person.FullName, person.Id, person.PublicId, account?.PublicId,
            "Sincronizar accesos", command.Reason,
            command.ApplicationScope == AccountAccessSynchronizationSelection.LinkedApplications ? "Aplicaciones vinculadas" : "Todas las Aplicaciones de los Conectores",
            command.AccountPublicIds, destinations);
    }

    private sealed record SynchronizationCommand(long PersonId, long? AccountId, IReadOnlyList<Guid> AccountPublicIds,
        string ApplicationScope, string Reason, IReadOnlyList<AccountAccessSynchronizationTarget> Targets);

    internal static IReadOnlyList<AccountAccessSynchronizationTarget>? ReadSynchronizationRecoveryTargets(ExecutionQueueItem task, long personId)
    {
        if (task.JobType != ExecutionQueueTypes.OperationalCatalogLifecycle || task.OperationType != ExecutionOperationTypes.SynchronizeAccess)
            return null;
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (payload.RootElement.GetProperty("operationVariant").GetString() != Variant) return null;
        var command = JsonSerializer.Deserialize<SynchronizationCommand>(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!, Json);
        return command is not null && command.PersonId == personId
            && (task.EntityType == nameof(Person) && task.EntityId == personId && command.AccountId is null
                || task.EntityType == nameof(Account) && task.EntityId == command.AccountId
                    && command.Targets.All(x => x.AccountId == command.AccountId)) ? command.Targets : null;
    }
    private sealed record SynchronizationReview(string Name, long PersonInternalId, Guid PersonId, Guid? AccountId,
        string RequestedOperation, string Justification, string ApplicationScope, IReadOnlyList<Guid> AccountIds,
        IReadOnlyList<SynchronizationDestinationReview> Destinations);
    private sealed record SynchronizationDestinationReview(string Name, Guid AccountId, Guid BusinessApplicationId, Guid ConnectorId);
}
