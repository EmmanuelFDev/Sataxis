using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private sealed record InternalCreatePersonApplicationConnectorAccountRecipientRequest(
        long BusinessApplicationConnectorId
    );

    private sealed record InternalCreatePersonAccountRequest(
        string Username,
        string? Domain,
        long TechnicalPlatformId,
        bool IsPrivileged,
        string? Notes,
        string Reason,
        IReadOnlyList<InternalCreatePersonApplicationConnectorAccountRecipientRequest> Recipients,
        long? ExistingAccountId = null
    );

    private sealed record InternalCreatePersonAccountsRequest(
        IReadOnlyList<InternalCreatePersonAccountRequest> Accounts,
        bool? IsMainAccount = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PrepareOnly = false,
        [property: JsonPropertyName("AutomaticResolution"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        LogicalAccountResolutionSelection? RequirementResolution = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? PreparationTaskId = null
    );

    private async Task<UseCaseResponse> BuildAccountCreationPlanAsync(
        Guid personId,
        CreatePersonAccountsByConnectorRequest request,
        CancellationToken cancellationToken, AccountCreationPlanSnapshot? approved = null, long? taskId = null, long? previewRequester = null
    )
    {
        request = request with { Reason = request.Reason?.Trim() ?? string.Empty };
        var internalPersonId = await ResolvePersonIdAsync(personId, cancellationToken);
        if (!internalPersonId.HasValue)
        {
            return UseCaseResponse.NotFound("No se encontró la Identidad.");
        }

        var username = request.Username?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(username))
        {
            return UseCaseResponse.BadRequest("Debe indicar el nombre de la Cuenta.");
        }
        if (request.FirstConnectorId == Guid.Empty)
        {
            return UseCaseResponse.BadRequest("Debe seleccionar el primer Conector.");
        }
        var preparationIds = request.PreparationApplicationIds;
        if (preparationIds is not null && (request.Replicate || preparationIds.Count == 0
            || preparationIds.Contains(Guid.Empty) || preparationIds.Distinct().Count() != preparationIds.Count))
        {
            return UseCaseResponse.BadRequest("Para preparar una Cuenta, seleccione Aplicaciones distintas del mismo Conector y desactive la réplica.");
        }
        if (request.Decisions is null || request.Decisions.Count == 0 || request.Decisions.Any(x => x is null))
        {
            return UseCaseResponse.BadRequest("Debe indicar las decisiones de los Conectores incluidos u omitidos.");
        }

        var duplicateDecision = request.Decisions
            .GroupBy(x => x.ConnectorId)
            .FirstOrDefault(x => x.Count() > 1);
        if (duplicateDecision is not null)
        {
            return UseCaseResponse.BadRequest("No puede indicar más de una decisión para el mismo Conector.");
        }

        var workspace = await BuildWorkspaceAsync(internalPersonId.Value, DateTimeOffset.UtcNow, cancellationToken);
        var coveredTargetKeys = workspace.Items
            .Where(x => ActiveEntityStatuses.Contains(x.Status) || x.Status == RecipientRetirementSnapshot.Retiring)
            .Select(x => (x.BusinessApplicationId, x.ConnectorId))
            .ToHashSet();
        var availableTargets = preparationIds is null
            ? workspace.ExpectedAccess.Where(x => !coveredTargetKeys.Contains((x.BusinessApplicationId, x.ConnectorId)))
                .Select(x => new AccountCreationScope(x.BusinessApplicationId, x.ConnectorId, x.TechnicalPlatformId)).ToArray()
            : await AccountPreparationTargets(internalPersonId.Value)
                .Where(x => x.Connector.PublicId == request.FirstConnectorId && preparationIds.Contains(x.BusinessApplication.PublicId))
                .Select(x => new AccountCreationScope(x.BusinessApplication.PublicId, x.Connector.PublicId,
                    x.Connector.TechnicalConnection.TechnicalPlatform!.PublicId))
                .ToArrayAsync(cancellationToken);
        if (preparationIds is not null && availableTargets.Length != preparationIds.Count)
        {
            return UseCaseResponse.Conflict("Una de las vinculaciones Aplicación-Conector elegidas ya no está disponible para preparar la Cuenta.");
        }
        var targetsByConnector = availableTargets
            .GroupBy(x => x.ConnectorId)
            .ToDictionary(x => x.Key, x => x.ToArray());

        if (!targetsByConnector.ContainsKey(request.FirstConnectorId))
        {
            return UseCaseResponse.Conflict("El primer Conector ya no está disponible para el alta. Actualice el detalle de la Identidad y revise la operación.");
        }

        var decisionsByConnector = request.Decisions.ToDictionary(x => x.ConnectorId);
        if (request.Replicate)
        {
            if (decisionsByConnector.Count != targetsByConnector.Count
                || targetsByConnector.Keys.Any(x => !decisionsByConnector.ContainsKey(x)))
            {
                return UseCaseResponse.Conflict("Los Conectores requeridos cambiaron desde que se preparó la réplica. Actualice el detalle de la Identidad y revise todas las filas.");
            }
        }
        else if (decisionsByConnector.Count != 1 || !decisionsByConnector.ContainsKey(request.FirstConnectorId))
        {
            return UseCaseResponse.BadRequest("Sin Replicar sólo puede enviar una decisión para el primer Conector.");
        }

        var firstDecision = decisionsByConnector[request.FirstConnectorId];
        if (string.Equals(firstDecision.Action, PersonAccountConnectorDecisionActions.Omit, StringComparison.OrdinalIgnoreCase))
        {
            return UseCaseResponse.BadRequest("La primera fila no puede quitarse de la operación.");
        }
        if (!string.Equals(firstDecision.Action, PersonAccountConnectorDecisionActions.Create, StringComparison.OrdinalIgnoreCase))
        {
            return UseCaseResponse.BadRequest("La primera fila siempre debe crear una Cuenta nueva.");
        }

        var orderedDecisions = request.Decisions
            .OrderBy(x => x.ConnectorId == request.FirstConnectorId ? 0 : 1)
            .ThenBy(x => x.ConnectorId)
            .ToArray();
        var plannedAccounts = new List<InternalCreatePersonAccountRequest>();
        int? firstAccountIndex = null;

        foreach (var decision in orderedDecisions)
        {
            var action = decision.Action?.Trim() ?? string.Empty;
            if (!targetsByConnector.TryGetValue(decision.ConnectorId, out var connectorTargets))
            {
                return UseCaseResponse.Conflict("Uno de los Conectores de la operación ya no requiere una Cuenta. Actualice el detalle de la Identidad.");
            }
            if (string.Equals(action, PersonAccountConnectorDecisionActions.Omit, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!request.Replicate
                && !string.Equals(action, PersonAccountConnectorDecisionActions.Create, StringComparison.OrdinalIgnoreCase))
            {
                return UseCaseResponse.BadRequest("Sin Replicar, el primer Conector siempre crea una Cuenta nueva.");
            }
            if (!workspace.AllowAccountReuseOnReplication
                && request.Replicate
                && !string.Equals(action, PersonAccountConnectorDecisionActions.Create, StringComparison.OrdinalIgnoreCase))
            {
                return UseCaseResponse.Conflict("La configuración exige crear una Cuenta nueva por cada Conector incluido en Replicar. Quite la fila o revise la operación.");
            }

            var applicationIds = connectorTargets.Select(x => x.ApplicationId).Distinct().ToArray();
            var resolvedRecipients = await (
                from relation in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on relation.BusinessApplicationId equals application.Id
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on relation.ConnectorId equals connector.Id
                where !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                      && connector.PublicId == decision.ConnectorId
                      && applicationIds.Contains(application.PublicId)
                      && application.Status == "Active"
                      && ActiveEntityStatuses.Contains(connector.Status)
                select new
                {
                    relation.Id,
                    TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
                })
                .ToListAsync(cancellationToken);
            if (resolvedRecipients.Count != applicationIds.Length)
            {
                return UseCaseResponse.Conflict("La composición del Conector cambió desde que se preparó la operación. Actualice el detalle de la Identidad.");
            }

            var platformIds = resolvedRecipients.Select(x => x.TechnicalPlatformId).Distinct().ToArray();
            if (platformIds.Length != 1)
            {
                return UseCaseResponse.Conflict("El Conector no tiene una única Plataforma Técnica válida.");
            }
            var recipients = resolvedRecipients
                .Select(x => new InternalCreatePersonApplicationConnectorAccountRecipientRequest(x.Id))
                .ToArray();

            if (string.Equals(action, PersonAccountConnectorDecisionActions.Create, StringComparison.OrdinalIgnoreCase))
            {
                plannedAccounts.Add(new InternalCreatePersonAccountRequest(
                    username,
                    request.Domain,
                    platformIds[0],
                    request.IsPrivileged,
                    request.Notes,
                    request.Reason,
                    recipients));
                if (decision.ConnectorId == request.FirstConnectorId)
                {
                    firstAccountIndex = plannedAccounts.Count - 1;
                }
                continue;
            }

            if (!workspace.AllowAccountReuseOnReplication && request.Replicate)
            {
                return UseCaseResponse.Conflict("La reutilización de Cuentas al replicar está deshabilitada.");
            }

            if (string.Equals(action, PersonAccountConnectorDecisionActions.UseFirst, StringComparison.OrdinalIgnoreCase))
            {
                if (decision.ConnectorId == request.FirstConnectorId || !firstAccountIndex.HasValue)
                {
                    return UseCaseResponse.BadRequest("Usar Cuenta de la primera fila sólo está disponible desde una fila posterior y requiere conservar la primera.");
                }
                var firstAccount = plannedAccounts[firstAccountIndex.Value];
                if (firstAccount.TechnicalPlatformId != platformIds[0])
                {
                    return UseCaseResponse.Conflict("La Cuenta de la primera fila pertenece a otra Plataforma Técnica y no puede reutilizarse para este Conector.");
                }
                plannedAccounts[firstAccountIndex.Value] = firstAccount with
                {
                    Recipients = firstAccount.Recipients.Concat(recipients).ToArray()
                };
                continue;
            }

            if (string.Equals(action, PersonAccountConnectorDecisionActions.UseExisting, StringComparison.OrdinalIgnoreCase))
            {
                if (!decision.AccountId.HasValue)
                {
                    return UseCaseResponse.BadRequest("Debe seleccionar la Cuenta existente que se utilizará.");
                }
                var existing = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == decision.AccountId.Value
                                              && x.PersonId == internalPersonId.Value
                                              && !x.IsDeleted
                                              && ActiveEntityStatuses.Contains(x.Status), cancellationToken);
                if (existing is null)
                {
                    return UseCaseResponse.Conflict("La Cuenta existente seleccionada no está disponible para esta Identidad.");
                }
                if (existing.TechnicalPlatformId != platformIds[0])
                {
                    return UseCaseResponse.Conflict("La Cuenta existente seleccionada pertenece a otra Plataforma Técnica.");
                }
                if (decision.RowVersion is not { Length: 8 })
                    return UseCaseResponse.BadRequest("Debe indicar la versión original de cada Cuenta reutilizada.");
                UpdateVersion.RequireMatch(Convert.ToBase64String(decision.RowVersion), existing.RowVersion);
                if (await ValidateAccountMutationAsync(existing.Id, cancellationToken, taskId) is { } blocked) return blocked;
                plannedAccounts.Add(new InternalCreatePersonAccountRequest(
                    existing.Username,
                    existing.Domain,
                    existing.TechnicalPlatformId,
                    existing.IsPrivileged,
                    existing.Notes,
                    request.Reason,
                    recipients,
                    existing.Id));
                if (decision.ConnectorId == request.FirstConnectorId)
                {
                    firstAccountIndex = plannedAccounts.Count - 1;
                }
                continue;
            }

            return UseCaseResponse.BadRequest("La acción indicada para uno de los Conectores no es válida.");
        }

        if (plannedAccounts.Count == 0)
        {
            return UseCaseResponse.BadRequest("Debe conservar al menos una fila para crear o utilizar una Cuenta.");
        }

        return await PrepareAccountCreationPlanAsync(internalPersonId.Value, request,
            new InternalCreatePersonAccountsRequest(plannedAccounts, request.IsMainAccount, PrepareOnly: preparationIds is not null),
            workspace.AllowAccountReuseOnReplication, availableTargets,
            approved, taskId, cancellationToken, previewRequester);
    }

    private async Task<UseCaseResponse> ApplyAccountCreationPlanCoreAsync(
        long personId,
        InternalCreatePersonAccountsRequest request,
        CancellationToken cancellationToken,
        long? taskId,
        OperationReasonContext? automaticReason = null
    )
    {
        if (request.Accounts is null || request.Accounts.Count == 0)
        {
            return UseCaseResponse.BadRequest("Debe indicar al menos una Cuenta para crear.");
        }

        var person = await _db.Persons.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Identidad.");
        }

        var calculation = request.PrepareOnly ? null : await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        if (!request.PrepareOnly && calculation is null)
        {
            return UseCaseResponse.BadRequest("No se pudo calcular el acceso esperado de la Identidad.");
        }

        var preparation = request.PreparationTaskId is long preparationId
            ? await ScheduledLogicalAccountPreparation.ReadAuthorityAsync(_db, preparationId, cancellationToken)
                ?? throw new InvalidOperationException("La asignación dejó de autorizar la preparación anticipada.")
            : null;
        var receiverKeys = new HashSet<long>();

        foreach (var accountRequest in request.Accounts)
        {
            var username = accountRequest.Username?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(username))
            {
                return UseCaseResponse.BadRequest("Todas las Cuentas deben tener un nombre.");
            }
            if (accountRequest.TechnicalPlatformId <= 0)
            {
                return UseCaseResponse.BadRequest($"La Cuenta {username} debe tener una Plataforma Técnica válida.");
            }
            if (accountRequest.ExistingAccountId.HasValue)
            {
                var existingAccountIsValid = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .AnyAsync(x => x.Id == accountRequest.ExistingAccountId.Value
                                   && x.PersonId == personId
                                   && x.TechnicalPlatformId == accountRequest.TechnicalPlatformId
                                   && !x.IsDeleted
                                   && ActiveEntityStatuses.Contains(x.Status), cancellationToken);
                if (!existingAccountIsValid)
                {
                    return UseCaseResponse.Conflict($"La Cuenta existente {username} ya no está disponible para esta operación.");
                }
            }
            if (accountRequest.Recipients is null || accountRequest.Recipients.Count == 0)
            {
                return UseCaseResponse.BadRequest($"La Cuenta {username} debe tener al menos una vinculación Aplicación-Conector.");
            }

            var duplicatePairs = accountRequest.Recipients
                .GroupBy(x => x.BusinessApplicationConnectorId)
                .FirstOrDefault(x => x.Count() > 1);
            if (duplicatePairs is not null)
            {
                return UseCaseResponse.BadRequest($"La Cuenta {username} repite la misma vinculación Aplicación-Conector.");
            }

            foreach (var recipientRequest in accountRequest.Recipients)
            {
                if (recipientRequest.BusinessApplicationConnectorId <= 0)
                {
                    return UseCaseResponse.BadRequest($"La Cuenta {username} contiene una vinculación Aplicación-Conector inválida.");
                }

                var target = await (
                    from relation in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on relation.BusinessApplicationId equals application.Id
                    join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on relation.ConnectorId equals connector.Id
                    where relation.Id == recipientRequest.BusinessApplicationConnectorId
                          && !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                          && connector.TechnicalConnection.TechnicalPlatformId == accountRequest.TechnicalPlatformId
                          && application.Status == "Active"
                          && ActiveEntityStatuses.Contains(connector.Status)
                    select new
                    {
                        relation.BusinessApplicationId,
                        relation.ConnectorId
                    })
                    .FirstOrDefaultAsync(cancellationToken);
                if (target is null)
                {
                    return UseCaseResponse.BadRequest($"La vinculación Aplicación-Conector seleccionada no corresponde a la Plataforma de la Cuenta {username}.");
                }
                if (calculation is not null && !(await ResolveExpectedPhysicalAccessForConnectorAsync(
                    calculation,
                    target.BusinessApplicationId,
                    accountRequest.TechnicalPlatformId,
                    target.ConnectorId,
                    accountId: null,
                    TechnicalPermissionOperationTypes.Grant,
                    cancellationToken)).HasTargets)
                {
                    return UseCaseResponse.BadRequest($"La Cuenta {username} no puede ser receptora porque la Identidad no tiene objetivos físicos esperados para esa vinculación Aplicación-Conector.");
                }

                if (!receiverKeys.Add(recipientRequest.BusinessApplicationConnectorId))
                {
                    return UseCaseResponse.Conflict("Sólo una Cuenta activa puede recibir el acceso esperado para la misma vinculación Aplicación-Conector.");
                }

                var existingReceiver = await (
                    from link in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                    join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
                    join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
                    where !link.IsDeleted
                          && !account.IsDeleted
                          && ActiveEntityStatuses.Contains(link.Status)
                          && link.PersonId == personId
                          && link.BusinessApplicationConnectorId == recipientRequest.BusinessApplicationConnectorId
                    select account.Username).FirstOrDefaultAsync(cancellationToken);
                if (!string.IsNullOrWhiteSpace(existingReceiver))
                {
                    return UseCaseResponse.Conflict($"La vinculación Aplicación-Conector ya tiene asociada la Cuenta {existingReceiver}. Debe desvincularla antes de seleccionar otra.");
                }
            }

        }

        var createdAccounts = 0;
        var createdRelations = 0;
        Guid? createdMainAccountId = null;
        var reusedAccountIds = new HashSet<long>();
        try
        {
            await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                var selectMain = request.IsMainAccount == true;
                if (selectMain && (request.Accounts.Count != 1 || request.Accounts[0].ExistingAccountId.HasValue))
                    throw new InvalidOperationException("La creación múltiple no selecciona una Cuenta principal. Defina la principal después del alta.");
                if (selectMain && await _db.Accounts.AnyAsync(x => x.PersonId == personId && x.IsMainAccount && !x.IsDeleted, ct))
                    throw new InvalidOperationException("La Identidad ya tiene una Cuenta principal. Cambie su selección mediante la solicitud correspondiente.");
                if (selectMain && (await SATAxis.Infrastructure.AccountDiscovery.MainAccountService.FindBlockingTasksAsync(
                        _db, personId, null, taskId, ct)).Length > 0)
                    throw new InvalidOperationException("Hay una solicitud pendiente que afecta a la Cuenta principal.");
                var appliedAccounts = new List<(InternalCreatePersonAccountRequest Definition, Account Account)>();
                foreach (var accountRequest in request.Accounts)
                {
                    Account account;
                    if (accountRequest.ExistingAccountId.HasValue)
                    {
                        account = await _db.Accounts.IgnoreQueryFilters()
                            .FirstOrDefaultAsync(x => x.Id == accountRequest.ExistingAccountId.Value
                                                      && x.PersonId == personId
                                                      && !x.IsDeleted
                                                      && ActiveEntityStatuses.Contains(x.Status), ct)
                            ?? throw new InvalidOperationException($"La Cuenta existente {accountRequest.Username} ya no está disponible para esta operación.");
                        reusedAccountIds.Add(account.Id);
                    }
                    else
                    {
                        account = new Account
                        {
                            PersonId = personId,
                            TechnicalPlatformId = accountRequest.TechnicalPlatformId,
                            Username = accountRequest.Username.Trim(),
                            Domain = string.IsNullOrWhiteSpace(accountRequest.Domain) ? null : accountRequest.Domain.Trim(),
                            AccountType = "Named",
                            IsPrivileged = accountRequest.IsPrivileged,
                            IsMainAccount = selectMain,
                            Notes = string.IsNullOrWhiteSpace(accountRequest.Notes) ? string.Empty : accountRequest.Notes.Trim(),
                            Source = request.RequirementResolution is { IsManual: false } || preparation?.Decision.Mode == LogicalAccountDecisionMode.Automatic
                                ? "Automática SATAxis" : "Manual SATAxis",
                            Status = "Active"
                        };
                        account.NormalizeUsername();
                        _db.Accounts.Add(account);
                        await _db.SaveChangesAsync(ct);
                        createdAccounts++;
                        if (account.IsMainAccount) createdMainAccountId = account.PublicId;
                    }
                    appliedAccounts.Add((accountRequest, account));
                }
                if (IsIndependentAccountPlan(request))
                    await BindAccountCreationScopeAsync(taskId, personId, appliedAccounts.Select(row => row.Account).ToArray(), ct);
                foreach (var (accountRequest, account) in appliedAccounts)
                {
                    RequireAccountModelSuccess(await ApplyRecipientAssignmentsAsync(personId,
                        new(account.Id, accountRequest.Recipients.Select(x => x.BusinessApplicationConnectorId).ToArray(),
                            accountRequest.Reason, request.RequirementResolution is not null || preparation?.LateIncidentId is not null
                                ? ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution : ApplicationConnectorAccountRecipientSelectionSources.Manual,
                            AccessDeviationId: request.RequirementResolution?.IncidentId ?? preparation?.LateIncidentId,
                            ResolutionNotes: "La Cuenta receptora fue asociada durante el alta gobernada de Cuenta.",
                            PrepareOnly: request.PrepareOnly && request.RequirementResolution is null && preparation?.LateIncidentId is null,
                            InternalReason: automaticReason),
                        ct, taskId, applyingModel: true));
                    if (preparation is { LateIncidentId: null })
                        await ScheduledLogicalAccountPreparation.RecordAsync(_db, preparation, account, ct);
                    createdRelations += accountRequest.Recipients.Count;
                }
                var created = new
                    {
                        personId,
                        createdAccounts,
                        createdRelations,
                        MainAccountId = createdMainAccountId,
                        reusedAccounts = reusedAccountIds.Count,
                        Accounts = request.Accounts.Select(x => new
                        {
                            x.Username,
                            x.Domain,
                            x.TechnicalPlatformId,
                            AccountType = "Named",
                            x.IsPrivileged,
                            Notes = string.IsNullOrWhiteSpace(x.Notes) ? string.Empty : x.Notes.Trim()
                        })
                    };
                var reason = request.Accounts[0].Reason.Trim();
                if (taskId.HasValue)
                {
                    var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                        .Where(item => item.Id == taskId.Value && !item.IsDeleted)
                        .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
                    var context = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                        ?? throw new InvalidOperationException("La tarea de alta de Cuentas no conserva la procedencia del Motivo.");
                    await _audit.WriteOperationReasonAsync("PersonAccountsCreated", nameof(Person), person.PublicId,
                        null, created, reason, context, cancellationToken: ct, module: "IAM",
                        category: "Gobierno de accesos", message: "Cuentas y receptores Aplicación-Conector creados en una única operación");
                }
                else if (automaticReason is not null)
                    await _audit.WriteOperationReasonAsync("PersonAccountsCreated", nameof(Person), person.PublicId,
                        null, created, reason, automaticReason, cancellationToken: ct, module: "IAM",
                        category: "Gobierno de accesos", message: "Resolución de Cuenta lógica aplicada");
                else
                    await _audit.WriteCapturedOperationReasonAsync("PersonAccountsCreated", nameof(Person), person.PublicId,
                        newValues: created, justification: reason, cancellationToken: ct, module: "IAM",
                        category: "Gobierno de accesos", message: "Cuentas y receptores Aplicación-Conector creados en una única operación");
                if (IsIndependentAccountPlan(request))
                {
                    var operations = new List<string>();
                    if (createdAccounts > 0) operations.Add(ExecutionOperationTypes.Create);
                    if (createdRelations > 0 && reusedAccountIds.Count > 0) operations.Add(ExecutionOperationTypes.UpdateConnectors);
                    var noticePending = taskId.HasValue && await _db.AccessRemediationTaskOrigins.AnyAsync(origin => origin.ExecutionQueueItemId == taskId.Value, ct);
                    await FormalCatalogNotice.CaptureAsync(_db, person, operations, noticePending ? [personId] : [], ct, taskId,
                        accountPlan: true, accountCount: createdAccounts > 0 ? createdAccounts : reusedAccountIds.Count,
                        accountFinalOnly: request.PrepareOnly,
                        accounts: await FormalCatalogNotice.CaptureAccountsAsync(_db, appliedAccounts.Select(row =>
                            (row.Account, row.Definition.Recipients.Select(x => x.BusinessApplicationConnectorId).ToArray())), ct));
                }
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


        return UseCaseResponse.Ok(new PersonAccountCreationResponse(person.PublicId, null));
    }

}
