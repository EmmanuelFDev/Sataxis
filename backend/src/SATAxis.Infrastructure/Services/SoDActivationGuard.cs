using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed class SoDActivationGuard(SataxisDbContext db) : ISoDActivationGuard
{
    private sealed record ProspectiveAccess(long? BusinessApplicationId, long TechnicalPlatformId);

    public Task<TResult> ExecuteAsync<TResult>(
        long internalExecutionQueueItemId,
        Func<CancellationToken, Task<TResult>> applyActivation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(applyActivation);
        return SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            // Conservar el orden del registro: primero la reserva de modelo y después sus filas de negocio.
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == internalExecutionQueueItemId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró la tarea de activación que debe validar SoD.");
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var unitModel = task.EntityType == nameof(OrganizationUnit) && payload.RootElement.TryGetProperty("operationVariant", out var variant)
                && variant.GetString() == OrganizationTreeAdministrationService.ModelOperationVariant;
            var applicationModel = task.EntityType == nameof(BusinessApplication) && payload.RootElement.TryGetProperty("operationVariant", out var appVariant)
                && appVariant.GetString() == BusinessApplicationManagementService.ModelVariant;
            var activates = task.OperationType == ExecutionOperationTypes.Activate || payload.RootElement.TryGetProperty("operationTypes", out var operations)
                && operations.ValueKind == JsonValueKind.Array && operations.EnumerateArray().Any(x => x.GetString() == ExecutionOperationTypes.Activate);
            if ((!activates && !unitModel && !applicationModel) || task.Status != ExecutionQueueStatuses.Running)
                throw new InvalidOperationException("La tarea no está ejecutando una activación gobernada válida.");

            if (ModelPopulationReconciliationCheckpointService.Handles(task))
                await new ModelPopulationReconciliationCheckpointService(db).PrepareActivationAsync(task.Id, task.EntityType,
                    task.EntityId ?? throw new InvalidOperationException("La activación no identifica la entidad formal."), ct);
            var modelResults = await ModelReconciliationCheckpointReader.ReadResultsAsync(db, [task], ct);
            var resultJson = modelResults.GetValueOrDefault(task.Id, task.ResultJson);
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(resultJson);
            var activationPopulation = PolicyActivationPopulationCheckpoint.Read(resultJson);
            if (checkpoint is null && activationPopulation is null)
                throw new SataxisExecutionException(
                    "SOD_ACTIVATION_SCOPE_MISSING",
                    "La activación no conserva la población y el alcance necesarios para validar segregación de funciones.",
                    retryable: false,
                    userAction: "Cancele la tarea y genere nuevamente la activación para conservar un alcance verificable.");
            if (checkpoint is not null
                && (checkpoint.EntityType != task.EntityType || checkpoint.EntityId != task.EntityId)
                || activationPopulation is not null
                && (activationPopulation.EntityType != task.EntityType || activationPopulation.EntityId != task.EntityId))
                throw new InvalidOperationException("El alcance SoD no corresponde a la entidad de la activación.");

            // La población previa a la activación es la autoridad de SoD. El checkpoint
            // físico puede quedar vacío si el cambio no produjo destinos que reconciliar.
            var personIds = (activationPopulation?.PersonIds ?? checkpoint!.PersonScopes.Keys)
                .Where(x => x > 0).Distinct().Order().ToArray();
            var rules = await LoadActiveRulesAsync(ct);
            var before = rules.Count == 0 || personIds.Length == 0
                ? new Dictionary<long, HashSet<long>>()
                : await ResolveConflictsAsync(personIds, rules, ct);

            var result = await applyActivation(ct);

            if (rules.Count == 0 || personIds.Length == 0) return result;
            var after = await ResolveConflictsAsync(personIds, rules, ct);
            var introduced = after
                .SelectMany(pair => pair.Value
                    .Except(before.GetValueOrDefault(pair.Key) ?? [])
                    .Select(ruleId => new { PersonId = pair.Key, RuleId = ruleId }))
                .OrderBy(x => x.PersonId)
                .ThenBy(x => x.RuleId)
                .FirstOrDefault();
            if (introduced is null) return result;

            var person = await db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == introduced.PersonId)
                .Select(x => new { x.PublicId, x.FirstName, x.LastName })
                .SingleAsync(ct);
            var rule = rules.Single(x => x.Id == introduced.RuleId);
            var personName = string.Join(" ", new[] { person.FirstName, person.LastName }
                .Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
            throw new SataxisExecutionException(
                "SOD_ACTIVATION_CONFLICT",
                $"El cambio introduce el conflicto SoD '{rule.Name}' para {personName} ({person.PublicId}). Se conserva el modelo vigente.",
                retryable: false,
                userAction: "Resuelva la combinación incompatible o retire una de sus fuentes antes de solicitar nuevamente la activación.",
                resultJson: JsonSerializer.Serialize(new
                {
                    success = false,
                    blockedBy = "SoD",
                    personId = person.PublicId,
                    person = personName,
                    ruleId = rule.PublicId,
                    rule.Code,
                    rule.Name
                }));
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task EnsureAccountActivationAllowedAsync(
        long internalPersonId,
        long internalAccountId,
        IReadOnlyCollection<long> internalTechnicalRoleIds,
        IReadOnlyCollection<long> internalTechnicalPermissionIds,
        CancellationToken cancellationToken = default)
    {
        var roleIds = internalTechnicalRoleIds.Where(x => x > 0).Distinct().ToArray();
        var permissionIds = internalTechnicalPermissionIds.Where(x => x > 0).Distinct().ToArray();
        var account = await db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalAccountId && x.PersonId == internalPersonId && !x.IsDeleted)
            .Select(x => new { x.Id })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("La Cuenta ya no pertenece a la Identidad de la activación.");
        _ = account;
        if (roleIds.Length == 0 && permissionIds.Length == 0) return;

        var roles = await (from role in db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                join connector in db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id
                where roleIds.Contains(role.Id) && !role.IsDeleted && !connector.IsDeleted
                select new
                {
                    role.Id,
                    role.BusinessApplicationId,
                    TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
                })
            .ToListAsync(cancellationToken);
        var permissions = await (from permission in db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                join resource in db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                    on permission.TechnicalAccessResourceId equals resource.Id
                join connection in db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                    on resource.TechnicalConnectionId equals connection.Id
                where permissionIds.Contains(permission.Id) && !permission.IsDeleted && !resource.IsDeleted
                select new
                {
                    permission.Id,
                    permission.BusinessApplicationId,
                    connection.TechnicalPlatformId
                })
            .ToListAsync(cancellationToken);
        if (roles.Count != roleIds.Length || permissions.Count != permissionIds.Length)
            throw new InvalidOperationException(
                "No se pudieron resolver todos los accesos actuales de la Cuenta antes de validar SoD.");

        var accesses = roles.ToDictionary(
            x => (TechnicalRoleResolvedKinds.TechnicalRole, x.Id),
            x => new ProspectiveAccess(x.BusinessApplicationId, x.TechnicalPlatformId));
        foreach (var permission in permissions)
            accesses[(TechnicalRoleResolvedKinds.TechnicalPermission, permission.Id)] =
                new ProspectiveAccess(permission.BusinessApplicationId, permission.TechnicalPlatformId);
        var rules = await LoadActiveRulesAsync(cancellationToken);
        var conflict = rules.FirstOrDefault(rule => SoDRuleConflictMatcher.TryMatch(
            rule,
            accesses,
            access => access.BusinessApplicationId,
            access => access.TechnicalPlatformId,
            out _,
            out _));
        if (conflict is null) return;

        var person = await db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalPersonId && !x.IsDeleted)
            .Select(x => new { x.PublicId, x.FirstName, x.LastName })
            .SingleAsync(cancellationToken);
        var personName = string.Join(" ", new[] { person.FirstName, person.LastName }
            .Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
        throw new SataxisExecutionException(
            "SOD_ACTIVATION_CONFLICT",
            $"La reactivación de la Cuenta introduce el conflicto SoD '{conflict.Name}' para {personName} ({person.PublicId}). La Cuenta permanece inactiva.",
            retryable: false,
            userAction: "Resuelva la combinación incompatible o retire una de sus fuentes antes de reactivar la Cuenta.",
            resultJson: JsonSerializer.Serialize(new
            {
                success = false,
                blockedBy = "SoD",
                personId = person.PublicId,
                person = personName,
                ruleId = conflict.PublicId,
                conflict.Code,
                conflict.Name
            }));
    }

    private async Task<List<SoDRule>> LoadActiveRulesAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return await db.SoDRules.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active"
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo >= now))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    private async Task<Dictionary<long, HashSet<long>>> ResolveConflictsAsync(
        IReadOnlyCollection<long> personIds,
        IReadOnlyCollection<SoDRule> rules,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<long, HashSet<long>>();
        var calculationService = new EffectiveAccessCalculationService(db);
        foreach (var personId in personIds)
        {
            var calculation = await calculationService.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
            var conflicts = new HashSet<long>();
            if (calculation is not null)
            {
                var accesses = calculation.Roles.Where(x => x.Expected)
                    .Concat(calculation.Permissions.Where(x => x.Expected))
                    .ToDictionary(
                        x => (x.AccessType, x.AccessId),
                        x => x);
                var scopedRoleIds = rules.Where(rule => rule.BusinessApplicationId.HasValue || rule.TechnicalPlatformId.HasValue)
                    .SelectMany(rule => new[] { rule.FirstTechnicalRoleId, rule.SecondTechnicalRoleId })
                    .Where(id => id.HasValue && accesses.ContainsKey((TechnicalRoleResolvedKinds.TechnicalRole, id.Value)))
                    .Select(id => id!.Value);
                var logicalScopes = await SoDLogicalRoleScopeResolver.ResolveAsync(db, scopedRoleIds, cancellationToken);
                foreach (var rule in rules)
                    if (SoDRuleConflictMatcher.TryMatch(
                            rule,
                            accesses,
                            access => access.BusinessApplicationId,
                            access => access.TechnicalPlatformId,
                            out _,
                            out _, logicalScopes))
                        conflicts.Add(rule.Id);
            }
            result[personId] = conflicts;
        }
        return result;
    }
}
