using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CostCenterApplicationService : ICostCenterApplicationService
{
    private readonly SataxisDbContext _db;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly IResourcePermissionEvaluator? _permissions;

    public CostCenterApplicationService(
        SataxisDbContext db,
        IRelationshipPublicBoundaryService boundary,
        IFormalOrganizationLifecycleService lifecycle,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService? tasks = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _boundary = boundary;
        _lifecycle = lifecycle;
        _audit = audit;
        _tasks = tasks;
        _permissions = permissions;
    }

    public async Task<UseCaseResponse> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var costCenter = await _db.CostCenters
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (costCenter is null)
        {
            return UseCaseResponse.NotFound("No se encontró el centro de costo.");
        }

        var persons = await LoadPersonsSummaryAsync(costCenter.Id, cancellationToken);
        var baseResponse = await _boundary.ToResponseAsync(costCenter, cancellationToken);
        return UseCaseResponse.Ok(baseResponse with { Persons = persons });
    }

    private async Task<UseCaseResponse> CreateImmediateAsync(
        SaveCostCenterRequest request,
        OperationAuditReason auditReason,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            long? companyId = null;
            if (request.CompanyId.HasValue)
            {
                companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, request.CompanyId.Value, ct);
                if (!companyId.HasValue)
                {
                    return UseCaseResponse.NotFound("No se encontró la Empresa indicada.");
                }
            }

            var entity = new CostCenter
            {
                PublicId = Guid.NewGuid(),
                Code = request.Code?.Trim() ?? string.Empty,
                Name = request.Name?.Trim() ?? string.Empty,
                CompanyId = companyId,
                Status = request.Status?.Trim() ?? "Active"
            };

            SelectionChangeSet<Guid>? changes = null;
            List<Person>? requestedPeople = null;

            if (request.PersonIds is not null)
            {
                changes = SelectionChangeSet.Calculate(Array.Empty<Guid>(), request.PersonIds);

                if (changes.Requested.Any(x => x == Guid.Empty))
                {
                    return UseCaseResponse.BadRequest("La selección de Identidades contiene identificadores vacíos (GUID vacío).");
                }

                if (changes.Duplicates.Count > 0)
                {
                    return UseCaseResponse.BadRequest("La selección de Identidades contiene elementos duplicados.");
                }

                requestedPeople = changes.Requested.Count > 0
                    ? await _db.Persons
                        .IgnoreQueryFilters()
                        .Where(p => changes.Requested.Contains(p.PublicId))
                        .ToListAsync(ct)
                    : new List<Person>();

                var resolvedIds = requestedPeople.Select(p => p.PublicId).ToHashSet();
                var missingIds = changes.Requested.Where(id => !resolvedIds.Contains(id)).ToArray();
                if (missingIds.Length > 0)
                {
                    return UseCaseResponse.BadRequest(
                        $"Las siguientes Identidades no existen o están eliminadas: {string.Join(", ", missingIds)}.");
                }

                var validationErrors = await ValidatePersonSelectionAsync(
                    currentCostCenterId: null,
                    targetCompanyId: companyId,
                    targetStatus: entity.Status,
                    requestedPeople: requestedPeople,
                    hasPersonsToAdd: changes.Added.Count > 0,
                    isUpdate: false,
                    ct);

                if (validationErrors.Count > 0)
                {
                    return BuildConflictError("No se pudo crear el centro de costo:", validationErrors);
                }
            }

            var finalInternalIds = requestedPeople?.Select(p => p.Id).ToArray();
            var validation = await _lifecycle.ValidateCostCenterAsync(
                entity,
                currentId: null,
                finalPersonIds: finalInternalIds,
                cancellationToken: ct);

            if (validation is not null)
            {
                return validation;
            }

            _db.CostCenters.Add(entity);
            await _db.SaveChangesAsync(ct);

            if (changes is not null && requestedPeople is not null && changes.Added.Count > 0)
            {
                var requestedByPublicId = requestedPeople.ToDictionary(p => p.PublicId);
                foreach (var publicId in changes.Added)
                {
                    var person = requestedByPublicId[publicId];
                    person.CostCenterId = entity.Id;
                }
                await _db.SaveChangesAsync(ct);
            }

            await WriteCostCenterAuditAsync("Create", entity.PublicId, null, entity, auditReason, ct);

            if (changes is not null && changes.Added.Count > 0)
            {
                await WriteCostCenterAuditAsync("AssignPersons", entity.PublicId, null,
                    new
                    {
                        addedPersonIds = changes.Added,
                        totalAdded = changes.Added.Count
                    },
                    auditReason, ct);
            }

            var baseResponse = await _boundary.ToResponseAsync(entity, ct);
            var finalPersons = request.PersonIds is not null && requestedPeople is not null
                ? ProjectToSummary(requestedPeople)
                : await LoadPersonsSummaryAsync(entity.Id, ct);

            return UseCaseResponse.Created(baseResponse with { Persons = finalPersons });
        }, cancellationToken);
    }

    private async Task<UseCaseResponse> UpdateImmediateAsync(
        Guid id,
        PutCostCenterRequest putRequest,
        UpdateIntent updateIntent,
        OperationAuditReason auditReason,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                var costCenter = await _db.CostCenters
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
                if (costCenter is null)
                {
                    return UseCaseResponse.NotFound("No se encontró el centro de costo.");
                }

                if (putRequest.RowVersion is not { Length: 8 })
                {
                    return UseCaseResponse.BadRequest("Debe indicar la versión leída del centro de costo.");
                }

                if (!costCenter.RowVersion.AsSpan().SequenceEqual(putRequest.RowVersion))
                {
                    return UseCaseResponse.Conflict("El centro de costo cambió. Recargue los datos antes de guardar.");
                }

                _db.Entry(costCenter).Property(value => value.RowVersion).OriginalValue = putRequest.RowVersion;
                var request = putRequest.ToSaveRequest();

                var pendingStatuses = new[]
                {
                    ExecutionQueueStatuses.Paused,
                    ExecutionQueueStatuses.Scheduled,
                    ExecutionQueueStatuses.Queued,
                    ExecutionQueueStatuses.Retry,
                    ExecutionQueueStatuses.Running
                };

                var centerHasPendingDeletion = await ExecutionQueueDependencyQuery.ReadCommitted(_db)
                    .IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted
                                && x.EntityType == ModelActionExecutionPolicies.CostCenterEntityType
                                && x.OperationType == ExecutionOperationTypes.Delete
                                && x.EntityId.HasValue
                                && x.EntityId.Value == costCenter.Id
                                && pendingStatuses.Contains(x.Status), ct);
                if (centerHasPendingDeletion)
                {
                    return UseCaseResponse.Conflict("No se puede modificar un centro de costo con eliminación pendiente.");
                }

                long? companyId = null;
                if (request.CompanyId.HasValue)
                {
                    companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, request.CompanyId.Value, ct);
                    if (!companyId.HasValue)
                    {
                        return UseCaseResponse.NotFound("No se encontró la Empresa indicada.");
                    }
                }

                var updatedDraft = new CostCenter
                {
                    Id = costCenter.Id,
                    PublicId = costCenter.PublicId,
                    Code = request.Code?.Trim() ?? string.Empty,
                    Name = request.Name?.Trim() ?? string.Empty,
                    CompanyId = companyId,
                    Status = request.Status?.Trim() ?? "Active"
                };

                SelectionChangeSet<Guid>? changes = null;
                List<Person>? requestedPeople = null;
                List<Person>? currentPeople = null;

                if (request.PersonIds is not null)
                {
                    currentPeople = await _db.Persons
                        .IgnoreQueryFilters()
                        .Where(p => !p.IsDeleted && p.CostCenterId == costCenter.Id)
                        .ToListAsync(ct);

                    var currentPublicIds = currentPeople.Select(p => p.PublicId).ToArray();
                    changes = SelectionChangeSet.Calculate(currentPublicIds, request.PersonIds);

                    if (changes.Requested.Any(x => x == Guid.Empty))
                    {
                        return UseCaseResponse.BadRequest("La selección de Identidades contiene identificadores vacíos (GUID vacío).");
                    }

                    if (changes.Duplicates.Count > 0)
                    {
                        return UseCaseResponse.BadRequest("La selección de Identidades contiene elementos duplicados.");
                    }

                    requestedPeople = changes.Requested.Count > 0
                        ? await _db.Persons
                            .IgnoreQueryFilters()
                            .Where(p => changes.Requested.Contains(p.PublicId))
                            .ToListAsync(ct)
                        : new List<Person>();

                    var resolvedIds = requestedPeople.Select(p => p.PublicId).ToHashSet();
                    var missingIds = changes.Requested.Where(reqId => !resolvedIds.Contains(reqId)).ToArray();
                    if (missingIds.Length > 0)
                    {
                        return UseCaseResponse.BadRequest(
                            $"Las siguientes Identidades no existen o están eliminadas: {string.Join(", ", missingIds)}.");
                    }

                    var validationErrors = await ValidatePersonSelectionAsync(
                        currentCostCenterId: costCenter.Id,
                        targetCompanyId: companyId,
                        targetStatus: updatedDraft.Status,
                        requestedPeople: requestedPeople,
                        hasPersonsToAdd: changes.Added.Count > 0,
                        isUpdate: true,
                        ct);

                    if (validationErrors.Count > 0)
                    {
                        return BuildConflictError("No se pudo actualizar el centro de costo:", validationErrors);
                    }
                }

                var finalInternalIds = requestedPeople?.Select(p => p.Id).ToArray();
                var validation = await _lifecycle.ValidateCostCenterAsync(
                    updatedDraft,
                    currentId: costCenter.Id,
                    finalPersonIds: finalInternalIds,
                    cancellationToken: ct);

                if (validation is not null)
                {
                    return validation;
                }

                var profileChanged = !string.Equals(costCenter.Code, updatedDraft.Code, StringComparison.Ordinal)
                    || !string.Equals(costCenter.Name, updatedDraft.Name, StringComparison.Ordinal)
                    || costCenter.CompanyId != updatedDraft.CompanyId
                    || !string.Equals(costCenter.Status, updatedDraft.Status, StringComparison.Ordinal);
                var personsChanged = changes is not null
                    && (changes.Added.Count > 0 || changes.Removed.Count > 0);

                if (!profileChanged && !personsChanged)
                {
                    var unchangedResponse = await _boundary.ToResponseAsync(costCenter, ct);
                    return UseCaseResponse.Ok(unchangedResponse with
                    {
                        Persons = requestedPeople is not null
                            ? ProjectToSummary(requestedPeople)
                            : await LoadPersonsSummaryAsync(costCenter.Id, ct)
                    });
                }

                var oldValues = CostCenterAuditSnapshot.From(costCenter);

                costCenter.Code = updatedDraft.Code;
                costCenter.Name = updatedDraft.Name;
                costCenter.CompanyId = updatedDraft.CompanyId;
                costCenter.Status = updatedDraft.Status;

                if (changes is not null && requestedPeople is not null && currentPeople is not null)
                {
                    var requestedByPublicId = requestedPeople.ToDictionary(p => p.PublicId);
                    var currentByPublicId = currentPeople.ToDictionary(p => p.PublicId);

                    foreach (var publicId in changes.Added)
                    {
                        var person = requestedByPublicId[publicId];
                        person.CostCenterId = costCenter.Id;
                    }

                    foreach (var publicId in changes.Removed)
                    {
                        if (currentByPublicId.TryGetValue(publicId, out var person) && person.CostCenterId == costCenter.Id)
                        {
                            person.CostCenterId = null;
                        }
                    }
                }

                if (personsChanged && !profileChanged)
                {
                    costCenter.UpdatedAt = DateTimeOffset.UtcNow;
                }

                await _db.SaveChangesAsync(ct);

                await WriteCostCenterChangeAuditAsync("Update", costCenter.PublicId, oldValues,
                    CostCenterAuditSnapshot.From(costCenter), new { Intent = updateIntent }, auditReason, ct);

                if (personsChanged && changes is not null)
                {
                    await WriteCostCenterAuditAsync("SyncPersons", costCenter.PublicId,
                        new
                        {
                            removedPersonIds = changes.Removed,
                            totalRemoved = changes.Removed.Count
                        },
                        new
                        {
                            addedPersonIds = changes.Added,
                            totalAdded = changes.Added.Count
                        },
                        auditReason, ct);
                }

                var baseResponse = await _boundary.ToResponseAsync(costCenter, ct);
                var finalPersons = request.PersonIds is not null && requestedPeople is not null
                    ? ProjectToSummary(requestedPeople)
                    : await LoadPersonsSummaryAsync(costCenter.Id, ct);

                return UseCaseResponse.Ok(baseResponse with { Persons = finalPersons });
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (DbUpdateConcurrencyException)
        {
            return UseCaseResponse.Conflict("El centro de costo cambió. Recargue los datos antes de guardar.");
        }
    }

    private Task WriteCostCenterAuditAsync(string action, Guid publicId, object? before, object? after,
        OperationAuditReason reason, CancellationToken ct)
        => reason.Context is { } context
            ? _audit.WriteOperationReasonAsync(action, nameof(CostCenter), publicId, before, after,
                reason.Reason, context, ct)
            : _audit.WriteCapturedOperationReasonAsync(action, nameof(CostCenter), publicId, before, after,
                reason.Reason, reason.Required, ct);

    private Task WriteCostCenterChangeAuditAsync<TSnapshot, TContext>(string action, Guid publicId,
        TSnapshot? before, TSnapshot? after, TContext auditContext, OperationAuditReason reason, CancellationToken ct)
        where TSnapshot : class
        where TContext : notnull
        => reason.Context is { } context
            ? _audit.WriteOperationChangeAsync(action, nameof(CostCenter), publicId, before, after,
                auditContext, reason.Reason, context, ct)
            : _audit.WriteCapturedChangeAsync(action, nameof(CostCenter), publicId, before, after,
                auditContext, reason.Reason, reason.Required, ct);

    private sealed record CostCenterAuditSnapshot(string Code, string Name, long? CompanyId, string Status)
    {
        internal static CostCenterAuditSnapshot From(CostCenter value) =>
            new(value.Code, value.Name, value.CompanyId, value.Status);
    }

    private async Task<List<string>> ValidatePersonSelectionAsync(
        long? currentCostCenterId,
        long? targetCompanyId,
        string targetStatus,
        IReadOnlyList<Person> requestedPeople,
        bool hasPersonsToAdd,
        bool isUpdate,
        CancellationToken cancellationToken
    )
    {
        var errors = new List<string>();

        var pendingStatuses = new[]
        {
            ExecutionQueueStatuses.Paused,
            ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Retry,
            ExecutionQueueStatuses.Running
        };

        if (isUpdate && currentCostCenterId.HasValue)
        {
            var centerHasPendingDeletion = await ExecutionQueueDependencyQuery.ReadCommitted(_db)
                .IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted
                            && x.EntityType == ModelActionExecutionPolicies.CostCenterEntityType
                            && x.OperationType == ExecutionOperationTypes.Delete
                            && x.EntityId.HasValue
                            && x.EntityId.Value == currentCostCenterId.Value
                            && pendingStatuses.Contains(x.Status), cancellationToken);
            if (centerHasPendingDeletion)
            {
                errors.Add("No se pueden modificar las Identidades de un centro de costo con eliminación pendiente.");
            }
        }

        var internalPersonIds = requestedPeople.Select(x => x.Id).ToArray();
        var pendingPersonDeletions = internalPersonIds.Length > 0
            ? (await ExecutionQueueDependencyQuery.ReadCommitted(_db)
                .IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                         && x.EntityType == ModelActionExecutionPolicies.PersonEntityType
                         && x.OperationType == ExecutionOperationTypes.Delete
                         && x.EntityId.HasValue
                         && internalPersonIds.Contains(x.EntityId.Value)
                         && pendingStatuses.Contains(x.Status))
                .Select(x => x.EntityId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken)).ToHashSet()
            : new HashSet<long>();

        var otherCostCenterIds = requestedPeople
            .Where(p => p.CostCenterId.HasValue && (!currentCostCenterId.HasValue || p.CostCenterId.Value != currentCostCenterId.Value))
            .Select(p => p.CostCenterId!.Value)
            .Distinct()
            .ToArray();

        var otherCenters = otherCostCenterIds.Length > 0
            ? await _db.CostCenters
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(cc => otherCostCenterIds.Contains(cc.Id))
                .ToDictionaryAsync(cc => cc.Id, cancellationToken)
            : new Dictionary<long, CostCenter>();

        foreach (var person in requestedPeople)
        {
            if (person.IsDeleted)
            {
                errors.Add($"{person.FullName}: la Identidad está eliminada.");
                continue;
            }

            if (pendingPersonDeletions.Contains(person.Id))
            {
                errors.Add($"{person.FullName}: tiene una solicitud de eliminación pendiente.");
            }

            if (targetCompanyId.HasValue
                && (!person.CompanyId.HasValue || person.CompanyId.Value != targetCompanyId.Value))
            {
                errors.Add($"{person.FullName}: pertenece a otra Empresa.");
            }

            if (person.CostCenterId.HasValue && (!currentCostCenterId.HasValue || person.CostCenterId.Value != currentCostCenterId.Value))
            {
                if (otherCenters.TryGetValue(person.CostCenterId.Value, out var otherCenter))
                {
                    errors.Add($"{person.FullName}: ya está asignada al centro de costo '{otherCenter.Name}' ({otherCenter.Code}).");
                }
                else
                {
                    errors.Add($"{person.FullName}: ya pertenece a otro centro de costo.");
                }
            }
        }

        if (targetStatus != "Active" && hasPersonsToAdd)
        {
            errors.Add("El centro de costo debe estar activo para recibir identidades.");
        }

        return errors;
    }

    private async Task<IReadOnlyList<PersonSummaryResponse>> LoadPersonsSummaryAsync(
        long costCenterId,
        CancellationToken cancellationToken
    )
    {
        return await _db.Persons
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => !x.IsDeleted && x.CostCenterId == costCenterId)
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ThenBy(x => x.EmployeeNumber)
            .ThenBy(x => x.Id)
            .Select(x => new PersonSummaryResponse(
                x.PublicId,
                x.EmployeeNumber,
                x.FirstName,
                x.LastName,
                x.FullName,
                x.Email,
                x.EmploymentStatus
            ))
            .ToListAsync(cancellationToken);
    }

    private static IReadOnlyList<PersonSummaryResponse> ProjectToSummary(IEnumerable<Person> people)
    {
        return people
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ThenBy(x => x.EmployeeNumber)
            .ThenBy(x => x.Id)
            .Select(x => new PersonSummaryResponse(
                x.PublicId,
                x.EmployeeNumber,
                x.FirstName,
                x.LastName,
                x.FullName,
                x.Email,
                x.EmploymentStatus
            ))
            .ToList();
    }

    private static UseCaseResponse BuildConflictError(string title, IReadOnlyList<string> errors)
    {
        var message = $"{title}\n" + string.Join("\n", errors.Select(e => $"- {e}"));
        return UseCaseResponse.Conflict(message);
    }
}
